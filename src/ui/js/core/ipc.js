// Host와 주고받는 메시지의 봉투(계획서 §9.4.1).

export const PROTOCOL = 1;

const HOST_TYPES = new Set([
  'host.hello', 'host.settings.sync', 'host.catalog.sync', 'host.time.sync', 'host.ephem.segment', 'host.toast',
  'host.layout.sync', 'host.pointer.event', 'host.selection.sync', 'host.panel.open', 'host.lifecycle',
  'host.camera.gesture', 'host.camera.sync', 'host.policy.sync', 'host.app.status',
]);

/** @returns {ok: true, type, payload} 또는 {ok: false, reason} */
export function parseEnvelope(raw) {
  let message = raw;
  if (typeof raw === 'string') {
    try {
      message = JSON.parse(raw);
    } catch {
      return { ok: false, reason: 'json' };
    }
  }
  if (message === null || typeof message !== 'object' || Array.isArray(message)) return { ok: false, reason: 'envelope' };
  if (message.v !== PROTOCOL) return { ok: false, reason: 'version' };
  if (!HOST_TYPES.has(message.type)) return { ok: false, reason: 'type' };
  if (!Number.isInteger(message.seq) || message.payload === null || typeof message.payload !== 'object') return { ok: false, reason: 'envelope' };
  return { ok: true, type: message.type, payload: message.payload };
}

/** 보내는 쪽. 순번은 단조 증가한다. */
export function createSender(post, now) {
  let seq = 0;
  return (type, payload = {}) => post({ v: PROTOCOL, type, seq: ++seq, ts: now(), replyTo: null, payload });
}

/** 세그먼트의 base64를 푼다. 길이가 선언과 다르면 null. */
export function decodeSegment(payload, base64ToBytes) {
  const bytes = base64ToBytes(payload.dataB64);
  if (bytes.length !== payload.n * 48) return null;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  const data = new Float64Array(payload.n * 6);
  for (let i = 0; i < data.length; i++) data[i] = view.getFloat64(i * 8, true);
  return { ...payload, dataB64: undefined, data };
}
