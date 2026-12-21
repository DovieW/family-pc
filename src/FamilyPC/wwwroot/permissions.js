import {appName, systemApps, dayLabel} from './activity.js';

const weekdays = ['Monday','Tuesday','Wednesday','Thursday','Friday','Saturday','Sunday'];
const kindName = {hours:'Outside hours',site:'Website',app:'App limit',internet:'Internet',usb:'USB drive',
  companionRecovery:'Dashboard recovery',chromeRecovery:'Chrome recovery',time:'Extra time',install:'Installation'};

export function permissions(ui) {
  const {el,button,row,info,sub,modal,confirm,request,update,error,dateTime,usedTime,duration,field,appLimit}=ui;
  const submit = label=>el('button','primary',label);
  const stack = (...items)=>el('div','stack',...items);
  const card = (...items)=>el('section','card rows',...items);
  const what = w=>({time:w.status==='pending'?'15 more minutes today':'15 more minutes',usb:'Use storage for 15 minutes',app:'Use '+appName(w.target),
    profile:'Switch to '+(w.label||w.target),together:'Together with '+(w.label||w.target),
    category:'Extra time for '+(w.label||w.target),
    site:'Approve '+w.target,internet:'Internet for '+appName(w.target),install:'Install '+w.target})[w.kind] || w.kind;
  function durationFields(kind) {
    const pick=el('select');
    pick.setAttribute('aria-label','Allow for');
    const recovery=kind.endsWith('Recovery');
    const custom=field('Custom minutes','minutes','number','45',{min:1,max:recovery?60:1440,inputMode:'numeric'});
    const options=[['15','15 minutes'],['30','30 minutes'],['60','1 hour']];
    if(kind!=='time') {
      options.push(['custom','Custom minutes']);
      if(!recovery&&!['category','together'].includes(kind))options.push(['today','Until midnight']);
      if(['site','app','internet','usb'].includes(kind))options.push(['permanent',kind==='site'?'Add to approved sites':'Always allow']);
    }
    for(const [value,label] of options)pick.append(new Option(label,value));
    pick.value=['time','usb'].includes(kind)?'15':'30';
    const minutes=custom.querySelector('input');
    const scope=info('This edits Everyday. An explicit profile rule still applies. Use a timer for a temporary exception.');
    pick.onchange=()=>{
      minutes.disabled=custom.hidden=pick.value!=='custom';
      scope.hidden=pick.value!=='permanent';
    };
    pick.onchange();
    const nodes=[el('label','','Allow for',pick),custom,scope];
    if(kind==='site')nodes.push(info('Choose a timer to give extra website time. Approved sites still have daily limits.'));
    return {nodes,read:()=>
      ['today','permanent'].includes(pick.value)?{duration:pick.value}:
      {duration:'minutes',minutes:Number(pick.value==='custom'?minutes.value:pick.value)}};
  }
  function answer(person,wish,yes) {
    const form=el('form','choice');
    const extra=durationFields(wish.kind);
    form.append(info(what(wish)));
    if(wish.explanation)form.append(info(wish.explanation));
    const cost=el('select');
    cost.append(new Option('Joint allowance','joint'),new Option('Each child’s personal time','personal'));
    if(yes&&wish.kind==='together')form.append(el('label','','Charge to',cost));
    if(yes && wish.kind!=='install')form.append(...extra.nodes);
    if(yes && wish.kind==='install')form.append(info('An adult still needs to review and run the installer on the PC.'));
    if(yes && wish.kind==='category')form.append(info('Only this activity gains time today. Other limits still apply.'));
    if(yes && wish.kind==='together')form.append(info('Everyone’s restrictions apply. The group session ends when the PC locks or time runs out.'));
    if(yes && wish.kind==='profile')form.append(info('The schedule resumes automatically when this temporary profile ends.'));
    if(yes && wish.kind==='internet')form.append(info('Only locally reviewed executables can use this permission.'));
    if(yes && wish.kind==='app')form.append(info('This lifts the program limit. Internet access is separate.'));
    const note=field('Reply to '+person.name+' (optional)','note','text','',{maxLength:200,required:false,placeholder:'A short message'});
    form.append(note,submit(yes?'Approve request':'Decline request'));
    form.onsubmit=e=>{
      e.preventDefault();
      update({action:yes?'approve':'decline',requestId:wish.id,personal:cost.value==='personal',note:form.elements.note.value.trim()||null,
        ...(yes && wish.kind!=='install'?extra.read():{})},yes?'Request approved':'Request declined',person.id);
    };
    modal((yes?'Approve':'Decline')+' for '+person.name+'?',form);
  }
  function requestList(wishes,person=ui.child(),family=false) {
    const section=el('section','card',el('div','spread',el('h2','',family?person.name:'Requests'),sub(wishes.length+' pending')));
    for(const wish of wishes) {
      const detail=dateTime(wish.updated)+(wish.reminders?' · Nudged '+wish.reminders+'×':'');
      const item=el('div','wish',el('h3','',what(wish)),sub(detail));
      if(wish.explanation)item.append(info(wish.explanation));
      if(wish.status==='pending') item.append(el('div','actions',
        button('primary',()=>answer(person,wish,true),'Approve'),button('secondary',()=>answer(person,wish,false),'Decline')));
      else item.append(info(wish.status+(wish.actor?' · '+wish.actor:'')),sub(wish.note||''));
      section.append(item);
    }
    return section;
  }
  function inbox() {
    const groups=ui.data().children.map(person=>({person,wishes:person.requests.filter(w=>w.status==='pending')}))
      .sort((a,b)=>(b.wishes[0]?.updated||'').localeCompare(a.wishes[0]?.updated||''));
    const total=groups.reduce((n,g)=>n+g.wishes.length,0);
    const recent=groups.flatMap(g=>g.person.requests.filter(w=>w.status!=='pending').map(w=>({...w,person:g.person})))
      .sort((a,b)=>b.updated.localeCompare(a.updated)).slice(0,8);
    const nodes=[el('div','spread',el('h1','','Family inbox'),el('span','countChip',total+' pending')),
      info('Approve a request, choose how long it lasts and leave a reply.')];
    for(const {person,wishes} of groups)if(wishes.length)nodes.push(requestList(wishes,person,true));
    if(!total)nodes.push(el('section','card emptyPanel',ui.icon('inbox'),el('h2','','All caught up'),info('New requests and reminders will appear here.')));
    if(recent.length)nodes.push(el('h2','','Recent replies'),card(...recent.map(w=>row('inbox',w.person.name+' · '+what(w),
      w.status+' · '+dateTime(w.updated)+(w.note?' · '+w.note:''),()=>ui.history(w.person)))));
    nodes.push(card(...groups.map(({person})=>row('activity',person.name+'’s request history','Includes reminders and parent replies',
      ()=>ui.archive(person)))));
    return nodes;
  }

  function grant(kind,target='') {
    const person=ui.child();
    const fields=durationFields(kind);
    const form=el('form','choice');
    const key=['site','app','internet'].includes(kind) ?
      field(kind==='site'?'Domain':'Program name','key','text',target,{autocapitalize:'none',spellcheck:false,
        placeholder:kind==='site'?'library.example':'chrome'}):null;
    if(key)form.append(key);
    if(kind==='hours')form.append(info('Daily time and manual pauses still apply.'));
    if(kind.endsWith('Recovery'))form.append(info('Use this while repairing reporting. Regular restrictions resume when the exception expires.'));
    form.append(...fields.nodes,submit('Save access'));
    form.onsubmit=e=>{
      e.preventDefault();
      const selection=fields.read();
      const name=key?form.elements.key.value.trim():target;
      let change={action:'grant',mode:kind,key:name,...selection};
      if(kind==='usb')change=selection.duration==='permanent'?{action:'usb',paused:false}:{action:'usb',...selection};
      else if(selection.duration==='permanent')change=kind==='site'?{action:'addSite',site:name}:
        kind==='app'?{action:'app',app:name}:{action:'internet',app:name,paused:false};
      update(change,'Access saved',person.id);
    };
    modal(kindName[kind]+' · '+person.name,form);
  }
  function grants(person) {
    const now=new Date(ui.data().local);
    const temporary=person.grants.slice();
    if(person.allowStorageUntil && new Date(person.allowStorageUntil)>now)temporary.push({kind:'usb',target:'',until:person.allowStorageUntil});
    const list=card();
    for(const {kind,target,until} of temporary) {
      const description=kindName[kind]+(target?' · '+target:'');
      const time=Math.ceil((new Date(until)-now)/60000);
      list.append(row('clock',description,duration(Math.max(0,time))+' left · '+dateTime(until),
        ()=>confirm('End access?',description+' will return to its saved rule.','End now',()=>
          update({action:'revoke',mode:kind,key:target},'Temporary access ended'))));
    }
    return {list,count:temporary.length};
  }
  function newGrant() {
    const c=ui.child(),o=c.options;
    const kinds=[['hours',o.hours],['site',o.websites],['app',o.appLimits && o.activity],['internet',o.internetControl],['usb',true],
      ['chromeRecovery',o.requireChrome && o.internetControl && o.websites],['companionRecovery',o.requireCompanion && o.activity && o.appLimits]];
    modal('Give access',stack(info('Saved rules return automatically at the end of a timed permission.'),
      ...kinds.filter(([,on])=>on).map(([kind])=>button('secondary',()=>grant(kind),kindName[kind]))));
  }

  function siteLimit(domain='') {
    const c=ui.child();
    const form=el('form','choice',field('Domain','site','text',domain,{autocapitalize:'none',spellcheck:false,placeholder:'video.example'}),
      field('Minutes per day','minutes','number',c.siteLimits[domain]??30,{min:1,max:1440,inputMode:'numeric'}),
      info('Time includes subdomains. Uses active Chrome website reports. An unavailable extension cannot measure time.'),
      submit('Save website limit'));
    if(c.siteLimits[domain]!=null)form.append(button('secondary',()=>update({action:'siteLimit',site:domain},'Website limit removed'),'Remove limit'));
    form.onsubmit=e=>{e.preventDefault();update({action:'siteLimit',site:form.elements.site.value.trim(),minutes:Number(form.elements.minutes.value)},'Website limit saved');};
    modal('Website time',form);
  }
  function program(name,reviewed=false) {
    const c=ui.child();
    const online=c.internetApps.includes(name);
    const items=[info(name+'.exe · '+(reviewed?'Locally reviewed':'Review its exact executable on the PC for Windows enforcement.'))];
    if(!systemApps.has(name)) {
      items.push(button('secondary',()=>appLimit(name),'App limit or block'));
      if(c.options.activity && c.options.appLimits)items.push(button('secondary',()=>grant('app',name),'Lift app limit temporarily'));
      if(c.options.internetControl || online)items.push(button('secondary',()=>confirm(online?'Remove internet access?':'Approve internet access?',
        'Windows applies this to reviewed paths for '+c.name+'.',online?'Remove access':'Allow internet',()=>
          update({action:'internet',app:name,paused:online},'Internet list saved')),online?'Remove from internet list':'Always allow internet'));
      if(c.options.internetControl && !online)items.push(button('secondary',()=>grant('internet',name),'Allow internet temporarily'));
    } else items.push(info('System and recovery programs are protected.'));
    modal(appName(name),stack(...items));
  }
  async function inventory() {
    const c=ui.child(),body=stack(info('Reading the latest inventory…'));
    modal('Programs · '+c.name,body);
    try {
      const result=await request('programs/'+c.id);
      if(!body.isConnected || !result)return;
      if(!result.enabled){body.replaceChildren(info('Program inventory is off in PC options.'));return;}
      const snapshot=result.inventory;
      const reviewed=new Set(snapshot?.reviewed||[]);
      const observed=new Map(result.observed.map(item=>[item.app,item]));
      const search=Object.assign(el('input'),{type:'search',placeholder:'Find a program or publisher'});
      search.setAttribute('aria-label','Search programs');
      const apps=el('div','stack');
      const names=[...new Set([...reviewed,...(snapshot?.missing||[]),...c.internetApps,...Object.keys(c.apps),...observed.keys()])].filter(Boolean);
      function show() {
        const q=search.value.trim().toLowerCase();
        const rows=names.filter(name=>(name+' '+appName(name)).toLowerCase().includes(q)).map(name=>{
          const seen=observed.get(name);
          const metadata=[reviewed.has(name)?'Reviewed':'Needs review',c.internetApps.includes(name)?'Internet listed':null,
            seen?usedTime(seen.seconds)+' · last '+dayLabel(seen.lastDay):null].filter(Boolean);
          return row('apps',appName(name),metadata.join(' · '),()=>program(name,reviewed.has(name)));
        });
        const products=(snapshot?.products||[]).filter(p=>[p.name,p.publisher,p.version,p.reviewedApp,p.architecture,p.source]
          .filter(Boolean).join(' ').toLowerCase().includes(q));
        const children=[el('h3','','Executable names · '+rows.length),...rows];
        if(products.length)children.push(el('h3','','Installed products · '+products.length),
          info('Linked programs match an executable reviewed in the Windows admin app.'),
          ...products.slice(0,100).map(p=>{
            const linked=reviewed.has(p.reviewedApp);
            return row('apps',p.name,[linked?p.reviewedApp+'.exe':null,p.publisher,p.version,p.source,p.architecture].filter(Boolean).join(' · '),
              linked?()=>program(p.reviewedApp,true):null);
          }));
        if(products.length>100)children.push(info('Showing 100 results. Search to narrow the list.'));
        if(!rows.length && !products.length)children.push(info('No matching programs.'));
        apps.replaceChildren(...children);
      }
      search.oninput=show;
      body.replaceChildren(info(snapshot?'Updated '+dateTime(snapshot.updated)+(snapshot.partial?' · Some Windows lists were unavailable.':''):'Waiting for the PC inventory. Recently used apps are still listed.'),
        button('secondary',()=>ui.programHistory(c),'Program changes'),search,apps);
      show();
    }catch(e){error(e);}
  }


  function describe(day) {
    return duration(day.minutes)+' · '+(day.windows.map(w=>w.start+'–'+w.end).join(', ')||'Closed');
  }
  function calendar() {
    const c=ui.child(), {week,dates}=c.schedule;
    const body=stack(info('Each date overrides the weekly schedule. Time resets at midnight on the PC.'),
      el('h3','',c.options.weekdays?'Weekly schedule':'Weekly schedule · off'));
    for(const day of weekdays) {
      const base=weekdays.indexOf(day)<5?c.school:c.weekend;
      body.append(row('clock',day,week[day]?describe(week[day]):'Default · '+base.start+'–'+base.end,()=>editDay(day)));
    }
    body.append(el('h3','',c.options.exceptions?'Special dates':'Special dates · off'),
      button('secondary',()=>editDay(null),'Add a date'));
    for(const [date,day] of Object.entries(dates).sort(([a],[b])=>a.localeCompare(b)))
      body.append(row('today',date,describe(day),()=>editDay(date)));
    modal('Weekly hours & dates',body);
  }
  function editDay(key) {
    const c=ui.child(),weekly=weekdays.includes(key);
    const override=weekly?c.schedule.week[key]:c.schedule.dates[key];
    const today=c.days.at(-1).date;
    const name=weekly?key:new Date((key||today)+'T12:00:00Z').toLocaleDateString('en-US',{timeZone:'UTC',weekday:'long'});
    const base=weekdays.indexOf(name)<5?c.school:c.weekend;
    const day=override || (!weekly && c.schedule.week[name]) || {minutes:base.minutes,windows:[{start:base.start,end:base.end}]};
    const form=el('form','choice');
    if(!key)form.append(field('Calendar date','date','date',today));
    const ranges=stack();
    const closed=info('Closed all day. Add an opening to allow computer time.');
    function add(w={start:'16:00',end:'18:00'}) {
      const start=field('From','start','time',w.start);
      const end=field('Until','end','time',w.end==='24:00'?'00:00':w.end);
      const line=el('div','windowRow',start,end,button('text',()=>{
        line.remove();closed.hidden=!!ranges.childElementCount;
      },ui.icon('close')));
      line.lastChild.setAttribute('aria-label','Remove opening');
      ranges.append(line);
      closed.hidden=true;
    }
    day.windows.forEach(add);
    form.append(field('Minutes for the day','minutes','number',day.minutes,{min:0,max:1440,inputMode:'numeric'}),
      el('h3','','Open hours'),ranges,closed,button('secondary',()=>add(),'Add an opening'),
      info('An end of 00:00 means midnight. For overnight access, split the hours between days.'),submit('Save day'));
    if(override)form.append(button('text',()=>update({action:'calendar',key,day:null},'Default restored'),'Restore default'));
    form.append(button('text',calendar,'Back to schedule'));
    form.onsubmit=e=>{
      e.preventDefault();
      const selected=key||form.elements.date.value;
      if(!key && c.schedule.dates[selected])return error(Error('That date already has a rule. Edit its existing entry.'));
      const windows=[...ranges.children].map(line=>{
        const [a,b]=line.querySelectorAll('input');
        return {start:a.value,end:b.value==='00:00'?'24:00':b.value};
      }).sort((a,b)=>a.start.localeCompare(b.start));
      update({action:'calendar',key:selected,day:{minutes:Number(form.elements.minutes.value),windows}},'Schedule saved');
    };
    modal(key||'Special date',form);
  }

  function accessRows() {
    const c=ui.child(),o=c.options,g=grants(c);
    const active=el('div','spread',el('h2','','Temporary access'),button('secondary',newGrant,ui.icon('plus'),'Give access'));
    const apps=card(row('apps','Programs on this PC',ui.data().computer.inventory?'Review installed and recently used programs':'Inventory off',inventory));
    for(const name of c.internetApps)
      apps.append(row('web',appName(name),'On the approved internet list',()=>program(name)));
    if(o.internetControl)apps.append(row('plus','Approve internet access','Choose a program and duration',()=>grant('internet')));
    const domains=card();
    for(const [name,n] of Object.entries(c.siteLimits))
      domains.append(row('web',name,duration(n)+' per day',()=>siteLimit(name)));
    if(!domains.childElementCount)domains.append(info('No daily website limits.'));
    return [active,...(g.count?[g.list]:[info('No temporary permissions right now.')]),
      el('h2','',o.internetControl?'Approved internet apps':'Internet controls · off'),apps,
      info('Adult-installed programs can run offline unless restricted. Internet changes require local review and network setup.'),
      el('div','spread',el('h2','',o.activity && o.siteLimits && o.webHistory && o.websites?'Website time':'Website time · off'),
        button('secondary',()=>siteLimit(),ui.icon('plus'),'Set limit')),domains];
  }
  function coverage(person=ui.child()) {
    const report={...person.reading?.coverage,session:person.session};
    const body=stack(info('Applied means Windows accepted the setting. Verified means the PC also observed a working signal.'));
    for(const [kind,name] of Object.entries({session:'Session control',companion:'Child dashboard',chrome:'Chrome reporting',launch:'Windows launch rules',
      internet:'Approved internet apps',websites:'Website filtering',storage:'Removable storage'})) {
      const item=report?.[kind];
      const label=el('span','stateTag',item?.state||'waiting');
      label.dataset.state=item?.state||'waiting';
      body.append(el('div','recordLine',el('div','spread',el('h3','',name),label),sub(item?.detail||'Waiting for a current PC report.')));
    }
    const options=person.options;
    if(options.internetControl && options.requireChrome && options.websites)
      body.append(button('secondary',()=>{ui.choose(person);grant('chromeRecovery');},'Temporary Chrome exception'));
    if(options.activity && options.appLimits && options.requireCompanion)
      body.append(button('secondary',()=>{ui.choose(person);grant('companionRecovery');},'Temporary dashboard exception'));
    modal(person.name+'’s protection',body);
  }
  return {answer,requestList,inbox,grant,grants,siteLimit,calendar,inventory,accessRows,coverage};
}
