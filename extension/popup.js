import { disclosure } from './activity.js';
import { domain, suggested, ruleFor, displayTime } from './domain.js';

const $ = id => document.getElementById(id);
const nameField = $('domain');
const panel = document.querySelector('main');
let state;
let busy = false;
let changed = false;
let pendingView = false;
let suggestedOnce = false;

function el(tag, text, cls = '') {
  const node = document.createElement(tag);
  node.textContent = text;
  node.className = cls;
  return node;
}
function showInbox(open) {
  pendingView = open;
  $('ask').setAttribute('aria-pressed', String(!open));
  $('inbox').setAttribute('aria-pressed', String(open));
  $('compose').hidden = open;
  $('requests').hidden = !open;
}
function notice(text, error = false) {
  $('notice').textContent = text;
  $('notice').classList.toggle('error', error);
}
function refreshSite() {
  if (!state) return;
  const site = domain(nameField.value);
  const match = state.requests.some(w => w.kind === 'site' && w.target === site && w.status === 'pending');
  const rule = site ? ruleFor(site, state) : '';
  const hints = {
    approved: 'Approved for HTTPS in your family rules.',
    blocked: 'Blocked in your family rules. You can ask to change it.',
    request: 'This site needs approval.',
    open: 'No block in your saved rules. Try the HTTPS page first.'
  };
  $('rule').textContent = match ? 'You already asked. Check My requests.' :
    (hints[rule] || 'Enter a domain like typing.com, without a path or port.');
  $('send').disabled = busy || state.options?.site === false || !site || match || rule === 'approved';
  $('send').textContent = match ? 'Waiting for a reply' : rule === 'approved' ? 'Already approved' : 'Ask to open this site';
}

function render() {
  const wishes = state.requests;
  const pending = wishes.filter(w => w.status === 'pending');
  $('person').textContent = state.name;
  const opt = state.options ?? {site:true,time:true,reminders:true,hasLimit:true};
  $('site').hidden = !opt.site;
  $('extra').hidden = !opt.time;
  $('none').hidden = opt.site || opt.time;
  $('nudge-note').hidden = !opt.reminders;
  $('time').textContent = opt.hasLimit ? displayTime(state.remaining) : 'No daily limit';
  if (opt.site && !suggestedOnce) { suggestedOnce = true; void prefill(); }
  const status = {available:'Computer time available', paused:'Paused by a parent',
    limit:'Daily limit reached',schedule:'Outside computer hours'};
  $('state').textContent = state.enforce ? (status[state.reason] || 'Check My time on the PC') : 'Preview · limits off';
  $('count').textContent = pending.length || '';
  const asked = pending.some(w => w.kind === 'time');
  $('extra').disabled = asked;
  $('extra').textContent = asked ? 'Extra time requested' : 'Ask for 15 more minutes';
  $('list').replaceChildren();
  if (!wishes.length) {
    const empty = el('div', '', 'card');
    empty.append(el('h2','No requests yet'),el('p','Your website and time requests will appear here.'));
    $('list').append(empty);
  }
  for (const w of wishes) {
    const item = el('article', '', 'card');
    const row = el('div', '', 'row');
    row.append(el('strong', w.kind === 'site' ? w.target : '15 more minutes'),
      el('span', w.status.charAt(0).toUpperCase() + w.status.slice(1), 'badge ' + w.status));
    item.append(row);
    if(w.note)item.append(el('p',w.note));
    if (w.status === 'pending' && opt.reminders && (w.kind === 'site' ? opt.site : opt.time)) {
      const text = w.reminders === 1 ? '1 reminder sent' : w.reminders + ' reminders sent';
      const wait = w.waitSeconds ? ' · Try again in ' + Math.ceil(w.waitSeconds / 60) + ' min' : '';
      const remind = el('button', 'Remind a parent');
      remind.disabled = w.waitSeconds > 0;
      remind.onclick = () => send('remind',w.id);
      item.append(el('p', text + wait),remind);
    }
    $('list').append(item);
  }
  refreshSite();
  showInbox(pendingView);
}
async function send(action = 'status', value = null) {
  if (busy) return;
  busy = true;
  panel.inert = true;
  $('refresh').disabled = $('retry').disabled = true;
  notice(action === 'status' ? 'Checking your time…' : 'Sending…');
  try {
    const next = await chrome.runtime.sendNativeMessage('app.family_pc.requests', {action, value});
    if (!next || !Array.isArray(next.requests) || !Array.isArray(next.approved) || !Array.isArray(next.blocked)
        || !Number.isInteger(next.remaining) || next.remaining < 0) throw new Error('No current profile');
    $('disclosure').textContent = disclosure(next.reporting);
    $('disabled').hidden = next.options?.enabled !== false;
    if (!$('disabled').hidden) {
      state = null;
      panel.hidden = $('offline').hidden = true;
      $('list').replaceChildren();
      nameField.value = '';
      suggestedOnce = changed = false;
      notice('');
      return;
    }
    state = next;
    if (action !== 'status') pendingView = true;
    render();
    panel.hidden = false;
    $('offline').hidden = true;
    notice(state.feedback || '');
  } catch {
    $('disabled').hidden = true;
    panel.hidden = true;
    $('offline').hidden = false;
    notice(action === 'status' ? '' : 'Couldn’t confirm delivery.', true);
    state = null;
  } finally {
    busy = false;
    panel.inert = false;
    $('refresh').disabled = $('retry').disabled = false;
    refreshSite();
  }
}
$('ask').onclick = () => { notice(''); showInbox(false); };
$('inbox').onclick = () => { notice(''); showInbox(true); };
$('extra').onclick = () => send('time');
$('retry').onclick = $('refresh').onclick = () => send();
$('site').onsubmit = event => {
  event.preventDefault();
  refreshSite();
  if (state && !$('send').disabled) send('site',domain(nameField.value));
};
nameField.oninput = () => { changed = true; refreshSite(); };

// activeTab is available only on invocation. The full URL never enters the
// request payload, persistent storage, logs, or the native helper.
async function prefill() {
  try {
    const [tab] = await chrome.tabs.query({active:true,currentWindow:true});
    if (state && state.options?.site !== false && !changed && tab && !tab.incognito) {
      nameField.value = suggested(tab.url);
      refreshSite();
    }
  } catch { /* Manual entry also works on browser error pages. */ }
}
void send();
