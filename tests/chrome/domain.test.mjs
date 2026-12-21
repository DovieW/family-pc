import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {domain, suggested, ruleFor, displayTime} from '../../extension/domain.js';

test('transparent tab reporting without host, scripting or external access',()=>{
  const def = JSON.parse(readFileSync(new URL('../../extension/manifest.json',import.meta.url)));
  assert.deepEqual(def.permissions,['nativeMessaging','tabs','webNavigation','alarms']);
  for (const name of ['host_permissions','content_scripts','optional_permissions','externally_connectable'])
    assert.equal(def[name],undefined);
  assert.match(def.content_security_policy.extension_pages,/connect-src 'none'/);
  assert.equal(def.incognito,'not_allowed');
  assert.equal(def.action.default_popup,'popup.html');
  for(const [size,file] of Object.entries(def.icons)){
    const bytes=readFileSync(new URL('../../extension/'+file,import.meta.url));
    assert.equal(bytes.readUInt32BE(16),Number(size));
    assert.equal(bytes.readUInt32BE(20),Number(size));
  }
});
test('only canonical DNS names are suggested',()=>{
  assert.equal(suggested('https://www.Science.Example:8443/lesson?q=private#p'),'www.science.example');
  assert.equal(suggested('http://example.com./a'),'example.com');
  for(const url of ['file:///private',undefined,'chrome://settings','chrome-extension://example.org/',
    'https://127.0.0.1','https://localhost','https://[::1]/','about:blank']) assert.equal(suggested(url),'');
  assert.equal(domain(' Example.org. '),'example.org');
  for(const v of ['bad..test','user@example.org','example.org/secret','1.2.3.4','*.example','site.test:80',
    'example.org?token','bad-.site','foo.0x1','-invalid.com','a'.repeat(64)+'.test'])
    assert.equal(domain(v),'');
});
test('specific host suffix exceptions override broad rules and respect label boundaries',()=>{
  const rules={webMode:'approved',approved:['library.example','mail.video.library.example'],
    blocked:['video.library.example']};
  assert.equal(ruleFor('books.library.example',rules),'approved');
  assert.equal(ruleFor('watch.video.library.example',rules),'blocked');
  assert.equal(ruleFor('mail.video.library.example',rules),'approved');
  assert.equal(ruleFor('notlibrary.example',rules),'request');
  assert.equal(ruleFor('other.example',{...rules,webMode:'blocked'}),'open');
});
test('remaining time rounds to the next minute',()=>{
  assert.equal(displayTime(0),'Time used up');
  assert.equal(displayTime(1),'1m left');
  assert.equal(displayTime(3600),'1h left');
  assert.equal(displayTime(3601),'1h 1m left');
});

import {observation,disclosure} from '../../extension/activity.js';
const page={active:true,url:'https://school.example/unit/3?lesson=2#section4',title:'Three little birds',audible:true};
const full={level:'full',media:true};
test('report only the active regular tab and avoid collecting data in off mode',()=>{
  assert.deepEqual(observation({...page,incognito:true},full),{focused:false});
  assert.deepEqual(observation({...page,active:false},full),{focused:false});
  assert.deepEqual(observation({...page,discarded:true},full),{focused:false});
  assert.deepEqual(observation(page,{level:'off',media:false}),{focused:true,audible:false});
  assert.deepEqual(observation(page,{level:'domains',media:true}),{focused:true,audible:true,url:'https://school.example/',blocked:false});
  assert.ok(disclosure(full).includes('page titles'));
});
test('detailed URLs and titles are filtered locally before transmission',()=>{
  assert.equal(observation(page,full).url,page.url);
  assert.equal(observation(page,full).title,page.title);
  for(const url of [
    'https://me:secret@site.example/?code=secret&test=4#access_token=secret',
    'https://site.example/password/reset/secret','https://site.example/?%74oken=secret',
    'https://site.example/?redirect=https%3A%2F%2Felsewhere.example%2Fsecret',
    'https://site.example/#password=secret','file:///secret','chrome://history/secret'
  ]) assert.ok(!JSON.stringify(observation({...page,url},full)).includes('secret'));
  assert.equal(observation({...page,title:'alice@example.test'},full).title,undefined);
  assert.equal(observation(page,full,true).title,undefined);
  assert.equal(observation(page,full,true).audible,false);
});

test('website cutoff requests use the most specific category or the fallback',async()=>{
  const {stoppedCategory}=await import('../../extension/domain.js');
  const family={categories:[
    {id:'games',sites:['game.example'],remaining:0},
    {id:'math',sites:['learn.game.example'],remaining:null},
    {id:'other',sites:[],remaining:0,fallback:true}
  ]};
  assert.equal(stoppedCategory('fun.game.example',family).id,'games');
  assert.equal(stoppedCategory('learn.game.example',family),undefined);
  assert.equal(stoppedCategory('new.example',family).id,'other');
  assert.equal(stoppedCategory('game.example'),undefined);
});
