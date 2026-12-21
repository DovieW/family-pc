// Exercise the worker without browser permission, push credentials or a network.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';

const source=readFileSync(new URL('../src/FamilyPC/shell-worker.js',import.meta.url),'utf8');

test('software alert opens a local event or wakes the current parent dashboard',async()=>{
  const handlers={},origin='https://pc.example.test';
  let notification,opened,message,closed,focused;
  const dashboard={url:origin+'/#rules',focus:async()=>{focused=true;},postMessage:data=>{message=data;}};
  let windows=[];
  const self={
    location:{origin},addEventListener:(name,fn)=>{handlers[name]=fn;},
    clients:{matchAll:async()=>windows,openWindow:async href=>{opened=href;}},
    registration:{showNotification:async(title,options)=>{notification={...options,close:()=>{closed=true;}};}}
  };
  runInNewContext(source,{__ASSETS__:{},self,URL});
  async function emit(name,event) {
    let job;
    handlers[name]({...event,waitUntil:task=>{job=task;}});
    await job;
  }
  async function click(route) {
    await emit('push',{data:{json:()=>({route})}});
    await emit('notificationclick',{notification});
  }
  await click('programs/42');
  assert.equal(opened,'/#programs/42');
  assert.ok(closed);
  for(const route of ['devices','inbox','history','digest/2']) {
    await click(route);
    assert.equal(opened,'/#'+route);
  }
  for(const route of ['digest/Mia','digest/0','digest/1?name=sam','programs/0','programs/abc','programs/1?name=sample','https://example.test','programs/5/6',null]) {
    await click(route);
    assert.equal(opened,'/#today');
  }
  windows=[dashboard];
  await click('programs/103');
  assert.ok(focused);
  assert.equal(message.action,'open');
  assert.equal(message.route,'programs/103');
});
