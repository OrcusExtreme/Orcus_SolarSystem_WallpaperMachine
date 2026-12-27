// 설정 창의 항목. 키, 값, 범위는 settings.schema.json과 같아야 한다(시험이 확인한다). 실제 검증은 Host가 한다.
// 아직 동작하지 않는 설정(render.quality 등)은 넣지 않는다.

const choice = (key, options, extra = {}) => ({ key, kind: 'choice', options, ...extra });
const toggle = (key, extra = {}) => ({ key, kind: 'toggle', ...extra });
const range = (key, min, max, step, unit, extra = {}) => ({ key, kind: 'range', min, max, step, unit, ...extra });
/** @param kind 페이지가 직접 만드는 항목 */
const special = kind => ({ key: null, kind });

/** note: 항목 밑에 적는 설명의 열쇠. 지정하지 않으면 'set.<키>.note'가 있을 때만 적는다. */
export const TABS = [
  {
    id: 'view',
    rows: [
      choice('view.preset', [['inner', 'preset.inner'], ['planets8', 'preset.planets8'], ['kuiper', 'preset.kuiper'], ['deep', 'preset.deep']]),
      choice('view.scaleLaw', [['linear', 'law.linear'], ['piecewise', 'law.piecewise']]),
      choice('view.bodySize', [['true', 'size.true'], [50, '50%'], [100, '100%'], [150, '150%'], [200, '200%'], [300, '300%']]),
      toggle('layers.sunTrueSize'),
      choice('view.mode', [['topdown', 'mode.topdown'], ['tilt', 'mode.tilt']]),
      range('view.tiltElevationDeg', 20, 60, 1, 'unit.deg'),
      range('layout.scale', 0.5, 1.5, 0.05, 'unit.times'),
      special('camera'),
      choice('layout.monitors', [['primary', 'mon.primary'], ['all', 'mon.all'], ['span', 'mon.span']]),
    ],
  },
  {
    id: 'layers',
    rows: [
      toggle('layers.orbits'),
      choice('render.palette', [['default', 'pal.default'], ['colorblind', 'pal.colorblind']]),
      toggle('layers.dwarfPlanets'),
      toggle('layers.candidates'),
      choice('layers.moons', [['selected', 'choice.selected'], ['always', 'choice.always'], ['off', 'choice.off']]),
      choice('layers.labels', [['auto', 'choice.auto'], ['all', 'choice.all'], ['none', 'choice.none']]),
      toggle('layers.asteroidBelt'),
      toggle('layers.kuiperBelt', { note: 'set.layers.beltNote' }),
      toggle('layers.grid'),
      toggle('layers.hud'),
      range('render.brightness', 40, 100, 5, 'unit.percent'),
      range('render.iconDim', 0, 60, 5, 'unit.percent'),
      choice('layout.iconAvoidance', [['bands', 'avoid.bands'], ['off', 'avoid.off']]),
    ],
  },
  {
    id: 'time', // 시간 이동은 페이지에 있다. 아래 항목은 그 밑에 붙는다.
    rows: [
      toggle('time.simAutoReturn'),
      choice('display.timeZone', [['auto', 'tz.auto'], ['Asia/Seoul', 'tz.kst'], ['UTC', 'tz.utc']]),
      choice('display.clockFormat', [['24h', 'clk.24h'], ['12h', 'clk.12h']]),
      toggle('display.showSeconds'),
    ],
  },
  {
    id: 'input',
    rows: [
      special('adjust'),
      choice('interaction.adjustHotkey', [['ctrl+alt+z', 'Ctrl+Alt+Z'], ['ctrl+alt+v', 'Ctrl+Alt+V'], ['ctrl+alt+f9', 'Ctrl+Alt+F9'], ['none', 'choice.none']], { status: 'hotkey' }),
      toggle('interaction.desktopZoom'),
      toggle('interaction.enabled'),
      range('interaction.hoverDelayMs', 0, 1000, 10, 'unit.ms'),
      choice('interaction.modifierKey', [['none', 'key.none'], ['alt', 'Alt'], ['ctrl', 'Ctrl']]),
      toggle('interaction.hoverRequiresDesktopForeground'),
    ],
  },
  {
    id: 'power',
    rows: [
      choice('render.fpsCap', [[30, '30 FPS'], [60, '60 FPS'], ['display', 'fps.display']]),
      choice('policy.batteryFpsCap', [[15, '15 FPS'], [30, '30 FPS'], [60, '60 FPS']]),
      toggle('policy.fullscreenSuspend'),
      range('policy.deepSleepMinutes', 0, 60, 1, 'unit.min', { zero: 'unit.off' }),
    ],
  },
  {
    id: 'general',
    rows: [
      choice('general.language', [['auto', 'lang.auto'], ['ko', 'lang.ko'], ['en', 'lang.en']]),
      toggle('general.autostart', { note: 'auto.note', status: 'autostart' }),
      toggle('data.fetchEnabled'),
      toggle('data.meteredFetch'),
      range('a11y.textScale', 90, 150, 5, 'unit.percent'),
      choice('a11y.highContrast', [['auto', 'choice.auto'], ['on', 'choice.on'], ['off', 'choice.off']]),
      choice('a11y.reducedMotion', [['auto', 'choice.auto'], ['on', 'choice.on'], ['off', 'choice.off']]),
    ],
  },
  { id: 'about', rows: [special('about')] },
];
