async page => {
  const ensure = (value, line) => { if (!value) throw Error(line); };
  const home = new URL('/',page.url()).href;
  const button = name => page.getByRole('button',{name,exact:true});
  await page.goto(home);
  await button('Local demo').waitFor({timeout:5000});
  await page.waitForFunction(() => navigator.serviceWorker.controller != null, null, {timeout:8000});
  const manifest = await page.evaluate(async () => {
    const res = await fetch(document.querySelector('link[rel=manifest]').href);
    const manifest = await res.json();
    const files = await Promise.all(manifest.icons.map(async icon => {
      const image = new Image();
      image.src = icon.src;
      await image.decode();
      return icon.sizes === image.naturalWidth + 'x' + image.naturalHeight;
    }));
    return {files, manifest, type:res.headers.get('Content-Type')};
  });
  ensure(manifest.files.every(Boolean) && manifest.type.includes('manifest+json'), 'Invalid manifest assets');
  ensure(manifest.manifest.display === 'standalone' && manifest.manifest.start_url === '/' && manifest.manifest.scope === '/', 'Scope or mode');
  ensure(manifest.manifest.icons.some(i=>i.purpose==='maskable'), 'Missing maskable icon');
  await page.setViewportSize({width:390,height:844});
  await button('Devices').click();
  await page.getByRole('button',{name:/Add to Home Screen/}).click();
  await page.getByRole('dialog').getByText('Tap Share').waitFor({timeout:3000});
  await page.keyboard.press('Escape');
  await page.goBack();
  await button('Pause').waitFor({timeout:3000});
  await page.goto(home+'#history');
  await page.getByText('Time by app',{exact:true}).waitFor({timeout:4000});
  const keys = await page.evaluate(async () => {
    const keys = await caches.keys();
    return (await Promise.all(keys.filter(x=>x.startsWith('family-pc-shell-')).map(async k=>
      (await (await caches.open(k)).keys()).map(u=>new URL(u.url).pathname)))).flat();
  });
  ensure(keys.includes('/') && !keys.some(k=>k.startsWith('/api/')), 'Private content in offline cache');
  try {
    await page.context().setOffline(true);
    await page.reload({waitUntil:'domcontentloaded',timeout:10000});
    await button('Try again').waitFor({timeout:10000});
    ensure(!await button('Mia').isVisible() && !await button('Rules').isVisible(),'Exposed private data offline');
  } finally { await page.context().setOffline(false); }
  if (await button('Try again').isVisible()) await button('Try again').click({timeout:2000}).catch(()=>{});
  await button('Today').waitFor({timeout:6000});
  await button('Today').click();
  return 'Passed standalone manifest, real icon sizes, Home Screen help, shortcuts, history, offline launch, private cache and reconnect';
}
