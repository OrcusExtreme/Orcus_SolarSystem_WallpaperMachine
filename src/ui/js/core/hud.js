// HUD의 축척 문구.
import { fixed, significant } from './format.js';

const LAWS = { linear: '실제 선형', piecewise: '가독성 압축', log: '로그 압축', power: '거듭제곱 압축' };

const zoomText = zoom => (zoom >= 10 ? zoom.toFixed(0) : String(Number(zoom.toFixed(1))));

/** @param auPx 선형일 때 1 AU의 길이 [px] */
export function distanceText(law, auPx, zoom) {
  const scale = law === 'linear' ? ` · 1 AU = ${auPx >= 100 ? fixed(auPx, 0) : significant(auPx, 3)}px` : ' (비선형)';
  return `거리: ${LAWS[law]}${scale} · 확대 ${zoomText(zoom)}×`;
}

export function sizeText(sizing) {
  if (sizing.exact) return '행성 크기: 실제 1× · 작은 천체는 점으로 표시';
  const factor = sizing.multiplier === null
    ? `지구 반지름 ${significant(sizing.earthPx, 2)}px`
    : `실제의 약 ${significant(Number(sizing.multiplier.toPrecision(2)), 2)}배`;
  return `행성 크기: 상호 비율 유지 · ${factor}`;
}
