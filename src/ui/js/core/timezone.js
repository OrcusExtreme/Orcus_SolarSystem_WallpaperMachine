// 표시 시간대. 계산은 언제나 UTC로 하고, 읽고 적는 자리에서만 바꾼다.
import { dateText } from './format.js';
import { getLocale, t } from './i18n.js';

const MINUTE_MS = 60000;

/** 서머타임이 없고 이름이 정해진 시간대. 과거의 법령 변경은 따르지 않고 지금의 시차를 쓴다. */
const FIXED = { UTC: [0, 'UTC'], 'Asia/Seoul': [540, 'KST'] };

const formats = new Map();

function intlOffset(zone, utcMs) {
  if (!formats.has(zone)) {
    let format = null;
    try {
      format = new Intl.DateTimeFormat('en-US', {
        timeZone: zone, hourCycle: 'h23', year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric', second: 'numeric',
      });
    } catch {
      // 없는 시간대다. Windows 설정을 따른다.
    }
    formats.set(zone, format);
  }
  const format = formats.get(zone);
  if (!format) return null;
  const part = Object.fromEntries(format.formatToParts(new Date(utcMs)).map(p => [p.type, Number(p.value)]));
  return Math.round((Date.UTC(part.year, part.month - 1, part.day, part.hour, part.minute, part.second) - utcMs) / MINUTE_MS);
}

/** UTC에 더할 분. @param zone 설정 display.timeZone */
export function offsetMinutes(zone, utcMs) {
  if (Object.hasOwn(FIXED, zone)) return FIXED[zone][0];
  return (zone === 'auto' ? null : intlOffset(zone, utcMs)) ?? -new Date(utcMs).getTimezoneOffset();
}

export function zoneLabel(zone, utcMs) {
  if (Object.hasOwn(FIXED, zone)) return FIXED[zone][1];
  const minutes = offsetMinutes(zone, utcMs), abs = Math.abs(minutes), pad = n => String(n).padStart(2, '0');
  return minutes === 0 ? 'UTC' : `UTC${minutes < 0 ? '−' : '+'}${pad(Math.floor(abs / 60))}:${pad(abs % 60)}`;
}

/** 그 시간대의 벽시계. */
export function wallClock(utcMs, zone) {
  const d = new Date(utcMs + offsetMinutes(zone, utcMs) * MINUTE_MS);
  return { year: d.getUTCFullYear(), month: d.getUTCMonth() + 1, day: d.getUTCDate(), hour: d.getUTCHours(), minute: d.getUTCMinutes(), second: d.getUTCSeconds() };
}

/** @param options {zone, format: '24h' | '12h', seconds} */
export function clockText(utcMs, { zone, format, seconds }) {
  const c = wallClock(utcMs, zone), pad = n => String(n).padStart(2, '0');
  const tail = `:${pad(c.minute)}${seconds ? `:${pad(c.second)}` : ''}`;
  let time = pad(c.hour) + tail;
  if (format === '12h') {
    const half = t(c.hour < 12 ? 'clock.am' : 'clock.pm'), hour = `${c.hour % 12 || 12}${tail}`;
    time = getLocale() === 'en' ? `${hour} ${half}` : `${half} ${hour}`;
  }
  return `${dateText(c)} ${time} ${zoneLabel(zone, utcMs)}`;
}

/** 날짜와 시각 입력란에 넣을 값 */
export function inputValues(utcMs, zone) {
  const c = wallClock(utcMs, zone), pad = n => String(n).padStart(2, '0');
  return { date: `${String(c.year).padStart(4, '0')}-${pad(c.month)}-${pad(c.day)}`, time: `${pad(c.hour)}:${pad(c.minute)}:${pad(c.second)}` };
}

/** 입력란의 값을 UTC로. 잘못 적었으면 null. @param time 비어 있으면 0시 */
export function parseInput(date, time, zone) {
  const d = /^(\d{4})-(\d{2})-(\d{2})$/.exec(date), c = /^(\d{2}):(\d{2})(?::(\d{2}))?$/.exec(time || '00:00');
  if (!d || !c) return null;
  const wall = Date.UTC(Number(d[1]), Number(d[2]) - 1, Number(d[3]), Number(c[1]), Number(c[2]), Number(c[3] ?? 0));
  if (!Number.isFinite(wall)) return null;
  // 시차는 그 시각의 값이어야 하므로 한 번 더 맞춘다.
  const first = wall - offsetMinutes(zone, wall) * MINUTE_MS;
  return wall - offsetMinutes(zone, first) * MINUTE_MS;
}
