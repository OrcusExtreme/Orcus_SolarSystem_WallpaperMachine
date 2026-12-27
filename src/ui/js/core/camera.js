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

/**
 * 저장하는 시점. 이동을 표시 반경에 대한 비율로 적어, 해상도나 배치가 바뀌어도 같은 곳을 본다.
 * 설정 view.camera와 같은 모양이다.
 */
export function toSaved(base, camera) {
  const keep = v => Math.round(v * 1e6) / 1e6;
  return { zoom: keep(camera.zoom), x: keep(camera.x / base.rMaxPx), y: keep(camera.y / base.rMaxPx) };
}

export function fromSaved(base, saved) {
  return { zoom: clamp(saved.zoom, MIN_ZOOM, MAX_ZOOM), x: saved.x * base.rMaxPx, y: saved.y * base.rMaxPx };
}

export const sameView = (a, b) => a.zoom === b.zoom && a.x === b.x && a.y === b.y;

/** 화면 가운데가 보는 곳을 그대로 두고 확대율만 바꾼다. 저장하는 시점끼리의 계산이다. */
export function withZoom(saved, zoom) {
  const next = clamp(zoom, MIN_ZOOM, MAX_ZOOM), k = next / saved.zoom;
  return { zoom: next, x: saved.x * k, y: saved.y * k };
}

/** 확대율과 슬라이더(0~1). 0.5배에서 1000배까지라 로그로 나눈다. */
export const zoomToSlider = zoom => Math.log(zoom / MIN_ZOOM) / Math.log(MAX_ZOOM / MIN_ZOOM);
export const sliderToZoom = value => MIN_ZOOM * (MAX_ZOOM / MIN_ZOOM) ** clamp(value, 0, 1);

/** 표시 범위가 화면 밖으로 완전히 나가지 않게 한다. */
export function clampCamera(base, camera, view) {
  const reach = base.rMaxPx * camera.zoom, keep = 40;
  const limitX = view.w / 2 + reach - keep, limitY = view.h / 2 + reach - keep;
  return { zoom: camera.zoom, x: clamp(camera.x, -limitX, limitX), y: clamp(camera.y, -limitY, limitY) };
}
