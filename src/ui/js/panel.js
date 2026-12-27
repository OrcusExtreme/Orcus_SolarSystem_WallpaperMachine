// 상세 패널 창의 진입점. 무엇을 보여 줄지는 Host가 정하고, 여기서는 내용을 채운 뒤 필요한 높이를 알린다.
import { liveRows } from './core/panel-model.js';
import { applyAppearance, useLocale } from './view/appearance.js';
import { byId } from './view/dom.js';
import { createPanel } from './view/overlays.js';
import { openPage } from './view/page.js';
import { createState } from './view/state.js';

const page = openPage('panel'), state = createState(page), root = byId('panel');
let content = null, reported = 0; // 마지막 host.panel.open과 그때 알린 높이

const command = (name, args = {}) => page.send('ui.command', { name, args });
const panel = createPanel(id => (id === null ? command('panel.close') : command('panel.selectBody', { bodyId: id })), {
  onPin: pinned => command('panel.pin', { pinned }),
  onLink: linkId => command('link.open', { linkId }),
});

/** 창의 높이는 Host가 정한다. 알린 높이에 맞춰 창이 바뀌므로 내용의 높이만 잰다. */
function reportHeight(always) {
  const height = root.scrollHeight;
  if (!always && height === reported) return;
  reported = height;
  page.send('ui.panel.resize', { heightCssPx: height });
}

function render() {
  if (!content || !state.ready) return;
  panel.setPinned(content.pinned);
  if (content.mode === 'picker') {
    panel.showPicker(content.candidates.map(state.bodyOf).filter(b => b !== null));
  } else {
    const body = state.bodyOf(content.bodyId);
    panel.showBody(body, state.telemetryOf(body, state.now().jdTdb), state.store.get(body.id), state.catalog);
  }
}

setInterval(() => {
  if (!panel.isOpen || content.mode !== 'detail' || document.visibilityState === 'hidden') return;
  const body = state.bodyOf(content.bodyId);
  panel.updateLive(liveRows(body, state.telemetryOf(body, state.now().jdTdb), state.store.get(body.id), state.catalog.constellations));
  reportHeight(false);
}, 1000);

document.addEventListener('keydown', e => {
  if (e.key === 'Escape') command('panel.close');
});

page.listen({
  'host.hello'({ locale }) {
    useLocale(locale);
  },
  'host.settings.sync'({ settings, locale }) {
    state.setSettings(settings);
    applyAppearance(settings);
    if (useLocale(locale)) render();
  },
  'host.catalog.sync'(payload) {
    state.setCatalog(payload);
  },
  'host.time.sync'(payload) {
    state.setTime(payload);
  },
  'host.ephem.segment'(payload) {
    state.putSegment(payload);
  },
  'host.panel.open'(payload) {
    const pinOnly = content?.mode === 'detail' && content.bodyId === payload.bodyId && content.pinned !== payload.pinned && panel.isOpen;
    content = payload;
    if (pinOnly) panel.setPinned(payload.pinned); // 읽던 자리를 그대로 둔다
    else render();
    reportHeight(true);
  },
  'host.toast'() {}, // 이 창에는 알림을 띄울 자리가 없다. Host가 트레이로 알린다.
  'host.lifecycle'() {}, // 숨기고 다시 보이는 일은 Host가 한다
});

page.ready();
