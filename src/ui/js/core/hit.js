// 천체의 표시 크기, 히트 영역, 겹침 판별(계획서 §6.5, §4.8). 단위는 CSS px.

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

/** 고를 수 있는 반경. 그린 크기와 따로 정해, 1px짜리 점도 지름 32px 표적이 된다. */
export function hitRadius(kind, rendered) {
  return Math.max(kind === 'star' ? 20 : 16, rendered + 5);
}

const KIND_ORDER = { planet: 0, star: 1, dwarf_planet: 2, dwarf_candidate: 3, asteroid: 4, comet: 4, moon: 5, spacecraft: 6 };
const orderOf = kind => KIND_ORDER[kind] ?? 7;

const COINCIDENT_PX = 12;
const SCORE_TIE = 0.15;

/**
 * @param regions {id, kind, x, y, r}[]
 * @param selectedId 거리가 같으면 선택된 천체가 먼저다
 * @returns {hit, candidates, ambiguous}. candidates는 가까운 순서이고, ambiguous면 클릭할 때 목록을 띄운다.
 */
export function hitTest(regions, x, y, selectedId = null) {
  const candidates = [];
  for (const region of regions) {
    const distance = Math.hypot(region.x - x, region.y - y);
    if (distance <= region.r) candidates.push({ region, score: distance / region.r });
  }
  candidates.sort((a, b) =>
    a.score - b.score
    || (b.region.id === selectedId) - (a.region.id === selectedId)
    || orderOf(a.region.kind) - orderOf(b.region.kind)
    || (a.region.id < b.region.id ? -1 : 1));

  const [first, second] = candidates;
  const ambiguous = second !== undefined
    && (Math.hypot(first.region.x - second.region.x, first.region.y - second.region.y) < COINCIDENT_PX
      || second.score - first.score < SCORE_TIE);
  return { hit: first ? first.region.id : null, candidates: candidates.map(c => c.region.id), ambiguous };
}

const overlaps = (a, b) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
/** 두 사각형이 겹친 넓이 */
export const overlapArea = (a, b) =>
  Math.max(0, Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x)) * Math.max(0, Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y));
const inside = (a, bounds) => a.x >= bounds.x && a.y >= bounds.y && a.x + a.w <= bounds.x + bounds.w && a.y + a.h <= bounds.y + bounds.h;

/** 우, 우상, 우하, 좌, 좌상, 좌하, 상, 하 */
function labelSlots(item) {
  const { x, y, r, w, h } = item, g = r + 6, d = g * 0.75;
  return [
    { x: x + g, y: y - h / 2 }, { x: x + d, y: y - d - h }, { x: x + d, y: y + d },
    { x: x - g - w, y: y - h / 2 }, { x: x - d - w, y: y - d - h }, { x: x - d - w, y: y + d },
    { x: x - w / 2, y: y - g - h }, { x: x - w / 2, y: y + g },
  ].map(p => ({ ...p, w, h }));
}

/**
 * 라벨을 우선순위 순서로 놓는다. 자리가 없으면 숨긴다(호버하면 툴팁이 대신한다).
 * @param items {id, x, y, r, w, h}[] 우선순위 순서
 * @param previous Map<id, slot> 지난 배치. 떨리지 않게 같은 자리를 먼저 시도하고, 새 배치로 갱신한다.
 * @param showAll 겹쳐도 숨기지 않는다(layers.labels = all)
 * @param avoid 이름을 놓지 않을 사각형(바탕화면 아이콘)
 */
export function placeLabels(items, bounds, previous, showAll = false, avoid = []) {
  const placed = [], result = [];
  const bodies = items.map(i => ({ id: i.id, x: i.x - i.r, y: i.y - i.r, w: i.r * 2, h: i.r * 2 }));
  const next = new Map();
  for (const item of items) {
    const slots = labelSlots(item);
    const order = [...slots.keys()];
    const last = previous.get(item.id);
    if (last !== undefined) order.unshift(last);
    let slot = order.find(s =>
      inside(slots[s], bounds)
      && !avoid.some(a => overlaps(a, slots[s]))
      && !placed.some(p => overlaps(p, slots[s]))
      && !bodies.some(b => b.id !== item.id && overlaps(b, slots[s])));
    if (slot === undefined && showAll) slot = last ?? 0;
    if (slot === undefined) continue;
    placed.push(slots[slot]);
    next.set(item.id, slot);
    result.push({ id: item.id, x: slots[slot].x, y: slots[slot].y });
  }
  previous.clear();
  for (const [id, slot] of next) previous.set(id, slot);
  return result;
}

/**
 * 천체 옆 툴팁 위치. 우상 → 우하 → 좌상 → 좌하 → 상 → 하 가운데 영역 안에 들어가고 피할 곳과 겹치지 않는 첫 자리.
 * 그런 자리가 없으면 영역 안으로 민 것 가운데 피할 곳을 가장 적게 가리는 자리를 쓴다.
 * @param avoid 가리지 않을 사각형(바탕화면 아이콘)
 */
export function placeTooltip(anchor, size, bounds, avoid = []) {
  const g = anchor.r + 12;
  const options = [
    { x: anchor.x + g, y: anchor.y - size.h - 4 }, { x: anchor.x + g, y: anchor.y + 4 },
    { x: anchor.x - g - size.w, y: anchor.y - size.h - 4 }, { x: anchor.x - g - size.w, y: anchor.y + 4 },
    { x: anchor.x - size.w / 2, y: anchor.y - g - size.h }, { x: anchor.x - size.w / 2, y: anchor.y + g },
  ];
  const covered = o => avoid.reduce((sum, a) => sum + overlapArea({ ...o, ...size }, a), 0);
  const fit = options.find(o => inside({ ...o, ...size }, bounds) && covered(o) === 0);
  if (fit) return fit;
  const pushed = options.map(o => ({
    x: clamp(o.x, bounds.x, Math.max(bounds.x, bounds.x + bounds.w - size.w)),
    y: clamp(o.y, bounds.y, Math.max(bounds.y, bounds.y + bounds.h - size.h)),
  }));
  return pushed.reduce((best, o) => (covered(o) < covered(best) ? o : best));
}
