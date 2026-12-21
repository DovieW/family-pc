import {suggested} from './domain.js';

// The PC has already accounted for subdomains, today's time and exceptions.
// Only a matching HTTP(S) page can be replaced. Keep the original navigation
// in the tab's own Back history. Never copy a path or query to the limit page.
export function limitedHost(tab,budget) {
  if((!budget?.stopped?.length && !budget?.onlyAllowed) || !Number.isInteger(tab?.id) || tab.id<0 ||
      tab.incognito || tab.discarded || tab.pendingUrl) return '';
  const host=suggested(tab.url);
  for(let part=host;part.includes('.');part=part.slice(part.indexOf('.')+1)) {
    if(budget.allowed.includes(part) && tab.url.startsWith('https:')) return '';
    if(budget.stopped.includes(part))return host;
  }
  return budget.onlyAllowed ? host : '';
}

export function budgetMonitor() {
  // A navigation can be refused (for example, a leave-page confirmation).
  // Remember only tab IDs / matching hosts while a cutoff is outstanding.
  let attempts=new Map();
  return async function enforce(budget,tabs,limitPage,now=Date.now()) {
    const previous=attempts;
    attempts=new Map();
    if(!budget?.stopped?.length && !budget?.onlyAllowed) return true;
    let ok=true;
    let open;
    try {open=await tabs.query({});} catch {return false;}
    for (const tab of open) {
      const host=limitedHost(tab,budget);
      if(!host)continue;
      try {
        // Skip closed tabs and recheck the committed address just before
        // navigating. Never steal focus or replace a newer navigation.
        const current=await tabs.get(tab.id);
        if(current.url!==tab.url || limitedHost(current,budget)!==host) continue;
        const prior=previous.get(tab.id);
        const since=prior?.host===host?prior.since:now;
        attempts.set(tab.id,{host,since});
        if(now-since>=10000)ok=false;
        await tabs.update(tab.id,{url:limitPage+'#'+encodeURIComponent(host)});
      } catch {
        // A tab closed or navigated by the user is no longer a failure.
        const remaining=await tabs.get(tab.id).catch(()=>null);
        if(limitedHost(remaining,budget)===host)ok=false;
      }
    }
    return ok;
  };
}
