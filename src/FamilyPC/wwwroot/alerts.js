import {installed} from './pwa.js';

function bytes(value) {
  const base=value.replaceAll('-','+').replaceAll('_','/');
  return Uint8Array.from(atob(base+'='.repeat((4-base.length%4)%4)),c=>c.charCodeAt(0));
}
export function alerts(ui) {
  const {el,info,sub,modal,request,dateTime,button,field,error,toast}=ui;
  return async function settings() {
    const form=el('form','settingsForm',info('Checking this phone…'));
    modal('Phone alerts',form);
    try {
      const state=await request('alerts');
      if(!state || !form.isConnected)return;
      const supported=window.isSecureContext && 'Notification' in window && 'PushManager' in window && 'serviceWorker' in navigator;
      form.replaceChildren(info('Alerts use the phone’s push service. Open Family PC on home Wi-Fi to review a request. No remote approvals.'));
      if(state.demo)form.append(info('Demo only. The installed dashboard can send a test alert after pairing.'));
      else if(!state.enabled)form.append(info('Phone alerts are disabled in PC options.'));
      else if(!state.available)form.append(info('Waiting for notification setup on the PC.'));
      if(!installed())form.append(info('On iPhone, add Family PC to your Home Screen, then open it from its icon before enabling alerts.'));
      if(!supported && !state.demo)form.append(info('Web Push is unavailable here. Use a supported Home Screen browser with trusted HTTPS.'));
      if(state.state)form.append(el('p','noticeBox',state.state+(state.at?' · '+dateTime(state.at):'')));
      const options=state.options;
      const flags=el('section','prefGroup');
      for(const [name,title,description] of [
        ['detailed','Show details','Include the child and domain or app name on your lock screen. No URLs or titles.'],
        ['requests','Requests','Including automatic requests when time runs out.'],
        ['reminders','Reminders','When a child nudges you.'],
        ['decisions','Replies','Follow approvals and declines from other parents.'],
        ['expirations','Ending access','When a permission expires or is revoked.'],
        ['health','Protection and PC health','Reporting failures, service checks and recovery.'],
        ['programs','Program changes','When Windows detects an installation, update or removal.'],
        ['digest','Weekly digest','A private reminder to check your weekly summary.'],
        ['blocked','Blocked access','When Family PC records a denied website or app.']]) {
        const box=Object.assign(el('input'),{name,type:'checkbox',checked:options[name]});
        box.setAttribute('role','switch');
        box.setAttribute('aria-label',title);
        flags.append(el('label','prefRow',el('span','desc',title,sub(description)),box));
      }
      const quiet=Object.assign(el('input'),{type:'checkbox',checked:!!options.quietStart});
      quiet.setAttribute('role','switch');
      quiet.setAttribute('aria-label','Quiet hours');
      flags.append(el('label','prefRow',el('span','desc','Quiet hours',sub('Uses the PC’s time zone.')),quiet));
      const hours=el('div','rangeFields',field('From','quietStart','time',options.quietStart||'21:00'),
        field('Until','quietEnd','time',options.quietEnd||'07:00'));
      quiet.onchange=()=>{hours.hidden=!quiet.checked;};
      quiet.onchange();
      const save=el('button','primary',state.subscribed?'Save alerts':'Enable alerts');
      save.disabled=!supported || !state.available;
      form.append(flags,hours,el('div','prefSave',save));
      form.onsubmit=async e=>{
        e.preventDefault();
        if(save.disabled)return;
        save.disabled=true;
        try {
          if(Notification.permission!=='granted' && await Notification.requestPermission()!=='granted')
            throw Error('Notifications are off. Allow them in system settings to continue.');
          const registration=await navigator.serviceWorker.ready;
          const applicationServerKey=bytes(state.key);
          let subscription=await registration.pushManager.getSubscription();
          const previousKey=subscription?.options?.applicationServerKey;
          const changed=previousKey && (previousKey.byteLength!==applicationServerKey.length ||
            new Uint8Array(previousKey).some((value,i)=>value!==applicationServerKey[i]));
          if(subscription && (state.expired || changed ||
              (subscription.expirationTime!=null && subscription.expirationTime<=Date.now()))) {
            const old=subscription.endpoint;
            await subscription.unsubscribe();
            subscription=await registration.pushManager.subscribe({userVisibleOnly:true,applicationServerKey});
            if(old===subscription.endpoint)throw Error('This subscription expired. Try again from your Home Screen.');
          }
          subscription??=await registration.pushManager.subscribe({userVisibleOnly:true,applicationServerKey});
          const {endpoint,keys}=subscription.toJSON();
          const next={};
          for(const box of flags.querySelectorAll('input[name]'))next[box.name]=box.checked;
          next.quietStart=quiet.checked?form.elements.quietStart.value:null;
          next.quietEnd=quiet.checked?form.elements.quietEnd.value:null;
          const saved=await request('alerts',{address:{endpoint,...keys},options:next});
          if(!saved)return;
          if(!saved.subscribed)throw Error('Couldn’t confirm phone alerts. Reopen Phone alerts and try again.');
          ui.close();toast('Alerts saved on this phone');
        }catch(e){error(e);}
        finally{save.disabled=false;}
      };
      if(state.subscribed) {
        const test=button('secondary',async()=>{
          test.disabled=true;
          try {
            if(await request('alerts/test',{}))test.textContent='Test queued';
          }catch(e){test.disabled=false;error(e);}
        },'Send a test alert');
        test.disabled=!state.enabled;
        form.append(test,button('text',async()=>{
          try {
            if(!await request('alerts',{address:null,options}))return;
            if(supported) {
              const registration=await navigator.serviceWorker.getRegistration();
              const subscription=await registration?.pushManager.getSubscription();
              await subscription?.unsubscribe();
            }
            ui.close();toast('Phone alerts off');
          }catch(e){error(e);}
        },'Turn off on this phone'));
      }
    }catch(e){error(e);}
  };
}
