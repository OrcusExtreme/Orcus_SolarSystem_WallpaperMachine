// 궤도와 표식의 색. 색각 이상 배려 팔레트는 Okabe-Ito 색이고, 색만으로 나누지 않도록 선 모양도 함께 바꾼다.

const SAFE = {
  mercury: ['#BBBBBB', []], venus: ['#E69F00', []], earth: ['#56B4E9', []], mars: ['#D55E00', []],
  jupiter: ['#F0E442', []], saturn: ['#CC79A7', []], uranus: ['#009E73', []], neptune: ['#0072B2', []],
};
/** 배경이 어두워 그대로 쓰면 거의 보이지 않는 색 */
const LIFTED = { neptune: '#3D9BD6' };
const SAFE_KIND = { star: '#FFD27A', dwarf_planet: '#E8ECF4', dwarf_candidate: '#A9B2C3' };

export function orbitColor(body, palette) {
  if (palette !== 'colorblind') return body.color;
  return LIFTED[body.id] ?? SAFE[body.id]?.[0] ?? SAFE_KIND[body.kind] ?? body.color;
}

const DASH = { dwarf_planet: [6, 4], dwarf_candidate: [2, 4] };
/** 이웃한 궤도가 색으로 헷갈려도 구분되게 하는 선 모양 */
const SAFE_DASH = { venus: [14, 4], mars: [8, 5], saturn: [14, 4, 2, 4], neptune: [8, 5] };

export function orbitDash(body, palette) {
  return DASH[body.kind] ?? (palette === 'colorblind' ? SAFE_DASH[body.id] ?? [] : []);
}
