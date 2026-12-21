async original=>{
 const origin='http://127.0.0.1:5085';
 const ctx=await original.context().browser().newContext({serviceWorkers:'block',viewport:{width:390,height:844}});
 try{
 const popup=await ctx.newPage(),parent=await ctx.newPage(),screen=await ctx.newPage();
 await popup.setViewportSize({width:372,height:600});
 const errors=[];
 for(const p of [popup,parent,screen])p.on('pageerror',e=>errors.push(e.message));
 const manifest=await (await original.request.get(origin+'/popup/manifest.json')).json();
 if(!manifest.version||manifest.manifest_version!==3)throw Error('Missing packaged extension version');
 const installBridge=async (p,mode='')=>p.addInitScript(({mode,manifest})=>{
    window.chrome??={};
    const tab={id:41,active:true,audible:true,url:mode==='profile'?'https://play.video.example/watch?private=hidden':mode==='budget'?'https://film.example/video?private=hidden':'https://biology.example/lesson/42?t=discard#section'};
    const event=()=>{let listener;return {addListener:f=>listener=f,emit:arg=>listener?.(arg)}};
    Object.defineProperty(window.chrome,'tabs',{value:{
      onActivated:event(),onUpdated:event(),query:async()=>[tab],get:async()=>tab,
      getCurrent:async()=>({id:41,url:location.href}),goBack:async()=>window.wentBack=true,
      update:async(id,change)=>{if(id===tab.id)window.cutoff=change;}
    }});
    const sendNativeMessage=async(host,message)=>{
        if(host!=='app.family_pc.requests')throw Error('invalid host');
        const text=new TextEncoder().encode(JSON.stringify(message)),buffer=new Uint8Array(4+text.byteLength);
        new DataView(buffer.buffer).setUint32(0,text.byteLength,true); buffer.set(text,4);
        const res=await fetch('/test-native'+(mode?'?'+mode:''),{method:'POST',headers:{'Content-Type':'application/octet-stream'},body:buffer});
        if(!res.ok)throw Error('transport '+res.status);
        const bytes=await res.arrayBuffer();
        if(new DataView(bytes).getUint32(0,true)!==bytes.byteLength-4)throw Error('native framing');
        return JSON.parse(new TextDecoder().decode(bytes.slice(4)));
    };
    Object.defineProperty(window.chrome,'runtime',{value:{sendNativeMessage,getManifest:()=>manifest,
       onInstalled:event(),onStartup:event(),getURL:name=>location.origin+'/popup/'+name,
       connectNative(host){
         const port={onDisconnect:event(),onMessage:event(),disconnect(){},async postMessage(msg) {
           port.onMessage.emit(await sendNativeMessage(host,msg));
         }};
         return port;
       }
    }});
    Object.defineProperty(window.chrome,'alarms',{value:{onAlarm:event(),get:async()=>true}});
    Object.defineProperty(window.chrome,'windows',{value:{onFocusChanged:event(),getLastFocused:async()=>({id:2,focused:true})}});
    Object.defineProperty(window.chrome,'webNavigation',{value:{onErrorOccurred:event()}});
    Object.defineProperty(window.chrome,'action',{value:{setTitle(){},setBadgeBackgroundColor(){},setBadgeText(){}}});
 },{mode,manifest});
 await installBridge(popup);
 await installBridge(screen,'budget');
 const see=p=>p.locator('body').ariaSnapshot();
 const button=(p,name)=>p.getByRole('button',{name,exact:true});
 const click=async(p,name)=>{await button(p,name).click({timeout:3200});await see(p)};
 const verify=(okay,msg)=>{if(!okay)throw Error(msg)};
 const waitText=(p,t)=>p.getByText(t,{exact:true}).first().waitFor({timeout:3500});
 await popup.goto(origin+'/popup/popup.html');await see(popup);
 await button(popup,'Ask to open this site').waitFor({timeout:3300});
 verify(await popup.getByRole('textbox').inputValue()==='biology.example','unexpected autofill');
 const start=await popup.locator('#time').textContent();
 await click(popup,'Ask to open this site');
 await waitText(popup,'Request sent.');await see(popup);
 await parent.goto(origin+'/');await see(parent);
 await waitText(parent,'Approve biology.example');
 const answer=async (topic,how)=>{
   const body=parent.locator('.wish').filter({hasText:topic});
   await button(body,how).click({timeout:3500});await see(parent);
   await click(parent,how+' request');
   await body.waitFor({state:'detached',timeout:3500});
   await see(parent);
   await click(popup,'Refresh');
   await popup.locator('article').filter({hasText:topic.includes('15 more')?'15 more minutes':topic}).getByText(how==='Approve'?'Approved':'Declined',{exact:true}).waitFor({timeout:3500});
   await see(popup);
 };
 await answer('biology.example','Approve');
 await click(popup,'Ask a parent');verify(await button(popup,'Already approved').isDisabled(),'rule did not update');
 await click(popup,'Ask for 15 more minutes'); await waitText(popup,'Request sent.');await see(popup);
 await parent.reload();await see(parent);
 await answer('15 more minutes','Approve');
 const end=await popup.locator('#time').textContent();verify(start!==end,'no time change');
 await click(popup,'Ask a parent');
 await popup.getByRole('textbox').fill('stadium.example');
 await click(popup,'Ask to open this site');await waitText(popup,'Request sent.');await see(popup);
 await parent.reload();await see(parent);await answer('stadium.example','Decline');
 // Execute the packaged service worker module against the native bridge.
 // Only Chrome's tab and native transport surfaces are simulated.
 await screen.goto(origin+'/popup/popup.html');
 await screen.evaluate(()=>import('/popup/reporter.js'));
 await screen.waitForFunction(()=>window.cutoff,undefined,{timeout:5500});
 const redirect=await screen.evaluate(()=>window.cutoff);
 verify(JSON.stringify(redirect)===JSON.stringify({url:origin+'/popup/limit.html#film.example'}),'cutoff URL');
 await screen.goto(redirect.url);
 await click(screen,'Ask a parent');
 await screen.getByText(/waiting for a parent/).waitFor({timeout:4500});
 await parent.reload();await see(parent);
 await answer('film.example','Approve');
 await click(screen,'Check again');
 await click(screen,'Go back to the site');
 verify(await screen.evaluate(()=>window.wentBack),'return after approval');
 await click(parent,'Rules');await see(parent);
 await parent.getByRole('button',{name:/^Website · biology\.example 30m left/}).waitFor({timeout:4500});
 verify(await parent.getByText('biology.example',{exact:true}).count()===0,'temporary site entered permanent approvals');
 verify(!(await see(parent)).includes('stadium.example'),'declined domain entered rules');
 const preference=async(name,value)=>{
   await parent.getByRole('button',{name:/^Child controls/}).click({timeout:3600});await see(parent);
   const toggle=parent.getByRole('switch',{name,exact:true});
   await toggle.evaluate(el=>el.scrollIntoView({block:'center'}));
   await toggle.setChecked(value,{timeout:3400});
   await see(parent);
   await click(parent,'Save controls');
   await parent.locator('#sheet').waitFor({state:'hidden',timeout:3500});
   await click(popup,'Refresh');
   await popup.locator('#refresh:enabled').waitFor({timeout:3500});
   await see(popup);
 };
 await preference('Chrome popup',false);
 await waitText(popup,'Chrome requests are off');
 verify(!(await see(popup)).includes('biology.example') && !await popup.locator('main').isVisible(),'disabled popup contents');
 await preference('Chrome popup',true);
 await waitText(popup,'biology.example');
 await preference('Record activity',false);
 await click(popup,'Ask a parent');
 await waitText(popup,'No daily limit');
 verify(!await button(popup,'Ask for 15 more minutes').count() && await popup.getByRole('textbox').count()===1,'disabled time action');
 await preference('Filter websites',false);
 await waitText(popup,'New requests are off. You can still check previous replies.');
 verify(!await popup.getByRole('textbox').count(),'disabled website action');
 await preference('Record activity',true);
 const headers={'X-Family-PC':'1',Origin:origin};
 const home=async()=>await (await parent.request.get(origin+'/api/home',{headers})).json();
 const sample=await (await parent.request.get(origin+'/test-templates',{headers})).json();
 const first=await home();
 const enabled=await parent.request.post(origin+'/api/children/mia',{headers,data:{revision:first.revision,action:'family',family:sample}});
 verify(enabled.ok(),'could not enable the fictional profiles');
 await popup.reload();
 await popup.getByLabel('Profiles and time').selectOption('profile:free',{timeout:4500});
 await popup.getByLabel('Reason (optional)').fill('My homework is finished');
 await click(popup,'Ask to switch');await waitText(popup,'Request sent.');
 await parent.goto(origin+'/#today');await parent.reload();
 await waitText(parent,'My homework is finished');
 await answer('Free time','Approve');
 verify((await home()).children[0].time.profile==='Free time','approved profile did not reach the dashboard');
 await click(popup,'Ask a parent');
 await popup.getByLabel('Profiles and time').selectOption('category:games',{timeout:4000});
 await click(popup,'Ask for more time');await waitText(popup,'Request sent.');
 await parent.reload();await answer('Games','Approve');
 const today=(await home()).children[0];
 verify(today.time.categories.find(c=>c.id==='games').minutes===75,'missing thirty minute activity top-up');
 verify(today.decision.budget===first.children[0].decision.budget,'activity credit extended the regular allowance');
 // A site approval cannot undo a separate category restriction. Make
 // Videos unavailable under the active profile with site timers disabled.
 await click(parent,'Rules');
 await preference('Filter websites',true);
 await preference('Website history',true);
 await preference('Website time limits',false);
 const profile=sample.children.mia.profiles.find(p=>p.id==='free');
 profile.limits.movies=0;
 profile.sites=['typing.com','video.example'];
 const write=async command=>{
   const revision=(await home()).revision;
   const result=await parent.request.post(origin+'/api/children/mia',{headers,data:{revision,...command}});
   verify(result.ok(),'fixture change failed '+command.action);
 };
 await write({action:'family',family:sample});
 await write({action:'grant',mode:'site',key:'play.video.example',minutes:30});
 const watch=await ctx.newPage();
 watch.on('pageerror',e=>errors.push(e.message));
 await installBridge(watch,'profile');
 await watch.goto(origin+'/popup/popup.html');
 await watch.evaluate(()=>import('/popup/reporter.js'));
 await watch.waitForFunction(()=>window.cutoff,undefined,{timeout:6000});
 const blocked=await watch.evaluate(()=>window.cutoff.url);
 verify(blocked===origin+'/popup/limit.html#play.video.example','a category cutoff should carry only the domain');
 await watch.goto(blocked);
 await watch.getByText(/Videos time is up/).waitFor({timeout:4200});
 await click(watch,'Ask a parent');
 await watch.getByText(/waiting for a parent/).waitFor({timeout:4200});
 await parent.goto(origin+'/#today');await parent.reload();
 await answer('Videos','Approve');
 await click(watch,'Check again');await click(watch,'Go back to the site');
 verify(await watch.evaluate(()=>window.wentBack),'return after category approval');
 const after=(await home()).children[0];
 verify(after.time.categories.find(c=>c.id==='movies').remaining===1800 &&
   after.time.categories.find(c=>c.id==='games').minutes===75 && !after.options.siteLimits &&
   today.decision.budget===after.decision.budget,'another budget changed with a category approval');
 verify(errors.length===0,errors.join(';'));
 return {start,end,version:manifest.version,passed:'Packaged worker, domain and profile category cutoffs, return after approval, popup, native frames, named pipe, temporary SQLite, PWA, profile and category approvals, reasons, decline and independent controls'};
 }finally{await ctx.close()}
}
