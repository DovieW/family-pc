const names = new Map(Object.entries({
  msedge:'Microsoft Edge', chrome:'Google Chrome', winword:'Word', mspaint:'Paint', explorer:'Windows desktop',
  code:'Visual Studio Code', excel:'Excel', powerpnt:'PowerPoint', zoom:'Zoom', firefox:'Firefox', notepad:'Notepad',
  '':'Unattributed'
}));
export const appName = key => names.get(key) ?? key;
export const systemApps = new Set(['','explorer','familycompanion','familypc','shellexperiencehost','searchhost','startmenuexperiencehost','taskmgr','lockapp','logonui']);
export const dayLabel = date => new Date(date+'T12:00:00').toLocaleDateString('en-US',{weekday:'short',month:'short',day:'numeric'});
export function shiftDay(date, amount) {
  const d = new Date(date+'T12:00:00Z');
  d.setUTCDate(d.getUTCDate() + amount);
  return d.toISOString().slice(0,10);
}
