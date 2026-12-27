// 하단 조작 막대. 설정은 Host에 저장을 요청하고, 화면은 Host가 확정해 보낸 값으로만 바꾼다.
import { fullNameOf, t } from '../core/i18n.js';
import { byId, element } from './dom.js';
import { createTimeControls } from './time-controls.js';

const MODES = ['topdown', 'tilt'];
const LAWS = ['linear', 'piecewise'];
/** 행성 크기. 어느 값이든 행성끼리의 비율은 같다. */
const SIZES = ['true', 50, 100, 150, 200, 300];

const TOGGLES = [
  ['layers.orbits', 'set.layers.orbits'], ['layers.dwarfPlanets', 'set.layers.dwarfPlanets'], ['layers.candidates', 'set.layers.candidates'],
  ['layers.asteroidBelt', 'set.layers.asteroidBelt'], ['layers.kuiperBelt', 'set.layers.kuiperBelt'], ['layers.grid', 'set.layers.grid'],
  ['layers.sunTrueSize', 'ctl.sunTrue'],
];

const CHOICES = [
  ['layers.labels', 'set.layers.labels', ['auto', 'all', 'none']],
  ['layers.moons', 'set.layers.moons', ['selected', 'always', 'off']],
];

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
  byId('modes').append(...MODES.map(id => button(t(`mode.${id}`), { 'view.mode': id })));
  byId('laws').append(...LAWS.map(id => button(t(`law.${id}`), { 'view.scaleLaw': id })));
  const inner = button(t('ctl.innerLinear'), { 'view.preset': 'inner', 'view.scaleLaw': 'linear' });
  inner.addEventListener('click', () => camera.home()); // 이미 이 설정이면 확대만 되돌린다.
  byId('laws').after(inner);

  byId('zoom-out').addEventListener('click', () => camera.zoom(1 / 1.5));
  byId('zoom-in').addEventListener('click', () => camera.zoom(1.5));
  byId('zoom-fit').addEventListener('click', () => camera.home());

  const inputs = [];
  const size = byId('body-size');
  size.append(...SIZES.map((value, i) => element('option', { value: String(i), textContent: value === 'true' ? t('size.true') : `${value}%` })));
  size.addEventListener('change', () => host.patch({ 'view.bodySize': SIZES[Number(size.value)] }));
  inputs.push(s => { size.value = String(SIZES.indexOf(s['view.bodySize'])); });

  for (const [key, label] of TOGGLES) {
    const box = element('input', { type: 'checkbox', on: { change: () => host.patch({ [key]: box.checked }) } });
    inputs.push(s => { box.checked = s[key]; });
    byId('layer-list').append(element('label', {}, t(label), box));
  }
  for (const [key, label, options] of CHOICES) {
    const select = element('select', { on: { change: () => host.patch({ [key]: select.value }) } },
      ...options.map(value => element('option', { value, textContent: t(`choice.${value}`) })));
    inputs.push(s => { select.value = s[key]; });
    byId('layer-list').append(element('label', {}, t(label), select));
  }

  const time = createTimeControls(host.command, scrub);
  const bodySelect = byId('body-select');
  bodySelect.addEventListener('change', () => onSelect(bodySelect.value || null));

  return {
    setCatalog(catalog) {
      byId('presets').replaceChildren(...catalog.scale.presets.map(p => button(t(`preset.${p.id}`), { 'view.preset': p.id })));
      bodySelect.replaceChildren(
        element('option', { value: '', textContent: t('ctl.noBody') }),
        ...catalog.bodies.map(b => element('option', { value: b.id, textContent: fullNameOf(b) })),
        ...catalog.moons.map(m => element('option', { value: m.id, textContent: t('ctl.moon', fullNameOf(m)) })));
    },
    applySettings(settings) {
      for (const [node, patch] of pressed) node.setAttribute('aria-pressed', String(Object.entries(patch).every(([key, value]) => settings[key] === value)));
      for (const apply of inputs) apply(settings);
      time.applySettings(settings);
    },
    setSelected(id) {
      bodySelect.value = id ?? '';
    },
    setTime: time.setTime,
  };
}
