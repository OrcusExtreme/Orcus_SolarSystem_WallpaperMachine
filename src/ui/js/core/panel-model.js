// 상세 패널과 툴팁의 내용. DOM 없이 문자열만 만든다. 값이 없는 항목도 행을 남기고 '자료 미확인'으로 적는다.
import { constellationName, dateText, duration, fixed, kilometres, period, scientific, significant, UNKNOWN } from './format.js';
import { hasKnownPole, MAPS } from './surfaces.js';
import { calendarDate, constellationAt } from './telemetry.js';

const EVENT_LABELS = {
  flyby: '근접 통과', orbiter: '궤도 진입', lander: '착륙', rover: '탐사차', sample_return: '시료 채취', impact: '충돌', observation: '관측', planned: '예정',
};

const SOURCE_LABELS = { horizons: 'JPL Horizons', seed: 'JPL Horizons (내장 자료)', kepler: '궤도 요소로 계산한 근사값' };

const row = (label, value) => ({ label, value, unknown: value === UNKNOWN });

export function sourceText(segment) {
  return segment ? SOURCE_LABELS[segment.source] ?? UNKNOWN : UNKNOWN;
}

export const isApproximate = segment => !segment || segment.accuracy !== 'precise';

export function hasPosition(body) {
  return body.kind !== 'moon' || body.moon.mode !== 'schematic';
}

export function tooltipModel(body, telemetry, segment, clusterCount) {
  const distance = body.kind === 'star' ? '태양계의 중심' : hasPosition(body) ? fixed(telemetry?.sunAu, 2, ' AU') : '위치 자료 미확인';
  return {
    nameKo: body.nameKo, nameEn: body.nameEn, color: body.color,
    chips: [body.classLabel].filter(Boolean),
    distance,
    badges: body.badges.slice(0, 2).join(' · '),
    accuracy: segment ? (isApproximate(segment) ? '근사' : '정밀') : null,
    overlap: clusterCount > 1 ? `+${clusterCount - 1}개 겹침 · 클릭하여 선택` : null,
  };
}

/** 확대 구체 밑에 적는 말. 실제 모습이 아닌 것은 그렇다고 밝힌다. @param textured 표면 그림을 쓰는 화면인가 */
export function loupeNote(body, textured) {
  if (body.kind === 'star') return '확대';
  const surface = !textured ? '색만 표현' : MAPS[body.id] ? '현재 태양광 방향으로 확대' : '상상도 · 현재 태양광 방향';
  return body.physical.radiusKm > 0 ? surface : `${textured ? '상상도' : '색만 표현'} · 크기 자료 미확인(기본 표식)`;
}

/** 1초마다 바뀌는 값. */
export function liveRows(body, telemetry, segment, constellations) {
  if (!hasPosition(body)) return [row('현재 위치', UNKNOWN)];
  if (!telemetry) return [row('현재 위치', '불러오는 중')];
  const approx = isApproximate(segment);
  const rows = [];
  if (body.kind !== 'star') {
    rows.push(
      row('태양 거리', fixed(telemetry.sunAu, 4, ' AU')),
      row('', kilometres(telemetry.sunAu, approx)),
      row('태양빛 도달 시간', duration(telemetry.sunLightSeconds)));
  }
  if (body.id === 'earth') {
    rows.push(row('지구 거리', '관측 기준점'));
  } else {
    rows.push(
      row('지구 거리', fixed(telemetry.earthAu, 4, ' AU')),
      row('', kilometres(telemetry.earthAu, approx)),
      row('지구까지 빛의 시간', duration(telemetry.earthLightSeconds)));
  }
  if (telemetry.position) {
    const { x, y, z } = telemetry.position;
    rows.push(
      row('속도 (태양 기준)', fixed(telemetry.speedKmS, 2, ' km/s')),
      row('좌표 X, Y, Z', [x, y, z].map(v => v.toFixed(4)).join(', ') + ' AU'),
      row('황경 / 황위', `${fixed(telemetry.eclipticLonDeg, 2, '°')} / ${fixed(telemetry.eclipticLatDeg, 2, '°')}`));
  }
  if (body.id !== 'earth') {
    const found = telemetry.raDeg === null ? null : constellationAt(telemetry.raDeg, telemetry.decDeg, constellations.boundaries);
    rows.push(row('현재 별자리', constellationName(found && constellations.names[found])));
    if (telemetry.elongationDeg !== null)
      rows.push(row('태양 이각', fixed(telemetry.elongationDeg, 1, '°') + (telemetry.elongationDeg < 15 ? ' (태양 근처라 관측 불리)' : '')));
  }
  return rows;
}

function orbitRows(body, telemetry) {
  if (body.kind === 'moon') {
    const m = body.moon;
    return [
      row('궤도 반경', m.mode === 'schematic' ? UNKNOWN : significant(m.aKm, 6, ' km')),
      row('공전 주기', m.mode === 'schematic' ? UNKNOWN : period(m.periodD)),
    ];
  }
  const o = telemetry?.orbit;
  if (!o) return [row('궤도 요소', UNKNOWN)];
  return [
    row('궤도 긴반지름', fixed(o.a, 3, ' AU')),
    row('이심률', fixed(o.e, 4)),
    row('궤도 경사각', fixed(o.inclinationDeg, 2, '°')),
    row('근일점 / 원일점', `${fixed(o.perihelionAu, 2)} / ${fixed(o.aphelionAu, 2, ' AU')}`),
    row('승교점 경도', fixed(o.nodeDeg, 2, '°')),
    row('근일점 인수', fixed(o.argpDeg, 2, '°')),
    row('공전 주기', period(o.periodDays)),
    row('다음 근일점', `${dateText(calendarDate(o.nextPerihelionJd)).slice(0, 7)} (궤도의 ${fixed(o.progress * 100, 1, '%')} 진행)`),
  ];
}

function physicalRows(body) {
  const p = body.physical;
  return [
    row('반지름', significant(p.radiusKm, 6, ' km')),
    row('질량', scientific(p.massKg, 4, ' kg')),
    row('밀도', significant(p.densityGcc, 4, ' g/cm³')),
    row('표면 중력', significant(p.surfaceGravityMs2, 4, ' m/s²')),
    row('자전 주기', period(typeof p.rotationPeriodH === 'number' ? p.rotationPeriodH / 24 : null)),
    row('반사율', significant(p.albedo, 3)),
  ];
}

function discoveryText(d) {
  if (!d?.year) return UNKNOWN;
  return d.by ? `${d.year}년 · ${d.by}` : `${d.year}년`;
}

/**
 * @param segment 이 천체의 세그먼트. 없으면 null
 * @returns 섹션 목록. rows는 {label, value, unknown}
 */
export function panelModel(body, telemetry, segment, catalog) {
  const moons = catalog.moons.filter(m => m.parentId === body.id);
  const parent = body.parentId && body.parentId !== 'sun' ? catalog.bodies.find(b => b.id === body.parentId) : null;
  const known = body.kind !== 'star' && !['mercury', 'venus', 'earth', 'mars', 'jupiter', 'saturn', 'moon'].includes(body.id);

  const about = [row('지정명', body.designation ?? body.nameEn)];
  if (parent) about.push(row('모천체', `${parent.nameKo} (${parent.nameEn})`));
  if (known) about.push(row('발견', discoveryText(body.discovery)));

  const sections = [
    { id: 'live', title: '실시간 위치', rows: liveRows(body, telemetry, segment, catalog.constellations) },
    { id: 'about', title: '개요', rows: about },
  ];
  if (body.kind !== 'star') sections.push({ id: 'orbit', title: '궤도', rows: orbitRows(body, telemetry) });
  sections.push({ id: 'physical', title: '물리 제원', rows: physicalRows(body) });
  if (moons.length > 0) {
    sections.push({
      id: 'moons', title: `위성 ${moons.length}개`, links: moons.map(m => ({
        id: m.id, name: `${m.nameKo} (${m.nameEn})`,
        detail: hasPosition(m) ? `${significant(m.moon.aKm, 4, ' km')} · ${period(m.moon.periodD)}` : '위치 자료 미확인',
      })),
    });
  }
  const visits = catalog.missions[body.id] ?? [];
  if (visits.length > 0) {
    sections.push({
      id: 'missions', title: '탐사', rows: visits.map(v =>
        row(v.eventDate, `${v.nameKo} · ${EVENT_LABELS[v.eventType] ?? v.eventType}${v.agency ? ` · ${v.agency}` : ''}`)),
    });
  }

  const provenance = [];
  if (hasPosition(body)) {
    provenance.push(row('위치', sourceText(segment)));
    if (segment?.solutionId) provenance.push(row('궤도해', segment.solutionId));
  }
  if (body.kind === 'moon' && body.moon.mode === 'kepler') provenance.push(row('주의', '평균 궤도 요소로 계산한 도식적 위치'));
  provenance.push(row('표면', MAPS[body.id]?.credit ?? '절차적으로 그린 상상도'));
  if (!(body.physical.radiusKm > 0)) provenance.push(row('화면 크기', '자료가 없어 기본 표식으로 표시'));
  if (!hasKnownPole(body)) provenance.push(row('자전축', '자료가 없어 황도에 수직으로 그림'));
  sections.push({ id: 'source', title: '출처와 정확도', rows: provenance });
  return { nameKo: body.nameKo, nameEn: body.nameEn, color: body.color, classLabel: body.classLabel, summary: body.summary, sections };
}
