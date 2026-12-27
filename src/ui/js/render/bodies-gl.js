// 천체 본체를 WebGL2로 그린다. 결과는 투명한 캔버스 한 장이고, 장면이 2D 그림 위에 얹는다.
import { hexToRgb, proceduralTexture, seedOf } from '../core/noise.js';
import { atmosphereOf, axesOf, extentOf, MAPS, patternOf, ringOf, ringStrip, sunDirection, viewToBody } from '../core/surfaces.js';
import { FRAGMENT, VERTEX } from './shaders.js';
import { createTextureLibrary } from './textures.js';

/** 표면 그림에 쓰는 그래픽 메모리 상한. 2K 지도 하나가 밉맵까지 11MB다. */
const TEXTURE_BUDGET = 40 * 1024 * 1024;
/** 이보다 작게 그릴 때는 그림을 읽지 않는다 [장치 px]. */
const DETAIL_FROM_PX = 2.5;
const PATTERN_WIDTH = 512;
const AIR_HEIGHT = 0.05;

const UNIFORMS = [
  'uCenter', 'uView', 'uExtent', 'uRadius', 'uToBody', 'uAxes', 'uSun', 'uStar', 'uColor', 'uDetail', 'uAmbient', 'uAtmosphere', 'uAirHeight',
  'uRing', 'uHasNight', 'uHasClouds', 'uSurface', 'uNight', 'uClouds', 'uRingStrip',
];

function link(gl) {
  const program = gl.createProgram();
  for (const [type, source] of [[gl.VERTEX_SHADER, VERTEX], [gl.FRAGMENT_SHADER, FRAGMENT]]) {
    const shader = gl.createShader(type);
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS) && !gl.isContextLost()) throw new Error(`shader: ${gl.getShaderInfoLog(shader)}`);
    gl.attachShader(program, shader);
  }
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program, gl.LINK_STATUS) && !gl.isContextLost()) throw new Error(`link: ${gl.getProgramInfoLog(program)}`);
  return program;
}

/**
 * 같은 오리진의 파일만 읽는다(CSP img-src 'self').
 * 풀어 둔 픽셀(2K 지도 한 장에 8MB)을 올린 직후 버릴 수 있게 ImageBitmap으로 넘긴다. <img>를 그대로 올리면 버리는 시점을 정할 수 없다.
 */
function loadImage(file, onLoad, onError) {
  const image = new Image();
  image.onload = () => {
    createImageBitmap(image, { premultiplyAlpha: 'none', colorSpaceConversion: 'none' }).then(onLoad, onError);
    image.onload = image.onerror = null;
    image.removeAttribute('src');
  };
  image.onerror = onError;
  image.src = `textures/${file}`;
}

/**
 * @param changed () => void. 다시 그려야 할 때
 * @param report (message) => void
 * @returns WebGL2를 쓸 수 없으면 null
 */
export function createBodyRenderer(changed, report) {
  // OffscreenCanvas는 브라우저에서 WebGL을 꺼 두어도 컨텍스트를 만들므로, 문서에 붙이지 않은 보통 캔버스를 쓴다.
  const canvas = document.createElement('canvas');
  const gl = canvas.getContext('webgl2', {
    alpha: true, premultipliedAlpha: true, antialias: false, depth: false, stencil: false, powerPreference: 'low-power', preserveDrawingBuffer: false,
  });
  if (!gl) return null;

  let program = null, at = null, blank = null, lost = false;
  let released = false, byUs = false; // 그래픽 메모리를 돌려준 상태인가, 우리가 버린 컨텍스트인가
  const loser = gl.getExtension('WEBGL_lose_context');

  function setup() {
    program = link(gl);
    at = Object.fromEntries(UNIFORMS.map(name => [name, gl.getUniformLocation(program, name)]));
    gl.useProgram(program);
    ['uSurface', 'uNight', 'uClouds', 'uRingStrip'].forEach((name, unit) => gl.uniform1i(at[name], unit));
    gl.uniform1f(at.uAirHeight, AIR_HEIGHT);
    gl.enable(gl.BLEND);
    gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, gl.NONE);
    blank = upload({ width: 1, height: 1, data: new Uint8Array([0, 0, 0, 0]) }).handle;
  }

  /** @param image ImageBitmap이거나 {width, height, data: RGBA} */
  function upload(image) {
    const handle = gl.createTexture(), { width, height } = image;
    gl.bindTexture(gl.TEXTURE_2D, handle);
    if (image.data) gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, image.data);
    else gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, image);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, height > 1 ? gl.REPEAT : gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.generateMipmap(gl.TEXTURE_2D);
    return { handle, bytes: Math.ceil((width * height * 4 * 4) / 3) };
  }

  const library = createTextureLibrary({
    load: loadImage,
    generate: ({ pattern, color, seed, ring }) => (ring
      ? { width: PATTERN_WIDTH * 2, height: 1, data: new Uint8Array(ringStrip(ring, PATTERN_WIDTH * 2).buffer) }
      : { width: PATTERN_WIDTH, height: PATTERN_WIDTH / 2, data: new Uint8Array(proceduralTexture(pattern, color, seed, PATTERN_WIDTH, PATTERN_WIDTH / 2).buffer) }),
    upload,
    release: image => image.close?.(), // 만든 무늬는 배열이라 참조를 놓으면 그만이다
    remove: handle => gl.deleteTexture(handle),
    changed,
  }, TEXTURE_BUDGET);

  try {
    setup();
  } catch (error) {
    report(error.message);
    return null;
  }

  canvas.addEventListener('webglcontextlost', event => {
    event.preventDefault();
    lost = true;
    library.reset();
    // 버린 것을 알기도 전에 다시 쓰라는 요청이 왔으면 이제 되살린다.
    if (byUs && !released) setTimeout(() => loser.restoreContext());
    changed();
  });
  canvas.addEventListener('webglcontextrestored', () => {
    try {
      setup();
      lost = byUs = false;
    } catch (error) {
      report(error.message);
    }
    changed();
  });

  function bind(unit, handle) {
    gl.activeTexture(gl.TEXTURE0 + unit);
    gl.bindTexture(gl.TEXTURE_2D, handle ?? blank);
  }

  /** @param x, y 본체 중심 [장치 px], y는 위쪽 */
  function drawBody(item, x, y, radius, jd, elevationDeg) {
    const { body } = item, map = MAPS[body.id], ring = ringOf(body), star = body.kind === 'star', detailed = radius >= DETAIL_FROM_PX;
    const fallback = { pattern: patternOf(body.id), color: body.color, seed: seedOf(body.id) };
    const surface = detailed ? library.get(body.id, { file: map?.file ?? null, fallback }) : null;
    const night = detailed && map?.night ? library.get(map.night, { file: map.night, fallback: null }) : null;
    const clouds = detailed && map?.clouds ? library.get(map.clouds, { file: map.clouds, fallback: null }) : null;
    const strip = ring ? library.get(`${body.id}-ring`, { file: ring.file ?? null, fallback: ring.lines ? { ring } : null }) : null;
    bind(0, surface);
    bind(1, night);
    bind(2, clouds);
    bind(3, strip);

    const air = detailed && !star ? atmosphereOf(body.id) : null, outer = strip ? ring.outerRatio : 0;
    gl.uniform2f(at.uCenter, x, y);
    gl.uniform1f(at.uRadius, radius);
    gl.uniform1f(at.uExtent, radius * Math.max(1 + (air ? 2.5 * AIR_HEIGHT : 0), outer * 1.01) + 1.5);
    gl.uniformMatrix3fv(at.uToBody, false, viewToBody(body, jd, elevationDeg));
    gl.uniform3fv(at.uAxes, axesOf(body));
    gl.uniform3fv(at.uSun, sunDirection(item.light, elevationDeg));
    gl.uniform1i(at.uStar, star ? 1 : 0);
    gl.uniform3fv(at.uColor, hexToRgb(body.color).map(v => v / 255));
    gl.uniform1f(at.uDetail, surface ? 1 : 0);
    // 몇 픽셀짜리 점은 밤 쪽까지 밝혀 배경에 묻히지 않게 한다.
    gl.uniform1f(at.uAmbient, 0.1 + 0.45 * Math.min(1, Math.max(0, (6 - radius) / 5)));
    gl.uniform4fv(at.uAtmosphere, air ?? [0, 0, 0, 0]);
    gl.uniform2f(at.uRing, strip ? ring.innerRatio : 0, outer);
    gl.uniform1i(at.uHasNight, night ? 1 : 0);
    gl.uniform1i(at.uHasClouds, clouds ? 1 : 0);
    gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
  }

  function begin(width, height) {
    gl.viewport(0, 0, width, height);
    gl.scissor(0, 0, width, height);
    gl.enable(gl.SCISSOR_TEST);
    gl.clearColor(0, 0, 0, 0);
    gl.clear(gl.COLOR_BUFFER_BIT);
    gl.uniform2f(at.uView, width, height);
  }

  return {
    get available() { return !lost; },
    maxTextureSize: gl.getParameter(gl.MAX_TEXTURE_SIZE),
    stats: library.stats,

    release() {
      if (!loser || released) return;
      released = byUs = true;
      loser.loseContext();
    },
    restore() {
      if (!released) return;
      released = false;
      if (lost) loser.restoreContext();
    },

    /** @param items 그릴 순서대로 {body, x, y, rendered, light}. 좌표는 CSS px */
    render(view, items, jd, elevationDeg) {
      const width = Math.round(view.w * view.dpr), height = Math.round(view.h * view.dpr);
      if (canvas.width !== width || canvas.height !== height) {
        canvas.width = width;
        canvas.height = height;
      }
      library.beginFrame();
      begin(width, height);
      for (const item of items) drawBody(item, item.x * view.dpr, height - item.y * view.dpr, item.rendered * view.dpr, jd, elevationDeg);
      return canvas;
    },

    /**
     * 천체 하나를 크게 그려 2D 캔버스에 옮긴다. 빛과 자전은 본 화면과 같다.
     * @param target 정사각형 2D 캔버스
     */
    loupe(target, item, jd, elevationDeg) {
      const size = Math.min(target.width, canvas.width, canvas.height), context = target.getContext('2d');
      begin(size, size);
      drawBody(item, size / 2, size / 2, size / 2 / Math.max(1.13, extentOf(item.body) * 1.03), jd, elevationDeg);
      context.clearRect(0, 0, target.width, target.height);
      context.drawImage(canvas, 0, canvas.height - size, size, size, 0, 0, target.width, target.height);
    },
  };
}
