const {Engine,PATTERNS,pattern,KINDS,COMMON,PRESETS,trueRpm,src}=EngineLab,$=i=>document.getElementById(i),copy=o=>JSON.parse(JSON.stringify(o)),clamp=(v,a=0,b=1)=>Math.max(a,Math.min(b,v));
const el=(t,p={},...k)=>{const e=Object.assign(document.createElement(t),p);e.append(...k);return e};
const MASTER=[['vol','Volume',0,1,.8],['bass','Bass',-12,14,0],['mid','Mid',-12,12,0],['treble','Treble',-18,12,0],['drive','Drive',0,1,.2],['room','Room',0,1,.25],['width','Stereo width',0,1,.5],['hunt','Idle wander',0,1,.4],['air','Static',0,1,.15]];
const BEAT=[['pitch','Pitch',-12,12,0],['beat','Firing speed',.25,2,1],['jit','Timing variation',0,.2,.022]];
const ENG=[['idle','Idle speed',450,1200,700],['limit','Top revs',2000,8000,3600],['cylinders','Cylinders',3,12,8]],STEP=[['a','Strength',0,2,1],['t','Timing',-.45,.45,0]];
const HINT={exhaust:'Firing pulses ringing down the pipe',sub:'What you feel in the seat',throb:'A slower beat under the firing',knock:'Combustion hitting the block',tick:'Injectors, light and sharp',gears:'Light mechanical ticking',air:'Air being pulled in as revs climb',turbo:'Climbs with the revs, then hangs',file:'Follows the revs'};
const CLIP=[['rpm','Recorded at',0,4000,0],['from','Start at',0,1,0],['to','End at',0,1,1]];
const LEVEL=['idle','high','load'],PITCH=['cad','delay'],VARY=['vtime','vpitch','drift','dspeed'],TONE=['bass','mid','treble','lowcut','highcut','grit'];
let S,base=0,past=[],open=new Set(),store={},db=null,eng=null,ctx=null,node=null,an=null,rpm=0,on=false,held=false,test=0,cmp=false,said=-1e9;
try{S=JSON.parse(localStorage.enginelab)}catch{} if(!ok(S)){S=copy(PRESETS[0])}else base=Math.max(0,PRESETS.findIndex(p=>p.name===S.from));
S.from??=PRESETS[base].name;
// settings made for an older engine: add what is new, keep the rest
{let v=4;try{v=localStorage.enginelab?+localStorage['enginelab-v']||0:4;localStorage['enginelab-v']=4}catch{}
  if(v===3){past.push(JSON.stringify(S));S=copy(S);S.layers=S.layers.map(l=>l.kind==='turbo'&&l.low===undefined?{...copy(PRESETS[1].layers.at(-1)),on:l.on}:l)}   // the turbo is a new design
  if(v<3){past.push(JSON.stringify(S));const old=S;if(S.master.air===undefined){const recs=S.layers.filter(l=>l.kind==='file');S=copy(PRESETS[base]);S.from=S.name;if(recs.length){for(const l of S.layers)l.on=old.layers.find(o=>o.kind===l.kind)?.on;S.layers.unshift(...recs)}}
    else{S=copy(S);if(!S.layers.some(l=>l.kind==='throb'))S.layers.splice(S.layers.findIndex(l=>l.kind==='sub')+1,0,copy(PRESETS[base].layers.find(l=>l.kind==='throb')))}}}
function ok(s){return s&&Array.isArray(s.layers)&&s.layers.length<=24&&s.layers.every(l=>l&&KINDS[l.kind])}
function clean(s){const lim=(o,defs,out)=>{for(const [k,,a,b,d] of defs)if(o[k]!==undefined)out[k]=clamp(Number.isFinite(+o[k])?+o[k]:d,a,b);return out};
  return {name:String(s.name||'').slice(0,60),from:String(s.from||PRESETS[0].name),...lim({idle:700,limit:3600,cylinders:8,...s},ENG,{}),master:lim(s.master||{},[...MASTER,...BEAT],{}),...(Array.isArray(s.pat)?{pat:s.pat.slice(0,12).map(p=>({a:1,t:0,...lim(p||{},STEP,{})})),patName:PATTERNS[s.patName]?s.patName:''}:{}),layers:s.layers.map(l=>{const o=lim(l,[...COMMON,...KINDS[l.kind].k,...(l.kind==='file'?CLIP:[])],{kind:l.kind});for(const k of ['on','solo'])if(typeof l[k]==='boolean')o[k]=l[k];if(l.kind==='file'){o.src=String(l.src||'').slice(0,120);o.part=l.part?1:0}return o})}}
const say=t=>{$('say').textContent=t;said=performance.now()};
const val=(k,v)=>k==='cad'?(v<0?`every ${['','2nd','3rd','4th'][-v]} firing`:v?`${v+1} per firing`:'every firing'):k==='every'?`every ${v} firings`:k==='t'?(v?Math.abs(Math.round(v*100))+'% '+(v<0?'early':'late'):'on time'):k==='speed'||k==='beat'?v.toFixed(2)+'x':k==='dspeed'?v.toFixed(2)+' a second':k==='jit'?(v*100).toFixed(1)+'%':['bass','mid','treble'].includes(k)?(v>0?'+':'')+v.toFixed(1)+' dB':k==='pitch'?(v>0?'+':'')+v.toFixed(1)+' notes':['lowcut','highcut','tone','low'].includes(k)?Math.round(v)+' Hz':k==='pipe'?v.toFixed(1)+' m':k==='lag'||k==='hang'?v.toFixed(2)+' s':['idle','limit'].includes(k)&&v>20?Math.round(v)+' rpm':k==='rpm'?(v?Math.round(v)+' rpm':'fixed pitch'):k==='cylinders'?String(v):k==='depth'&&v>20?Math.round(v)+' Hz':['from','to'].includes(k)?Math.round(v*100)+'%':Math.round(v*100)+'%';

// ---------- changes ----------
let pend=0,last='';
function push(){if(pend)return;pend=requestAnimationFrame(()=>{pend=0;send();try{localStorage.enginelab=JSON.stringify(S)}catch{}})}
function mark(tag){if(tag&&tag===last)return;last=tag;past.push(JSON.stringify(S));if(past.length>60)past.shift();$('undo').disabled=false}
function forEngine(s){const o=copy(s);for(const l of o.layers)if(l.kind==='file'){l.file=clipKey(l);prepare(l)}return o}
function send(){const s=forEngine(cmp?PRESETS[base]:S);last_=s;if(node)post({set:s});const used=new Set([...s.layers,...S.layers].filter(l=>l.kind==='file').map(clipKey));for(const k of [...sent])if(k.includes('|')&&!used.has(k)){post({file:k,data:null});sent.delete(k)}}
let last_=null;
const post=m=>{if(eng){if(m.set)eng.set(m.set);if(m.go)eng.go(...m.go);if(m.file)eng.file(m.file,m.data)}else node?.port.postMessage(m)};
function put(s,tag){mark(tag);S=s;draw();push()}

// ---------- recordings ----------
const sent=new Set();
const clipKey=l=>store[l.src]?.banks?l.src:[l.src,l.from??0,l.to??1,l.rpm??0].join('|');
function prepare(l){const f=store[l.src],k=clipKey(l);if(!f||!node||sent.has(k))return;sent.add(k);
  let loops;if(f.banks)loops=f.banks;else{const a=Math.floor(clamp(l.from??0)*f.d.length),b=Math.floor(clamp(l.to??1)*f.d.length),x=Math.min(f.sr*.12|0,(b-a)>>2);if(b-a<4000){sent.delete(k);return}
    const n=b-a-x,d=f.d.slice(a,a+n);for(let i=0;i<x;i++){const t=i/x;d[i]=f.d[a+i]*Math.sqrt(t)+f.d[a+n+i]*Math.sqrt(1-t)}                 // the end is folded into the start so it repeats smoothly
    loops=[[{rpm:l.rpm||0,rate:f.sr/ctx.sampleRate,d}]]}
  post({file:k,data:{loops}})}
function readGls(buf){const v=new DataView(buf),L=buf.byteLength,I=p=>v.getInt32(p,true),F=p=>v.getFloat32(p,true);
  if(L<100||I(0)!==0x676c7320)throw Error('not an engine sample file');const rate=I(12),n1=I(48),n2=I(52),out=[[],[]];if(rate<8000||rate>96000||n1<0||n1>64||n2<0||n2>64)throw Error('not an engine sample file');
  const head=q=>{const g=F(q),lo=F(q+4),hi=F(q+8),own=F(q+12),n=I(q+24);return g>.05&&g<20&&lo>200&&lo<20000&&hi>=lo&&hi<20000&&own>=lo-1&&own<=hi+1&&n>1000&&I(q+28)===n*2&&q+32+n*2<=L};
  let p=56;for(let k=0;k<n1+n2;k++){while(p+32<=L&&!head(p))p++;if(p+32>L)break;const g=F(p),n=I(p+24),d=new Float32Array(n);for(let i=0;i<n;i++)d[i]=v.getInt16(p+32+i*2,true)/32768*g;out[k<n1?0:1].push({rpm:trueRpm(d,rate,F(p+12)),sr:rate,d});p+=32+n*2}
  return out}
const levels=f=>{const n=f.sr*.1|0,o=[];for(let i=0;i+n<=f.d.length;i+=n){let s=0;for(let j=i;j<i+n;j+=2)s+=f.d[j]*f.d[j];o.push(10*Math.log10(s*2/n+1e-9))}return o};
function sounding(f){const v=levels(f),top=Math.max(...v)-26;let a=0,b=v.length-1;while(a<b&&v[a]<top)a++;while(b>a&&v[b]<top)b--;return b-a<5?[0,1]:[a/v.length,(b+1)/v.length]}
function steadyPart(f){const v=levels(f),n=v.length;if(n<12)return [0,1];const w=Math.max(8,Math.min(50,n*.45|0)),top=[...v].sort((x,y)=>y-x)[n*.2|0];let best=1e9,at=0;for(let i=0;i+w<=n;i++){const q=v.slice(i,i+w),m=q.reduce((x,y)=>x+y)/w,e=Math.sqrt(q.reduce((x,y)=>x+(y-m)**2,0)/w)+Math.max(0,top-m-3)*.5;if(e<best){best=e;at=i}}return [+(at/n).toFixed(3),+((at+w)/n).toFixed(3)]}
const rms=d=>{let s=0;for(const v of d)s+=v*v;return Math.sqrt(s/d.length)||1e-6};
async function addFiles(files){const bad=[],add=[];let bank=false;await sound();
  for(const f of files){try{const buf=await f.arrayBuffer();if(/\.gls$/i.test(f.name)){let b=readGls(buf);const tail=/exhaust/i.test(f.name);if(!b[0].length&&!b[1].length)throw Error('no samples');
        const k=.2/Math.max(...b.flat().map(l=>rms(l.d)));for(const l of b.flat()){for(let i=0;i<l.d.length;i++)l.d[i]*=k;l.rate=l.sr/ctx.sampleRate}b.forEach(q=>q.sort((x,y)=>x.rpm-y.rpm));const parts=[0,1].filter(i=>b[i].length);
        store[f.name]={banks:b};bank=true;for(const i of parts)add.push({kind:'file',src:f.name,part:i,vol:1,...(i||tail?{bass:3}:{vol:.7})})}
      else{const a=await ctx.decodeAudioData(buf),d=new Float32Array(Math.min(a.length,a.sampleRate*60));for(let c=0;c<a.numberOfChannels;c++){const q=a.getChannelData(c);for(let i=0;i<d.length;i++)d[i]+=q[i]/a.numberOfChannels}const k=.2/rms(d);for(let i=0;i<d.length;i++)d[i]*=k;store[f.name]={sr:a.sampleRate,d};add.push({kind:'file',src:f.name,vol:.8,rpm:0,...(([from,to])=>({from:+from.toFixed(3),to:+to.toFixed(3)}))(sounding(store[f.name]))})}
      for(const k of [...sent])if(k===f.name||k.startsWith(f.name+'|'))sent.delete(k);keep('readwrite',s=>s.put(store[f.name],f.name)).catch(()=>{})}catch(e){bad.push(f.name)}}
  if(add.length){mark();if(bank)for(const l of S.layers)if(['exhaust','knock','tick','gears'].includes(l.kind))l.on=false;
    for(const a of add){const old=S.layers.find(l=>l.kind==='file'&&l.src===a.src&&(l.part||0)===(a.part||0));if(!old){S.layers.unshift(a)}}open=new Set(add.some(a=>!('part'in a))?[0]:[]);draw();push()}
  say((add.length?`Added ${add.length} recording layer${add.length>1?'s':''}. `:'')+(bank&&add.length?'I switched off the built-in exhaust, knock, tick and gears so you hear the real engine with the sub bass, intake and turbo on top. ':'')+(bad.length?'Could not read '+bad.join(', ')+'.':''))}
const keep=(mode,fn)=>new Promise((y,n)=>{let r;try{r=indexedDB.open('enginelab',1)}catch(e){return n(e)}r.onupgradeneeded=()=>r.result.createObjectStore('files');r.onerror=()=>n(r.error);r.onsuccess=()=>{const q=fn(r.result.transaction('files',mode).objectStore('files'));q.onsuccess=()=>y(q.result);q.onerror=()=>n(q.error)}});
(async()=>{try{for(const k of await keep('readonly',s=>s.getAllKeys())){store[k]??=await keep('readonly',s=>s.get(k))}draw();push()}catch{}})();

// ---------- sound ----------
let starting=null;
function sound(){return starting??=(async()=>{try{if(navigator.audioSession)navigator.audioSession.type='playback'}catch{}
  ctx=new (window.AudioContext||webkitAudioContext)({latencyHint:'playback'});ctx.resume();an=ctx.createAnalyser();an.fftSize=8192;an.smoothingTimeConstant=.75;an.connect(ctx.destination);
  const lim=(p,ms)=>Promise.race([p,new Promise((_,n)=>setTimeout(()=>n(Error('slow')),ms))]);
  if(ctx.audioWorklet)for(const u of [()=>'engine.js',()=>URL.createObjectURL(new Blob([src],{type:'text/javascript'}))]){try{await lim(ctx.audioWorklet.addModule(u()),4000);node=new AudioWorkletNode(ctx,'engine-lab',{numberOfInputs:0,outputChannelCount:[2]});break}catch{node=null}}
  if(!node){eng=new Engine(ctx.sampleRate);node=ctx.createScriptProcessor(2048,0,2);node.onaudioprocess=e=>eng.process(e.outputBuffer.getChannelData(0),e.outputBuffer.getChannelData(1))}
  node.onprocessorerror=()=>{node=null;eng=null;starting=null;sent.clear();if(on)sound().catch(()=>{})};ctx.onstatechange=()=>{if(on&&ctx.state!=='running'&&ctx.state!=='closed')setTimeout(()=>on&&ctx.resume(),250)};
  node.connect(an);send()})().catch(e=>{starting=null;say('This browser would not start audio: '+e.message);throw e})}
async function power(v=!on){if(v){ctx?.resume();try{await sound()}catch{return}ctx.resume();setTimeout(()=>{if(on&&ctx.state!=='running')say('The browser is holding the sound back. Press Start again.')},700)}on=v;if(!v){test=0;held=false}$('run').textContent=on?'Stop the engine':'Start the engine';$('test').textContent=test>0?'Stop test run':'Play test run';if(performance.now()-said>4000)say(on?'Running. Move any slider and listen.':'Stopped.')}
const TEST=24,CURVE=[[0,0,.05],[2,0,.05],[2.5,.24,1],[3.3,.27,.7],[3.8,0,0],[8.5,0,.05],[9.4,.54,1],[9.8,.5,.4],[10.5,0,0],[15,0,.05],[17,.85,1],[18.2,.85,.7],[19.4,0,0],[24,0,.05]];
function curve(t){let i=0;while(i<CURVE.length-2&&t>CURVE[i+1][0])i++;const [a,b]=[CURVE[i],CURVE[i+1]],f=clamp((t-a[0])/(b[0]-a[0])),e=f*f*(3-2*f);return [a[1]+(b[1]-a[1])*e,a[2]+(b[2]-a[2])*e]}
let t0=performance.now(),load=0;
setInterval(()=>{const now=performance.now(),dt=Math.min(.2,(now-t0)/1000);t0=now;const s=cmp?PRESETS[base]:S,I=s.idle,span=s.limit-I;let want,ld;
  if(test>0){test-=dt;const [r,l]=curve(TEST-test);want=I+span*r;ld=l;rpm=on?(rpm<I*.9?rpm+(want-rpm)*(1-Math.exp(-dt/.25)):want):0;if(test<=0){if($('again').checked&&on)test+=TEST;else{test=0;$('test').textContent='Play test run'}}}
  else{const h=+$('hold').value,w=+$('work').value;want=!on?0:held?s.limit:I+span*h;ld=held?1:on?.05+w*(.25+.75*Math.min(1,h*3)):0;
    const up=want>rpm,tau=!on?.45:rpm<I*.85?.25:up?.75:.6;rpm+=(want-rpm)*(1-Math.exp(-dt/tau));if(!held&&!up&&rpm-want>span*.05)ld=0}
  load+=(ld-load)*(1-Math.exp(-dt/.08));if(node)post({go:[rpm,load]});$('rpm').firstChild.data=Math.round(rpm/10)*10+' '},33);
const cv=$('bars'),g=cv.getContext('2d'),BANDS=[[30,80],[80,200],[200,600],[600,2000],[2000,5000],[5000,12000]],lv=BANDS.map(()=>0);
(function bars(){requestAnimationFrame(bars);if(document.hidden)return;const w=cv.clientWidth,h=cv.clientHeight,r=devicePixelRatio||1;if(cv.width!==(w*r|0)){cv.width=w*r;cv.height=h*r}g.setTransform(r,0,0,r,0,0);g.clearRect(0,0,w,h);let d;if(an){d=bars.d??=new Float32Array(an.frequencyBinCount);an.getFloatFrequencyData(d)}
  BANDS.forEach(([a,b],i)=>{let p=0;if(d){const k=an.fftSize/ctx.sampleRate;for(let j=a*k|0;j<b*k&&j<d.length;j++)p+=10**(d[j]/10)}const v=clamp((10*Math.log10(p+1e-9)+58)/54);lv[i]=v>lv[i]?v:Math.max(v,lv[i]-.02);const x=w/6;g.fillStyle='#262b2a';g.fillRect(i*x+5,0,x-10,h);g.fillStyle='#2fe6ac';g.fillRect(i*x+5,h*(1-lv[i]),x-10,h*lv[i])})})();

// ---------- the page ----------
let uid=0;
function slider(o,[k,label,a,b,d],tag,note){const id='s'+uid++,v=o[k]??d,out=el('b',{textContent:val(k,v)}),log=['lowcut','highcut','tone','low'].includes(k),f=x=>log?Math.log(x/a)/Math.log(b/a):x,inv=x=>log?a*(b/a)**x:x,step=log?.001:['cylinders','cad','every'].includes(k)?1:k==='jit'?.002:b-a>100?10:b-a>10?.1:['from','to'].includes(k)?.002:.01;
  const i=el('input',{type:'range',id,title:'Double-click to put it back'});i.min=log?0:a;i.max=log?1:b;i.step=step;i.value=f(v);
  const go=(x,t)=>{mark(t);o[k]=+(+x).toFixed(3);out.textContent=val(k,o[k]);push();note?.()};i.oninput=()=>go(inv(+i.value),tag+k);i.onchange=()=>last='';i.ondblclick=()=>{const p=PRESETS[base],w=tag==='m'||tag==='b'?(p.master[k]??d):tag==='e'?p[k]:d;i.value=f(w);go(w)};
  return el('div',{className:'s'},el('label',{htmlFor:id,textContent:label}),out,i)}
function draw(){uid=0;$('preset').value=base;$('master').replaceChildren(...MASTER.map(m=>slider(S.master,m,'m')),...ENG.map(m=>slider(S,m,'e',m[0]==='cylinders'?()=>{if(S.pat&&S.patName)S.pat=pattern(S.patName,S.cylinders);clearTimeout(draw.t);draw.t=setTimeout(draw,500)}:null)));
  const N=S.cylinders,cur=S.pat||pattern('v8',N);$('beat').replaceChildren(...BEAT.map(m=>slider(S.master,m,'b')));$('pat').value=S.pat?(S.patName||'own'):'v8';
  $('steps').replaceChildren(...Array.from({length:N},(_,i)=>{const o={a:1,t:0,...cur[i]},own=()=>{const q=Array.from({length:N},(_,j)=>({a:1,t:0,...(S.pat||cur)[j]}));q[i]={a:o.a,t:o.t};S.pat=q;S.patName='';$('pat').value='own';push()};return el('div',{},el('h3',{textContent:'Cylinder '+(i+1)}),...STEP.map(c=>slider(o,c,'p'+i,own)))}));
  $('layers').replaceChildren(...S.layers.map((l,n)=>{const K=KINDS[l.kind],file=l.kind==='file',f=store[l.src],box=el('div',{className:'L'+(l.on===false?' off':'')}),isOpen=open.has(n),nm=file?(f?.banks?(l.part||/exhaust/i.test(l.src)?'Real exhaust':'Real engine'):'Recording'):K.n;
    const ck=el('input',{type:'checkbox',checked:l.on!==false,ariaLabel:nm+' on'});ck.onchange=()=>{mark();l.on=ck.checked;box.classList.toggle('off',!l.on);push()};
    const solo=el('button',{textContent:'Solo',title:'Hear only this layer'});solo.setAttribute('aria-pressed',!!l.solo);solo.onclick=()=>{mark();l.solo=!l.solo;solo.setAttribute('aria-pressed',l.solo);push()};
    const ed=el('button',{textContent:isOpen?'Close':'More'});ed.setAttribute('aria-expanded',isOpen);ed.setAttribute('aria-label',(isOpen?'Close ':'More for ')+nm);ed.onclick=()=>{isOpen?open.delete(n):open.add(n);draw();$('layers').children[n].querySelector('[aria-expanded]').focus()};
    box.append(el('div',{className:'top'},el('label',{className:'ck'},ck),el('div',{className:'nm'},nm,el('small',{textContent:file?(f?l.src:l.src+' (not in this browser, add it again)'):HINT[l.kind]})),slider(l,COMMON[0],n+'v'),slider(l,COMMON.find(c=>c[0]==='pitch'),n+'v'),solo,ed));
    if(isOpen){const own=(file&&!f?.banks?[...CLIP,...K.k]:K.k).filter(c=>c[0]!=='loose'),vary=K.k.filter(c=>c[0]==='loose').map(c=>['loose','Strength variation',...c.slice(2)]),beats=!['air','turbo','file','throb'].includes(l.kind),pick=q=>COMMON.filter(c=>q.includes(c[0])),grid=(t,q)=>[el('h3',{textContent:t}),el('div',{className:'grid'},...q.map(c=>slider(l,c,n+'v')))];
      const dup=el('button',{textContent:'Duplicate'}),del=el('button',{textContent:'Remove'});dup.disabled=S.layers.length>=24;dup.onclick=()=>{mark();S.layers.splice(n+1,0,copy(l));shift(n,1);draw();push()};del.onclick=()=>{mark();S.layers.splice(n,1);open.delete(n);shift(n,-1);draw();push();say(nm+' removed. Undo brings it back.')};
      const steady=el('button',{textContent:'Find a steady part to loop'});steady.onclick=()=>{const r=steadyPart(f);mark();l.from=r[0];l.to=r[1];draw();push();say('Looping the steadiest '+((r[1]-r[0])*f.d.length/f.sr).toFixed(1)+' seconds of it.')};
      box.append(el('div',{className:'more'},...(beats?grid('Cadence and timing',pick(PITCH)):[]),...grid('Variation',[...vary,...pick(beats?VARY:['drift','dspeed'])]),...grid(l.kind==='throb'?'Cadence and character':'Character',own),...(file&&f&&!f.banks?[el('div',{className:'row'},steady)]:[]),...grid('How it changes',pick(LEVEL)),...grid('Tone',pick(TONE)),el('div',{className:'row'},dup,del)))}
    return box}))}
function shift(n,d){open=new Set([...open].map(i=>i>n?i+d:i))}
PRESETS.forEach((p,i)=>$('preset').append(el('option',{value:i,textContent:p.name})));
$('kind').append(...Object.entries(KINDS).filter(([k])=>k!=='file').map(([k,v])=>el('option',{value:k,textContent:v.n})));
$('preset').onchange=e=>{base=+e.target.value;open.clear();const recs=S.layers.filter(l=>l.kind==='file');put({...copy(PRESETS[base]),from:PRESETS[base].name});if(recs.length)say('Recording layers are not part of the starting sounds. Undo brings them back.')};
$('pat').append(...Object.entries(PATTERNS).map(([k,v])=>el('option',{value:k,textContent:v[0]})),el('option',{value:'own',textContent:'Your own'}));
$('pat').onchange=e=>{if(e.target.value==='own')return;mark();S.patName=e.target.value;S.pat=pattern(S.patName,S.cylinders);draw();push()};
$('undo').onclick=()=>{if(!past.length)return;S=JSON.parse(past.pop());base=Math.max(0,PRESETS.findIndex(p=>p.name===S.from));last='';$('undo').disabled=!past.length;draw();push()};
$('run').onclick=()=>power();$('test').onclick=async()=>{const go=!(test>0);if(go&&!on)await power(true);test=go?TEST:0;$('test').textContent=go?'Stop test run':'Play test run'};
const hold=(b,dn,up)=>{b.onpointerdown=e=>{try{b.setPointerCapture(e.pointerId)}catch{}dn()};b.onpointerup=b.onpointercancel=b.onlostpointercapture=up;b.onkeydown=e=>{if((e.key===' '||e.key==='Enter')&&!e.repeat){e.preventDefault();dn()}};b.onkeyup=b.onblur=up;b.oncontextmenu=e=>e.preventDefault()};
hold($('pedal'),()=>{test=0;$('test').textContent='Play test run';held=true;$('pedal').classList.add('on');if(!on)power(true)},()=>{held=false;$('pedal').classList.remove('on')});
hold($('ab'),()=>{cmp=true;$('ab').setAttribute('aria-pressed',true);send()},()=>{if(!cmp)return;cmp=false;$('ab').setAttribute('aria-pressed',false);send()});
const words=()=>{$('holdV').textContent=Math.round((S.idle+(S.limit-S.idle)*$('hold').value)/10)*10+' rpm';$('workV').textContent=Math.round($('work').value*100)+'%'};$('hold').oninput=$('work').oninput=words;words();
$('add').onclick=()=>{if(S.layers.length>=24)return say('That is the most layers it can run. Remove one first.');mark();S.layers.push({kind:$('kind').value,vol:.5});open=new Set([S.layers.length-1]);draw();push();$('layers').lastChild.scrollIntoView({block:'nearest'})};
$('rec').onclick=()=>$('file').click();$('file').onchange=e=>{const f=[...e.target.files];e.target.value='';if(f.length)addFiles(f).catch(()=>{})};

// ---------- save and share ----------
const mineKey='enginelab-saved';let rows=[];
const local=()=>{try{return JSON.parse(localStorage[mineKey])||[]}catch{return []}};
function list(){$('list').replaceChildren(...rows.map(r=>{const a=el('button',{textContent:'Load'}),x=el('button',{textContent:'Delete'});a.onclick=()=>{if(ok(r.sound)){base=Math.max(0,PRESETS.findIndex(p=>p.name===r.sound.from));open.clear();put(clean(r.sound));$('name').value=r.name;$('note').value=r.note||'';say('Loaded '+r.name+'.')}};
    x.onclick=async()=>{if(!x.dataset.sure){x.dataset.sure=1;x.textContent='Delete for good';setTimeout(()=>{x.textContent='Delete';delete x.dataset.sure},3000);return}try{if(db)await db.doc('sounds/'+r.id).delete();else{localStorage[mineKey]=JSON.stringify(local().filter(q=>q.id!==r.id));rows=local();list()}}catch{say('Could not delete it.')}};
    return el('div',{className:'saved'},el('b',{textContent:r.name}),r.note?el('p',{textContent:r.note}):'',el('div',{className:'row'},a,x))}))}
rows=local();list();$('where').textContent='Saved in this browser. Use Copy settings to send it to Claude.';
$('save').onclick=async()=>{const name=$('name').value.trim()||'Sound '+(rows.length+1),r={name,note:$('note').value.trim(),at:Date.now(),sound:clean(S)},id='s'+Date.now().toString(36);$('save').disabled=true;
  try{if(db)await db.doc('sounds/'+id).set(r);else{localStorage[mineKey]=JSON.stringify([{id,...r},...local()]);rows=local();list()}say(db?`Saved. Tell Claude to look at "${name}".`:`Saved ${name} in this browser.`)}catch(e){say('Could not save it. Use Copy settings instead.')}$('save').disabled=false};
$('copy').onclick=async()=>{const t=JSON.stringify({note:$('note').value.trim()||undefined,...clean(S),name:$('name').value.trim()||S.name});try{await navigator.clipboard.writeText(t);say('Copied. Paste it into the chat with Claude.')}catch{$('paste').closest('details').open=true;$('paste').value=t;$('paste').select();say('Copy the text from the box at the bottom.')}};
$('load').onclick=()=>{try{const s=JSON.parse($('paste').value);if(!ok(s))throw 0;base=Math.max(0,PRESETS.findIndex(p=>p.name===s.from));open.clear();put(clean(s));say('Loaded.')}catch{say('That is not a copied sound. It should start with { and end with }.')}};
function render(){const sr=44100,e=new Engine(sr),n=TEST*sr,L=new Float32Array(n),R=new Float32Array(n),step=1470;e.set(forEngine(S));
  for(const l of last_.layers)if(l.kind==='file'&&store[l.src]){const f=store[l.src];e.file(clipKey(l),{loops:f.banks?f.banks.map(b=>b.map(q=>({...q,rate:q.sr/sr}))):[[{rpm:l.rpm||0,rate:f.sr/sr,d:f.d.slice(clamp(l.from??0)*f.d.length|0,clamp(l.to??1)*f.d.length|0)}]]})}
  for(let o=0;o<n;o+=step){const [r,l]=curve(o/sr);e.go(S.idle+(S.limit-S.idle)*r,l);e.process(L.subarray(o,o+step),R.subarray(o,o+step))}
  const v=new DataView(new ArrayBuffer(44+n*4)),w=(o,x)=>[...x].forEach((c,i)=>v.setUint8(o+i,c.charCodeAt()));w(0,'RIFF');v.setUint32(4,36+n*4,true);w(8,'WAVEfmt ');v.setUint32(16,16,true);v.setUint16(20,1,true);v.setUint16(22,2,true);v.setUint32(24,sr,true);v.setUint32(28,sr*4,true);v.setUint16(32,4,true);v.setUint16(34,16,true);w(36,'data');v.setUint32(40,n*4,true);
  for(let i=0;i<n;i++){const f=Math.min(1,(n-i)/9000);v.setInt16(44+i*4,clamp(L[i]*f,-1,1)*32767,true);v.setInt16(46+i*4,clamp(R[i]*f,-1,1)*32767,true)}return v.buffer}
(async()=>{const use=n=>window.claude?.use?window.claude.use(n).catch(()=>null):Promise.resolve(null);
  use('downloads').then(d=>{if(!d)return;$('wav').hidden=false;$('wav').onclick=()=>{$('wav').disabled=true;say('Recording the test run...');setTimeout(async()=>{try{await d.save({filename:'engine-sound.wav',data:new Blob([render()],{type:'audio/wav'})});say('WAV ready.')}catch{say('The WAV was not saved.')}$('wav').disabled=false},50)}});
  const q=await use('db');if(!q)return;db=q;$('where').textContent='Saved sounds and notes are kept with this page, where Claude can read them when you ask.';
  db.collection('sounds').onSnapshot(s=>{rows=s.docs.map(d=>({id:d.id,...d.data()})).filter(r=>r.name&&r.sound).sort((a,b)=>(b.at||0)-(a.at||0));list()},()=>{})})();
draw();push();$('undo').disabled=!past.length;
