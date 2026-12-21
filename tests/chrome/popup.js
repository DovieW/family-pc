async page => {
  const url=new URL(page.url());
  if(url.hostname!=='127.0.0.1'||url.pathname!=='/popup.html')throw Error('Only the local extension preview is supported');
  const context=await page.context().browser().newContext({viewport:{width:372,height:600},deviceScaleFactor:2});
  try {
    page=await context.newPage();
    const quiet=[];
    page.on('pageerror',e=>quiet.push(e.message));
    await page.route('**/*',r=>new URL(r.request().url()).origin===url.origin ? r.continue() : r.abort());
    await page.addInitScript(()=>{
      window.chrome??={};
      const flags = new URL(location.href).searchParams;
      const profile={name:'Mia',remaining:4560,reason:'available',webMode:'approved',approved:['typing.com','math.example'],
        blocked:['games.example'],requests:[],enforce:true,options:{enabled:true,site:true,time:true,reminders:true,hasLimit:true},reporting:{level:'full',required:true,media:true}};
      const tab=flags.has('restricted')?'chrome://settings':'https://science.example/lesson/2?q=private#test';
      window.sent=[];
      window.queries=0;
      if(flags.has('disabled')||flags.has('restrictedActions'))profile.options={
        enabled:!flags.has('disabled'),site:false,time:false,reminders:false,hasLimit:false};
      if(flags.has('family'))profile.family={profile:'Homework',profiles:[{id:'free',name:'Free time'}],askCategory:true,explain:true,
        categories:[{id:'games',name:'Games',sites:['games.example'],remaining:0}]};
      if(flags.has('responses'))profile.requests=[
        {kind:'site',target:'science.example',status:'pending',id:'a',reminders:0,waitSeconds:0},
        {kind:'time',target:'',status:'approved',id:'b',reminders:0,waitSeconds:0},
        {kind:'site',target:'games.example',status:'declined',id:'c',reminders:0,waitSeconds:0}];
      Object.defineProperty(window.chrome,'tabs',{value:{query:async()=>{window.queries++;return [{url:tab}]},
        getCurrent:async()=>({id:9,url:location.href}),goBack:async id=>{window.wentBack=id;}}});
      Object.defineProperty(window.chrome,'runtime',{value:{
        sendNativeMessage:async(host,message)=>{
          if(flags.has('offline') || host!=='app.family_pc.requests')throw Error('offline');
          window.sent.push(message);
          if(message.action==='remind'){
            const w=profile.requests.find(r=>r.id===message.value);
            w.waitSeconds=900;w.reminders++;
          }else if(message.action!=='status'){
            profile.requests.push({kind:message.action,target:message.value,id:'d',status:'pending',reminders:0,waitSeconds:900});
          }
          profile.feedback=message.action==='status'?null:message.action==='remind'?'Reminder sent.':'Request sent.';
          return structuredClone(profile);
        }
      }});
    });
    const ensure=(b,msg)=>{if(!b)throw Error(msg)};
    const snap=async()=>page.locator('body').ariaSnapshot();
    const shot=async name=>{
      await snap();
      await page.locator('body').screenshot({path:'artifacts/extension/'+name+'.png',animations:'disabled',caret:'hide'});
    };
    const button=name=>page.getByRole('button',{name,exact:typeof name==='string'});
    const hit=async name=>{await button(name).click({timeout:2500});await snap()};
    const go=async args=>{
      await page.goto(url.href+args);
      await snap();
      const ready=args==='?disabled'?page.getByRole('heading',{name:'Chrome requests are off'}):
        button(args==='?offline'?'Try again':'Ask a parent');
      await ready.waitFor({timeout:2500});
    };
    const field=page.getByLabel('Website');
    await go('');
    ensure(await field.inputValue()==='science.example','suggestion omitted or wrong');
    ensure(JSON.stringify(await page.evaluate(()=>window.sent))===JSON.stringify([{action:'status',value:null}]),'unrequested URL sent');
    ensure((await snap()).includes('URLs, page titles and time'),'reporting disclosure missing');
    await shot('ask');
    await hit('Ask to open this site');
    ensure((await snap()).includes('Request sent.'),'send confirmation missing');
    ensure(JSON.stringify(await page.evaluate(()=>window.sent[1]))===JSON.stringify({action:'site',value:'science.example'}),'wrong request');
    await shot('sent');
    await hit('Ask a parent');
    ensure(await button('Waiting for a reply').isDisabled(),'duplicate request');
    await field.fill('books.math.example');
    ensure(await button('Already approved').isDisabled(),'approval hint missing');
    await shot('approved');
    await field.fill('games.example');
    await shot('blocked');
    await field.fill('games.example/a?q=secret');
    ensure(await button('Ask to open this site').isDisabled(),'invalid input');
    await hit('Ask for 15 more minutes');
    ensure((await snap()).includes('15 more minutes'),'time request not sent');
    await hit('Ask a parent');
    ensure(await button('Extra time requested').isDisabled(),'duplicate time request');
    await go('?responses');
    await hit(/^My requests/);
    await shot('replies');
    await hit('Remind a parent');
    ensure(await button('Remind a parent').isDisabled() && (await snap()).includes('Reminder sent.'),'reminder did not enter cooldown');
    await shot('remind');
    await go('?restricted');
    ensure(await field.inputValue()==='','internal URL not ignored');
    await shot('manual');
    await hit(/^My requests/);
    await shot('empty');
    await go('?disabled');
    ensure(await field.isHidden() && await page.evaluate(()=>window.queries)===0,'disabled popup looked at a tab');
    await shot('disabled');
    await go('?restrictedActions&responses');
    ensure((await snap()).includes('No daily limit') && await field.isHidden() &&
      await page.evaluate(()=>window.queries)===0,'disabled actions still active');
    await shot('restricted-actions');
    await hit(/^My requests/);
    ensure((await snap()).includes('science.example') && !await button('Remind a parent').count(),'disabled reminder or lost reply');
    await go('?offline');
    await shot('offline');
    await hit('Try again');
    ensure((await snap()).includes('Can’t reach Family PC'),'offline retry');
    await page.emulateMedia({colorScheme:'dark'});
    await go('');
    await shot('dark');
    await page.emulateMedia({colorScheme:'light'});
    await go('?family');
    await page.getByLabel('Reason (optional)').fill('I finished my reading');
    await shot('family');
    await hit('Ask to switch');
    ensure(await page.evaluate(()=>window.sent[1].explanation==='I finished my reading' && window.sent[1].value==='free'
      && window.sent[1].action==='profile'),'profile request and explanation');
    await go('?family');
    await page.getByLabel('Profiles and time').selectOption('category:games');
    await hit('Ask for more time');
    ensure(await page.evaluate(()=>window.sent[1].action==='category'&& window.sent[1].value==='games'),'category from popup');
    await page.setViewportSize({width:864,height:640});
    const limit=async suffix=>{
      await page.goto(url.origin+'/limit.html'+suffix);
      await page.locator('#check:enabled').waitFor();
      await snap();
    };
    await limit('#games.example');
    await shot('limit');
    ensure(JSON.stringify(await page.evaluate(()=>window.sent))==='[{"action":"status"}]','auto-submitted a request');
    await hit('Ask a parent');
    ensure((await snap()).includes('waiting for a parent') && await page.evaluate(()=>window.sent[1].value)==='games.example',
      'site was not requested');
    await shot('limit-pending');
    await limit('?family#kids.games.example');
    ensure((await snap()).includes('Games time is up'),'category cutoff explanation');
    await shot('category-limit');
    await hit('Ask a parent');
    ensure(await page.evaluate(()=>window.sent[1].action==='category' && window.sent[1].value==='games'),'wrong request from category limit');
    await limit('?responses#science.example');
    await hit('Send a reminder');
    ensure((await snap()).includes('Reminder sent.') && !await button('Send a reminder').count(),'no reminder cooldown');
    await limit('#typing.com');
    await hit('Go back to the site');
    ensure(await page.evaluate(()=>window.wentBack===9),'wrong tab on approval');
    await limit('?disabled#games.example');
    ensure(!(await button('Ask a parent').count()) && (await snap()).includes('turned off'),'limit ignored requests being off');
    await limit('?offline#games.example');
    ensure((await snap()).includes('Can’t check with Family PC'),'no offline message');
    await page.setViewportSize({width:320,height:630});
    await limit('#'+['a'.repeat(61),'b'.repeat(61),'com'].join('.'));
    ensure(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'long host overflow');
    await limit('?empty#invalid%3Ctag%3E');
    ensure(await page.evaluate(()=>!window.sent.length),'invalid fragment contacted the PC');
    ensure(!quiet.length,quiet.join('\n'));
    return 'PASS site cutoff, pending, reminders, return to site, domain-only requests, time, duplicate handling, replies, reminders, unavailable tabs, reconnect and dark mode';
  }finally{await context.close()}
}
