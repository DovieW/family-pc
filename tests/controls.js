async page => {
  const origin=new URL(page.url()).origin;
  if(new URL(origin).hostname!=='127.0.0.1')throw Error('Use only the loopback demo.');
  const button=name=>page.getByRole('button',{name,exact:typeof name==='string'});
  const toggle=name=>page.getByRole('switch',{name,exact:true});
  const snap=()=>page.locator('body').ariaSnapshot();
  const ensure=(ok,label)=>{if(!ok)throw Error(label)};
  const hit=async name=>{
    await button(name).click({timeout:3800});
    if(typeof name==='string' && name.startsWith('Save '))
      await page.locator('#sheet').waitFor({state:'hidden',timeout:4000});
    await snap();
  };
  const flip=async (name,value)=>{
    const t=toggle(name);
    await t.evaluate(el=>el.scrollIntoView({block:'center'}));
    await t.setChecked(value,{timeout:3200});
    await snap();
    ensure(await t.isChecked()===value,'wrong switch '+name);
  };
  const options=async pc=>{
    await hit(pc?/^PC options/:/^Child controls/);
    await toggle(pc?'Camera and sensor status':'Idle lock').waitFor({timeout:3500});
    await snap();
  };
  await page.goto(origin+'/#rules');
  await page.reload();
  await snap();
  await button('Local demo').waitFor({timeout:2000});
  await hit('Mia');
  await options(false);
  for(const width of [320,375,390,430,1280]){
    await page.setViewportSize({width,height:844});
    ensure(await page.locator('#sheet').evaluate(el=>el.scrollWidth<=el.clientWidth+1),'dialog overflow '+width);
  }
  await page.setViewportSize({width:393,height:852});
  ensure(!await toggle('Idle lock').isChecked(),'unexpected idle lock default');
  await flip('Idle lock',true);
  const minutes=page.getByRole('spinbutton',{name:'Minutes away'});
  await minutes.fill('6');
  await flip('Record activity',false);
  ensure(await toggle('Daily allowance').isDisabled() && await toggle('Five-minute reminder').isDisabled() &&
    await toggle('App limits').isDisabled(),'recording dependencies');
  await flip('Filter websites',false);
  ensure(await toggle('Website access').isDisabled() && await toggle('Extra time').isDisabled() &&
    await toggle('App access').isDisabled() && await toggle('Install a program').isEnabled(),'request type dependencies');
  await flip('Block Chrome Incognito',false);
  await flip('Allow requests',false);
  ensure(await toggle('Chrome popup').isDisabled() && await toggle('Use a USB drive').isDisabled(),'request dependencies');
  await hit('Save controls');
  ensure((await snap()).includes('Idle lock after 6m'),'saved idle lock');
  await hit('Today');
  ensure((await snap()).includes('Tracking off') && !(await snap()).includes('Now · Microsoft Edge') &&
    !await button('Add time').count(),'recording state on Today');
  await hit(/^Live View/);
  await button('End Live View').waitFor({timeout:4000});
  ensure(!await button('Add time').count(),'no time grants from viewer while tracking is off');
  await hit('End Live View');
  await hit('Rules');
  await hit('Noah');
  await options(false);
  ensure(await toggle('Record activity').isChecked() && !await toggle('Idle lock').isChecked() &&
    await toggle('Filter websites').isChecked() && await toggle('Allow requests').isChecked(),'child isolation');
  await page.locator('#closeDialog').click();await snap();
  await hit('Mia');
  await options(false);
  ensure(await minutes.inputValue()==='6' && !(await toggle('Block Chrome Incognito').isChecked()),'switch persistence');
  await flip('Idle lock',false);
  await flip('Record activity',true);
  ensure(await toggle('App limits').isEnabled() && await toggle('App limits').isChecked(),'preserved app limits');
  await flip('Filter websites',true);
  await flip('Block Chrome Incognito',true);
  await flip('Allow requests',true);
  await hit('Save controls');
  ensure((await snap()).includes('Idle lock off') && (await snap()).includes('typing.com'),'off and rules retained');
  await hit('Devices');
  await options(true);
  ensure(!await toggle('Camera and sensor status').isChecked(),'hardware status opt-in');
  await flip('Camera and sensor status',true);
  await flip('SSH',false);
  await flip('Automatic updates',false);
  await hit('Save PC options');
  await hit('Rules');
  await hit('Noah');
  await hit('Devices');
  await options(true);
  ensure(await toggle('Camera and sensor status').isChecked() && !await toggle('SSH').isChecked() &&
    !await toggle('Automatic updates').isChecked(),'PC-wide preferences');
  await flip('Camera and sensor status',false);
  await flip('Automatic updates',true);
  await flip('SSH',true);
  await hit('Save PC options');
  await hit('Rules');
  await hit('Mia');
  await hit('Today');
  return 'PASS child isolation, idle off, limits, activity, requests, PC-wide hardware, updates, SSH and phone layouts';
}
