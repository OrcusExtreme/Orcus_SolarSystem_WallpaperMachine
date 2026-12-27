// 확대와 이동. 투영은 중심에서의 거리에 반경을 곱하는 꼴이라, 어떤 거리 법칙에서도 확대는 닮음 변환이다.

export const HOME = Object.freeze({ zoom: 1, x: 0, y: 0 });
export const MIN_ZOOM = 0.5, MAX_ZOOM = 1000;

const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

/** 기본 배치에 확대와 이동을 더한 배치. 천체, 궤도, 히트 영역이 모두 이것을 쓴다. */
export function applyCamera(base, camera) {
  return { cx: base.cx + camera.x, cy: base.cy + camera.y, rMaxPx: base.rMaxPx * camera.zoom };
}

/** 화면 좌표[px] → 태양에서 잰 상대 좌표(표시 반경 = 1). toScreen의 역변환이다. */
export function toScene(layout, px, py) {
  return { x: (px - layout.cx) / layout.rMaxPx, y: (py - layout.cy) / layout.rMaxPx };
}

export function toScreen(layout, point) {
  return { x: layout.cx + point.x * layout.rMaxPx, y: layout.cy + point.y * layout.rMaxPx };
}

/** 커서 밑의 지점을 그 자리에 둔 채 확대한다. */
export function zoomAt(base, camera, px, py, factor) {
  const zoom = clamp(camera.zoom * factor, MIN_ZOOM, MAX_ZOOM);
  const at = toScene(applyCamera(base, camera), px, py), rMaxPx = base.rMaxPx * zoom;
  return { zoom, x: px - at.x * rMaxPx - base.cx, y: py - at.y * rMaxPx - base.cy };
}

export function panBy(camera, dx, dy) {
  return { zoom: camera.zoom, x: camera.x + dx, y: camera.y + dy };
}

/** 표시 범위가 화면 밖으로 완전히 나가지 않게 한다. */
export function clampCamera(base, camera, view) {
  const reach = base.rMaxPx * camera.zoom, keep = 40;
  const limitX = view.w / 2 + reach - keep, limitY = view.h / 2 + reach - keep;
  return { zoom: camera.zoom, x: clamp(camera.x, -limitX, limitX), y: clamp(camera.y, -limitY, limitY) };
}
