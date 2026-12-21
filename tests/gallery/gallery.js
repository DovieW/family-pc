'use strict';
const $ = name=>document.getElementById(name);
if(location.protocol==='file:')document.querySelector('.download').hidden=true;
const all = [...document.querySelectorAll('.shot')];
const filters=[...document.querySelectorAll('[data-filter]')];
const detail=$('detail');
let selected='all',shown=all,index=0,active;
function filter() {
  const terms=$('find').value.toLowerCase().trim().split(/\s+/);
  for(const item of all) {
    const content=item.textContent.toLowerCase();
    item.hidden=!(selected==='all'||item.dataset.group===selected)||!terms.every(t=>content.includes(t));
  }
  shown=all.filter(a=>!a.hidden);
  for(const button of filters)button.setAttribute('aria-pressed',String(button.dataset.filter===selected));
  $('summary').textContent=shown.length?shown.length+(shown.length===1?' screen':' screens'):'No matches. Try a different word or interface.';
}
function openAt(place) {
  if(!shown.length)return;
  index=(place+shown.length)%shown.length;
  const item=shown[index];
  $('name').textContent=item.dataset.label;
  $('full').alt=item.dataset.label;
  $('full').src=$('open').href=item.href;
  $('position').textContent=(index+1)+' / '+shown.length;
  $('stage').classList.remove('zoom');
  $('stage').scrollTo(0,0);
  if(!detail.open)detail.showModal();
}
for(const button of filters)button.onclick=()=>{
  selected=button.dataset.filter;
  history.replaceState(null,'','#'+selected);
  filter();
};
for(const item of all)item.onclick=e=>{
  if(e.metaKey||e.ctrlKey||e.shiftKey||e.altKey||!detail.showModal)return;
  e.preventDefault();
  active=item;
  openAt(shown.indexOf(item));
};
$('find').oninput=filter;
$('close').onclick=()=>detail.close();
$('prev').onclick=()=>openAt(index-1);
$('next').onclick=()=>openAt(index+1);
$('full').onclick=()=>$('stage').classList.toggle('zoom');
// Native modal focus restoration may finish after a parent has already
// moved to the search field. Never steal focus from a new selection.
detail.onclose=()=>{
  if(document.activeElement===document.body)active?.focus({preventScroll:true});
};
detail.onkeydown=e=>{
  if(e.key==='ArrowRight')openAt(index+1);
  if(e.key==='ArrowLeft')openAt(index-1);
};
function section() {
  if(detail.open)detail.close();
  selected=filters.find(t=>'#'+t.dataset.filter===location.hash)?.dataset.filter||'all';
  filter();
}
window.addEventListener('hashchange',section);
section();
