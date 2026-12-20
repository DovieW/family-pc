// Match the Windows request format. Restrict access hints to saved HTTPS
// domain rules. Actual navigation remains under Chrome's effective policies.
export function domain(value) {
  const name = value.trim().replace(/\.+$/, '').toLowerCase();
  if (name.length < 4 || name.length > 253 || !name.includes('.')) return '';
  const labels = name.split('.');
  if (!/[a-z]/.test(labels.at(-1))) return '';
  if (!labels.every(s => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(s))) return '';
  try {
    if (new URL('https://' + name).hostname !== name) return '';
  } catch { return ''; }
  return name;
}

export function suggested(url) {
  try {
    const page = new URL(url);
    if (page.protocol === 'https:' || page.protocol === 'http:') return domain(page.hostname);
  } catch { /* Restricted tabs may have no URL. */ }
  return '';
}

export function ruleFor(name, state) {
  for (let candidate = name; candidate.includes('.'); candidate = candidate.slice(candidate.indexOf('.') + 1)) {
    if (state.approved.includes(candidate)) return 'approved';
    if (state.blocked.includes(candidate)) return 'blocked';
  }
  return state.webMode === 'approved' ? 'request' : 'open';
}

export function displayTime(seconds) {
  const m = Math.ceil(seconds / 60);
  if (!m) return 'Time used up';
  const label = [m >= 60 ? Math.floor(m / 60) + 'h' : '', m % 60 ? m % 60 + 'm' : ''];
  return label.filter(Boolean).join(' ') + ' left';
}
