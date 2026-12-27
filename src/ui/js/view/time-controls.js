// 시간 이동: 날짜와 시각 입력, 한 칸씩 이동, 재생, 슬라이더. 미리보기의 조작 막대와 설정 창이 함께 쓴다.
import { t } from '../core/i18n.js';
import { MAX_UTC_MS, MIN_UTC_MS } from '../core/model.js';
import { inputValues, parseInput, zoneLabel } from '../core/timezone.js';
import { byId, element } from './dom.js';

/** 실제 1초 동안 흐르는 시간 [s]. SimRate와 같은 값이어야 Host가 받는다. */
export const SPEEDS = [1, 60, 3600, 86400, 604800, 2629800, 31557600];

const STEPS = [['year', -1], ['month', -1], ['day', -1], ['day', 1], ['month', 1], ['year', 1]];

const DAY_MS = 86400000;
const YEAR_MS = 365.2425 * DAY_MS;

/**
 * @param command (name, args) => void
 * @param scrub {move(utcMs), end(utcMs)} 슬라이더를 끄는 동안과 놓았을 때
 */
export function createTimeControls(command, scrub) {
  const speed = byId('speed'), date = byId('date'), clock = byId('clock'), year = byId('year');
  let current = 0, rate = 0, zone = 'auto';

  speed.append(...SPEEDS.map(value => element('option', { value: String(value), textContent: t(`speed.${value}`) })));
  speed.value = '86400';
  const play = direction => command('time.play', { rate: direction * Number(speed.value) });
  byId('play').addEventListener('click', () => play(1));
  byId('play-back').addEventListener('click', () => play(-1));
  byId('pause').addEventListener('click', () => command('time.pause'));
  byId('now').addEventListener('click', () => command('time.reset'));
  speed.addEventListener('change', () => { if (rate !== 0) play(Math.sign(rate)); });
  byId('steps').append(...STEPS.map(([unit, count]) =>
    element('button', { type: 'button', textContent: t(`step.${unit}${count}`), on: { click: () => command('time.step', { unit, count }) } })));

  const clampUtc = ms => Math.min(MAX_UTC_MS, Math.max(MIN_UTC_MS, Math.round(ms)));
  const jump = () => {
    const utcMs = parseInput(date.value, clock.value, zone);
    if (utcMs !== null) scrub.end(clampUtc(utcMs));
  };
  date.addEventListener('change', jump);
  clock.addEventListener('change', jump);

  // 연도 슬라이더는 절대 시각이다.
  const yearTarget = () => clampUtc(Date.UTC(1900, 0, 1) + (Number(year.value) - 1900) * YEAR_MS);
  year.addEventListener('input', () => scrub.move(yearTarget()));
  year.addEventListener('change', () => scrub.end(yearTarget()));

  // 미세 슬라이더는 잡은 순간의 시각에서 잰 상대값이고, 놓으면 가운데로 돌아온다.
  for (const [slider, unitMs] of [[byId('fine'), DAY_MS], [byId('fine-day'), 60000]]) {
    let base = 0;
    const begin = () => { if (Number(slider.value) === 0) base = current; };
    const target = () => clampUtc(base + Number(slider.value) * unitMs);
    slider.addEventListener('pointerdown', begin);
    slider.addEventListener('keydown', begin);
    slider.addEventListener('input', () => scrub.move(target()));
    slider.addEventListener('change', () => {
      scrub.end(target());
      slider.value = '0';
    });
  }

  return {
    applySettings(settings) {
      zone = settings['display.timeZone'];
    },
    /** @param dragging 슬라이더를 끄는 중이면 슬라이더 값을 되돌려 쓰지 않는다 */
    setTime(time, dragging) {
      current = time.utcMs;
      rate = time.live ? 0 : time.rate;
      byId('play').setAttribute('aria-pressed', String(!time.live && time.rate > 0));
      byId('play-back').setAttribute('aria-pressed', String(!time.live && time.rate < 0));
      byId('pause').setAttribute('aria-pressed', String(!time.live && time.rate === 0));
      byId('now').setAttribute('aria-pressed', String(time.live));
      byId('time-zone').textContent = zoneLabel(zone, time.utcMs);
      if (dragging) return;
      year.value = String(1900 + (time.utcMs - Date.UTC(1900, 0, 1)) / YEAR_MS);
      const values = inputValues(time.utcMs, zone);
      if (document.activeElement !== date) date.value = values.date;
      if (document.activeElement !== clock) clock.value = values.time;
    },
  };
}

/**
 * 끄는 동안은 화면을 먼저 옮기고 Host에는 초당 25번까지만 알린다. 놓으면 마지막 값을 반드시 보낸다.
 * @param state createState의 결과
 * @param show () => void. 옮긴 시각을 화면에 그린다
 */
export function createScrubber(state, command, jdOfUtc, show) {
  const intervalMs = 40;
  let active = false, lastSent = 0;
  const to = (utcMs, done) => {
    const now = performance.now(), before = state.now();
    state.setTime({ mode: 'simulation', utcMs, jdTdb: before.jdTdb + jdOfUtc(utcMs) - jdOfUtc(before.utcMs), rate: 0 });
    if (done || now - lastSent >= intervalMs) {
      command('time.set', { utcMs });
      lastSent = now;
    }
    active = !done;
    show();
  };
  return {
    /** 끄는 중이면 Host의 응답을 화면에 쓰지 않는다. 놓을 때 보낸 마지막 값의 응답을 기다린다. */
    get active() { return active; },
    move: utcMs => to(utcMs, false),
    end: utcMs => to(utcMs, true),
  };
}
