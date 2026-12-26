// 태양계 한 장면을 그린다. 상태는 갖지 않고, 그린 천체의 위치를 히트 영역과 라벨에 그대로 돌려준다.
import { hitRadius, renderRadius } from '../core/hit.js';
import { schematicMoonRadius } from '../core/model.js';
import { hasPosition } from '../core/panel-model.js';
import { orbitVertices, osculatingEllipse } from '../core/orbit.js';
import { createCache, drawBackground, drawBelts } from './caches.js';

const TAIL_STEPS = 16;
const DASH = { dwarf_planet: [6, 4], dwarf_candidate: [2, 4] };

export function createScene(canvas) {
  const context = canvas.getContext('2d', { alpha: false });
  const background = createCache(), belts = createCache(), orbitLayer = createCache();
  const orbits = new Map(); // id → {vertices, phase0, jd, period, segment}

  /** 접촉 타원. 주기의 1%가 지나거나 자료가 바뀌면 다시 구한다. */
  function orbitOf(id, state, jd, store) {
    const segment = store.get(id), cached = orbits.get(id);
    if (cached && cached.segment === segment && Math.abs(jd - cached.jd) < cached.period * 0.01) return cached;
    const ellipse = osculatingEllipse(state, store.muOf(id));
    if (!ellipse) {
      orbits.delete(id);
      return null;
    }
    const entry = {
      vertices: orbitVertices(ellipse), jd, segment, period: ellipse.periodDays, phase0: ellipse.meanAnomaly / (2 * Math.PI),
    };
    orbits.set(id, entry);
    return entry;
  }

  function drawOrbit(ctx, orbit, body, phase, frame, emphasis) {
    const { project, scale, mode } = frame, v = orbit.vertices, count = v.length / 4, at = {};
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

    ctx.strokeStyle = body.color;
    ctx.lineWidth = emphasis === 'selected' ? 2.5 : emphasis === 'hover' ? 1.75 : 1.25;
    ctx.setLineDash(DASH[body.kind] ?? []);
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

  function drawSun(ctx, x, y) {
    const glow = ctx.createRadialGradient(x, y, 6, x, y, 46);
    glow.addColorStop(0, 'rgba(255, 214, 130, 0.85)');
    glow.addColorStop(0.4, 'rgba(255, 170, 70, 0.28)');
    glow.addColorStop(1, 'rgba(255, 150, 50, 0)');
    ctx.fillStyle = glow;
    ctx.fillRect(x - 46, y - 46, 92, 92);
    const disc = ctx.createRadialGradient(x, y, 0, x, y, 20);
    disc.addColorStop(0, '#fff6dc');
    disc.addColorStop(0.7, '#ffd27a');
    disc.addColorStop(1, '#f2a43c');
    ctx.fillStyle = disc;
    ctx.beginPath();
    ctx.arc(x, y, 20, 0, 2 * Math.PI);
    ctx.fill();
  }

  function drawSphere(ctx, body, x, y, r, sun) {
    const dx = sun.x - x, dy = sun.y - y, d = Math.hypot(dx, dy) || 1;
    const lx = x + (dx / d) * r * 0.55, ly = y + (dy / d) * r * 0.55;
    ctx.fillStyle = body.color;
    ctx.beginPath();
    ctx.arc(x, y, r, 0, 2 * Math.PI);
    ctx.fill();
    // 태양을 향한 쪽은 밝게, 반대쪽은 어둡게
    const shade = ctx.createRadialGradient(lx, ly, r * 0.1, lx, ly, r * 1.7);
    shade.addColorStop(0, 'rgba(255, 255, 255, 0.45)');
    shade.addColorStop(0.45, 'rgba(255, 255, 255, 0)');
    shade.addColorStop(1, 'rgba(3, 4, 10, 0.82)');
    ctx.fillStyle = shade;
    ctx.fill();
  }

  function drawSaturnRing(ctx, x, y, r, front) {
    ctx.strokeStyle = 'rgba(230, 207, 140, 0.75)';
    ctx.lineWidth = r * 0.42;
    ctx.beginPath();
    ctx.ellipse(x, y, r * 1.85, r * 0.62, -0.35, front ? 0 : Math.PI, front ? Math.PI : 2 * Math.PI);
    ctx.stroke();
  }

  function drawBody(ctx, item, sun, active) {
    const { body, x, y } = item, r = item.rendered * (active ? 1.18 : 1);
    if (body.kind === 'star') {
      drawSun(ctx, x, y);
      return;
    }
    const glow = ctx.createRadialGradient(x, y, r * 0.6, x, y, r * 2.6);
    glow.addColorStop(0, body.color);
    glow.addColorStop(1, 'rgba(0, 0, 0, 0)');
    ctx.globalAlpha = active ? 0.5 : 0.28;
    ctx.fillStyle = glow;
    ctx.fillRect(x - r * 2.6, y - r * 2.6, r * 5.2, r * 5.2);
    ctx.globalAlpha = 1;

    if (body.id === 'saturn') drawSaturnRing(ctx, x, y, r, false);
    drawSphere(ctx, body, x, y, r, sun);
    if (body.id === 'saturn') drawSaturnRing(ctx, x, y, r, true);

    // 색에 기대지 않는 분류 표시: 왜소행성은 실선 고리, 후보는 점선 고리
    if (body.kind === 'dwarf_planet' || body.kind === 'dwarf_candidate') {
      ctx.strokeStyle = body.color;
      ctx.lineWidth = 1;
      ctx.setLineDash(body.kind === 'dwarf_candidate' ? [2, 2] : []);
      ctx.beginPath();
      ctx.arc(x, y, r + 3, 0, 2 * Math.PI);
      ctx.stroke();
      ctx.setLineDash([]);
    }
  }

  /** 위성은 도식 반경에 실제 위상각으로 놓는다. 위치 자료가 없으면 점 없이 점선 궤도만 남긴다. */
  function drawMoons(ctx, frame, parents, regions) {
    const { moons, store, jd, elevationDeg } = frame, squash = Math.sin(elevationDeg * Math.PI / 180), index = new Map();
    for (const moon of moons) {
      const parent = parents.get(moon.parentId);
      if (!parent) continue;
      const order = index.get(moon.parentId) ?? 0;
      index.set(moon.parentId, order + 1);
      const radius = schematicMoonRadius(parent.rendered, order), known = hasPosition(moon);
      ctx.strokeStyle = 'rgba(199, 205, 216, 0.35)';
      ctx.lineWidth = 1;
      ctx.setLineDash(known ? [] : [2, 4]);
      ctx.beginPath();
      ctx.ellipse(parent.x, parent.y, radius, Math.max(1, radius * squash), 0, 0, 2 * Math.PI);
      ctx.stroke();
      ctx.setLineDash([]);

      const state = known ? store.relative(moon.id, jd) : null;
      if (!state) continue;
      const angle = Math.atan2(state.y, state.x);
      const x = parent.x + radius * Math.cos(angle), y = parent.y - radius * Math.sin(angle) * squash;
      ctx.fillStyle = moon.color;
      ctx.beginPath();
      ctx.arc(x, y, renderRadius('moon'), 0, 2 * Math.PI);
      ctx.fill();
      regions.push({ id: moon.id, kind: 'moon', body: moon, x, y, rendered: 2, r: hitRadius('moon', 2) });
    }
  }

  function drawDropLines(ctx, frame, items) {
    if (frame.mode !== 'tilt') return;
    const base = {};
    ctx.lineWidth = 1;
    for (const item of items) {
      if (item.body.kind === 'star' || Math.abs(item.state.z) < 1e-6) continue;
      // 황도면에 내린 발은 본체와 같은 화면 반경 비율을 쓴다.
      const { x, y, z } = item.state, d = Math.hypot(x, y, z), k = frame.layout.rMaxPx * frame.scale.fraction(d) / d;
      const sin = Math.sin(frame.elevationDeg * Math.PI / 180);
      base.x = frame.layout.cx + x * k;
      base.y = frame.layout.cy - y * k * sin;
      if (Math.abs(base.y - item.y) < 3) continue;
      ctx.strokeStyle = 'rgba(169, 178, 195, 0.4)';
      ctx.setLineDash(z < 0 ? [2, 3] : []);
      ctx.beginPath();
      ctx.moveTo(item.x, item.y);
      ctx.lineTo(base.x, base.y);
      ctx.stroke();
    }
    ctx.setLineDash([]);
  }

  /**
   * @param frame {view, scale, layout, project, mode, elevationDeg, settings, bodies, moons, store, jd, selectedId, hoveredId, projectionKey}
   * @returns 그린 천체 {id, kind, body, x, y, rendered, r}[]
   */
  function draw(frame) {
    const { view, scale, layout, project, settings, store, jd, selectedId, hoveredId } = frame;
    const width = Math.round(view.w * view.dpr), height = Math.round(view.h * view.dpr);
    if (canvas.width !== width || canvas.height !== height) {
      canvas.width = width;
      canvas.height = height;
    }

    const items = [];
    for (const body of frame.bodies) {
      const state = store.heliocentric(body.id, jd);
      if (!state) continue;
      const distance = Math.hypot(state.x, state.y, state.z);
      const at = project(state.x, state.y, state.z, {});
      const rendered = renderRadius(body.kind, body.physical.radiusKm);
      items.push({
        id: body.id, kind: body.kind, body, state, x: at.x, y: at.y, depth: at.depth, rendered, r: hitRadius(body.kind, rendered),
        inRange: distance <= scale.rMaxAu * 1.0001,
      });
    }

    const brightness = settings['render.brightness'] / 100;
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.drawImage(background.get(`${brightness}`, view, ctx => drawBackground(ctx, view, brightness)), 0, 0);

    const beltKey = [frame.projectionKey, settings['layers.asteroidBelt'], settings['layers.kuiperBelt'], settings['layers.grid']].join('|');
    context.drawImage(belts.get(beltKey, view, ctx => {
      ctx.clearRect(0, 0, view.w, view.h);
      drawBelts(ctx, scale, project, settings, layout, frame.elevationDeg);
    }), 0, 0);

    if (settings['layers.orbits']) {
      // 천체가 반 픽셀 이상 움직였을 때만 궤도 꼬리를 다시 그린다.
      const moved = items.map(i => `${i.id}:${Math.round(i.x * 2)},${Math.round(i.y * 2)}`).join(';');
      const focus = items.some(i => i.id === selectedId) ? selectedId : null;
      context.drawImage(orbitLayer.get([frame.projectionKey, focus, hoveredId, moved].join('|'), view, ctx => {
        ctx.clearRect(0, 0, view.w, view.h);
        for (const item of items) {
          if (item.kind === 'star' || store.get(item.id)?.center !== 'sun') continue;
          const orbit = orbitOf(item.id, item.state, jd, store);
          if (!orbit) continue;
          const phase = (((orbit.phase0 + (jd - orbit.jd) / orbit.period) % 1) + 1) % 1;
          const emphasis = item.id === focus ? 'selected' : item.id === hoveredId ? 'hover' : focus ? 'dimmed' : 'none';
          drawOrbit(ctx, orbit, item.body, phase, frame, emphasis);
        }
      }), 0, 0);
    }

    context.setTransform(view.dpr, 0, 0, view.dpr, 0, 0);
    const visible = items.filter(i => i.inRange);
    const sun = visible.find(i => i.kind === 'star') ?? { x: layout.cx, y: layout.cy };
    drawDropLines(context, frame, visible);
    const active = i => i.id === selectedId || i.id === hoveredId;
    // 먼 것부터. 겹치면 작은 천체와 선택한 천체가 위에 오게 한다.
    const order = [...visible].sort((a, b) => active(a) - active(b) || a.depth - b.depth || b.rendered - a.rendered);
    for (const item of order) drawBody(context, item, sun, active(item));
    const regions = [...visible];
    drawMoons(context, frame, new Map(visible.map(i => [i.id, i])), regions);
    return regions;
  }

  return { draw, stats: () => ({ background: background.draws, belts: belts.draws, orbits: orbitLayer.draws }) };
}
