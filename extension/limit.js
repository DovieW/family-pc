import {domain,ruleFor,stoppedCategory} from './domain.js';

const $=id=>document.getElementById(id);
const host=domain(location.hash.slice(1));
const check=$('check'), act=$('act');
$('site').textContent=host;
let busy=false;
function show(message,label,action) {
  $('message').textContent=message;
  act.hidden=!label;
  act.textContent=label||'';
  act.onclick=action??null;
}
async function goBack() {
  try {
    const tab=await chrome.tabs.getCurrent();
    if(tab?.id==null || tab.url!==location.href)throw new Error();
    await chrome.tabs.goBack(tab.id);
  } catch {show('Open the website again in a new tab.');}
}
async function refresh(action='status',value) {
  if(busy)return;
  busy=check.disabled=act.disabled=true;
  $('reply').hidden=true;
  $('reply').textContent='';
  try {
    if(!host) {show('Open Family PC from Extensions to check your websites.');return;}
    const state=await chrome.runtime.sendNativeMessage('app.family_pc.requests',{action,value});
    if(!state?.options)throw new Error();
    const category=stoppedCategory(host,state.family);
    const kind=category?'category':'site', target=category?.id||host;
    if(category && !state.family.askCategory) {
      show(category.name+' time is up. Talk to a parent if you need more time.');
      return;
    }
    if(!category && !state.options.site) {
      show('Website requests are turned off. Talk to a parent if you need more time.');
      return;
    }
    const rule=ruleFor(host,state);
    const wish=state.requests.find(w=>w.kind===kind && w.target===target);
    if(wish?.note) {
      $('reply').textContent='Parent reply · '+wish.note;
      $('reply').hidden=false;
    }
    if(!state.enforce || !category && (rule==='approved' || rule==='open')) {
      show('Your family rules allow this site now. You can return when you’re ready.','Go back to the site',goBack);
    } else if(wish?.status==='pending') {
      const wait=Math.ceil(wish.waitSeconds/60);
      const nudge=state.options.reminders;
      const text=action==='remind' && state.feedback ? state.feedback+' ' : '';
      show(text+'Your request is waiting for a parent.'+
        (nudge && wait>0?' You can remind them in '+wait+(wait===1?' minute.':' minutes.'):''),
        nudge && wait===0?'Send a reminder':null,()=>refresh('remind',wish.id));
    } else {
      const text=state.feedback || (wish?.status==='declined'?'A parent declined your last request.':
        category?category.name+' time is up.':'This site is unavailable under your current rules.');
      show(text+' You can ask a parent for more time.','Ask a parent',()=>refresh(kind,target));
    }
  } catch {
    show('Can’t check with Family PC right now. Check again in a moment.');
  } finally {busy=check.disabled=act.disabled=false;}
}
// A different hash in the same tab must never reuse the old request button.
window.addEventListener('hashchange',()=>location.reload());
check.onclick=()=>refresh();
document.addEventListener('visibilitychange',()=>{if(!document.hidden)void refresh();});
void refresh();
