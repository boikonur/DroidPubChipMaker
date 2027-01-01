
'use strict';
const $=id=>document.getElementById(id);
const names=['General','Droid Depot','Resistance','Reaction 4','Alert','Dok-Ondar’s','First Order','Activation','Reserved 9','Empty 10','Blaster','Thrusters'];
const visible=[0,1,2,3,4,5,6,7,10,11];
const labels=['Sleep','Activation','Remote','Beacon','Blaster','Thrusters'];
const paths=["M20 15a9 9 0 0 1-11-11 9 9 0 1 0 11 11Z","M12 2v10M7 5a9 9 0 1 0 10 0","M7 6h10q3 0 4 5l1 6q0 4-3 3l-4-4H9l-4 4q-3 1-3-3l1-6q1-5 4-5z M6 11h4m-2-2v4m7-1h.1m2.8-2.2h.1","M20 10c0 5-8 12-8 12S4 15 4 10a8 8 0 1 1 16 0ZM9 10a3 3 0 1 0 6 0 3 3 0 1 0-6 0","M20 12a8 8 0 1 1-16 0 8 8 0 1 1 16 0M2 12h5m10 0h5M12 2v5m0 10v5m0-5h.01","M13 2 4 14h7l-1 8 10-13h-8Z"];
const icons=paths.map(d=>'<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="'+d+'"/></svg>');
const esc=s=>String(s).replace(/[&<>"']/g,c=>'&#'+c.charCodeAt(0)+';');
const format=t=>Math.max(0,t||0).toFixed(1)+'s';
const copy=b=>b.map(r=>r.slice());
function layout(counts,start){let n=start;return [...counts.map(count=>Array.from({length:count},()=>n++)),[],[],[47,48],[49,50]]}
const presets={BB:layout([5,3,3,1,1,5,5,1],0),R:layout([4,4,3,1,1,4,5,1],24)};
const sounds=originals.slice(),past=[],future=[];
let profile='BB',target='BB',banks=copy(presets.BB),bank=7,eventId=1,focusSlot=0,selected=23,playing=-1,choice='',importTarget='',dragId=null;
const player=new Audio();player.preload='metadata';
function notifyUser(s){$('notice').textContent=s}
function sleepIndex(){return profile==='BB'?2:1}
function activeSlot(i,j){return (i===6&&j===sleepIndex())?'Sleep':i===7?'Activation':''}
function fixed(e){return e===0?[6,sleepIndex()]:e===1?[7,0]:null}
function slotTarget(i,j){return 's/'+i+'/'+j}
function point(t){const [_,i,j]=t.split('/');return [+i,+j]}
function snapshot(){return {banks:copy(banks),bank,eventId,focusSlot,profile}}
function saveState(){markChanged();past.push(snapshot());future.length=0}
function updateHistoryButtons(){
 const external=!$('program').hidden&&!$('externalReview').hidden;
 $('undo').disabled=external||!past.length;
 $('redo').disabled=external||!future.length;
}
function restore(src,dst){
 if(!src.length)return;
 dst.push(snapshot());
 const p=src.pop();
 banks=p.banks;bank=p.bank;eventId=p.eventId;focusSlot=p.focusSlot;profile=p.profile;
 // The header is available on Flash chip too. Refresh its review with the restored banks.
 markChanged();pause();cue(banks[bank][Math.max(focusSlot,0)]);render();
 notifyUser(src===past?'Change undone.':'Change restored.');
}
function setTarget(v){
 if(!['BB','RC'].includes(v))return;
 if(v!==target){target=v;markChanged()}
 render();
 notifyUser((v==='BB'?'BB':'R / C')+' preview · Same chip, same sound assignments. Accessory playback depends on the hardware.')
}
function profileName(key){return key==='BB'?'BB-8':'R2'}
function profileEdited(){return banks.slice(0,8).some((g,i)=>g.join(',')!==presets[profile][i].join(','))}
function setProfile(v){
 if(!Object.hasOwn(presets,v)||v===profile)return;
 saveState();profile=v;
 for(let i=0;i<8;i++)banks[i]=presets[v][i].slice();
 selectEvent(0);
 cue(banks[0][0]);
 notifyUser(profileName(v)+' sounds assigned. Undo restores your previous assignments.')
}
function showSlot(){
 const slot=$('slots').querySelector('.active');if(slot){const box=$('slots');if(slot.offsetTop<box.scrollTop||slot.offsetTop+slot.offsetHeight>box.scrollTop+box.clientHeight)box.scrollTop=Math.max(0,slot.offsetTop-box.clientHeight/2+slot.offsetHeight/2)}
}
function selectEvent(e){
 eventId=e;let f=fixed(e);if(f)[bank,focusSlot]=f;else if(e>3){bank=e+6;focusSlot=0}else{if(bank>6)bank=0;focusSlot=0}
 pause();cue(banks[bank][Math.max(0,focusSlot)]);render();showSlot();
 notifyUser(e===0?'Sleep can also play as a First Order reaction.':e===1?'Activation uses one dedicated sound.':e>3?names[bank]+' · Choose either track to play or replace it.':'Simulated playback. The droid chooses the actual response.')
}
function openBank(i){if(!visible.includes(i))return;bank=i;eventId=i===7?1:i>=10?i-6:3;focusSlot=0;pause();cue(banks[i][0]);render();$('slots').scrollTop=0;notifyUser(names[i]+' selected.')}
function assign(t,id){
 if(!sounds[id])return;
 if(t==='library'){notifyUser('Sound ready in My sounds.');return}
 if(t==='add')t='a/'+bank;
 let [i,j]=point(t),adding=t.startsWith('a/');
 if(!visible.includes(i)||(adding&&i>=7))return;
 if(adding&&banks[i].length>=99){notifyUser('This bank already has 99 sounds. Replace a slot or remove the last sound.');return}
 if(adding)j=banks[i].length;
 else if(!Number.isInteger(j)||j<0||j>=banks[i].length)return;
 if(banks[i][j]===id){notifyUser('This sound is already in that slot.');return}
 saveState();banks[i][j]=id;bank=i;focusSlot=j;
 eventId=i===7?1:i===6&&j===sleepIndex()?0:i>=10?i-6:eventId===2?2:3;
 pause();cue(id);render();
 notifyUser((activeSlot(i,j)||names[i]+(i>=10?' '+(j+1):''))+' now uses '+sounds[id].name+'.'+(eventId===0?' First Order reactions can play it too.':''));
 showSlot()
}
function playButton(id){let live=playing===id;return '<button class="play '+(live?'live':'')+'" data-play="'+id+'" aria-label="'+(live?'Pause ':'Play ')+esc(sounds[id].name)+'">'+(live?'Ⅱ':'▶')+'</button>'}
function wave(clip){return '<div class="wave" aria-hidden="true">'+clip.peaks.map(p=>'<i style="height:'+p+'%"></i>').join('')+'</div>'}
function list(targetList,query,pick){
 let html='',ids=originals.map((_,i)=>i);
 const filter=pick?'all':$('sourceFilter').value;
 // Show the active profile first without hiding recordings or changing the user's filter.
 if(!pick&&filter==='all')ids.sort((a,b)=>Number(sounds[b].group===profile)-Number(sounds[a].group===profile));
 if(sounds.length>originals.length)ids=sounds.slice(originals.length).map((_,i)=>sounds.length-1-i).concat(ids);
 for(const id of ids){const s=sounds[id];if(!s.name.toLowerCase().includes(query.trim().toLowerCase()))continue;
 if(filter&&filter!=='all'&&filter!=='unused'&&(s.group||'custom')!==filter)continue;
 let count=banks.flat().filter(x=>x===id).length;
 if(filter==='unused'&&count)continue;
 html+='<div class="sound" draggable="'+(!pick)+'" data-clip="'+id+'">'+playButton(id)+'<div class="flex"><span class="name" title="'+esc(s.name)+'">'+esc(s.name)+'</span><small>'+format(s.dur)+' · '+(count?count+' use'+(count===1?'':'s'):'Unused')+'</small></div>'+(!pick&&$('workspace').classList.contains('soundsStep')?wave(s):'')+(pick?'<button class="choose" data-choose="'+id+'">Use</button>':$('workspace').classList.contains('eventsStep')&&focusSlot>=0?'<button class="replace" data-use-clip="'+id+'" title="Assign to '+esc(activeSlot(bank,focusSlot)||names[bank]+' slot '+(focusSlot+1))+'">Use</button>':id>=originals.length?'<span class="pin">Custom</span>':'')+'</div>'}
 $(targetList).innerHTML=html||'<div class="empty">No matching sounds.</div>';
}
function options(indices){return indices.map(i=>'<option value="'+i+'" '+(i===bank?'selected':'')+'>'+names[i]+' ('+banks[i].length+')</option>').join('')}
function render(){
 if($('soundProfile').value!==profile)$('library').scrollTop=0;
 $('soundProfile').value=profile;
 $('profileState').textContent=[demoPack?'Test tones':'',profileEdited()?'Customized':''].filter(Boolean).join(' · ');
 $('libraryCount').textContent=sounds.length+' clips';updateHistoryButtons();

 for(const key of ['BB','RC']){$('model'+key).classList.toggle('active',key===target);$('model'+key).setAttribute('aria-pressed',String(key===target))}
 $('targetLabel').textContent=(target==='RC'?'R / C':'BB')+' preview';
 list('library',$('search').value,false);
 $('bank').innerHTML=options(visible);
 if($('workspace').classList.contains('eventsStep')){
   $('libraryHelp').textContent=focusSlot>=0?'Use replaces '+(activeSlot(bank,focusSlot)||names[bank]+' slot '+(focusSlot+1))+'.':'Drop a sound on a slot or click Replace.';
 }
 $('bankNote').textContent=bank===6?'Sleep shares slot '+(sleepIndex()+1)+' in this bank.':bank===7?'Activation uses one sound.':bank>=10?'Accessory bank '+(bank+1)+' · Drop a sound onto either track.':bank===3||bank===4?'Beacon location unconfirmed.':'Used for remote and beacon reactions.';
 $('slots').innerHTML=banks[bank].map((id,j)=>{
 let tag=activeSlot(bank,j),t=slotTarget(bank,j),s=sounds[id];
 return '<div class="slot '+(j===focusSlot?'active':'')+'" data-drop="'+t+'">'+playButton(id)+'<div class="flex"><div class="row"><span class="name" title="'+esc(s.name)+'">'+esc(s.name)+'</span>'+(tag?'<span class="pin">'+tag+'</span>':'')+'</div>'+wave(s)+'</div><span class="time">'+format(s.dur)+'</span><button class="replace" aria-label="Replace '+esc(s.name)+'" data-pick="'+t+'">Replace</button></div>'}).join('');
 $('append').hidden=bank>=7;$('removeSlot').hidden=bank>=7||banks[bank].length<=(bank===6?sleepIndex()+1:1);
 $('accessory').hidden=bank<10;
 if(bank>=10){
 const selectedTrack=Math.max(focusSlot,0),s=sounds[banks[bank][selectedTrack]];
 $('accTitle').textContent=names[bank]+' · Track '+(selectedTrack+1);
 $('accMeta').textContent=s.event||'Audio only · No embedded lighting events';
 $('accDesc').textContent=target==='BB'?'Available in the shared chip. BB preview plays the audio only.':'Accessory reactions require compatible hardware. This preview plays the audio only.';
 }
 const hints=[sounds[banks[6][sleepIndex()]].name,sounds[banks[7][0]].name,'7 banks',bank>6?'By location':names[bank],'2 tracks','2 tracks'];
 $('events').innerHTML=labels.map((v,e)=>'<button data-event="'+e+'" '+(e<2?'data-drop="'+slotTarget(...fixed(e))+'"':'')+' class="event '+(eventId===e?'active':'')+'" aria-pressed="'+(e===eventId)+'"><span class="eicon" aria-hidden="true">'+icons[e]+'</span><span class="flex"><span class="name">'+v+'</span><span class="label">'+esc(hints[e])+'</span></span></button>').join('');
 const desc=['This sound may also play during First Order reactions. Drop a file on Sleep to replace it.','One sound for initial activation. Drop a file on Activation to replace it.','Try a random clip from the seven reaction banks. Playback on the droid may differ.','Pick a location to try a sound from its bank. Reaction 4 and Alert have unconfirmed locations.'];
 const f=fixed(eventId);
 if(eventId>=4){
 $('detail').innerHTML='<h3>'+labels[eventId]+'</h3><p>Preview a track or use Replace in Sound banks to assign a different recording.</p>'+banks[bank].map((id,j)=>'<button data-accessory="'+j+'" data-drop="'+slotTarget(bank,j)+'" class="'+(focusSlot===j?'primary':'')+'">▶ Play track '+(j+1)+' · '+format(sounds[id].dur)+'</button>').join('');
 }else{
 $('detail').innerHTML='<h3>'+labels[eventId]+'</h3><p>'+desc[eventId]+'</p>'+(eventId===3?'<select id="location" aria-label="Beacon bank">'+options(visible.slice(0,7))+'</select>':'')+'<button id="preview" class="primary">▶ '+['Play sleep sound','Play activation','Try a response','Try this location'][eventId]+'</button>'+(f?'<button data-pick="'+slotTarget(...f)+'">Choose sound</button>':'');
 if($('location'))$('location').onchange=e=>openBank(+e.target.value);
 $('preview').onclick=()=>{if(f)play(banks[f[0]][f[1]],true);else sample(eventId===2?Math.floor(Math.random()*7):bank)};
 }
}
function sample(i,j=Math.floor(Math.random()*banks[i].length)){bank=i;focusSlot=j;const id=banks[i][focusSlot];render();showSlot();play(id,true);notifyUser('Preview · '+names[i]+' / '+sounds[id].name+ (activeSlot(i,focusSlot)?' · '+activeSlot(i,focusSlot):''))}

function controls(){document.querySelectorAll('[data-play]').forEach(el=>{let id=+el.dataset.play;if(!sounds[id])return;const live=id===playing;el.textContent=live?'Ⅱ':'▶';el.classList.toggle('live',live);el.setAttribute('aria-label',(live?'Pause ':'Play ')+sounds[id].name)});$('toggle').textContent=playing<0?'▶':'Ⅱ';$('toggle').setAttribute('aria-label',playing<0?'Play selected sound':'Pause sound')}
function progress(){const d=sounds[selected].dur;const t=player.currentTime||0;$('clock').textContent=format(t)+' / '+format(d);$('seek').value=Math.min(1000,Math.round(t*1000/d))}
function pause(){player.pause();playing=-1;controls()}
function cue(id){selected=id;player.src=sounds[id].url;$('now').textContent=sounds[id].name;$('source').textContent=sounds[id].source||'Custom recording';progress()}
function play(id,restart=false){if(playing===id&&!restart){pause();return}
 if(id!==selected||restart){pause();cue(id)}
 playing=id;controls();player.play().catch(e=>{if(e.name!=='AbortError'&&selected===id){pause();notifyUser('Playback unavailable. Check the recording or choose another audio output.')}})}
player.onended=()=>{playing=-1;controls();player.currentTime=0;progress()};player.ontimeupdate=progress;
$('seek').oninput=e=>{if(player.readyState>0)player.currentTime=sounds[selected].dur*e.target.value/1000};
$('toggle').onclick=()=>play(selected);
$('bank').onchange=e=>openBank(+e.target.value);
$('sample').onclick=()=>{eventId=bank===7?1:bank>=10?bank-6:3;sample(bank)};
$('search').oninput=e=>list('library',e.target.value,false);
$('filter').oninput=e=>list('choices',e.target.value,true);
$('undo').onclick=()=>restore(past,future);$('redo').onclick=()=>restore(future,past);
function picker(t){choice=t==='add'?'a/'+bank:t;const [i,j]=point(choice);$('pickTitle').textContent=(choice.startsWith('a/')?'Add to ':'Replace ')+(activeSlot(i,j)||names[i]);$('filter').value='';list('choices','',true);$('picker').showModal();$('filter').focus()}
$('close').onclick=()=>$('picker').close();
document.addEventListener('click',e=>{
 const b=e.target.closest('button');
 if(!b){
   const slot=e.target.closest('.slot');
   if(slot){
     const [i,j]=point(slot.dataset.drop);focusSlot=j;
     if(eventId===0&&j!==sleepIndex())eventId=3;
     pause();cue(banks[i][j]);render();showSlot();notifyUser('Choose Use in My sounds to replace the highlighted slot.');
   }
   return;
 }
 const d=b.dataset;
 if(d.useClip!==undefined){assign(slotTarget(bank,focusSlot),+d.useClip);return}
 if(d.play!==undefined){const owner=b.closest('.slot');if(owner){const [i,j]=point(owner.dataset.drop);focusSlot=j;if(eventId===0&&j!==sleepIndex())eventId=3;render()}play(+d.play)}
 if(d.accessory!==undefined)sample(bank,+d.accessory);
 if(d.event!==undefined)selectEvent(+d.event);
 if(d.pick)picker(d.pick);
 if(d.choose!==undefined){$('picker').close();assign(choice,+d.choose)}
});
$('append').onclick=()=>picker('add');
function browse(t){importNative(t)}
$('add').onclick=$('dropbox').onclick=()=>browse('library');
$('newOne').onclick=()=>{$('picker').close();browse(choice)};
$('files').onchange=e=>importFiles([...e.target.files],importTarget);
function peaks(a){const out=[];for(let i=0;i<50;i++){let p=0;for(let j=Math.floor(i*a.length/50);j<Math.floor((i+1)*a.length/50);j++)p=Math.max(p,Math.abs(a[j]));out.push(p)}const m=Math.max(...out,.001);return out.map(p=>Math.max(6,Math.round(96*p/m)))}
document.addEventListener('dragstart',e=>{let row=e.target.closest('[data-clip]');if(!row)return;dragId=+row.dataset.clip;e.dataTransfer.setData('text/plain',String(dragId));e.dataTransfer.effectAllowed='copy'});
function clearDrop(){document.querySelectorAll('.over').forEach(n=>n.classList.remove('over'))}
document.addEventListener('dragover',e=>{e.preventDefault();let dest=e.target.closest('[data-drop]');clearDrop();if(dest)dest.classList.add('over')});
document.addEventListener('dragleave',e=>{if(!e.relatedTarget)clearDrop()});
document.addEventListener('dragend',()=>{dragId=null;clearDrop()});
document.addEventListener('drop',e=>{e.preventDefault();clearDrop();const d=e.target.closest('[data-drop]');let target=d?d.dataset.drop:'library';if(e.dataTransfer.files.length)importFiles([...e.dataTransfer.files],target);else if(d&&dragId!==null)assign(target,dragId);dragId=null});
$('modelBB').onclick=()=>setTarget('BB');$('modelRC').onclick=()=>setTarget('RC');
$('soundProfile').onchange=e=>{
 const next=e.target.value;
 e.target.value=profile;
 if(next===profile)return;
 if(!profileEdited()){setProfile(next);return}
 pause();
 $('applyProfile').textContent='Switch to '+profileName(next);
 $('applyProfile').onclick=()=>{$('switchProfile').close();setProfile(next)};
 $('switchProfile').showModal();
};
$('sourceFilter').onchange=()=>{list('library',$('search').value,false);$('library').scrollTop=0};render();cue(0);notifyUser('Play a sound to preview it. Select Assign events when you are ready.');
