import {appName, systemApps, dayLabel, shiftDay} from './activity.js';
import {installed, startShell} from './pwa.js';
import {view, endView} from './live.js';
import {permissions} from './permissions.js';
import {reports} from './reports.js';
import {familyTools} from './family.js';
import {alerts} from './alerts.js';
let historyDate, report, reportOwner, period, events;
const $ = s => document.querySelector(s);
const dialog = $('#sheet');
const sectionNames = {today:'Today', inbox:'Inbox', history:'History', rules:'Rules', devices:'Devices'};
const section = () => Object.hasOwn(sectionNames, location.hash.slice(1)) ? location.hash.slice(1) : 'today';
let data, child, busy = false, tab = section(), toastTimer, offline = false, pairing = false;
let phones = [];
const noticeRoute=/^(programs|digest)\/([1-9]\d{0,18})$/;
let pendingNotice=noticeRoute.test(location.hash.slice(1)) ? location.hash.slice(1) : null;
function el(tag, cls, ...children) {
  const node = document.createElement(tag);
  if (cls) node.className = cls;
  node.append(...children);
  return node;
}
function icon(name) {
  const node = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  const use = document.createElementNS(node.namespaceURI, 'use');
  use.setAttribute('href', '#' + name);
  node.setAttribute('aria-hidden', 'true');
  node.append(use);
  return node;
}
function button(cls, click, ...children) {
  const node = el('button', cls, ...children);
  node.type = 'button';
  node.onclick = click;
  return node;
}
const sub = text => el('span', 'sub', text);
const info = text => el('p', 'info', text);
const duration = minutes => minutes >= 60
  ? Math.floor(minutes / 60) + 'h' + (minutes % 60 ? ' ' + minutes % 60 + 'm' : '')
  : minutes + 'm';
const usedTime = seconds => seconds > 0 && seconds < 60 ? '<1m' : duration(Math.floor(seconds / 60));
function clock(value) {
  if (value==='24:00') return 'midnight';
  const [hour, minute] = value.split(':');
  return (Number(hour) % 12 || 12) + ':' + minute + (hour < 12 ? ' am' : ' pm');
}
const openings = d => d.windows?.length ? d.windows.map(hours).join(', ') : d.windows ? 'Closed' : hours(d.plan);
const hours = p => clock(p.start) + ' – ' + clock(p.end);
let stampFormat,stampZone,stampSuffix;
function dateTime(value) {
  const zone=data?.displayZone || data?.timeZone || 'UTC';
  if(!stampFormat || stampZone!==zone) {
    const options={dateStyle:'medium',timeStyle:'short',timeZone:zone};
    try {
      stampFormat=new Intl.DateTimeFormat(undefined,options);
      stampSuffix='';
    } catch {
      stampFormat=new Intl.DateTimeFormat(undefined,{...options,timeZone:'UTC'});
      stampSuffix=' UTC';
    }
    stampZone=zone;
  }
  return stampFormat.format(new Date(value))+stampSuffix;
}
function toast(text) {
  $('#toast').textContent = text;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { $('#toast').textContent = ''; }, 3200);
}
function showPair() {
  endView();
  offline = false;
  $('#offline').hidden = true;
  document.title = 'Pair this device · Family PC';
  data = child = undefined;
  phones = [];
  report = reportOwner = historyDate = undefined;
  dialog.close();
  $('#content').replaceChildren();
  $('#people').replaceChildren();
  $('#dashboard').hidden = $('nav').hidden = $('#status').hidden = $('#loading').hidden = true;
  $('#pair').hidden = false;
  $('#notice').textContent = '';
}
async function request(path, payload) {
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 8000);
  try {
    const r = await fetch('/api/' + path, {
      method: payload ? 'POST' : 'GET',
      headers: { 'X-Family-PC': '1', 'Content-Type': 'application/json' },
      body: payload ? JSON.stringify(payload) : undefined,
      signal: controller.signal, cache: 'no-store'
    });
    if (r.status === 401) {
      showPair();
      if (path === 'pair') throw new Error('That code expired or doesn’t match. Get a new code on the PC.');
      return;
    }
    if (r.status === 409) {
      dialog.close();
      await refresh(true);
      throw new Error('Someone changed these rules. Review the latest settings and try again.');
    }
    if (r.status === 429) throw new Error('Too many attempts. Wait a minute before pairing again.');
    if (!r.ok) throw new Error((await r.json().catch(() => ({}))).error || 'Couldn’t complete that request.');
    return r.status === 204 ? true : await r.json();
  } catch (e) {
    if (e.name === 'AbortError' || e instanceof TypeError) {
      offline = true;
      $('#status').textContent = 'Offline';
      $('#status').dataset.stale = 'true';
      $('#loading').hidden = true;
      if (!data && $('#pair').hidden) {
        $('#offline').hidden = false;
        document.title = 'Offline · Family PC';
      } else {
        $('#notice').textContent = 'Can’t reach the PC. Check home Wi-Fi. Displayed readings may be old.';
      }
      throw new Error('Couldn’t confirm a connection to the PC.');
    }
    throw e;
  } finally { clearTimeout(timeout); }
}
function error(e) {
  (dialog.open ? $('#dialogError') : $('#notice')).textContent = e.message;
}
function modal(title, ...body) {
  $('#title').textContent = title;
  $('#body').replaceChildren(...body);
  $('#dialogError').textContent = '';
  dialog.showModal();
  dialog.scrollTop = 0;
}
$('#closeDialog').onclick = () => dialog.close();
function confirm(title, text, action, callback) {
  modal(title, el('div', 'stack', info(text), button('primary', callback, action),
    button('', () => dialog.close(), 'Cancel')));
}
function accept(next) {
  if (!next) return;
  offline = false;
  data = next;
  child = data.children.find(c => c.id === child?.id) || data.children.find(c => c.reading?.state === "active") || data.children[0];
  if (!canShare()) endView('This profile is no longer available.');
  $('#offline').hidden = $('#loading').hidden = $('#pair').hidden = true;
  $('nav').hidden = $('#dashboard').hidden = $('#status').hidden = false;
  render();
  openNotice();
}
let sequence = 0;
async function refresh(force = false) {
  if (!force && (busy || dialog.open || document.hidden || !$('#pair').hidden)) return;
  const id = ++sequence;
  try {
    const next = await request('home');
    if (!next || id !== sequence || (!force && (busy || dialog.open))) return;
    if (tab === 'history') {
      const who = next.children.find(c => c.id === child?.id) || next.children[0];
      const date = historyDate ?? who.days.at(-1).date;
      const [usage,log] = await Promise.all([request('report/'+who.id,{from:date,to:date}),
        request('events/'+who.id+'?from='+date+'&to='+date)]);
      if (!usage || !log || id !== sequence || dialog.open) return;
      period=usage;
      events=log;
      report={date,...usage.current};
      reportOwner = who.id;
    }
    if (tab === 'devices' && !next.demo) {
      const result = await request('phones');
      if (!result || id !== sequence || dialog.open) return;
      phones = result;
    }
    if (!force && !offline && data && tab !== 'devices' && tab !== 'history' &&
        next.revision === data.revision && next.fresh === data.fresh && next.applied === data.applied &&
        next.enforce === data.enforce && JSON.stringify(next.health) === JSON.stringify(data.health) &&
        JSON.stringify(next.children) === JSON.stringify(data.children)) {
      data.updated = next.updated;
      return;
    }
    accept(next);
  } catch (e) { if (!offline) error(e); $('#loading').hidden = true; }
}
async function update(change, message, owner=child.id) {
  if (busy || !data) return;
  if (offline) return error(new Error('Reconnect to the PC first.'));
  busy = true;
  sequence++;
  try {
    const next = await request('children/' + owner, { revision:data.revision, ...change });
    if (!next) return;
    dialog.close();
    accept(next);
    const saved = message + (next.demo ? ' · Demo' : !next.enforce ? ' · Preview' : '');
    if ($('#viewer').open) $('#viewInfo').textContent = saved;
    else toast(saved);
  } catch (e) { error(e); }
  finally { busy = false; openNotice(); }
}
function pause() {
  if (child.paused) return update({action:'pause', paused:false}, 'Pause removed. Schedule still applies.');
  confirm('Pause ' + child.name + '’s time?', 'With enforcement on, Windows returns to sign-in and keeps open work. The pause stays on until you resume.',
    'Pause computer time', () => update({action:'pause', paused:true}, 'Pause saved'));
}
function extra() {
  if(child.options?.activity===false || child.options?.dailyLimit===false) return preferences(false);
  const stack = el('div', 'stack', info('Extra time for ' + child.name + ' ends at midnight. Pauses and scheduled hours still apply.'));
  for (const minutes of [15, 30, 60]) stack.append(button('secondary',
    () => update({action:'bonus', minutes}, 'Added ' + duration(minutes)), 'Add ' + duration(minutes)));
  if (child.decision.bonus) stack.append(button('', () => update({action:'resetBonus'}, 'Extra time removed'), 'Remove today’s extra time'));
  modal('Give extra time', stack);
}
function row(symbol, label, detail, click) {
  const parts = [el('span','badge',icon(symbol)), el('span','desc',label,sub(detail))];
  return click ? button('row', click, ...parts, icon('right')) : el('div','row',...parts);
}
function week() {
  const peak = Math.max(60, ...child.days.map(d => d.seconds));
  const total = child.days.reduce((sum, d) => sum + d.seconds, 0);
  const chart = el('div','chart');
  for (const {date,seconds} of child.days) {
    const day = new Date(date + 'T12:00:00').toLocaleDateString('en-US',{weekday:'short'});
    const bar = el('i');
    bar.style.height = 100 * seconds / peak + '%';
    chart.append(el('div', date === child.days.at(-1).date ? 'current' : '',
      el('span','',Math.ceil(seconds/60)+'m'),el('span','bar',bar),el('b','',day)));
  }
  return el('section','card',el('div','spread',el('h2','','Last 7 days'),sub(usedTime(total) + ' total')),chart);
}
function canShare() {
  return !!(data?.fresh && !offline && child && data.joint?.host!==child.id && !child.paused && child.reading?.companion &&
    (child.shareMode === 'ask' || (child.shareMode === 'signin' && child.reading?.shareReady)) &&
    ['active','idle'].includes(child.reading.state));
}
function sharing() {
  const ready = canShare();
  const detail = ready ? data.demo ? 'Try a fictional desktop' : child.shareMode === 'ask'
    ? 'Ask '+child.name+' to share their screen' : 'Open shared display'
    : data.joint?.host===child.id ? 'Off while using the PC together' : child.shareMode === 'off' ? 'Disabled in Rules' : child.paused ? 'Paused'
    : child.reading?.companion && child.shareMode === 'signin' ? 'Waiting for sharing on the PC' : 'Needs an unlocked child session';
  const open = () => view(child,data.demo,{pause, extra, showPair, refresh, rules:() => {
    const app = child.reading?.app;
    const controls = el('div','stack');
    if (child.options?.websites!==false) controls.append(button('secondary',()=>addSite(true),'Block a website'),
      button('secondary',()=>addSite(false),'Allow a website'));
    if (app && child.options?.activity!==false && child.options?.appLimits!==false && !systemApps.has(app))
      controls.append(button('secondary',()=>appLimit(app),'Limit '+appName(app)));
    if (!controls.children.length) controls.append(info('Website filtering and current app actions are unavailable.'),
      button('secondary',()=>preferences(false),'Child controls'));
    modal('Change access',controls);
  }});
  const link = row('screen','Live View',detail,ready ? open : null);
  if (ready) link.setAttribute('aria-haspopup','dialog');
  return el('section','card rows shareRow',link);
}
function today() {
  const d = child.decision;
  const options = child.options || {};
  const tracking = options.activity !== false;
  const limited = tracking && options.dailyLimit !== false;
  const activity = { active:'Using the PC', idle:'Idle', locked:'Locked', away:'Signed out or away' };
  const live = el('span','live',tracking && child.reading?.app ? 'Now · ' + appName(child.reading.app) : activity[child.reading?.state] || 'Status unavailable');
  if (child.reading?.state !== 'active') live.dataset.state = 'quiet';
  const meter = el('meter');
  meter.max = Math.max(1, d.budget * 60);
  meter.value = Math.min(child.time?.regular??child.used, meter.max);
  meter.setAttribute('aria-label', 'Daily time used');
  const label = child.time?.exemptOnly?'Offline activities only':{ paused:'Paused', schedule:'Outside hours', limit:'Limit reached' }[d.reason];
  const remaining = duration(Math.ceil(d.remaining/60));
  const hero = el('section','hero', live, el('h1','number',usedTime(child.time?.regular??child.used)),
    el('p','', 'of ' + duration(d.budget) + ' used today'), meter,
    el('p','', label || remaining + ' left' + (d.bonus ? ' · +' + duration(d.bonus) : '')));
  if (!limited) {
    meter.hidden=true;
    const [summary,detail]=hero.querySelectorAll('p');
    summary.textContent='used today';
    detail.textContent=label || (child.time?.session || child.time?.pool?.mode==='cap' ? remaining+' left · shared time' : 'No daily limit');
    if (!tracking) {
      hero.querySelector('h1').textContent='Tracking off';
      summary.textContent='Activity is not being recorded.';
      detail.textContent=label || 'Daily time and app limits are off.';
    }
  }
  const actions = el('div','actions',button('primary',pause,icon(child.paused ? 'resume':'pause'),child.paused ? 'Resume':'Pause'),
    button('secondary',extra,icon('plus'),'Add time'));
  if (!limited) {
    actions.lastElementChild.remove();
    actions.append(button('secondary',()=>preferences(false),icon('clock'),'Controls'));
  }
  const session=family.activeSession();
  if(session.length) {
    if(limited&&!label)hero.querySelector('p:last-child').textContent=duration(Math.ceil(child.time.personal/60))+' personal time left';
    actions.lastElementChild.replaceWith(button('secondary',family.endSession,icon('close'),'End session'));
  }
  const summary = el('section','card rows',row('clock','Today’s hours',options.hours===false?'Off':openings(d),access.calendar),
    row('web','Approved sites',options.websites===false?'Filtering off':child.sites.length + ' domains',() => navigate('rules')));
  const most = child.activity.slice(0,3);
  const list = el('section','card rows',button('row',() => navigate('history'),el('span','desc','Apps today'),icon('right')));
  if (!most.length) list.append(info('No active time recorded yet.'));
  for (const entry of most) list.append(appRow(entry));
  const pending = child.requests.filter(w => w.status === 'pending');
  const inbox = pending.length ? [access.requestList(pending)] : [];
  const g=access.grants(child);
  const current=child.reading?.coverage;
  if(current?.domain && tracking && options.webHistory)hero.append(el('p','nowDomain',current.domain+(current.playing?' · Playing':'')));
  if(options.hours && d.reason==='schedule' && child.nextHours)hero.append(el('p','','Next opening · '+child.nextHours));
  summary.append(row('devices','Protection status',current?'Review Windows and Chrome signals':'Waiting for a report',()=>access.coverage()));
  const detail=options.accounting==='unlocked'?'Counts all unlocked time.':'Stops after '+options.inactiveMinutes+
    ' minutes without input'+(options.accounting==='playback'?', except during foreground playback.':'.');
  return [hero, actions, ...session, ...inbox, sharing(),...family.home(),...(g.count?[el('h2','','Temporary access'),g.list]:[]),week(), list, summary,
    info(!tracking ? 'New activity recording is off. You can still review earlier history.' : detail)];
}
function field(label, name, type, value, options={}) {
  const input = Object.assign(el('input'),{name,type,value,required:true},options);
  return el('label','',label,input);
}
function schedule() {
  const form = el('form');
  for (const key of ['school','weekend']) {
    const plan = child[key];
    form.append(el('fieldset','',el('legend','',key === 'school' ? 'Monday – Friday' : 'Saturday – Sunday'),
      field('Daily minutes',key+'Minutes','number',plan.minutes,{min:0,max:1440,inputMode:'numeric'}),
      el('div','times',field('From',key+'Start','time',plan.start), field('Until',key+'End','time',plan.end))));
  }
  form.append(el('button','primary','Save schedule'));
  form.onsubmit = e => {
    e.preventDefault();
    const values = new FormData(form);
    const plan = key => ({ minutes:Number(values.get(key+'Minutes')), start:values.get(key+'Start'), end:values.get(key+'End') });
    update({action:'schedule', school:plan('school'), weekend:plan('weekend')},'Schedule saved');
  };
  modal(child.name + '’s schedule', form);
}
function addSite(block = false) {
  const form = el('form','',field('Domain','site','text','',{autocapitalize:'none',inputMode:'url',autocorrect:'off',
    spellcheck:false,placeholder:'typing.com',maxLength:253}), info(block ? 'Block this domain and its subdomains. More specific browser rules take priority.' : 'Allows HTTPS on this domain and its subdomains in managed Edge and Chrome.'),
    el('button','primary',block ? 'Block site' : 'Approve site'));
  form.onsubmit = e => {
    e.preventDefault();
    const site = form.elements.site.value.trim().toLowerCase();
    if ((block ? child.blockedSites : child.sites).includes(site.replace(/\.+$/, ''))) return error(new Error('Already on this list.'));
    update({action:block ? 'blockSite' : 'addSite', site},'Site rule saved');
  };
  modal(block ? 'Block a site' : 'Approve a site', form);
}
let optionLabels;
async function preferences(pc = false) {
  const selected = child.id;
  const heading = pc ? 'PC options' : child.name + '’s controls';
  const form = el('form','settingsForm');
  modal(heading,form);
  form.append(info('Getting your settings…'));
  try {
    optionLabels ??= await request('options');
    if (!dialog.open || !form.isConnected || selected !== child.id || !optionLabels) return;
    const groups = pc ? optionLabels.computer : optionLabels.child;
    const saved = pc ? data.computer : child.options;
    const switches = new Map();
    const requires = new Map();
    form.replaceChildren(info(pc
      ? 'These settings apply to the entire PC. Health checks report status without starting or stopping any programs.'
      : 'Turn a control off without losing its rules. Manual pause stays available.'));
    let idle, idleEnabled, accounting, inactive, warning;
    if (!pc) {
      idleEnabled = Object.assign(el('input'), {type:'checkbox', checked:saved.idleLockMinutes>0});
      idleEnabled.setAttribute('role','switch');
      idleEnabled.setAttribute('aria-label','Idle lock');
      idle = Object.assign(el('input'), {type:'number',min:1,max:240,required:true,inputMode:'numeric',
        value:saved.idleLockMinutes || saved.savedIdleMinutes || 10,disabled:!idleEnabled.checked});
      idle.setAttribute('aria-label','Minutes away');
      accounting=el('select');
      accounting.setAttribute('aria-label','Count time');
      for(const [value,name] of [['playback','Activity and playback'],['input','Keyboard and mouse'],['unlocked','All unlocked time']])
        accounting.append(new Option(name,value));
      accounting.value=saved.accounting;
      inactive=field('Minutes before idle','inactive','number',saved.inactiveMinutes,{min:1,max:60,inputMode:'numeric'});
      warning=field('Warning minutes','warning','number',saved.warningMinutes,{min:1,max:60,inputMode:'numeric'});
      form.append(el('section','prefGroup timeConfig',el('h3','','How time counts'),accounting,el('div','rangeFields',inactive,warning)));
      const timer = el('label','idleMinutes','Minutes away',idle);
      timer.hidden=!idleEnabled.checked;
      idleEnabled.onchange=()=>{idle.disabled=timer.hidden=!idleEnabled.checked;};
      form.append(el('section','prefGroup',el('label','prefRow',
        el('span','desc','Idle lock',sub('Return to Windows sign-in after 1 to 240 minutes without input. Open work stays in place.')),idleEnabled),timer));
    }
    for (const group of groups) {
      const section = el('section','prefGroup',el('h3','',group.title));
      for (const {key,title,hint,requires:dependency,alsoRequires} of group.items) {
        if(typeof saved[key]!=='boolean')throw Error('Refresh Family PC before changing these settings.');
        const toggle=Object.assign(el('input'), {type:'checkbox', name:key, checked:saved[key]});
        toggle.setAttribute('role','switch');
        toggle.setAttribute('aria-label',title);
        switches.set(key,toggle);
        if(dependency)requires.set(key,[dependency,alsoRequires].filter(Boolean));
        section.append(el('label','prefRow',el('span','desc',title,sub(hint)),toggle));
      }
      form.append(section);
    }
    const refreshOptions = () => {
      for (const [key,dependencies] of requires) {
        const control = switches.get(key);
        control.disabled = dependencies.some(name=>switches.get(name).disabled || !switches.get(name).checked);
        control.closest('label').classList.toggle('unavailable',control.disabled);
      }
      if(!pc) {
        accounting.disabled=!switches.get('activity').checked;
        inactive.querySelector('input').disabled=accounting.disabled || accounting.value==='unlocked';
        warning.querySelector('input').disabled=switches.get('fiveMinuteWarning').disabled || !switches.get('fiveMinuteWarning').checked;
      }
    };
    form.onchange=refreshOptions;
    refreshOptions();
    const commit=el('button','primary',pc?'Save PC options':'Save controls');
    form.append(el('div','prefSave',commit));
    form.onsubmit=e=>{
      e.preventDefault();
      if(selected!==child.id || !dialog.open)return;
      const next={...saved};
      for(const [key,input] of switches)next[key]=input.checked;
      if(!pc)Object.assign(next,{idleLockMinutes:idleEnabled.checked?Number(idle.value):0,
        savedIdleMinutes:Number(idle.value)||saved.savedIdleMinutes,accounting:accounting.value,
        inactiveMinutes:Number(form.elements.inactive.value)||saved.inactiveMinutes,
        warningMinutes:Number(form.elements.warning.value)||saved.warningMinutes});
      const payload=pc?{action:'computer',computer:next}:{action:'options',options:next};
      update(payload, pc?'PC options saved':'Controls saved');
    };
  } catch(e) { if(form.isConnected)error(e); }
}

function rules() {
  const plans = el('section','card rows');
  for (const key of ['school','weekend']) {
    const plan = child[key];
    plans.append(row('clock', key === 'school' ? 'Weekdays' : 'Weekends',
      duration(plan.minutes) + ' · ' + hours(plan), schedule));
  }
  plans.append(row('today','Weekly hours & dates','Multiple openings, holidays and exceptions',access.calendar));
  const sites = el('div','card rows');
  for (const site of child.sites) {
    const remove = button('text', () => confirm('Remove this site?', site + ' will leave ' + child.name + '’s list.',
      'Remove site', () => update({action:'removeSite',site},'Site removed')), 'Remove');
    remove.setAttribute('aria-label','Remove ' + site);
    sites.append(el('div','row',icon('web'),el('span','desc',site),remove));
  }
  if (!child.sites.length) sites.append(info('No websites approved.'));
  const blocked = el('div','card rows');
  for (const site of child.blockedSites) {
    blocked.append(el('div','row',icon('web'),el('span','desc',site),button('text',() =>
      confirm('Remove block?',site + ' will leave the blocked list.', 'Remove block', () =>
        update({action:'unblockSite',site},'Block removed')),'Remove')));
  }
  if (!child.blockedSites.length) blocked.append(info('No additional blocked sites.'));
  const mode = child.webMode === 'approved';
  const apps = el('div','card rows');
  for (const [app,limit] of Object.entries(child.apps)) apps.append(row('apps',appName(app),
    limit ? duration(limit) + ' per day' : 'Blocked',() => appLimit(app)));
  if (!Object.keys(child.apps).length) apps.append(info('No app limits. Pick an app in History or add one by name.'));
  const source=child.time?.session?'Together':child.storageProfile!=null?child.time.profile:'rules';
  const usb = el('section','card rows',row('devices','Removable storage',child.storageBlocked ? 'Blocked in '+source :
    child.allowStorageUntil ? 'Allowed until '+ dateTime(child.allowStorageUntil) : 'Allowed in '+source, storageDialog));
  const modes = {signin:'Once per sign-in',ask:'Ask every time',off:'Off'};
  const sharingOptions = () => {
    const list = el('div','stack',info('Once per sign-in lets '+child.name+' share from the PC dashboard. You can view without repeat prompts until they stop or lock the PC. A visible bar shows when you’re watching.'));
    for (const [mode,name] of Object.entries(modes)) {
      const choice = button(mode === child.shareMode ? 'primary':'secondary',
        ()=>update({action:'shareMode',mode},'Live View preference saved'),name);
      choice.setAttribute('aria-pressed',String(mode === child.shareMode));
      list.append(choice);
    }
    modal('Live View access',list);
  };
  const sharingCard = el('section','card rows',row('screen','Live View',modes[child.shareMode] || 'Off',sharingOptions));
  const options=child.options || {};
  const label=options.idleLockMinutes ? 'Idle lock after '+duration(options.idleLockMinutes) : 'Idle lock off';
  const controls=el('section','card rows',row('clock','Child controls',label+' · Time, apps, sites and requests',()=>preferences(false)));
  const inactive=[];
  if(options.activity===false)inactive.push('Activity recording, daily allowance and app limits');
  else {
    if(options.dailyLimit===false)inactive.push('Daily allowance');
    if(options.appLimits===false)inactive.push('App limits');
  }
  if(options.hours===false)inactive.push('Scheduled hours');
  if(options.websites===false)inactive.push('Website filtering');
  if(options.blockIncognito===false)inactive.push('Chrome Incognito restriction');
  if(options.requests===false)inactive.push('New requests');
  const warnings=inactive.length ? [info('Off for '+child.name+' · '+inactive.join(' · '))] : [];
  controls.append(row('today','Family tools','Profiles, shared time, messages and reports',family.hub));
  return [el('h1','','Rules'), controls,...warnings,el('h2','','Time limits'),plans,usb,sharingCard,...access.accessRows(),
    el('div','spread',el('h2','',options.activity===false || options.appLimits===false ? 'Saved app limits · off':'App limits'),
      button('secondary',()=>appLimit(),icon('plus'),'Add app')),apps,
    el('h2','',options.websites===false ? 'Saved websites · off':'Website access'),el('div','card rows',row('web',mode ? 'Approved sites only' : 'Allow except blocked sites',
      'Change browsing mode',() => confirm('Switch browsing mode?', mode ? 'This opens the web except for blocked sites. More specific approvals may override blocks.' : 'Only approved sites will load. Review the list first.',
      mode ? 'Allow except blocked' : 'Use approved sites only', () => update({action:'webMode',mode:mode ? 'blocked':'approved'},'Mode saved')))),
    el('div','spread', el('h2','','Approved sites'),
    button('secondary',() => addSite(false),icon('plus'),'Add site')),sites,
    el('div','spread',el('h2','','Blocked sites'),button('secondary',() => addSite(true),icon('plus'),'Block site')),blocked,
    info('Includes subdomains over HTTPS. These rules cover managed Edge and Chrome. Other apps need separate Windows controls.'),
    info('The PC uses ' + data.timeZone + '. Extra time resets at midnight.')];
}
function installGuide() {
  const items = el('ol','steps');
  for (const [symbol,title,note] of [
    ['web','Open this page in Safari','Use home Wi-Fi and the PC’s trusted HTTPS address.'],
    ['share','Tap Share','On some iPhones, open the More menu first.'],
    ['home-add','Choose Add to Home Screen','Turn on Open as Web App if shown, then tap Add.'],
    ['devices','Open Family PC from the new icon','Pair there with a fresh code if asked.']
  ]) {
    items.append(el('li','',el('span','badge',icon(symbol)),el('div','',el('strong','',title),sub(note))));
  }
  modal('Add to Home Screen',items, info('In Chrome or Edge, choose Install Family PC in the browser menu.'),
    button('primary',()=>dialog.close(),'Got it'));
}
$('.addHome').onclick = installGuide;
function devices() {
  const pc = el('div','card',el('h2','',data.name),
    info(data.updated ? 'Last report ' + dateTime(data.updated) : 'Waiting for a first report.'),
    info(data.demo ? 'This local demo uses fictional activity.' : data.enforce ? 'Enforcement enabled' : 'Preview only. Windows limits are off.'));
  const status = {off:'Website filtering off.',written:'Policy written. Verify in the browser.', pending:'Waiting for sign-in',
    conflict:'Existing browser rules need review.', retained:'Earlier browser rules remain. Run restore.', preview:'Preview only', error:'Browser rules failed.'};
  for (const c of data.children) {
    const description = c.reading?.warning || status[c.reading?.web] || 'No current report';
    const reports=c.options?.activity===false ? ' Activity tracking off.' :
      c.reading?.companion ? ' App reporting connected.' : ' No current app connection.';
    pc.append(row('web',c.name,description+reports,()=>access.coverage(c)));
  }
  const list = el('section','card', el('h2','','Paired devices'));
  if (data.demo) list.append(info('In the installed app, the Windows administrator manages parents and pairing.'));
  for (const p of phones) {
    const revoke = async () => {
      try {
        if (!await request('phones/'+p.id+'/revoke',{})) return;
        dialog.close();
        showPair();
      } catch(e) { error(e); }
    };
    if (!p.current) {list.append(row('devices',p.parent||'Unassigned phone','Managed on Windows'));continue;}
    list.append(button('row', () => confirm('Remove device?', 'It will need a new pairing code.', 'Remove access', revoke),
      el('span','desc', 'This device · '+(p.parent||'Assign on Windows'), sub('Paired '+dateTime(p.paired)+' · Renews by '+dateTime(p.expires))), icon('right')));
  }
  const health = el('section','card',el('h2','','PC health'));
  health.append(row('devices','PC options','Health checks and automatic updates',()=>preferences(true)));
  health.append(row('activity','Health history','Recent problems and recoveries',activityLog.healthLog));
  for(const person of data.children)
    for(const [label,detail] of Object.entries(person.issues ?? {})) {
      const issue=row('devices',person.name+' · '+label,detail,()=>access.coverage(person));
      issue.classList.add('checkWarning');
      health.append(issue);
    }
  const checks = Object.entries(data.health ?? {}).sort((a,b)=>Number(needsReview(b[1]))-Number(needsReview(a[1])));
  for (const [label,value] of checks) {
    const item = row('devices',label,value);
    if (needsReview(value)) item.classList.add('checkWarning');
    health.append(item);
  }
  if (!data.health) health.append(info(data.demo ? 'The installed worker checks startup, Codex, SSH, Tailscale, sleep, updates, disk space and Windows application control.' : 'No current health report.'));
  const app = el('section','card rows', installed()
    ? row('home-add','Home Screen app','Opens in its own window')
    : row('home-add','Add to Home Screen','Launch Family PC like an app',installGuide));
  if (document.documentElement.classList.contains('online-only')) app.append(info('Offline launch is unavailable in this browser.'));
  app.append(row('inbox','Phone alerts',data.computer.notifications?'Delivery, details and quiet hours':'Disabled in PC options',phoneAlerts));
  return [el('h1','','Devices'), app, health, pc, list, info('History stays on the PC permanently. Each child’s controls determine whether Chrome domains, URLs and titles are recorded. Live View is visible and never saves frames.')];
}
const needsReview = value => value.startsWith('Check ·');
function render() {
  if (!data) return;
  document.title = sectionNames[tab] + ' · Family PC';
  const focused = document.activeElement;
  const focusIndex = [...document.querySelectorAll('main button')].indexOf(focused);
  const status = $('#status');
  const alerts = Object.values(data.health ?? {}).filter(needsReview).length+
    data.children.reduce((total,c)=>total+Object.keys(c.issues??{}).length,0);
  status.dataset.stale = String(!data.fresh || offline || alerts > 0);
  status.textContent = offline ? 'Offline' : data.demo ? 'Local demo' : !data.fresh ? 'No report'
    : alerts ? alerts + (alerts === 1 ? ' PC alert' : ' PC alerts') : 'PC online';
  const warnings = [];
  if (!data.demo && !data.enforce) warnings.push('Preview only. Time limits and new browser rules are off.');
  if (!data.fresh) warnings.push('No current Windows report. Changes may be pending.');
  else if (!data.applied) warnings.push('Saved. Waiting for Windows to read the change.');
  if (child.reading?.state === 'active' && !child.reading.companion && child.options?.activity!==false)
    warnings.push('The app companion is offline. App limits and app names are unavailable.');
  if (child.reading?.warning) warnings.push(child.reading.warning);
  const attention=Object.keys(child.issues ?? {}).filter(name=>!['USB storage','Browser policy','Child dashboard'].includes(name));
  if(attention.length)warnings.push('Check '+attention.join(', ')+' in Devices.');
  if (['conflict','error'].includes(child.reading?.storage)) warnings.push('Removable storage rules need review.');
  if (['error','conflict','retained'].includes(child.reading?.web)) warnings.push('Review browser rules in Devices.');
  $('#notice').textContent = warnings.join(' ');
  const people = $('#people');
  people.hidden = tab === 'devices' || tab==='inbox';
  const total=data.children.flatMap(c=>c.requests).filter(w=>w.status==='pending').length;
  $('#allPending').hidden=!total;
  $('#allPending').textContent=String(total);
  navigator.setAppBadge?.(total).catch(()=>{});
  people.replaceChildren(...data.children.map(c => {
    const avatar = el('span','avatar',Array.from(c.name)[0].toUpperCase());
    if (c.reading?.state === 'active') avatar.classList.add('online');
    avatar.setAttribute('aria-hidden','true');
    const b = button('',() => {child = c; render(); if (tab === "history") refresh(true);},avatar,c.name);
    const count = c.requests.filter(w => w.status === 'pending').length;
    if (count) {
      const badge = el('span','pending',String(count));
      badge.setAttribute('aria-hidden','true');
      b.append(badge);
      b.title = count + ' pending';
    }
    b.setAttribute('aria-pressed',String(c === child));
    return b;
  }));
  $('#content').replaceChildren(...({today,rules,devices,inbox:access.inbox,history:historyPage}[tab]()));
  for (const b of document.querySelectorAll('nav button')) {
    if (b.dataset.tab === tab) b.setAttribute('aria-current','page');
    else b.removeAttribute('aria-current');
  }
  if (focusIndex >= 0) document.querySelectorAll('main button')[focusIndex]?.focus({preventScroll:true});
}
function navigate(next, push = true) {
  if (push && next !== tab) history.pushState(null,'','#' + next);
  tab = next;
  render();
  window.scrollTo(0,0);
  if (next === 'devices' || next === 'history') refresh(true);
}
window.addEventListener('popstate', () => { dialog.close(); endView(); navigate(section(),false); });
$('#retry').onclick = () => refresh(true);
window.addEventListener('online', () => refresh());
$('#status').onclick = () => navigate('devices');
for (const b of document.querySelectorAll('nav button')) b.onclick = () => navigate(b.dataset.tab);
$('#pairForm').onsubmit = async e => {
  e.preventDefault();
  if (pairing) return;
  pairing = true;
  try {
    if (await request('pair',{code:$('#code').value.replaceAll(' ','')})) {
      $('#code').value = '';
      await refresh(true);
    }
  } catch(e) { error(e); }
  finally { pairing = false; }
};
const dashboardUi={extra,grant:(kind,target)=>access.grant(kind,target),hours:()=>access.grant('hours'),el,button,icon,row,info,sub,field,modal,confirm,dateTime,usedTime,duration,error,toast,appLimit,
  close:()=>dialog.close(),request,update,child:()=>child,data:()=>data,choose:p=>{child=p;render();},
  programHistory:p=>activityLog.explore(p,'programs'),
  history:p=>{child=p;historyDate=undefined;navigate('history');},archive:p=>{child=p;activityLog.explore(p,'requests');},
  site:domain=>modal(domain,el('div','stack',
    ...(family.plan().features.budgets?[button('secondary',()=>family.assignActivity(null,domain),'Assign category')]:[]),
    button('secondary',()=>access.siteLimit(domain),'Set daily website limit'),
    button('secondary',()=>access.grant('site',domain),'Allow website'),
    button('secondary',()=>confirm('Block website?',domain+' will be blocked for '+child.name+'.','Block website',
      ()=>update({action:'blockSite',site:domain},'Website blocked')),'Block website')))};
const family=familyTools(dashboardUi);
dashboardUi.family=family;
const access=permissions(dashboardUi);
const activityLog=reports(dashboardUi);
const phoneAlerts=alerts(dashboardUi);
function openNotice() {
  if(!pendingNotice || !data || busy || offline || !$('#pair').hidden || document.hidden ||
      document.querySelector('dialog[open]'))return;
  const route=pendingNotice;
  pendingNotice=null;
  const notice=noticeRoute.exec(route);
  if(!notice)return navigate(route);
  // Consume the link once, even when starting from a closed Home Screen app.
  const launch=location.hash==='#'+route;
  const target=notice[1]==='digest'?'today':'rules';
  if(launch)history.replaceState(null,'','#'+target);
  navigate(target,!launch);
  if(notice[1]==='digest')family.digestNotice(notice[2]);
  else activityLog.programNotice(notice[2]);
}
navigator.serviceWorker?.addEventListener('message',e=>{
  const {action,route}=e.data||{};
  if(action!=='open' || typeof route!=='string' || !(Object.hasOwn(sectionNames,route) || noticeRoute.test(route)))return;
  pendingNotice=route;
  openNotice();
});
for(const modal of document.querySelectorAll('dialog'))modal.addEventListener('close',openNotice);
document.addEventListener('visibilitychange',openNotice);
startShell(() => !busy && !offline && !pairing, () => { if (tab === 'devices') render(); });
document.addEventListener('visibilitychange', () => { if (!document.hidden) refresh(); });
setInterval(() => refresh(), 10000);
refresh(true);

function appRow({app,seconds}) {
  const limit = child.apps[app];
  const suffix = limit === undefined ? '' : child.options?.activity===false || child.options?.appLimits===false
    ? ' · limit off' : limit ? ' · limit ' + duration(limit) : ' · blocked';
  return row('apps',appName(app),usedTime(seconds) + suffix, systemApps.has(app) ? null : () => appLimit(app));
}
function appLimit(app = '') {
  const current = child.apps[app];
  const name = field('Program name','app','text',app,{placeholder:'msedge.exe',maxLength:75,readOnly:!!app,autocapitalize:'none',spellcheck:false});
  const fieldMinutes = field('Daily minutes · 0 to block','minutes','number',current ?? 30,{min:0,max:1440,inputMode:'numeric'});
  const form = el('form','',name,fieldMinutes,info(child.options?.activity===false || child.options?.appLimits===false
    ? 'This rule stays saved. Turn on Record activity and App limits in Child controls to apply it.'
    : 'The Windows companion minimizes this app when time runs out. Background processes can keep running.'),
    el('button','primary','Save limit'));
  if(app&&family.plan().features.budgets)form.append(button('secondary',()=>family.assignActivity(app),'Assign category'));
  if(app)form.append(button('secondary',()=>access.grant('app',app),'Temporary access'));
  if (current !== undefined) form.append(button('secondary',() => update({action:'app',app,minutes:null},'App allowed'),'Allow without a limit'));
  form.onsubmit = e => {
    e.preventDefault();
    const values = new FormData(form);
    update({action:'app',app:values.get('app'),minutes:Number(values.get('minutes'))},'App limit saved');
  };
  modal(app ? appName(app) : 'Limit an app',form);
}
function historyPage() {
  const today = child.days.at(-1).date;
  const date = historyDate ?? today;
  const picker = el('input');
  picker.type = 'date';
  picker.min = child.firstDay || today;
  picker.max = today;
  picker.value = date;
  picker.setAttribute('aria-label','Activity date');
  function select(next) {
    if (!next || next < picker.min || next > picker.max) return;
    historyDate = next === today ? undefined : next;
    render();
    refresh(true);
  }
  picker.onchange = () => select(picker.value);
  const prev = button('secondary',()=>select(shiftDay(date,-1)),'‹');
  const next = button('secondary',()=>select(shiftDay(date,1)),'›');
  prev.setAttribute('aria-label','Previous day');
  next.setAttribute('aria-label','Next day');
  next.disabled = date === today;
  prev.disabled = date === picker.min;
  const nodes = [el('h1','','Activity history'), el('div','spread dates',prev,picker,next)];
  if (!report || report.date !== date || reportOwner !== child.id) return [...nodes,info('Loading the day…')];
  const total = report.hours.reduce((sum,v)=>sum+v,0);
  const card = el('section','card',el('div','spread',el('h2','',date === today ? 'Today' : dayLabel(date)),sub(usedTime(total) + ' active')));
  const list = el('section','card rows');
  for (const a of report.apps) list.append(appRow(a));
  if (!report.apps.length) card.append(info('No activity recorded on this day.'));
  else {
    const times = el('div','hours');
    report.hours.forEach((seconds,h) => {
      if (!seconds) return;
      const bar = el('i');
      bar.style.width = Math.min(100, seconds/36)+'%';
      times.append(el('div','hour',sub(clock(String(h).padStart(2,'0')+':00')),el('span','rail',bar),sub(usedTime(seconds))));
    });
    card.append(times);
  }
  const familyReports=family.historyRows(date);
  return [...nodes,card,...(familyReports.length?[el('section','card rows',...familyReports)]:[]),...activityLog.day(child,date,period,events),...(report.apps.length ? [el('h2','','Time by app'),list] : []),
    info('History stays on this PC with no automatic deletion. App names come from the Windows companion. Missing names appear as unattributed time.')];
}

function storageDialog() {
  const stack = el('div','stack',info('This controls removable storage for ' + child.name + ' only. Windows may require reconnecting the drive or signing in again.'));
  const defaultBlocked=child.storageDefault??child.storageBlocked;
  const scoped=child.storageProfile!=null||child.time?.session||(!defaultBlocked&&child.allowStorageUntil);
  if(scoped) {
    stack.append(info('Everyday '+(defaultBlocked?'blocks':'allows')+' storage. Changing Everyday ends any USB timer and keeps profile overrides.'));
    if(child.storageProfile!=null)stack.append(info(child.time.profile+' '+(child.storageProfile?'blocks':'allows')+' storage. Edit this in Family tools → Profiles.'));
    if(child.time?.session)stack.append(info('In Together, everyone must have access. A timer only applies to '+child.name+'.'));
  }
  if((child.storageProfile??defaultBlocked)&&!child.allowStorageUntil) {
    stack.append(button('primary',()=>update({action:'usb',minutes:15},'15 minutes of storage access saved'),'Allow for 15 minutes'),
      button('secondary',()=>access.grant('usb'),'Choose another duration'));
  }
  if(scoped) {
    if(child.allowStorageUntil)stack.append(button('primary',()=>update({action:'revoke',mode:'usb'},'Temporary access ended'),'End temporary access'));
    stack.append(button('secondary',()=>update({action:'usb',paused:!defaultBlocked},'Everyday storage saved'),
      defaultBlocked?'Allow on Everyday':'Block on Everyday'));
  } else if(child.storageBlocked)stack.append(button('secondary',()=>update({action:'usb',paused:false},'Storage access allowed'),'Allow until blocked'));
  else stack.append(button('primary',()=>update({action:'usb',paused:true},'Storage blocked in rules'),'Block storage'));
  modal('Removable storage',stack);
}
