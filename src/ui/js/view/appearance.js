// 설정에 따라 페이지 전체에 거는 것: 말, 글자 크기, 고대비.
import { getLocale, setLocale, t } from '../core/i18n.js';

/** 요소에 적어 둔 열쇠대로 글을 넣는다. data-i18n은 내용, -label은 읽어 주는 이름, -title은 설명이다. */
export function applyTexts(root = document) {
  for (const node of root.querySelectorAll('[data-i18n]')) node.textContent = t(node.dataset.i18n);
  for (const node of root.querySelectorAll('[data-i18n-label]')) node.setAttribute('aria-label', t(node.dataset.i18nLabel));
  for (const node of root.querySelectorAll('[data-i18n-title]')) node.title = t(node.dataset.i18nTitle);
}

/** @returns 말이 바뀌었으면 true */
export function useLocale(locale) {
  const changed = setLocale(locale);
  document.documentElement.lang = getLocale();
  if (changed) applyTexts();
  return changed;
}

export function applyAppearance(settings) {
  const root = document.documentElement, contrast = settings['a11y.highContrast'];
  root.style.setProperty('--scale', String(settings['a11y.textScale'] / 100));
  root.classList.toggle('contrast', contrast === 'on' || (contrast === 'auto' && window.matchMedia('(prefers-contrast: more), (forced-colors: active)').matches));
}
