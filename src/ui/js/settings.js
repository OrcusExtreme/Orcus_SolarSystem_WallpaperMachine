// 설정 창의 진입점. 값은 모두 Host에 저장을 요청하고, Host가 확정해 보낸 값으로만 화면을 바꾼다.
import { HOME, sliderToZoom, withZoom, zoomToSlider } from './core/camera.js';
import { zoomText } from './core/hud.js';
import { getLocale, has, t } from './core/i18n.js';
import { jdOfUtc } from './core/model.js';
import { TABS } from './core/settings-model.js';
import { clockText } from './core/timezone.js';
import { applyAppearance, useLocale } from './view/appearance.js';
import { byId, element, setClass, setText } from './view/dom.js';
import { openPage } from './view/page.js';
import { createState } from './view/state.js';
import { createScrubber, createTimeControls } from './view/time-controls.js';

const page = openPage('settings'), state = createState(page);
const command = (name, args = {}) => page.send('ui.command', { name, args });
const patch = values => page.send('ui.settings.patch', { patch: values });

const PATCH_MS = 60, ASK_MS = 4000, TOAST_MS = 4000;

/** 확정된 값이 올 때마다 부르는 것들. (settings, status) => void */
const painters = [];
let status = null, time = null, toastTimer = 0;

const scrubber = createScrubber(state, command, jdOfUtc, showTime);

// ── 항목 ───────────────────────────────────────────────────────────

/** 열쇠가 아니라 그대로 쓰는 말(50%, Ctrl+Alt+Z)도 있다. */
const label = text => (has(text) ? t(text) : text);

function rowNode(title, control, ...notes) {
  return element('div', { className: 'row' }, element('label', { textContent: title, htmlFor: control.querySelector('[id]')?.id ?? '' }), control, ...notes);
}

const controlOf = (...children) => element('div', { className: 'control' }, ...children);

function choiceControl(row, id) {
  const select = element('select', { id, on: { change: () => patch({ [row.key]: row.options[Number(select.value)][0] }) } },
    ...row.options.map(([, text], i) => element('option', { value: String(i), textContent: label(text) })));
  painters.push(settings => {
    // 이 창에 없는 값(파일을 직접 고친 경우)이면 비워 둔다.
    select.value = String(row.options.findIndex(([value]) => value === settings[row.key]));
  });
  return controlOf(select);
}

function toggleControl(row, id) {
  const box = element('input', { id, type: 'checkbox', on: { change: () => patch({ [row.key]: box.checked }) } });
  painters.push(settings => { box.checked = settings[row.key]; });
  return controlOf(box);
}

/** 끄는 동안에도 화면이 따라오도록 잠깐씩 묶어 보내고, 놓으면 마지막 값을 보낸다. */
function sliderControl(id, attributes, send, text) {
  let timer = 0, held = false;
  const output = element('output', { htmlFor: id });
  const input = element('input', { id, type: 'range', ...attributes });
  const flush = () => {
    clearTimeout(timer);
    timer = 0;
    send(Number(input.value));
  };
  input.addEventListener('input', () => {
    held = true;
    output.textContent = text(Number(input.value));
    timer ||= setTimeout(flush, PATCH_MS);
  });
  input.addEventListener('change', () => {
    held = false;
    flush();
  });
  return {
    node: controlOf(input, output),
    set(value) {
      if (held) return;
      input.value = String(value);
      output.textContent = text(Number(input.value));
    },
  };
}

function rangeControl(row, id) {
  const text = value => (value === 0 && row.zero ? t(row.zero) : t(row.unit, row.unit === 'unit.percent' || Number.isInteger(value) ? value : value.toFixed(2)));
  const slider = sliderControl(id, { min: String(row.min), max: String(row.max), step: String(row.step) }, value => patch({ [row.key]: value }), text);
  painters.push(settings => slider.set(settings[row.key]));
  return slider.node;
}

const NOTES = {
  hotkey: () => (status?.hotkey === 'failed' ? 'hot.failed' : status?.hotkey === 'off' ? 'hot.off' : null),
  autostart: () => (status?.autostart === 'blocked' ? 'auto.blocked' : status?.autostart === 'moved' ? 'auto.moved' : null),
};

function statusNote(name) {
  const node = element('div', { className: 'note warn' });
  painters.push(() => {
    const key = NOTES[name]();
    node.hidden = key === null;
    node.textContent = key === null ? '' : t(key);
  });
  return node;
}

function settingRow(row, index) {
  const id = `s-${index}`, note = row.note ?? `set.${row.key}.note`;
  const control = { choice: choiceControl, toggle: toggleControl, range: rangeControl }[row.kind](row, id);
  return rowNode(t(`set.${row.key}`), control,
    ...(has(note) ? [element('div', { className: 'note', textContent: t(note) })] : []),
    ...(row.status ? [statusNote(row.status)] : []));
}

// ── 직접 만드는 항목 ───────────────────────────────────────────────

const adjustButton = () => {
  const node = element('button', { type: 'button', on: { click: () => patch({ 'interaction.viewAdjust': !state.settings['interaction.viewAdjust'] }) } });
  painters.push(settings => {
    const active = settings['interaction.viewAdjust'];
    node.textContent = t(active ? 'cam.adjusting' : 'cam.adjust');
    node.setAttribute('aria-pressed', String(active));
  });
  return node;
};

function cameraRows() {
  const sendZoom = value => patch({ 'view.camera': withZoom(state.settings['view.camera'], sliderToZoom(value)) });
  const slider = sliderControl('camera-zoom', { min: '0', max: '1', step: '0.001' }, sendZoom, value => t('unit.times', zoomText(sliderToZoom(value))));
  painters.push(settings => slider.set(zoomToSlider(settings['view.camera'].zoom)));
  slider.node.append(element('button', { type: 'button', textContent: t('cam.reset'), on: { click: () => patch({ 'view.camera': { ...HOME } }) } }));
  return [rowNode(t('cam.title'), slider.node, element('div', { className: 'note', textContent: t('cam.note') }))];
}

const adjustRows = () => [
  element('div', { className: 'row' }, element('div', { className: 'note', textContent: t('adjust.help') }), controlOf(adjustButton())),
];

function aboutRows() {
  const line = (title, text) => element('div', { className: 'row' }, element('span', { textContent: title }), element('span', { textContent: text }));
  const version = line('Orcus SolarSystem WallpaperMachine', ''), running = line(t('about.status'), '');
  painters.push(() => {
    version.lastChild.textContent = status ? t('about.version', status.version) : '';
    running.lastChild.textContent = status?.status ?? '';
  });
  const links = [['source.horizons', 'about.horizons'], ['source.ssd', 'about.ssd'], ['source.nasaScience', 'about.nasa']].map(([linkId, text]) =>
    element('button', { type: 'button', textContent: `${t(text)} ↗`, title: t('link.open'), on: { click: () => command('link.open', { linkId }) } }));

  // 되돌릴 수 없으므로 한 번 더 누르게 한다.
  let asked = 0;
  const reset = element('button', { type: 'button', textContent: t('about.reset') });
  const calm = () => {
    asked = 0;
    reset.textContent = t('about.reset');
  };
  reset.addEventListener('click', () => {
    clearTimeout(asked);
    if (asked) {
      calm();
      command('settings.reset');
      return;
    }
    reset.textContent = t('about.resetAsk');
    asked = setTimeout(calm, ASK_MS);
  });
  return [
    version, running,
    element('div', { className: 'row' }, element('span', { textContent: t('about.sources') }), controlOf(...links)),
    element('div', { className: 'row' }, element('span'), controlOf(reset)),
  ];
}

const SPECIAL = { camera: cameraRows, adjust: adjustRows, about: aboutRows };

// ── 탭 ─────────────────────────────────────────────────────────────

function build() {
  const tabs = new Map();
  let index = 0;
  const open = id => {
    for (const [key, { tab, body }] of tabs) {
      tab.setAttribute('aria-selected', String(key === id));
      tab.tabIndex = key === id ? 0 : -1;
      body.hidden = key !== id;
    }
  };
  for (const { id, rows } of TABS) {
    const tab = element('button', { type: 'button', id: `tab-${id}`, textContent: t(`tab.${id}`), on: { click: () => open(id) } });
    tab.setAttribute('role', 'tab');
    let body = id === 'time' ? byId('page-time') : null;
    if (!body) {
      body = element('section', { id: `page-${id}` });
      body.setAttribute('role', 'tabpanel');
      body.setAttribute('aria-labelledby', tab.id);
      byId('pages').append(body);
    }
    body.append(...rows.flatMap(row => (row.key === null ? SPECIAL[row.kind]() : [settingRow(row, index++)])));
    byId('tabs').append(tab);
    tabs.set(id, { tab, body });
  }
  byId('tabs').addEventListener('keydown', e => {
    const step = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0;
    if (!step) return;
    const all = [...tabs.values()].map(x => x.tab), next = all[(all.indexOf(document.activeElement) + step + all.length) % all.length];
    next.click();
    next.focus();
  });
  time = createTimeControls(command, scrubber);
  open(TABS[0].id);
}

function paint() {
  if (!state.settings || !time) return;
  for (const painter of painters) painter(state.settings);
  time.applySettings(state.settings);
  showTime();
}

function showTime() {
  if (!time || !state.settings) return;
  const now = state.now(), { settings } = state;
  setText(byId('time-text'), clockText(now.utcMs, { zone: settings['display.timeZone'], format: settings['display.clockFormat'], seconds: settings['display.showSeconds'] }));
  const badge = byId('time-mode');
  setText(badge, t(now.live ? 'hud.live' : 'hud.sim'));
  setClass(badge, now.live ? 'badge' : 'badge sim');
  time.setTime(now, scrubber.active);
}
setInterval(showTime, 250);

document.addEventListener('keydown', e => {
  if (e.key === 'Escape') command('settings.close');
});

page.listen({
  'host.hello'({ locale }) {
    const before = getLocale();
    useLocale(locale);
    if (time && before !== getLocale()) location.reload();
    if (!time) build();
  },
  'host.settings.sync'({ settings, locale }) {
    if (useLocale(locale)) {
      location.reload(); // 말이 바뀌면 처음부터 다시 만든다
      return;
    }
    state.setSettings(settings);
    applyAppearance(settings);
    paint();
  },
  'host.time.sync'(payload) {
    if (scrubber.active) return;
    state.setTime(payload);
    showTime();
  },
  'host.app.status'(payload) {
    status = payload;
    paint();
  },
  'host.toast'({ messageKey }) {
    const node = byId('toast');
    node.textContent = t(`toast.${messageKey}`);
    node.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { node.hidden = true; }, TOAST_MS);
  },
  'host.lifecycle'() {},
});

page.ready();
