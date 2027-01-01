// Build the offline waveform index from canonical 12 kHz WAV files.
// A clean source checkout gets short synthesized test signals instead of private audio.
'use strict';
const fs = require('fs'), path = require('path'), crypto = require('crypto');
const clips = require('./library.json');
const root = process.argv[2];
const encodeDemo=process.argv.includes('--encode-demo');
if (!root || clips.length !== 54) throw Error('Run via build.ps1 with the 54-entry catalog.');
const dest = (...parts) => path.join(root, ...parts);
// The private build can use the owner's Droid Pub artwork. Source builds use vector icons.
let html=fs.readFileSync('ui/index.html','utf8');
for (const name of ['mark','rc','bb']) {
  if(!fs.existsSync('ui/'+name+'.png')) html=html.replaceAll(name+'.png',name+'.svg');
}
fs.writeFileSync(dest('ui','index.html'),html);
for (let folder of ['wav','sp5']) fs.mkdirSync(dest('media',folder), {recursive:true});
const pack = crypto.createHash('sha256');
function testSignal(id) {
  const count = 3600 + 100 * id;
  const b = Buffer.alloc(44+count*2);
  b.write('RIFF'); b.writeUInt32LE(b.length-8,4); b.write('WAVEfmt ',8);
  b.writeUInt32LE(16,16); b.writeUInt16LE(1,20); b.writeUInt16LE(1,22);
  b.writeUInt32LE(12000,24); b.writeUInt32LE(24000,28); b.writeUInt16LE(2,32);
  b.writeUInt16LE(16,34); b.write('data',36); b.writeUInt32LE(count*2,40);
  for (let i=0;i<count;i++) {
    const u=i/count, hz=270+id*13+220*u;
    const value=7200*Math.sin(Math.PI*u)**2*Math.sin(2*Math.PI*hz*i/12000);
    b.writeInt16LE(Math.round(value),44+2*i);
  }
  return b;
}
const count=clips.filter((_,i)=>fs.existsSync('media/wav/'+i+'.wav')).length;
if(count && encodeDemo) throw Error('Stage the shareable edition without any personal media.');
if(count && count!==54)throw Error('Incomplete media pack. Provide all 54 WAVs or use an empty media folder.');
clips.forEach((s,id)=>{
  let wav;
  if(count) wav=fs.readFileSync('media/wav/'+id+'.wav');
  else {
    wav=testSignal(id);
    s.name='Test signal '+String(id+1).padStart(2,'0');
    s.source='Generated audio for testing'; delete s.event;
  }
  if(wav.toString('ascii',36,40)!=='data' || wav.readUInt32LE(24)!==12000 ||
      wav.readUInt16LE(22)!==1 || wav.readUInt16LE(34)!==16 ||
      wav.readUInt32LE(40)!==wav.length-44)throw Error('Invalid PCM track '+id);
  pack.update(wav);
  fs.writeFileSync(dest('media','wav',id+'.wav'),wav);
  const sp='media/sp5/'+id+'.sp5', out=dest('media','sp5',id+'.sp5');
  if(count && fs.existsSync(sp)) {
    const bytes=fs.readFileSync(sp);pack.update(bytes);fs.writeFileSync(out,bytes);
  } else {
    delete s.event;
    if(fs.existsSync(out))fs.unlinkSync(out);
    if(encodeDemo){
      // Use the same backend on every build PC. Encoded data contributes to the pack ID.
      require('child_process').execFileSync(dest('ChipAudio.exe'),['--builtin',dest('media','wav',id+'.wav'),out],{windowsHide:true});
      pack.update(fs.readFileSync(out));
    }
  }
  s.ready=fs.existsSync(out);
  const total=(wav.length-44)/2;
  s.dur=total/12000;
  s.url='data:audio/wav;base64,'+wav.toString('base64');
  const raw=Array.from({length:50},(_,i)=>{
    let m=0;
    for(let j=Math.floor(i*total/50);j<Math.floor((i+1)*total/50);j++)m=Math.max(m,Math.abs(wav.readInt16LE(44+2*j)));
    return m;
  });
  const peak=Math.max(1,...raw);
  s.peaks=raw.map(x=>Math.max(6,Math.round(96*x/peak)));
});
const fingerprint=pack.digest('hex');
fs.writeFileSync(dest('media','pack.txt'),fingerprint);
fs.writeFileSync(dest('ui','library.js'),'const packId='+JSON.stringify(fingerprint)+', demoPack='+(!count)+', originals='+JSON.stringify(clips)+';\n');
console.log(count?'54 local clips indexed.':encodeDemo?'54 generated test signals encoded.':'Test signals only. See README for private media support.');
