import {test} from 'node:test';
import assert from 'node:assert/strict';
import {budgetMonitor,limitedHost} from '../../extension/budget.js';

const policy={stopped:['play.example','ads.book.play.example'],allowed:['book.play.example']};
const page='chrome-extension://sample/limit.html';
const tab={id:42,url:'https://kids.play.example/video?private=redact#chapter',active:true};
test('cutoffs respect exact boundaries and more specific exceptions',()=>{
  const host=url=>limitedHost({...tab,url},policy);
  assert.equal(host('https://play.example/'),'play.example');
  assert.equal(host('https://Kids.PLAY.example./'),'kids.play.example');
  assert.equal(host('https://book.play.example/'),'');
  assert.equal(host('https://part.book.play.example/'),'');
  assert.equal(host('https://ads.book.play.example/'),'ads.book.play.example');
  for(const url of ['https://play.example.org','https://notplay.example/','file:///play.example',
    'chrome://history','https://play.example@book.example',page+'#play.example',undefined])assert.equal(host(url),'');
  for(const patch of [{id:-1},{discarded:true},{incognito:true},{pendingUrl:'https://school.example'}])
    assert.equal(limitedHost({...tab,...patch},policy),'');
  assert.equal(limitedHost(tab,null),'');
});

test('a cutoff stops loaded foreground and background pages without switching tabs or leaking paths',async()=>{
  const enforce=budgetMonitor();
  const open=[tab,{...tab,id:2,active:false,url:'http://play.example/live'}, {...tab,id:3},
    {...tab,id:4},{...tab,id:5,incognito:true},{...tab,id:6,url:'https://books.example/'},{...tab,id:7}];
  const writes=[];
  const tabs={query:async()=>open,get:async id=>{
    if(id===3)return {...tab,id,url:'https://school.example/'};
    if(id===4)throw Error('closed');
    if(id===7)return {...tab,id,pendingUrl:'https://next.example/'};
    return open.find(t=>t.id===id);
  },update:async(...args)=>writes.push(args)};
  assert.ok(await enforce(policy,tabs,page));
  assert.deepEqual(writes,[[42,{url:page+'#kids.play.example'}],[2,{url:page+'#play.example'}]]);
  assert.ok(await enforce(null,{query:()=>assert.fail('no query when disabled')},page));
});
test('blocked navigations, refused transitions and enumeration errors report failures, recovery clears them',async()=>{
  const enforce=budgetMonitor();
  const tabs={query:async()=>[tab],get:async()=>tab,update:async()=>{}};
  assert.ok(await enforce(policy,tabs,page,0));
  assert.ok(await enforce(policy,tabs,page,5000));
  assert.equal(await enforce(policy,tabs,page,10000),false);
  assert.ok(await enforce(policy,{...tabs,query:async()=>[]},page,11000));
  assert.ok(await enforce(policy,tabs,page,12000));
  assert.equal(await enforce(policy,{...tabs,update:async()=>{throw Error();}},page),false);
  assert.equal(await enforce(policy,{query:async()=>{throw Error();}},page),false);
});

test('profile changes close unmatched websites but retain specific HTTPS exceptions',()=>{
  const strict={onlyAllowed:true,stopped:['ads.book.example'],allowed:['book.example']};
  assert.equal(limitedHost(tab,strict),'kids.play.example');
  assert.equal(limitedHost({...tab,url:'https://read.book.example/'},strict),'');
  assert.equal(limitedHost({...tab,url:'https://ads.book.example/'},strict),'ads.book.example');
  assert.equal(limitedHost({...tab,url:'http://book.example/'},strict),'book.example');
  assert.equal(limitedHost({...tab,url:'chrome://settings'},strict),'');
  assert.equal(limitedHost(tab,{...strict,stopped:[]}), 'kids.play.example');
  assert.equal(limitedHost(tab,{...strict,onlyAllowed:false}), '');
});
