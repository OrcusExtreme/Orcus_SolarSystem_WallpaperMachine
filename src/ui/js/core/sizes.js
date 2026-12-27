// 천체의 표시 크기. 반지름을 아는 천체끼리는 배율과 상관없이 실제 비율을 지킨다. 단위는 CSS px.
import { AU_KM } from './orbit.js';

/** 태양에서 가까운 순서와 궤도 긴반지름 [AU]. JPL 근사 요소 표 1(J2000). */
export const PLANETS = [
  ['mercury', 0.38709927], ['venus', 0.72333566], ['earth', 1.00000261], ['mars', 1.52371034],
  ['jupiter', 5.202887], ['saturn', 9.53667594], ['uranus', 19.18916464], ['neptune', 30.06992276],
];

/** 자동 크기에서 지구 반지름의 상한(확대하지 않았을 때). 확대하면 배율의 세제곱근만큼 늘어난다. */
export const AUTO_EARTH_PX = 6;
/** 이보다 작은 천체는 점으로 찍는다. 실제 1배에서는 거의 모두 점이므로 조금 더 크게 찍어 궤도선과 구분한다. */
export const MIN_DOT_PX = 1, EXACT_DOT_PX = 1.5;

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

/** 지구 = 1. 반지름을 모르면 null. */
export function relativeRadius(radiusKm, earthKm) {
  return radiusKm > 0 ? radiusKm / earthKm : null;
}

/**
 * 지금 배치에서 쓸 크기 기준을 정한다.
 * 자동 크기(100%)는 이웃한 두 행성이 나란히 와도 닿지 않는 가장 큰 배율이다.
 * @param setting 설정 view.bodySize. 'true'면 거리와 같은 축척
 * @param zoom 확대 배율(rMaxPx에는 이미 들어 있다)
 * @returns {earthKm, earthPx, dotPx, exact, multiplier, sunPx, sunTruePx}. multiplier는 거리 축척에 대한 크기 배율이고, 선형이 아니면 null
 */
export function createSizing(bodies, scale, rMaxPx, setting, zoom = 1) {
  const km = id => bodies.find(b => b.id === id).physical.radiusKm;
  const earthKm = km('earth'), ratio = id => km(id) / earthKm, px = au => scale.fraction(au) * rMaxPx;

  let auto = AUTO_EARTH_PX * Math.cbrt(Math.max(1, zoom));
  for (let i = 1; i < PLANETS.length; i++) {
    const [inner, a] = PLANETS[i - 1], [outer, b] = PLANETS[i];
    if (b > scale.rMaxAu) break;
    auto = Math.min(auto, (px(b) - px(a)) / (ratio(inner) + ratio(outer)));
  }

  const trueEarthPx = (earthKm / AU_KM) * (rMaxPx / scale.rMaxAu), exact = setting === 'true';
  const earthPx = exact ? trueEarthPx : auto * setting / 100;
  const sunTruePx = ratio('sun') * earthPx;
  // 태양은 비율대로면 지구의 109배라 내행성을 덮는다. 수성 궤도의 절반 안쪽에 드는 코어로 따로 그린다.
  const sunPx = exact
    ? Math.max(2, sunTruePx)
    : clamp(px(PLANETS[0][1]) * 0.45, 2.5, Math.max(20, ratio('jupiter') * earthPx));
  return { earthKm, earthPx, dotPx: exact ? EXACT_DOT_PX : MIN_DOT_PX, exact, multiplier: scale.linear ? earthPx / trueEarthPx : null, sunPx, sunTruePx };
}

/**
 * @returns {drawn, known}. drawn은 그릴 반경. known이 false면 크기 자료가 없어 기본 표식을 찍는다는 뜻이다.
 */
export function visualRadius(kind, radiusKm, sizing) {
  if (kind === 'star') return { drawn: sizing.sunPx, known: true };
  const ratio = relativeRadius(radiusKm, sizing.earthKm);
  return ratio === null ? { drawn: sizing.dotPx, known: false } : { drawn: Math.max(sizing.dotPx, ratio * sizing.earthPx), known: true };
}
