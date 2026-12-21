async original=>{
  const origin=new URL(original.url()).origin;
  if(!origin.startsWith('http://127.0.0.1:'))throw Error('Use an isolated demonstration.');
  const home=await (await original.request.get(origin+'/api/home',{headers:{'X-Family-PC':'1'}})).json();
  if(!home.demo)throw Error('Expected the fictional family.');
  const context=await original.context().browser().newContext({
    serviceWorkers:'block',viewport:{width:390,height:844},locale:'en-US',timezoneId:'Asia/Tokyo'
  });
  try {
    const page=await context.newPage();
    let displayZone='America/New_York',at;
    await page.route('**/api/home',route=>route.fulfill({json:{...home,timeZone:'Eastern Standard Time',displayZone}}));
    await page.route('**/api/program-notice/*',route=>route.fulfill({json:{
      id:8,child:'',event:'updated',kind:'product',target:'Sample',at
    }}));
    for(const [sample,date,hour] of [
      ['2026-12-21T04:59:00Z','Dec 20, 2026','11:59 PM'],
      ['2026-12-21T05:00:00Z','Dec 21, 2026','12:00 AM'],
      ['2026-06-21T04:00:00Z','Jun 21, 2026','12:00 AM'],
      ['2026-06-21T04:00:00Z','Jun 21, 2026','4:00 AM UTC']
    ]) {
      if(hour.includes('UTC'))displayZone='Unsupported/Example';
      at=sample;
      await page.goto('about:blank');
      await page.goto(origin+'/#programs/8');
      const text=(await page.locator('#sheet .recordLine').innerText({timeout:3500})).replace(/\s+/g,' ');
      if(!text.includes(date) || !text.includes(hour))throw Error('Incorrect PC timestamp '+text);
    }
    return 'PASS Tokyo phone showing winter and summer PC midnights and a labeled UTC fallback';
  }finally{await context.close()}
}
