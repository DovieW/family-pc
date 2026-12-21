import {shiftDay, dayLabel, appName} from './activity.js';

const days=['Monday','Tuesday','Wednesday','Thursday','Friday','Saturday','Sunday'];
const flags=[
  ['Profiles & time',{profiles:'Named profiles',schedule:'Weekly profile schedule',vacation:'Vacation dates',
    budgets:'Category budgets',exemptions:'Exemptions from regular time',shared:'Shared cap or extra time',together:'Together sessions'}],
  ['My Time',{askProfile:'Ask to change profiles',askCategory:'Ask for category time',askTogether:'Ask to use the PC together',
    explanations:'Include reasons with requests',messages:'Parent messages',wishlist:'Wish list',switchUser:'Switch user'}],
  ['Parent tools',{reasons:'Explain restrictions',simulator:'Rule simulator',timeline:'Record detailed activity timeline',digest:'Weekly digest'}]
];
const newPlan=()=>({features:Object.fromEntries(flags.flatMap(([,group])=>Object.keys(group).map(name=>[name,false]))),
    profiles:[],categories:[],schedule:[]});
const groupNames={cap:'Shared cap',extra:'Shared extra minutes',together:'Together session'};
const uid=()=>Array.from(crypto.getRandomValues(new Uint8Array(8)),n=>n.toString(16).padStart(2,'0')).join('');
const csv=value=>value.split(/[,\n]/).map(s=>s.trim().toLowerCase()).filter(Boolean);
const limits=value=>Object.fromEntries(csv(value).map(entry=>{
  const i=entry.lastIndexOf('=');
  if(i<1 || !/^\d+$/.test(entry.slice(i+1).trim()))throw new Error('Use a name and minutes, like paint=20.');
  return [entry.slice(0,i).trim(),Number(entry.slice(i+1))];
}));
const times=value=>value.trim()?value.split(',').map(s=>{
  const pair=s.trim().split('-').map(v=>v.trim());
  if(pair.length!==2)throw new Error('Use hours like 15:00-18:00.');
  return {start:pair[0],end:pair[1]};
}):[];
const edit=(items,previous,next)=>previous?items.map(v=>v===previous?next:v):[...items,next];
const amount=n=>n<0?'Unlimited':!n?'Blocked':n+' min';
const lists={sites:'Approved sites',blockedSites:'Blocked sites',internetApps:'Apps with internet',apps:'App limits',siteLimits:'Site limits',
  requestKinds:'Allowed request types',windows:'Opening hours'};
const content=(key,items)=>{
  if(!items)return '';
  if(key==='windows')return items.map(w=>w.start+'-'+w.end).join(', ');
  return (Array.isArray(items)?items:Object.entries(items).map(([k,v])=>k+'='+v)).join(', ');
};
export function familyTools(ui) {
  const {el,button,modal,request,update,error,info,sub,row,dateTime,usedTime,confirm}=ui;
  const stack=(...items)=>el('div','stack family',...items);
  const card=(...items)=>el('section','card rows',...items);
  const heading=text=>el('h2','',text);
  const action=(title,fn)=>button('secondary',fn,title);
  const data=ui.data, child=ui.child;
  const today=()=>child().days.at(-1).date;
  const plan=()=>data().family.children[child().id]||newPlan();
  const people=ids=>ids.map(k=>data().children.find(c=>c.id===k)?.name||k).join(', ');
  const display=seconds=>usedTime(Math.max(0,seconds));
  const stamp=s=>dateTime(s*1000);
  const show=(title,...body)=>{
    modal(title,stack(...body));
    const titleNode=document.querySelector('#title');
    titleNode.tabIndex=-1;
    titleNode.focus({preventScroll:true});
  };
  const form=(label,save,...parts)=>{
    const submit=el('button','primary',label);
    submit.type='submit';
    const node=el('form','family',...parts,submit);
    node.setAttribute('aria-labelledby','title');
    node.onsubmit=async event=>{
      event.preventDefault();
      submit.disabled=true;
      try{await save();}
      catch(e){error(e);}
      finally{submit.disabled=false;}
    };
    return node;
  };
  const input=(value='',type='text',props={})=>Object.assign(el('input'),{type,value,required:true,...props});
  const number=(value,props={})=>input(value,'number',{min:0,max:1440,inputMode:'numeric',...props});
  const label=(name,field)=>el('label','',name,field);
  const checkbox=(checked=false)=>input('yes','checkbox',{checked,required:false});
  const check=(name,box,detail='')=>el('label','familyCheck',box,el('span','',name,sub(detail)));
  const select=(items,value)=>{
    const node=el('select');
    for(const [key,name] of items)node.append(new Option(name,key));
    node.value=value??items[0]?.[0]??'';
    return node;
  };
  const yesNo=val=>select([['','Everyday'],['yes','On'],['no','Off']],val==null?'':val?'yes':'no');
  const chosen=node=>node.value===''?null:node.value==='yes';
  const duration=()=>select([['15','15 minutes'],['30','30 minutes'],['60','1 hour'],['120','2 hours'],['today','Until midnight']],'30');
  const length=field=>field.value==='today'?{duration:'today'}:{minutes:Number(field.value)};
  function familyWith(next,id=child().id) {
    const family=data().family;
    return {...family,children:{...family.children,[id]:next}};
  }
  const save=(family,message)=>update({action:'family',family},message);
  const change=(fields,message)=>save(familyWith({...plan(),...fields}),message);
  function settings() {
    const options=plan().features,values={};
    const groups=flags.map(([title,group])=>el('fieldset','',el('legend','',title),...Object.entries(group).map(([key,name])=>
      check(name,values[key]=checkbox(options[key])))));
    const undo=checkbox(data().family.undo);
    show('Family features',info('For '+child().name+' · Disabled features keep their definitions. Activity history stays on the PC.'),
      form('Save features',()=>{
        const features=Object.fromEntries(Object.entries(values).map(([key,node])=>[key,node.checked]));
        return save({...familyWith({...plan(),features}),undo:undo.checked},'Family features saved');
      },...groups,el('fieldset','',el('legend','','All children'),check('Configuration restore',undo,'Keep local copies for undo.'))));
  }
  function endSession() {
    const j=data().joint;
    if(!j)return;
    confirm('End Together?',people([j.host])+' can continue alone under their usual rules. Everyone else should leave the screen.',
      'End for everyone',()=>update({action:'endJoint',key:j.id},'Session ended',j.host));
  }
  function activeSession() {
    const j=data().joint;
    if(!j||!j.members.includes(child().id))return [];
    const host=data().children.find(c=>c.id===j.host);
    const group=host?.time.group;
    const heading=group?'Together · '+display(group.remaining)+' left':'Together is ending';
    const funding=j.personal?'Personal time for each child':'Joint allowance';
    const names=people(j.members);
    return [card(row('clock',heading,names+' · '+funding,pools))];
  }
  function home() {
    const p=plan(),f=p.features,t=child().time;
    if(!Object.values(f).some(Boolean))return [];
    const panel=el('section','card family summaryPanel',
      el('div','spread',el('div','',sub(t.source==='Everyday'?'Active profile':t.source),heading(t.profile)),action('Manage',hub)));
    if(t.next)panel.append(info('Next · '+t.next.name+' · '+dateTime(t.next.at)));
    if(t.regular!==child().used)panel.append(sub(display(child().used)+' on screen · '+display(t.regular)+' toward regular time'));
    if(f.budgets)for(const c of t.categories.slice(0,3))panel.append(bar(c));
    if(t.pool)panel.append(row('clock',t.pool.name,display(t.pool.remaining)+' available',pools));
    if(f.reasons&&!t.allowed)panel.append(button('text',restrictions,t.explanation));
    return [panel];
  }
  function bar(c) {
    const remaining=c.remaining==null?'Unlimited':c.minutes===0?'Blocked':display(c.remaining)+' left';
    const line=el('div','budgetLine',el('div','spread',el('strong','',c.name),sub(remaining)),
      sub(display(c.used)+' used'+(c.exempt?' · Exempt':'')));
    if(c.minutes>0){
      const meter=Object.assign(el('progress'),{max:c.minutes*60,value:c.used});
      meter.setAttribute('aria-label',c.name+' used');
      line.append(meter);
    }
    return line;
  }
  function hub() {
    const f=plan().features,t=child().time;
    const menu=card(row('rules','Family features','Turn individual tools on or off',settings),
      row('today','Profiles & schedule',f.profiles?t.profile+' active':'Off · Set up profiles',profiles),
      row('activity','Activity budgets',f.budgets?t.categories.length+' categories':'Off · Set up categories',categories),
      row('clock','Shared screen time','Reservations, extra time and joint use',pools));
    if(f.messages||f.wishlist)menu.append(row('inbox','Messages & wish list','Send a note or see saved ideas',messages));
    if(f.reasons)menu.append(row('rules','Recent restrictions','See why access was blocked',restrictions));
    if(f.simulator)menu.append(row('rules','Rule simulator','Check hours, apps, websites and USB',()=>simulate()));
    if(f.digest)menu.append(row('activity','Weekly digest','Compare two weeks',()=>digest()));
    if(f.timeline)menu.append(row('activity','Activity timeline','Browse the day',()=>timeline(today())));
    menu.append(row('clock','Change history',data().family.undo?'Review or restore settings':'See who made changes',()=>history()));
    show(child().name+' · Family tools',menu);
  }
  function profiles() {
    const p=plan(),t=child().time;
    const items=card(...p.profiles.map(item=>row('today',item.name,item.name===t.profile?'Active · '+t.source:'Edit or activate',()=>profile(item))));
    const grid=el('section','weekPlan');
    for(const day of days) {
      const shifts=p.schedule.filter(s=>s.weekday===day).sort((a,b)=>a.start.localeCompare(b.start));
      const lane=el('div','dayLane',el('strong','',day.slice(0,3)));
      for(const shift of shifts)lane.append(button('slot',()=>schedule(shift),
        p.profiles.find(v=>v.id===shift.profile)?.name||'Profile',sub(shift.start+'–'+shift.end)));
      if(!shifts.length)lane.append(button('text',()=>schedule(null,false,day),'Everyday'));
      grid.append(lane);
    }
    const dates=p.schedule.filter(s=>s.from).map(s=>row('today',p.profiles.find(v=>v.id===s.profile)?.name,
      s.from+' – '+s.to+' · '+s.start+'–'+s.end,()=>schedule(s,true)));
    show('Profiles & schedule',info('Everyday supplies the defaults for '+child().name+'. '+(p.features.profiles?t.profile+' is active.':'Profiles are off.')),
      ...(t.source==='Temporary'?[action('End temporary profile',()=>update({action:'activate',key:''},'Schedule restored'))]:[]),
      items,action('New profile',()=>profile()),heading('Weekly schedule'),grid,
      ...(p.profiles.length?[action('Schedule a profile',()=>schedule()),heading('Vacation & dates'),...dates,
        action('Add vacation',()=>schedule(null,true))]:[]),action('Family features',settings));
  }
  function profile(item,copy=false) {
    const p=plan(),editing=!!item&&!copy;
    const id=editing?item.id:uid();
    const name=input(copy?item.name+' copy':item?.name||'','text',{maxLength:40,placeholder:'Homework'});
    const minutes=number(item?.minutes??'',{required:false,placeholder:'Everyday'});
    const web=select([['','Everyday'],['approved','Approved only'],['blocked','All except blocked']],item?.webMode);
    const usb=yesNo(item?.blockStorage),ask=yesNo(item?.requests);
    const fields={},enabled={};
    const sections=Object.entries(lists).map(([key,title])=>{
      const value=fields[key]=input(content(key,item?.[key]??child()[key]),'text',{required:false,autocapitalize:'none',
        placeholder:({windows:'15:00-18:00, 19:00-20:00',apps:'paint=20, blocks=0',siteLimits:'typing.com=30',
          requestKinds:'time, site, app, profile',internetApps:'chrome, paint'})[key]||'typing.com, library.example'});
      const box=enabled[key]=checkbox(item?.[key]!=null);
      const line=label(title+' for this profile',value);
      box.onchange=()=>{line.hidden=!box.checked;value.disabled=!box.checked;};
      box.onchange();
      return el('div','',check('Override '+title.toLowerCase(),box),line);
    });
    const caps={};
    const budgets=p.categories.map(c=>label(c.name, caps[c.id]=number(item?.limits?.[c.id]??'',{min:-1,required:false,placeholder:amount(c.minutes)})));
    function draft(){
      const next={id,name:name.value.trim(),minutes:minutes.value===''?null:Number(minutes.value),webMode:web.value||null,
        blockStorage:chosen(usb),requests:chosen(ask),limits:{}};
      for(const [key,field] of Object.entries(fields))if(enabled[key].checked){
        next[key]=key==='windows'?times(field.value):['apps','siteLimits'].includes(key)?limits(field.value):csv(field.value);
      }
      for(const [key,field] of Object.entries(caps))if(field.value!=='')next.limits[key]=Number(field.value);
      return familyWith({...p,profiles:edit(p.profiles,editing?item:null,next)});
    }
    const period=duration();
    const top=editing&&p.features.profiles?[label('Use once for',period),action('Activate saved profile',()=>
      update({action:'activate',key:id,...length(period)},'Profile activated'))]:[];
    const editor=form('Save profile',()=>save(draft(),'Profile saved'),label('Profile name',name),
      info('Leave settings unchanged to follow Everyday. Checked lists replace Everyday, including when empty.'),
      label('Regular minutes',minutes),label('Website access',web),label('Block USB storage',usb),label('Requests',ask),
      el('fieldset','',el('legend','','Access overrides'),...sections),
      ...(budgets.length?[el('fieldset','',el('legend','','Category minutes'),sub('−1 unlimited · 0 blocked'),...budgets)]:[]));
    if(p.features.simulator)editor.append(action('Test before saving',()=>{
      try{simulate(draft(),()=>show('Edit profile',editor),id);}catch(e){error(e);}
    }));
    if(editing)editor.append(action('Duplicate',()=>profile(item,true)),button('text',()=>confirm('Delete profile?',
      'This removes its schedule and ends any activation. Usage stays in history.','Delete',()=>change({
        profiles:p.profiles.filter(v=>v.id!==id),schedule:p.schedule.filter(v=>v.profile!==id)},'Profile deleted')),'Delete profile'));
    show(editing?item.name:'New profile',...top,editor);
  }
  function schedule(item,vacation=false,day='Monday') {
    const p=plan();
    const who=select(p.profiles.map(v=>[v.id,v.name]),item?.profile);
    const start=input(item?.start||'00:00','time');
    const midnight=checkbox(!item||item.end==='24:00');
    const end=input(midnight.checked?'18:00':item.end,'time');
    midnight.onchange=()=>end.disabled=midnight.checked;
    midnight.onchange();
    const from=input(item?.from||today(),'date'),to=input(item?.to||today(),'date');
    const choices=(vacation?data().children.map(c=>[c.id,c.name]):days.map(d=>[d,d])).map(([id,name])=>{
      const box=checkbox(id===(vacation?child().id:item?.weekday||day));
      if(id===child().id&&vacation)box.disabled=true;
      return {box,id,line:check(name,box)};
    });
    function assign(){
      if(!choices.some(c=>c.box.checked))throw new Error('Select at least one day.');
      let family=familyWith({...p,schedule:p.schedule.filter(s=>s!==item)});
      const chosen=p.profiles.find(v=>v.id===who.value);
      for(const option of choices.filter(o=>o.box.checked)){
        const id=vacation?option.id:child().id;
        const config=family.children[id]||newPlan();
        const peer=config.profiles.find(v=>v.name.toLowerCase()===chosen.name.toLowerCase());
        if(!peer)throw new Error('Create a matching '+chosen.name+' profile for '+people([id])+' first.');
        if(id!==child().id&&(!config.features.profiles||!config.features.vacation))throw new Error('Enable vacation for '+people([id])+' first.');
        const window={profile:peer.id,start:start.value,end:midnight.checked?'24:00':end.value,
          ...(vacation?{from:from.value,to:to.value}:{weekday:option.id})};
        family.children[id]={...config,schedule:[...config.schedule,window]};
      }
      return save(family,'Schedule saved');
    }
    show(vacation?'Vacation & dates':'Weekly profile',info('Uses the PC clock. Split overnight hours at midnight.'),
      form('Save schedule',assign,label('Profile',who),
        ...(vacation?[label('First day',from),label('Last day, inclusive',to),info('Each child uses their own profile with this name.')]:[]),
        el('fieldset','',el('legend','',vacation?'Children':'Repeat on'),...choices.map(c=>c.line)),
        el('div','rangeFields',label('Start',start),label('End',end)),check('Until midnight',midnight)),
      ...(item?[action('Remove from '+child().name+'’s schedule',()=>change({schedule:p.schedule.filter(s=>s!==item)},'Schedule removed'))]:[]));
  }
  function categories() {
    const p=plan(),t=child().time;
    const items=[];
    for(const item of p.categories){
      const c=t.categories.find(v=>v.id===item.id);
      items.push(el('section','card',c?bar(c):heading(item.name),info([...item.apps,...item.sites].join(', ')||'No assigned activities'),
        el('div','actions',action('Edit',()=>category(item)),...(c?.remaining!=null?[action('Add minutes',()=>credit(item))]:[]))));
    }
    show('Activity budgets',info('A single daily tally follows '+child().name+' across profiles. '+
      (p.features.budgets?'Individual app and website limits still apply.':'Category budgets are off.')),
      action('New category',()=>category()),...items,action('Family features',settings));
  }
  function credit(item) {
    const minutes=number(15,{min:1});
    show(item.name,form('Add time',()=>update({action:'credit',key:item.id,minutes:+minutes.value},'Category time added'),
      label('Extra minutes today',minutes),info('Regular time, hours, app limits and website blocks still apply.')));
  }
  function category(item,app,site) {
    const p=plan();
    const name=input(item?.name||'','text',{maxLength:40,placeholder:'Schoolwork'});
    const mins=number(item?.minutes??30,{min:-1});
    const apps=input((item?.apps||[app]).filter(Boolean).join(', '),'text',{required:false,placeholder:'winword, paint'});
    const sites=input((item?.sites||[site]).filter(Boolean).join(', '),'text',{required:false,placeholder:'typing.com, library.example'});
    const exempt=checkbox(item?.exempt);
    const other=checkbox(item?.id==='other');
    other.disabled=!!item;
    function draft() {
      const next={id:item?.id||(other.checked?'other':uid()),name:name.value.trim(),minutes:+mins.value,apps:csv(apps.value),sites:csv(sites.value),exempt:exempt.checked};
      return familyWith({...p,categories:edit(p.categories,item,next)});
    }
    const editor=form('Save category',()=>save(draft(),'Category saved'),
      label('Category name',name),label('Daily minutes',mins),sub('−1 unlimited · 0 blocked'),
      label('Programs, separated by commas',apps),label('Domains, separated by commas',sites),
      check('Exempt from regular time',exempt,'Requires exemptions. When regular time ends the PC locks unless restricted access can be verified.'),
      check('Other activity',other,'For unmatched activity. Leave programs and domains blank.'),
      info('Website time needs Chrome reporting and website history. App limits and site filtering must be on to enforce their budgets.'));
    if(item)editor.append(button('text',()=>confirm('Delete '+item.name+'?','This removes the category and its profile limits. History is kept.','Delete',()=>{
      const profiles=p.profiles.map(v=>({...v,limits:Object.fromEntries(Object.entries(v.limits||{}).filter(([k])=>k!==item.id))}));
      return change({categories:p.categories.filter(v=>v!==item),profiles},'Category removed');
    }),'Delete category'));
    show(item?'Edit category':'New category',editor);
  }
  function assignActivity(app,site) {
    const p=plan(),key=site?'sites':'apps',value=site||app;
    const pick=select(p.categories.filter(c=>c.id!=='other').map(c=>[c.id,c.name]),p.categories.find(c=>c[key].includes(value))?.id);
    show(value,info('Only future activity will use this category.'),
      ...(pick.options.length?[form('Assign category',()=>change({categories:p.categories.map(c=>({...c,[key]:c.id===pick.value?
        [...new Set([...c[key],value])]:c[key].filter(v=>v!==value)}))},'Assignment saved'),label('Category',pick))]:[]),
      action('New category',()=>category(null,app,site)));
  }
  function pools() {
    const family=data().family,t=child().time;
    const list=family.pools.map(pool=>{
      const current=[t.pool,t.together].find(v=>v?.id===pool.id);
      const box=el('section','card',heading(pool.name),info(groupNames[pool.mode]+' · '+pool.minutes+' min · '+(pool.enabled?'On':'Off')),
        sub(people(Object.keys(pool.members))));
      if(current)box.append(info(display(current.remaining)+' available to '+child().name+(pool.mode==='cap'?
        ' · '+display(current.reserved)+' reserved · '+display(current.flexible)+' flexible':'')));
      if(current?.hosted)box.append(sub('Hosted today · '+display(current.hosted)));
      if(current?.joined)box.append(sub('Joined a sibling today · '+display(current.joined)));
      box.append(action('Edit group',()=>poolEditor(pool)));
      if(pool.mode==='together'&&current&&!data().joint)box.append(action('Start together',()=>together(pool)));
      return box;
    });
    const j=data().joint;
    show('Shared screen time',...(j?[heading('Together · '+people(j.members)),
      info(people([j.host])+' hosts · '+(j.personal?'Personal time for each child':'Joint allowance')),
      sub('Approved until '+dateTime(j.until)+'. Earlier limits still apply.'),
      action('End together session',()=>update({action:'endJoint',key:j.id},'Session ended',j.host))]:[]),
      action('New group',()=>poolEditor()),...list,
      info('Turn on Shared cap or extra time and Together sessions for the participants in Family features.'),action('Family features',settings));
  }
  function poolEditor(pool) {
    const family=data().family;
    const name=input(pool?.name||'','text',{maxLength:40});
    const mode=select(Object.entries(groupNames),pool?.mode);
    const minutes=number(pool?.minutes??120);
    const enabled=checkbox(pool?.enabled??true);
    const members=data().children.map(c=>{
      const box=checkbox(!pool||Object.hasOwn(pool.members,c.id)),n=number(pool?.members[c.id]||0);
      const reserved=label('Reserved minutes for '+c.name,n);
      const sync=()=>{n.disabled=!box.checked||mode.value!=='cap';reserved.hidden=n.disabled;};
      box.onchange=sync;sync();
      return {id:c.id,box,n,sync,group:stack(check(c.name,box),reserved)};
    });
    mode.onchange=()=>members.forEach(m=>m.sync());
    show('Time group',form('Save shared time',()=>{
      const next={id:pool?.id||uid(),name:name.value.trim(),mode:mode.value,minutes:+minutes.value,enabled:enabled.checked,
        members:Object.fromEntries(members.filter(m=>m.box.checked).map(m=>[m.id,m.n.disabled?0:+m.n.value]))};
      return save({...family,pools:edit(family.pools,pool,next)},'Shared time saved');
    },label('Group name',name),label('Mode',mode),label('Daily minutes',minutes),check('Enabled',enabled),
    info('Reserved time is spent first. Reduce a reservation to release its unused minutes to the group.'),
    ...members.map(m=>m.group)),
    ...(pool?[button('text',()=>confirm('Delete group?',pool.name+' will no longer apply.','Delete',()=>
      save({...family,pools:family.pools.filter(v=>v!==pool)},'Group removed')),'Delete group')]:[]));
  }
  function together(pool) {
    const others=Object.keys(pool.members).filter(id=>child().partners?.includes(id)).map(id=>[id,checkbox(true)]);
    if(!others.length)return show('Start together',info('No eligible siblings. Check activity, group membership and website history.'),action('Shared screen time',pools));
    const cost=select([['joint','Joint allowance'],['personal','Personal time for each child']]);
    const period=duration();
    show('Start together',form('Approve session',()=>update({action:'joint',members:others.filter(([,v])=>v.checked).map(([id])=>id),
      personal:cost.value==='personal',...length(period)},'Session approved'),info(child().name+' hosts. The strictest access rules apply.'),
      ...others.map(([id,box])=>check(people([id]),box)),label('Charge to',cost),label('Duration',period)));
  }
  function restrictions() {
    const person=child();
    loadPanel('Recent restrictions',async box=>{
      const list=stack(),more=action('Show earlier blocks',()=>load().catch(error));
      let before=null;
      box.replaceChildren(sub(person.name+' · Right now'),heading(person.time.explanation),list,more);
      async function load(){
        more.disabled=true;
        try{
          const result=await request('restrictions/'+person.id+(before?'?before='+before:''));
          if(!result||!box.isConnected)return;
          for(const item of result.items){
            const detail=el('details','recordLine',el('summary','',item.target,sub(dateTime(item.at))),
              info(item.note||'No reason was recorded at the time.'));
            if(plan().features.simulator)detail.append(action('Check current rule',()=>simulate(null,restrictions,null,{[item.kind]:item.target})));
            if(item.kind==='site')detail.append(action('Website access',()=>ui.site(item.target)));
            if(item.kind==='app')detail.append(action('Program access',()=>ui.appLimit(item.target)));
            if(plan().features.budgets)detail.append(action('Assign category',()=>assignActivity(item.kind==='app'?item.target:null,item.kind==='site'?item.target:null)));
            list.append(detail);
          }
          if(!list.children.length)list.append(info('No restrictions recorded yet.'));
          before=result.before;
          more.hidden=!before;
        }finally{more.disabled=false;}
      }
      await load();
    });
  }
  function simulate(draft=null,back=null,profile=null,target={}) {
    const p=draft?.children[child().id]||plan();
    const date=input(today(),'date'),time=input(data().local.slice(11,16),'time');
    const site=input(target.site||'','text',{required:false,autocapitalize:'none',placeholder:'typing.com'});
    const app=input(target.app||'','text',{required:false,autocapitalize:'none',placeholder:'paint'});
    const preview=select([['','Follow schedule'],...(p.features.profiles?p.profiles.map(v=>[v.id,v.name]):[])],profile);
    const access=select([['activity','Time, program or website'],['internet','Internet for a program'],['usb','USB storage']]);
    access.onchange=()=>{
      app.disabled=access.value==='usb';app.required=access.value==='internet';
      site.disabled=access.value!=='activity';
      result.replaceChildren();
    };
    const fields={};
    const hypo=(title,key)=>label(title,fields[key]=number('',{required:false,placeholder:'Recorded minutes'}));
    const optional=n=>n.value===''?null:Number(n.value);
    const result=el('div','stack');
    result.setAttribute('role','status');
    const controls=el('details','',el('summary','','Try different usage'),
      hypo('Regular minutes','used'),hypo('App minutes','app'),hypo('Site minutes','site'),hypo('Used from pool by this child','pool'),
      ...p.categories.map(v=>hypo(v.name,'c'+v.id)));
    const editor=form('Test rules',async()=>{
      const input={date:date.value,time:time.value,access:access.value,app:app.disabled?'':app.value,site:site.disabled?'':site.value,draft,profile:preview.value||null,
        used:optional(fields.used),appMinutes:optional(fields.app),siteMinutes:optional(fields.site),poolUsed:optional(fields.pool),
        categories:Object.fromEntries(p.categories.filter(v=>fields['c'+v.id].value!=='').map(v=>[v.id,+fields['c'+v.id].value]))};
      const res=await request('simulate/'+child().id,input);
      if(!res||!result.isConnected)return;
      result.replaceChildren(el('section','callout',heading(res.view.allowed?'Allowed':'Restricted'),info(res.view.explanation),
        sub(res.view.profile+' · '+(res.limited?display(res.decision.remaining)+' regular or shared time left':'No daily time limit'))),...res.notes.map(info));
      if(!draft&&!res.view.allowed) {
        if(input.access==='usb'&&res.decision.reason==='available')result.append(action('USB storage access',()=>ui.grant('usb')));
        else if(input.access==='internet'&&res.decision.reason==='available'&&!res.blockedApps.includes(input.app))
          result.append(action('Internet access',()=>ui.grant('internet',input.app)));
        else if(input.site)result.append(action('Website access',()=>ui.site(input.site)));
        else if(input.app)result.append(action('Program access',()=>ui.appLimit(input.app)));
        const category=p.categories.find(v=>v.id===res.view.category);
        if(category){
          if(res.view.categories.find(c=>c.id===category.id)?.remaining===0)
            result.append(action('Add '+category.name+' time',()=>credit(category)));
          result.append(action('Edit category',()=>categoryEditor(category)));
        }
        if(res.decision.reason==='limit')result.append(res.canAddTime?action('Add regular time',ui.extra):action('Review shared time',pools));
        if(res.decision.reason==='schedule')result.append(action('Allow outside hours',ui.hours));
      }
      result.scrollIntoView({block:'nearest'});
    },label('Profile',preview),label('PC date',date),label('PC time',time),label('Check access',access),
      label('Program',app),label('Website in Chrome',site),sub('A website uses Chrome’s program and internet rules.'),controls);
    editor.addEventListener('input',()=>result.replaceChildren());
    const categoryEditor=category;
    show('Access & simulator',...(p.features.reasons?[info(child().time.explanation)]:[]),
      ...(back?[action(draft?'Return to draft':'Return to restrictions',back)]:[]),...(p.features.simulator?[editor,result]:[info('Enable the simulator to preview other rules.')]));
  }
  function loadPanel(title,load) {
    const box=stack(info('Loading…'));
    show(title,box);
    load(box).catch(error);
  }
  function messages() {
    const person=child();
    loadPanel('Messages & wish list',async box=>{
      function render(detail){
        if(!detail||!box.isConnected)return;
        box.replaceChildren();
        if(detail.plan.features.messages) {
          const body=input('','text',{maxLength:400,placeholder:'Dinner is at six'});
          box.append(form('Send message',async()=>{
            const response=await request('message/'+person.id,{body:body.value});
            render(response);
          },label('Message to '+person.name,body)),...detail.letters.map(l=>el('article','recordLine',
            el('strong','',l.author),info(l.body),sub(stamp(l.at)+' · '+(l.read?'Read '+stamp(l.read):'Unread')))));
        }
        if(detail.plan.features.wishlist)box.append(heading('Wish list'),
          ...(detail.wishes.length?detail.wishes.map(w=>row(w.kind==='site'?'web':'today',w.name,w.kind+' · '+stamp(w.at),
            w.kind==='site'?()=>ui.site(w.name):null)):[info('Nothing saved yet.')]));
      }
      render(await request('family/'+person.id));
    });
  }
  function digestNotice(id) {
    loadPanel('Weekly digest',async box=>{
      const link=await request('weekly-notice/'+id);
      if(!link||!box.isConnected)return;
      const person=data().children.find(c=>c.id===link.child);
      if(!person)throw Error('This child is no longer listed.');
      ui.choose(person);
      digest(link.end);
    });
  }
  function digest(end=today()) {
    loadPanel('Weekly digest',async box=>{
      const report=await request('digest/'+child().id+'?end='+end);
      if(!report||!box.isConnected)return;
      const peak=report.hours.indexOf(Math.max(...report.hours));
      const totals=(title,items,web)=>[heading(title),...items.slice(0,8).map(i=>row(web?'web':'today',
        web?i.app:appName(i.app),display(i.seconds),plan().features.budgets?()=>assignActivity(web?null:i.app,web?i.app:null):null))];
      const next=action('Next week',()=>digest(shiftDay(end,7)));
      next.disabled=shiftDay(end,7)>today();
      box.replaceChildren(el('div','actions',action('Previous week',()=>digest(shiftDay(end,-7))),next),
        el('div','callout',sub(child().name+' · '+dayLabel(report.from)+' – '+dayLabel(report.to)),heading(display(report.seconds)+' on screen'),
          info(display(report.previous)+' in the previous week'),sub(report.seconds?'Busiest hour · '+String(peak).padStart(2,'0')+':00':'No recorded activity')),
        ...(report.hosted?[info(display(report.hosted)+' of that time was spent hosting a Together session.')]:[]),
        ...(report.joined?[info('Also joined a sibling for '+display(report.joined)+'. That screen time is counted on the host account.')]:[]),
        info(report.requests+' requests · '+report.blocked+' observed blocks'),...report.highlights.map(info),
        ...totals('Favorite programs',report.apps,false),...totals('Top websites',report.sites,true),
        heading('First seen'),info([...report.newApps,...report.newSites].join(' · ')||'No new apps or sites recorded.'));
    });
  }
  function timeline(day) {
    const person=child();
    loadPanel('Activity timeline',async box=>{
      const date=input(day,'date',{max:today()});
      const kind=select([['','All activity'],['activity','Apps and sites'],['event','Events'],['blocked','Restrictions']]);
      const search=input('','search',{required:false,placeholder:'Find a site or program'});
      let rows=[],spanCursor=null,eventCursor=null,doneSpans=false,doneEvents=false;
      const list=stack(),more=action('Show earlier activity',()=>load().catch(error));
      function render() {
        const matches=rows.filter(v=>(!kind.value||v.type===kind.value||v.event===kind.value)&&
          v.text.toLowerCase().includes(search.value.trim().toLowerCase()));
        list.replaceChildren(...matches.sort((a,b)=>b.at-a.at).map(item=>item.node));
        if(!matches.length)list.append(info('No matching entries in this part of the day.'));
        more.hidden=doneSpans&&doneEvents;
      }
      async function load(){
        more.disabled=true;
        try{
          const [spans,events]=await Promise.all([
            doneSpans?[]:request('spans/'+person.id+'?day='+day+(spanCursor?'&before='+spanCursor:'')),
            doneEvents?{items:[]}:request('events/'+person.id+'?from='+day+'&to='+day+(eventCursor?'&before='+eventCursor:''))]);
          if(!spans||!events||!box.isConnected)return;
          for(const s of spans){
            const title=s.site||appName(s.app);
            const item=el('details','recordLine',el('summary','',title,sub(stamp(s.at)+' · '+display(s.seconds))),
              info(s.profile+' · '+s.category+' · '+appName(s.app)));
            if(s.members.length)item.append(info('Together · '+people(s.members)));
            if(plan().features.budgets)item.append(action('Assign category',()=>assignActivity(s.site?null:s.app,s.site)));
            rows.push({node:item,at:s.at,type:'activity',text:item.textContent});
          }
          for(const v of events.items){
            const item=el('article','recordLine',sub(dateTime(v.at)),el('strong','',v.event+' · '+v.kind),info(v.target),sub(v.note||''));
            if(v.event==='blocked'&&plan().features.reasons&&plan().features.simulator)item.append(action('Check current rule',()=>simulate(null,null,null,{[v.kind]:v.target})));
            rows.push({node:item,at:new Date(v.at).getTime()/1000,type:'event',event:v.event,text:item.textContent});
          }
          spanCursor=spans.at(-1)?.id;
          eventCursor=events.before;
          doneSpans=spans.length<100;
          doneEvents=!eventCursor;
          render();
        }finally{more.disabled=false;}
      }
      search.oninput=kind.onchange=render;
      box.replaceChildren(form('Show day',()=>timeline(date.value),label('Date',date)),label('Activity type',kind),label('Search loaded entries',search),
        info('Older history has hourly totals only. Detailed intervals begin when the timeline is enabled.'),list,more);
      await load();
    });
  }
  function history(before=null) {
    loadPanel('Change history',async box=>{
      const edits=await request('revisions'+(before?'?before='+before:''));
      if(!edits||!box.isConnected)return;
      box.replaceChildren(info('Review the settings in effect just before an edit. Restoring creates a new revision and keeps activity and replies.'));
      for(const entry of edits)box.append(row('rules',entry.actor+' · '+entry.action,
        (entry.child?people([entry.child])+' · ':'')+stamp(entry.at)+' · v'+entry.revision,
        entry.restorable&&data().family.undo?()=>restore(entry):null));
      if(!edits.length)box.append(info('No earlier changes.'));
      if(edits.length===50)box.append(action('Older changes',()=>history(edits.at(-1).id)));
    });
  }
  function restore(entry) {
    loadPanel('Review restore',async box=>{
      const review=await request('revisions/'+entry.id);
      if(!review||!box.isConnected)return;
      const rows=review.changes.map(c=>({c,box:checkbox(true)}));
      box.replaceChildren(info('Before revision '+entry.revision+' · Select changes to apply. Other settings stay as they are.'));
      if(!rows.length){box.append(info('Already matches.'));return;}
      box.append(form('Restore selected settings',()=>{
        const paths=rows.filter(v=>v.box.checked).map(v=>v.c.path);
        if(!paths.length)throw new Error('Choose at least one change.');
        return update({action:'restore',edit:entry.id,paths},'Settings restored');
      },...rows.map(({c,box})=>check(c.path,box,c.before+' → '+c.after))));
    });
  }
  function historyRows(day){
    const f=plan().features;
    return [...(f.timeline?[row('activity','Activity timeline','See this day in order',()=>timeline(day))]:[]),
      ...(f.digest?[row('clock','Weekly digest','7 days ending '+dayLabel(day),()=>digest(day))]:[])];
  }
  return {home,hub,activeSession,endSession,historyRows,assignActivity,simulate,plan,digestNotice};
}
