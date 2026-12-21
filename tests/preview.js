async original=>{
  const base=new URL('/',original.url());
  if(base.hostname!=='127.0.0.1')throw Error('Use a dedicated local demo only.');
  const sample=await (await original.request.get(new URL('/api/home',base).href,{headers:{'X-Family-PC':'1'}})).json();
  if(!sample.demo)throw Error('Expected fictional usage.');
  const context=await original.context().browser().newContext({viewport:{width:393,height:852},
    serviceWorkers:'block',isMobile:true,hasTouch:true,deviceScaleFactor:3,timezoneId:'UTC',locale:'en-US'});
  const count=[];
  try {
    const page=await context.newPage();
    const errors=[];
    page.on('pageerror',e=>errors.push(e.message));
    const btn=name=>page.getByRole('button',{name,exact:typeof name==='string'});
    const ready=async()=>page.locator('body').ariaSnapshot({timeout:4000});
    const hit=async name=>{await btn(name).click({timeout:4000});await ready()};
    const shot=async name=>{
      await ready();
      await page.waitForFunction(()=>!document.querySelector('#toast')?.textContent,null,{timeout:5000});
      await page.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>r()))));
      await page.screenshot({path:'artifacts/screenshots/extras/'+name+'.png',animations:'disabled',caret:'hide'});
      count.push(name);
    };
    const sheet=async (name,button)=>{
      await hit(button);
      await page.locator('#sheet[open]').waitFor({timeout:4000});
      await shot(name);
      await hit('Close');
    };
    const visible=loc=>loc.waitFor({timeout:4000});
    await page.goto(base.href);
    await visible(btn('Local demo'));
    await hit('Mia');
    await sheet('pause','Pause');
    await sheet('extra','Add time');
    await hit(/^Live View/);
    await visible(btn('End Live View'));
    await page.waitForFunction(()=>document.querySelector('#display').naturalWidth>0,null,{timeout:5000});
    await shot('live');
    await page.setViewportSize({width:852,height:393});
    await shot('landscape');
    await hit('Detail');await hit('Zoom in');
    await shot('zoom');
    await hit('Fit to screen');
    await page.setViewportSize({width:393,height:852});
    await page.locator('#viewRules').click();
    await shot('live-actions');await hit('Close');
    await hit('End Live View');
    await hit('Rules');
    await sheet('storage',/^Removable storage/);
    await sheet('sharing',/^Live View/);
    await sheet('hours',/^Weekdays/);
    await sheet('add-site','Add site');
    await sheet('block-site','Block site');
    await hit('Devices');
    await sheet('install',/^Add to Home Screen/);
    await page.emulateMedia({colorScheme:'dark'});
    await hit('Today');await shot('dark');
    await page.emulateMedia({colorScheme:'light'});
    let unpaired=true;
    const mia=sample.children[0];
    mia.issues={'Internet controls':'Review approved program paths on the PC.'};
    if(mia.reading?.coverage)mia.reading.coverage.internet={state:'unavailable',detail:mia.issues['Internet controls']};
    sample.demo=false;sample.enforce=true;sample.applied=true;
    sample.health={'Codex CLI':'Check · Codex is not running','AC power':'Sleep and hibernation disabled on AC',
      'Automatic updates':'Waiting for the quiet window','OpenSSH':'Running · Automatic','Local backup':'Verified sample snapshot'};
    await page.route('**/api/home',route=>unpaired?route.fulfill({status:401,body:''}):route.fulfill({json:sample}));
    await page.route('**/api/phones',route=>route.fulfill({json:[{id:'example',parent:'Alex',paired:'2026-12-12',expires:'2027-03-12',current:true},
      {id:'example2',parent:'Jamie',paired:'2026-12-01',expires:'2027-03-01',current:false}]}));
    await page.route('**/api/pair',route=>route.fulfill({status:401,body:''}));
    await page.reload();
    await visible(btn('Pair this device'));
    await shot('pair');
    await page.locator('#code').fill('0000 0000 0000');await hit('Pair this device');
    await visible(page.getByText(/That code expired/));await shot('retry');
    unpaired=false;await page.reload();
    await visible(btn('2 PC alerts'));
    await shot('notice');
    await hit('2 PC alerts');
    await visible(btn(/^This device/));
    await page.getByRole('heading',{name:'PC health'}).evaluate(e=>e.scrollIntoView({block:'start'}));
    await shot('review-health');
    await page.evaluate(()=>scrollTo(0,document.documentElement.scrollHeight));
    await shot('phones');
    if(await btn(/Jamie|^Paired phone/).count())throw Error('Phones may only remove themselves.');
    await visible(page.getByText('Managed on Windows'));
    await sheet('revoke-phone',/^This device/);
    if(errors.length)throw Error(errors.join('\n'));
    return {captured:count.length};
  } finally {await context.close()}
}
