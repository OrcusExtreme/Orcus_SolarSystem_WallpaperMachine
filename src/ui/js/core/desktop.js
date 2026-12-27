// 바탕화면 배치: Host가 물리 픽셀로 알려 준 영역을 CSS px로 바꾸고, 아이콘을 피해 HUD를 놓는다(계획서 §7.4).
import { overlapArea } from './hit.js';

const HUD_MARGIN = 20;

/** @param payload host.layout.sync. 좌표는 레이어의 왼쪽 위에서 잰 물리 픽셀 */
export function toCssLayout(payload, dpr) {
  const rect = r => ({ x: r.x / dpr, y: r.y / dpr, w: r.w / dpr, h: r.h / dpr });
  return { safe: rect(payload.safeZonePx), clear: rect(payload.workAreaPx), avoid: payload.iconRectsPx.map(rect) };
}

const near = (a, b) => Math.abs(a - b) < 4;

/** 아이콘 뒤에 깔 판. 같은 줄로 이어진 아이콘은 한 판으로 묶어 겹친 자리가 두 번 어두워지지 않게 한다. */
export function iconPlates(rects, gap = 14) {
  const join = (list, lead, cross, leadSize, crossSize) => {
    const out = [];
    for (const r of [...list].sort((a, b) => a[cross] - b[cross] || a[lead] - b[lead])) {
      const last = out.at(-1);
      if (last && near(last[cross], r[cross]) && near(last[crossSize], r[crossSize]) && r[lead] - (last[lead] + last[leadSize]) <= gap) {
        last[leadSize] = Math.max(last[leadSize], r[lead] + r[leadSize] - last[lead]);
      } else {
        out.push({ ...r });
      }
    }
    return out;
  };
  return join(join(rects, 'y', 'x', 'h', 'w'), 'x', 'y', 'w', 'h');
}

/** 왼쪽 위, 오른쪽 위, 오른쪽 아래, 왼쪽 아래 가운데 아이콘을 가장 적게 가리는 첫 자리. */
export function placeHud(size, { clear, avoid }) {
  const left = clear.x + HUD_MARGIN, right = clear.x + clear.w - HUD_MARGIN - size.w;
  const top = clear.y + HUD_MARGIN, bottom = clear.y + clear.h - HUD_MARGIN - size.h;
  const corners = [{ x: left, y: top }, { x: right, y: top }, { x: right, y: bottom }, { x: left, y: bottom }];
  const covered = corners.map(c => avoid.reduce((sum, icon) => sum + overlapArea({ ...c, ...size }, icon), 0));
  return corners[covered.indexOf(Math.min(...covered))];
}
