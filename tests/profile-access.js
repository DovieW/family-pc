async page => {
  const origin=new URL(page.url()).origin;
  if(new URL(origin).hostname!=='127.0.0.1')throw Error('Use the fictional showcase only.');
  const home=async()=>await (await page.request.get(origin+'/api/home',{headers:{'X-Family-PC':'1'}})).json();
  const initial=await home();
  if(!initial.demo||initial.children[0].time.profile!=='Homework'||initial.children[0].storageProfile!=null)
    throw Error('Start a fresh fictional showcase.');
  const current=async()=>(await home()).children.find(c=>c.id==='mia');
  const button=name=>page.getByRole('button',{name,exact:typeof name==='string'});
  const hit=async name=>await button(name).first().click({timeout:4000});
  const sheet=page.locator('#sheet');
  const save=async name=>{
    await hit(name);
    await sheet.waitFor({state:'hidden',timeout:5000});
  };
  const row=async text=>await button(new RegExp('^Removable storage '+text)).waitFor({timeout:5000});
  async function edit(value) {
    await hit(/^Family tools/);await hit(/^Profiles & schedule/);await hit(/^Homework Active/);
    await page.getByLabel('Block USB storage').selectOption(value);
    await save('Save profile');
  }
  async function check(defaultBlocked,profile,blocked,timer) {
    const m=await current();
    if(m.storageDefault!==defaultBlocked || m.storageProfile!==profile || m.storageBlocked!==blocked ||
        Boolean(m.allowStorageUntil)!==timer)throw Error('Incorrect USB state '+JSON.stringify([m.storageDefault,m.storageProfile,m.storageBlocked,m.allowStorageUntil]));
  }
  await page.goto(origin+'/#rules');await page.reload();
  await hit('Mia');
  await hit(/^Removable storage/);await save('Allow until blocked');
  await row('Allowed in rules');await check(false,null,false,false);
  await edit('yes');
  await row('Blocked in Homework');await check(false,true,true,false);
  await hit(/^Removable storage/);
  if(!(await sheet.innerText()).includes('Everyday allows storage.'))throw Error('Missing Everyday state');
  for(const width of [320,390,430]){
    await page.setViewportSize({width,height:852});
    if(!await sheet.evaluate(el=>el.scrollWidth<=el.clientWidth+2))throw Error('Storage dialog overflows at '+width);
  }
  await hit('Choose another duration');
  const duration=page.getByRole('combobox',{name:'Allow for'});
  await duration.selectOption('permanent');
  await sheet.getByText(/This edits Everyday/).waitFor({timeout:4000});
  await duration.selectOption('15');
  await sheet.getByText(/This edits Everyday/).waitFor({state:'hidden',timeout:4000});
  await save('Save access');await row('Allowed until');await check(false,true,false,true);
  await hit(/^USB drive /);await save('End now');
  await row('Blocked in Homework');await check(false,true,true,false);
  await hit(/^Removable storage/);await save('Allow for 15 minutes');
  await row('Allowed until');await hit(/^Removable storage/);
  await page.setViewportSize({width:393,height:852});
  await page.waitForFunction(()=>!document.querySelector('#toast')?.textContent,null,{timeout:5000});
  const engine=page.context().browser().browserType().name();
  await page.screenshot({path:'artifacts/screenshots/family/'+engine+'-storage.png',caret:'initial'});
  await save('End temporary access');
  await row('Blocked in Homework');await check(false,true,true,false);
  await hit(/^Removable storage/);await save('Block on Everyday');
  await check(true,true,true,false);
  await edit('no');await row('Allowed in Homework');await check(true,false,false,false);
  await hit(/^Removable storage/);await save('Allow on Everyday');
  await check(false,false,false,false);
  await edit('');await row('Allowed in rules');await check(false,null,false,false);
  const final=await home();
  if(initial.children[1].storageDefault!==final.children[1].storageDefault ||
     JSON.stringify(initial.family.children.noah)!==JSON.stringify(final.family.children.noah))
    throw Error('Sibling changed');
  return {passed:true,engine:page.context().browser().browserType().name(),timers:2,revocations:2,siblingPreserved:true};
}
