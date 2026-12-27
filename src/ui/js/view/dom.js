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

/** 바뀐 것만 쓴다. 같은 글자라도 다시 쓰면 브라우저가 화면을 새로 그리므로, 매초 부르는 곳에서는 가만히 있어도 CPU를 쓴다. */
export function setText(node, text) {
  if (node.textContent !== text) node.textContent = text;
}

export function setClass(node, name) {
  if (node.className !== name) node.className = name;
}

export function colorDot(color) {
  const dot = element('span', { className: 'dot' });
  dot.style.backgroundColor = color;
  return dot;
}

export const moveTo = (node, x, y) => {
  node.style.transform = `translate(${Math.round(x)}px, ${Math.round(y)}px)`;
};
