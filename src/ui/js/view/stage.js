// 태양계 화면 한 벌: 프레임, 이름, 고리, 툴팁, HUD. 미리보기와 바탕화면이 함께 쓴다.
// 마우스를 읽는 방법과 상세 패널은 화면마다 달라 여기서 다루지 않는다.
import { applyCamera, clampCamera, fromSaved, HOME, sameView, toSaved } from '../core/camera.js';
import { distanceText, sizeText } from '../core/hud.js';
import { t } from '../core/i18n.js';
import { visibleBodies } from '../core/model.js';
import { isApproximate } from '../core/panel-model.js';
import { computeLayout, createProjection, easeInOut, elevationOf } from '../core/projection.js';
import { blendScales, createScale } from '../core/scale.js';
import { clockText } from '../core/timezone.js';
import { createScene } from '../render/scene.js';
import { applyAppearance, useLocale } from './appearance.js';
import { byId } from './dom.js';
import { createLabels, createTooltip, updateRing } from './overlays.js';
import { createState } from './state.js';

const PRESET_MS = 600, VIEW_MS = 500, RANGE_RETRY_MS = 250, REGION_MS = 100;

const wholeView = v => {
  const all = { x: 0, y: 0, w: v.w, h: v.h };
  return { safe: all, clear: all, avoid: [] };
};

function blendCamera(from, to, t) {
  return { zoom: from.zoom * (to.zoom / from.zoom) ** t, x: from.x + (to.x - from.x) * t, y: from.y + (to.y - from.y) * t };
}

/**
 * @param page openPage의 결과
 * @param monitorId 히트 영역을 알릴 때 붙이는 이름
 * @param area (view) => {safe, clear, avoid}. 태양계를 맞출 영역, 글자와 툴팁을 둘 수 있는 영역, 피해야 할 사각형 [CSS px]
 * @param on {drawn, second, time, settings, catalog, camera, locale} 화면마다 다른 뒷일. camera는 사용자가 시점을 바꿨을 때 저장할 모양으로 부른다
 */
export function createStage({ page, monitorId, area = wholeView, on = {} }) {
  const canvas = byId('scene'), root = byId('stage');
  const state = createState(page), scene = createScene(canvas, requestFrame, message => page.reportError('WEBGL', message));
  const tooltip = createTooltip(), labels = createLabels();

  // 시점은 저장하는 모양(표시 반경에 대한 비율)으로 갖는다. 창이나 배치가 바뀌어도 같은 곳을 본다.
  let scale = null, elevation = 90, aim = HOME, transition = null;
  let policy = { fpsCap: null, reducedMotion: false }; // Host가 전력 상태에 따라 정한다
  let shown = null; // 마지막으로 그린 화면 {scale, camera, base, project}
  let regions = [], selectedId = null, hoveredId = null, clusterCount = 1;
  let lastRangeAt = 0, lastRegionsAt = 0, regionTimer = 0, regionEpoch = 0, regionKey = '';
  let frameRequested = false, paused = false, lastFrameAt = 0, firstFrameSent = false, frames = 0;

  const reducedMotion = () => {
    const setting = state.settings['a11y.reducedMotion'];
    return policy.reducedMotion || setting === 'on' || (setting === 'auto' && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  };
  const view = () => ({ w: Math.max(1, root.clientWidth), h: Math.max(1, root.clientHeight), dpr: window.devicePixelRatio || 1 });
  const targetScale = () => createScale(
    state.catalog.scale.presets.find(p => p.id === state.settings['view.preset']), state.catalog.scale.r0Au, state.settings['view.scaleLaw']);
  const targetElevation = () => elevationOf(state.settings['view.mode'], state.settings['view.tiltElevationDeg']);

  // ── 확대와 이동 ──────────────────────────────────────────────────

  /** 지금 보이는 화면에서 새 축척, 시점, 카메라로 부드럽게 옮겨 간다. */
  function startTransition() {
    if (shown && !reducedMotion()) transition = { scale: shown.scale, camera: shown.camera, elevation, at: performance.now() };
  }

  /**
   * 직접 조작은 곧바로 따라간다. 천체가 커서 밑에서 움직이므로 호버는 다음 프레임에서 다시 판정한다.
   * @param next 화면 픽셀로 적은 시점
   */
  function moveCamera(next) {
    transition = null;
    aim = toSaved(shown.base, clampCamera(shown.base, next, view()));
    setHover(null);
    requestFrame();
    on.camera?.(aim);
  }

  /** 저장된 시점으로 부드럽게 옮긴다. 사용자가 이 화면에서 바꾼 것이 아니므로 알리지 않는다. */
  function aimAt(saved) {
    if (sameView(aim, saved)) return;
    startTransition();
    aim = saved;
    setHover(null);
    requestFrame();
  }

  function goHome() {
    if (!state.ready || sameView(aim, HOME)) return;
    aimAt(HOME);
    on.camera?.(aim);
  }

  // ── 프레임 ───────────────────────────────────────────────────────

  function requestFrame() {
    if (frameRequested || paused || !state.ready) return;
    frameRequested = true;
    requestAnimationFrame(onFrame);
  }

  function onFrame(now) {
    frameRequested = false;
    if (paused) return;
    const chosen = state.settings['render.fpsCap'], cap = Math.min(chosen === 'display' ? Infinity : chosen, policy.fpsCap ?? Infinity);
    if (now - lastFrameAt < 1000 / cap - 2) {
      requestFrame();
      return;
    }
    lastFrameAt = now;

    let frameScale = scale, blend = null; // 옮겨 가는 중이면 어디까지 왔는지
    if (transition) {
      const s = easeInOut((now - transition.at) / PRESET_MS), e = easeInOut((now - transition.at) / VIEW_MS);
      frameScale = blendScales(transition.scale, scale, s);
      blend = { from: transition.camera, s };
      elevation = transition.elevation + (targetElevation() - transition.elevation) * e;
      if (s >= 1 && e >= 1) transition = null;
    } else {
      elevation = targetElevation();
    }
    draw(now, frameScale, blend, state.now());

    const time = state.now();
    if (transition || (!time.live && time.rate !== 0)) requestFrame(); // 그 밖에는 예약하지 않는다(유휴 0 FPS).
  }

  function draw(now, frameScale, blend, time) {
    const { settings, catalog, store } = state, v = view(), { safe, clear, avoid } = area(v);
    const base = computeLayout(safe, elevation, settings['layout.centerOffset'], settings['layout.scale']);
    const target = fromSaved(base, aim), frameCamera = blend ? blendCamera(blend.from, target, blend.s) : target, layout = applyCamera(base, frameCamera);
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

    on.drawn?.();
    paintLoupe(time.jdTdb);
    labels.update(regions, settings['layers.labels'], selectedId, hoveredId, clear, avoid);
    updateRing(byId('ring-select'), regions.find(r => r.id === selectedId));
    updateRing(byId('ring-hover'), hoveredId !== selectedId ? regions.find(r => r.id === hoveredId) : null);
    if (!time.live && time.rate !== 0) updateTime();
    if (!transition) updateScaleText(distanceText(settings['view.scaleLaw'], layout.rMaxPx / frameScale.rMaxAu, frameCamera.zoom), sizeText(drawn.sizing));
    requestRange(now, time, bodies, moons);
    publishRegions();

    if (!firstFrameSent && regions.length > 1) {
      firstFrameSent = true;
      page.send('ui.firstFrame', { msSinceNavigation: Math.round(performance.now()) });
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
    const range = state.store.missingRange([...ids], time.jdTdb, time.live ? 0 : time.rate);
    if (!range) return;
    lastRangeAt = now;
    page.send('ui.ephem.requestRange', range);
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
    page.send('ui.hitRegions.sync', {
      monitorId, epoch: ++regionEpoch,
      regions: regions.map((r, z) => ({ id: r.id, cx: round(r.x), cy: round(r.y), r: round(r.r), z })),
      tooltipSizePx: { w: 300, h: 300 },
    });
  }

  // ── 가리킨 천체와 선택한 천체 ────────────────────────────────────

  /** @returns 가리킨 천체가 바뀌었으면 true. 툴팁은 부르는 쪽이 시간을 두고 띄운다. */
  function setHover(id, count = 1) {
    clusterCount = count;
    if (id === hoveredId) return false;
    tooltip.hide();
    hoveredId = id;
    requestFrame();
    return true;
  }

  function showTooltip() {
    const region = regions.find(r => r.id === hoveredId);
    if (!region) return;
    const jd = state.now().jdTdb, { clear, avoid } = area(view());
    tooltip.show(region, state.telemetryOf(region.body, jd), state.store.get(region.id), clusterCount, clear, scene.renderer === 'webgl2', avoid);
    paintLoupe(jd);
  }

  /** 툴팁의 확대 구체. 재생 중이거나 표면 그림이 늦게 도착해도 화면과 함께 바뀐다. */
  function paintLoupe(jd) {
    const region = tooltip.loupe && regions.find(r => r.id === hoveredId);
    if (region) scene.drawLoupe(tooltip.loupe, region, jd, elevation);
  }

  function setSelected(id) {
    selectedId = id;
    tooltip.hide();
    requestFrame();
  }

  // ── 시각과 축척 표시 ─────────────────────────────────────────────

  function updateTime() {
    const time = state.now(), { settings } = state;
    byId('hud-date').textContent = clockText(time.utcMs, {
      zone: settings['display.timeZone'], format: settings['display.clockFormat'], seconds: settings['display.showSeconds'],
    });
    const badge = byId('hud-mode');
    badge.textContent = t(time.live ? 'hud.live' : 'hud.sim');
    badge.className = time.live ? 'badge' : 'badge sim';
    on.time?.(time);
  }

  function updateScaleText(distance, size) {
    const lines = [[byId('hud-distance'), distance], [byId('hud-size'), size]];
    for (const [node, text] of lines) if (node.textContent !== text) node.textContent = text;
  }

  function updateSource() {
    const planets = visibleBodies(state.catalog, state.settings, null).bodies.filter(b => b.kind !== 'star');
    const approximate = planets.filter(b => isApproximate(state.store.get(b.id))).length;
    byId('hud-source').textContent = approximate === 0 ? t('hud.sourceExact') : t('hud.sourceApprox', planets.length, approximate);
  }

  setInterval(() => {
    if (!state.ready || paused || document.visibilityState === 'hidden') return;
    updateTime();
    if (tooltip.visible) showTooltip();
    on.second?.();
  }, 1000);
  setInterval(requestFrame, 60000);
  new ResizeObserver(requestFrame).observe(root);

  // ── Host 메시지 ──────────────────────────────────────────────────

  const handlers = {
    'host.hello'({ locale }) {
      useLocale(locale);
    },
    'host.settings.sync'({ settings, locale }) {
      if (useLocale(locale)) {
        labels.clear();
        on.locale?.();
      }
      const before = state.settings, changed = (...keys) => keys.some(k => before?.[k] !== settings[k]);
      const distance = changed('view.preset', 'view.scaleLaw'), angle = changed('view.mode', 'view.tiltElevationDeg');
      state.setSettings(settings);
      applyAppearance(settings);
      on.settings?.(settings);
      if (!state.catalog) return;
      updateTime();
      if (distance || angle) startTransition();
      if (distance) {
        aim = HOME; // 저장된 시점도 Host가 함께 되돌린다
        scale = targetScale();
      }
      updateSource();
      requestFrame();
    },
    'host.catalog.sync'(payload) {
      state.setCatalog(payload);
      on.catalog?.(payload);
      if (!state.settings) return;
      on.settings?.(state.settings);
      scale = targetScale();
      elevation = targetElevation();
    },
    'host.time.sync'(payload) {
      state.setTime(payload);
      if (state.ready) updateTime();
      requestFrame();
    },
    'host.policy.sync'(payload) {
      policy = payload;
      requestFrame();
    },
    'host.ephem.segment'(payload) {
      if (!state.putSegment(payload)) return;
      updateSource();
      requestFrame();
    },
  };

  return {
    canvas,
    root,
    state,
    handlers,
    get regions() { return regions; },
    get shown() { return shown; },
    get scale() { return scale; },
    /** 화면 픽셀로 적은 시점. 한 번도 그리지 않았으면 처음 위치 */
    get camera() { return shown ? fromSaved(shown.base, aim) : HOME; },
    get renderer() { return scene.renderer; },
    maxTextureSize: scene.maxTextureSize,
    moveCamera,
    aimAt,
    goHome,
    requestFrame,
    setHover,
    showTooltip,
    hideTooltip: tooltip.hide,
    setSelected,
    updateTime,

    /** 그리기를 멈춘다. @param releaseGpu 표면 그림의 그래픽 메모리까지 돌려준다 */
    suspend(releaseGpu) {
      setHover(null);
      paused = true;
      if (releaseGpu) scene.releaseGpu();
    },
    resume() {
      paused = false;
      scene.restoreGpu();
      if (state.ready) updateTime();
      requestFrame();
    },

    /** 자동 점검이 읽는 상태. 화면을 바꾸는 기능은 없다. */
    status: () => ({ renderer: scene.renderer, frames, paused, zoom: shown?.camera.zoom ?? 0, aim, fpsCap: policy.fpsCap, ...scene.stats() }),
  };
}
