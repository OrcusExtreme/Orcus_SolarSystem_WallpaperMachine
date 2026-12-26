// 상태 벡터에서 계산하는 실시간 값(계획서 §5.7). 입력은 모두 태양 중심 황도 J2000.
import { AU_KM, osculatingEllipse } from './orbit.js';

/** 1 AU를 빛이 가는 시간 [s] */
export const LIGHT_SECONDS_PER_AU = 499.0047838;
const KM_S_PER_AU_DAY = AU_KM / 86400;
const DEG = 180 / Math.PI;
const OBLIQUITY = 23.4392911 / DEG;
const J2000 = 2451545;
const B1875 = 2405889.25855;

const clampUnit = v => Math.min(1, Math.max(-1, v));
const wrap360 = v => ((v % 360) + 360) % 360;
const length = v => Math.sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

/**
 * @param state 천체의 상태. 태양이면 원점.
 * @param earth 지구의 상태. 모르면 null.
 * @param options isEarth, isSun, mu(접촉 궤도 계산용 GM. 태양을 직접 돌지 않으면 null)
 */
export function computeTelemetry(state, earth, jdTdb, { isEarth = false, isSun = false, mu = null } = {}) {
  const sunAu = length(state);
  const t = {
    sunAu: isSun ? null : sunAu,
    sunLightSeconds: isSun ? null : sunAu * LIGHT_SECONDS_PER_AU,
    speedKmS: isSun ? null : Math.sqrt(state.vx * state.vx + state.vy * state.vy + state.vz * state.vz) * KM_S_PER_AU_DAY,
    position: isSun ? null : { x: state.x, y: state.y, z: state.z },
    eclipticLonDeg: isSun ? null : wrap360(Math.atan2(state.y, state.x) * DEG),
    eclipticLatDeg: isSun || sunAu === 0 ? null : Math.asin(clampUnit(state.z / sunAu)) * DEG,
    earthAu: null, earthLightSeconds: null, raDeg: null, decDeg: null, elongationDeg: null, orbit: null,
  };

  if (earth && !isEarth) {
    const g = { x: state.x - earth.x, y: state.y - earth.y, z: state.z - earth.z };
    const distance = length(g);
    t.earthAu = distance;
    t.earthLightSeconds = distance * LIGHT_SECONDS_PER_AU;
    const ey = g.y * Math.cos(OBLIQUITY) - g.z * Math.sin(OBLIQUITY);
    const ez = g.y * Math.sin(OBLIQUITY) + g.z * Math.cos(OBLIQUITY);
    t.raDeg = wrap360(Math.atan2(ey, g.x) * DEG);
    t.decDeg = Math.asin(clampUnit(ez / distance)) * DEG;
    if (!isSun)
      t.elongationDeg = Math.acos(clampUnit(-(earth.x * g.x + earth.y * g.y + earth.z * g.z) / (length(earth) * distance))) * DEG;
  }

  if (!isSun && mu) {
    const o = osculatingEllipse(state, mu);
    if (o) {
      t.orbit = {
        ...o,
        progress: o.meanAnomaly / (2 * Math.PI),
        nextPerihelionJd: jdTdb + (2 * Math.PI - o.meanAnomaly) / o.n,
      };
    }
  }
  return t;
}

/** J2000 적도 좌표를 경계표의 기준 시점 B1875.0으로 옮긴다(IAU 1976 세차). */
export function precessToB1875(raDeg, decDeg) {
  const t = (B1875 - J2000) / 36525, arcsec = 1 / 3600 / DEG;
  const zeta = (2306.2181 * t + 0.30188 * t * t + 0.017998 * t * t * t) * arcsec;
  const z = (2306.2181 * t + 1.09468 * t * t + 0.018203 * t * t * t) * arcsec;
  const theta = (2004.3109 * t - 0.42665 * t * t - 0.041833 * t * t * t) * arcsec;
  const ra = raDeg / DEG + zeta, dec = decDeg / DEG;
  const a = Math.cos(dec) * Math.sin(ra);
  const b = Math.cos(theta) * Math.cos(dec) * Math.cos(ra) - Math.sin(theta) * Math.sin(dec);
  const c = Math.sin(theta) * Math.cos(dec) * Math.cos(ra) + Math.cos(theta) * Math.sin(dec);
  return { raDeg: wrap360((Math.atan2(a, b) + z) * DEG), decDeg: Math.asin(clampUnit(c)) * DEG };
}

/**
 * IAU 경계(Roman 1987)로 별자리를 찾는다. 위에서부터 처음 맞는 구간이 답이다.
 * @param boundaries [적경 시작 h, 적경 끝 h, 적위 하한 deg, 약어][]
 */
export function constellationAt(raDeg, decDeg, boundaries) {
  const at = precessToB1875(raDeg, decDeg), hours = at.raDeg / 15;
  for (const [from, to, dec, name] of boundaries) if (at.decDeg >= dec && hours >= from && hours < to) return name;
  return null;
}

/** 율리우스일(UTC로 취급) → {year, month, day}. 표시용이라 하루 미만은 버린다. */
export function calendarDate(jd) {
  const date = new Date(Math.round((jd - 2440587.5) * 86400000));
  return { year: date.getUTCFullYear(), month: date.getUTCMonth() + 1, day: date.getUTCDate() };
}
