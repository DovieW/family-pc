async demoPage => {
  // Route only the fictional localhost dashboard. Exercise a health-only change
  // while the activity data and policy revision remain identical.
  const home = new URL('/',demoPage.url());
  if (home.hostname !== '127.0.0.1') throw Error('Use the loopback demo');
  const api = new URL('/api/home',home).href;
  let warning=false;
  const demo = await demoPage.request.get(api,{headers:{'X-Family-PC':'1'}});
  const data = await demo.json();
  if (!data.demo) throw Error('Expected demo data');
  const alert = 'Check · Codex is not running';
  // WebKit's active worker can bypass route fixtures. Keep this mock on
  // its own page while the other suites exercise the real service worker.
  const context = await demoPage.context().browser().newContext({serviceWorkers:'block',viewport:{width:390,height:844}});
  try {
    const page = await context.newPage();
    await page.route(api,route=>route.fulfill({json:{...data,demo:false,enforce:true,
      health:{'Codex CLI':warning?alert:'Running under designated account'}}}));
    const status = name=>page.getByRole('button',{name,exact:true}).waitFor({timeout:4000});
    await page.goto(home.href);
    await status('PC online');
    warning=true;
    await page.evaluate(()=>window.dispatchEvent(new Event('online')));
    await status('1 PC alert');
    await page.getByRole('button',{name:'1 PC alert'}).click();
    await page.getByText(alert,{exact:true}).waitFor({timeout:4000});
    await page.getByRole('button',{name:'Today',exact:true}).click();
    warning=false;
    await page.evaluate(()=>window.dispatchEvent(new Event('online')));
    await status('PC online');
    data.children[1].issues={'Internet controls':'Check which applications can go online.'};
    await page.evaluate(()=>window.dispatchEvent(new Event('online')));
    await status('1 PC alert');
    await page.getByRole('button',{name:'1 PC alert'}).click();
    await page.getByRole('button',{name:/Noah · Internet controls/}).click({timeout:4000});
    await page.getByText('Noah’s protection',{exact:true}).waitFor({timeout:4000});
    return 'Health changes and a different child’s protection problems raise actionable alerts';
  } finally {
    await context.close();
  }
}
