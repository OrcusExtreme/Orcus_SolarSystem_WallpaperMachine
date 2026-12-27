// 태양계 한 장면을 그린다. 상태는 갖지 않고, 그린 천체의 위치를 히트 영역과 라벨에 그대로 돌려준다.
// 배경, 띠, 궤도는 2D 캔버스로, 천체 본체는 WebGL2로 그려 얹는다. WebGL2가 없으면 본체도 2D로 그린다.
import { hitRadius } from '../core/hit.js';
import { schematicMoonRadius } from '../core/model.js';
import { hasPosition } from '../core/panel-model.js';
import { orbitDetail, orbitVertices, osculatingEllipse } from '../core/orbit.js';
import { t } from '../core/i18n.js';
import { orbitColor, orbitDash } from '../core/palette.js';
import { createSizing, visualRadius } from '../core/sizes.js';
import { extentOf, sunDirection } from '../core/surfaces.js';
import { createBodyRenderer } from './bodies-gl.js';
import { createCache, drawBackground, drawBelts } from './caches.js';

const TAIL_STEPS = 16;
/** 2D로 그린 토성 고리의 바깥 반경(본체 = 1) */
const FLAT_RING = 2.1;

/**
 * @param changed () => void. 그림이 준비돼 다시 그려야 할 때
 * @param report (message) => void. WebGL2를 쓰지 못하는 이유
 */
export function createScene(canvas, changed, report) {
  const context = canvas.getContext('2d', { alpha: false });
  const background = createCache(), belts = createCache(), orbitLayer = createCache();
  const orbits = new Map(); // id → {vertices, count, e, phase0, jd, period, segment}
  const gl = createBodyRenderer(changed, report);
  const useGl = () => gl !== null && gl.available;

  /** 접촉 타원. 자료가 바뀌거나 시간이 지나면 다시 구한다. 확대할수록 어긋남이 크게 보이므로 더 자주 구한다. */
  function orbitOf(id, state, jd, store, layout, scale) {
    const segment = store.get(id), cached = orbits.get(id), tolerance = 0.01 * Math.min(1, 1000 / layout.rMaxPx);
    const radiusPx = scale.fraction(Math.hypot(state.x, state.y, state.z)) * layout.rMaxPx * 1.5;
    if (cached && cached.segment === segment && Math.abs(jd - cached.jd) <= cached.period * tolerance && cached.count === orbitDetail(cached.e, radiusPx)) return cached;
    const ellipse = osculatingEllipse(state, store.muOf(id));
    if (!ellipse) {
      orbits.delete(id);
      return null;
    }
    const count = orbitDetail(ellipse.e, radiusPx);
    const entry = {
      vertices: orbitVertices(ellipse, count), count, e: ellipse.e, jd, segment, period: ellipse.periodDays, phase0: ellipse.meanAnomaly / (2 * Math.PI),
    };
    orbits.set(id, entry);
    return entry;
  }

  function drawOrbit(ctx, orbit, body, phase, frame, emphasis) {
    const { project, scale, mode, view } = frame, palette = frame.settings['render.palette'], v = orbit.vertices, count = v.length / 4, at = {};
    const xs = new Float32Array(count + 1), ys = new Float32Array(count + 1), alpha = new Float32Array(count);
    for (let i = 0; i <= count; i++) {
      const k = (i % count) * 4;
      project(v[k], v[k + 1], v[k + 2], at);
      xs[i] = at.x;
      ys[i] = at.y;
      if (i === count) break;
      // 지나온 60%는 밝은 꼬리로, 앞쪽은 45% 밝기로 그린다.
      const behind = (phase - v[k + 3] + 2) % 1;
      let a = behind < 0.6 ? 1 - 0.55 * (behind / 0.6) : 0.45;
      const f = scale.fraction(Math.hypot(v[k], v[k + 1], v[k + 2]));
      if (f > 0.96) a *= Math.max(0, (1 - f) / 0.04);
      if (mode === 'tilt' && at.below) a *= 0.6;
      alpha[i] = a;
    }
    // 확대하면 대부분이 화면 밖이다. 양 끝이 같은 쪽으로 벗어난 선분은 그리지 않는다.
    for (let i = 0; i < count; i++) {
      if (Math.max(xs[i], xs[i + 1]) < -4 || Math.min(xs[i], xs[i + 1]) > view.w + 4
        || Math.max(ys[i], ys[i + 1]) < -4 || Math.min(ys[i], ys[i + 1]) > view.h + 4) alpha[i] = 0;
    }

    ctx.strokeStyle = orbitColor(body, palette);
    ctx.lineWidth = emphasis === 'selected' ? 2.5 : emphasis === 'hover' ? 1.75 : 1.25;
    ctx.setLineDash(orbitDash(body, palette));
    const base = emphasis === 'dimmed' ? 0.22 : emphasis === 'none' ? 0.62 : 1;
    // 밝기를 단계로 묶어 획의 수를 줄인다.
    for (let start = 0; start < count;) {
      const step = Math.round(alpha[start] * TAIL_STEPS);
      let end = start + 1;
      while (end < count && Math.round(alpha[end] * TAIL_STEPS) === step) end++;
      if (step > 0) {
        ctx.globalAlpha = base * step / TAIL_STEPS;
        ctx.beginPath();
        ctx.moveTo(xs[start], ys[start]);
        for (let i = start + 1; i <= end; i++) ctx.lineTo(xs[i], ys[i]);
        ctx.stroke();
      }
      start = end;
    }
    ctx.globalAlpha = 1;
    ctx.setLineDash([]);
  }

  function drawCorona(ctx, { x, y, rendered }) {
    const reach = Math.max(rendered * 2.3, 22), glow = ctx.createRadialGradient(x, y, rendered * 0.3, x, y, reach);
    glow.addColorStop(0, 'rgba(255, 214, 130, 0.85)');
    glow.addColorStop(0.4, 'rgba(255, 170, 70, 0.28)');
    glow.addColorStop(1, 'rgba(255, 150, 50, 0)');
    ctx.fillStyle = glow;
    ctx.fillRect(x - reach, y - reach, reach * 2, reach * 2);
  }

  /** 행성과 같은 배율로 그린 태양의 크기. 내행성을 가리지 않게 속이 비치는 원으로 그린다. */
  function drawTrueSun(ctx, { x, y }, radius, view) {
    ctx.fillStyle = 'rgba(255, 190, 90, 0.07)';
    ctx.strokeStyle = 'rgba(255, 200, 110, 0.6)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.arc(x, y, radius, 0, 2 * Math.PI);
    ctx.fill();
    ctx.stroke();
    ctx.fillStyle = 'rgba(255, 210, 140, 0.9)';
    ctx.font = '11px "Segoe UI Variable Text", "Malgun Gothic", "Segoe UI", sans-serif';
    ctx.textAlign = 'center';
    ctx.fillText(t('scene.trueSun'), x, Math.min(view.h - 8, Math.max(16, y - radius - 6)));
    ctx.textAlign = 'start';
  }

  function drawGlow(ctx, { body, x, y, rendered }, active, palette) {
    const reach = rendered + Math.min(rendered * 1.6, 10), glow = ctx.createRadialGradient(x, y, rendered * 0.6, x, y, reach);
    glow.addColorStop(0, orbitColor(body, palette));
    glow.addColorStop(1, 'rgba(0, 0, 0, 0)');
    ctx.globalAlpha = active ? 0.5 : 0.28;
    ctx.fillStyle = glow;
    ctx.fillRect(x - reach, y - reach, reach * 2, reach * 2);
    ctx.globalAlpha = 1;
  }

  // ── WebGL2가 없을 때의 본체 ──────────────────────────────────────

  function flatRing(ctx, x, y, r, front) {
    ctx.strokeStyle = 'rgba(230, 207, 140, 0.75)';
    ctx.lineWidth = r * 0.42;
    ctx.beginPath();
    ctx.ellipse(x, y, r * 1.85, r * 0.62, -0.35, front ? 0 : Math.PI, front ? Math.PI : 2 * Math.PI);
    ctx.stroke();
  }

  function flatBody(ctx, { body, light }, x, y, r, elevationDeg) {
    if (body.id === 'saturn') flatRing(ctx, x, y, r, false);
    ctx.beginPath();
    ctx.arc(x, y, r, 0, 2 * Math.PI);
    if (body.kind === 'star') {
      const disc = ctx.createRadialGradient(x, y, 0, x, y, r);
      disc.addColorStop(0, '#fff6dc');
      disc.addColorStop(0.7, '#ffd27a');
      disc.addColorStop(1, '#f2a43c');
      ctx.fillStyle = disc;
      ctx.fill();
      return;
    }
    ctx.fillStyle = body.color;
    ctx.fill();
    // 태양을 향한 쪽은 밝게, 반대쪽은 어둡게
    const sun = sunDirection(light, elevationDeg), lx = x + sun[0] * r * 0.55, ly = y - sun[1] * r * 0.55;
    const shade = ctx.createRadialGradient(lx, ly, r * 0.1, lx, ly, r * 1.7);
    shade.addColorStop(0, 'rgba(255, 255, 255, 0.45)');
    shade.addColorStop(0.45, 'rgba(255, 255, 255, 0)');
    shade.addColorStop(1, 'rgba(3, 4, 10, 0.82)');
    ctx.fillStyle = shade;
    ctx.fill();
    if (body.id === 'saturn') flatRing(ctx, x, y, r, true);
  }

  /** 색에 기대지 않는 분류 표시: 왜소행성은 실선 고리, 후보는 점선 고리. 크기를 모르는 천체는 이 고리와 점이 표식이다. */
  function drawClassRing(ctx, { body, x, y, rendered }, palette) {
    if (body.kind !== 'dwarf_planet' && body.kind !== 'dwarf_candidate') return;
    ctx.strokeStyle = orbitColor(body, palette);
    ctx.lineWidth = 1;
    ctx.setLineDash(body.kind === 'dwarf_candidate' ? [2, 2] : []);
    ctx.beginPath();
    ctx.arc(x, y, rendered + 3, 0, 2 * Math.PI);
    ctx.stroke();
    ctx.setLineDash([]);
  }

  /** 위성은 도식 반경에 실제 위상각으로 놓는다. 위치 자료가 없으면 본체 없이 점선 궤도만 남긴다. */
  function placeMoons(frame, parents, sizing, sun) {
    const { moons, store, jd, elevationDeg, selectedId, settings } = frame, items = [], paths = [], index = new Map();
    const squash = Math.sin(elevationDeg * Math.PI / 180), lean = Math.cos(elevationDeg * Math.PI / 180);
    const focus = moons.find(m => m.id === selectedId)?.parentId ?? selectedId;
    for (const moon of moons) {
      const parent = parents.get(moon.parentId);
      if (!parent) continue;
      const order = index.get(moon.parentId) ?? 0, radius = schematicMoonRadius(parent.extent, order);
      // 행성이 태양 곁에 몰려 있을 때 고르지도 않은 위성의 도식 궤도가 다른 행성을 덮지 않게 한다.
      const crowded = radius > 0.25 * Math.hypot(parent.x - sun.x, parent.y - sun.y);
      if (crowded && moon.parentId !== focus && settings['layers.moons'] !== 'always') continue;
      index.set(moon.parentId, order + 1);
      const known = hasPosition(moon);
      paths.push({ parent, radius, squash, known });

      const state = known ? store.relative(moon.id, jd) : null;
      if (!state) continue;
      const angle = Math.atan2(state.y, state.x), size = visualRadius('moon', moon.physical.radiusKm, sizing), rendered = size.drawn;
      items.push({
        id: moon.id, kind: 'moon', body: moon, parentId: moon.parentId, light: parent.light, sizeKnown: size.known,
        x: parent.x + radius * Math.cos(angle), y: parent.y - radius * Math.sin(angle) * squash, depth: parent.depth - radius * Math.sin(angle) * lean,
        rendered, extent: rendered, r: hitRadius('moon', rendered),
      });
    }
    return { items, paths };
  }

  function drawMoonPaths(ctx, paths, front) {
    ctx.strokeStyle = 'rgba(199, 205, 216, 0.35)';
    ctx.lineWidth = 1;
    for (const { parent, radius, squash, known } of paths) {
      if (front && radius * squash > parent.extent) continue;
      ctx.save();
      if (front) {
        // 본체 앞을 지나는 부분만 다시 긋는다.
        ctx.beginPath();
        ctx.arc(parent.x, parent.y, parent.rendered, 0, 2 * Math.PI);
        ctx.clip();
      }
      ctx.setLineDash(known ? [] : [2, 4]);
      ctx.beginPath();
      ctx.ellipse(parent.x, parent.y, radius, Math.max(1, radius * squash), 0, 0, front ? Math.PI : 2 * Math.PI);
      ctx.stroke();
      ctx.restore();
    }
  }

  function drawDropLines(ctx, frame, items) {
    if (frame.mode !== 'tilt') return;
    ctx.lineWidth = 1;
    for (const item of items) {
      if (item.kind === 'star' || Math.abs(item.state.z) < 1e-6) continue;
      // 황도면에 내린 발은 본체와 같은 화면 반경 비율을 쓴다.
      const { x, y, z } = item.state, d = Math.hypot(x, y, z), k = frame.layout.rMaxPx * frame.scale.fraction(d) / d;
      const footX = frame.layout.cx + x * k, footY = frame.layout.cy - y * k * Math.sin(frame.elevationDeg * Math.PI / 180);
      if (Math.abs(footY - item.y) < 3) continue;
      ctx.strokeStyle = 'rgba(169, 178, 195, 0.4)';
      ctx.setLineDash(z < 0 ? [2, 3] : []);
      ctx.beginPath();
      ctx.moveTo(item.x, item.y);
      ctx.lineTo(footX, footY);
      ctx.stroke();
    }
    ctx.setLineDash([]);
  }

  /** 장치 픽셀로 그린 층을 그대로 옮긴다. */
  function blit(layer, view) {
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.drawImage(layer, 0, 0);
    context.setTransform(view.dpr, 0, 0, view.dpr, 0, 0);
  }

  /**
   * @param frame {view, scale, layout, zoom, project, mode, elevationDeg, settings, allBodies, bodies, moons, store, jd, selectedId, hoveredId, projectionKey}
   * @returns {regions, sizing}. regions는 화면에 보이는 천체 {id, kind, body, light, sizeKnown, x, y, rendered, extent, r}[]이고,
   *   light는 태양에서 본 위치 [AU], extent는 고리까지 포함한 반경이다.
   */
  function draw(frame) {
    const { view, scale, layout, project, settings, store, jd, selectedId, hoveredId, elevationDeg } = frame;
    const width = Math.round(view.w * view.dpr), height = Math.round(view.h * view.dpr);
    if (canvas.width !== width || canvas.height !== height) {
      canvas.width = width;
      canvas.height = height;
    }

    const sizing = createSizing(frame.allBodies, scale, layout.rMaxPx, settings['view.bodySize'], frame.zoom);
    const items = [];
    for (const body of frame.bodies) {
      const state = store.heliocentric(body.id, jd);
      if (!state) continue;
      const distance = Math.hypot(state.x, state.y, state.z), at = project(state.x, state.y, state.z, {});
      const size = visualRadius(body.kind, body.physical.radiusKm, sizing), extent = size.drawn * extentOf(body);
      items.push({
        id: body.id, kind: body.kind, body, state, light: state, sizeKnown: size.known, x: at.x, y: at.y, depth: at.depth,
        rendered: size.drawn, extent, r: hitRadius(body.kind, size.drawn), inRange: distance <= scale.rMaxAu * 1.0001,
      });
    }

    const brightness = settings['render.brightness'] / 100;
    blit(background.get(`${brightness}`, view, ctx => drawBackground(ctx, view, brightness)), view);
    const beltKey = [frame.projectionKey, settings['layers.asteroidBelt'], settings['layers.kuiperBelt'], settings['layers.grid']].join('|');
    blit(belts.get(beltKey, view, ctx => {
      ctx.clearRect(0, 0, view.w, view.h);
      drawBelts(ctx, scale, project, settings, layout, elevationDeg, frame.zoom);
    }), view);

    const visible = items.filter(i => i.inRange);
    const sun = visible.find(i => i.kind === 'star') ?? { x: layout.cx, y: layout.cy, rendered: sizing.sunPx };
    drawCorona(context, sun);
    if (settings['layers.sunTrueSize'] && sizing.sunTruePx > sizing.sunPx * 1.05) drawTrueSun(context, sun, sizing.sunTruePx, view);

    if (settings['layers.orbits']) {
      // 천체가 반 픽셀 이상 움직였을 때만 궤도 꼬리를 다시 그린다.
      const moved = items.map(i => `${i.id}:${Math.round(i.x * 2)},${Math.round(i.y * 2)}`).join(';');
      const focus = items.some(i => i.id === selectedId) ? selectedId : null;
      blit(orbitLayer.get([frame.projectionKey, settings['render.palette'], focus, hoveredId, moved].join('|'), view, ctx => {
        ctx.clearRect(0, 0, view.w, view.h);
        for (const item of items) {
          if (item.kind === 'star' || store.get(item.id)?.center !== 'sun') continue;
          const orbit = orbitOf(item.id, item.state, jd, store, layout, scale);
          if (!orbit) continue;
          const phase = (((orbit.phase0 + (jd - orbit.jd) / orbit.period) % 1) + 1) % 1;
          const emphasis = item.id === focus ? 'selected' : item.id === hoveredId ? 'hover' : focus ? 'dimmed' : 'none';
          drawOrbit(ctx, orbit, item.body, phase, frame, emphasis);
        }
      }), view);
    }

    const onScreen = i => i.x + i.extent > -40 && i.x - i.extent < view.w + 40 && i.y + i.extent > -40 && i.y - i.extent < view.h + 40;
    const moons = placeMoons(frame, new Map(visible.map(i => [i.id, i])), sizing, sun);
    drawDropLines(context, frame, visible);
    drawMoonPaths(context, moons.paths, false);

    // 먼 것부터. 겹치면 작은 천체와 선택한 천체(와 그 위성)가 위에 오게 한다.
    const active = id => id !== undefined && (id === selectedId || id === hoveredId);
    const raised = i => active(i.id) || active(i.parentId);
    const order = [...visible, ...moons.items].filter(onScreen)
      .sort((a, b) => raised(a) - raised(b) || a.depth - b.depth || b.rendered - a.rendered);
    for (const item of order) if (item.kind !== 'star' && item.kind !== 'moon') drawGlow(context, item, active(item.id), settings['render.palette']);
    if (useGl()) blit(gl.render(view, order, jd, elevationDeg), view);
    else for (const item of order) flatBody(context, item, item.x, item.y, item.rendered, elevationDeg);
    drawMoonPaths(context, moons.paths, true);
    for (const item of order) drawClassRing(context, item, settings['render.palette']);
    return { regions: [...visible, ...moons.items].filter(onScreen), sizing };
  }

  /** 천체 하나를 정사각형 캔버스에 크게 그린다. */
  function drawLoupe(target, item, jd, elevationDeg) {
    if (useGl()) {
      gl.loupe(target, item, jd, elevationDeg);
      return;
    }
    const ctx = target.getContext('2d'), half = target.width / 2;
    ctx.clearRect(0, 0, target.width, target.height);
    flatBody(ctx, item, half, half, half / (item.id === 'saturn' ? FLAT_RING : 1.05), elevationDeg);
  }

  return {
    draw,
    drawLoupe,
    /** 표면 그림의 그래픽 메모리를 돌려주고, 다시 쓸 때 새로 올린다. */
    releaseGpu: () => gl?.release(),
    restoreGpu: () => gl?.restore(),
    get renderer() { return useGl() ? 'webgl2' : 'canvas2d'; },
    maxTextureSize: gl?.maxTextureSize ?? 0,
    stats: () => ({ background: background.draws, belts: belts.draws, orbits: orbitLayer.draws, textures: useGl() ? gl.stats() : null }),
  };
}
