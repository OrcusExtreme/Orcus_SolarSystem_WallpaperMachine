// 미리보기 화면의 진입점: 창 안의 마우스, 확대와 이동, 상세 패널, 하단 조작 막대.
import { panBy, zoomAt } from './core/camera.js';
import { hitTest } from './core/hit.js';
import { jdOfUtc } from './core/model.js';
import { liveRows } from './core/panel-model.js';
import { createControls } from './view/controls.js';
import { byId } from './view/dom.js';
import { createPanel } from './view/overlays.js';
import { openPage } from './view/page.js';
import { createStage } from './view/stage.js';

const TOASTS = {
  'settings.rejected': '설정을 바꾸지 못했습니다.',
};
const SCRUB_MS = 40, DRAG_FROM_PX = 4, WHEEL_SPEED = 0.0022, PICKER_MAX = 12;

let selectedId = null, hoverTimer = 0, pointer = null;
let drag = null, dragged = false, scrubbing = false, lastScrubSent = 0;

const page = openPage('preview');
const stage = createStage({
  page,
  monitorId: 'preview',
  on: {
    drawn: () => { if (pointer) hover(); },
    second: updatePanel,
    time: time => controls.setTime(time, scrubbing),
    settings: settings => controls.applySettings(settings),
    catalog: catalog => controls.setCatalog(catalog),
  },
});
const { canvas, root, state } = stage;

// ── 확대와 이동 ────────────────────────────────────────────────────

const cameraControls = {
  zoom(factor) {
    if (stage.shown) stage.moveCamera(zoomAt(stage.shown.base, stage.camera, root.clientWidth / 2, root.clientHeight / 2, factor));
  },
  home: stage.goHome,
};

/** 화면 밖에 있는 천체를 고르면 가운데로 옮긴다. @returns 천체의 화면 x */
function reveal(body, jd) {
  const w = root.clientWidth, h = root.clientHeight, { shown } = stage;
  const position = state.store.heliocentric(body.kind === 'moon' ? body.parentId : body.id, jd);
  if (!shown || !position || Math.hypot(position.x, position.y, position.z) > stage.scale.rMaxAu) return 0;
  const at = shown.project(position.x, position.y, position.z, {});
  if (at.x > 0 && at.x < w && at.y > 0 && at.y < h) return at.x;
  stage.moveCamera(panBy(stage.camera, w / 2 - at.x, h / 2 - at.y));
  return w / 2;
}

// ── 선택과 상세 패널 ───────────────────────────────────────────────

const panel = createPanel(select);

/** 선택한 천체를 가리지 않는 쪽에 패널을 연다. */
function placePanel(x) {
  panel.place(x > root.clientWidth / 2 ? 'left' : 'right', root.clientHeight);
}

function select(id) {
  selectedId = id;
  controls.setSelected(id);
  stage.setSelected(id);
  const body = id && state.bodyOf(id);
  if (body) {
    const jd = state.now().jdTdb;
    panel.showBody(body, state.telemetryOf(body, jd), state.store.get(id), state.catalog);
    placePanel(reveal(body, jd));
  } else {
    panel.close();
  }
}

function updatePanel() {
  const body = selectedId && state.bodyOf(selectedId);
  if (body && panel.isOpen)
    panel.updateLive(liveRows(body, state.telemetryOf(body, state.now().jdTdb), state.store.get(selectedId), state.catalog.constellations));
}

const controls = createControls(
  {
    patch: patch => page.send('ui.settings.patch', { patch }),
    command: (name, args = {}) => page.send('ui.command', { name, args }),
  },
  { move: utcMs => scrubTo(utcMs, false), end: utcMs => scrubTo(utcMs, true) },
  select,
  cameraControls);

/** 끄는 동안은 화면을 먼저 옮기고 Host에는 초당 25번까지만 알린다. 놓으면 마지막 값을 반드시 보낸다. */
function scrubTo(utcMs, done) {
  const now = performance.now(), before = state.now();
  state.setTime({ mode: 'simulation', utcMs, jdTdb: before.jdTdb + jdOfUtc(utcMs) - jdOfUtc(before.utcMs), rate: 0 });
  if (done || now - lastScrubSent >= SCRUB_MS) {
    page.send('ui.command', { name: 'time.set', args: { utcMs } });
    lastScrubSent = now;
  }
  scrubbing = !done;
  stage.updateTime();
  stage.requestFrame();
}

// ── 포인터 ─────────────────────────────────────────────────────────

/** 포인터가 움직였을 때와 천체가 커서 밑으로 지나갈 때 같은 판정을 쓴다. */
function hover() {
  const result = pointer ? hitTest(stage.regions, pointer.x, pointer.y, selectedId) : { hit: null, candidates: [], ambiguous: false };
  canvas.classList.toggle('hit', result.hit !== null);
  if (!stage.setHover(result.hit, result.ambiguous ? result.candidates.length : 1)) return;
  clearTimeout(hoverTimer);
  if (result.hit) hoverTimer = setTimeout(stage.showTooltip, state.settings['interaction.hoverDelayMs']);
}

canvas.addEventListener('pointerdown', e => {
  dragged = false;
  if (e.button === 0 && stage.shown) drag = { x: e.offsetX, y: e.offsetY };
});
canvas.addEventListener('pointermove', e => {
  if (!state.ready) return;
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
    stage.moveCamera(panBy(stage.camera, dx, dy));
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
  if (state.ready) hover();
});
canvas.addEventListener('wheel', e => {
  e.preventDefault();
  if (!stage.shown) return;
  const pixels = e.deltaY * (e.deltaMode === WheelEvent.DOM_DELTA_LINE ? 33 : e.deltaMode === WheelEvent.DOM_DELTA_PAGE ? root.clientHeight : 1);
  stage.moveCamera(zoomAt(stage.shown.base, stage.camera, e.offsetX, e.offsetY, Math.exp(-pixels * WHEEL_SPEED)));
}, { passive: false });
canvas.addEventListener('click', e => {
  if (!state.ready || dragged) return; // 끌어 옮긴 뒤 놓은 것은 클릭이 아니다.
  const result = hitTest(stage.regions, e.offsetX, e.offsetY, selectedId);
  if (result.ambiguous) {
    stage.hideTooltip();
    panel.showPicker(result.candidates.slice(0, PICKER_MAX).map(state.bodyOf));
    placePanel(e.offsetX);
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

// ── Host 메시지 ────────────────────────────────────────────────────

page.listen({
  ...stage.handlers,
  'host.time.sync'(payload) {
    if (!scrubbing) stage.handlers['host.time.sync'](payload); // 끄는 동안에는 놓을 때 보낸 마지막 값의 응답을 기다린다.
  },
  'host.toast'({ messageKey }) {
    const node = byId('toast');
    node.textContent = TOASTS[messageKey] ?? messageKey;
    node.hidden = false;
    setTimeout(() => { node.hidden = true; }, 4000);
  },
});

window.systemBg = Object.freeze({ status: stage.status });

page.ready({ webgl2: stage.renderer === 'webgl2', maxTextureSize: stage.maxTextureSize });
