async original => {
  // Keep both the subscription and the provider simulated. Never prompt
  // for permission, send a notification, or save a real push address.
  const home=new URL('/',original.url());
  if(home.hostname!=='127.0.0.1')throw Error('Use the loopback demo');
  const response=await original.request.get(new URL('/api/home',home).href,{headers:{'X-Family-PC':'1'}});
  if(!(await response.json()).demo)throw Error('Expected a demo');
  const context=await original.context().browser().newContext({serviceWorkers:'block',viewport:{width:393,height:852}});
  try {
    const page=await context.newPage();
    page.setDefaultTimeout(4000);
    const stale='https://web.push.apple.com/expired-endpoint';
    const renewed='https://web.push.apple.com/replacement-subscription';
    await page.addInitScript(({stale,renewed})=>{
      const calls=window.pushCalls=[];
      const fake=endpoint=>({
        endpoint, expirationTime:null,
        toJSON:()=>({endpoint,keys:{p256dh:'demo-public',auth:'demo-auth'}}),
        unsubscribe:async()=>{calls.push('unsubscribe');current=null;return true;}
      });
      let current=fake(stale);
      const registration={
        pushManager:{
          getSubscription:async()=>current,
          subscribe:async options=>{
            if(!options.userVisibleOnly || String(options.applicationServerKey)!=='4,5,6')throw Error('Invalid push options');
            calls.push('subscribe');
            return current=fake(renewed);
          }
        },
        update:async()=>{}
      };
      Object.defineProperty(window,'Notification',{value:{permission:'granted'}});
      Object.defineProperty(window,'PushManager',{value:class {}});
      Object.defineProperty(navigator,'serviceWorker',{value:{
        getRegistration:async()=>registration,register:async()=>registration,ready:Promise.resolve(registration),addEventListener(){}
      }});
    },{stale,renewed});
    const saves=[];
    const state={available:true,enabled:true,demo:false,subscribed:false,expired:true,key:'BAUG',
      state:'Subscription expired. Subscribe again.',options:{detailed:true,requests:true,reminders:true,decisions:false,
        expirations:true,health:true,blocked:false,quietStart:null,quietEnd:null}};
    await page.route('**/api/alerts',route=>{
      if(route.request().method()==='POST'){
        const posted=route.request().postDataJSON();
        saves.push(posted);
        Object.assign(state,{expired:false,subscribed:!!posted.address,options:posted.options,state:'Ready'});
      }
      return route.fulfill({json:state});
    });
    const button=name=>page.getByRole('button',{name,exact:true});
    const open=()=>page.getByRole('button',{name:/^Phone alerts/}).click();
    const save=async name=>{
      await button(name).click();
      await page.locator('#sheet').waitFor({state:'hidden'});
    };
    const calls=()=>page.evaluate(()=>window.pushCalls.join(','));
    await page.goto(home.href);
    await button('Local demo').waitFor();
    await button('Devices').click();
    await open();
    await save('Enable alerts');
    if(saves.length!==1 || saves[0].address.endpoint!==renewed || await calls()!=='unsubscribe,subscribe')
      throw Error('MT-005  app reused the provider-expired subscription');
    await open();
    await page.getByRole('switch',{name:'Show details'}).click();
    await page.getByRole('switch',{name:'Program changes'}).click();
    await save('Save alerts');
    if(saves[1].address.endpoint!==renewed || !saves[1].options.programs || saves[1].options.detailed || await calls()!=='unsubscribe,subscribe')
      throw Error('Preference change should keep a healthy subscription');
    await open();
    await save('Turn off on this phone');
    if(saves[2].address!==null || await calls()!=='unsubscribe,subscribe,unsubscribe')throw Error('Opt-out failed');
    return 'Expired address renewed once, healthy address retained on edits, opt-out removed both registrations';
  } finally {
    await context.close();
  }
}
