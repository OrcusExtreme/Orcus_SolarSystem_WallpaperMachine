// 페이지마다 같은 시작 절차: 오류 보고, Host 메시지 수신, 준비 알림.
import { createSender, parseEnvelope, PROTOCOL } from '../core/ipc.js';

/** @param role Host가 이 WebView에 정해 둔 역할(preview, layer, panel, settings) */
export function openPage(role) {
  const webview = window.chrome.webview;
  const send = createSender(message => webview.postMessage(message), () => Date.now());
  const reportError = (code, message, fatal = false) =>
    send('ui.error.report', { code, message: String(message).slice(0, 500), stackHash: null, fatal });

  window.addEventListener('error', e => reportError('SCRIPT', e.message));
  window.addEventListener('unhandledrejection', e => reportError('PROMISE', e.reason?.message ?? e.reason));
  document.addEventListener('securitypolicyviolation', e => reportError('CSP', `${e.violatedDirective} ${e.blockedURI}`));

  return {
    send,
    reportError,

    /** @param handlers {'host.…': payload => void}. 여기 없는 메시지는 이 역할에 오지 않아야 한다. */
    listen(handlers) {
      webview.addEventListener('message', e => {
        const message = parseEnvelope(e.data);
        if (!message.ok) reportError('IPC', message.reason);
        else if (!Object.hasOwn(handlers, message.type)) reportError('IPC', `${role}: ${message.type}`);
        else handlers[message.type](message.payload);
      });
    },

    ready({ webgl2 = false, maxTextureSize = 0 } = {}) {
      send('ui.ready', {
        protocol: PROTOCOL, role, webgl2, maxTextureSize, dpr: window.devicePixelRatio || 1,
        viewport: { w: window.innerWidth, h: window.innerHeight }, uiBuild: role,
      });
    },
  };
}
