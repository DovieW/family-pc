async page => {
  const base=new URL(page.url());
  if(base.hostname!=='127.0.0.1')throw Error('Use the fictional showcase only.');
  const state=await (await page.request.get(base.origin+'/api/home',{headers:{'X-Family-PC':'1'}})).json();
  if(!state.demo||!state.family.children.mia?.features?.timeline)throw Error('Use a fresh showcase.');
  const engine=page.context().browser().browserType().name();
  const errors=[];
  const capture=e=>errors.push(e.message);
  page.on('pageerror',capture);
  const button=name=>page.getByRole('button',{name,exact:typeof name==='string'});
  const modal=page.locator('#sheet');
  const snap=()=>page.locator('body').ariaSnapshot();
  const hit=async name=>{await button(name).first().click({timeout:4000});return snap();};
  const wait=async text=>{await modal.getByText(text,{exact:true}).first().waitFor({timeout:4000});await snap();};
  const close=async()=>{if(await modal.isVisible())await hit('Close');};
  const hub=async name=>{await close();await hit('Manage');if(name)await hit(name);};
  const commit=async name=>{
    await hit(name);
    try{await modal.waitFor({state:'hidden',timeout:4000});}
    catch{throw Error(name+' failed '+await page.locator('#dialogError').textContent());}
    await snap();
  };
  const names=[];
  const shot=async name=>{
    await snap();
    for(const width of [320,430,393]) {
      await page.setViewportSize({width,height:852});
      const bad=await page.evaluate(()=>[document.body,...document.querySelectorAll('dialog[open],dialog[open] .family')].filter(el=>
        el.scrollWidth>el.clientWidth+3).map(el=>el.tagName+' '+el.className+' '+el.scrollWidth+'/'+el.clientWidth));
      if(bad.length)throw Error(name+' overflow at '+width+' '+bad.join(', '));
    }
    await page.waitForFunction(()=>!document.querySelector('#toast')?.textContent,null,{timeout:5000});
    if(!new URL(page.url()).searchParams.has('skipShots'))await page.screenshot({path:'artifacts/screenshots/family/'+engine+'-'+name+'.png',caret:'initial'});
    names.push(name);
  };
  try{
    await page.goto(base.href);
    await snap();await hit('Mia');
    await button('Manage').scrollIntoViewIfNeeded();
    await shot('today');
    await hub();await shot('hub');
    await hit(/^Family features/);await shot('features');
    await hub(/^Profiles & schedule/);await shot('profiles');
    await hit(/^Homework Active/);await shot('profile');
    await hit('Test before saving');
    await page.getByLabel('Program',{exact:true}).fill('blocks');
    await hit('Test rules');await wait('Restricted');await shot('simulator');
    await hit('Return to draft');await hit('Duplicate');
    await page.getByLabel('Profile name').fill('Reading');
    await commit('Save profile');
    await hub(/^Profiles & schedule/);
    await hit('Schedule a profile');await shot('weekly');
    await hub(/^Profiles & schedule/);await hit('Add vacation');await shot('vacation');
    await page.getByRole('combobox',{name:'Profile',exact:true}).selectOption('trip');
    await commit('Save schedule');
    await hub(/^Profiles & schedule/);
    await hit(/^Reading Edit/);await commit('Activate saved profile');
    await page.getByRole('heading',{name:'Reading',exact:true}).waitFor({timeout:3000});
    await hub(/^Activity budgets/);await shot('categories');
    await hit('Edit');await shot('category');await commit('Save category');
    await hub(/^Shared screen time/);await shot('pools');
    await hit('Edit group');await shot('pool');await commit('Save shared time');
    await hub(/^Shared screen time/);await hit('Start together');await shot('together');
    await hub(/^Messages & wish/);await modal.getByText(/Space explorer/).first().waitFor({timeout:4000});await shot('messages');
    await page.getByLabel('Message to Mia').fill('See you soon');
    await hit('Send message');await wait('See you soon');
    await hub(/^Recent restrictions/);
    await modal.locator('summary').filter({hasText:'games.example'}).first().click({timeout:4000});
    await wait('Games budget used up · Homework');await shot('restrictions');
    await hit('Check current rule');
    if(await page.getByLabel('Website in Chrome').inputValue()!=='games.example')throw Error('Website not prefilled');
    await page.getByLabel('Check access').selectOption('usb');
    await hit('Test rules');await wait('USB storage is blocked');
    await page.getByLabel('Check access').selectOption('internet');
    await page.getByLabel('Program',{exact:true}).fill('learn');
    await hit('Test rules');await wait('learn is on the internet allowlist');
    await hub(/^Weekly digest/);await wait('Favorite programs');await shot('digest');
    await hub(/^Activity timeline/);await wait('Search loaded entries');await shot('timeline');
    await hub(/^Change history/);await button(/^Demo parent/).first().waitFor({timeout:3000});await shot('history');
    await hit(/^Demo parent · family/);
    await wait('Restore selected settings');await shot('restore');await commit('Restore selected settings');
    await hit('Noah');await hit('Resume');await button('Pause').first().waitFor({timeout:4000});
    await hit('Mia');await hub(/^Shared screen time/);await hit('Edit group');
    await page.getByLabel('Daily minutes',{exact:true}).fill('10');
    for(const who of ['Mia','Noah'])await page.getByLabel('Reserved minutes for '+who).fill('0');
    await commit('Save shared time');
    for(const cost of ['joint','personal']) {
      await hub(/^Shared screen time/);await hit('Start together');
      await page.getByRole('combobox',{name:'Charge to'}).selectOption(cost);
      await commit('Approve session');
      const status=await (await page.request.get(base.origin+'/api/home',{headers:{'X-Family-PC':'1'}})).json();
      const clock=status.children.find(c=>c.id==='mia').time.group;
      if(!clock||clock.personal!==(cost==='personal')||clock.members.join(',')!=='mia,noah')throw Error('Incorrect charging choice');
      // The host is reading an exempt website. Only the guest spends the ten-minute cap.
      if(clock.remaining!==(cost==='personal'?600:1800))throw Error('Wrong session clock '+JSON.stringify(clock));
      const title=cost==='personal'?'Personal time for each child':'Joint allowance';
      const line=button(/^Together · /);
      await line.first().waitFor({timeout:4000});
      if(!(await line.first().innerText()).includes(title))throw Error('Missing funding on host');
      if(cost==='personal'){await page.evaluate(()=>window.scrollTo(0,0));await shot('watching');}
      await hit('Noah');
      if(!(await line.first().innerText()).includes(title))throw Error('Missing funding on guest');
      if(cost==='personal'){
        await hit(/^Together · /);
        await wait('Mia hosts · '+title);
        await shot('watching-detail');
        await commit('End together session');
      } else {
        await hit('End session');
        await hit('Cancel');
        await hit('End session');
        await commit('End for everyone');
      }
      if(await line.count())throw Error('Together remained active after a parent ended it');
      await hit('Mia');
    }
    const log=await (await page.request.get(base.origin+'/api/events/noah',{headers:{'X-Family-PC':'1'}})).json();
    const item=log.items.find(e=>e.event==='digest');
    if(!item)throw Error('Missing weekly reminder');
    const route='digest/'+item.id;
    await hub(/^Messages & wish/);
    await page.getByLabel('Message to Mia').fill('Still writing');
    await page.evaluate(route=>navigator.serviceWorker.dispatchEvent(new MessageEvent('message',{data:{action:'open',route}})),route);
    if(await page.getByLabel('Message to Mia').inputValue()!=='Still writing')throw Error('A weekly link interrupted a draft');
    await close();await wait('Favorite programs');
    await modal.getByText(/^Noah · /).first().waitFor({timeout:4000});
    await close();
    await page.goto(base.origin+'/#'+route);await page.reload();await wait('Favorite programs');
    await modal.getByText(/^Noah · /).first().waitFor({timeout:4000});
    if(page.url().includes('digest/'))throw Error('Weekly reminder was not consumed');
    if(errors.length)throw Error(errors.join(' | '));
    return {engine,result:'PASS',screens:names};
  } finally {page.off('pageerror',capture);}
}
