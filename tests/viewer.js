async page => {
  const expect = (ok,label) => { if (!ok) throw Error(label); };
  const b = name => page.getByRole('button',{name,exact:typeof name === 'string'});
  const click = name => b(name).click({timeout:4000});
  const open = async () => {
    await click(/^Live View/);
    await b('End Live View').waitFor({timeout:5000});
  };
  await page.goto(new URL('/',page.url()).href);
  await page.setViewportSize({width:390,height:844});
  await click('Noah');
  expect(!await b(/^Live View/).count(), 'Offered sharing for locked profile');
  await click('Mia');
  await open();
  const display = page.locator('#display');
  const first = await display.getAttribute('src');
  await page.waitForFunction(src=>document.querySelector('#display').src!==src,first,{timeout:4000});
  expect(await display.evaluate(i=>i.naturalWidth===1200), 'No decoded fictional desktop');
  for (const [width,height] of [[320,568],[375,667],[393,852],[844,390],[980,690]]) {
    await page.setViewportSize({width,height});
    expect(await page.locator('#viewer').evaluate(d=>d.scrollWidth<=d.clientWidth+1), 'Live View overflow '+width);
    expect(await display.isVisible(),'Missing screen '+width);
  }
  await click('Detail');
  await click('Zoom in');
  expect(await page.locator('#picture').evaluate(p=>p.scrollWidth>p.clientWidth),'Zoom');
  await click('Fit to screen');
  await click('Expand view');
  await click('Exit expanded view');
  await click('Data saver');
  await page.locator('#viewExtra').click();
  await click('Add 15m');
  await page.locator('#viewInfo').filter({hasText:'Added 15m'}).waitFor({timeout:4000});
  await page.locator('#viewExtra').click();
  await click('Remove today’s extra time');
  await page.locator('#viewRules').click();
  await page.getByRole('heading',{name:'Change access'}).waitFor({timeout:4000});
  await page.keyboard.press('Escape');
  await click('End Live View');
  expect(!(await display.getAttribute('src')),'Frame remained after closing');
  await open();
  await click('Pause PC');
  await click('Pause computer time');
  await b('Done').waitFor({timeout:4000});
  expect(!(await display.getAttribute('src')),'Frame remained after pause');
  await click('Done');
  await click('Resume');
  await page.setViewportSize({width:390,height:844});
  await open();
  await page.keyboard.press('Escape');
  await page.waitForFunction(()=>!document.querySelector('#display').hasAttribute('src'),null,{timeout:3000});
  return 'Passed profile isolation, live frames, portrait and landscape, zoom, expand, quality, actions, pause and cleanup';
}
