// DOM은 요소 생성과 textContent로만 만든다. 문자열을 HTML로 해석하는 경로가 없다.

export const byId = id => document.getElementById(id);

/** @param props className, title, type 같은 속성과 on(이벤트 이름 → 처리기), aria(이름 → 값) */
export function element(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [name, value] of Object.entries(props)) {
    if (name === 'on') for (const [event, handler] of Object.entries(value)) node.addEventListener(event, handler);
    else if (name === 'aria') for (const [key, state] of Object.entries(value)) node.setAttribute(`aria-${key}`, String(state));
    else node[name] = value;
  }
  node.append(...children.filter(c => c !== null && c !== undefined));
  return node;
}

export function colorDot(color) {
  const dot = element('span', { className: 'dot' });
  dot.style.backgroundColor = color;
  return dot;
}

export const moveTo = (node, x, y) => {
  node.style.transform = `translate(${Math.round(x)}px, ${Math.round(y)}px)`;
};
