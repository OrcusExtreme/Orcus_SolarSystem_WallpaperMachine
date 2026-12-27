// 화면이 쓰는 상태: 표시 시각, 천체력 저장소, 표시할 천체. DOM을 쓰지 않는다.
import { heliocentricMu, moonMu, propagateState, sampleSegment } from './orbit.js';

/** Host가 허용하는 표시 범위(1900~2100년). */
export const MIN_UTC_MS = Date.UTC(1900, 0, 1);
export const MAX_UTC_MS = Date.UTC(2100, 11, 31, 23, 59, 59);
export const jdOfUtc = utcMs => 2440587.5 + utcMs / 86400000;

/** host.time.sync 사이의 시각을 단조 시계로 이어 간다. */
export function createClock() {
  let sync = { mode: 'realtime', utcMs: 0, jdTdb: 2451545, rate: 0 }, at = 0;
  return {
    apply(payload, nowMs) {
      sync = payload;
      at = nowMs;
    },
    read(nowMs) {
      const elapsed = (nowMs - at) * sync.rate;
      const utcMs = Math.min(MAX_UTC_MS, Math.max(MIN_UTC_MS, sync.utcMs + elapsed));
      return { live: sync.mode === 'realtime', rate: sync.rate, utcMs, jdTdb: sync.jdTdb + (utcMs - sync.utcMs) / 86400000 };
    },
  };
}

/** 천체별 최신 세그먼트. 범위를 벗어난 시각은 가장 가까운 끝에서 2체로 잇고, 새 구간을 요청하게 한다. */
export function createEphemerisStore(catalog) {
  const segments = new Map();
  const mu = new Map();
  for (const body of catalog.bodies) mu.set(body.id, heliocentricMu(body.physical.gmKm3S2));
  for (const moon of catalog.moons) mu.set(moon.id, moon.moon ? moonMu(moon.moon.aKm, moon.moon.periodD) : null);

  const covers = (s, jd) => jd >= s.jdStart && jd <= s.jdStart + s.stepDays * (s.n - 1);

  /** 세그먼트 중심 기준 상태. 위치 자료가 없는 천체(궤도 미확정 위성)는 null. */
  function relative(id, jd) {
    const s = segments.get(id);
    if (!s) return null;
    if (covers(s, jd)) return sampleSegment(s, jd);
    const end = s.jdStart + s.stepDays * (s.n - 1), edge = jd < s.jdStart ? s.jdStart : end;
    return propagateState(sampleSegment(s, edge), jd - edge, mu.get(id));
  }

  return {
    put: segment => segments.set(segment.bodyId, segment),
    get: id => segments.get(id) ?? null,
    muOf: id => mu.get(id) ?? null,
    relative,

    /** 태양 중심 상태. */
    heliocentric(id, jd) {
      if (id === 'sun') return { x: 0, y: 0, z: 0, vx: 0, vy: 0, vz: 0 };
      const own = relative(id, jd), center = segments.get(id)?.center;
      if (!own || center === 'sun') return own;
      const parent = relative(center, jd);
      if (!parent) return null;
      return {
        x: own.x + parent.x, y: own.y + parent.y, z: own.z + parent.z,
        vx: own.vx + parent.vx, vy: own.vy + parent.vy, vz: own.vz + parent.vz,
      };
    },

    /**
     * 새로 받아야 할 구간. 재생 중이면 진행 방향으로 더 받는다. 필요 없으면 null.
     * @param rate 실제 1초 동안 흐르는 시간 [s]
     */
    missingRange(ids, jd, rate) {
      // 2초 뒤에 볼 시각까지 덮여 있어야 한다. 표시 범위 밖은 요청하지 않는다.
      const next = Math.min(jdOfUtc(MAX_UTC_MS), Math.max(jdOfUtc(MIN_UTC_MS), jd + (rate * 2) / 86400));
      const bodies = ids.filter(id => {
        const s = segments.get(id);
        // 빠른 재생에서 위성의 촘촘한 표본은 도착하기 전에 지나간다. 멈출 때까지 2체로 잇는다.
        if (!s || (s.center !== 'sun' && Math.abs(rate) > 86400)) return false;
        return !(covers(s, jd) && covers(s, next));
      });
      if (bodies.length === 0) return null;
      const span = Math.max(730, Math.abs(rate / 86400) * 15);
      return { bodies, jdFrom: jd - (rate < 0 ? span : span / 4), jdTo: jd + (rate < 0 ? span / 4 : span), priority: 'interactive' };
    },
  };
}

/** 지금 그릴 태양계 본체와 위성. 순서는 카탈로그의 표시 순서다. */
export function visibleBodies(catalog, settings, selectedId) {
  const preset = settings['view.preset'];
  const bodies = catalog.bodies.filter(b =>
    b.presets.includes(preset)
    && (settings['layers.dwarfPlanets'] || b.kind !== 'dwarf_planet')
    && (settings['layers.candidates'] || b.kind !== 'dwarf_candidate'));

  const shown = new Set(bodies.map(b => b.id)), mode = settings['layers.moons'];
  const selected = catalog.moons.find(m => m.id === selectedId);
  const focus = selected ? selected.parentId : selectedId;
  const moons = mode === 'off' ? [] : catalog.moons.filter(m => shown.has(m.parentId) && (mode === 'always' || m.parentId === focus || (m.showOnMain && m.presets.includes(preset))));
  return { bodies, moons };
}

/**
 * 위성의 도식 궤도 반경 [px]. 실제 비율로는 모행성에 가려지므로 순번으로 벌린다.
 * @param extentPx 고리까지 포함한 모행성의 반경
 */
export function schematicMoonRadius(extentPx, index) {
  const r = Math.max(extentPx, 5);
  return r * 1.35 + 10 + (6 + 0.35 * r) * index;
}
