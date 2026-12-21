async page => {
  if(new URL(page.url()).hostname!=='127.0.0.1')throw Error('Use only the fictional showcase.');
  const sample=await (await page.request.get(new URL('/api/home',page.url()).href,{headers:{'X-Family-PC':'1'}})).json();
  if(!sample.demo || !sample.children.some(c=>c.options.webHistory))throw Error('Use a fresh fictional showcase.');
  const output=page.context().browser().browserType().name()==='webkit'?'v2-wk':'v2';
  const errors=[];
  const onError=e=>errors.push(e.message);
  page.on('pageerror',onError);
  const b=name=>page.getByRole('button',{name,exact:typeof name==='string'});
  const sheet=page.locator('#sheet');
  const snap=()=>page.locator('body').ariaSnapshot();
  const ensure=(ok,description)=>{if(!ok)throw Error(description);};
  const hit=async name=>{await b(name).click({timeout:3500});return snap();};
  const wait=async text=>{await page.getByText(text,{exact:true}).first().waitFor({timeout:3800});return snap();};
  const close=async()=>{if(await sheet.isVisible())await hit('Close');};
  const commit=async name=>{
    await hit(name);
    try{await sheet.waitFor({state:'hidden',timeout:4000});}
    catch{throw Error(name+' failed '+(await page.locator('#dialogError').innerText()));}
    await snap();
  };
  const shot=async name=>{
    for(const width of [320,430,393]){
      await page.setViewportSize({width,height:852});
      ensure(await page.locator('body').evaluate(el=>el.scrollWidth<=innerWidth+2),'page overflow '+name+' '+width);
      if(await sheet.isVisible())ensure(await sheet.evaluate(el=>el.scrollWidth<=el.clientWidth+2),'dialog overflow '+name+' '+width);
    }
    await page.waitForFunction(()=>!document.querySelector('#toast')?.textContent,null,{timeout:6000});
    await page.screenshot({path:'artifacts/screenshots/'+output+'/'+name+'.png',animations:'disabled',caret:'hide'});
  };
  try {
    await page.goto(new URL(page.url()).origin+'/#today');
    await page.reload();await snap();await wait('Local demo');
    await hit('Mia');await wait('typing.com');
    await shot('today');
    await hit('Inbox');
    await wait('Family inbox');
    await shot('inbox');
    const noah=page.locator('.wish').filter({hasText:'Approve science.example'});
    if(await noah.count()) {
      await noah.getByRole('button',{name:'Approve',exact:true}).click();await snap();
      ensure((await snap()).includes('Approve for Noah?'),'inbox associated with wrong child');
      const allow=page.getByRole('combobox',{name:'Allow for'});
      ensure(await allow.inputValue()==='30','default site duration');
      ensure(await allow.locator('option[value=permanent]').textContent()==='Add to approved sites' &&
        (await sheet.innerText()).includes('Approved sites still have daily limits.'),'website exception omits daily limit notice');
      await allow.selectOption('custom');
      await page.getByLabel('Custom minutes').fill('23');
      await page.getByLabel('Reply to Noah (optional)').fill('Have fun with the exhibition');
      await shot('inbox-reply');
      await commit('Approve request');
      await wait('Recent replies');
    }
    await hit(/^Noah’s request history/);
    await wait('Have fun with the exhibition');
    await shot('request-archive');await close();
    await hit('Rules');await hit('Noah');
    ensure((await snap()).includes('Website · science.example'),'temporary grant not present');
    await hit('Mia');ensure(!(await snap()).includes('science.example'),'sibling grant leaked');
    await shot('rules');
    await hit(/^Child controls/);await wait('How time counts');await shot('child-controls');
    const mode=page.getByRole('combobox',{name:'Count time'});
    await mode.selectOption('unlocked');
    ensure(await page.getByLabel('Minutes before idle').isDisabled(),'inactivity should be inactive');
    await mode.selectOption('playback');await page.getByLabel('Warning minutes').fill('7');
    await commit('Save controls');
    await hit(/^Child controls/);await wait('How time counts');
    ensure(await page.getByLabel('Warning minutes').inputValue()==='7','warning not persisted');await close();
    await hit(/^Weekly hours & dates/);await shot('calendar');
    await hit(/^Saturday/);await shot('split-day');
    await page.getByLabel('Minutes for the day').fill('100');
    await commit('Save day');await hit(/^Weekly hours & dates/);
    ensure((await snap()).includes('1h 40m'),'calendar did not save');
    await hit('Add a date');await shot('special-day');await close();
    await hit('Give access');await shot('give-access');
    await hit('Outside hours');await shot('grant');await commit('Save access');
    await hit(/^Outside hours/);await shot('revoke');await commit('End now');
    await hit(/^Programs on this PC/);await wait('Installed products · 4');await shot('programs');
    await hit('Program changes');
    await wait('Installed software · Reading practice');
    await shot('program-changes');
    await page.getByLabel('Search history').fill('Sample publisher');
    await hit('Show report');
    await sheet.getByText('Installed software · Reading practice',{exact:true}).waitFor({state:'hidden',timeout:3500});
    await wait('Installed software · Learn Studio');
    ensure(await sheet.locator('.recordLine').count()===2,'program change filter ignored');
    await hit('All time');await wait('All saved history');
    await page.getByLabel('Search history').fill('Sample lessons');
    await hit('Show report');await wait('Installed software · Reading practice');
    ensure(await sheet.locator('.recordLine').count()===1,'all-time search did not replace earlier results');
    const dates=sheet.locator('input[type=date]');
    await dates.nth(0).fill('2020-02-02');await dates.nth(1).fill('2020-02-01');
    await hit('Show report');await wait('Choose a start date on or before the end date.');
    await close();
    await hit(/^Programs on this PC/);await wait('Installed products · 4');
    await hit(/^Learn Studio/);
    ensure((await snap()).includes('App limit or block'),'reviewed installed product cannot be controlled');
    await close();
    await hit(/^Programs on this PC/);await wait('Installed products · 4');
    await page.getByLabel('Search programs').fill('blocks');
    await page.locator('#sheet button.row').filter({hasText:'blocks'}).first().click();await snap();
    await shot('program-detail');await close();
    await hit('Set limit');await page.getByLabel('Domain',{exact:true}).fill('study.example');
    await shot('site-limit');await commit('Save website limit');
    await hit(/^study\.example/);await commit('Remove limit');
    await hit('History');await wait('Requests & events');await shot('history');
    await hit(/^Compare dates/);await wait('Time by hour');await shot('compare');
    await hit('30 days');await wait('Time by hour');
    await page.getByRole('combobox',{name:'Report'}).selectOption('sites');
    await page.getByLabel('Search history').fill('Keyboard practice');
    await hit('Show report');await sheet.getByText('Keyboard practice · Home row').first().waitFor({timeout:3500});
    await shot('visit-search');
    ensure(!(await sheet.innerText()).includes('games.example'),'search returned unrelated domain');await close();
    await hit('View visits');await wait('Blocked');await shot('visits');await close();
    await hit('Previous day');await wait('Nothing recorded on this date.');
    ensure(!(await snap()).includes('Internet for blocks'),'older date included incoming requests');
    await hit('Devices');await wait('PC health');await shot('devices');
    await hit(/^Phone alerts/);await page.getByRole('switch',{name:'Show details'}).waitFor({timeout:3800});await shot('alerts');await close();
    await hit(/^Health history/);await wait('PC health · Codex CLI');await shot('health-log');await close();
    await hit(/^PC options/);await page.getByRole('switch',{name:'Local backups'}).waitFor({timeout:3800});await shot('pc-controls');await close();
    await page.locator('#content').getByRole('button',{name:/^Mia /}).click({timeout:3200});await snap();
    await wait('Windows launch rules');await shot('protection');await close();
    const origin=new URL(page.url()).origin;
    const programEvents=await (await page.request.get(origin+'/api/events/mia?programs=true',{headers:{'X-Family-PC':'1'}})).json();
    const shared=programEvents.items.find(e=>!e.child && e.event==='updated');
    const privateChange=programEvents.items.find(e=>e.child==='mia' && e.event==='removed');
    await page.goto(origin+'/#programs/'+shared.id);await page.reload();
    await wait('Shared computer');
    ensure((await sheet.innerText()).includes('3.1 → 3.2'),'shared program notification did not open the right event');
    await shot('program-notice');await close();
    await hit('Noah');
    await hit('Add site');
    await page.getByLabel('Domain',{exact:true}).fill('draft.example');
    await page.evaluate(id=>navigator.serviceWorker.dispatchEvent(new MessageEvent('message',{
      data:{action:'open',route:'programs/'+id}
    })),privateChange.id);
    ensure(await sheet.locator('input[name=site]').inputValue()==='draft.example','notification interrupted a parent edit');
    await hit('Close');await wait('Mia · Windows profile');
    await hit('Program changes · Mia');await wait('Installed software · Reading practice');await close();
    ensure(!errors.length,errors.join(' | '));
    return 'PASS inbox isolation, custom decisions, dates, permissions, inventory, alert links, search, health and 320–430 px layouts';
  }finally{page.off('pageerror',onError);}
}
