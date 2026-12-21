async page=>{
  if (!await page.getByRole('heading',{name:'Family PC in pictures'}).isVisible()) throw Error('Open the synthetic screenshot gallery');
  const assert=(ok,msg)=>{if(!ok)throw Error(msg)};
  const snapshots=()=>page.locator('body').ariaSnapshot();
  const visible=page.locator('.shot:visible');
  const click=async label=>{await page.getByRole('button',{name:label,exact:true}).click({timeout:3500});await snapshots()};
  await click('All screens');
  const count=await visible.count();
  assert(count===147,'missing screen');
  await page.locator('.shot img').evaluateAll(items=>Promise.all(items.map(async img=>{img.loading='eager';await img.decode()})));
  for(const width of [320,375,393,430,768,1024,1440]){
    await page.setViewportSize({width,height:852});
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),'page overflow '+width);
    if(width===393||width===1440)
      await page.screenshot({path:'artifacts/screenshots/review-'+width+'.png',animations:'disabled'});
  }
  await page.setViewportSize({width:375,height:812});
  await click('My time');
  assert(await visible.count()===13,'missing child views');
  await click('Chrome');assert(await visible.count()===16,'missing browser views');
  await click('Administrator');assert(await visible.count()===51,'missing administrator views');
  await page.getByRole('searchbox').fill('page title');
  assert(await visible.count()===1,'search');
  await visible.first().click();
  await snapshots();
  await page.locator('#full').evaluate(img=>img.decode());
  assert((await page.locator('#name').textContent()).includes('Page title'),'wrong picture');
  await click('Close picture');
  await page.getByRole('searchbox').fill('');
  assert(await page.getByRole('searchbox').inputValue()==='','search could not be cleared');
  await click('Parent on Wi-Fi');
  assert(await visible.count()===67,'missing phone views');
  await visible.first().click();
  await click('Next picture');
  assert((await page.locator('#position').textContent()).startsWith('2 /'),'navigation');
  await page.keyboard.press('Escape');
  await page.locator('dialog').waitFor({state:'hidden',timeout:1800});
  await click('All screens');
  await page.evaluate(()=>scrollTo(0,0));
  return {count,layouts:7,decoded:true};
}
