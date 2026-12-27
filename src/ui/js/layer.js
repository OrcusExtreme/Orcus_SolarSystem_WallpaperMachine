// 바탕화면 레이어의 진입점. 이 창은 마우스를 받지 않는다. 가리킨 천체, 선택, 시점 조작은 Host가 정해 알려 준다.
import { HOME, panBy, zoomAt } from './core/camera.js';
import { iconPlates, placeHud, toCssLayout } from './core/desktop.js';
import { byId, element, moveTo } from './view/dom.js';
import { openPage } from './view/page.js';
import { createStage } from './view/stage.js';

/** 시점을 Host에 알리는 가장 짧은 간격. 저장은 Host가 다시 모아서 한다. */
const CAMERA_MS = 150;

const page = openPage('layer'), hud = byId('hud'), plates = byId('plates');
let layout = null; // 마지막 host.layout.sync. 배율이 바뀌면 다시 환산한다.
let started = false; // 저장된 시점을 처음 한 번 적용했는가
let dim = -1, plateKey = '';
let camera = null, cameraTimer = 0;

/** 끄는 동안 자주 바뀌므로 묶어서 알리고, 마지막 값은 반드시 보낸다. */
function reportCamera(aim) {
  camera = aim;
  cameraTimer ||= setTimeout(() => {
    cameraTimer = 0;
    page.send('ui.camera.changed', camera);
  }, CAMERA_MS);
}

const whole = v => ({ x: 0, y: 0, w: v.w, h: v.h });
const stage = createStage({
  page,
  monitorId: 'layer',
  area: v => (layout ? toCssLayout(layout, v.dpr) : { safe: whole(v), clear: whole(v), avoid: [] }),
  on: {
    settings(settings) {
      hud.hidden = !settings['layers.hud'];
      dim = settings['render.iconDim'];
      paintPlates();
      if (started) return;
      // 뒤에 바뀐 시점은 host.camera.sync로 온다. 여기서 매번 따르면 방금 한 조작이 저장되기 전 값으로 되돌아간다.
      started = true;
      stage.aimAt(settings['view.camera']);
    },
    camera: reportCamera,
  },
});

/** 아이콘 글자가 묻히지 않게 아이콘 뒤만 어둡게 한다. */
function paintPlates() {
  const rects = !layout || dim <= 0 ? [] : iconPlates(toCssLayout(layout, window.devicePixelRatio || 1).avoid), key = JSON.stringify([dim, rects]);
  if (key === plateKey) return;
  plateKey = key;
  plates.style.opacity = String(Math.max(0, dim) / 100);
  plates.replaceChildren(...rects.map(r => {
    const node = element('div', { className: 'plate' });
    node.style.width = `${Math.round(r.w)}px`;
    node.style.height = `${Math.round(r.h)}px`;
    moveTo(node, r.x, r.y);
    return node;
  }));
}

function arrange() {
  if (!layout) return;
  const at = placeHud({ w: hud.offsetWidth, h: hud.offsetHeight }, toCssLayout(layout, window.devicePixelRatio || 1));
  moveTo(hud, at.x, at.y);
  paintPlates();
}
new ResizeObserver(arrange).observe(hud); // 문구 길이가 바뀌면 오른쪽 끝에 다시 맞춘다

page.listen({
  ...stage.handlers,
  'host.layout.sync'(payload) {
    layout = payload;
    arrange();
    stage.requestFrame();
  },
  'host.pointer.event'({ kind, bodyId, clusterCount }) {
    if (kind === 'press') {
      stage.hideTooltip();
      return;
    }
    stage.setHover(kind === 'leave' ? null : bodyId, clusterCount);
    if (kind === 'tooltip') stage.showTooltip();
  },
  'host.selection.sync'({ bodyId }) {
    stage.setSelected(bodyId);
  },
  'host.camera.gesture'({ kind, x, y, factor }) {
    if (!stage.shown) return;
    const dpr = window.devicePixelRatio || 1;
    if (kind === 'home') stage.goHome();
    else if (kind === 'pan') stage.moveCamera(panBy(stage.camera, x / dpr, y / dpr));
    else stage.moveCamera(zoomAt(stage.shown.base, stage.camera, x / dpr, y / dpr, factor));
  },
  'host.camera.sync'(payload) {
    clearTimeout(cameraTimer); // 아직 알리지 않은 조작보다 이 값이 나중에 정해졌다
    cameraTimer = 0;
    stage.aimAt(payload.zoom === HOME.zoom && payload.x === 0 && payload.y === 0 ? HOME : payload);
  },
  'host.lifecycle'({ phase, releaseGpu }) {
    if (phase === 'suspend') stage.suspend(releaseGpu);
    else stage.resume();
  },
});

window.orcussolarsystemwallpapermachine = Object.freeze({ status: stage.status });

page.ready({ webgl2: stage.renderer === 'webgl2', maxTextureSize: stage.maxTextureSize });
