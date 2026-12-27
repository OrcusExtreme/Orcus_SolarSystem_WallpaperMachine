// 미리보기 화면의 진입점: Host 메시지를 상태에 반영하고, 필요할 때만 프레임을 그린다.
import { applyCamera, clampCamera, HOME, panBy, zoomAt } from './core/camera.js';
import { dateText } from './core/format.js';
import { hitTest } from './core/hit.js';
import { distanceText, sizeText } from './core/hud.js';
import { createSender, decodeSegment, parseEnvelope, PROTOCOL } from './core/ipc.js';
import { createClock, createEphemerisStore, jdOfUtc, visibleBodies } from './core/model.js';
import { hasPosition, isApproximate, liveRows } from './core/panel-model.js';
import { computeLayout, createProjection, easeInOut, elevationOf } from './core/projection.js';
import { blendScales, createScale } from './core/scale.js';
import { computeTelemetry } from './core/telemetry.js';
import { createScene } from './render/scene.js';
import { createControls } from './view/controls.js';
import { byId } from './view/dom.js';
import { createLabels, createPanel, createTooltip, updateRing } from './view/overlays.js';

const TOASTS = {
  'settings.rejected': '설정을 바꾸지 못했습니다.',
};
const PRESET_MS = 600, VIEW_MS = 500, RANGE_RETRY_MS = 250, REGION_MS = 100, SCRUB_MS = 40;
const DRAG_FROM_PX = 4, WHEEL_SPEED = 0.0022, PICKER_MAX = 12;

const webview = window.chrome.webview;
const send = createSender(message => webview.postMessage(message), () => Date.now());
const reportError = (code, message, fatal = false) =>
  send('ui.error.report', { code, message: String(message).slice(0, 500), stackHash: null, fatal });

window.addEventListener('error', e => reportError('SCRIPT', e.message));
window.addEventListener('unhandledrejection', e => reportError('PROMISE', e.reason?.message ?? e.reason));
document.addEventListener('securitypolicyviolation', e => reportError('CSP', `${e.violatedDirective} ${e.blockedURI}`));

const canvas = byId('scene'), stage = byId('stage');
const scene = createScene(canvas, requestFrame, message => reportError('WEBGL', message)), clock = createClock();
const tooltip = createTooltip(), labels = createLabels();

let catalog = null, settings = null, store = null, scale = null;
let elevation = 90, camera = HOME, transition = null;
let shown = null; // 마지막으로 그린 화면 {scale, camera, base, project}
let regions = [], selectedId = null, hoveredId = null, hoverTimer = 0, pointer = null, clusterCount = 0;
let drag = null, dragged = false;
let scrubbing = false, lastScrubSent = 0, lastRangeAt = 0, lastRegionsAt = 0, regionTimer = 0, regionEpoch = 0, regionKey = '';
let frameRequested = false, lastFrameAt = 0, firstFrameSent = false, frames = 0;

const reducedMotion = () => {
  const setting = settings['a11y.reducedMotion'];
  return setting === 'on' || (setting === 'auto' && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
};
const ready = () => catalog !== null && settings !== null;
const view = () => ({ w: Math.max(1, stage.clientWidth), h: Math.max(1, stage.clientHeight), dpr: window.devicePixelRatio || 1 });
const bodyOf = id => catalog?.bodies.find(b => b.id === id) ?? catalog?.moons.find(m => m.id === id) ?? null;

const targetScale = () =>
  createScale(catalog.scale.presets.find(p => p.id === settings['view.preset']), catalog.scale.r0Au, settings['view.scaleLaw']);
const targetElevation = () => elevationOf(settings['view.mode'], settings['view.tiltElevationDeg']);

// ── 확대와 이동 ────────────────────────────────────────────────────

/** 지금 보이는 화면에서 새 축척, 시점, 카메라로 부드럽게 옮겨 간다. */
function startTransition() {
  if (shown && !reducedMotion()) transition = { scale: shown.scale, camera: shown.camera, elevation, at: performance.now() };
}

function blendCamera(from, to, t) {
  return { zoom: from.zoom * (to.zoom / from.zoom) ** t, x: from.x + (to.x - from.x) * t, y: from.y + (to.y - from.y) * t };
}

/** 직접 조작은 곧바로 따라간다. 천체가 커서 밑에서 움직이므로 호버는 다음 프레임에서 다시 판정한다. */
function moveCamera(next) {
  transition = null;
  camera = clampCamera(shown.base, next, view());
  clearHover();
  requestFrame();
}

const cameraControls = {
  zoom(factor) {
    if (shown) moveCamera(zoomAt(shown.base, camera, stage.clientWidth / 2, stage.clientHeight / 2, factor));
  },
  home() {
    if (!ready() || camera === HOME) return;
    startTransition();
    camera = HOME;
    clearHover();
    requestFrame();
  },
};

/** 화면 밖에 있는 천체를 고르면 가운데로 옮긴다. @returns 천체의 화면 x */
function reveal(body, jd) {
  const w = stage.clientWidth, h = stage.clientHeight, state = store.heliocentric(body.kind === 'moon' ? body.parentId : body.id, jd);
  if (!shown || !state || Math.hypot(state.x, state.y, state.z) > scale.rMaxAu) return 0;
  const at = shown.project(state.x, state.y, state.z, {});
  if (at.x > 0 && at.x < w && at.y > 0 && at.y < h) return at.x;
  moveCamera(panBy(camera, w / 2 - at.x, h / 2 - at.y));
  return w / 2;
}

// ── 선택과 상세 패널 ───────────────────────────────────────────────

function telemetryOf(body, jd) {
  if (!hasPosition(body)) return null;
  const state = store.heliocentric(body.id, jd);
  return state && computeTelemetry(state, store.heliocentric('earth', jd), jd, {
    isEarth: body.id === 'earth', isSun: body.kind === 'star', mu: body.kind === 'moon' ? null : store.muOf(body.id),
  });
}

/** 선택한 천체를 가리지 않는 쪽에 패널을 연다. */
function panelSide(x) {
  return x > stage.clientWidth / 2 ? 'left' : 'right';
}

const panel = createPanel(select);

function select(id) {
  selectedId = id;
  controls.setSelected(id);
  tooltip.hide();
  const body = id && bodyOf(id);
  if (body) {
    const jd = clock.read(performance.now()).jdTdb;
    panel.showBody(body, telemetryOf(body, jd), store.get(id), catalog, panelSide(reveal(body, jd)), stage.clientHeight);
  } else {
    panel.close();
  }
  requestFrame();
}

const controls = createControls(
  {
    patch: patch => send('ui.settings.patch', { patch }),
    command: (name, args = {}) => send('ui.command', { name, args }),
  },
  { move: utcMs => scrubTo(utcMs, false), end: utcMs => scrubTo(utcMs, true) },
  select,
  cameraControls);

/** 끄는 동안은 화면을 먼저 옮기고 Host에는 초당 25번까지만 알린다. 놓으면 마지막 값을 반드시 보낸다. */
function scrubTo(utcMs, done) {
  const now = performance.now(), before = clock.read(now);
  clock.apply({ mode: 'simulation', utcMs, jdTdb: before.jdTdb + jdOfUtc(utcMs) - jdOfUtc(before.utcMs), rate: 0 }, now);
  if (done || now - lastScrubSent >= SCRUB_MS) {
    send('ui.command', { name: 'time.set', args: { utcMs } });
    lastScrubSent = now;
  }
  scrubbing = !done;
  updateTime();
  requestFrame();
}

// ── 프레임 ─────────────────────────────────────────────────────────

function requestFrame() {
  if (frameRequested || !ready()) return;
  frameRequested = true;
  requestAnimationFrame(onFrame);
}

function onFrame(now) {
  frameRequested = false;
  const cap = settings['render.fpsCap'];
  if (cap !== 'display' && now - lastFrameAt < 1000 / cap - 2) {
    requestFrame();
    return;
  }
  lastFrameAt = now;

  let frameScale = scale, frameCamera = camera;
  if (transition) {
    const s = easeInOut((now - transition.at) / PRESET_MS), e = easeInOut((now - transition.at) / VIEW_MS);
    frameScale = blendScales(transition.scale, scale, s);
    frameCamera = blendCamera(transition.camera, camera, s);
    elevation = transition.elevation + (targetElevation() - transition.elevation) * e;
    if (s >= 1 && e >= 1) transition = null;
  } else {
    elevation = targetElevation();
  }
  draw(now, frameScale, frameCamera, clock.read(performance.now()));

  const time = clock.read(performance.now());
  if (transition || (!time.live && time.rate !== 0)) requestFrame(); // 그 밖에는 예약하지 않는다(유휴 0 FPS).
}

function draw(now, frameScale, frameCamera, time) {
  const v = view(), bounds = { x: 0, y: 0, w: v.w, h: v.h };
  const base = computeLayout(bounds, elevation, settings['layout.centerOffset'], settings['layout.scale']), layout = applyCamera(base, frameCamera);
  const project = createProjection(frameScale, layout, elevation), { bodies, moons } = visibleBodies(catalog, settings, selectedId);
  const projectionKey = [
    settings['view.preset'], settings['view.scaleLaw'], elevation.toFixed(2), layout.cx, layout.cy, layout.rMaxPx, transition ? now : '',
  ].join(',');
  const drawn = scene.draw({
    view: v, scale: frameScale, layout, zoom: frameCamera.zoom, project, elevationDeg: elevation, mode: elevation === 90 ? 'topdown' : 'tilt',
    settings, allBodies: catalog.bodies, bodies, moons, store, jd: time.jdTdb, selectedId, hoveredId, projectionKey,
  });
  regions = drawn.regions;
  shown = { scale: frameScale, camera: frameCamera, base, project };
  frames++;

  if (pointer) hover();
  paintLoupe(time.jdTdb);
  labels.update(regions, settings['layers.labels'], selectedId, hoveredId, bounds);
  updateRing(byId('ring-select'), regions.find(r => r.id === selectedId));
  updateRing(byId('ring-hover'), hoveredId !== selectedId ? regions.find(r => r.id === hoveredId) : null);
  if (!time.live && time.rate !== 0) updateTime();
  if (!transition) updateScaleText(distanceText(settings['view.scaleLaw'], layout.rMaxPx / frameScale.rMaxAu, frameCamera.zoom), sizeText(drawn.sizing));
  requestRange(now, time, bodies, moons);
  publishRegions();

  if (!firstFrameSent && regions.length > 1) {
    firstFrameSent = true;
    send('ui.firstFrame', { msSinceNavigation: Math.round(performance.now()) });
  }
}

/** 표시 시각이 받아 둔 구간을 벗어나기 전에 다음 구간을 요청한다. */
function requestRange(now, time, bodies, moons) {
  if (now - lastRangeAt < RANGE_RETRY_MS) {
    if (time.rate === 0) setTimeout(requestFrame, RANGE_RETRY_MS);
    return;
  }
  const ids = new Set(['earth', ...bodies.map(b => b.id), ...moons.map(m => m.id)]);
  if (selectedId) ids.add(selectedId);
  ids.delete('sun');
  const range = store.missingRange([...ids], time.jdTdb, time.live ? 0 : time.rate);
  if (!range) return;
  lastRangeAt = now;
  send('ui.ephem.requestRange', range);
}

/** 초당 10번까지만 알리고, 마지막 위치는 반드시 보낸다. */
function publishRegions() {
  const now = performance.now();
  clearTimeout(regionTimer);
  if (now - lastRegionsAt < REGION_MS) {
    regionTimer = setTimeout(publishRegions, REGION_MS);
    return;
  }
  const key = regions.map(r => `${r.id}:${Math.round(r.x)},${Math.round(r.y)}`).join(';');
  if (key === regionKey) return;
  regionKey = key;
  lastRegionsAt = now;
  const dpr = window.devicePixelRatio || 1, round = value => Math.round(value * dpr * 10) / 10;
  send('ui.hitRegions.sync', {
    monitorId: 'preview', epoch: ++regionEpoch,
    regions: regions.map((r, z) => ({ id: r.id, cx: round(r.x), cy: round(r.y), r: round(r.r), z })),
    tooltipSizePx: { w: 300, h: 300 },
  });
}

// ── 포인터 ─────────────────────────────────────────────────────────

function clearHover() {
  clearTimeout(hoverTimer);
  hoveredId = null;
  tooltip.hide();
}

/** 포인터가 움직였을 때와 천체가 커서 밑으로 지나갈 때 같은 판정을 쓴다. */
function hover() {
  const result = pointer ? hitTest(regions, pointer.x, pointer.y, selectedId) : { hit: null, candidates: [], ambiguous: false };
  clusterCount = result.ambiguous ? result.candidates.length : 1;
  canvas.classList.toggle('hit', result.hit !== null);
  if (result.hit === hoveredId) return;
  clearHover();
  hoveredId = result.hit;
  if (hoveredId) hoverTimer = setTimeout(showTooltip, settings['interaction.hoverDelayMs']);
  requestFrame();
}

function showTooltip() {
  const region = regions.find(r => r.id === hoveredId);
  if (!region) return;
  const jd = clock.read(performance.now()).jdTdb, bounds = { x: 0, y: 0, w: stage.clientWidth, h: stage.clientHeight };
  tooltip.show(region, telemetryOf(region.body, jd), store.get(region.id), clusterCount, bounds, scene.renderer === 'webgl2');
  paintLoupe(jd);
}

/** 툴팁의 확대 구체. 재생 중이거나 표면 그림이 늦게 도착해도 화면과 함께 바뀐다. */
function paintLoupe(jd) {
  const region = tooltip.loupe && regions.find(r => r.id === hoveredId);
  if (region) scene.drawLoupe(tooltip.loupe, region, jd, elevation);
}

canvas.addEventListener('pointerdown', e => {
  dragged = false;
  if (e.button === 0 && shown) drag = { x: e.offsetX, y: e.offsetY };
});
canvas.addEventListener('pointermove', e => {
  if (!ready()) return;
  if ((e.buttons & 1) === 0) drag = null; // 창 밖에서 놓아 pointerup을 받지 못한 경우
  if (drag) {
    const dx = e.offsetX - drag.x, dy = e.offsetY - drag.y;
    if (!dragged && Math.hypot(dx, dy) < DRAG_FROM_PX) return;
    if (!dragged) {
      dragged = true;
      pointer = null;
      canvas.setPointerCapture(e.pointerId);
      canvas.classList.add('dragging');
    }
    drag = { x: e.offsetX, y: e.offsetY };
    moveCamera(panBy(camera, dx, dy));
    return;
  }
  pointer = { x: e.offsetX, y: e.offsetY };
  hover();
});
const endDrag = () => {
  drag = null;
  canvas.classList.remove('dragging');
};
canvas.addEventListener('pointerup', endDrag);
canvas.addEventListener('pointercancel', endDrag);
canvas.addEventListener('pointerleave', () => {
  pointer = null;
  if (ready()) hover();
});
canvas.addEventListener('wheel', e => {
  e.preventDefault();
  if (!shown) return;
  const pixels = e.deltaY * (e.deltaMode === WheelEvent.DOM_DELTA_LINE ? 33 : e.deltaMode === WheelEvent.DOM_DELTA_PAGE ? stage.clientHeight : 1);
  moveCamera(zoomAt(shown.base, camera, e.offsetX, e.offsetY, Math.exp(-pixels * WHEEL_SPEED)));
}, { passive: false });
canvas.addEventListener('click', e => {
  if (!ready() || dragged) return; // 끌어 옮긴 뒤 놓은 것은 클릭이 아니다.
  const result = hitTest(regions, e.offsetX, e.offsetY, selectedId);
  if (result.ambiguous) {
    tooltip.hide();
    panel.showPicker(result.candidates.slice(0, PICKER_MAX).map(bodyOf), panelSide(e.offsetX), stage.clientHeight);
  } else {
    select(result.hit);
  }
});
document.addEventListener('keydown', e => {
  if (e.key === 'Escape' && panel.isOpen) select(null);
  if (e.ctrlKey || e.altKey || e.metaKey || e.target instanceof HTMLInputElement || e.target instanceof HTMLSelectElement) return;
  if (e.key === '+' || e.key === '=') cameraControls.zoom(1.5);
  else if (e.key === '-') cameraControls.zoom(1 / 1.5);
  else if (e.key === '0') cameraControls.home();
});

// ── 시각과 축척 표시 ───────────────────────────────────────────────

function updateTime() {
  const time = clock.read(performance.now()), local = new Date(time.utcMs), pad = n => String(n).padStart(2, '0');
  byId('hud-date').textContent =
    `${dateText({ year: local.getFullYear(), month: local.getMonth() + 1, day: local.getDate() })} ${pad(local.getHours())}:${pad(local.getMinutes())}:${pad(local.getSeconds())}`;
  const badge = byId('hud-mode');
  badge.textContent = time.live ? '실시간' : 'SIM';
  badge.className = time.live ? 'badge' : 'badge sim';
  controls.setTime(time, scrubbing);
}

function updateScaleText(distance, size) {
  const lines = [[byId('hud-distance'), distance], [byId('hud-size'), size]];
  for (const [node, text] of lines) if (node.textContent !== text) node.textContent = text;
}

function updateSource() {
  const planets = visibleBodies(catalog, settings, null).bodies.filter(b => b.kind !== 'star');
  const approximate = planets.filter(b => isApproximate(store.get(b.id))).length;
  byId('hud-source').textContent = approximate === 0
    ? '위치: JPL Horizons 자료'
    : `위치: ${planets.length}개 중 ${approximate}개는 궤도 요소로 계산한 근사값`;
}

setInterval(() => {
  if (!ready() || document.visibilityState === 'hidden') return;
  updateTime();
  if (tooltip.visible) showTooltip();
  const body = selectedId && bodyOf(selectedId);
  if (body && panel.isOpen)
    panel.updateLive(liveRows(body, telemetryOf(body, clock.read(performance.now()).jdTdb), store.get(selectedId), catalog.constellations));
}, 1000);
setInterval(requestFrame, 60000);
new ResizeObserver(requestFrame).observe(stage);

// ── Host 메시지 ────────────────────────────────────────────────────

const handlers = {
  'host.hello'() {},
  'host.settings.sync'({ settings: next }) {
    const changed = (...keys) => keys.some(k => settings?.[k] !== next[k]);
    const distance = changed('view.preset', 'view.scaleLaw'), angle = changed('view.mode', 'view.tiltElevationDeg');
    settings = next;
    document.documentElement.style.setProperty('--scale', String(settings['a11y.textScale'] / 100));
    controls.applySettings(settings);
    if (!catalog) return;
    if (distance || angle) startTransition();
    if (distance) {
      camera = HOME;
      scale = targetScale();
    }
    if (store) updateSource();
    requestFrame();
  },
  'host.catalog.sync'(payload) {
    catalog = payload;
    store = createEphemerisStore(catalog);
    controls.setCatalog(catalog);
    if (settings) {
      controls.applySettings(settings);
      scale = targetScale();
      elevation = targetElevation();
    }
  },
  'host.time.sync'(payload) {
    if (scrubbing) return; // 놓을 때 보낸 마지막 값의 응답을 쓴다.
    clock.apply(payload, performance.now());
    if (ready()) updateTime();
    requestFrame();
  },
  'host.ephem.segment'(payload) {
    const segment = decodeSegment(payload, base64 => Uint8Array.from(atob(base64), c => c.charCodeAt(0)));
    if (!segment) {
      reportError('SEGMENT', `${payload.bodyId}: length`);
      return;
    }
    store.put(segment);
    updateSource();
    requestFrame();
  },
  'host.toast'({ messageKey }) {
    const node = byId('toast');
    node.textContent = TOASTS[messageKey] ?? messageKey;
    node.hidden = false;
    setTimeout(() => { node.hidden = true; }, 4000);
  },
};

webview.addEventListener('message', e => {
  const message = parseEnvelope(e.data);
  if (message.ok) handlers[message.type](message.payload);
  else reportError('IPC', message.reason);
});

/** 자동 점검이 읽는 상태. 화면을 바꾸는 기능은 없다. */
window.systemBg = Object.freeze({ status: () => ({ renderer: scene.renderer, frames, zoom: shown?.camera.zoom ?? 0, ...scene.stats() }) });

send('ui.ready', {
  protocol: PROTOCOL, role: 'preview', webgl2: scene.renderer === 'webgl2', maxTextureSize: scene.maxTextureSize, dpr: window.devicePixelRatio || 1,
  viewport: { w: stage.clientWidth, h: stage.clientHeight }, uiBuild: 'preview',
});
