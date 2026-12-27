// 자주 바뀌지 않는 그림을 오프스크린 캔버스에 한 번만 그려 두고 재사용한다(계획서 §6.4, §6.8.3).
import { inverseFraction } from '../core/scale.js';

/** 같은 입력에서 항상 같은 별과 띠가 나오게 하는 난수(mulberry32). */
export function seededRandom(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/**
 * 입자 띠. 실제 소천체가 아니라 거리 분포를 보여 주는 장식이다.
 * @returns Float32Array(count × 3) [AU]
 */
export function beltPoints(seed, count, innerAu, outerAu, maxInclinationDeg) {
  const random = seededRandom(seed), points = new Float32Array(count * 3);
  for (let i = 0; i < count; i++) {
    const r = innerAu + (outerAu - innerAu) * (random() + random()) / 2;
    const lon = random() * 2 * Math.PI;
    const lat = (random() - random()) * maxInclinationDeg * Math.PI / 180;
    points[i * 3] = r * Math.cos(lat) * Math.cos(lon);
    points[i * 3 + 1] = r * Math.cos(lat) * Math.sin(lon);
    points[i * 3 + 2] = r * Math.sin(lat);
  }
  return points;
}

const BELTS = [
  { setting: 'layers.asteroidBelt', points: beltPoints(20261226, 3000, 2.1, 3.3, 10), color: 'rgba(190, 170, 140, 0.42)', outerAu: 3.3 },
  { setting: 'layers.kuiperBelt', points: beltPoints(90482, 4000, 30, 50, 12), color: 'rgba(140, 170, 210, 0.36)', outerAu: 50 },
];

/** 키가 바뀔 때만 다시 그리는 캔버스 한 장. */
export function createCache() {
  const canvas = new OffscreenCanvas(1, 1), context = canvas.getContext('2d');
  let current = null, draws = 0;
  return {
    get draws() { return draws; },
    /** @param draw (ctx) => void. 좌표 단위는 CSS px */
    get(key, view, draw) {
      const full = `${view.w}x${view.h}@${view.dpr}|${key}`;
      if (full !== current) {
        canvas.width = Math.round(view.w * view.dpr);
        canvas.height = Math.round(view.h * view.dpr);
        context.setTransform(view.dpr, 0, 0, view.dpr, 0, 0);
        draw(context);
        current = full;
        draws++;
      }
      return canvas;
    },
  };
}

export function drawBackground(ctx, view, brightness) {
  ctx.fillStyle = '#05060a';
  ctx.fillRect(0, 0, view.w, view.h);
  const glow = ctx.createRadialGradient(view.w / 2, view.h / 2, 0, view.w / 2, view.h / 2, Math.hypot(view.w, view.h) / 2);
  glow.addColorStop(0, 'rgba(26, 34, 62, 0.55)');
  glow.addColorStop(1, 'rgba(5, 6, 10, 0)');
  ctx.fillStyle = glow;
  ctx.fillRect(0, 0, view.w, view.h);

  const random = seededRandom(1875);
  for (let i = 0; i < 2500; i++) {
    const x = random() * view.w, y = random() * view.h, magnitude = random();
    const size = magnitude > 0.985 ? 1.8 : magnitude > 0.9 ? 1.2 : 0.8;
    ctx.globalAlpha = (0.12 + 0.5 * magnitude * magnitude) * brightness;
    ctx.fillStyle = random() > 0.8 ? '#ffe9cf' : '#dfe8ff';
    ctx.fillRect(x, y, size, size);
  }
  ctx.globalAlpha = 1;
}

/** 소행성대, 카이퍼벨트, 거리 격자. 투영이 바뀔 때만 다시 그린다. */
export function drawBelts(ctx, scale, project, settings, layout, elevationDeg, zoom) {
  const at = {};
  for (const belt of BELTS) {
    // 띠가 화면 끝에서 잘린 원으로 남지 않게, 범위에 다 들어오는 프리셋에서만 그린다.
    if (!settings[belt.setting] || belt.outerAu > scale.rMaxAu + 1e-9) continue;
    ctx.fillStyle = belt.color;
    for (let i = 0; i < belt.points.length; i += 3) {
      project(belt.points[i], belt.points[i + 1], belt.points[i + 2], at);
      ctx.fillRect(at.x, at.y, 1, 1);
    }
  }

  if (settings['layers.grid']) {
    ctx.strokeStyle = 'rgba(127, 183, 255, 0.16)';
    ctx.fillStyle = 'rgba(169, 178, 195, 0.7)';
    ctx.font = '10px "Segoe UI", sans-serif';
    ctx.lineWidth = 1;
    // 확대하면 네 배마다 격자를 한 단계 촘촘하게 바꿔 화면 안에 남긴다.
    const squash = Math.sin(elevationDeg * Math.PI / 180), step = 1 / 4 / 4 ** Math.max(0, Math.floor(Math.log(zoom) / Math.log(4)));
    for (let i = 1; i <= 4; i++) {
      const radius = layout.rMaxPx * step * i;
      ctx.beginPath();
      ctx.ellipse(layout.cx, layout.cy, radius, radius * squash, 0, 0, 2 * Math.PI);
      ctx.stroke();
      const au = inverseFraction(scale, step * i);
      ctx.fillText(`${au >= 100 ? au.toFixed(0) : au.toPrecision(2)} AU`, layout.cx + 4, layout.cy - radius * squash - 3);
    }
  }
}
