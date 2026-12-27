// 바탕화면 배치: Host가 물리 픽셀로 알려 준 영역을 CSS px로 바꾸고, 아이콘을 피해 HUD를 놓는다(계획서 §7.4).
import { overlapArea } from './hit.js';

const HUD_MARGIN = 20;

/** @param payload host.layout.sync. 좌표는 레이어의 왼쪽 위에서 잰 물리 픽셀 */
export function toCssLayout(payload, dpr) {
  const rect = r => ({ x: r.x / dpr, y: r.y / dpr, w: r.w / dpr, h: r.h / dpr });
  return { safe: rect(payload.safeZonePx), clear: rect(payload.workAreaPx), avoid: payload.iconRectsPx.map(rect) };
}

/** 왼쪽 위, 오른쪽 위, 오른쪽 아래, 왼쪽 아래 가운데 아이콘을 가장 적게 가리는 첫 자리. */
export function placeHud(size, { clear, avoid }) {
  const left = clear.x + HUD_MARGIN, right = clear.x + clear.w - HUD_MARGIN - size.w;
  const top = clear.y + HUD_MARGIN, bottom = clear.y + clear.h - HUD_MARGIN - size.h;
  const corners = [{ x: left, y: top }, { x: right, y: top }, { x: right, y: bottom }, { x: left, y: bottom }];
  const covered = corners.map(c => avoid.reduce((sum, icon) => sum + overlapArea({ ...c, ...size }, icon), 0));
  return corners[covered.indexOf(Math.min(...covered))];
}
