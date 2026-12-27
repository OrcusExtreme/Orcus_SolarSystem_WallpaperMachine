// 바탕화면 레이어의 진입점. 이 창은 마우스를 받지 않는다. 가리킨 천체와 선택은 Host가 정해 알려 준다.
import { placeHud, toCssLayout } from './core/desktop.js';
import { byId, moveTo } from './view/dom.js';
import { openPage } from './view/page.js';
import { createStage } from './view/stage.js';

const page = openPage('layer'), hud = byId('hud');
let layout = null; // 마지막 host.layout.sync. 배율이 바뀌면 다시 환산한다.

const whole = v => ({ x: 0, y: 0, w: v.w, h: v.h });
const stage = createStage({
  page,
  monitorId: 'layer',
  area: v => (layout ? toCssLayout(layout, v.dpr) : { safe: whole(v), clear: whole(v), avoid: [] }),
  on: { settings: settings => { hud.hidden = !settings['layers.hud']; } },
});

function arrange() {
  if (!layout) return;
  const at = placeHud({ w: hud.offsetWidth, h: hud.offsetHeight }, toCssLayout(layout, window.devicePixelRatio || 1));
  moveTo(hud, at.x, at.y);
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
  'host.lifecycle'({ phase, releaseGpu }) {
    if (phase === 'suspend') stage.suspend(releaseGpu);
    else stage.resume();
  },
});

window.systemBg = Object.freeze({ status: stage.status });

page.ready({ webgl2: stage.renderer === 'webgl2', maxTextureSize: stage.maxTextureSize });
