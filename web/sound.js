// A running engine, one sample at a time. Nothing here loops: every firing is a new event with its own strength, timing and noise.
// Works as an AudioWorklet, in a ScriptProcessor, or offline. Settings are plain JSON, so a sound can be copied and shared.
(function lab(root){
const cl=(v,a,b)=>v<a?a:v>b?b:v, TAU=6.283185307;
class Rng{constructor(s){this.s=s|0||1;this.g=null}u(){let x=this.s;x^=x<<13;x^=x>>>17;x^=x<<5;this.s=x;return (x>>>0)/4294967296}w(){return this.u()*2-1}n(){return (this.u()+this.u()+this.u()+this.u()-2)*1.73}}
class Bq{constructor(){this.k='';this.a=1;this.b=this.c=this.d=this.e=this.x=this.y=0}
  set(t,f,q,g,sr){const k=t+(f|0)+'|'+q+'|'+g;if(k===this.k)return this;this.k=k;const w=TAU*cl(f,8,sr*.45)/sr,s=Math.sin(w),c=Math.cos(w),A=10**(g/40),al=s/(2*q);let b0,b1,b2,a0,a1,a2;
    if(t==='lp'){b0=b2=(1-c)/2;b1=1-c;a0=1+al;a1=-2*c;a2=1-al}else if(t==='hp'){b0=b2=(1+c)/2;b1=-1-c;a0=1+al;a1=-2*c;a2=1-al}else if(t==='bp'){b0=al;b1=0;b2=-al;a0=1+al;a1=-2*c;a2=1-al}
    else if(t==='pk'){b0=1+al*A;b1=-2*c;b2=1-al*A;a0=1+al/A;a1=-2*c;a2=1-al/A}
    else{const r=2*Math.sqrt(A)*s*.7071,p=t==='ls'?1:-1;b0=A*(A+1-p*(A-1)*c+r);b1=p*2*A*(A-1-p*(A+1)*c);b2=A*(A+1-p*(A-1)*c-r);a0=A+1+p*(A-1)*c+r;a1=-p*2*(A-1+p*(A+1)*c);a2=A+1+p*(A-1)*c-r}
    this.a=b0/a0;this.b=b1/a0;this.c=b2/a0;this.d=a1/a0;this.e=a2/a0;return this}
  r(v){const o=this.a*v+this.x;this.x=this.b*v-this.d*o+this.y;this.y=this.c*v-this.e*o;return o}}

// What each kind of layer can do. [name, label, min, max, default]
const COMMON=[['vol','Volume',0,2,1],['idle','At idle',0,1.5,1],['high','At high revs',0,1.5,1],['load','Under load',0,1.5,.3],['bass','Bass',-18,18,0],['mid','Mid',-18,18,0],['treble','Treble',-18,18,0],['lowcut','Low cut',10,1500,10],['highcut','High cut',100,16000,16000],['grit','Grit',0,1,0],['pitch','Pitch',-24,24,0],['cad','Cadence',-3,3,0],['delay','Timing shift',0,1,0],['vtime','Timing variation',0,1,0],['vpitch','Pitch variation',0,1,0],['drift','Slow drift',0,1,0],['dspeed','Drift speed',.05,4,.4]];
const KINDS={
  exhaust:{n:'Exhaust rumble',k:[['depth','Depth',.4,3,1.2],['pipe','Pipe length',.5,8,3.1],['ring','Pipe ring',0,.92,.6],['lope','Lope',0,1.5,.6],['loose','Looseness',0,1,.4],['breath','Breath',0,1,.35]]},
  sub:{n:'Sub bass',k:[['depth','Frequency',25,110,52],['lope','Lope',0,1.5,.6],['loose','Looseness',0,1,.3],['half','Half-speed throb',0,1,.35]]},
  throb:{n:'Slow pulse',k:[['every','Comes round',2,48,16],['len','Length',.1,1,.55],['soft','Softness',0,1,.6],['depth','Frequency',30,160,62],['breath','Breath',0,1,.3],['surge','Pulls the whole engine',0,1,.25],['loose','Looseness',0,1,.3]]},
  knock:{n:'Diesel knock',k:[['sharp','Sharpness',0,1,.4],['size','Engine size',.4,2,1],['ring','Metal ring',0,1,.45],['lope','Lope',0,1.5,.8],['loose','Looseness',0,1,.5],['punch','Punch',0,1,.4]]},
  tick:{n:'Injector tick',k:[['tone','Tone',1500,9000,4200],['sharp','Sharpness',0,1,.6],['lope','Lope',0,1.5,.6],['loose','Looseness',0,1,.6]]},
  gears:{n:'Gear and valve train',k:[['tone','Tone',300,5000,1300],['punch','Pulse',0,1,.6]]},
  air:{n:'Intake rush',k:[['tone','Tone',150,2500,650],['lag','Lag',0,2,.6]]},
  turbo:{n:'Turbo whistle',k:[['low','Pitch at idle',400,6000,2000],['tone','Pitch at full boost',1500,14000,8000],['lag','Spin-up time',.05,3,.35],['hang','Whistle hang',.05,8,1.57],['early','Builds early',0,1,.6],['pure','Purity',0,1,.35]]},
  file:{n:'Recording',k:[['speed','Speed',.25,3,1],['mix','Shuffle',0,1,1]]}};
const EVEN=[1,.8,.95,1.06,.76,.98,.86,1.02];
// Firing patterns: how strong each cylinder is, and how early or late, as a share of the gap between firings
const PATTERNS={v8:['V8 rumble',i=>[EVEN[i&7],0]],even:['Perfectly even',()=>[1,0]],lumpy:['Lumpy idle',i=>[[1.3,.6,1.1,.5,1.35,.7,.95,.6][i&7],[0,.14,-.06,.16,0,.12,-.1,.14][i&7]]],lope:['Big cam lope',(i,n)=>[1+.6*Math.sin(TAU*i/n),.2*Math.sin(TAU*i/n+1)]],pairs:['Paired thump',i=>i&1?[.45,-.28]:[1.4,0]],gallop:['Gallop',i=>[[1.5,1.1,.7,.1][i&3],[0,-.15,-.3,0][i&3]]],miss:['One dead cylinder',(i,n)=>[i===n-2?0:EVEN[i&7],0]]};
const pattern=(k,n)=>Array.from({length:n},(_,i)=>{const [a,t]=PATTERNS[k][1](i,n);return {a:+a.toFixed(2),t:+t.toFixed(2)}});

class Layer{
  constructor(sr,seed){this.sr=sr;this.r=new Rng(seed*7919+13);this.p={};this.s1=this.s2=this.n1=this.n2=0;this.d=new Float32Array(Math.ceil(sr*.06));this.di=0;this.lp=0;this.env=1;this.st=0;this.gain=0;this.rms=.05;this.bq=[];for(let i=0;i<18;i++)this.bq.push(new Bq());this.wob=0;this.wt=0;this.ph=0;this.sp=0;this.alt=0;this.t=0;this.heads=null;this.swell=0;this.age=1e9;this.top=0;this.long=1;this.thr=0;this.hits=[];this.wait=[];this.skip=0;this.bend=1;this.slow=0;this.sto=0;this.stt=0;this.Df=0;this.sw=0;this.si=0;this.sm=0;this.sb=null;this.imp=0;this.g=400;this.tune=1}
  // hits due now
  due(){let v=0;for(let i=this.hits.length;i--;){const q=this.hits[i];if(q[0]--<=0){v+=q[1];this.hits.splice(i,1)}}return v}
  set(p){const d={};for(const [k,,,,v] of [...COMMON,...(KINDS[p.kind]?.k||[])])d[k]=v;this.p={...d,...p}}
  // a cylinder fires: this layer may skip it, split it, shift it or land a little off
  cue(c,last,a){const p=this.p;if(p.kind==='throb'){this.fire(c,last,a);if(++this.skip>=Math.round(p.every)){this.skip=0;this.age=0;this.top=1+p.loose*.35*this.r.n();this.long=1+p.loose*.2*this.r.n()}return}const q=p.cad|0,n=q>0?q+1:1;if(q<0&&this.skip++%(1-q))return;for(let i=0;i<n;i++){const w=((i/n+p.delay+p.vtime*.6*this.r.u())*this.g)|0;w<1?this.fire(c,last,a):this.wait.length<64&&this.wait.push([w,c,last,a])}}
  // one hit
  fire(c,last,a){const p=this.p,r=this.r,lo=p.lope??0,ls=p.loose??0;this.bend=2**(p.vpitch*r.n()*.35);this.swell=this.swell*.93+r.n()*.12;let h=a**lo;h*=1+ls*(.32*r.n()+.4*this.swell);if(last&&p.kind==='knock')h*=1+.45*lo;h=cl(h,0,2.8);if(p.kind==='tick')this.st+=h*(1+ls*.5*r.n());
    this.hit=h;this.hw=1+ls*.4*r.n();this.alt^=1;if(p.kind!=='tick')this.st+=h;
    if(p.kind==='knock'){this.cyl=c;this.tune=1+.05*Math.sin(c*2.4)+.02*ls*r.n();const m=3+(r.u()*3|0);for(let i=0;i<m;i++)this.hits.push([(i?r.u()*this.g*(.10+.22*ls):0)|0,h*(i?.25+.55*r.u():1)*(r.u()<.3?-1:1)])}
    if(p.kind==='gears')for(let i=0;i<4;i++)this.hits.push([(i+.25*r.w())*this.g/4+this.g*.1|0,(.45+.55*r.u())*(i&1?.7:1)])}
  block(e,n){const p=this.p,sr=this.sr,b=this.bq,g=this.g=e.gap,hz=e.m.air??.15;this.hz=hz;
    if((this.stt-=n/sr)<=0){this.stt=(.5+this.r.u())/p.dspeed;this.sto=cl(this.r.n(),-1.6,1.6)}this.slow+=(this.sto-this.slow)*(1-Math.exp(-n/sr*p.dspeed*3));
    const dr=p.drift*this.slow,base=2**((p.pitch+(e.m.pitch||0)+dr*2)/12),pr=base*this.bend;                                  // slow things, once a block
    const rev=e.rev,want=p.on===false?0:(p.vol)*(p.idle+(p.high-p.idle)*(p.kind==='turbo'?this.sp:rev))*(1+p.load*(e.load*1.6-.5*p.load*(1-e.load)))*10**(dr*.3)*(p.kind==='throb'?1:Math.max(.05,1+e.swing));this.to=Math.max(0,want);if(this.hits.length>80)this.hits.length=0;this.k=1-Math.exp(-n/sr/.04);
    b[0].set('hp',p.lowcut,.7,0,sr);b[1].set('lp',p.highcut,.7,0,sr);b[2].set('ls',130,1,p.bass,sr);b[3].set('pk',700,.6,p.mid,sr);b[4].set('hs',2800,1,p.treble,sr);
    if((this.wt-=n)<=0){this.wt=g*(1+this.r.u());this.wto=this.r.n()}this.wob+=(this.wto-this.wob)*(1-Math.exp(-n/(g*.8)));
    if(p.kind==='exhaust'){this.tau=cl(.2*g,40,150)*p.depth/pr;this.D=cl(sr*p.pipe*2/450/base,20,this.d.length-3);this.ed=Math.exp(-1/(g*.22));b[5].set('lp',(500+rev*1300+e.load*700)*pr,.6,0,sr);b[6].set('hp',120*pr,.6,0,sr)}
    if(p.kind==='throb'){const f=p.depth*pr;b[5].set('lp',f*1.5,1.1,0,sr);b[6].set('lp',f*2.2,.7,0,sr);b[7].set('pk',f,1.6,7,sr);b[8].set('hp',24,.7,0,sr);b[9].set('lp',f*5,.7,0,sr);this.age+=n;const T=Math.max(1,Math.round(p.every))*g*p.len*this.long,x=this.age/T,at=.06+.38*p.soft;this.tt=x>=1?0:this.top*(x<at?.5-.5*Math.cos(Math.PI*x/at):.5+.5*Math.cos(Math.PI*(x-at)/(1-at)));if(p.on!==false)e.pull+=(this.tt-p.len*.5)*p.surge*Math.min(1,p.vol*2)}
    if(p.kind==='sub'){const f=p.depth*pr;b[5].set('lp',f*1.25,.9,0,sr);b[6].set('lp',f*1.25,.7,0,sr);b[7].set('pk',f,1.4,8,sr);b[8].set('hp',20,.7,0,sr)}
    if(p.kind==='knock'){this.ed=Math.exp(-1/(g*.14));this.ik=1-Math.exp(-1/(sr*(.0007-.0006*p.sharp)));const F=[330,520,790,1130,1560,2150,2850,3700];for(let i=0;i<8;i++)b[5+i].set('bp',F[i]*this.tune*pr/p.size,4+i*1.5,0,sr);b[13].set('lp',900*pr/p.size,.9,0,sr);b[14].set('bp',1300*pr/p.size,.7,0,sr)}
    if(p.kind==='tick'){this.sd=Math.exp(-1/(sr*(.0022-.0018*p.sharp)));b[5].set('bp',p.tone*pr,1.6,0,sr);b[6].set('bp',p.tone*1.55*pr,2.2,0,sr)}
    if(p.kind==='gears'){this.ed=Math.exp(-1/(g*.2));b[5].set('bp',p.tone*pr,3.5,0,sr);b[6].set('bp',p.tone*2.13*pr,5,0,sr);b[7].set('bp',p.tone*.47*pr,2.5,0,sr)}
    if(p.kind==='turbo'){const t=rev**(1.45-1.5*Math.min(.9,p.early))*(.3+.7*e.load);this.sp+=(t-this.sp)*(1-Math.exp(-n/sr/(t>this.sp?p.lag:p.hang)))}   // spins up fast, coasts down slowly
    if(p.kind==='air'){const t=cl((rev-.05)/.75,0,1)*(.25+.75*e.load),l=t>this.sp?p.lag:p.lag*.55;this.sp+=(t-this.sp)*(l<=0?1:1-Math.exp(-n/sr/l))}
    if(p.kind==='air')b[5].set('bp',p.tone*(.6+this.sp*1.1)*base,.6,0,sr);
    if(p.kind==='turbo'){const f=Math.min((p.low+(p.tone-p.low)*this.sp)*(1+.0025*this.wob)*base,sr*.28);this.f=f;b[5].set('bp',f,22,0,sr);b[6].set('bp',f*1.503,26,0,sr);b[7].set('bp',f*.8,1.2,0,sr)}
    if(p.kind==='file'){this.sp1=p.speed*(e.m.beat||1);this.ratio=base/this.sp1;const f=e.files[p.file],set=f&&(f.loops[p.part||0]||f.loops[0]);if(set!==this.set_){this.set_=set;this.heads=null}
      if(set&&set.length){let i=0;while(i<set.length-2&&e.rpm>set[i+1].rpm)i++;const a=set[i],c=set[Math.min(i+1,set.length-1)],x=set.length<2||!a.rpm?0:cl((e.rpm-a.rpm)/(c.rpm-a.rpm||1),0,1);this.w=[[a,Math.cos(x*1.5708)],[c,set.length<2?0:Math.sin(x*1.5708)]];this.heads??=new Map()}else this.w=null}
  }
  // recordings: two read points that trade places at random, whole engine cycles apart, so the loop never shows
  head(l,e,step){let h=this.heads.get(l);const N=l.d.length;if(!h){h={a:this.r.u()*N*.5,b:0,x:0,left:this.r.u()*N*.4+2000};this.heads.set(l,h)}
    h.a+=step;if(h.a>=N)h.a-=N;const rd=q=>{const i=q|0;return l.d[i]+(l.d[i+1<N?i+1:0]-l.d[i])*(q-i)};
    if(h.x>0){h.b+=step;if(h.b>=N)h.b-=N;h.x-=1/2600;if(h.x<=0){h.x=0;h.a=h.b;h.left=(.25+this.r.u()*.7)*this.sr}else{const t=h.x;return rd(h.a)*Math.sqrt(t)+rd(h.b)*Math.sqrt(1-t)}}
    else if(this.p.mix>.01&&(h.left-=1)<=0){const cy=l.rpm?120/l.rpm*this.sr*(l.rate||1):0,k=cy?Math.max(1,Math.floor(N/cy)-1):0;if(k<2)h.left=1e9;else{h.b=(h.a+Math.round(1+this.r.u()*(k-1))*cy)%N;h.x=1}}
    return rd(h.a)}
  // moves the pitch without moving the beat: two taps slide through a short delay and take turns
  shift(v){const q=this.ratio,want=Math.abs(q-1)>.004?1:0;if(!want&&this.sm<.001)return v;const b=this.sb??=new Float32Array(this.sr*.12|0),N=b.length,W=N-4;b[this.si]=v;this.sw+=(1-q)/W;this.sw-=Math.floor(this.sw);this.sm+=(want-this.sm)*.0008;
    let o=0;for(let k=0;k<2;k++){const f=(this.sw+k*.5)%1,x=(this.si-1-f*W+2*N)%N,i=x|0;o+=(b[i]+(b[(i+1)%N]-b[i])*(x-i))*Math.sin(Math.PI*f)}this.si=(this.si+1)%N;return v+(o-v)*this.sm}
  tick(e,i){const p=this.p,r=this.r,b=this.bq;if(this.wait.length)for(let j=this.wait.length;j--;){const q=this.wait[j];if(--q[0]<=0){this.wait.splice(j,1);this.fire(q[1],q[2],q[3])}}const h=this.hit||0;this.hit=0;let v=0;
    switch(p.kind){
      case 'exhaust':{const t=this.tau*(this.hw||1),a=1/t,a2=a/2.6;this.s1+=h*2.7-this.s1*a;this.s2+=(this.s1-this.s2)*a;this.n1+=h*2.7-this.n1*a2;this.n2+=(this.n1-this.n2)*a2;const x=this.s2-.42*this.n2/2.6*1.6;
        this.Df+=(this.D-this.Df)*(this.Df?.0008:1);const D=this.Df,Di=D|0,N=this.d.length,y0=this.d[(this.di-Di+N)%N];let y=y0+(this.d[(this.di-Di-1+N)%N]-y0)*(D-Di);this.lp+=(y-this.lp)*.28;y=x-p.ring*this.lp;this.d[this.di]=y;this.di=(this.di+1)%this.d.length;
        this.env=this.env*this.ed+h*.5;const w=b[6].r(b[5].r(r.w()))*this.env*(.25+this.hz*2.5);v=y*(1-p.breath)*.8+w*p.breath*3.2;break}
      case 'sub':{const x=h*60*(1-p.half)+(this.alt?h*110*p.half:0);v=b[8].r(b[7].r(b[6].r(b[5].r(x))));break}
      case 'throb':{this.thr+=(this.tt-this.thr)*.004;const x=h*55+r.w()*p.breath*2.2;v=(b[8].r(b[7].r(b[6].r(b[5].r(x))))+b[9].r(r.w())*p.breath*.5)*.5;this.vn=v;break}
      case 'knock':{this.imp+=(this.due()*40-this.imp)*this.ik;this.env=this.env*this.ed+h;const x=this.imp;let q=0;for(let j=5;j<13;j++)q+=b[j].r(x);v=b[13].r(x)*(1-p.ring)*(.5+p.punch)*.9+q*p.ring*2.2+b[14].r(r.w())*this.env*this.hz*1.6;break}
      case 'tick':{this.st*=this.sd;const s=r.w()*this.st;v=b[5].r(s)*3+b[6].r(s)*2;break}
      case 'gears':{this.env=this.env*this.ed+h*.6;const x=this.due()*20+r.w()*this.hz*(1-p.punch+p.punch*this.env);v=b[5].r(x)+b[6].r(x)*.6+b[7].r(x)*.8;break}
      case 'air':v=b[5].r(r.w()*(1+.3*this.wob))*this.sp*3;break;
      case 'turbo':{const w=r.w();this.ph+=this.f/this.sr*(1+.0025*w);if(this.ph>1)this.ph-=1;v=((b[5].r(w)*5+b[6].r(w)*.25+b[7].r(w)*.35)*(1-p.pure)+Math.sin(TAU*this.ph)*.5*p.pure)*e.run;break}
      case 'file':if(this.w&&this.heads){for(const [l,g] of this.w)if(g>.003)v+=this.head(l,e,(l.rpm?e.rpm/l.rpm:1)*(l.rate||1)*this.sp1)*g;v=this.shift(v);v*=5}break}
    // keep each source at an even level so the sliders mean the same thing for all of them (not for the turbo and air, which come and go)
    if(p.kind!=='air'&&p.kind!=='turbo'&&p.kind!=='file'){this.rms+=(v*v-this.rms)*4e-5;v/=Math.sqrt(this.rms+1e-6);if(p.kind==='throb')v*=this.thr*1.7}
    v=b[1].r(b[0].r(v));if(p.bass)v=b[2].r(v);if(p.mid)v=b[3].r(v);if(p.treble)v=b[4].r(v);if(p.grit>.01){const k=1+p.grit*9;v=Math.tanh(v*k*.6)/(.6*Math.sqrt(k))}
    this.gain+=(this.to-this.gain)*this.k;return v*this.gain}
}

class Engine{
  constructor(sr){this.sr=sr;this.layers=[];this.files={};this.m={};this.rpm=0;this.tr=0;this.load=0;this.tl=0;this.f=0;this.next=.5;this.n=0;this.rng=new Rng(4711);this.hunt=0;this.run=0;this.b=[];for(let i=0;i<14;i++)this.b.push(new Bq());
    const ms=[29.7,37.1,41.1,43.7,31.3,38.9,42.7,45.1];this.cmb=ms.map(m=>({d:new Float32Array(sr*m/1000|0),i:0,l:0}));this.ap=[5,1.7,5.3,1.9].map(m=>({d:new Float32Array(sr*m/1000|0),i:0}));this.vol=0;this.peak=0;this.left=0}
  // settings: {idle,limit,cylinders,master:{...},layers:[...]}
  set(s){this.s=s;this.idle=s.idle||720;this.limit=s.limit||4120;this.cylN=s.cylinders||8;const n=this.cylN;this.pat=Array.from({length:n},(_,i)=>s.pat?.[i]||{a:EVEN[i&7],t:0});this.m={vol:.8,pitch:0,beat:1,jit:.022,bass:0,mid:0,treble:0,drive:.2,room:.25,width:.5,hunt:.4,air:.15,...s.master};
    while(this.layers.length>s.layers.length)this.layers.pop();s.layers.forEach((p,i)=>{if(!this.layers[i]||this.layers[i].p.kind!==p.kind)this.layers[i]=new Layer(this.sr,i+1);this.layers[i].set(p)})}
  go(rpm,load){this.tr=rpm;this.tl=load}
  // should any sum ever run away, start the layers afresh rather than fall silent
  fix(){this.resets=(this.resets||0)+1;this.layers.length=0;for(const q of this.b){q.x=q.y=0}this.set(this.s);for(const y of this.layers)y.block(this,64)}
  file(name,f){this.files[name]=f}
  process(L,R){const N=L.length,sr=this.sr,B=64,m=this.m;if(!this.s){L.fill(0);R.fill(0);return}
    for(let o=0;o<N;o+=B){const n=Math.min(B,N-o),dt=n/sr,near=(a,b,t)=>a+(b-a)*(1-Math.exp(-dt/t));
      this.hunt=near(this.hunt,this.rng.n(),.35);this.rpm=near(this.rpm,this.tr*(1+m.hunt*.02*this.hunt),.05);this.load=near(this.load,this.tl,.06);this.rev=cl((this.rpm-this.idle)/(this.limit-this.idle),0,1);
      this.run=near(this.run,cl((this.rpm-this.idle*.16)/(this.idle*.58),0,1),.03);this.vol=near(this.vol,m.vol*m.vol*this.run,.03);
      const hz=Math.max(this.rpm,40)/60*this.cylN/2*m.beat;this.gap=sr/hz;const solo=this.s.layers.some(l=>l.solo);this.swing=this.pull||0;this.pull=0;
      for(let i=0;i<this.layers.length;i++){const y=this.layers[i];y.p.on=this.s.layers[i].on!==false&&(!solo||!!this.s.layers[i].solo);y.block(this,n)}
      const b=this.b;b[0].set('ls',110,.8,m.bass,sr);b[1].set('pk',650,.6,m.mid,sr);b[2].set('hs',3000,.8,m.treble,sr);b[3].set('hp',38,.8,0,sr);b[4].set('lp',2600,.6,0,sr);b[5].set('hp',90,.6,0,sr);
      const kd=.6+m.drive*3,kn=Math.tanh(.5*kd)*2,step=hz/sr;
      for(let i=0;i<n;i++){
        this.f+=step;
        if(this.f>=this.next){const c=this.n%this.cylN,a=this.pat[c].a;for(const y of this.layers)y.cue(c,c===this.cylN-1,a);this.n++;this.next=this.n+.5+cl(this.pat[this.n%this.cylN].t,-.45,.45)+this.rng.n()*m.jit}
        let v=0;for(const y of this.layers)v+=y.tick(this,i);v*=.2;if(!(v<50&&v>-50)){this.fix();v=0}
        v=b[3].r(v);if(m.bass)v=b[0].r(v);if(m.mid)v=b[1].r(v);if(m.treble)v=b[2].r(v);
        v=Math.tanh(v*kd)/kn;
        // the space it is heard in: a small dull room, a little different in each ear
        let l=v,r=v;if(m.room>.01){const x=b[5].r(b[4].r(v));let a=0,c=0;for(let j=0;j<8;j++){const q=this.cmb[j],y=q.d[q.i];q.l+=(y-q.l)*.45;q.d[q.i]=x+q.l*.72;q.i=(q.i+1)%q.d.length;if(j<4)a+=y;else c+=y}
          for(let j=0;j<4;j++){const q=this.ap[j],y=q.d[q.i],z=j<2?a:c;q.d[q.i]=z+y*.5;q.i=(q.i+1)%q.d.length;if(j<2)a=y-z*.5;else c=y-z*.5}
          l+=(a+(c-a)*(.5-m.width/2))*m.room*.3;r+=(c+(a-c)*(.5-m.width/2))*m.room*.3}
        l=Math.tanh(l*this.vol*2)*.95;r=Math.tanh(r*this.vol*2)*.95;L[o+i]=l;R[o+i]=r;const k=Math.abs(l);if(k>this.peak)this.peak=k}
    }}
}
// Starting sounds. The first was fitted to a real 7.3 being revved, the second is the owner's own mix, "Close to the real 7.3" was fitted to steady-speed recordings; the rest are pushed for taste.
const PRESETS=[
 {"name":"7.3L revving clip match","idle":700,"limit":3600,"cylinders":8,"master":{"vol":0.7,"bass":-0.219,"mid":-1.781,"treble":-8.386,"drive":0.2,"room":0.5,"width":0.6,"hunt":0.5,"air":0.092,"beat":0.95,"jit":0.012},"layers":[{"kind":"sub","vol":0.178,"idle":1,"high":0.85,"load":0.5,"pitch":-5,"depth":40,"lope":0.7,"loose":0.35,"half":0.4},{"kind":"throb","vol":0.329,"idle":1,"high":0.97,"load":0.2,"bass":8.609,"dspeed":0.54,"every":8,"len":0.27,"soft":0.6,"depth":102.751,"breath":0.25,"surge":0.25,"loose":0.3},{"kind":"exhaust","vol":1.045,"idle":0.61,"high":0.787,"load":0.391,"bass":-0.392,"mid":-3.573,"treble":4.197,"grit":0.4,"pitch":0.1,"depth":0.728,"pipe":2.65,"ring":0.2,"lope":0.66,"loose":0.55,"breath":0.293},{"kind":"knock","vol":0.4,"idle":1.01,"high":0.722,"load":0.87,"bass":0,"mid":-8,"treble":14,"highcut":8527.707,"cad":0,"delay":0,"vtime":0.14,"vpitch":0.02,"dspeed":0.96,"sharp":0.9,"size":1.075,"ring":0.32,"lope":0.48,"loose":0.75,"punch":0.05},{"kind":"tick","vol":0.054,"idle":1,"high":0.6,"load":0.1,"tone":4200,"sharp":0.55,"lope":0.7,"loose":0.7},{"kind":"gears","vol":0.1,"idle":0.5,"high":1.1,"load":0.2,"highcut":2200,"tone":1100,"punch":0.6},{"kind":"air","vol":0.524,"idle":0,"high":1,"load":0.3,"tone":600,"lag":0.6},{"kind":"turbo","vol":0.769,"idle":0.89,"high":1.108,"load":0,"pure":0.4,"low":2000,"tone":8000,"lag":0.35,"hang":1.57,"early":0.6}]},
 {"name":"7.3L Turbo Diesel","idle":700,"limit":3600,"cylinders":8,"master":{"vol":0.7,"bass":4,"mid":0,"treble":-9,"drive":0.2,"room":0.5,"width":0.6,"hunt":0.5,"air":0.08,"beat":0.82,"jit":0.012},"layers":[{"kind":"sub","vol":0.14,"idle":1,"high":0.85,"load":0.5,"pitch":-5,"depth":62,"lope":0.7,"loose":0.35,"half":0.4},{"kind":"throb","vol":0.45,"idle":1,"high":0.97,"load":0.2,"bass":10,"dspeed":0.54,"every":8,"len":0.27,"soft":0.6,"depth":90,"breath":0.25,"surge":0.25,"loose":0.3},{"kind":"exhaust","vol":1.4,"idle":0.61,"high":0.16,"load":0.14,"bass":-1.5,"mid":4,"treble":-0.58,"grit":0.4,"pitch":0.1,"depth":1.06,"pipe":4.34,"ring":0.26,"lope":0.66,"loose":0.55,"breath":0.19},{"kind":"knock","vol":0.6,"idle":1.01,"high":0.51,"load":0.87,"bass":0,"mid":-4,"treble":1.4,"highcut":4147.86,"cad":0,"delay":0,"vtime":0.14,"vpitch":0.02,"dspeed":0.96,"sharp":0.46,"size":1.34,"ring":0.32,"lope":0.48,"loose":0.75,"punch":0.05},{"kind":"tick","vol":0.02,"idle":1,"high":0.6,"load":0.1,"tone":4200,"sharp":0.55,"lope":0.7,"loose":0.7},{"kind":"gears","vol":0.1,"idle":0.5,"high":1.1,"load":0.2,"highcut":2200,"tone":1100,"punch":0.6},{"kind":"air","vol":0.45,"idle":0,"high":1,"load":0.3,"tone":600,"lag":0.6},{"kind":"turbo","vol":1.1,"idle":0.89,"high":1.108,"load":0,"pure":0.4,"low":2000,"tone":8000,"lag":0.35,"hang":1.57,"early":0.6}]},
 {"name":"Deep and guttural","idle":700,"limit":3600,"cylinders":8,"master":{"vol":0.8,"bass":3,"mid":0,"treble":-3,"drive":0.3,"room":0.32,"width":0.6,"hunt":0.5,"air":0.1},"layers":[{"kind":"sub","vol":0.42,"idle":1,"high":0.6,"load":0.5,"depth":62,"half":0.4,"lope":0.7,"loose":0.35},{"kind":"throb","vol":0.4,"idle":1,"high":0.35,"load":0.2,"every":16,"len":0.6,"soft":0.6,"depth":62,"breath":0.25,"surge":0.25,"loose":0.3},{"kind":"exhaust","vol":1.4,"idle":0.9,"high":0.97,"load":0.8,"depth":1.5,"pipe":4.6,"ring":0.62,"lope":1,"loose":0.55,"breath":0.19,"grit":0.4,"mid":5,"treble":-0.58,"bass":2},{"kind":"knock","vol":0.5,"idle":1.05,"high":1.28,"load":0.35,"sharp":0.6,"size":1.35,"ring":0.5,"lope":1.1,"loose":0.6,"punch":0.38,"treble":5,"bass":0},{"kind":"tick","vol":0.03,"idle":1,"high":0.6,"load":0.1,"tone":4200,"sharp":0.55,"lope":0.7,"loose":0.7},{"kind":"gears","vol":0.06,"idle":0.5,"high":1.1,"load":0.2,"tone":1100,"punch":0.6},{"kind":"air","vol":0.45,"idle":0,"high":1,"load":0.3,"tone":600,"lag":0.6},{"kind":"turbo","vol":0.1,"idle":0.6,"high":1.1,"load":0}]},
 {"name":"Close to the real 7.3","idle":700,"limit":3600,"cylinders":8,"master":{"vol":0.8,"bass":0,"mid":0,"treble":0,"drive":0.15,"room":0.2,"width":0.6,"hunt":0.5,"air":0.3},"layers":[{"kind":"sub","vol":0.15,"idle":1,"high":0.6,"load":0.5,"depth":60,"half":0.4,"lope":0.7,"loose":0.35},{"kind":"throb","vol":0.18,"idle":1,"high":0.35,"load":0.2,"every":8,"len":0.6,"soft":0.6,"depth":62,"breath":0.25,"surge":0.25,"loose":0.3},{"kind":"exhaust","vol":1.15,"idle":0.9,"high":0.97,"load":0.8,"depth":1.09,"pipe":3.9,"ring":0.62,"lope":0.7,"loose":0.45,"breath":0.19,"grit":0.25,"mid":4.7,"treble":-0.58,"bass":-3.47},{"kind":"knock","vol":0.75,"idle":1.05,"high":1.28,"load":0.35,"sharp":0.8,"size":1.15,"ring":0.5,"lope":0.9,"loose":0.6,"punch":0.38,"treble":9,"bass":0},{"kind":"tick","vol":0.05,"idle":1,"high":0.6,"load":0.1,"tone":4200,"sharp":0.55,"lope":0.7,"loose":0.7},{"kind":"gears","vol":0.06,"idle":0.5,"high":1.1,"load":0.2,"tone":1100,"punch":0.6},{"kind":"air","vol":0.45,"idle":0,"high":1,"load":0.3,"tone":600,"lag":0.6},{"kind":"turbo","vol":0.16,"idle":0.6,"high":1.1,"load":0}]},
 {"name":"From the cab","idle":700,"limit":3600,"cylinders":8,"master":{"vol":0.8,"bass":4,"mid":0,"treble":-9,"drive":0.2,"room":0.5,"width":0.6,"hunt":0.5,"air":0.08},"layers":[{"kind":"sub","vol":0.5,"idle":1,"high":0.6,"load":0.5,"depth":62,"half":0.4,"lope":0.7,"loose":0.35},{"kind":"throb","vol":0.45,"idle":1,"high":0.35,"load":0.2,"every":16,"len":0.6,"soft":0.6,"depth":62,"breath":0.25,"surge":0.25,"loose":0.3},{"kind":"exhaust","vol":1.4,"idle":0.9,"high":0.97,"load":0.8,"depth":1.5,"pipe":4.6,"ring":0.62,"lope":1,"loose":0.55,"breath":0.19,"grit":0.4,"mid":4,"treble":-0.58,"bass":2},{"kind":"knock","vol":0.45,"idle":1.05,"high":1.28,"load":0.35,"sharp":0.5,"size":1.35,"ring":0.5,"lope":1.1,"loose":0.6,"punch":0.38,"treble":3,"bass":0,"highcut":2600},{"kind":"tick","vol":0.02,"idle":1,"high":0.6,"load":0.1,"tone":4200,"sharp":0.55,"lope":0.7,"loose":0.7},{"kind":"gears","vol":0.06,"idle":0.5,"high":1.1,"load":0.2,"tone":1100,"punch":0.6,"highcut":2200},{"kind":"air","vol":0.45,"idle":0,"high":1,"load":0.3,"tone":600,"lag":0.6},{"kind":"turbo","vol":0.1,"idle":0.6,"high":1.1,"load":0}]},
 {"name":"Straight pipe","idle":700,"limit":3600,"cylinders":8,"master":{"vol":0.8,"bass":2,"mid":0,"treble":0,"drive":0.5,"room":0.4,"width":0.6,"hunt":0.5,"air":0.25},"layers":[{"kind":"sub","vol":0.4,"idle":1,"high":0.6,"load":0.5,"depth":62,"half":0.55,"lope":0.7,"loose":0.35},{"kind":"throb","vol":0.3,"idle":1,"high":0.35,"load":0.2,"every":8,"len":0.6,"soft":0.6,"depth":62,"breath":0.25,"surge":0.25,"loose":0.3},{"kind":"exhaust","vol":1.7,"idle":0.9,"high":0.97,"load":0.8,"depth":1.5,"pipe":5.8,"ring":0.75,"lope":1,"loose":0.55,"breath":0.42,"grit":0.7,"mid":3,"treble":4,"bass":2},{"kind":"knock","vol":0.4,"idle":1.05,"high":1.28,"load":0.35,"sharp":0.7,"size":1.35,"ring":0.5,"lope":1.1,"loose":0.6,"punch":0.38,"treble":6,"bass":0},{"kind":"tick","vol":0.03,"idle":1,"high":0.6,"load":0.1,"tone":4200,"sharp":0.55,"lope":0.7,"loose":0.7},{"kind":"gears","vol":0.06,"idle":0.5,"high":1.1,"load":0.2,"tone":1100,"punch":0.6},{"kind":"air","vol":0.45,"idle":0,"high":1,"load":0.3,"tone":600,"lag":0.6},{"kind":"turbo","vol":0.3,"idle":0.6,"high":1.1,"load":0}]},
 {"name":"Rough old diesel","idle":620,"limit":3600,"cylinders":8,"master":{"vol":0.8,"bass":2,"mid":0,"treble":0,"drive":0.15,"room":0.2,"width":0.6,"hunt":1,"air":0.3},"layers":[{"kind":"sub","vol":0.35,"idle":1,"high":0.6,"load":0.5,"depth":58,"half":0.4,"lope":0.7,"loose":0.35},{"kind":"throb","vol":0.4,"idle":1,"high":0.35,"load":0.2,"every":12,"len":0.6,"soft":0.6,"depth":62,"breath":0.25,"surge":0.25,"loose":0.3},{"kind":"exhaust","vol":1.15,"idle":0.9,"high":0.97,"load":0.8,"depth":1.09,"pipe":3.9,"ring":0.62,"lope":1.4,"loose":0.9,"breath":0.19,"grit":0.25,"mid":4.7,"treble":-0.58,"bass":-3.47},{"kind":"knock","vol":0.95,"idle":1.05,"high":1.28,"load":0.35,"sharp":0.8,"size":1.15,"ring":0.5,"lope":1.4,"loose":0.9,"punch":0.6,"treble":7,"bass":0},{"kind":"tick","vol":0.1,"idle":1,"high":0.6,"load":0.1,"tone":4200,"sharp":0.55,"lope":0.7,"loose":0.7},{"kind":"gears","vol":0.06,"idle":0.5,"high":1.1,"load":0.2,"tone":1100,"punch":0.6},{"kind":"air","vol":0.45,"idle":0,"high":1,"load":0.3,"tone":600,"lag":0.6},{"kind":"turbo","vol":0,"idle":0.6,"high":1.1,"load":0}]}];
const START=PRESETS[0];
// How a recording's true revs are found: the spacing at which one engine cycle best matches the next
function trueRpm(d,sr,guess){const n=Math.min(d.length>>1,sr*2|0),lo=sr*120/(guess*1.2)|0,hi=Math.min(sr*120/(guess*.84)|0,d.length-n-1);if(hi<=lo)return guess;let best=0,at=0;const sc=(k,st)=>{let c=0,e=1e-9;for(let i=0;i<n;i+=st){c+=d[i]*d[i+k];e+=d[i+k]*d[i+k]}return c/Math.sqrt(e)};for(let k=lo;k<hi;k+=4){const c=sc(k,7);if(c>best){best=c;at=k}}best=0;const c0=at;for(let k=c0-6;k<=c0+6;k++){const c=sc(k,2);if(c>best){best=c;at=k}}return at?sr*120/at:guess}
root.EngineLab={Engine,PATTERNS,pattern,KINDS,COMMON,START,PRESETS,trueRpm,Bq,src:'('+lab+')(globalThis)'};
if(typeof registerProcessor==='function')registerProcessor('engine-lab',class extends AudioWorkletProcessor{constructor(){super();this.e=new Engine(sampleRate);this.c=0;this.port.onmessage=({data:d})=>{if(d.set)this.e.set(d.set);if(d.go)this.e.go(...d.go);if(d.file)this.e.file(d.file,d.data)}}process(i,o){const [L,R]=o[0];this.e.process(L,R||L);if(++this.c%8===0){this.port.postMessage(this.e.peak);this.e.peak=0}return true}});
})(typeof globalThis!=='undefined'?globalThis:self);

// A .gls holds engine then exhaust loops, each followed by tables this skips
function readGls(buf){const v=new DataView(buf),L=buf.byteLength,I=p=>v.getInt32(p,true),F=p=>v.getFloat32(p,true);
  if(L<100||I(0)!==0x676c7320)throw Error('not an engine sample file');const rate=I(12),n1=I(48),n2=I(52),out=[[],[]];if(rate<8000||rate>96000||n1<0||n1>64||n2<0||n2>64)throw Error('not an engine sample file');
  const head=q=>{const g=F(q),lo=F(q+4),hi=F(q+8),own=F(q+12),n=I(q+24);return g>.05&&g<20&&lo>200&&lo<20000&&hi>=lo&&hi<20000&&own>=lo-1&&own<=hi+1&&n>1000&&I(q+28)===n*2&&q+32+n*2<=L};
  let p=56;for(let k=0;k<n1+n2;k++){while(p+32<=L&&!head(p))p++;if(p+32>L)break;const g=F(p),n=I(p+24),s=new Float32Array(n);for(let i=0;i<n;i++)s[i]=v.getInt16(p+32+i*2,true)/32768*g;out[k<n1?0:1].push([F(p+12)*44100/rate,s]);p+=32+n*2}return out}

// ---------- the truck's engine, as the dash uses it ----------
const {Engine:LabEngine,KINDS:LAB_KINDS,COMMON:LAB_COMMON,PRESETS:LAB_SOUNDS,trueRpm}=EngineLab, BUILT_IN=LAB_SOUNDS[1];
// a sound copied from the Engine Sound Lab, checked before use; recordings are left out because only the lab holds them
function tidySound(s){if(!s||!Array.isArray(s.layers)||!s.layers.length||s.layers.length>24)return null;const num=(v,a,b,d)=>Math.min(b,Math.max(a,Number.isFinite(+v)?+v:d)),M={bass:[-12,14,0],mid:[-12,12,0],treble:[-18,12,0],drive:[0,1,.2],room:[0,1,.25],width:[0,1,.5],hunt:[0,1,.4],air:[0,1,.15],pitch:[-12,12,0],beat:[.25,2,1],jit:[0,.2,.022]};
  const layers=s.layers.filter(l=>l&&l.kind!=='file'&&Object.hasOwn(LAB_KINDS,l.kind)&&l.on!==false).map(l=>{const o={kind:l.kind};for(const [k,,a,b,d] of [...LAB_COMMON,...LAB_KINDS[l.kind].k])if(l[k]!==undefined)o[k]=num(l[k],a,b,d);return o});if(!layers.length)return null;
  const o={name:String(s.name||'Your sound').slice(0,60),idle:num(s.idle,450,1200,700),limit:num(s.limit,2000,8000,3600),cylinders:Math.round(num(s.cylinders,3,12,8)),master:{},layers};for(const k in M)if(s.master?.[k]!==undefined)o.master[k]=num(s.master[k],...M[k]);
  if(Array.isArray(s.pat))o.pat=s.pat.slice(0,12).map(p=>({a:num(p?.a,0,2,1),t:num(p?.t,-.45,.45,0)}));return o}
// the player's settings laid over the sound: volume, turbo, where you sit, and their own recordings if they have some
function truckSound(sound,bank,o){const s=JSON.parse(JSON.stringify(sound||BUILT_IN)),m=s.master;m.vol=o.vol;if(o.seat==='out'){m.treble=(m.treble||0)+8;m.bass=(m.bass||0)-2;m.room=(m.room??.25)*.5;for(const l of s.layers)if(l.highcut)l.highcut*=1.8}
  for(const l of s.layers)if(l.kind==='turbo')l.vol*=o.turbo/.6;
  if(bank){s.layers=s.layers.filter(l=>['sub','throb','air','turbo'].includes(l.kind));if(bank.bay.length)s.layers.push({kind:'file',file:'bay',vol:.7});if(bank.pipe.length)s.layers.push({kind:'file',file:'pipe',vol:1,bass:3})}return s}
function bankFiles(bank,sr){if(!bank)return [];const all=[...bank.bay,...bank.pipe],loud=d=>Math.sqrt(d.reduce((a,v)=>a+v*v,0)/d.length)||1e-6,k=.2/Math.max(...all.map(l=>loud(l[1])));return ['bay','pipe'].filter(n=>bank[n].length).map(n=>[n,{loops:[bank[n].map(([r,d])=>({rpm:trueRpm(d,44100,r),rate:44100/sr,d:d.map(v=>v*k)})).sort((a,b)=>a.rpm-b.rpm)]}])}
function DieselSound(ctx,out,bank=null,sound=null){let node=null,eng=null,last='',opts={vol:0,turbo:.6,seat:'cab'},pos=[0,0];
  const send=m=>{if(eng){if(m.set)eng.set(m.set);if(m.go)eng.go(...m.go);if(m.file)eng.file(m.file,m.data)}else node?.port.postMessage(m)};
  const files=()=>{for(const [file,data] of bankFiles(bank,ctx.sampleRate))send({file,data})}, push=()=>{last=JSON.stringify([opts.vol,opts.turbo,opts.seat]);send({set:truckSound(sound,bank,opts)})};
  (async()=>{const url=()=>URL.createObjectURL(new Blob([EngineLab.src],{type:'text/javascript'}));
    if(ctx.audioWorklet)try{await Promise.race([ctx.audioWorklet.addModule(url()),new Promise((_,n)=>setTimeout(()=>n(Error('slow')),4000))]);node=new AudioWorkletNode(ctx,'engine-lab',{numberOfInputs:0,outputChannelCount:[2]})}catch{node=null}
    if(!node){eng=new LabEngine(ctx.sampleRate);node=ctx.createScriptProcessor(2048,0,2);node.onaudioprocess=e=>eng.process(e.outputBuffer.getChannelData(0),e.outputBuffer.getChannelData(1))}
    node.connect(out);files();push();send({go:pos})})();
  return {use(b,s){bank=b;sound=s;files();push()},set(rpm,load,o){opts={vol:o.vol,turbo:o.turbo,seat:o.seat};if(JSON.stringify([o.vol,o.turbo,o.seat])!==last)push();pos=[rpm,load];send({go:pos})}}}
// the same engine worked out ahead of time, as samples
function renderTruck(seconds,at,o,bank,sound,sr=44100){const e=new LabEngine(sr),n=seconds*sr|0,L=new Float32Array(n),R=new Float32Array(n);for(const [f,d] of bankFiles(bank,sr))e.file(f,d);e.set(truckSound(sound,bank,o));for(let i=0;i<n;i+=1470){e.go(...at(i/sr));e.process(L.subarray(i,i+1470),R.subarray(i,i+1470))}return [L,R]}
