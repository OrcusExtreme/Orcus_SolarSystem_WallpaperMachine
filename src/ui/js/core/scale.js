// 태양 거리[AU] → 화면 반경 비율[0, 1]. 실제 선형(기본)과 계획서 §6.1의 비선형 압축.

/** 단조 3차 보간(Fritsch–Carlson)의 매듭 기울기. x는 증가, y는 비감소여야 한다. */
export function pchipSlopes(x, y) {
  const n = x.length;
  const h = [], d = [];
  for (let k = 0; k < n - 1; k++) {
    h.push(x[k + 1] - x[k]);
    d.push((y[k + 1] - y[k]) / h[k]);
  }
  if (n === 2) return [d[0], d[0]];

  const end = (h0, h1, d0, d1) => {
    const m = ((2 * h0 + h1) * d0 - h0 * d1) / (h0 + h1);
    if (m * d0 <= 0) return 0;
    return d0 * d1 < 0 && Math.abs(m) > 3 * Math.abs(d0) ? 3 * d0 : m;
  };
  const m = [end(h[0], h[1], d[0], d[1])];
  for (let k = 1; k < n - 1; k++) {
    if (d[k - 1] * d[k] <= 0) {
      m.push(0);
      continue;
    }
    const w1 = 2 * h[k] + h[k - 1], w2 = h[k] + 2 * h[k - 1];
    m.push((w1 + w2) / (w1 / d[k - 1] + w2 / d[k]));
  }
  m.push(end(h[n - 2], h[n - 3], d[n - 2], d[n - 3]));
  return m;
}

function piecewise(knots, r0) {
  const x = knots.map(k => Math.log1p(k[0] / r0));
  const y = knots.map(k => k[1]);
  const m = pchipSlopes(x, y);
  const last = x.length - 1;
  return r => {
    const u = Math.log1p(r / r0);
    // 표시 범위 밖은 마지막 기울기로 이어 궤도선이 꺾이지 않게 한다.
    if (u >= x[last]) return y[last] + m[last] * (u - x[last]);
    let k = 0;
    while (u > x[k + 1]) k++;
    const h = x[k + 1] - x[k], s = (u - x[k]) / h, s2 = s * s, s3 = s2 * s;
    return (2 * s3 - 3 * s2 + 1) * y[k] + (s3 - 2 * s2 + s) * h * m[k] + (3 * s2 - 2 * s3) * y[k + 1] + (s3 - s2) * h * m[k + 1];
  };
}

/** 프리셋 표가 규칙(시작 0, 끝 1, 단조 증가)을 어기면 이유를, 맞으면 null을 돌려준다. */
export function presetError(preset) {
  if (!(preset.rMaxAu > 0)) return 'rMaxAu';
  if (preset.law === 'power') return preset.gamma > 0 && preset.gamma <= 1 ? null : 'gamma';
  if (preset.law !== 'piecewise') return 'law';
  const k = preset.knots;
  if (!Array.isArray(k) || k.length < 2) return 'knots';
  if (k[0][0] !== 0 || k[0][1] !== 0 || k[k.length - 1][0] !== preset.rMaxAu || k[k.length - 1][1] !== 1) return 'endpoints';
  for (let i = 1; i < k.length; i++) if (!(k[i][0] > k[i - 1][0] && k[i][1] > k[i - 1][1])) return 'monotonic';
  return null;
}

/**
 * @param law 설정 view.scaleLaw. linear는 1 AU의 길이가 어디서나 같다. piecewise는 프리셋이 정한 법칙(내태양계는 거듭제곱)을 쓴다.
 * @returns {id, rMaxAu, linear, fraction}
 */
export function createScale(preset, r0Au, law = 'linear') {
  const error = presetError(preset);
  if (error) throw new Error(`scale preset ${preset.id}: ${error}`);
  const rMaxAu = preset.rMaxAu;
  let f;
  if (law === 'linear') {
    f = r => r / rMaxAu;
  } else if (law === 'log') {
    const k = Math.log1p(rMaxAu / r0Au);
    f = r => Math.log1p(r / r0Au) / k;
  } else if (law === 'power' || preset.law === 'power') {
    const gamma = law === 'power' ? 0.5 : preset.gamma;
    f = r => Math.pow(r / rMaxAu, gamma);
  } else {
    f = piecewise(preset.knots, r0Au);
  }
  return { id: preset.id, rMaxAu, linear: law === 'linear', fraction: r => (r > 0 ? f(r) : 0) };
}

/** 프리셋 전환용. t = 0이면 a, 1이면 b. 두 단조 함수의 볼록 결합이라 중간도 단조다. */
export function blendScales(a, b, t) {
  if (t <= 0) return a;
  if (t >= 1) return b;
  return {
    id: b.id,
    rMaxAu: a.rMaxAu + (b.rMaxAu - a.rMaxAu) * t,
    linear: false,
    fraction: r => a.fraction(r) * (1 - t) + b.fraction(r) * t,
  };
}

/** fraction의 역함수(격자 원, 범례). */
export function inverseFraction(scale, f) {
  let lo = 0, hi = scale.rMaxAu;
  for (let i = 0; i < 60; i++) {
    const mid = (lo + hi) / 2;
    if (scale.fraction(mid) < f) lo = mid;
    else hi = mid;
  }
  return (lo + hi) / 2;
}

/** 이웃한 궤도 사이의 최소 화면 간격[px](제약 C2). */
export function minAdjacentGapPx(scale, rMaxPx, radiiAu) {
  let gap = Infinity;
  for (let i = 1; i < radiiAu.length; i++)
    gap = Math.min(gap, (scale.fraction(radiiAu[i]) - scale.fraction(radiiAu[i - 1])) * rMaxPx);
  return gap;
}
