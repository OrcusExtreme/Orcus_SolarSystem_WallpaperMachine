// 샘플 보간과 2체 궤도. 보간식은 C#의 HermiteInterpolator와 같다(테스트로 일치를 확인한다).

export const AU_KM = 149597870.7;
/** 태양 GM [AU³/day²] */
export const SUN_GM = 2.9591220828559e-4;
const SUN_GM_KM = 132712440041.279;
const TWO_PI = 2 * Math.PI;

/**
 * 세그먼트에서 jd의 상태를 구한다. 범위 밖이면 null(외삽하지 않는다).
 * @param segment {jdStart, stepDays, n, data: Float64Array(n × 6)}
 */
export function sampleSegment(segment, jd) {
  const last = segment.n - 1;
  let u = (jd - segment.jdStart) / segment.stepDays;
  // 끝점의 시각(jdStart + 간격 × 개수)은 되나눌 때 반올림으로 범위를 아주 조금 벗어날 수 있다.
  if (Math.abs(u - last) < 1e-6) u = last;
  if (segment.n < 2 || !(u >= 0 && u <= last)) return null;
  const i = Math.min(Math.floor(u), segment.n - 2);
  const s = u - i, h = segment.stepDays, s2 = s * s, s3 = s2 * s;
  const p0 = 2 * s3 - 3 * s2 + 1, m0 = (s3 - 2 * s2 + s) * h, p1 = -2 * s3 + 3 * s2, m1 = (s3 - s2) * h;
  const dp0 = (6 * s2 - 6 * s) / h, dm0 = 3 * s2 - 4 * s + 1, dm1 = 3 * s2 - 2 * s;
  const a = i * 6, b = a + 6, d = segment.data;
  const pos = k => p0 * d[a + k] + m0 * d[a + 3 + k] + p1 * d[b + k] + m1 * d[b + 3 + k];
  const vel = k => dp0 * d[a + k] + dm0 * d[a + 3 + k] - dp0 * d[b + k] + dm1 * d[b + 3 + k];
  return { x: pos(0), y: pos(1), z: pos(2), vx: vel(0), vy: vel(1), vz: vel(2) };
}

/** 태양을 도는 천체의 GM. 질량을 모르면 태양만 쓴다. */
export function heliocentricMu(gmKm3S2) {
  return SUN_GM * (1 + (gmKm3S2 > 0 ? gmKm3S2 / SUN_GM_KM : 0));
}

/** 위성의 공표된 궤도 반경과 주기에서 모행성계의 GM을 구한다. 자료가 없으면 null. */
export function moonMu(aKm, periodD) {
  if (!(aKm > 0) || !periodD) return null;
  const a = aKm / AU_KM;
  return (TWO_PI * TWO_PI * a * a * a) / (periodD * periodD);
}

export function solveKepler(m, e) {
  let mean = m % TWO_PI;
  if (mean > Math.PI) mean -= TWO_PI;
  else if (mean < -Math.PI) mean += TWO_PI;
  let lo = -Math.PI, hi = Math.PI, ea = e < 0.8 ? mean : Math.PI * Math.sign(mean);
  for (let i = 0; i < 60; i++) {
    const f = ea - e * Math.sin(ea) - mean;
    if (Math.abs(f) < 1e-14) break;
    if (f > 0) hi = ea;
    else lo = ea;
    const next = ea - f / (1 - e * Math.cos(ea));
    // 큰 이심률에서 뉴턴법이 튀면 이분법으로 되돌린다.
    ea = next > lo && next < hi ? next : (lo + hi) / 2;
  }
  return ea;
}

/**
 * 상태 벡터 → 접촉 타원. 타원이 아니면 null.
 * p, q는 근일점 방향과 그 수직 방향의 단위 벡터라 원궤도나 경사 0에서도 특이점이 없다.
 */
export function osculatingEllipse(state, mu) {
  const { x, y, z, vx, vy, vz } = state;
  const r = Math.sqrt(x * x + y * y + z * z), v2 = vx * vx + vy * vy + vz * vz;
  const a = 1 / (2 / r - v2 / mu);
  const hx = y * vz - z * vy, hy = z * vx - x * vz, hz = x * vy - y * vx;
  const h = Math.sqrt(hx * hx + hy * hy + hz * hz);
  if (!(a > 0) || !Number.isFinite(a) || !(h > 0)) return null;

  const wx = hx / h, wy = hy / h, wz = hz / h;
  let ex = (vy * hz - vz * hy) / mu - x / r, ey = (vz * hx - vx * hz) / mu - y / r, ez = (vx * hy - vy * hx) / mu - z / r;
  const e = Math.sqrt(ex * ex + ey * ey + ez * ez);
  if (!(e < 1)) return null;
  const k = e > 1e-11 ? 1 / e : 0;
  const p = k ? [ex * k, ey * k, ez * k] : [x / r, y / r, z / r];
  const q = [wy * p[2] - wz * p[1], wz * p[0] - wx * p[2], wx * p[1] - wy * p[0]];
  const b = a * Math.sqrt(1 - e * e);
  const ea = Math.atan2((x * q[0] + y * q[1] + z * q[2]) / b, (x * p[0] + y * p[1] + z * p[2]) / a + e);
  const n = Math.sqrt(mu / (a * a * a));

  const deg = 180 / Math.PI, wrap = v => ((v % 360) + 360) % 360;
  const nodeLength = Math.hypot(hx, hy);
  const node = nodeLength > 1e-12 * h ? Math.atan2(hx, -hy) : 0;
  const cx = Math.cos(node), cy = Math.sin(node);
  const argp = Math.atan2(p[0] * (wy * 0 - wz * cy) + p[1] * (wz * cx) + p[2] * (wx * cy - wy * cx), p[0] * cx + p[1] * cy);
  let mean = ea - e * Math.sin(ea);
  if (mean < 0) mean += TWO_PI;
  return {
    a, e, b, p, q, n, meanAnomaly: mean,
    perihelionAu: a * (1 - e), aphelionAu: a * (1 + e), periodDays: TWO_PI / n,
    inclinationDeg: Math.acos(Math.min(1, Math.max(-1, wz))) * deg, nodeDeg: wrap(node * deg), argpDeg: wrap(argp * deg),
  };
}

/** 이심 근점 이각에서의 위치 [AU]. */
export function pointAt(ellipse, ea, out) {
  const u = ellipse.a * (Math.cos(ea) - ellipse.e), w = ellipse.b * Math.sin(ea);
  out.x = ellipse.p[0] * u + ellipse.q[0] * w;
  out.y = ellipse.p[1] * u + ellipse.q[1] * w;
  out.z = ellipse.p[2] * u + ellipse.q[2] * w;
  return out;
}

/** 세그먼트가 덮지 않는 시각에 잠시 쓰는 2체 전파. 새 세그먼트가 오면 바뀐다. */
export function propagateState(state, dtDays, mu) {
  const o = mu > 0 ? osculatingEllipse(state, mu) : null;
  if (!o) {
    return {
      x: state.x + state.vx * dtDays, y: state.y + state.vy * dtDays, z: state.z + state.vz * dtDays,
      vx: state.vx, vy: state.vy, vz: state.vz,
    };
  }
  const ea = solveKepler(o.meanAnomaly + o.n * dtDays, o.e), cos = Math.cos(ea), sin = Math.sin(ea);
  const at = pointAt(o, ea, {});
  const rate = o.n / (1 - o.e * cos), du = -o.a * sin * rate, dw = o.b * cos * rate;
  return {
    x: at.x, y: at.y, z: at.z,
    vx: o.p[0] * du + o.q[0] * dw, vy: o.p[1] * du + o.q[1] * dw, vz: o.p[2] * du + o.q[2] * dw,
  };
}

/** 궤도선 정점 수(계획서 §6.6). 이심률이 클수록 근일점 부근이 거칠어지므로 늘린다. */
export function orbitVertexCount(e) {
  return e < 0.3 ? 256 : e < 0.7 ? 384 : 512;
}

/**
 * 확대했을 때 궤도선이 다각형으로 보이지 않을 정점 수. 선분과 곡선의 틈을 0.25px 아래로 유지한다.
 * @param radiusPx 화면에서 가장 먼 점까지의 반경
 */
export function orbitDetail(e, radiusPx) {
  const needed = Math.PI * Math.sqrt(2 * Math.max(1, radiusPx));
  return Math.min(8192, Math.max(orbitVertexCount(e), 2 ** Math.ceil(Math.log2(needed))));
}

/** 궤도선 정점 [x, y, z, 위상] × count. 위상은 평균 근점 이각 / 2π. */
export function orbitVertices(ellipse, count = orbitVertexCount(ellipse.e)) {
  const v = new Float64Array(count * 4), at = {};
  for (let i = 0; i < count; i++) {
    const ea = (TWO_PI * i) / count;
    pointAt(ellipse, ea, at);
    v[i * 4] = at.x;
    v[i * 4 + 1] = at.y;
    v[i * 4 + 2] = at.z;
    v[i * 4 + 3] = (ea - ellipse.e * Math.sin(ea)) / TWO_PI;
  }
  return v;
}
