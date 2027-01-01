'use strict';
// A single in-flight host request keeps project edits separate from program operations.
const host=window.chrome.webview;
const ops={portable:'Saving a portable copy',setup:'Opening setup check',new:'New project',saveAs:'Save a copy',flashProject:'Preparing project for flash',verifyProject:'Comparing your project with the chip',start:'Starting',open:'Open project',save:'Save project',import:'Import audio',build:'Build image',bin:'Inspect BIN',wav:'Export WAV',sp5:'Encode SP5',detect:'Detect chip',read:'Read chip',verify:'Verify chip',flash:'Flash and verify'};
let seq=0, pending=null, image=null, device='', fileName='New project', capabilities={};
ops.encoder='Selecting audio encoder';
function log(message){
  const area=$('log');
  area.textContent=(area.textContent+new Date().toLocaleTimeString()+'   '+message+'\n').slice(-6500);
  area.scrollTop=area.scrollHeight;
}
function status(s){notifyUser(s);log(s);if(step===3)feedback(resultMessage=s)}
function showProjectName(name,dirty=false){
  const label=$('projectName');
  label.textContent=fileName=name;
  label.title=name+(dirty?' (unsaved changes)':'');
  label.classList.toggle('dirty',dirty);
}
function markChanged(){
  host.postMessage({action:'dirty',serial:0});
  image=null;resultMessage='';feedback('');
  showProjectName(fileName,true);
  refreshBuild();
}
function project(){
  return {version:1,pack:packId,profile,target,banks:copy(banks),affiliation:+$('affiliation').value,
    accessories:$('effects').checked,custom:sounds.slice(originals.length).map(({name,wav,sp5,binding})=>({name,wav,sp5,binding}))};
}
let step=1, resultMessage='';
function feedback(text,warning=false){
  $('programStatus').textContent=text;
  $('programStatus').classList.toggle('error',warning);
}
function refreshBuild(){
  const fx=$('effects').checked;
  const tracks=banks.slice(0,fx?12:8).flat();
  $('buildSummary').textContent=image?'An external BIN will be used instead of the current project.':
    tracks.length+' tracks · '+format(tracks.reduce((t,id)=>t+sounds[id].dur,0))+' of audio · Shared across BB and R / C';
  $('identity').textContent=image?'External file':profileName(profile)+' profile';
  $('reviewTitle').textContent=image?'Selected BIN':'Current project';
  $('projectReview').hidden=!!image;
  $('externalReview').hidden=!image;
  updateHistoryButtons();
  $('build').disabled=!!image;
  const slotName=(i,j)=>sounds[banks[i][j]].name;
  const total=banks.slice(0,7).flat().length;
  const rows=[
    ['Activation',slotName(7,0)],['Sleep',slotName(6,sleepIndex())],
    ['Remote & beacon',total+' sounds in 7 banks'],
    ['Blaster',fx?banks[10].map(id=>sounds[id].name).join(', '):'Off'],
    ['Thrusters',fx?banks[11].map(id=>sounds[id].name).join(', '):'Off']
  ];
  $('reviewList').innerHTML=rows.map(([key,value])=>'<div><strong>'+esc(key)+'</strong><span title="'+esc(value)+'">'+esc(value)+'</span></div>').join('');
  const omitted=sounds.slice(originals.length).filter((_,i)=>!tracks.includes(originals.length+i));
  $('omitted').hidden=!omitted.length;
  $('omittedText').textContent=omitted.length?
    (omitted.length===1?'One custom sound is':omitted.length+' custom sounds are')+' left out. '+
    omitted.slice(0,3).map(clip=>clip.name).join(', ')+(omitted.length>3?'…':'.')+
    ' Check event assignments and the accessory option.':'';
  const newAudio=tracks.some(id=>id<originals.length?!sounds[id].ready:!sounds[id].sp5);
  $('encoderChoice').hidden=!!image||!capabilities.hasGplus;
  $('preferBuiltin').checked=!!capabilities.builtin;
  const testTracks=demoPack?tracks.filter(id=>id<originals.length).length:0;
  $('encoderStatus').textContent=(testTracks?testTracks+' assigned tracks will play test tones. ':'')+
    (!newAudio?'All assigned clips are already encoded.':capabilities.builtin?
      'New clips use the built-in SP5 encoder (experimental).':'New clips use the installed G+ encoder.');
  $('imageFile').textContent=image?image.path:'';
  $('imageInfo').textContent=image?image.details+' · '+image.size.toLocaleString()+' bytes':'';
  $('digest').textContent=image?'SHA-256  '+image.hash:'';
  $('device').textContent=device?'EF 40 18 detected':'Waiting for detection';
  $('deviceInfo').textContent=device||'Select Detect chip to check the connection. No data will be written.';
  $('chipStatus').classList.toggle('ready',!!device);
  $('read').disabled=$('verify').disabled=$('flash').disabled=!device;
  $('detect').classList.toggle('primary',!device);
  $('detect').textContent=device?'Detect again':'Detect chip';
  $('flash').textContent=image?'Flash BIN & verify':'Flash & verify';
  $('flashHelp').textContent=(image?'Flash uses the selected BIN. ':'Flash prepares your project automatically. ')+
    'After confirmation it erases the entire chip, writes the sounds and checks every byte. Verify only reads the chip.';
}
const heading=$('pageTitle'), guide=$('guide');
heading.parentElement.onmouseenter=heading.onfocus=()=>{guide.hidden=false};
heading.parentElement.onmouseleave=heading.onblur=()=>{guide.hidden=true};
function page(n){
  pause();
  if(n!==step){resultMessage='';feedback('')}
  step=n;
  $('program').hidden=n!==3;$('workspace').hidden=n===3;
  const start=n===1;
  $('workspace').className=start?'soundsStep':'eventsStep';
  $('sourcePanel').hidden=!start;
  for(const id of ['bankPanel','eventPanel','dropbox','backToSounds'])$(id).hidden=start;
  for(const [i,id] of ['soundPage','editPage','buildPage'].entries()){
    const current=i+1===n;
    $(id).classList.toggle('on',current);
    if(current)$(id).setAttribute('aria-current','step');else $(id).removeAttribute('aria-current');
  }
  guide.hidden=true;
  heading.textContent=start?'Choose your sounds':'Assign sounds to events';
  guide.firstElementChild.textContent=start?'Each profile assigns sounds to events. You can replace any of them.':
    'Choose an event and a slot, then click Use beside a sound.';
  if(start)$('libraryHelp').textContent='Play a recording to select it for editing.';
  if(n!==3){
    image=null; // An external image is only active while viewing that specific flash screen.
    $('advanced').open=false;
    render();
    if(n===2){cue(banks[bank][Math.max(focusSlot,0)]);showSlot()}
    notifyUser(start?'New recordings appear in My sounds. Assign them to events in step 2.':
      'Drag a sound onto a slot to replace it. Select Flash chip to review your project.');
  }else{
    feedback(resultMessage);
    refreshBuild();
  }
  window.scrollTo(0,0);
}
function waiting(title) {
  $('busyTitle').textContent=title;$('busyText').textContent='Please wait…';
  $('progress').removeAttribute('value');
  $('wait').showModal();
}
$('wait').oncancel=e=>e.preventDefault();
host.addEventListener('message',({data})=>{
  if(data.progress){
    $('busyText').textContent=data.progress;
    let percent=data.progress.match(/(\d+)%$/);
    if(percent)$('progress').value=+percent[1]/100;
    else $('progress').removeAttribute('value');
    return;
  }
  if(!pending||data.serial!==pending.serial)return;
  const {resolve,reject}=pending;pending=null;
  $('wait').close();
  if(data.error)reject(Error(data.error));else resolve(data.result);
});
function request(action,args={}){
  if(pending)return Promise.reject(Error('Another operation is in progress.'));
  pause();waiting(ops[action]);
  return new Promise((resolve,reject)=>{
    const serial=++seq;pending={resolve,reject,serial};
    try{host.postMessage({serial,action,...args})}
    catch(e){pending=null;$('wait').close();reject(e)}
  });
}
function guard(fn){
  return async(...args)=>{
    try{await fn(...args)}
    catch(e){status(e.message);refreshBuild();if(step===3)feedback(e.message,true)}
  };
}
$('soundPage').onclick=$('backToSounds').onclick=()=>page(1);
$('editPage').onclick=$('backToEvents').onclick=()=>page(2);
$('buildPage').onclick=()=>page(3);
$('reviewCustom').onclick=()=>{
  $('sourceFilter').value='custom';$('search').value='';$('library').scrollTop=0;
  page(2);notifyUser('Choose the event and slot, then select Use beside a custom sound.');
};
$('folder').onclick=()=>{ $('folderFiles').value='';$('folderFiles').click() };
$('folderFiles').onchange=e=>{
  const files=[...e.target.files].filter(f=>/\.(wav|mp3|m4a|flac|ogg|opus|aac)$/i.test(f.name));
  if(files.length)importFiles(files,'library');
  else notifyUser('No supported audio files found in this folder.');
};
$('effects').onchange=$('affiliation').onchange=markChanged;
$('preferBuiltin').onchange=guard(async()=>{
  if(image||!capabilities.hasGplus){refreshBuild();return}
  capabilities.builtin=await request('encoder',{builtin:$('preferBuiltin').checked});
  refreshBuild();
  status(capabilities.builtin?'Built-in SP5 encoder selected for new sounds.':'Installed G+ encoder selected for new sounds.');
});
$('removeSlot').onclick=()=>{
  if(bank>=7||banks[bank].length<=(bank===6?sleepIndex()+1:1))return;
  saveState();banks[bank].pop();openBank(bank);notifyUser('Last slot removed. Undo restores it.');
};
// Keep Project commands available in every step, without losing the current assignments.
function toggleMenu(show){
  $('projectList').hidden=!show;
  $('projectMenu').setAttribute('aria-expanded',String(show));
}
$('projectMenu').onclick=()=>toggleMenu($('projectList').hidden);
document.addEventListener('click',e=>{if(!e.target.closest('#projectMenu'))toggleMenu(false)});
document.addEventListener('focusin',e=>{if(!e.target.closest('#projectMenu,#projectList'))toggleMenu(false)});
document.addEventListener('keydown',e=>{
  if(pending||document.querySelector('dialog[open]'))return;
  if(e.key==='Escape')guide.hidden=true;
  if(e.key==='Escape'&&!$('projectList').hidden){toggleMenu(false);$('projectMenu').focus();return}
  if(!e.ctrlKey&&!$('projectList').hidden&&['ArrowDown','ArrowUp'].includes(e.key)){
    e.preventDefault();
    const items=[...$('projectList').querySelectorAll('button')],i=items.indexOf(document.activeElement);
    items[e.key==='ArrowDown'?(i+1)%items.length:i<=0?items.length-1:i-1].focus();return;
  }
  if(!e.ctrlKey||e.altKey||e.repeat)return;
  const id={s:e.shiftKey?'saveAsProject':'saveProject',o:'openProject',n:'newProject'}[e.key.toLowerCase()];
  if(id){e.preventDefault();toggleMenu(false);$(id).click()}
});
function showProject(name,p){
  const clips=p.custom.map(makeClip);
  pause();$('choices').replaceChildren();selected=0;
  sounds.splice(originals.length,Infinity,...clips);
  past.length=future.length=0;profile=p.profile;target=p.target;banks=copy(p.banks);
  $('affiliation').value=p.affiliation;$('effects').checked=p.accessories;
  image=null;device='';resultMessage='';showProjectName(name);
  $('search').value='';$('sourceFilter').value='all';$('library').scrollTop=0;
  eventId=1;bank=7;focusSlot=0;page(1);cue(banks[0][0]);
}
$('newProject').onclick=guard(async()=>{
  if(!await request('new'))return;
  showProject('New project',{profile:'BB',target:'BB',affiliation:5,accessories:true,banks:presets.BB,custom:[]});
  status('New BB-8 project. Choose your sounds to get started.');
});
$('saveProject').onclick=guard(()=>saveCurrent('save'));
$('saveAsProject').onclick=guard(()=>saveCurrent('saveAs'));
$('savePortable').onclick=guard(async()=>{
  const name=await request('portable',{project:project()});
  if(name)status('Saved '+name+' for use with this same starter pack. Your current project is still open.');
});
$('checkSetup').onclick=guard(async()=>{await request('setup')});
async function saveCurrent(cmd){
  const name=await request(cmd,{project:project()});
  if(name){showProjectName(name);status('Saved '+name)}
}
$('openProject').onclick=guard(async()=>{
  const opened=await request('open'); if(!opened)return;
  showProject(opened.name,opened.project);status('Opened '+fileName);
});
$('useProject').onclick=()=>{image=null;resultMessage='';refreshBuild();status('Using the current project.')};
function operationFor(cmd){
  if((cmd==='flash'||cmd==='verify')&&!image)return {action:cmd+'Project',args:{project:project()}};
  return {action:cmd,args:cmd==='build'?{project:project()}:{}};
}
for(const cmd of ['detect','read','verify','flash','bin','build']){
  $(cmd).onclick=guard(async()=>{
    const hardware=['detect','read','flash','verify'].includes(cmd);
    if(cmd==='detect')device='';
    const {action,args}=operationFor(cmd);
    try{
      const data=await request(action,args);
      if(!data){status(ops[cmd]+' cancelled.');return}
      if(hardware){
        if(cmd==='detect'){
          device=data;status('Chip detected. Review the sounds, then select '+(image?'Flash BIN & verify.':'Flash & verify.'));
        }else status(data);
        log(cmd==='detect'?device:'Operation complete.');
      }else if(cmd==='bin'){
        image=data;$('advanced').open=false;
        status('External BIN selected. Choose Use current project to switch back.');
      }else{
        image=null;status('Exported '+data.path+'. Flash still uses your current project.');
      }
    }catch(e){
      if(hardware)device='';
      if(cmd==='build'||cmd==='bin')image=null;
      throw e;
    }finally{refreshBuild()}
  });
}
document.querySelectorAll('[data-close]').forEach(b=>b.onclick=()=>$(b.dataset.close).close());
$('exportAudio').onclick=()=>{pause();$('exportName').textContent=sounds[selected].name;$('audioExport').showModal()};
for(const cmd of ['wav','sp5'])$(cmd).onclick=guard(async()=>{
  $('audioExport').close();
  const path=await request(cmd,{id:selected,project:project()});
  if(path)status('Exported '+path);
});

// 12 kHz mono PCM is the common representation for imports, previews and the x86 worker.
function unpack(base64){
  const binary=atob(base64),data=new Float32Array((binary.length-44)/2);
  for(let i=0,k=44;i<data.length;i++,k+=2){
    let sample=binary.charCodeAt(k)+(binary.charCodeAt(k+1)<<8);
    data[i]=(sample>32767?sample-65536:sample)/32768;
  }
  return data;
}
function packWav(samples){
  const bytes=new Uint8Array(44+samples.length*2),view=new DataView(bytes.buffer);
  const write=(offset,s)=>bytes.set(new TextEncoder().encode(s),offset);
  write(0,'RIFF');write(8,'WAVEfmt ');write(36,'data');
  for(const [k,v] of [[4,bytes.length-8],[16,16],[24,12000],[28,24000],[40,bytes.length-44]])view.setUint32(k,v,true);
  for(const [k,v] of [[20,1],[22,1],[32,2],[34,16]])view.setUint16(k,v,true);
  for(let i=0;i<samples.length;i++)view.setInt16(44+2*i,Math.min(32767,Math.max(-32768,Math.round(samples[i]*32768))),true);
  let str='';for(let i=0;i<bytes.length;i+=16384)str+=String.fromCharCode(...bytes.subarray(i,i+16384));
  return btoa(str);
}
function makeClip({name,wav,sp5,binding}){
  const samples=unpack(wav);
  return {name,wav,sp5,binding,url:'data:audio/wav;base64,'+wav,dur:samples.length/12000,
    group:'custom',source:'Custom · 12 kHz mono',peaks:peaks(samples)};
}
function addClips({clips,errors=[]},destination){
  if(!clips.length){errors.forEach(log);throw Error(errors[0]||'Choose an audio file.')}
  const first=sounds.length;
  if(first+clips.length-originals.length>512 ||
      [...sounds.slice(originals.length),...clips].reduce((n,c)=>n+c.wav.length,0)>48*1024*1024)
    throw Error('Project limit reached. Use up to 512 custom sounds and 36 MiB of converted audio.');
  sounds.push(...clips.map(makeClip));markChanged();
  $('sourceFilter').value='all';$('search').value='';$('library').scrollTop=0;
  if(step===3)page(1);cue(first);render();
  if(destination==='library')status('Added '+clips.length+' recording'+(clips.length===1?'':'s')+' to My sounds. '+(step===1?'Select Assign events to use them.':'Use or drag a recording to assign it.'));
  else assign(destination,first);
  if(errors.length){errors.forEach(log);notifyUser(errors[0]+' Details are in step 3 under Activity log.')}
}
const importNative=guard(async t=>{
  if(!capabilities.ffmpeg){
    importTarget=t;$('files').multiple=t==='library';$('files').value='';$('files').click();return;
  }
  const data=await request('import',{single:t!=='library'});
  if(data)addClips(data,t);
});
const importFiles=guard(async(files,t)=>{
  if(pending||document.querySelector('dialog[open]'))return;
  if(!files.length||files.length>100||t!=='library'&&files.length>1)throw Error('Drop one sound onto a slot, or up to 100 into My sounds.');
  pause();waiting('Converting audio');
  const clips=[],errors=[];
  let size=0;
  try{
    for(const file of files){
      $('busyText').textContent=file.name;
      try{
        if(file.size>64000000)throw Error('File exceeds 64 MB.');
        const ac=new OfflineAudioContext(1,1,12000);
        const buf=await ac.decodeAudioData(await file.arrayBuffer());
        if(!buf.length||buf.duration>180)throw Error('Use a clip up to three minutes long.');
        if(size+buf.length*2>32*1024*1024)throw Error('Batch exceeds 32 MiB.');
        const out=new Float32Array(buf.length);
        for(let c=0;c<buf.numberOfChannels;c++){
          const a=buf.getChannelData(c);
          for(let j=0;j<a.length;j++)out[j]+=a[j]/buf.numberOfChannels;
        }
        clips.push({name:file.name,wav:packWav(out)});size+=buf.length*2;
      }catch(e){errors.push(file.name+' — '+e.message+' Try Browse files with FFmpeg.')}
    }
  }finally{$('wait').close()}
  addClips({clips,errors},t);
});
const monitor=new Audio();
$('trim').onclick=()=>{
  pause();const s=sounds[selected];
  $('clipName').value=(s.name+' edit').slice(0,240);
  $('startTime').value=0;$('endTime').value=Math.ceil(s.dur*1000)/1000;$('gain').value=0;
  $('replaceLabel').hidden=banks[bank][focusSlot]!==selected;
  $('replaceEdit').checked=false;
  $('editHint').textContent=s.event?'Edited copies contain audio only. Original lighting cues stay with the original track.':'The original recording will remain available.';
  $('clipEdit').showModal();
};
$('clipEdit').onclose=()=>monitor.pause();
function editedClip(){
  const s=sounds[selected],a=unpack(s.wav||s.url.split(',')[1]);
  const start=Math.round($('startTime').valueAsNumber*12000),end=Math.round($('endTime').valueAsNumber*12000);
  const gain=$('gain').valueAsNumber, name=$('clipName').value.trim();
  if(!name||!(start>=0&&end>start&&start<a.length&&end<=a.length+12&&gain>=-40&&gain<=18))
    throw Error('Check the name, trim range and gain (−40 to +18 dB).');
  const out=a.slice(start,end),scale=10**(gain/20);
  let clipped=false;
  for(let i=0;i<out.length;i++){
    out[i]*=scale*($('fade').checked?Math.min(1,i/96,(out.length-1-i)/96):1);
    if(out[i]>32767/32768||out[i]<-1)clipped=true;
  }
  if(clipped)throw Error('This gain would clip the recording. Lower it and try again.');
  return {name,wav:packWav(out)};
}
for(const button of ['applyEdit','audition'])$(button).onclick=async()=>{
  try{
    const clip=editedClip();
    if(button==='audition'){monitor.src='data:audio/wav;base64,'+clip.wav;await monitor.play();return}
    const dest=$('replaceEdit').checked&&!$('replaceLabel').hidden?slotTarget(bank,focusSlot):'library';
    addClips({clips:[clip]},dest);$('clipEdit').close();
  }catch(e){$('editHint').textContent=e.message}
};
guard(async()=>{
  capabilities=await request('start');
  page(1);
  refreshBuild();
  if(demoPack)status('Demo sound pack · All starter clips are generated test signals.');
  if(capabilities.test)host.postMessage({action:'ready',serial:0});
})();
