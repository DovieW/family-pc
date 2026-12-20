import {appName} from './activity.js';

const $ = id => document.getElementById(id);
const dialog = $('viewer'), image = $('display'), picture = $('picture');
const selectors = [...dialog.querySelectorAll('[data-mode]')];
let active;
const headers = {'X-Family-PC':'1', 'Content-Type':'application/json'};

function stop(id) {
  if (!id) return;
  fetch('/api/live/stop',{method:'POST',headers,body:JSON.stringify({id}),cache:'no-store',keepalive:true}).catch(()=>{});
}
function expanded(on) {
  dialog.classList.toggle('expanded',on);
  $('leaveFocus').hidden = !on;
  if (dialog.open) (on ? $('leaveFocus') : $('expandView')).focus({preventScroll:true});
}
function scale(factor, x = picture.clientWidth/2, y = picture.clientHeight/2) {
  if (!active) return;
  const old = active.scale;
  active.scale = Math.max(1,Math.min(factor,4));
  image.style.width = active.scale*100+'%';
  image.style.height = active.scale*100+'%';
  const ratio = active.scale / old;
  picture.scrollLeft = (picture.scrollLeft+x)*ratio-x;
  picture.scrollTop = (picture.scrollTop+y)*ratio-y;
  const zoomed = active.scale > 1;
  $('zoomView').setAttribute('aria-pressed',String(zoomed));
  $('zoomView').setAttribute('aria-label',zoomed ? 'Fit to screen':'Zoom in');
}
$('expandView').onclick = () => expanded(true);
$('leaveFocus').onclick = () => expanded(false);
$('zoomView').onclick = () => scale(active?.scale > 1 ? 1 : 2);
let pinch;
const distance = touches => Math.hypot(touches[1].clientX-touches[0].clientX,touches[1].clientY-touches[0].clientY);
picture.addEventListener('touchstart', e => {
  if (active && e.touches.length === 2) pinch = {start:Math.max(1,distance(e.touches)),zoom:active.scale};
},{passive:true});
picture.addEventListener('touchmove', e => {
  if (!pinch || !active || e.touches.length !== 2) return;
  if (e.cancelable) e.preventDefault();
  const box = picture.getBoundingClientRect();
  const [a,b] = e.touches;
  scale(pinch.zoom*distance(e.touches)/pinch.start,(a.clientX+b.clientX)/2-box.left,(a.clientY+b.clientY)/2-box.top);
},{passive:false});
for (const type of ['touchend','touchcancel']) picture.addEventListener(type,()=>{ pinch=null; });
function quality(mode) {
  if (!active) return;
  active.mode = mode;
  for (const b of selectors) b.setAttribute('aria-pressed',String(b.dataset.mode === mode));
  $('viewTip').textContent = {auto:'Rotate for landscape or pinch to zoom.',low:'Smaller picture with fewer updates.',detail:'Sharper text. Uses more Wi-Fi bandwidth.'}[mode];
}
for (const b of selectors) b.onclick = () => quality(b.dataset.mode);

function message(title,detail) {
  $('viewHeading').textContent = title;
  $('viewNote').textContent = detail;
  $('viewMessage').hidden = false;
  picture.hidden = true;
}
export function endView(reason) {
  const state = active;
  if (!state) { if (!reason) dialog.close(); return; }
  active = null;
  clearTimeout(state.timer);
  state.abort?.abort();
  stop(state.id);
  image.removeAttribute('src');
  if (state.url) URL.revokeObjectURL(state.url);
  pinch = null;
  expanded(false);
  picture.hidden = $('viewOptions').hidden = true;
  $('zoomView').disabled = $('expandView').disabled = true;
  $('viewStatus').textContent = 'Ended';
  $('viewTime').textContent = '';
  $('stopView').textContent = 'Done';
  dialog.classList.remove('streaming');
  if (reason && dialog.open) {
    message('Live View ended',reason);
    $('stopView').focus({preventScroll:true});
  } else dialog.close();
}
for (const id of ['leave','stopView']) $(id).onclick = () => endView();
dialog.addEventListener('close', () => { if (!dialog.open && active) endView(); });
window.addEventListener('pagehide', () => endView());
document.addEventListener('visibilitychange', () => {
  if (document.hidden && active) endView('Sharing stops when Family PC goes into the background.');
});

async function post(state,path,body) {
  const controller = new AbortController();
  if (path === 'frame') state.abort = controller;
  const timeout = setTimeout(()=>controller.abort(),5500);
  try {
    const r = await fetch('/api/live/'+path,{method:'POST',headers,body:JSON.stringify(body),
      signal:controller.signal,cache:'no-store',redirect:'error'});
    if (r.status === 401) {
      if (active === state) state.actions.showPair();
      throw Error('Pair your phone again.');
    }
    if (!r.ok) throw Error(({
      410:'Sharing was declined, stopped or timed out.',
      422:'The PC needs to be unlocked and running the child dashboard.',
      423:'A parent is already viewing or waiting for permission.',
      429:'Give it a moment before asking again.'
    })[r.status] || 'Sharing isn’t available right now.');
    if (path === 'request') return await r.json();
    if (r.status === 202) return null;
    const bodyType = r.headers.get('Content-Type')?.split(';')[0];
    if (bodyType !== (state.demo ? 'image/svg+xml' : 'image/jpeg')) throw Error('Unexpected picture format.');
    return await r.blob();
  } finally { clearTimeout(timeout); }
}
async function report(state,blob) {
  const url = URL.createObjectURL(blob);
  try {
    const frame = new Image();
    frame.src = url;
    await frame.decode();
    if (active !== state) return;
    const last = state.url;
    state.url = url;
    image.src = url;
    if (last) URL.revokeObjectURL(last);
    if (!last) {
      $('viewMessage').hidden = true;
      picture.hidden = false;
      dialog.classList.add('streaming');
      $('viewStatus').textContent = state.demo ? 'Demo screen' : 'Live';
      $('stopView').textContent = 'End Live View';
      $('expandView').disabled = $('zoomView').disabled = false;
    }
    const seconds = Math.max(0,Math.ceil((state.until-performance.now())/1000));
    $('viewTime').textContent = Math.floor(seconds/60)+':'+String(seconds%60).padStart(2,'0')+' left';
  } finally { if (state.url !== url) URL.revokeObjectURL(url); }
}
async function next(state) {
  try {
    if (!state.id) {
      const invite = await post(state,'request',{child:state.child});
      if (active !== state) { stop(invite.id); return; }
      state.id = invite.id;
      state.until = performance.now()+invite.seconds*1000;
    }
    const started = performance.now();
    const mode = state.mode === 'auto' && state.slow ? 'low':state.mode;
    const blob = await post(state,'frame',{id:state.id,mode});
    if (active !== state) return;
    if (blob) await report(state,blob);
    if (active !== state) return;
    const elapsed = performance.now()-started;
    if (blob) {
      state.latency = .7 * state.latency + .3 * elapsed;
      if (state.latency > 450) state.slow = true;
      if (state.latency < 170) state.slow = false;
    }
    const period = !blob ? 600 : mode === 'low' ? 580 : mode === 'detail' ? 330 : 220;
    state.timer = setTimeout(()=>next(state),Math.max(100,period-elapsed));
  } catch (e) {
    if (active === state) endView(e instanceof TypeError || e.name === 'AbortError'
      ? 'Couldn’t reach the PC. Check home Wi-Fi and ask again.' : e.message);
  }
}
export function view(child,demo,actions) {
  if (active || dialog.open || document.hidden) return;
  active = {child:child.id,actions,demo,scale:1,latency:140};
  $('viewerChild').textContent = child.name + (child.reading?.app ? ' · '+appName(child.reading.app) : '');
  image.alt = demo ? 'Fictional math exercise with three of four rectangles shaded' : child.name+'’s shared display';
  $('viewStatus').textContent = demo ? 'Demo' : 'Waiting';
  $('viewTime').textContent = '';
  $('viewOptions').hidden = false;
  $('viewInfo').textContent = '';
  $('expandView').disabled = $('zoomView').disabled = true;
  $('viewPause').onclick = actions.pause;
  $('viewExtra').hidden = child.options?.activity===false || child.options?.dailyLimit===false;
  $('viewExtra').onclick = actions.extra;
  $('viewRules').onclick = actions.rules;
  $('stopView').textContent = 'Cancel request';
  quality('auto');
  scale(1);
  const ask = child.shareMode === 'ask';
  message(demo ? 'Opening sample screen' : ask ? 'Waiting for '+child.name : 'Opening shared display',
    demo ? 'This is a fictional desktop.' : ask ? 'They can choose a display or decline. The request expires in 45 seconds.'
      : 'The sharing bar shows when you’re viewing.');
  dialog.showModal();
  next(active);
}
