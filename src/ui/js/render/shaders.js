// 구체 레이캐스트 셰이더(GLSL ES 3.00). 메시 없이 사각형 한 장 위에서 타원체, 고리, 대기를 광선으로 구한다.

export const VERTEX = `#version 300 es
uniform vec2 uCenter;   // 화면 왼쪽 아래 기준 [장치 px]
uniform vec2 uView;     // [장치 px]
uniform float uExtent;  // 사각형 반변 [장치 px]
out vec2 vOffset;       // 본체 중심에서의 거리 [장치 px], y는 위쪽
void main() {
  vec2 corner = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1)) * 2.0 - 1.0;
  vOffset = corner * uExtent;
  gl_Position = vec4((uCenter + vOffset) / uView * 2.0 - 1.0, 0.0, 1.0);
}`;

export const FRAGMENT = `#version 300 es
precision highp float;
in vec2 vOffset;
out vec4 outColor;

uniform float uRadius;       // 본체 반지름 [장치 px]
uniform mat3 uToBody;        // 화면 좌표 → 본체 고정 좌표(z = 자전축)
uniform vec3 uAxes;          // 세 축의 길이(본체 반지름 = 1)
uniform vec3 uSun;           // 태양 방향(화면 좌표)
uniform bool uStar;
uniform vec3 uColor;
uniform float uDetail;       // 표면 그림을 쓰는 정도
uniform float uAmbient;      // 밤 쪽 밝기
uniform vec4 uAtmosphere;    // 색, 세기
uniform float uAirHeight;    // 대기 두께(본체 반지름 = 1)
uniform vec2 uRing;          // 고리 안팎 반경. 바깥이 0이면 고리 없음
uniform bool uHasNight;
uniform bool uHasClouds;
uniform sampler2D uSurface;
uniform sampler2D uNight;
uniform sampler2D uClouds;
uniform sampler2D uRingStrip;

const float PI = 3.14159265;

vec4 ringAt(float r) {
  float s = (r - uRing.x) / (uRing.y - uRing.x);
  vec4 c = texture(uRingStrip, vec2(clamp(s, 0.0, 1.0), 0.5));
  return s < 0.0 || s > 1.0 ? vec4(c.rgb, 0.0) : c;
}

void main() {
  vec2 p = vOffset / uRadius;
  // 정사영 광선: 화면의 점에서 보는 사람 쪽(+z)으로
  vec3 origin = uToBody * vec3(p, 0.0), toEye = uToBody[2], sun = uToBody * uSun;

  // 타원체는 축으로 나눈 공간에서 단위 구가 된다.
  vec3 so = origin / uAxes, sd = toEye / uAxes;
  float a = dot(sd, sd), b = dot(so, sd), disc = b * b - a * (dot(so, so) - 1.0);
  // 윤곽선에서 1, 중심에서 0이고 중심에서의 거리에 비례한다.
  float limb = sqrt(max(1.0 - disc / a, 1e-9)), away = length(p);
  float inside = away < 1e-3 ? uRadius : (away / limb - away) * uRadius;
  float cover = clamp(inside + 0.5, 0.0, 1.0);

  float t = (-b + sqrt(max(disc, 0.0))) / a;
  vec3 hit = origin + t * toEye, normal = normalize(hit / (uAxes * uAxes));
  float facing = clamp(dot(normal, toEye), 0.0, 1.0), sunny = dot(normal, sun);

  // 등장방형 좌표. 경도 ±180°에서 밉맵이 튀지 않도록 이음매가 다른 두 좌표 중 매끄러운 쪽을 쓴다.
  vec3 dir = normalize(hit);
  float u = atan(dir.y, dir.x) / (2.0 * PI) + 0.5, wrapped = fract(u + 0.5) - 0.5;
  vec2 uv = vec2(fwidth(u) <= fwidth(wrapped) + 1e-5 ? u : wrapped, 0.5 - asin(clamp(dir.z, -1.0, 1.0)) / PI);
  vec3 surface = mix(uColor, texture(uSurface, uv).rgb, uDetail);

  vec3 color;
  if (uStar) {
    // 따뜻한 흰색 중심에서 주황색 가장자리로
    float grain = dot(surface, vec3(0.3, 0.55, 0.15));
    color = mix(vec3(0.93, 0.6, 0.2), vec3(1.0, 0.96, 0.85), pow(facing, 0.7)) * mix(1.0, 0.72 + 0.5 * grain, uDetail);
  } else {
    float direct = pow(clamp(sunny * 0.97 + 0.03, 0.0, 1.0), 0.8);
    if (uRing.y > 0.0 && abs(sun.z) > 1e-4) {
      float s = -hit.z / sun.z; // 태양 쪽으로 가다가 고리면과 만나는 곳
      float shade = ringAt(length((hit + s * sun).xy)).a;
      direct *= 1.0 - (s > 0.0 ? 0.8 * shade : 0.0);
    }
    if (uHasClouds) surface = mix(surface, vec3(0.96), texture(uClouds, uv).r * 0.8);
    color = surface * (uAmbient + (1.12 - uAmbient) * direct) * mix(1.0, 0.66 + 0.34 * facing, step(0.001, uAtmosphere.a));
    if (uHasNight) color += max(texture(uNight, uv).rgb - 0.06, 0.0) * 1.9 * (1.0 - smoothstep(-0.18, 0.08, sunny));
    color += uAtmosphere.rgb * uAtmosphere.a * pow(1.0 - facing, 3.0) * smoothstep(-0.25, 0.4, sunny);
  }

  // 윤곽선 밖의 대기. 빛을 더하기만 하므로 불투명도는 0이다.
  float height = max(limb - 1.0, 0.0) / uAirHeight;
  float day = smoothstep(-0.35, 0.45, dot(vec3(p / max(away, 1e-3), 0.0), uSun));
  vec4 result = vec4(uAtmosphere.rgb * uAtmosphere.a * 0.7 * exp(-3.0 * height) * (1.0 - smoothstep(1.4, 2.4, height)) * day, 0.0);

  vec4 body = vec4(color, 1.0) * cover, ring = vec4(0.0);
  bool front = false;
  if (uRing.y > 0.0 && abs(toEye.z) > 1e-4) {
    float tr = -origin.z / toEye.z;
    vec3 at = origin + tr * toEye;
    ring = ringAt(length(at.xy));
    // 본체의 그림자: 고리에서 태양으로 가는 길이 타원체에 막히는가
    vec3 ro = at / uAxes, rd = sun / uAxes;
    float rb = dot(ro, rd), blocked = rb * rb - dot(rd, rd) * (dot(ro, ro) - 1.0);
    float edge = fwidth(blocked), lit = rb < 0.0 ? 1.0 - 0.94 * smoothstep(-edge, edge, blocked) : 1.0;
    // 햇빛을 받는 면과 보는 면이 다르면 비쳐 나온 빛만 보인다.
    float side = sun.z * toEye.z > 0.0 ? 1.0 : 0.6;
    ring = vec4(ring.rgb * (0.12 + lit * side), 1.0) * ring.a;
    front = tr > t || cover == 0.0;
  }

  if (front) {
    result = body + (1.0 - body.a) * result;
    result = ring + (1.0 - ring.a) * result;
  } else {
    result = ring + (1.0 - ring.a) * result;
    result = body + (1.0 - body.a) * result;
  }
  outColor = vec4(min(result.rgb, 1.0), result.a);
}`;
