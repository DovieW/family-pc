import { observation, disclosure } from './activity.js';

import { budgetMonitor } from './budget.js';

const source=crypto.randomUUID().replaceAll('-','');
const enforce=budgetMonitor();
let cutoffFailed=false,refresh;
const version = chrome.runtime.getManifest().version;
const alarm = 'family-pc-status';
let deferredBlock, refocus, port, pending, busy = false, dirty = false, timer, lastAttempt, missed = 0;

function reset() {
  const old = port;
  port = null;
  pending?.reject(new Error('Windows is unavailable'));
  pending = null;
  old?.disconnect();
}
function exchange(signal) {
  if (!port) {
    const channel = chrome.runtime.connectNative('app.family_pc.requests');
    port = channel;
    channel.onDisconnect.addListener(() => {
      void chrome.runtime.lastError;
      if (port === channel) reset();
    });
    channel.onMessage.addListener(result => {
      if (port === channel) pending?.resolve(result.reporting);
    });
  }
  return new Promise((resolve,reject) => {
    const timeout = setTimeout(reset,5500);
    const finish = fn => result => {clearTimeout(timeout);pending=null;fn(result);};
    pending={resolve:finish(resolve), reject:finish(reject)};
    try { port.postMessage({action:'report', signal:{version,...signal}}); }
    catch { reset(); }
  });
}
function indicator(mode) {
  const text = !mode ? '!' : mode.level === 'off' ? '' : 'ON';
  const title = !mode ? 'Family PC · Check the Windows connection' : 'Family PC · ' + disclosure(mode);
  void chrome.action.setTitle({title});
  void chrome.action.setBadgeText({text});
  void chrome.action.setBadgeBackgroundColor({color:mode?'#155848':'#934825'});
}
async function inspect(blocked = null) {
  if (busy) { dirty=true;if (blocked) deferredBlock=blocked;return; }
  blocked ??= deferredBlock;
  deferredBlock=undefined;
  busy=true;
  dirty=false;
  clearTimeout(refresh);
  let poll=false;
  lastAttempt=Date.now();
  try {
    const mode=await exchange({probe:true});
    if (!mode) throw new Error('Update Windows');
    indicator(mode);
    let sample={focused:false};
    if (mode.media || mode.level!=='off' || mode.required) {
      const active=await chrome.windows.getLastFocused();
      if (active?.focused && !active.incognito) {
        sample.focused=true;
        if(mode.media || mode.level!=='off') {
          const [tab]=await chrome.tabs.query({windowId:active.id,active:true});
          const denied=blocked && blocked.tabId===tab?.id;
          sample=observation(denied?{...tab,url:blocked.url,title:''}:tab,mode,Boolean(denied));
        }
      }
    }
    // Probe first so the old Windows host can still read the message during
    // a staged update. The per-worker ID is never stored in browser storage.
    if(mode.profiles) {
      sample.source=source;
      if(cutoffFailed)sample.cutoffFailed=true;
    }
    const reply=await exchange(sample);
    if (!reply) throw new Error('No reporting reply');
    poll=Boolean(reply.budget || reply.media || reply.level!=='off' || reply.required);
    cutoffFailed=!await enforce(reply.budget,chrome.tabs,reply.budget?chrome.runtime.getURL('limit.html'):'');
    if(cutoffFailed)indicator(null);
    missed=0;
  } catch {
    reset();
    indicator(null);
    missed=Math.min(missed+1,5);
  } finally {
    busy=false;
    if(dirty) schedule();
    else if(poll || missed) refresh=setTimeout(schedule,missed?Math.min(30000,1000*2**missed):4500);
  }
}
// Coalesce navigation bursts. Never queue a list of pages or persist browsing
// data in the browser. A heartbeat also refreshes settings after service recovery.
function schedule() {
  if (timer) return;
  const wait = Math.max(200,(lastAttempt??0)+(missed?1000*2**missed:750)-Date.now());
  timer=setTimeout(()=>{timer=undefined;void inspect();},wait);
}
async function initialize() {
  if (!(await chrome.alarms.get(alarm))) await chrome.alarms.create(alarm,{periodInMinutes:0.5});
  schedule();
}
chrome.runtime.onInstalled.addListener(initialize);
chrome.runtime.onStartup.addListener(initialize);
chrome.alarms.onAlarm.addListener(a=>{if(a.name===alarm)schedule();});
function focusChanged() {
  schedule();
  // The PC companion samples its foreground application every two seconds.
  // Confirm the focused tab again after a window switch, without holding a URL.
  clearTimeout(refocus);
  refocus=setTimeout(schedule,2250);
}
chrome.windows.onFocusChanged.addListener(focusChanged);
chrome.tabs.onActivated.addListener(schedule);
chrome.tabs.onUpdated.addListener((_id,change,tab)=>{
  if(tab.active && !tab.incognito && ('url' in change || 'title' in change || 'audible' in change ||
      'mutedInfo' in change || change.status==='complete'))schedule();
});
chrome.webNavigation.onErrorOccurred.addListener(detail=>{
  if(detail.frameId===0 && detail.error==='net::ERR_BLOCKED_BY_ADMINISTRATOR')void inspect(detail);
});
void initialize();
focusChanged();
