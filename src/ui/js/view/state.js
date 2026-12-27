// Host가 보내 준 상태: 설정, 천체, 위치, 시각. 태양계 화면과 상세 패널이 함께 쓴다.
import { decodeSegment } from '../core/ipc.js';
import { createClock, createEphemerisStore } from '../core/model.js';
import { hasPosition } from '../core/panel-model.js';
import { computeTelemetry } from '../core/telemetry.js';

export function createState(page) {
  const clock = createClock();
  let catalog = null, settings = null, store = null;

  return {
    get catalog() { return catalog; },
    get settings() { return settings; },
    get store() { return store; },
    get ready() { return catalog !== null && settings !== null; },

    /** 지금 표시할 시각 */
    now: () => clock.read(performance.now()),
    bodyOf: id => catalog?.bodies.find(b => b.id === id) ?? catalog?.moons.find(m => m.id === id) ?? null,

    /** @returns 위치 자료가 없는 천체(궤도 미확정 위성)는 null */
    telemetryOf(body, jd) {
      if (!hasPosition(body)) return null;
      const state = store.heliocentric(body.id, jd);
      return state && computeTelemetry(state, store.heliocentric('earth', jd), jd, {
        isEarth: body.id === 'earth', isSun: body.kind === 'star', mu: body.kind === 'moon' ? null : store.muOf(body.id),
      });
    },

    setSettings(next) {
      settings = next;
    },
    setCatalog(next) {
      catalog = next;
      store = createEphemerisStore(next);
    },
    setTime(sync) {
      clock.apply(sync, performance.now());
    },
    /** @returns 받아들였으면 true */
    putSegment(payload) {
      const segment = decodeSegment(payload, base64 => Uint8Array.from(atob(base64), c => c.charCodeAt(0)));
      if (segment) store.put(segment);
      else page.reportError('SEGMENT', `${payload.bodyId}: length`);
      return segment !== null;
    },
  };
}
