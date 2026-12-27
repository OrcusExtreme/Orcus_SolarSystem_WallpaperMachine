// 지도가 없는 천체의 표면 무늬. 구면 위의 3차원 잡음이라 이음매가 없고, 같은 씨앗이면 늘 같은 그림이 나온다.
// 실제 지형이 아니라 상상도다.

function hash(x, y, z, seed) {
  let h = (Math.imul(x, 0x27d4eb2d) + Math.imul(y, 0x165667b1) + Math.imul(z, 0x1b873593) + seed) | 0;
  h = Math.imul(h ^ (h >>> 15), 0x85ebca6b);
  h = Math.imul(h ^ (h >>> 13), 0xc2b2ae35);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}

/** 값 잡음 [0, 1]. */
export function valueNoise(x, y, z, seed) {
  const xi = Math.floor(x), yi = Math.floor(y), zi = Math.floor(z);
  const fx = x - xi, fy = y - yi, fz = z - zi;
  const u = fx * fx * (3 - 2 * fx), v = fy * fy * (3 - 2 * fy), w = fz * fz * (3 - 2 * fz);
  const row = (dy, dz) => {
    const a = hash(xi, yi + dy, zi + dz, seed);
    return a + (hash(xi + 1, yi + dy, zi + dz, seed) - a) * u;
  };
  const a = row(0, 0), b = row(0, 1), near = a + (row(1, 0) - a) * v, far = b + (row(1, 1) - b) * v;
  return near + (far - near) * w;
}

/** 여러 옥타브를 겹친 잡음 [0, 1]. */
export function fbm(x, y, z, octaves, seed) {
  let sum = 0, amplitude = 0.5, total = 0;
  for (let i = 0; i < octaves; i++) {
    sum += amplitude * valueNoise(x, y, z, seed + i * 1013);
    total += amplitude;
    amplitude *= 0.5;
    x *= 2.03;
    y *= 2.03;
    z *= 2.03;
  }
  return sum / total;
}

const smoothstep = (lo, hi, v) => {
  const t = Math.min(1, Math.max(0, (v - lo) / (hi - lo)));
  return t * t * (3 - 2 * t);
};
const mix = (a, b, t) => a.map((v, i) => v + (b[i] - v) * t);
const scale = (c, k) => c.map(v => v * k);

export const hexToRgb = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16));

/** 이름에서 만드는 씨앗. 천체마다 무늬가 다르다. */
export function seedOf(name) {
  let h = 2166136261;
  for (let i = 0; i < name.length; i++) h = Math.imul(h ^ name.charCodeAt(i), 16777619);
  return h | 0;
}

/** 점 (x, y, z)의 색. base는 카탈로그 색이다. */
const PATTERNS = {
  rock: (p, base, seed) => {
    const n = fbm(p[0] * 3, p[1] * 3, p[2] * 3, 5, seed), fine = fbm(p[0] * 13, p[1] * 13, p[2] * 13, 3, seed + 7);
    return scale(base, 0.55 + 0.6 * n + 0.3 * (fine - 0.5));
  },
  ice: (p, base, seed) => {
    const n = fbm(p[0] * 2.4, p[1] * 2.4, p[2] * 2.4, 5, seed), ridge = 1 - Math.abs(2 * fbm(p[0] * 4.5, p[1] * 4.5, p[2] * 4.5, 4, seed + 31) - 1);
    const crack = smoothstep(0.94, 0.99, ridge), tone = scale(base, 0.72 + 0.5 * n);
    return mix(tone, scale(base, 0.5), crack * 0.7);
  },
  tholin: (p, base, seed) => {
    const n = fbm(p[0] * 2, p[1] * 2, p[2] * 2, 6, seed), fine = fbm(p[0] * 11, p[1] * 11, p[2] * 11, 3, seed + 5);
    return mix(scale(base, 0.55), mix(base, [235, 215, 200], 0.22), smoothstep(0.36, 0.66, n) * 0.8 + (fine - 0.5) * 0.4);
  },
  bands: (p, base, seed) => {
    const swirl = fbm(p[0] * 5, p[1] * 5, p[2] * 14, 4, seed), band = Math.sin(p[2] * 17 + (swirl - 0.5) * 3.2) * 0.5 + Math.sin(p[2] * 7.3 + 1.3) * 0.5;
    return scale(mix(base, [250, 244, 232], 0.18 + 0.18 * band), 0.86 + 0.12 * band + 0.16 * (swirl - 0.5));
  },
  haze: (p, base, seed) => scale(base, 0.93 + 0.1 * (fbm(p[0] * 1.6, p[1] * 1.6, p[2] * 5, 4, seed) - 0.5) + 0.06 * p[2] * p[2]),
  terra: (p, base, seed) => {
    const height = fbm(p[0] * 1.9, p[1] * 1.9, p[2] * 1.9, 6, seed), land = smoothstep(0.52, 0.55, height), polar = smoothstep(0.86, 0.94, Math.abs(p[2]) + (height - 0.5) * 0.2);
    const ground = mix([74, 98, 52], [156, 132, 88], smoothstep(0.55, 0.68, height));
    return mix(mix(scale([24, 58, 118], 0.85 + 0.3 * height), ground, land), [236, 242, 247], polar);
  },
  plasma: (p, base, seed) => scale(base, 0.62 + 0.7 * fbm(p[0] * 16, p[1] * 16, p[2] * 16, 3, seed)),
};

const CRATERED = { rock: 260, ice: 40, tholin: 70 };

/** 충돌구: 어두운 바닥과 밝은 테두리를 경위도 격자에 찍는다. */
function stampCraters(relief, width, height, count, seed) {
  for (let i = 0; i < count; i++) {
    const z = 2 * hash(i, 1, 0, seed) - 1, lon = 2 * Math.PI * hash(i, 2, 0, seed), size = 0.014 + 0.14 * hash(i, 3, 0, seed) ** 6;
    const cosLat = Math.sqrt(1 - z * z), lat = Math.asin(z), cx = cosLat * Math.cos(lon), cy = cosLat * Math.sin(lon);
    const reach = size * 1.5, top = Math.max(0, Math.floor((0.5 - (lat + reach) / Math.PI) * height)), bottom = Math.min(height - 1, Math.ceil((0.5 - (lat - reach) / Math.PI) * height));
    for (let y = top; y <= bottom; y++) {
      const rowLat = (0.5 - (y + 0.5) / height) * Math.PI, c = Math.cos(rowLat), pz = Math.sin(rowLat);
      const span = Math.min(width / 2, Math.ceil(reach / Math.max(0.02, c) / (2 * Math.PI) * width) + 1), middle = Math.floor(lon / (2 * Math.PI) * width);
      for (let k = -span; k <= span; k++) {
        const x = ((middle + k) % width + width) % width, a = ((x + 0.5) / width) * 2 * Math.PI;
        const dot = c * Math.cos(a) * cx + c * Math.sin(a) * cy + pz * z, t = Math.acos(Math.min(1, dot)) / size;
        if (t < 1.5) relief[y * width + x] += t < 0.85 ? -0.16 * (1 - 0.35 * t) : 0.2 * (1 - Math.abs(t - 1) / 0.5) * (t < 1.5);
      }
    }
  }
}

/**
 * 등장방형 표면 그림. 세로가 위도(위가 북쪽), 가로가 경도다.
 * @returns Uint8ClampedArray(width × height × 4)
 */
export function proceduralTexture(pattern, color, seed, width, height) {
  const paint = PATTERNS[pattern], base = hexToRgb(color), pixels = new Uint8ClampedArray(width * height * 4);
  const relief = new Float32Array(width * height);
  if (CRATERED[pattern]) stampCraters(relief, width, height, CRATERED[pattern], seed);
  for (let y = 0; y < height; y++) {
    const lat = (0.5 - (y + 0.5) / height) * Math.PI, c = Math.cos(lat), z = Math.sin(lat);
    for (let x = 0; x < width; x++) {
      const lon = ((x + 0.5) / width) * 2 * Math.PI, i = y * width + x, light = 1 + relief[i];
      const rgb = paint([c * Math.cos(lon), c * Math.sin(lon), z], base, seed);
      pixels[i * 4] = rgb[0] * light;
      pixels[i * 4 + 1] = rgb[1] * light;
      pixels[i * 4 + 2] = rgb[2] * light;
      pixels[i * 4 + 3] = 255;
    }
  }
  return pixels;
}
