import {appName,shiftDay,systemApps} from './activity.js';

const labels={session:'Session control',time:'Extra time',usb:'USB drive',site:'Website',app:'Program',hours:'Outside hours',internet:'Internet',
  chromeRecovery:'Chrome recovery',companionRecovery:'Dashboard recovery',install:'Installation',computer:'PC health',product:'Installed software'};
const eventName=value=>value==='cutoff'?'Requested at cutoff':value[0].toUpperCase()+value.slice(1);

export function reports(ui) {
  const {el,button,info,sub,modal,row,request,field,usedTime,dateTime,error,appLimit}=ui;
  function event(entry) {
    const action=el('span','stateTag',eventName(entry.event));
    action.dataset.state=entry.event;
    const body=el('article','recordLine',el('div','spread',action,sub(dateTime(entry.at))),
      el('h3','',(labels[entry.kind]||entry.kind)+(entry.target?' · '+entry.target:'')));
    if(entry.event==='blocked'&&ui.family.plan().features.reasons)
      body.append(button('text',()=>ui.family.simulate(null,null,null,{[entry.kind]:entry.target}),'Check current rule'));
    if(entry.note)body.append(el('p','reply',entry.note));
    return body;
  }
  function visit(item) {
    const detail=el('article','recordLine',el('div','spread',el('strong','hostName',item.host),
      sub(item.blocked?'Blocked':item.seconds?usedTime(item.seconds):'Visited')));
    if(item.title)detail.append(el('h3','',item.title));
    if(item.url)detail.append(el('p','pageUrl',item.url));
    detail.append(el('div','spread',sub(dateTime(item.at)),button('text',()=>ui.site(item.host),'Site rules')));
    return detail;
  }

  function compare(result) {
    const a=result.current.total,b=result.previous.total;
    const detail=b===a?'Same as previous period':usedTime(Math.abs(a-b))+(a>b?' more':' less')+' than previous period';
    return el('div','reportSummary',el('span','',sub('Active time'),el('b','',usedTime(a))),
      el('span','',sub(detail),sub('Previous · '+usedTime(b))));
  }
  function charts(period,previous) {
    const rows=el('div','stack');
    const hours=el('div','hourPlot');
    const max=Math.max(1,...period.hours);
    period.hours.forEach((count,h)=>{
      const bar=el('i');
      bar.style.height=Math.max(4,100*count/max)+'%';
      bar.setAttribute('title',h+':00 · '+usedTime(count));
      bar.setAttribute('aria-label',bar.title);
      hours.append(bar);
    });
    rows.append(el('h3','','Time by hour'),hours,el('div','spread',sub('Midnight'),sub('Noon'),sub('11 pm')));
    for(const [key,title] of [['apps','Apps'],['websites','Websites']]) {
      rows.append(el('h3','',title));
      const earlier=new Map(previous[key].map(i=>[i.app,i.seconds]));
      for(const item of period[key]) {
        const site=key==='websites';
        rows.append(row(site?'web':'apps',site?item.app:appName(item.app),
          usedTime(item.seconds)+' · Previous '+usedTime(earlier.get(item.app)||0),
          site?()=>ui.site(item.app):systemApps.has(item.app)?null:()=>appLimit(item.app)));
      }
      if(!period[key].length)rows.append(info('No '+title.toLowerCase()+' measured in this range.'));
    }
    return rows;
  }
  function explore(person,initial='summary',date=null) {
    const today=person.days.at(-1).date;
    const first=date??(['requests','programs'].includes(initial)?'':shiftDay(today,-6));
    const form=el('form','reportForm');
    // WebKit can block submit on an empty optional date even when its
    // validity.valid is true. Validate the actual bounds in load instead.
    form.noValidate=true;
    const start=field('From','from','date',first,{max:today,required:false});
    const end=field('Through','to','date',date||today,{max:today,required:false});
    const type=el('select');
    type.setAttribute('aria-label','Report');
    for(const [key,name] of [['summary','Time comparison'],['sites','Visited pages'],['requests','Requests & replies'],['events','All events'],['programs','Program changes']])
      type.append(new Option(name,key));
    type.value=initial;
    const search=Object.assign(el('input'),{type:'search',maxLength:128,placeholder:'Search titles, URLs or domains',autocomplete:'off'});
    search.setAttribute('aria-label','Search history');
    const results=el('section','reportResults');
    const range=info('');
    range.setAttribute('aria-live','polite');
    const recent=el('div','shortcuts');
    for(const days of [1,7,30,90])recent.append(button('',()=>{
      form.elements.from.value=shiftDay(today,1-days);
      form.elements.to.value=today;
      load();
    },days===1?'Today':days+' days'));
    const all=button('',()=>{form.elements.from.value='';form.elements.to.value='';load();},'All time');
    recent.append(all);
    form.append(type,el('div','rangeFields',start,end),recent,range,search,el('button','primary','Show report'));
    let sequence=0;
    async function load(before=null) {
      const id=++sequence;
      const kind=type.value;
      const events=['requests','events','programs'].includes(kind);
      const from=form.elements.from.value,to=form.elements.to.value;
      search.hidden=kind==='summary';
      search.placeholder=kind==='programs'?'Find a program, publisher or version':events?'Find a program, site or decision':'Search titles, URLs or domains';
      all.hidden=!events;
      range.hidden=true;
      if([form.elements.from,form.elements.to].some(input=>input.validity.badInput ||
          input.value && (!input.validity.valid || input.value>today))) {
        results.replaceChildren(info('Choose valid dates through today.'));
        return;
      }
      if(from && to && from>to) {
        results.replaceChildren(info('Choose a start date on or before the end date.'));
        return;
      }
      if(!events && (!from||!to)) {
        form.elements.from.value=shiftDay(today,-6);
        form.elements.to.value=today;
        return load();
      }
      if(events && (!from || !to)) {
        range.hidden=false;
        range.textContent=from?'From '+from+' onward':to?'All history through '+to:'All saved history';
      }
      const controls=results.querySelector('.pageMore');
      if(!before)results.replaceChildren(info('Loading history…'));
      if(controls)controls.disabled=true;
      try {
        const term=search.value.trim();
        const query=new URLSearchParams();
        if(from)query.set('from',from);
        if(to)query.set('to',to);
        if(before)query.set('before',before);
        if(term)query.set('search',term);
        if(kind==='requests')query.set('requests','true');
        if(kind==='programs')query.set('programs','true');
        const res=events?await request('events/'+person.id+'?'+query):
          await request('report/'+person.id,{from,to,before,search:kind==='sites'?term:null});
        if(!res || id!==sequence || !results.isConnected)return;
        if(!before)results.replaceChildren();
        controls?.remove();
        if(kind==='summary') {
          results.append(compare(res),charts(res.current,res.previous));
          return;
        }
        const items=events?res.items:res.visits;
        if(!items.length && !before)results.append(info('No matching '+(events?'events':'visits')+'.'));
        for(const item of items)results.append(events?event(item):visit(item));
        if(res.before)results.append(button('secondary pageMore',()=>load(res.before),'Load older entries'));
      } catch(e) {
        if(id===sequence && results.isConnected) {
          if(!before)results.replaceChildren();
          results.append(info(e.message));
          if(controls)controls.disabled=false;
        }
      }
    }
    type.onchange=()=>{search.value='';load();};
    form.onsubmit=e=>{e.preventDefault();load();};
    modal('History · '+person.name,form,results);
    load();
  }
  function day(person,date,activity,events) {
    const items=[el('section','card rows',row('activity','Compare dates & search',
      'Time by app, websites, requests and events',()=>explore(person)))];
    if(!activity || !events)return items;
    const sites=el('section','card rows');
    for(const site of activity.current.websites.slice(0,5))
      sites.append(row('web',site.app,usedTime(site.seconds),()=>ui.site(site.app)));
    if(activity.visits.length||activity.current.websites.length || person.options.webHistory) {
      items.push(el('div','spread',el('h2','','Websites'),button('secondary',()=>explore(person,'sites',date),'View visits')));
      if(!sites.childElementCount)sites.append(info('No website time recorded.'));
      items.push(sites);
      if(activity.visits.length)items.push(el('section','card',...activity.visits.slice(0,3).map(visit)));
    }
    items.push(el('div','spread',el('h2','','Requests & events'),button('secondary',()=>explore(person,'events',date),'See all')));
    items.push(el('section','card',...(events.items.length?events.items.slice(0,5).map(event):[info('Nothing recorded on this date.')])));
    return items;
  }
  async function healthLog() {
    const body=el('section','reportResults');
    modal('PC health history',body);
    async function load(before=null) {
      try {
        const page=await request('health-events'+(before?'?before='+before:''));
        if(!page || !body.isConnected)return;
        body.querySelector('button')?.remove();
        body.append(...page.items.map(event));
        if(page.before)body.append(button('secondary',()=>load(page.before),'Load earlier checks'));
        if(!body.childElementCount)body.append(info('No changes in health status recorded.'));
      } catch(e){error(e);}
    }
    await load();
  }
  async function programNotice(id) {
    const body=el('section','reportResults',info('Looking up the program change…'));
    modal('Program change',body);
    try {
      const item=await request('program-notice/'+id);
      if(!item || !body.isConnected)return;
      const person=item.child?ui.data().children.find(c=>c.id===item.child):ui.child();
      if(!person)throw Error('This profile is no longer available.');
      body.replaceChildren(sub(item.child?person.name+' · Windows profile':'Shared computer'),event(item),
        button('secondary',()=>{ui.choose(person);explore(person,'programs');},'Program changes · '+person.name));
    } catch(e) {
      if(body.isConnected)body.replaceChildren(info(e.message));
    }
  }
  return {explore,day,healthLog,programNotice};
}
