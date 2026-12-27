// 하단 조작 막대. 설정은 Host에 저장을 요청하고, 화면은 Host가 확정해 보낸 값으로만 바꾼다.
import { MAX_UTC_MS, MIN_UTC_MS } from '../core/model.js';
import { byId, element } from './dom.js';

const MODES = [['topdown', '탑다운'], ['tilt', '틸트']];
const LAWS = [['linear', '실제 선형'], ['piecewise', '가독성 압축']];
/** 행성 크기. 어느 값이든 행성끼리의 비율은 같다. */
const SIZES = [['true', '실제 1× (점)'], [50, '50%'], [100, '100%'], [150, '150%'], [200, '200%'], [300, '300%']];

const TOGGLES = [
  ['layers.orbits', '궤도선'], ['layers.dwarfPlanets', '왜소행성'], ['layers.candidates', '왜소행성 후보'],
  ['layers.asteroidBelt', '소행성대'], ['layers.kuiperBelt', '카이퍼벨트'], ['layers.grid', '거리 격자'],
  ['layers.sunTrueSize', '실제 태양 비율 비교'],
];

const CHOICES = [
  ['layers.labels', '이름', [['auto', '자동'], ['all', '모두'], ['none', '끔']]],
  ['layers.moons', '위성', [['selected', '선택한 천체'], ['always', '항상'], ['off', '끔']]],
];

/** 실제 1초 동안 흐르는 시간 [s]. SimRate와 같은 값이어야 Host가 받는다. */
export const SPEEDS = [
  [1, '실시간'], [60, '1분/초'], [3600, '1시간/초'], [86400, '1일/초'], [604800, '1주/초'], [2629800, '1개월/초'], [31557600, '1년/초'],
];

const STEPS = [
  ['year', -1, '−1년'], ['month', -1, '−1월'], ['day', -1, '−1일'], ['day', 1, '+1일'], ['month', 1, '+1월'], ['year', 1, '+1년'],
];

const DAY_MS = 86400000;
const YEAR_MS = 365.2425 * DAY_MS;

/**
 * @param host {patch(settings), command(name, args)}
 * @param scrub {move(utcMs), end(utcMs)} 슬라이더를 끄는 동안과 놓았을 때
 * @param camera {zoom(factor), home()}
 */
export function createControls(host, scrub, onSelect, camera) {
  const pressed = new Map(); // 단추 → 눌린 것으로 볼 설정 값
  const button = (label, patch) => {
    const node = element('button', { type: 'button', textContent: label, aria: { pressed: false }, on: { click: () => host.patch(patch) } });
    pressed.set(node, patch);
    return node;
  };
  byId('modes').append(...MODES.map(([id, label]) => button(label, { 'view.mode': id })));
  byId('laws').append(...LAWS.map(([id, label]) => button(label, { 'view.scaleLaw': id })));
  const inner = button('내태양계 선형', { 'view.preset': 'inner', 'view.scaleLaw': 'linear' });
  inner.addEventListener('click', () => camera.home()); // 이미 이 설정이면 확대만 되돌린다.
  byId('laws').after(inner);

  byId('zoom-out').addEventListener('click', () => camera.zoom(1 / 1.5));
  byId('zoom-in').addEventListener('click', () => camera.zoom(1.5));
  byId('zoom-fit').addEventListener('click', () => camera.home());

  const inputs = [];
  const size = byId('body-size');
  size.append(...SIZES.map(([, label], i) => element('option', { value: String(i), textContent: label })));
  size.addEventListener('change', () => host.patch({ 'view.bodySize': SIZES[Number(size.value)][0] }));
  inputs.push(s => { size.value = String(SIZES.findIndex(([value]) => value === s['view.bodySize'])); });

  for (const [key, label] of TOGGLES) {
    const box = element('input', { type: 'checkbox', on: { change: () => host.patch({ [key]: box.checked }) } });
    inputs.push(s => { box.checked = s[key]; });
    byId('layer-list').append(element('label', {}, label, box));
  }
  for (const [key, label, options] of CHOICES) {
    const select = element('select', { on: { change: () => host.patch({ [key]: select.value }) } },
      ...options.map(([value, name]) => element('option', { value, textContent: name })));
    inputs.push(s => { select.value = s[key]; });
    byId('layer-list').append(element('label', {}, label, select));
  }

  const speed = byId('speed');
  speed.append(...SPEEDS.map(([value, label]) => element('option', { value: String(value), textContent: label })));
  speed.value = '86400';
  let rate = 0;
  const play = direction => host.command('time.play', { rate: direction * Number(speed.value) });
  byId('play').addEventListener('click', () => play(1));
  byId('play-back').addEventListener('click', () => play(-1));
  byId('pause').addEventListener('click', () => host.command('time.pause'));
  byId('now').addEventListener('click', () => host.command('time.reset'));
  speed.addEventListener('change', () => { if (rate !== 0) play(Math.sign(rate)); });
  byId('steps').append(...STEPS.map(([unit, count, label]) =>
    element('button', { type: 'button', textContent: label, on: { click: () => host.command('time.step', { unit, count }) } })));

  const clampUtc = ms => Math.min(MAX_UTC_MS, Math.max(MIN_UTC_MS, Math.round(ms)));
  const date = byId('date'), year = byId('year'), fine = byId('fine');
  date.addEventListener('change', () => {
    const ms = Date.parse(`${date.value}T00:00:00Z`);
    if (Number.isFinite(ms)) scrub.end(clampUtc(ms));
  });

  // 연도 슬라이더는 절대 시각, 미세 슬라이더는 잡은 순간의 시각에서 ±365일이고 놓으면 가운데로 돌아온다.
  let current = 0, base = 0;
  const yearTarget = () => clampUtc(Date.UTC(1900, 0, 1) + (Number(year.value) - 1900) * YEAR_MS);
  year.addEventListener('input', () => scrub.move(yearTarget()));
  year.addEventListener('change', () => scrub.end(yearTarget()));
  const beginFine = () => { if (Number(fine.value) === 0) base = current; };
  fine.addEventListener('pointerdown', beginFine);
  fine.addEventListener('keydown', beginFine);
  fine.addEventListener('input', () => scrub.move(clampUtc(base + Number(fine.value) * DAY_MS)));
  fine.addEventListener('change', () => {
    scrub.end(clampUtc(base + Number(fine.value) * DAY_MS));
    fine.value = '0';
  });

  const bodySelect = byId('body-select');
  bodySelect.addEventListener('change', () => onSelect(bodySelect.value || null));

  return {
    setCatalog(catalog) {
      byId('presets').replaceChildren(...catalog.scale.presets.map(p => button(p.nameKo, { 'view.preset': p.id })));
      bodySelect.replaceChildren(
        element('option', { value: '', textContent: '선택 안 함' }),
        ...catalog.bodies.map(b => element('option', { value: b.id, textContent: `${b.nameKo} (${b.nameEn})` })),
        ...catalog.moons.map(m => element('option', { value: m.id, textContent: `위성 ${m.nameKo} (${m.nameEn})` })));
    },
    applySettings(settings) {
      for (const [node, patch] of pressed) node.setAttribute('aria-pressed', String(Object.entries(patch).every(([key, value]) => settings[key] === value)));
      for (const apply of inputs) apply(settings);
    },
    setSelected(id) {
      bodySelect.value = id ?? '';
    },
    /** @param dragging 슬라이더를 끄는 중이면 슬라이더 값을 되돌려 쓰지 않는다 */
    setTime(time, dragging) {
      current = time.utcMs;
      rate = time.live ? 0 : time.rate;
      byId('play').setAttribute('aria-pressed', String(!time.live && time.rate > 0));
      byId('play-back').setAttribute('aria-pressed', String(!time.live && time.rate < 0));
      byId('pause').setAttribute('aria-pressed', String(!time.live && time.rate === 0));
      byId('now').setAttribute('aria-pressed', String(time.live));
      if (dragging) return;
      year.value = String(1900 + (time.utcMs - Date.UTC(1900, 0, 1)) / YEAR_MS);
      if (document.activeElement !== date) date.value = new Date(time.utcMs).toISOString().slice(0, 10);
    },
  };
}
