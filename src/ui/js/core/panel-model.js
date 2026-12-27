// 상세 패널과 툴팁의 내용. DOM 없이 문자열만 만든다. 값이 없는 항목도 행을 남기고 '자료 미확인'으로 적는다.
import { constellationName, dateText, duration, fixed, kilometres, period, scientific, significant, UNKNOWN } from './format.js';
import { fullNameOf, has, nameOf, otherNameOf, t, textOf } from './i18n.js';
import { hasKnownPole, MAPS } from './surfaces.js';
import { calendarDate, constellationAt } from './telemetry.js';

/** 위치 자료의 출처를 여는 링크. 주소는 Host가 안다. */
const HORIZONS_LINK = 'source.horizons';

/** @param linkId 값 옆에 붙일 외부 링크의 이름. 없으면 null */
const row = (label, value, linkId = null) => ({ label, value, unknown: value === UNKNOWN, linkId });

export function sourceText(segment) {
  return segment && has(`source.${segment.source}`) ? t(`source.${segment.source}`) : UNKNOWN;
}

export const isApproximate = segment => !segment || segment.accuracy !== 'precise';

export function hasPosition(body) {
  return body.kind !== 'moon' || body.moon.mode !== 'schematic';
}

export function tooltipModel(body, telemetry, segment, clusterCount) {
  const distance = body.kind === 'star' ? t('tip.center') : hasPosition(body) ? fixed(telemetry?.sunAu, 2, ' AU') : t('tip.noPosition');
  const text = textOf(body), approximate = segment ? isApproximate(segment) : null;
  return {
    name: nameOf(body), otherName: otherNameOf(body), color: body.color,
    chips: [text.classLabel].filter(Boolean),
    distance,
    badges: text.badges.slice(0, 2).join(' · '),
    approximate,
    accuracy: approximate === null ? null : t(approximate ? 'tip.approx' : 'tip.precise'),
    overlap: clusterCount > 1 ? t('tip.overlap', clusterCount - 1) : null,
  };
}

/** 확대 구체 밑에 적는 말. 실제 모습이 아닌 것은 그렇다고 밝힌다. @param textured 표면 그림을 쓰는 화면인가 */
export function loupeNote(body, textured) {
  if (body.kind === 'star') return t('loupe.zoom');
  if (body.physical.radiusKm > 0) return t(!textured ? 'loupe.color' : MAPS[body.id] ? 'loupe.light' : 'loupe.artLight');
  return t('loupe.noSize', t(textured ? 'loupe.art' : 'loupe.color'));
}

/** 1초마다 바뀌는 값. */
export function liveRows(body, telemetry, segment, constellations) {
  if (!hasPosition(body)) return [row(t('row.position'), UNKNOWN)];
  if (!telemetry) return [row(t('row.position'), t('row.loading'))];
  const approx = isApproximate(segment);
  const rows = [];
  if (body.kind !== 'star') {
    rows.push(
      row(t('row.sunDistance'), fixed(telemetry.sunAu, 4, ' AU')),
      row('', kilometres(telemetry.sunAu, approx)),
      row(t('row.sunLight'), duration(telemetry.sunLightSeconds)));
  }
  if (body.id === 'earth') {
    rows.push(row(t('row.earthDistance'), t('row.observer')));
  } else {
    rows.push(
      row(t('row.earthDistance'), fixed(telemetry.earthAu, 4, ' AU')),
      row('', kilometres(telemetry.earthAu, approx)),
      row(t('row.earthLight'), duration(telemetry.earthLightSeconds)));
  }
  if (telemetry.position) {
    const { x, y, z } = telemetry.position;
    rows.push(
      row(t('row.speed'), fixed(telemetry.speedKmS, 2, ' km/s')),
      row(t('row.xyz'), [x, y, z].map(v => v.toFixed(4)).join(', ') + ' AU'),
      row(t('row.ecliptic'), `${fixed(telemetry.eclipticLonDeg, 2, '°')} / ${fixed(telemetry.eclipticLatDeg, 2, '°')}`));
  }
  if (body.id !== 'earth') {
    const found = telemetry.raDeg === null ? null : constellationAt(telemetry.raDeg, telemetry.decDeg, constellations.boundaries);
    rows.push(row(t('row.constellation'), constellationName(found && constellations.names[found])));
    if (telemetry.elongationDeg !== null) {
      const angle = fixed(telemetry.elongationDeg, 1, '°');
      rows.push(row(t('row.elongation'), telemetry.elongationDeg < 15 ? t('row.nearSun', angle) : angle));
    }
  }
  return rows;
}

function orbitRows(body, telemetry) {
  if (body.kind === 'moon') {
    const m = body.moon;
    return [
      row(t('row.moonOrbit'), m.mode === 'schematic' ? UNKNOWN : significant(m.aKm, 6, ' km')),
      row(t('row.period'), m.mode === 'schematic' ? UNKNOWN : period(m.periodD)),
    ];
  }
  const o = telemetry?.orbit;
  if (!o) return [row(t('row.elements'), UNKNOWN)];
  return [
    row(t('row.a'), fixed(o.a, 3, ' AU')),
    row(t('row.e'), fixed(o.e, 4)),
    row(t('row.i'), fixed(o.inclinationDeg, 2, '°')),
    row(t('row.apsides'), `${fixed(o.perihelionAu, 2)} / ${fixed(o.aphelionAu, 2, ' AU')}`),
    row(t('row.node'), fixed(o.nodeDeg, 2, '°')),
    row(t('row.argp'), fixed(o.argpDeg, 2, '°')),
    row(t('row.period'), period(o.periodDays)),
    row(t('row.nextPerihelion'), t('row.progress', dateText(calendarDate(o.nextPerihelionJd)).slice(0, 7), fixed(o.progress * 100, 1, '%'))),
  ];
}

function physicalRows(body) {
  const p = body.physical;
  return [
    row(t('row.radius'), significant(p.radiusKm, 6, ' km')),
    row(t('row.mass'), scientific(p.massKg, 4, ' kg')),
    row(t('row.density'), significant(p.densityGcc, 4, ' g/cm³')),
    row(t('row.gravity'), significant(p.surfaceGravityMs2, 4, ' m/s²')),
    row(t('row.rotation'), period(typeof p.rotationPeriodH === 'number' ? p.rotationPeriodH / 24 : null)),
    row(t('row.albedo'), significant(p.albedo, 3)),
  ];
}

function discoveryText(d) {
  if (!d?.year) return UNKNOWN;
  return d.by ? t('row.yearBy', d.year, d.by) : t('row.year', d.year);
}

/**
 * @param segment 이 천체의 세그먼트. 없으면 null
 * @returns 섹션 목록. rows는 {label, value, unknown, linkId}
 */
export function panelModel(body, telemetry, segment, catalog) {
  const moons = catalog.moons.filter(m => m.parentId === body.id);
  const parent = body.parentId && body.parentId !== 'sun' ? catalog.bodies.find(b => b.id === body.parentId) : null;
  const known = body.kind !== 'star' && !['mercury', 'venus', 'earth', 'mars', 'jupiter', 'saturn', 'moon'].includes(body.id);

  const about = [row(t('row.designation'), body.designation ?? body.nameEn)];
  if (parent) about.push(row(t('row.parent'), fullNameOf(parent)));
  if (known) about.push(row(t('row.discovery'), discoveryText(body.discovery)));

  const sections = [
    { id: 'live', title: t('sec.live'), rows: liveRows(body, telemetry, segment, catalog.constellations) },
    { id: 'about', title: t('sec.about'), rows: about },
  ];
  if (body.kind !== 'star') sections.push({ id: 'orbit', title: t('sec.orbit'), rows: orbitRows(body, telemetry) });
  sections.push({ id: 'physical', title: t('sec.physical'), rows: physicalRows(body) });
  if (moons.length > 0) {
    sections.push({
      id: 'moons', title: t('sec.moons', moons.length), links: moons.map(m => ({
        id: m.id, name: fullNameOf(m),
        detail: hasPosition(m) ? `${significant(m.moon.aKm, 4, ' km')} · ${period(m.moon.periodD)}` : t('tip.noPosition'),
      })),
    });
  }
  const visits = catalog.missions[body.id] ?? [];
  if (visits.length > 0) {
    sections.push({
      id: 'missions', title: t('sec.missions'), rows: visits.map(v =>
        row(v.eventDate, [nameOf(v), has(`event.${v.eventType}`) ? t(`event.${v.eventType}`) : v.eventType, v.agency].filter(Boolean).join(' · '), v.linkId)),
    });
  }

  const provenance = [];
  if (hasPosition(body)) {
    provenance.push(row(t('row.source'), sourceText(segment), segment && segment.source !== 'kepler' ? HORIZONS_LINK : null));
    if (segment?.solutionId) provenance.push(row(t('row.solution'), segment.solutionId));
  }
  if (body.kind === 'moon' && body.moon.mode === 'kepler') provenance.push(row(t('row.caution'), t('row.schematic')));
  provenance.push(row(t('row.surface'), MAPS[body.id]?.credit ?? t('row.procedural')));
  if (!(body.physical.radiusKm > 0)) provenance.push(row(t('row.drawnSize'), t('row.marker')));
  if (!hasKnownPole(body)) provenance.push(row(t('row.pole'), t('row.noPole')));
  sections.push({ id: 'source', title: t('sec.source'), rows: provenance });

  const text = textOf(body);
  return { name: nameOf(body), otherName: otherNameOf(body), color: body.color, classLabel: text.classLabel, summary: text.summary, sections };
}
