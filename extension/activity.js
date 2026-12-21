// Shared, visible family computers only. No page content or form access.
const sensitive = /access.?token|refresh.?token|id.?token|bearer|password|passwd|pwd|token|session|secret|signature|authorization|client.?secret|credential|(?:^|[^\w])(?:code|auth|key|api.?key|jwt|state|ticket|sso|sig|sid|otp|pin|assertion|samlresponse|pass|reset|verify|nonce)(?:$|[^\w])/i;
const opaque = /[A-Za-z0-9_\-]{40,}|eyJ[A-Za-z0-9_\-]{8,}\./;
function privatePart(value) {
  try {
    const plain = decodeURIComponent(decodeURIComponent(value.replaceAll('+', ' ')));
    return sensitive.test(plain) || opaque.test(plain) || plain.includes('://') || /[\u0000-\u001f]/.test(plain);
  } catch { return true; }
}
export function observation(tab, mode, blocked = false) {
  const base = {focused:false};
  if (!mode || !tab?.active || tab.incognito || tab.discarded) return base;
  const signal = {focused:true, audible:Boolean(mode.media && !blocked && tab.audible && !tab.mutedInfo?.muted)};
  if (!['domains','full'].includes(mode.level)) return signal;
  let address;
  try { address = new URL(tab.url); } catch { return signal; }
  if (!['https:','http:'].includes(address.protocol) || !address.hostname.includes('.')) return signal;
  address.username = address.password = '';
  signal.url = address.origin + '/';
  signal.blocked = blocked;
  if (mode.level === 'domains' || tab.url.length>4096 || privatePart(address.pathname)) return signal;
  address.search = address.search.slice(1).split('&').filter(p=>p && !privatePart(p)).join('&');
  if (privatePart(address.hash)) address.hash = '';
  signal.url = address.href;
  if (!blocked && tab.title && !privatePart(tab.title) && !tab.title.includes('@')) signal.title = tab.title.slice(0,320);
  return signal;
}
export function disclosure(mode) {
  if (mode?.level === 'full') return 'Your family records active websites, URLs, page titles and time on this PC.';
  if (mode?.level === 'domains') return 'Your family records active website domains and time on this PC.';
  return 'Website history is off. Requests are saved on this PC.';
}
