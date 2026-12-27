// HUD의 축척 문구.
import { fixed, significant } from './format.js';
import { t } from './i18n.js';

export const zoomText = zoom => (zoom >= 10 ? zoom.toFixed(0) : String(Number(zoom.toFixed(1))));

/** @param auPx 선형일 때 1 AU의 길이 [px] */
export function distanceText(law, auPx, zoom) {
  const name = t(`law.${law}`);
  return law === 'linear'
    ? t('hud.linear', name, auPx >= 100 ? fixed(auPx, 0) : significant(auPx, 3), zoomText(zoom))
    : t('hud.nonlinear', name, zoomText(zoom));
}

export function sizeText(sizing) {
  if (sizing.exact) return t('hud.sizeExact');
  return sizing.multiplier === null
    ? t('hud.sizeEarth', significant(sizing.earthPx, 2))
    : t('hud.sizeFactor', significant(Number(sizing.multiplier.toPrecision(2)), 2));
}
