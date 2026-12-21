async page => {
  const origin=new URL(page.url()).origin;
  if(new URL(origin).hostname!=='127.0.0.1')throw Error('Use an isolated loopback showcase.');
  const home=async()=>await (await page.request.get(origin+'/api/home',{headers:{'X-Family-PC':'1'}})).json();
  const start=await home();
  if(!start.demo||!start.family?.children.mia?.features?.digest||!start.family.undo)throw Error('Start a fresh fictional showcase.');
  const labels={
    profiles:'Named profiles',schedule:'Weekly profile schedule',vacation:'Vacation dates',
    budgets:'Category budgets',exemptions:'Exemptions from regular time',shared:'Shared cap or extra time',
    together:'Together sessions',askProfile:'Ask to change profiles',askCategory:'Ask for category time',
    askTogether:'Ask to use the PC together',explanations:'Include reasons with requests',
    messages:'Parent messages',wishlist:'Wish list',switchUser:'Switch user',reasons:'Explain restrictions',
    simulator:'Rule simulator',timeline:'Record detailed activity timeline',digest:'Weekly digest',
    undo:/^Configuration restore/
  };
  let expected=structuredClone(start.family);
  const get=(family,key)=>key==='undo'?family.undo:family.children.mia.features[key];
  const button=name=>page.getByRole('button',{name,exact:typeof name==='string'});
  const hit=async name=>{await button(name).first().click({timeout:3800});};
  const sheet=page.locator('#sheet');
  const ensure=(truth,why)=>{if(!truth)throw Error(why);};
  await page.goto(origin+'/#rules');
  await page.reload();
  await hit('Mia');
  for(const disabled of ['all',...Object.keys(labels),null]){
    await hit(/^Family tools/);
    await hit(/^Family features/);
    await sheet.getByRole('checkbox').first().waitFor({timeout:3600});
    ensure(await sheet.getByRole('checkbox').count()===Object.keys(labels).length,'Missing or extra switch');
    const next=structuredClone(expected);
    for(const [key,name] of Object.entries(labels)){
      const box=sheet.getByRole('checkbox',{name,exact:typeof name==='string'});
      ensure(await box.isChecked()===get(expected,key),'Wrong initial state for '+key);
      const checked=disabled!=='all'&&disabled!==key;
      if(checked!==get(expected,key)){
        await box.evaluate(el=>el.scrollIntoView({block:'center'}));
        await box.setChecked(checked,{timeout:3500});
      }
      if(key==='undo')next.undo=checked;else next.children.mia.features[key]=checked;
    }
    await hit('Save features');
    await sheet.waitFor({state:'hidden',timeout:5500});
    const saved=await home();
    ensure(JSON.stringify(saved.family)===JSON.stringify(next),'Unrelated rule or sibling changed with '+disabled+' off');
    expected=next;
    if(disabled==='all'||disabled===null){
      await page.reload();
      await hit('Mia');
      await hit(/^Family tools/);
      for(const link of [/^Weekly digest/,/^Activity timeline/,/^Recent restrictions/,/^Rule simulator/,/^Messages & wish/])
        ensure(await sheet.getByRole('button',{name:link}).count()===(disabled?0:1),'Disabled tool visibility '+link);
      await hit('Close');
    }
  }
  ensure(JSON.stringify(start.family)===JSON.stringify(expected),'Original settings could not be restored');
  return {passed:true,switches:Object.keys(labels).length,edits:21,otherChildPreserved:true,definitionsPreserved:true};
}
