// 태양 중심 황도 좌표[AU] → 화면 좌표[CSS px]. 천체, 궤도, 히트 영역, 라벨이 모두 이 함수를 쓴다(계획서 §6.2, §6.3).

const GUTTER = 24;
const TILT_HEADROOM = 0.28;
const DEG = Math.PI / 180;

/** 카메라 고도각[deg]. 탑다운은 황도 북극에서 내려다본다. */
export function elevationOf(mode, tiltElevationDeg) {
  return mode === 'tilt' ? tiltElevationDeg : 90;
}

/**
 * @param safe {x, y, w, h} 조작 막대와 패널을 뺀 영역
 * @param offset 설정 layout.centerOffset
 */
export function computeLayout(safe, elevationDeg, offset = { x: 0, y: 0 }, layoutScale = 1) {
  const sin = Math.sin(elevationDeg * DEG), cos = Math.cos(elevationDeg * DEG);
  const horizontal = safe.w / 2 - GUTTER;
  const vertical = (safe.h / 2 - GUTTER) / (sin + TILT_HEADROOM * cos);
  return {
    cx: safe.x + safe.w / 2 + offset.x * safe.w,
    cy: safe.y + safe.h / 2 + offset.y * safe.h,
    rMaxPx: Math.max(1, Math.min(horizontal, vertical)) * layoutScale,
  };
}

/**
 * 황경·황위는 그대로 두고 거리만 비선형으로 바꾼 뒤 정사영한다.
 * @returns (x, y, z, out) => out. out = {x, y, depth, below}. depth가 클수록 카메라에 가깝고, below는 황도면 아래.
 */
export function createProjection(scale, layout, elevationDeg) {
  const sin = elevationDeg === 90 ? 1 : Math.sin(elevationDeg * DEG);
  const cos = elevationDeg === 90 ? 0 : Math.cos(elevationDeg * DEG);
  const { cx, cy, rMaxPx } = layout;
  return (x, y, z, out) => {
    const d = Math.sqrt(x * x + y * y + z * z);
    const k = d === 0 ? 0 : (rMaxPx * scale.fraction(d)) / d;
    const qx = x * k, qy = y * k, qz = z * k;
    out.x = cx + qx;
    out.y = cy - (qy * sin + qz * cos);
    out.depth = qz * sin - qy * cos;
    out.below = z < 0;
    return out;
  };
}

export function easeInOut(t) {
  const x = Math.min(1, Math.max(0, t));
  return x < 0.5 ? 2 * x * x : 1 - 2 * (1 - x) * (1 - x);
}
