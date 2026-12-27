// 표시용 문자열. 값이 없으면 숨기거나 0으로 두지 않고 모른다고 적는다.
import { getLocale, t, UNKNOWN } from './i18n.js';
import { AU_KM } from './orbit.js';

export { UNKNOWN };

export const isNumber = v => typeof v === 'number' && Number.isFinite(v);

export function groupThousands(text) {
  const [whole, fraction] = text.split('.');
  const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  return fraction === undefined ? grouped : `${grouped}.${fraction}`;
}

/** 고정 소수. 단위는 값이 있을 때만 붙는다. */
export function fixed(value, digits, unit = '') {
  return isNumber(value) ? groupThousands(value.toFixed(digits)) + unit : UNKNOWN;
}

/** 유효 숫자 기준. 원 자료의 자릿수를 넘겨 정밀해 보이지 않게 한다. */
export function significant(value, digits, unit = '') {
  if (!isNumber(value)) return UNKNOWN;
  if (value === 0) return `0${unit}`;
  const decimals = Math.max(0, digits - 1 - Math.floor(Math.log10(Math.abs(value))));
  return groupThousands(String(Number(value.toFixed(Math.min(decimals, 12))))) + unit;
}

const SUPERSCRIPT = '⁰¹²³⁴⁵⁶⁷⁸⁹';

export function scientific(value, digits, unit = '') {
  if (!isNumber(value)) return UNKNOWN;
  if (value === 0) return `0${unit}`;
  let exponent = Math.floor(Math.log10(Math.abs(value)));
  let mantissa = (value / Math.pow(10, exponent)).toFixed(digits - 1);
  if (Math.abs(Number(mantissa)) >= 10) {
    exponent++;
    mantissa = (value / Math.pow(10, exponent)).toFixed(digits - 1);
  }
  const power = String(Math.abs(exponent)).split('').map(c => SUPERSCRIPT[Number(c)]).join('');
  return `${mantissa} × 10${exponent < 0 ? '⁻' : ''}${power}${unit}`;
}

/** 거리[AU]를 km로. 근사 자료면 유효 숫자를 4자리로 줄이고 '약'을 붙인다. */
export function kilometres(au, approximate) {
  if (!isNumber(au)) return UNKNOWN;
  const km = au * AU_KM;
  if (!approximate) return `${groupThousands(km.toFixed(0))} km`;
  const unit = Math.pow(10, Math.max(0, Math.floor(Math.log10(Math.max(km, 1))) - 3));
  return t('approx', `${groupThousands((Math.round(km / unit) * unit).toFixed(0))} km`);
}

/** 빛이 가는 시간. 큰 단위 두 개까지만 적고, 적지 않는 단위는 반올림한다. */
export function duration(seconds) {
  if (!isNumber(seconds)) return UNKNOWN;
  let total = Math.round(seconds);
  if (total >= 3600) total = Math.round(total / 60) * 60;
  if (total >= 86400) total = Math.round(total / 3600) * 3600;
  const d = Math.floor(total / 86400), h = Math.floor(total / 3600) % 24, m = Math.floor(total / 60) % 60, s = total % 60;
  if (d > 0) return h ? t('dur.dh', d, h) : t('dur.d', d);
  if (h > 0) return m ? t('dur.hm', h, m) : t('dur.h', h);
  if (m > 0) return s ? t('dur.ms', m, s) : t('dur.m', m);
  return t('dur.s', seconds > 0 && seconds < 10 ? seconds.toFixed(1) : s);
}

/** 자전·공전 주기 [일]. 음수는 역행이다. */
export function period(days) {
  if (!isNumber(days)) return UNKNOWN;
  const abs = Math.abs(days);
  const text = abs >= 1000 ? t('per.y', significant(abs / 365.25, 4)) : abs >= 2 ? t('per.d', significant(abs, 4)) : t('per.h', significant(abs * 24, 4));
  return days < 0 ? t('per.retro', text) : text;
}

/** 국문 이름의 출처가 없으면 라틴명만 보여 준다. */
export function constellationName(name) {
  if (!name) return UNKNOWN;
  return name.ko && getLocale() === 'ko' ? `${name.ko} (${name.la})` : name.la;
}

export function dateText(d) {
  const pad = v => String(v).padStart(2, '0');
  return `${d.year}-${pad(d.month)}-${pad(d.day)}`;
}
