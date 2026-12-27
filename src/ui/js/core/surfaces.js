// 천체의 표면, 자전, 고리. 지도와 고리 띠의 출처는 docs/ASSETS_ATTRIBUTION.md에 있다.

const DEG = Math.PI / 180, J2000 = 2451545;
/** 황도 경사각(J2000) */
export const OBLIQUITY = 84381.448 / 3600 * DEG;

/** 본초 자오선 [deg]과 하루 회전각 [deg/일]: IAU WGCCRE 2015(NAIF pck00011.tpc)의 주항. 주기항은 뺐다. */
export const PRIME_MERIDIAN = {
  sun: [84.176, 14.1844], mercury: [329.5988, 6.1385108], venus: [160.2, -1.4813688], earth: [190.147, 360.9856235],
  mars: [176.049863, 350.891982443297], jupiter: [284.95, 870.536], saturn: [38.9, 810.7939024], uranus: [203.81, -501.1600928],
  neptune: [249.978, 541.1397757], pluto: [302.695, 56.3625225], ceres: [170.65, 952.1532], moon: [38.3213, 13.17635815],
  io: [200.39, 203.4889538], europa: [36.022, 101.3747235], ganymede: [44.064, 50.3176081], callisto: [259.51, 21.5710715],
  titan: [186.5855, 22.5769768], triton: [296.53, -61.2572637], charon: [122.695, 56.3625225],
};

/** 위성의 자전축(적경, 적위 [deg]). 카탈로그에는 행성과 왜소행성의 축만 있다. 출처는 위와 같다. */
const MOON_POLE = {
  moon: [269.9949, 66.5392], io: [268.05, 64.5], europa: [268.08, 64.51], ganymede: [268.2, 64.57], callisto: [268.72, 64.83],
  titan: [39.4827, 83.4279], triton: [299.36, 41.17], charon: [132.993, -6.163],
};

/** 적도와 극 반지름 [km]. 눈에 띄게 납작한 천체만. 출처는 위와 같다. */
export const FLATTENED = {
  earth: [6378.1366, 6356.7519], mars: [3396.19, 3376.2], jupiter: [71492, 66854], saturn: [60268, 54364],
  uranus: [25559, 24973], neptune: [24764, 24341], ceres: [487.3, 446],
};

/**
 * 고리 [km]. 토성은 띠 그림의 양 끝이 나타내는 거리로, C고리 안쪽, 엥케 간극, A고리 바깥쪽의 NSSDCA 반지름에 맞췄다.
 * 천왕성은 NSSDCA의 고리별 반지름이다. 실제 폭(1~96km)으로는 보이지 않아 넓히고 밝게 그린다.
 */
export const RINGS = {
  saturn: { inner: 70750, outer: 140960, file: 'saturn_ring.png' },
  uranus: {
    inner: 41000, outer: 52000,
    lines: [[41837, 0.3], [42234, 0.5], [42571, 0.3], [44718, 0.4], [45661, 0.3], [47176, 0.4], [47627, 0.3], [48300, 0.5], [50024, 0.1], [51149, 1.4]],
  },
};

const SSS = 'Solar System Scope · CC BY 4.0', USGS = 'USGS · NASA/JPL', NEW_HORIZONS = 'NASA · JHUAPL · SwRI · LPI';

/** 함께 배포하는 등장방형 지도(경도 0°가 가운데, 동쪽이 오른쪽). */
export const MAPS = {
  sun: { file: 'sun.jpg', credit: SSS }, mercury: { file: 'mercury.jpg', credit: SSS }, venus: { file: 'venus.jpg', credit: SSS },
  earth: { file: 'earth.jpg', night: 'earth_night.jpg', clouds: 'earth_clouds.jpg', credit: SSS }, mars: { file: 'mars.jpg', credit: SSS },
  jupiter: { file: 'jupiter.jpg', credit: SSS }, saturn: { file: 'saturn.jpg', credit: SSS }, uranus: { file: 'uranus.jpg', credit: SSS },
  neptune: { file: 'neptune.jpg', credit: SSS }, moon: { file: 'moon.jpg', credit: 'NASA SVS · CGI Moon Kit' },
  io: { file: 'io.jpg', credit: USGS }, europa: { file: 'europa.jpg', credit: USGS }, ganymede: { file: 'ganymede.jpg', credit: USGS },
  callisto: { file: 'callisto.jpg', credit: USGS }, triton: { file: 'triton.jpg', credit: 'NASA/JPL · LPI' },
  pluto: { file: 'pluto.jpg', credit: NEW_HORIZONS }, charon: { file: 'charon.jpg', credit: NEW_HORIZONS },
};

/** 지도가 없거나 읽지 못했을 때 그릴 무늬(core/noise.js). 여기 없으면 rock. */
const PATTERNS = {
  sun: 'plasma', venus: 'haze', earth: 'terra', jupiter: 'bands', saturn: 'bands', uranus: 'haze', neptune: 'bands', titan: 'haze',
  europa: 'ice', pluto: 'ice', triton: 'ice', haumea: 'ice', eris: 'ice', orcus: 'ice',
  makemake: 'tholin', quaoar: 'tholin', gonggong: 'tholin', sedna: 'tholin',
};

/** 대기 테두리 [r, g, b, 세기]. 두께와 세기는 잘 보이도록 과장했다. */
const ATMOSPHERES = {
  venus: [0.98, 0.86, 0.62, 0.55], earth: [0.42, 0.68, 1, 0.95], mars: [0.92, 0.66, 0.5, 0.3], jupiter: [0.95, 0.84, 0.7, 0.25],
  saturn: [0.96, 0.88, 0.68, 0.25], uranus: [0.66, 0.96, 1, 0.45], neptune: [0.42, 0.62, 1, 0.55], titan: [0.98, 0.7, 0.36, 0.7], pluto: [0.5, 0.68, 1, 0.3],
};

export const patternOf = id => PATTERNS[id] ?? 'rock';
export const atmosphereOf = id => ATMOSPHERES[id] ?? null;

/** 본체 반지름을 1로 본 세 축의 길이. */
export function axesOf(body) {
  const flat = FLATTENED[body.id], mean = body.physical.radiusKm;
  return flat && mean > 0 ? [flat[0] / mean, flat[0] / mean, flat[1] / mean] : [1, 1, 1];
}

/** 본체 반지름을 1로 본 고리의 안팎 반경. 고리가 없으면 null. */
export function ringOf(body) {
  const ring = RINGS[body.id], mean = body.physical.radiusKm;
  return ring && mean > 0 ? { ...ring, innerRatio: ring.inner / mean, outerRatio: ring.outer / mean } : null;
}

/** 고리까지 포함한 반경의 비율. */
export const extentOf = body => ringOf(body)?.outerRatio ?? 1;

export const hasKnownPole = body => typeof body.physical.poleRaDeg === 'number' || body.id in MOON_POLE;

const eclipticFromEquatorial = ([x, y, z]) => {
  const c = Math.cos(OBLIQUITY), s = Math.sin(OBLIQUITY);
  return [x, y * c + z * s, -y * s + z * c];
};

/** 자전축 방향(황도 좌표). 모르면 황도 북극. */
export function poleOf(body) {
  const [ra, dec] = typeof body.physical.poleRaDeg === 'number'
    ? [body.physical.poleRaDeg, body.physical.poleDecDeg]
    : MOON_POLE[body.id] ?? [270, 90 - OBLIQUITY / DEG];
  const a = ra * DEG, d = dec * DEG;
  return eclipticFromEquatorial([Math.cos(d) * Math.cos(a), Math.cos(d) * Math.sin(a), Math.sin(d)]);
}

/** 자전각 [rad]. 본초 자오선 자료가 없으면 자전 주기만 쓴다. */
function rotationAngle(body, jd) {
  const known = PRIME_MERIDIAN[body.id], hours = body.physical.rotationPeriodH;
  const turns = known ? (known[0] + known[1] * (jd - J2000)) / 360 : hours ? ((jd - J2000) * 24) / hours : 0;
  return (turns - Math.floor(turns)) * 2 * Math.PI;
}

/** 황도 좌표의 방향을 화면 좌표(x 오른쪽, y 위, z 보는 사람 쪽)로 바꾼다. projection.js와 같은 카메라다. */
export function toView([x, y, z], elevationDeg) {
  const s = Math.sin(elevationDeg * DEG), c = Math.cos(elevationDeg * DEG);
  return [x, y * s + z * c, z * s - y * c];
}

/** 천체에서 본 태양 방향(화면 좌표의 단위 벡터). 태양 자신은 보는 사람 쪽을 돌려준다. */
export function sunDirection(state, elevationDeg) {
  const d = Math.hypot(state.x, state.y, state.z);
  return d === 0 ? [0, 0, 1] : toView([-state.x / d, -state.y / d, -state.z / d], elevationDeg);
}

/**
 * 화면 좌표 → 본체 고정 좌표(z가 자전축, x가 본초 자오선) 회전 행렬.
 * @returns 9개, 열 우선(WebGL mat3)
 */
export function viewToBody(body, jd, elevationDeg) {
  const p = poleOf(body), w = rotationAngle(body, jd), c = Math.cos(w), s = Math.sin(w);
  // 본체 적도가 천구 적도와 만나는 승교점. 축이 천구 북극이면 춘분점 방향이다.
  const north = eclipticFromEquatorial([0, 0, 1]);
  let n = [north[1] * p[2] - north[2] * p[1], north[2] * p[0] - north[0] * p[2], north[0] * p[1] - north[1] * p[0]];
  const length = Math.hypot(...n);
  // 축의 적경이 α이면 승교점의 적경은 α + 90°다. 지구처럼 축이 북극과 겹치면 α = 0으로 본다.
  n = length > 1e-9 ? n.map(v => v / length) : eclipticFromEquatorial([0, 1, 0]);
  const m = [p[1] * n[2] - p[2] * n[1], p[2] * n[0] - p[0] * n[2], p[0] * n[1] - p[1] * n[0]];
  const x = toView(n.map((v, i) => v * c + m[i] * s), elevationDeg), y = toView(n.map((v, i) => m[i] * c - v * s), elevationDeg), z = toView(p, elevationDeg);
  return [x[0], y[0], z[0], x[1], y[1], z[1], x[2], y[2], z[2]];
}

/** 선으로 된 고리를 반지름 방향의 색 띠 한 줄로 만든다. */
export function ringStrip(ring, width) {
  const pixels = new Uint8ClampedArray(width * 4), perKm = width / (ring.outer - ring.inner);
  for (let i = 0; i < width; i++) pixels.set([168, 178, 186, 0], i * 4);
  for (const [radius, depth] of ring.lines) {
    const half = (depth > 1 ? 380 : 150) * perKm, center = (radius - ring.inner) * perKm;
    for (let i = Math.max(0, Math.floor(center - half)); i <= Math.min(width - 1, Math.ceil(center + half)); i++)
      pixels[i * 4 + 3] = Math.max(pixels[i * 4 + 3], 255 * Math.min(0.85, 0.25 + depth * 0.45) * Math.max(0, 1 - Math.abs(i - center) / (half + 1)));
  }
  return pixels;
}
