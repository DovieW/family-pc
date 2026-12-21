import {test} from 'node:test';
import {readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import {setImmediate as flush} from 'node:timers/promises';

test('reporter probes Windows, respects mode, coalesces tab changes and reconnects',async t=>{
  function event() {
    const listeners=[];
    return {addListener:f=>listeners.push(f),emit:(...args)=>listeners.forEach(f=>f(...args))};
  }
  const manifest=JSON.parse(readFileSync(new URL('../../extension/manifest.json',import.meta.url),'utf8'));
  const calls=[],timers=new Map(),badges=[],alarms=[],connections=[];
  let mode={level:'full',media:true,profiles:true},focused=true,queries=0;
  const updates=[];
  const tab={id:7,active:true,audible:true,title:'Fractions',url:'https://math.example/fractions?lesson=3&token=redact'};
  const timer=t.mock.method(globalThis,'setTimeout',(fn,delay)=>{timers.set(fn,delay);return fn;});
  t.mock.method(globalThis,'clearTimeout',fn=>timers.delete(fn));
  async function tick(){
    const [fn]=[...timers.entries()].sort((a,b)=>a[1]-b[1])[0];
    timers.delete(fn);
    fn();
    await flush();
  }
  globalThis.chrome={
    runtime:{getURL:f=>'chrome-extension://sample/'+f,getManifest:()=>manifest,onInstalled:event(),onStartup:event(),connectNative(name){
      assert.equal(name,'app.family_pc.requests');
      const channel={onDisconnect:event(),onMessage:event(),disconnect(){channel.onDisconnect.emit();},
        postMessage(msg){calls.push(msg);queueMicrotask(()=>channel.onMessage.emit({reporting:mode}));}};
      connections.push(channel);
      return channel;
    }},
    alarms:{onAlarm:event(),get:async()=>null,create:async(name,info)=>alarms.push({name,...info})},
    action:{setTitle(){},setBadgeText:({text})=>badges.push(text),setBadgeBackgroundColor(){}},
    windows:{onFocusChanged:event(),getLastFocused:async()=>({focused,id:1})},
    tabs:{onActivated:event(),onUpdated:event(),query:async()=>{queries++;return [tab];},get:async()=>({...tab}),update:async(...args)=>updates.push(args)},
    webNavigation:{onErrorOccurred:event()}
  };
  t.after(()=>{delete globalThis.chrome;timer.mock.restore();});
  await import('../../extension/reporter.js');
  await flush();await tick();
  assert.deepEqual(alarms,[{name:'family-pc-status',periodInMinutes:0.5}]);
  assert.deepEqual(calls[0],{action:'report',signal:{version:manifest.version,probe:true}});
  const source=calls[1].signal.source;
  assert.match(source,/^[0-9a-f]{32}$/);
  assert.equal(calls[1].signal.url,'https://math.example/fractions?lesson=3');
  assert.equal(calls[1].signal.title,'Fractions');
  assert.equal(calls[1].signal.audible,true);
  assert.equal(badges.at(-1),'ON');
  await tick();await tick();
  const before=calls.length;
  for(let i=0;i<80;i++)chrome.tabs.onUpdated.emit(7,{title:'late'},tab);
  await tick();
  assert.equal(calls.length,before+2);
  chrome.webNavigation.onErrorOccurred.emit({frameId:0,tabId:7,url:'https://blocked.example/',error:'net::ERR_BLOCKED_BY_ADMINISTRATOR'});
  await flush();
  assert.equal(calls.at(-1).signal.blocked,true);
  assert.equal(calls.at(-1).signal.title,undefined);
  assert.equal(calls.at(-1).signal.audible,false);
  mode.budget={stopped:['math.example'],allowed:[]};
  await tick();await tick();
  assert.ok(updates.length>0);
  assert.deepEqual(updates.at(-1),[7,{url:'chrome-extension://sample/limit.html#math.example'}]);
  assert.ok(calls.filter(c=>!c.signal.probe).every(c=>c.signal.source===source));
  delete mode.budget;
  focused=false;
  chrome.windows.onFocusChanged.emit(1);await tick();
  assert.deepEqual(calls.at(-1).signal,{version:manifest.version,source,focused:false});
  focused=true;
  connections[0].disconnect();
  mode={level:'off',media:false};
  const old=queries;
  chrome.alarms.onAlarm.emit(alarms[0]);await tick();
  assert.equal(connections.length,2);
  assert.equal(queries,old);
  assert.deepEqual(calls.at(-1).signal,{version:manifest.version,focused:false});
  assert.equal(badges.at(-1),'');
  // The old host rejects unknown fields. A staged rollout still works.
  assert.equal('source' in calls.at(-1).signal,false);
});
