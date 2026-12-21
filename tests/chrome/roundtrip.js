async original=>{
 const origin='http://127.0.0.1:5085';
 const ctx=await original.context().browser().newContext({serviceWorkers:'block',viewport:{width:390,height:844}});
 try{
 const popup=await ctx.newPage(),parent=await ctx.newPage();
 await popup.setViewportSize({width:372,height:600});
 const errors=[];
 for(const p of [popup,parent])p.on('pageerror',e=>errors.push(e.message));
 await popup.addInitScript(()=>{
    window.chrome??={};
    Object.defineProperty(window.chrome,'tabs',{value:{query:async()=>[{url:'https://biology.example/lesson/42?t=discard#section'}]}});
    Object.defineProperty(window.chrome,'runtime',{value:{sendNativeMessage:async(host,message)=>{
        if(host!=='app.family_pc.requests')throw Error('invalid host');
        const text=new TextEncoder().encode(JSON.stringify(message)),buffer=new Uint8Array(4+text.byteLength);
        new DataView(buffer.buffer).setUint32(0,text.byteLength,true); buffer.set(text,4);
        const res=await fetch('/test-native',{method:'POST',headers:{'Content-Type':'application/octet-stream'},body:buffer});
        if(!res.ok)throw Error('transport '+res.status);
        const bytes=await res.arrayBuffer();
        if(new DataView(bytes).getUint32(0,true)!==bytes.byteLength-4)throw Error('native framing');
        return JSON.parse(new TextDecoder().decode(bytes.slice(4)));
    }}});
 });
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
 verify(errors.length===0,errors.join(';'));
 return {start,end,passed:'Packaged popup, native frames, named pipe, temporary SQLite, PWA, approvals, decline and independent controls'};
 }finally{await ctx.close()}
}
