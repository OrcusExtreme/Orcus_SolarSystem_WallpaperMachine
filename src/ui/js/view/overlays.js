// 툴팁, 상세 패널, 겹친 천체 선택 목록, 라벨. 내용은 panel-model이 만들고 여기서는 배치만 한다.
import { placeLabels, placeTooltip } from '../core/hit.js';
import { fullNameOf, nameOf, t, textOf } from '../core/i18n.js';
import { loupeNote, panelModel, tooltipModel } from '../core/panel-model.js';
import { byId, colorDot, element, moveTo } from './dom.js';

/** 확대 구체의 한 변 [CSS px]. style의 .loupe와 같은 값이다. */
const LOUPE_PX = 148;
/** 화면에서 이미 이만큼 크면 확대 구체를 붙이지 않는다 [CSS px]. */
const LOUPE_BELOW_PX = 50;

export function createTooltip() {
  const root = byId('tooltip'), canvas = element('canvas', { className: 'loupe' });
  return {
    get visible() { return !root.hidden; },
    /** 그려야 할 확대 구체. 지금 보이지 않으면 null */
    get loupe() { return !root.hidden && canvas.isConnected ? canvas : null; },
    hide() {
      root.hidden = true;
    },
    /**
     * @param textured 표면 그림을 쓰는 화면인가
     * @param avoid 가리지 않을 사각형
     */
    show(region, telemetry, segment, clusterCount, bounds, textured, avoid) {
      const m = tooltipModel(region.body, telemetry, segment, clusterCount), size = Math.round(LOUPE_PX * (window.devicePixelRatio || 1));
      if (canvas.width !== size) canvas.width = canvas.height = size;
      root.replaceChildren(
        ...(region.rendered < LOUPE_BELOW_PX ? [canvas, element('div', { className: 'note caption', textContent: loupeNote(region.body, textured) })] : []),
        element('div', { className: 'names' }, colorDot(m.color), element('strong', { textContent: m.name }), element('span', { textContent: m.otherName })),
        element('div', { className: 'chips' },
          ...m.chips.map(c => element('span', { className: 'badge', textContent: c })),
          m.accuracy && element('span', { className: m.approximate ? 'badge approx' : 'badge', textContent: m.accuracy })),
        element('div', { textContent: region.body.kind === 'star' ? m.distance : t('tip.sunDistance', m.distance) }),
        m.badges ? element('div', { className: 'note', textContent: m.badges }) : null,
        m.overlap ? element('div', { className: 'overlap', textContent: m.overlap }) : element('div', { className: 'note', textContent: t('tip.click') }));
      root.hidden = false;
      const at = placeTooltip({ x: region.x, y: region.y, r: region.rendered }, { w: root.offsetWidth, h: root.offsetHeight }, bounds, avoid);
      moveTo(root, at.x, at.y);
    },
  };
}

/**
 * @param onSelect (id | null) => void
 * @param onPin (pinned) => void. 고정할 수 없는 화면이면 null
 * @param onLink (linkId) => void. 외부 링크를 열 수 없는 화면이면 null
 */
export function createPanel(onSelect, { onPin = null, onLink = null } = {}) {
  const root = byId('panel');
  let live = null, pinned = false;

  const rowNodes = rows => rows.flatMap(r => [
    element('dt', { textContent: r.label }),
    element('dd', { textContent: r.value, className: r.unknown ? 'unknown' : '' },
      r.linkId && onLink
        ? element('button', { type: 'button', className: 'open', textContent: '↗', title: t('link.open'), aria: { label: t('link.open') }, on: { click: () => onLink(r.linkId) } })
        : null),
  ]);

  function paintPin(node) {
    node.setAttribute('aria-pressed', String(pinned));
    node.title = t(pinned ? 'panel.unpinTip' : 'panel.pinTip');
  }

  function pinButton() {
    const node = element('button', { type: 'button', className: 'pin', textContent: '📌', aria: { label: t('panel.pin') }, on: { click: () => onPin(!pinned) } });
    paintPin(node);
    return node;
  }

  const header = (title, note, color) => element('header', {},
    color ? colorDot(color) : null,
    element('h2', { textContent: title }, note ? element('small', { textContent: note }) : null),
    element('span', { className: 'spring' }),
    onPin ? pinButton() : null,
    element('button', { type: 'button', className: 'close', textContent: '×', title: t('panel.closeTip'), aria: { label: t('panel.close') }, on: { click: () => onSelect(null) } }));

  const link = (id, name, detail) => element('button', { type: 'button', className: 'link', on: { click: () => onSelect(id) } },
    element('span', { textContent: name }), element('span', { textContent: detail }));

  function open() {
    root.scrollTop = 0;
    root.hidden = false;
  }

  return {
    get isOpen() { return !root.hidden; },
    close() {
      root.hidden = true;
      live = null;
    },
    /** 고정됐는지는 Host가 정한다. */
    setPinned(value) {
      pinned = value;
      const node = root.querySelector('.pin');
      if (node) paintPin(node);
    },
    /** 태양계 화면 위에 띄울 때의 자리. 따로 창을 쓰면 부르지 않는다. @param side left, right */
    place(side, bottom) {
      root.className = side;
      root.style.maxHeight = `${Math.max(160, bottom - 32)}px`;
    },
    showBody(body, telemetry, segment, catalog) {
      const m = panelModel(body, telemetry, segment, catalog);
      root.replaceChildren(
        header(m.name, m.otherName, m.color),
        element('span', { className: 'badge', textContent: m.classLabel }),
        ...(m.summary ? [element('p', { textContent: m.summary })] : []),
        ...m.sections.map(s => {
          const list = element('dl', {}, ...rowNodes(s.rows ?? []));
          if (s.id === 'live') live = list;
          return element('section', {}, element('h3', { textContent: s.title }),
            s.links ? element('div', {}, ...s.links.map(l => link(l.id, l.name, l.detail))) : list);
        }));
      open();
    },
    /** 1초마다 위치 값만 바꾼다. 스크롤과 포커스는 그대로 둔다. */
    updateLive(rows) {
      live?.replaceChildren(...rowNodes(rows));
    },
    /** 겹친 천체 중에서 고르는 목록 */
    showPicker(choices) {
      live = null;
      root.replaceChildren(header(t('panel.overlap'), null, null), ...choices.map(c => link(c.id, fullNameOf(c), textOf(c).classLabel)));
      open();
      root.querySelector('.link')?.focus();
    },
  };
}

export function createLabels() {
  const root = byId('labels'), nodes = new Map(), slots = new Map();
  const measure = new OffscreenCanvas(1, 1).getContext('2d');
  measure.font = '12px "Segoe UI Variable Text", "Malgun Gothic", "Segoe UI", sans-serif';
  const widths = new Map();
  const widthOf = text => {
    if (!widths.has(text)) widths.set(text, Math.ceil(measure.measureText(text).width) + 10);
    return widths.get(text);
  };
  const rank = { star: 1, planet: 2, dwarf_planet: 3, dwarf_candidate: 4, moon: 5 };

  return {
    /** 말이 바뀌면 이미 만든 이름표를 버린다. */
    clear() {
      for (const node of nodes.values()) node.remove();
      nodes.clear();
    },
    update(regions, mode, selectedId, hoveredId, bounds, avoid) {
      const priority = r => (r.id === selectedId ? -2 : r.id === hoveredId ? -1 : rank[r.kind] ?? 6);
      const items = mode === 'none' ? [] : [...regions]
        .sort((a, b) => priority(a) - priority(b))
        .map(r => ({ id: r.id, x: r.x, y: r.y, r: r.extent, w: widthOf(nameOf(r.body)), h: 18, region: r }));
      const byRegion = new Map(items.map(i => [i.id, i.region]));
      const placed = placeLabels(items, bounds, slots, mode === 'all', avoid);
      const shown = new Set(placed.map(p => p.id));
      for (const [id, node] of nodes) if (!shown.has(id)) {
        node.remove();
        nodes.delete(id);
      }
      for (const p of placed) {
        let node = nodes.get(p.id);
        if (!node) {
          node = element('span', { textContent: nameOf(byRegion.get(p.id).body) });
          nodes.set(p.id, node);
          root.append(node);
        }
        node.className = p.id === selectedId ? 'label selected' : byRegion.get(p.id).kind === 'planet' || byRegion.get(p.id).kind === 'star' ? 'label' : 'label minor';
        moveTo(node, p.x, p.y);
      }
    },
  };
}

export function updateRing(node, region) {
  node.hidden = !region;
  if (!region) return;
  const radius = region.extent + 7;
  node.style.width = node.style.height = `${radius * 2}px`;
  moveTo(node, region.x - radius, region.y - radius);
}
