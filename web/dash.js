{
// ================= settings =================
const COLORS={green:['Factory green','#0fd890'],ice:['Ice blue','#4fc3ff'],white:['White','#f2f5ff'],red:['Red','#ff3b30'],amber:['Amber','#ffab2e'],purple:['Purple','#b07bff']};
const LCD=['Odometer','Trip','Speed','Height over ground','Heading','Quantum time left','Countermeasures','Quantum distance left'];
const LAMPS=[ // id, name, colour, default source
  ['belt','Safety belt','#ff3a2c','prox'],['check','Check engine','#ffa31a','thr'],['over','Overdrive','#ffa31a','overdrive'],['abs','Antilock brakes','#ffa31a','gsafe'],['brake','Brake','#ff3a2c','gear'],
  ['batt','Charging system','#ff3a2c','pwr'],['beam','High beam','#3f86ff','lights'],['lturn','Left turn signal','#35f06a','left'],['spare','Left column, middle','#ff3a2c','misl'],
  ['airbag','Airbag','#ff3a2c','hit'],['low','Low range','#ffa31a','scm'],['four','4x4','#ffa31a','decoup'],['rturn','Right turn signal','#35f06a','right']];
const SLOTS=['Top left','Top right','Bottom left','Bottom right'];
const DEF=()=>({on:true,color:'green',dim:.9,cabin:.5,follow:false,g:[...PRESETS.mix.g],t:'rpm',labels:'truck',units:'auto',scale:'fit',quantum:'peg',tops:{},sound:false,vol:.8,turbo:.6,seat:'cab',lcd:0,overlay:false,dock:'auto',size:1,fps:60,lamps:Object.fromEntries(LAMPS.map(l=>[l[0],l[3]])),odo:123406.7e3,trip:0});
let C=DEF(); const KEY='truckdash1';
try{const s=JSON.parse(localStorage.getItem(KEY)||'{}');C={...C,...s,lamps:{...C.lamps,...s.lamps}};C.size=clamp(+C.size||1,.3,1);
  if(!Array.isArray(C.g)||C.g.length!==4||C.g.some(k=>!G[k]))C.g=DEF().g; if(!T[C.t])C.t='rpm'; if(!COLORS[C.color])C.color='green'; for(const k in C.lamps)if(!L[C.lamps[k]])C.lamps[k]='off';if(!C.tops||typeof C.tops!=='object')C.tops={}}catch{}
const save=()=>{try{localStorage.setItem(KEY,JSON.stringify(C))}catch{}};
const $=i=>document.getElementById(i), LIVE=document.documentElement.dataset.bridge==='1', CALM=matchMedia('(prefers-reduced-motion:reduce)').matches;

// ================= three.js scene =================
const stage=$('stage');
const R=new THREE.WebGLRenderer({antialias:true,alpha:true,powerPreference:'low-power'});
R.setPixelRatio(Math.min(devicePixelRatio,2)); R.shadowMap.enabled=true; R.shadowMap.type=THREE.PCFSoftShadowMap; stage.append(R.domElement);
const scene=new THREE.Scene(), cam=new THREE.PerspectiveCamera(15,2,10,900);
const add=(m,x=0,y=0,z=0,p=scene)=>{m.position.set(x,y,z);p.add(m);return m};
const W=48,H=13.4,PX=100;
const canvas=(w,h)=>{const c=document.createElement('canvas');c.width=w;c.height=h;return c};
const tex=(c,srgb=true)=>{const t=new THREE.CanvasTexture(c);if(srgb)t.colorSpace=THREE.SRGBColorSpace;t.anisotropy=8;return t};

// vinyl grain
const gc=canvas(256,256),gx=gc.getContext('2d'); gx.fillStyle='#808080';gx.fillRect(0,0,256,256);
for(let i=0;i<5200;i++){const v=90+Math.random()*90|0;gx.fillStyle=`rgba(${v},${v},${v},.5)`;gx.beginPath();gx.ellipse(Math.random()*256,Math.random()*256,1+Math.random()*2.4,.8+Math.random()*1.6,Math.random()*3,0,7);gx.fill()}
const grain=tex(gc,false); grain.wrapS=grain.wrapT=THREE.RepeatWrapping; grain.repeat.set(.16,.16);
const vinyl=(c,r=.78,b=.9)=>new THREE.MeshStandardMaterial({color:c,roughness:r,bumpMap:grain,bumpScale:b*4});
const M={hood:vinyl('#34373a'),dash:vinyl('#2b2e31'),bezel:new THREE.MeshStandardMaterial({color:'#17191a',roughness:.5}),gloss:new THREE.MeshStandardMaterial({color:'#101112',roughness:.28}),
  needle:new THREE.MeshStandardMaterial({color:'#f4f1ea',roughness:.45,emissive:'#fff4e2',emissiveIntensity:0}),hub:new THREE.MeshStandardMaterial({color:'#1a1b1c',roughness:.42})};
const rr=(s,x,y,w,h,r)=>{s.moveTo(x+r,y);s.lineTo(x+w-r,y);s.quadraticCurveTo(x+w,y,x+w,y+r);s.lineTo(x+w,y+h-r);s.quadraticCurveTo(x+w,y+h,x+w-r,y+h);s.lineTo(x+r,y+h);s.quadraticCurveTo(x,y+h,x,y+h-r);s.lineTo(x,y+r);s.quadraticCurveTo(x,y,x+r,y);return s};
const solid=(shape,depth,bevel,mat,seg=4)=>{const m=new THREE.Mesh(new THREE.ExtrudeGeometry(shape,{depth,bevelEnabled:bevel>0,bevelSize:bevel,bevelThickness:bevel,bevelSegments:seg,curveSegments:40}),mat);m.castShadow=m.receiveShadow=true;return m};
const box=(w,h,d,r,mat)=>solid(rr(new THREE.Shape(),-w/2,-h/2,w,h,r),d,.12,mat);

// housing: one opening, one flat panel end to end, indicators stacked at each end of it
const WIN=[[-23.75,47.5]], COL=21.4, CELL=[4.75,2.1,-.55], KY=-3.95;
const bz=rr(new THREE.Shape(),-24.6,-7.1,49.2,14.3,1.5);
bz.holes.push(rr(new THREE.Path(),-23.75,-6.3,47.5,12.7,.9));
add(solid(bz,1.7,.16,M.bezel,5),0,0,.05);
// slim visor: stands proud of the rim so the panel sits tucked under it
const vis=(q,o)=>{const X=24.9+o,t=7.05+o,b=-7.1-o,c=1.7+o;q.moveTo(-X+c,b);q.quadraticCurveTo(-X,b,-X,b+c);q.lineTo(-X,t-c);q.quadraticCurveTo(-X,t,-X+c,t+.12);q.quadraticCurveTo(0,t+1.05,X-c,t+.12);q.quadraticCurveTo(X,t,X,t-c);q.lineTo(X,b+c);q.quadraticCurveTo(X,b,X-c,b);q.closePath();return q};
const hs=vis(new THREE.Shape(),.42); hs.holes.push(new THREE.Path(vis(new THREE.Shape(),-.12).getPoints(24).reverse())); // a hole must wind the other way
const hood=add(solid(hs,3.1,.3,M.hood,8),0,0,-.3);
add(new THREE.Mesh(new THREE.ShapeGeometry(vis(new THREE.Shape(),.35),24),new THREE.MeshBasicMaterial({color:'#070808',side:THREE.DoubleSide})),0,0,-.2);
// dash behind the housing (hidden in overlay mode)
const wide=new THREE.Group(); scene.add(wide);
add(new THREE.Mesh(new THREE.PlaneGeometry(900,900),M.dash),0,0,-1.4,wide).receiveShadow=true;
const vg=canvas(8,256),vx=vg.getContext('2d'),vq=vx.createLinearGradient(0,0,0,256);vq.addColorStop(0,'rgba(5,6,8,.94)');vq.addColorStop(.45,'rgba(5,6,8,.9)');vq.addColorStop(.5,'rgba(5,6,8,.12)');vq.addColorStop(.55,'rgba(5,6,8,.9)');vq.addColorStop(1,'rgba(5,6,8,.94)');vx.fillStyle=vq;vx.fillRect(0,0,8,256);
add(new THREE.Mesh(new THREE.PlaneGeometry(900,900),new THREE.MeshBasicMaterial({map:tex(vg),transparent:true,depthWrite:false})),0,0,-1.3,wide);
const POD=[[-COL,['lturn','spare','airbag']],[COL,['rturn','low','four']]];

// ---- lights ----
const hemi=new THREE.HemisphereLight('#dfe9f5','#3a3632',1); scene.add(hemi);
const sun=new THREE.DirectionalLight('#fff3e2',2); sun.position.set(-13,22,44); sun.castShadow=true; sun.shadow.mapSize.set(2048,2048); sun.shadow.radius=5; sun.shadow.bias=-.0006; sun.shadow.normalBias=.04;
Object.assign(sun.shadow.camera,{left:-28,right:28,top:14,bottom:-13,near:10,far:90}); scene.add(sun);
const top=new THREE.DirectionalLight('#dce9ff',.9); top.position.set(6,40,10); scene.add(top);
const fill=new THREE.DirectionalLight('#9fc0e8',.5); fill.position.set(22,2,30); scene.add(fill);
const glow=[-15.7,-10.1,0,12.9].map(x=>add(new THREE.PointLight('#fff',0,13,1.8),x,0,2.4));

// ================= printed face =================
const XX=x=>(x+W/2)*PX, YY=y=>(H/2-y)*PX, D2=Math.PI/180;
const dayC=canvas(W*PX,H*PX), litC=canvas(W*PX,H*PX), dayT=tex(dayC), litT=tex(litC);
const faceM=new THREE.MeshStandardMaterial({map:dayT,emissiveMap:litT,emissive:'#fff',emissiveIntensity:1,roughness:.62});
const plate=add(new THREE.Mesh(new THREE.PlaneGeometry(W,H),faceM),0,0,.03); plate.receiveShadow=true;
const SP={x:0,y:.2,r:4.25,a0:206,a1:-26}, TC={x:12.9,y:.75,r:3.25,a0:214,a1:-25};
const SM=[[-15.7,4.95,-1],[-10.1,4.95,-1],[-15.7,-4.85,1],[-10.1,-4.85,1]], SK=.82, SR=4.2*SK, SW=31; // small dials, 82% size
const smA=(d,v)=>d<0?270-SW+2*SW*v:90+SW-2*SW*v;
const mph=()=>C.units==='mph'||(C.units==='auto'&&S.ground);
// ---- speedometer scale: fitted to the ship. The game sends no top speed, so it is learned per ship and mode (m/s). ----
const STEPS=[5,10,15,20,25,30,40,50,60,75,100,120,150,200,250,300,400,500,750,1000], fitStep=v=>STEPS.find(q=>q*9>=v)||1000;
const dialS={step:10,unit:'M/S',key:''}; let topKey='',over=0,held=0,heldAt=0;
const lightDial=()=>S.qt===4&&C.quantum==='light', pegged=()=>S.qt===4&&C.quantum==='peg', jumpHigh=k=>pegged()&&S.seated&&S.power&&/^(oil|volt|temp)/.test(k);   // in a jump oil, volts and temperature go hard over; fuel stays true
function rescale(dt){
  const u=mph()?2.236936:1, key=S.seated?`${S.ship||'?'}|${S.ground?'G':S.mode===1?'NAV':'SCM'}`:topKey, sp=S.speed||0, jump=S.qt===4||S.qt===5;
  const base=/G$/.test(key)?40:/NAV$/.test(key)?1350:270;            // scale used until this ship's top speed is known
  const full=()=>{const t=C.tops[key];return C.scale==='step'?10:fitStep((t?t.v*1.03:base)*u)};
  if(key!==topKey){topKey=key;held=0;over=sp*u>full()*9?12:0}       // slowing down out of NAV must not count as SCM speed
  if(over>0)over=sp*u<=full()*9?0:over-dt;
  else if(S.seated&&!jump&&sp<5000){const t=C.tops[key];
    if(sp>(t?t.v:base)*1.002)C.tops[key]={v:sp};                      // faster than anything seen: grow at once
    else if(!t){held=Math.abs(sp-heldAt)<sp*.004&&sp>base*.5?held+dt:0;heldAt=held?heldAt:sp;if(held>4)C.tops[key]={v:sp}}} // steady at speed: shrink to fit
  const light=lightDial(), step=light?.1:full(), unit=light?'C':mph()?'MPH':'M/S';
  if(step!==dialS.step||unit!==dialS.unit){dialS.step=step;dialS.unit=unit;printFace()}
}
function print(ctx,lit){
  const c=k=>lit?({m:COLORS[C.color][1],w:'#eef2f0',o:'#ff7a2a',r:'#ff2f25',y:'#ffd92e'})[k]:({m:'#dfe5e1',w:'#b9bfbc',o:'#e0682a',r:'#cf3328',y:'#d8b52c'})[k];
  const P=(x,y,r,a)=>[XX(x+r*Math.cos(a*D2)),YY(y+r*Math.sin(a*D2))];
  const line=(p,q,w,k)=>{ctx.strokeStyle=c(k);ctx.lineWidth=w*PX;ctx.beginPath();ctx.moveTo(...p);ctx.lineTo(...q);ctx.stroke()};
  const arc=(x,y,r,a,b,w,k)=>{ctx.strokeStyle=c(k);ctx.lineWidth=w*PX;ctx.beginPath();ctx.arc(XX(x),YY(y),r*PX,-a*D2,-b*D2,b>a);ctx.stroke()};
  const txt=(s,x,y,h,k)=>{ctx.fillStyle=c(k);ctx.font=`${h*PX}px Michroma,sans-serif`;ctx.textAlign='center';ctx.textBaseline='middle';ctx.fillText(s,XX(x),YY(y))};
  const curved=(s,x,y,r,mid,h,d,k)=>{ctx.fillStyle=c(k);ctx.font=`${h*PX}px Michroma,sans-serif`;ctx.textAlign='center';ctx.textBaseline='middle';
    const w=[...s].map(ch=>ctx.measureText(ch).width/PX+.045),tot=w.reduce((a,b)=>a+b);let u=-tot/2;
    [...s].forEach((ch,i)=>{const off=(u+w[i]/2)/r/D2;u+=w[i];const a=d<0?mid+off:mid-off;ctx.save();ctx.translate(...P(x,y,r,a));ctx.rotate((d<0?270-a:90-a)*D2*(1));ctx.fillText(ch,0,0);ctx.restore()})};
  const dial=(q,n,step,minor,fmt,k0)=>{const A=v=>q.a0+(q.a1-q.a0)*v/n;
    arc(q.x,q.y,q.r,q.a0,q.a1,.055,'m');
    for(let i=0;i*minor<=n+1e-6;i++){const v=i*minor,maj=Math.abs(v/step-Math.round(v/step))<1e-6,a=A(v);line(P(q.x,q.y,q.r,a),P(q.x,q.y,q.r-(maj?.42:.27),a),maj?.13:.06,maj?'o':'m');
      if(maj){const rr=q.r+(k0.g||.62);const w=String(fmt(v));txt(w,q.x+rr*Math.cos(a*D2)*(k0.fit?1.03+w.length*.015:1.06),q.y+rr*Math.sin(a*D2),k0.fit?[.5,.5,.5,.42,.36][w.length]||.34:k0.h||.5,'m')}}return A};
  // speedometer: outer scale, km/h inside
  const st=dialS.step, top=st*9, lt=dialS.unit==='C', ratio=dialS.unit==='MPH'?1.609344:3.6, A=dial(SP,top,st,st/2,v=>lt?(v?v.toFixed(1).replace('0.','.'):'0'):Math.round(v),{fit:1});
  if(!lt){const inn=[10,20,50,100,200,500,1000,2000,5000,10000].find(q=>top*ratio/q<=7.5)||20000;
    for(let i=0;i*inn/2<=top*ratio;i++){const v=i*inn/2,a=A(v/ratio);line(P(SP.x,SP.y,3.42,a),P(SP.x,SP.y,3.2,a),.06,'w');if(i&&i%2===0&&v<top*ratio-inn*.4)txt(v,SP.x+2.72*Math.cos(a*D2)*1.03,SP.y+2.72*Math.sin(a*D2),v>=1000?.22:.27,'w')}}
  txt(dialS.unit,SP.x,SP.y+1.75,.48,'m'); txt(lt?'x LIGHT':'km/h',SP.x,SP.y+1.18,lt?.26:.32,'w');
  txt('RESET',SP.x-5.35,4.02,.27,'m'); txt('SELECT',SP.x+5.3,4.02,.27,'m');
  // right dial
  const t=T[C.t], B=dial(TC,t.max,t.step,t.minor,v=>v,{g:.5,h:.42});
  arc(TC.x,TC.y,TC.r-.2,B(t.y[0]),B(t.y[1]),.16,'y'); arc(TC.x,TC.y,TC.r-.2,B(t.r[0]),B(t.r[1]),.16,'r');
  txt(t.t,TC.x,TC.y+1.35,.36,'m'); t.sub.forEach((s,i)=>txt(s,TC.x,TC.y-1.75-i*.46,i?.27:.34,'w'));
  // small gauges
  SM.forEach(([x,y,d],i)=>{const g=G[C.g[i]], a=v=>smA(d,v), pt=(r,v)=>P(x,y,r,a(v));
    arc(x,y,SR,a(0),a(1),.05,'m');
    line(pt(SR-.07,0),pt(SR+.3,0),.25,g.low?'r':'m'); line(pt(SR-.07,1),pt(SR+.3,1),.25,g.high?'r':'m');
    if(g.face==='oil'||g.face==='volt'||g.face==='temp'){curved('NORMAL',x,y,SR-.29,d<0?270:90,.25,d,'m');for(const v of [.2,.8])line(pt(SR-.42,v),pt(SR,v),.05,'m')}
    else for(const v of [.25,.5,.75])line(pt(SR-(v===.5?.5:.32),v),pt(SR,v),.1,v===.5?'m':'m');
    const ly=y+d*2.25; txt(g.lo,x-1.95,ly,.43,'m'); txt(g.hi,x+1.95,ly,.43,'m');
    const iy=y+d*2.12; if(g.face&&C.labels!=='ship') icon(ctx,g.face,XX(x),YY(iy),PX*.43,c('w'),c('o')); else txt(g.w||g.t,x,iy,.31,'w');
  });
}
function icon(x,k,cx,cy,u,col,col2='#ff7a2a'){ // u = half-height in px
  x.save();x.translate(cx,cy);x.scale(u/50,u/50);x.strokeStyle=x.fillStyle=col;x.lineWidth=8;x.lineJoin=x.lineCap='round';
  const l=(...p)=>{x.beginPath();p.forEach((q,i)=>i%2||x[i?'lineTo':'moveTo'](q,p[i+1]));x.stroke()}, t=(s,h,y=0)=>{x.font=`600 ${h*1.35}px Barlow,sans-serif`;x.textAlign='center';x.textBaseline='middle';x.fillText(s,0,y)}, ci=(a,b,r,f)=>{x.beginPath();x.arc(a,b,r,0,7);f?x.fill():x.stroke()};
  const I={
    oil(){x.beginPath();x.moveTo(-42,-10);x.lineTo(-30,26);x.lineTo(28,26);x.lineTo(70,-16);x.lineTo(58,-20);x.lineTo(28,-2);x.lineTo(-20,-10);x.closePath();x.fill();l(-42,-10,-62,-18,-58,8,-36,14);l(-4,-12,-4,-24);l(-18,-26,10,-26);ci(74,8,6,1)},
    volt(){x.strokeRect(-55,-24,110,58);l(-40,-26,-40,-38,-22,-38,-22,-26);l(40,-26,40,-38,22,-38,22,-26);l(-38,4,-16,4);l(16,4,38,4);l(27,-7,27,15)},
    temp(){l(0,-46,0,14);ci(0,20,10,1);l(4,-36,20,-36);l(4,-18,20,-18);for(const s of [-1,1]){x.beginPath();x.moveTo(s*24,20);x.quadraticCurveTo(s*36,8,s*48,20);x.quadraticCurveTo(s*58,30,s*68,20);x.stroke()}l(-60,44,-30,44);l(-14,44,14,44);l(30,44,60,44)},
    fuel(){x.fillRect(-26,-44,46,88);x.save();x.globalCompositeOperation='destination-out';x.fillRect(-18,-34,30,24);x.restore();l(22,-18,38,-6,38,26,48,26,48,-14,34,-34);x.fillStyle=col2;x.beginPath();x.moveTo(-40,-22);x.lineTo(-76,2);x.lineTo(-40,26);x.fill()},
    beam(){x.beginPath();x.moveTo(4,-36);x.quadraticCurveTo(58,-30,58,0);x.quadraticCurveTo(58,30,4,36);x.closePath();x.stroke();for(const y of [-27,-9,9,27])l(-60,y,-14,y)},
    batt(){I.volt()}, belt(){ci(0,-34,12,1);x.beginPath();x.moveTo(-20,-14);x.lineTo(20,-14);x.lineTo(26,46);x.lineTo(-26,46);x.closePath();x.fill();x.save();x.globalCompositeOperation='destination-out';l(18,-16,-24,38);x.restore();l(36,-30,-40,60)},
    check(){t('CHECK',34,-22);t('ENGINE',34,24)}, brake(){t('BRAKE',32,-34);ci(0,16,22);x.lineWidth=7;l(0,5,0,18);ci(0,27,3,1);x.beginPath();x.arc(0,16,34,2.4,3.9);x.stroke();x.beginPath();x.arc(0,16,34,-.75,.75);x.stroke()},
    abs(){ci(0,0,36);x.beginPath();x.arc(0,0,50,2.4,3.9);x.stroke();x.beginPath();x.arc(0,0,50,-.75,.75);x.stroke();t('ABS',22,1)},
    lturn(){x.beginPath();x.moveTo(-52,0);x.lineTo(-4,-40);x.lineTo(-4,-17);x.lineTo(46,-17);x.lineTo(46,17);x.lineTo(-4,17);x.lineTo(-4,40);x.fill()}, rturn(){x.scale(-1,1);I.lturn()},
    airbag(){t('AIR',36,-22);t('BAG',36,22)}, over(){t('OVER',34,-22);t('DRIVE',34,22)}, low(){t('LOW',34,-22);t('RANGE',34,22)}, four(){t('4x4',52)}, spare(){t(C.lamps.spare==='misl'?'MSL':'AUX',44)},
  }; I[k]();x.restore();
}
function printFace(){
  const d=dayC.getContext('2d'); d.fillStyle='#0c0d0d';d.fillRect(0,0,dayC.width,dayC.height); print(d,false); dayT.needsUpdate=true;
  const l=litC.getContext('2d'); l.globalCompositeOperation='source-over';l.fillStyle='#000';l.fillRect(0,0,litC.width,litC.height);
  // soft halo first, then the crisp print; bulbs behind the face light it a little unevenly
  const s=canvas(W*PX,H*PX);print(s.getContext('2d'),true); const q=canvas(W*PX/8,H*PX/8),qx=q.getContext('2d');qx.filter='blur(3px)';qx.drawImage(s,0,0,q.width,q.height);
  l.globalAlpha=.4;l.drawImage(q,0,0,litC.width,litC.height);l.globalAlpha=1;l.drawImage(s,0,0);
  l.globalCompositeOperation='multiply';{const g=l.createLinearGradient(0,0,0,litC.height);g.addColorStop(0,'#a8a8a8');g.addColorStop(.4,'#fff');g.addColorStop(.65,'#fff');g.addColorStop(1,'#b0b0b0');l.fillStyle=g;l.fillRect(0,0,litC.width,litC.height)}
  litT.needsUpdate=true; dirty=true;
}

// ================= needles =================
function needle(x,y,len,w,hub){const s=new THREE.Shape();s.moveTo(-len*.16,-w);s.lineTo(len*.94,-w*.34);s.lineTo(len,0);s.lineTo(len*.94,w*.34);s.lineTo(-len*.16,w);s.closePath();
  const g=new THREE.Group();const n=solid(s,.05,.035,M.needle,2);n.receiveShadow=false;add(n,0,0,.55,g);
  const h=new THREE.Mesh(new THREE.CylinderGeometry(hub*.86,hub,.42,48),M.hub);h.rotation.x=Math.PI/2;h.castShadow=true;add(h,0,0,.72,g);
  const cap=new THREE.Mesh(new THREE.SphereGeometry(hub*1.7,32,12,0,7,0,.52),M.hub);cap.rotation.x=Math.PI/2;add(cap,0,0,.93-hub*1.7*Math.cos(.52),g);
  add(g,x,y,0);return {g,a:0,v:0,set(a){g.rotation.z=a*D2}}}
const N=SM.map(([x,y])=>needle(x,y,3.1,.095,.6)); const nS=needle(SP.x,SP.y,3.85,.13,.78), nT=needle(TC.x,TC.y,2.95,.12,.66);
[...N,nS,nT].forEach((n,i)=>{n.k=i<4?9:60;n.c=i<4?6:15}); // small needles are lazy, big ones quick
N.forEach((n,i)=>n.ang=v=>smA(SM[i][2],clamp(v,-.06,1.06)));
nS.ang=v=>SP.a0+(SP.a1-SP.a0)*clamp(v,-.012,1.02); nT.ang=v=>TC.a0+(TC.a1-TC.a0)*clamp(v,-.012,1.02);

// ================= LCD, gear selector, range =================
const mkPanel=(w,h,x,y,z,ppu=110)=>{const c=canvas(w*ppu,h*ppu),t=tex(c),m=new THREE.MeshStandardMaterial({map:t,emissiveMap:t,emissive:'#fff',emissiveIntensity:0,roughness:.35});const p=add(new THREE.Mesh(new THREE.PlaneGeometry(w,h),m),x,y,z);p.receiveShadow=true;return {c,x:c.getContext('2d'),t,m,k:''}};
add(solid(rr(new THREE.Shape(),SP.x-2.75,-2.62,5.5,1.24,.12),.06,.05,M.gloss),0,0,.03);
const lcd=mkPanel(5.2,.98,SP.x,-2,.2), prn=mkPanel(6.6,.95,SP.x,-4.85,.06), rng=mkPanel(3,.5,SP.x,-3.62,.05);
rng.m.transparent=true;
const SEG={0:'abcdef',1:'bc',2:'abged',3:'abgcd',4:'fgbc',5:'afgcd',6:'afgedc',7:'abc',8:'abcdefg',9:'abcdfg','-':'g',' ':''};
function seg7(x,s,rt,y,h){const w=h*.56,t=h*.13,st=w+h*.2;let X=rt;for(const ch of [...s].reverse()){ if(ch==='.'||ch===':'){X-=t*1.5;x.fillRect(X-t*.1,y+h-t,t,t);if(ch===':')x.fillRect(X-t*.1,y+h*.3,t,t);X-=t*.4;continue} X-=w;
    const q={a:[t*.6,0,w-t*1.2,t],g:[t*.6,(h-t)/2,w-t*1.2,t],d:[t*.6,h-t,w-t*1.2,t],f:[0,t*.5,t,h/2-t*.7],b:[w-t,t*.5,t,h/2-t*.7],e:[0,h/2+t*.2,t,h/2-t*.7],c:[w-t,h/2+t*.2,t,h/2-t*.7]};
    for(const k in q){const on=(SEG[ch]||'').includes(k),[a,b,c,d]=q[k];x.globalAlpha=on?1:.07;x.fillRect(X+a,y+b,c,d)}x.globalAlpha=1;X-=st-w}}
let msg='', qSkip=false;
// distance with the unit that keeps it readable: km, Mm (1,000 km) or Gm (1,000,000 km)
function far(m){const [d,u]=m>=999.95e6?[1e9,'Gm']:m>=999.95e3?[1e6,'Mm']:[1e3,'km'],v=m/d;return [v<9.9995?v.toFixed(3):v<99.995?v.toFixed(2):v.toFixed(1),u]}
const lcdPage=()=>S.qt===4&&known(S.qdist)&&!qSkip?7:C.lcd;                          // a jump brings up the distance by itself
function lcdText(){const mp=mph(),u=mp?1609.344:1000,un=mp?'MI':'KM';
  if(msg)return ['',msg,''];
  switch(lcdPage()){case 0:return ['ODO',(C.odo/u%1e6).toFixed(1).padStart(8,'0'),un];case 1:return ['TRIP',(C.trip/u%1e5).toFixed(1),un];
    case 2:return S.speed>=3e6?['SPD',(S.speed/299792458).toFixed(3),'C']:['SPD',(mp?S.speed*2.236936:S.speed).toFixed(0),mp?'MPH':'M/S'];
    case 3:return ['ALT',S.ralt==null?'----':S.ralt.toFixed(0),'M'];case 4:return ['HDG',(S.hdg%360).toFixed(0).padStart(3,'0'),'DEG'];
    case 5:return ['QTM',known(S.eta)?`${Math.floor(S.eta/60)}:${String(Math.floor(S.eta%60)).padStart(2,'0')}`:'-:--',''];case 7:return known(S.qdist)?['DIST',...far(S.qdist)]:['DIST','----',''];default:return ['CM',String(S.cm||0),'']}}
function drawLcd(){const t=lcdText(),k=t.join('|')+C.color+lit.toFixed(1);if(k===lcd.k)return;lcd.k=k;const {c,x}=lcd,w=c.width,h=c.height;
  const bg=new THREE.Color('#8b9a86').lerp(new THREE.Color(COLORS[C.color][1]),.75*lit);x.fillStyle='#'+bg.getHexString();x.fillRect(0,0,w,h);const g=x.createLinearGradient(0,0,0,h);g.addColorStop(0,'rgba(0,0,0,.22)');g.addColorStop(.3,'rgba(0,0,0,0)');x.fillStyle=g;x.fillRect(0,0,w,h);
  x.fillStyle='#0d1a14';x.textBaseline='middle';
  if(msg){x.font=`${h*.34}px Michroma`;x.textAlign='center';x.fillText(msg,w/2,h*.53)}
  else{x.font=`${h*.2}px Michroma`;x.textAlign='left';x.fillText(t[0],h*.12,h*.17);x.textAlign='right';if(lcdPage()===7)x.font=`600 ${h*.42}px Barlow,sans-serif`;x.fillText(t[2],w-h*.13,h*.7);seg7(x,t[1],w-h*.95,h*.27,h*.58)}
  lcd.t.needsUpdate=true;dirty=true}
function drawPrn(i){const ship=C.labels==='ship',W6=ship?['LAND','QTM','HOLD',S.ground?'DRIVE':'NAV','SCM','VTOL']:[...'PRND21'];if(ship&&S.qt===4&&i===3)i=1;const k=i+C.color+(lit>.5)+W6;if(k===prn.k)return;prn.k=k;const {c,x}=prn,w=c.width,h=c.height;x.fillStyle='#070808';x.fillRect(0,0,w,h);x.font=`${h*.56}px Michroma`;x.textAlign='center';x.textBaseline='middle';
  if(ship)x.font=`600 ${h*.42}px Barlow,sans-serif`;W6.forEach((ch,j)=>{const X=w*(ship?(j+.5)/6:(j+.7)/6.4),B=ship?w/13:h*.4;if(j===i){x.fillStyle='#ff7424';x.beginPath();x.roundRect(X-B,h*.08,B*2,h*.84,h*.12);x.fill()}x.fillStyle=j===i?'#fff6ec':lit>.5?COLORS[C.color][1]:'#cfd6d2';x.fillText(ch,X,h*.53)});prn.t.needsUpdate=true;dirty=true}
function drawRng(m){const k=m;if(k===rng.k)return;rng.k=k;const {c,x}=rng;x.clearRect(0,0,c.width,c.height);if(m){x.fillStyle='#ffa31a';x.font=`${c.height*.62}px Michroma`;x.textAlign='center';x.textBaseline='middle';x.fillText(m,c.width/2,c.height*.55)}rng.t.needsUpdate=true;dirty=true}

// ================= lamps =================
const haloC=canvas(128,128),hx=haloC.getContext('2d'),hg=hx.createRadialGradient(64,64,4,64,64,64);hg.addColorStop(0,'rgba(255,255,255,.75)');hg.addColorStop(.4,'rgba(255,255,255,.2)');hg.addColorStop(1,'rgba(255,255,255,0)');hx.fillStyle=hg;hx.fillRect(0,0,128,128);const haloT=tex(haloC);
const lamps={};
function lamp(id,x,y,z,s,wide){const c=canvas(256,160);const t=tex(c);const m=new THREE.MeshBasicMaterial({map:t,transparent:true,depthWrite:false});add(new THREE.Mesh(new THREE.PlaneGeometry(s*1.6,s),m),x,y,z);
  const h=new THREE.MeshBasicMaterial({map:haloT,transparent:true,depthWrite:false,blending:THREE.AdditiveBlending,opacity:0});add(new THREE.Mesh(new THREE.PlaneGeometry(wide?4.4:s*2.4,wide?2.7:s*2),h),x,y,z+.02);
  lamps[id]={m,h,c,t,col:new THREE.Color(LAMPS.find(l=>l[0]===id)[2]),b:0};lamps[id].ink=lamps[id].col.clone().lerp(new THREE.Color('#fff'),wide?.8:.12);drawLamp(id)}
function shipLabel(x,s){const p=s.split('|'),h=Math.min(p.length>1?66:80,...p.map(w=>{x.font='600 80px Barlow,sans-serif';return 80*236/x.measureText(w).width}));x.font=`600 ${h}px Barlow,sans-serif`;x.fillStyle='#fff';x.textAlign='center';x.textBaseline='middle';p.forEach((w,i)=>x.fillText(w,128,82+(i-(p.length-1)/2)*h*1.02))}
function drawLamp(id){const l=lamps[id],x=l.c.getContext('2d');x.clearRect(0,0,256,160);if(C.labels==='ship')shipLabel(x,L[C.lamps[id]].s);else icon(x,id,128,80,60,'#fff');l.t.needsUpdate=true}
const LP=[['beam',9.95,-4.8,1.1],['batt',12.05,-4.8,1.1],['brake',14.15,-4.8,1.3],['abs',16.3,-4.8,1.2],['check',17.3,-2.7,1.2],['over',8.5,-2.7,1.2],['belt',17.5,4.6,1.15]];
const lens=new THREE.MeshStandardMaterial({color:'#24282a',roughness:.2});
const lensM={};
function buildLamps(){for(const [id,x,y,s] of LP)lamp(id,x,y,.09,s);
  for(const [px,ids] of POD)ids.forEach((id,i)=>{const y=CELL[i];const lm=lensM[id]=lens.clone();add(box(3.05,2.05,.3,.2,lm),px,y,.35);lamp(id,px,y,.82,1.5,true)})}

// ================= controls you can press on the dash =================
const pick=[];
const stem=(x,y,r,z,h,act)=>{const g=new THREE.Group(),m=new THREE.Mesh(new THREE.CylinderGeometry(r*.93,r,h,40),M.hub);m.rotation.x=Math.PI/2;m.castShadow=true;add(m,0,0,h/2,g);const e=new THREE.Mesh(new THREE.TorusGeometry(r*.88,r*.1,10,40),M.hub);add(e,0,0,h,g);add(g,x,y,z);g.traverse(o=>{o.userData.act=act});pick.push(g);g.z0=z;return g};
const kReset=stem(SP.x-5.35,5.1,.52,.05,.95,'trip'), kSel=stem(SP.x+5.3,5.1,.52,.05,.95,'sel');
const chrome=new THREE.MeshStandardMaterial({color:'#8b9093',roughness:.3,metalness:.8});
const label=(txt,x,y)=>{const c=canvas(320,64),q=c.getContext('2d'),t=tex(c),m=new THREE.MeshBasicMaterial({map:t,transparent:true});add(new THREE.Mesh(new THREE.PlaneGeometry(3.4,.68),m),x,y,.2);
  const draw=()=>{q.clearRect(0,0,320,64);q.font='34px Michroma';q.fillStyle='#d5dbd8';q.textAlign='center';q.textBaseline='middle';q.fillText(txt,160,34);t.needsUpdate=true};draw();return {m,draw}};
for(const x of [-COL,COL]){add(new THREE.Mesh(new THREE.TorusGeometry(1.42,.11,14,48),chrome),x,KY,.16)}
const knob=stem(COL,KY,1.18,.1,1.5,'light'), dimmer=stem(-COL,KY,1.18,.1,1.5,'dim');
const kc=canvas(128,128);icon(kc.getContext('2d'),'beam',64,64,38,'#e6ebe8');add(new THREE.Mesh(new THREE.PlaneGeometry(1.6,1.6),new THREE.MeshBasicMaterial({map:tex(kc),transparent:true,opacity:.85})),0,0,1.52,knob);
const mark=add(new THREE.Mesh(new THREE.PlaneGeometry(.16,.62),new THREE.MeshBasicMaterial({color:'#e6ebe8'})),0,.68,1.52,dimmer);
const labels=[label('LIGHTS',COL,-5.7),label('DIMMER',-COL,-5.7)];
// clear lens over each window
const sc=canvas(256,256),sx=sc.getContext('2d'),sg=sx.createLinearGradient(0,0,200,256);[[0,.0],[.2,.5],[.34,.12],[.36,.32],[.5,.02],[1,0]].forEach(([p,a])=>sg.addColorStop(p,`rgba(215,230,240,${a})`));sx.fillStyle=sg;sx.fillRect(0,0,256,256);
const lensMat=new THREE.MeshBasicMaterial({map:tex(sc),transparent:true,depthWrite:false,blending:THREE.AdditiveBlending,opacity:.1});
for(const [x,w] of WIN)add(new THREE.Mesh(new THREE.PlaneGeometry(w,12.7),lensMat),x+w/2,.05,1.3);

// ================= camera =================
let dirty=true, mx=0,my=0,cx=0,cy=0;
const SIZE=[51.4,17.6];   // panel width and height in scene units
function fit(){const w=stage.clientWidth||1,h=stage.clientHeight||1;R.setSize(w,h,false);cam.aspect=w/h;const t=Math.tan(cam.fov*D2/2),need=Math.max(SIZE[0]/2/(t*cam.aspect),SIZE[1]/2/t)/C.size;cam.userData.d=need+2.6;
  const spare=Math.max(0,h-SIZE[1]*h/(2*need*t))/2,at=C.dock==='auto'?(C.overlay?'bottom':'center'):C.dock;document.body.classList.toggle('low',at==='bottom'&&spare>30);cam.setViewOffset(w,h,0,at==='bottom'?-spare:at==='top'?spare:0,w,h);cam.updateProjectionMatrix();dirty=true}
new ResizeObserver(fit).observe(stage);
const aim=()=>{const d=cam.userData.d||70;cam.position.set(cx*d*.11,.5+cy*d*.04,d);cam.lookAt(0,.4,1.2)};

// ================= behaviour =================
let lit=0, testT=0, range=1, press={}, last=0, acc=0, saveT=0, frame=null, demoAcc=0;
const isOn=()=>C.follow&&S.seated?S.lights:C.on;
function toggleLight(){C.follow=false;C.on=!C.on;sync();save()}
const act={light:toggleLight,trip(){C.trip=0;C.lcd=1;press.trip=.18;sync();save()},dim(){const q=[.25,.5,.75,1];C.dim=q.find(v=>v>C.dim+.02)||q[0];sync();save()},sel(){C.lcd=(lcdPage()+1)%LCD.length;if(S.qt===4)qSkip=true;press.sel=.18;sync();save()}};
function apply(f,dt){const had=S.power;readFrame(f);if(S.power&&!had)testT=2.2; /* bulb check at key-on */ stepSim(dt);
  if(S.seated&&S.speed<3e6){C.odo+=S.speed*dt;C.trip+=S.speed*dt}
  rescale(dt)}
function tick(now){raf.requestAnimationFrame(tick);if(last>now)last=now;const gap=1000/C.fps;if(now-last<gap-2)return;const dt=Math.min((now-last)/1000,.1);last=now;step(dt,now)}
function step(dt,now){
  if(!LIVE){demoAcc+=dt;if(demoAcc>=.05){apply(demoFrame(demoAcc),demoAcc);demoAcc=0}}
  else if(frame){const f=frame;frame=null;apply(f,f._dt)}
  runTest(dt);hear(dt);soundWords(dt);
  // backlight warms up and dies away like bulbs do
  const to=isOn()?1:0;if(Math.abs(to-lit)>.002){lit+=(to-lit)*clamp(dt/(to?.13:.09));dirty=true}else lit=to;
  // optional range steps, with a margin so the range does not flicker
  const sp=(S.speed||0)*(mph()?2.236936:1),steps=[1,10,20];let i=steps.indexOf(range);if(C.scale==='step'){while(i<2&&sp>90*steps[i])i++;while(i>0&&sp<90*steps[i-1]*.85)i--}else i=0;range=steps[i];
  drawRng(S.qt===4?'QUANTUM':range>1?'SPEED x'+range:'');
  const live=k=>S.seated&&S.power||k.man;
  const goals=[...C.g.map(k=>live(G[k])?jumpHigh(k)?1.02:G[k].v():-.03),!S.seated?0:pegged()?1.02:lightDial()?S.speed/299792458/.9:sp/(dialS.step*9*range),live(T[C.t])||(test>0&&C.t==='rpm')?T[C.t].v()/T[C.t].max:0];
  [...N,nS,nT].forEach((n,j)=>{let g=clamp(goals[j]||0,-.06,1.06);const e=g-n.a;if(Math.abs(e)>1e-4||Math.abs(n.v)>1e-3){const h=dt/2;for(let q=0;q<2;q++){n.v+=((g-n.a)*n.k-n.v*n.c)*h;n.a+=n.v*h}n.set(n.ang(n.a));dirty=true}});
  // quantum: needles hard against the top, shivering
  if(pegged()&&!CALM)N.forEach((n,j)=>{if(jumpHigh(C.g[j])&&n.a>.95){const T=now/1000;n.set(n.ang(n.a)+(Math.abs(Math.sin(T*(43+j*5))*.6+Math.sin(T*(71-j*4)+1)*.4)-.4)*1.8);dirty=true}});
  if(pegged()&&!CALM){const T=now/1000,f=(a,b)=>Math.abs(Math.sin(T*a)*.6+Math.sin(T*b+1)*.4);if(nS.a>.97){nS.set(nS.ang(1.02)+f(41,67)*3.2);dirty=true}if(C.t==='rpm'&&nT.a>.9){nT.set(nT.ang(nT.a)+(f(47,73)-.4)*4);dirty=true}}
  // lamps
  testT=Math.max(0,testT-dt);const flash=now%760<400;
  for(const [id] of LAMPS){const l=lamps[id];const v=id==='check'&&S.qt===4&&C.lamps[id]!=='off'?2:+L[C.lamps[id]].v()||0,on=testT>0&&C.lamps[id]!=='off'?1:S.seated?(v===2?+flash:v):0;const e=on-l.b;if(Math.abs(e)>.01){l.b+=e*clamp(dt/.06);dirty=true}else l.b=on;
    l.m.color.setRGB(.1,.105,.11).multiplyScalar(.35+C.cabin).lerp(l.ink,l.b);l.h.color.copy(l.col);l.h.opacity=l.b*.36;const g=lensM[id];if(g){g.emissive.copy(l.col);g.emissiveIntensity=l.b*.16}}
  // buttons
  for(const [k,g] of [['trip',kReset],['sel',kSel]]){press[k]=Math.max(0,(press[k]||0)-dt);const z=g.z0-(press[k]?.35:0);if(g.position.z!==z){g.position.z=z;dirty=true}}
  const da=(.5-C.dim)*4.4;if(Math.abs(dimmer.rotation.z-da)>.005){dimmer.rotation.z+=(da-dimmer.rotation.z)*clamp(dt*14);dirty=true}
  const kz=.1+(isOn()?.6:-.5);if(Math.abs(knob.position.z-kz)>.005){knob.position.z+=(kz-knob.position.z)*clamp(dt*14);dirty=true}
  if(S.qt!==4)qSkip=false;
  drawLcd();drawPrn(selector());
  if(!CALM&&(Math.abs(mx-cx)>.001||Math.abs(my-cy)>.001)){cx+=(mx-cx)*clamp(dt*5);cy+=(my-cy)*clamp(dt*5);dirty=true}
  saveT+=dt;if(saveT>10){saveT=0;save()}
  if(dirty&&!window.dashStill?.quiet){dirty=false;lightUp();aim();R.render(scene,cam)}
}
function lightUp(){const a=C.cabin,b=lit*C.dim;hemi.intensity=.12+a*1.5;sun.intensity=a*a*4.2+a*.5;fill.intensity=.1+a*.55;top.intensity=.05+a*1.7;faceM.emissiveIntensity=b*1.15;faceM.color.setScalar(1-lit*.62);lcd.m.emissiveIntensity=b*.95;prn.m.emissiveIntensity=lit>.5?b*1.05:S.power?.25:0;rng.m.emissiveIntensity=1;
  M.needle.emissiveIntensity=b*.32;for(const g of glow){g.color.set(COLORS[C.color][1]);g.intensity=b*5}lensMat.opacity=.02+a*.13;for(const q of labels)q.m.opacity=Math.min(1,.2+a*.8)}

// ================= engine sound (follows the simulated RPM, whatever the right dial shows) =================
let AC=null,eng=null,raf=window,meter=null,meterT=0,why='',onAt=0; const mbuf=new Float32Array(1024);
function soundOn(){try{
    if(!AC){if(navigator.audioSession)navigator.audioSession.type='playback';               // iPhone and iPad: play even with the silent switch on
      AC=new (window.AudioContext||window.webkitAudioContext)({latencyHint:'interactive'});meter=AC.createAnalyser();meter.fftSize=1024;meter.connect(AC.destination);AC.onstatechange=()=>{if(C.sound&&AC.state==='interrupted')AC.resume().catch(()=>{})};eng=DieselSound(AC,meter,myBank,C.engine);onAt=performance.now()}
    why='';AC.resume().catch(e=>why=e.message)}catch(e){why=e.message||'no audio here'}}
// the player's own recordings: read here, kept in this browser only
let myBank=null;const store=(mode,fn)=>new Promise((ok,no)=>{const q=indexedDB.open('truckdash',1);q.onupgradeneeded=()=>q.result.createObjectStore('s');q.onerror=()=>no(q.error);q.onsuccess=()=>{const t=q.result.transaction('s',mode),x=fn(t.objectStore('s'));t.oncomplete=()=>ok(x?.result);t.onerror=()=>no(t.error)}});
function bankSay(t){$('mine').textContent=t||(myBank?`Playing your recordings: ${myBank.bay.length} engine and ${myBank.pipe.length} exhaust loops.`:`Playing "${(C.engine||BUILT_IN).name}".`);const n=LAB_SOUNDS.findIndex(s=>s.name===(C.engine||BUILT_IN).name);$('engine').value=n<0?'own':n;$('bMade').hidden=!myBank&&n>=0}
function pasteSound(){let s=null;try{s=tidySound(JSON.parse($('paste').value))}catch{}if(!s)return bankSay('That is not a sound copied from the Engine Sound Lab.');C.engine=s;$('paste').value='';store('readwrite',s=>s.delete('bank')).catch(()=>{});useBank(null);save();if(!C.sound)toggleSound()}
function useBank(b){myBank=b&&(b.bay.length||b.pipe.length)?b:null;eng?.use(myBank,C.engine);$('wav').hidden=true;$('bWav').hidden=false;$('bWav').disabled=false;$('bWav').textContent='Make a player instead';bankSay()}
async function loadMine(files){const b={bay:[],pipe:[]},bad=[];for(const f of files){try{const [a,c]=readGls(await f.arrayBuffer());if(c.length){if(!b.bay.length)b.bay=a;if(!b.pipe.length)b.pipe=c}else b[/exhaust/i.test(f.name)?'pipe':'bay']=a}catch{bad.push(f.name)}}
  if(!b.bay.length&&!b.pipe.length)return bankSay('No engine samples found in '+bad.join(', ')+'. This reads .gls files.');useBank(b);try{await store('readwrite',s=>s.put(b,'bank'))}catch{}if(!C.sound)toggleSound()}
store('readonly',s=>s.get('bank')).then(b=>{if(b)useBank(b)}).catch(()=>{});
// says what the audio is really doing, so silence is never a mystery
function soundWords(dt){if((meterT-=dt)>0||$('set').hidden)return;meterT=.12;let l=0;if(AC&&AC.state==='running'){meter.getFloatTimeDomainData(mbuf);for(const v of mbuf)l=Math.max(l,Math.abs(v))}
  $('level').style.width=Math.min(100,l*130)+'%';
  $('sayS').textContent=why?'This browser would not start audio: '+why:!C.sound?'Sound is off.':!AC?'Press Test the sound to start it.':AC.state!=='running'?'Audio is blocked until you press a button here. If it stays blocked, use the player below.':C.vol<.02?'The volume slider is at zero.':l>.01?'Playing. If you hear nothing, check that this tab, app or device is not muted and which speakers it uses.':'Ready. The engine is not running.'}
// the same test as a recording, played the ordinary way with the browser's own controls
async function makePlayer(){const b=$('bWav');b.disabled=true;b.textContent='Making it...';
  await new Promise(r=>setTimeout(r,30));try{const sr=44100,[l,r]=renderTruck(TEST,t=>{const [q,p]=testAt(t);return [q*1000,p]},{...C,vol:.9},myBank,C.engine),d=l.map((x,i)=>(x+r[i])/2);
    const v=new DataView(new ArrayBuffer(44+d.length*2)),w=(o,x)=>[...x].forEach((c,i)=>v.setUint8(o+i,c.charCodeAt()));
    w(0,'RIFF');v.setUint32(4,36+d.length*2,true);w(8,'WAVEfmt ');v.setUint32(16,16,true);v.setUint16(20,1,true);v.setUint16(22,1,true);v.setUint32(24,sr,true);v.setUint32(28,sr*2,true);v.setUint16(32,2,true);v.setUint16(34,16,true);w(36,'data');v.setUint32(40,d.length*2,true);
    d.forEach((x,i)=>v.setInt16(44+i*2,clamp(x,-1,1)*32767,true));const a=$('wav');a.src=URL.createObjectURL(new Blob([v],{type:'audio/wav'}));a.hidden=false;b.hidden=true}
  catch(e){b.disabled=false;b.textContent='Could not make it: '+e.message}}
function toggleSound(){C.sound=!C.sound;if(C.sound)soundOn();sync();save()}
// Sound test: idle, rev up, hold, let off, blip, idle. Works with no game and no demo running.
let test=0;const TEST=15,CURVE=[[0,.72,.05],[1.5,.72,.05],[2.1,1.5,1],[2.8,1.55,.7],[3.3,.72,0],[7,.72,.05],[8.6,3.35,1],[9.6,3.45,.8],[10.8,.75,0],[15,.72,.05]];
function testSound(){if(!C.sound)toggleSound();else soundOn();test=test>0?0:TEST;$('bRev').textContent=test?'Stop the test':'Test the sound'}
function testAt(t){let i=0;while(i<CURVE.length-2&&t>CURVE[i+1][0])i++;const [a,b]=[CURVE[i],CURVE[i+1]],f=clamp((t-a[0])/(b[0]-a[0])),e=f*f*(3-2*f);return [a[1]+(b[1]-a[1])*e,a[2]+(b[2]-a[2])*e]}
function runTest(dt){if(test<=0)return;test-=dt;[sim.rpm,sim.load]=testAt(TEST-test);if(test<=0){$('bRev').textContent='Test the sound';if(!(S.seated&&S.power))sim.rpm=sim.load=0}}
const hear=dt=>{if(!eng)return;const hush=!C.sound||(raf===window&&document.hidden);eng.set(sim.rpm*1000,sim.load,{...C,vol:hush?0:C.vol},dt)};
document.addEventListener('visibilitychange',()=>hear(.05));                          // a hidden tab stops updating, so go quiet
for(const e of ['pointerdown','keydown'])addEventListener(e,()=>{if(C.sound&&(!AC||AC.state!=='running'))soundOn()}); // browsers want a click first

// ================= settings panel =================
const opt=(o,v)=>Object.entries(o).map(([k,x])=>`<option value="${k}"${k===v?' selected':''}>${x.n||x[0]||x}</option>`).join('');
function build(){
  $('color').innerHTML=opt(COLORS);$('lcd').innerHTML=LCD.map((n,i)=>`<option value="${i}">${n}</option>`).join('');
  $('gsel').innerHTML=SLOTS.map((n,i)=>`<label>${n} gauge<select id="g${i}">${opt(G)}</select></label>`).join('')+`<label>Right dial<select id="gt">${opt(T)}</select></label>`;
  $('lsel').innerHTML=LAMPS.map(l=>`<label>${l[1]}<select id="l-${l[0]}">${opt(L)}</select></label>`).join('');
  $('presets').innerHTML=Object.entries(PRESETS).map(([k,p])=>`<button data-p="${k}">${p.n}</button>`).join('');
  $('jump').innerHTML=PH.map((p,i)=>`<button data-j="${i}">${p[0]}</button>`).join('');
  $('presets').onclick=e=>{const p=PRESETS[e.target.dataset.p];if(p){C.g=[...p.g];C.t=p.t;C.labels=p===PRESETS.ship?'ship':'truck';relabel()}};
  $('jump').onclick=e=>{const j=e.target.dataset.j;if(j!==undefined){demo.t=PH.slice(0,+j).reduce((n,p)=>n+p[1],0);demo.sp=[0,0,0,60,200,220,900,240][j]}};
  SLOTS.forEach((_,i)=>$('g'+i).onchange=e=>{C.g[i]=e.target.value;change(1)});$('gt').onchange=e=>{C.t=e.target.value;change(1)};
  LAMPS.forEach(l=>$('l-'+l[0]).onchange=e=>{C.lamps[l[0]]=e.target.value;drawLamp(l[0]);change()});
  $('color').onchange=e=>{C.color=e.target.value;change(1)};$('labels').onchange=e=>{C.labels=e.target.value;relabel()};$('units').onchange=e=>{C.units=e.target.value;change(1)};$('lcd').onchange=e=>{C.lcd=+e.target.value;change()};$('scale').onchange=e=>{C.scale=e.target.value;change()};$('quantum').onchange=e=>{C.quantum=e.target.value;change()};$('bTops').onclick=()=>{C.tops={};topKey='';change();$('bTops').textContent='Forgotten';setTimeout(()=>$('bTops').textContent='Forget learned top speeds',1500)};$('fps').onchange=e=>{C.fps=+e.target.value;change()};
  for(const k of ['dim','cabin'])$(k).oninput=e=>{C[k]=+e.target.value;change()};
  $('follow').onchange=e=>{C.follow=e.target.checked;change()};$('overlay').onchange=e=>{C.overlay=e.target.checked;change();fit()};$('dock').onchange=e=>{C.dock=e.target.value;change();fit()};
  $('bLight').onclick=toggleLight;$('bSel').onclick=act.sel;$('bTest').onclick=()=>testT=3;$('bSet').onclick=()=>panel();$('bClose').onclick=()=>{panel(false);$('bSet').focus()};
  $('bSound').onclick=toggleSound;$('sound').onchange=toggleSound;for(const k of ['vol','turbo'])$(k).oninput=e=>{C[k]=+e.target.value;save()};$('seat').onchange=e=>{C.seat=e.target.value;change()};$('bRev').onclick=testSound;$('bWav').onclick=makePlayer;$('fMine').onchange=e=>{loadMine([...e.target.files]);e.target.value=''};$('bMine').onclick=()=>$('fMine').click();$('engine').innerHTML=LAB_SOUNDS.map((s,i)=>`<option value="${i}">${s.name}</option>`).join('')+'<option value="own" disabled>From the Sound Lab</option>';$('engine').onchange=e=>{C.engine=LAB_SOUNDS[+e.target.value]===BUILT_IN?null:tidySound(LAB_SOUNDS[+e.target.value]);save();store('readwrite',s=>s.delete('bank')).catch(()=>{});useBank(null)};$('bPaste').onclick=pasteSound;$('bMade').onclick=()=>{C.engine=null;save();useBank(null);store('readwrite',s=>s.delete('bank')).catch(()=>{})};bankSay();$('size').oninput=e=>{C.size=+e.target.value;$('sizeV').textContent=Math.round(C.size*100)+'%';fit();save()};$('bFull').onclick=full;$('bReset').onclick=()=>{C={...DEF(),engine:C.engine,odo:C.odo,trip:C.trip,tops:C.tops};relabel();fit()};
  if(LIVE)$('demoBox').hidden=true;if(PIP){$('popBox').hidden=false;$('bPop').onclick=popOut}
}
const PIP=window===top&&window.documentPictureInPicture;
async function popOut(){if(raf!==window)return raf.close();
  try{const w=await PIP.requestWindow({width:Math.min(1500,screen.availWidth*.78|0),height:Math.min(1500,screen.availWidth*.78|0)*SIZE[1]/SIZE[0]|0});
    w.document.body.style.cssText='margin:0;background:#0b0c0c;overflow:hidden';w.document.title='Truck dash';stage.style.cssText='position:fixed;inset:0';R.domElement.style.cssText+=';display:block;width:100%;height:100%';w.document.body.append(stage);raf=w;last=0;w.requestAnimationFrame(tick);
    const ro=()=>fit();w.addEventListener('resize',ro);fit();$('bPop').textContent='Bring the dash back';
    w.addEventListener('pagehide',()=>{raf=window;stage.style.cssText='';document.body.prepend(stage);$('bPop').textContent='Keep on top of the game';fit();last=0;requestAnimationFrame(tick)})}catch(e){$('popNote').textContent='This browser would not open the floating window. Use Chrome or Edge.'}}
const full=()=>{(document.fullscreenElement?document.exitFullscreen():document.documentElement.requestFullscreen())?.catch?.(()=>{})};
function relabel(){for(const l of LAMPS)drawLamp(l[0]);change(1)}
function panel(o=$('set').hidden){$('set').hidden=!o;document.body.classList.toggle('open',o);$('bSet').setAttribute('aria-expanded',o);if(o)$('bClose').focus()}
function change(face){sync();save();if(face)printFace();dirty=true}
function sync(){$('bLight').setAttribute('aria-pressed',isOn());$('color').value=C.color;$('dim').value=C.dim;$('cabin').value=C.cabin;$('follow').checked=C.follow;$('overlay').checked=C.overlay;$('bSound').setAttribute('aria-pressed',C.sound);$('sound').checked=C.sound;$('vol').value=C.vol;$('turbo').value=C.turbo;$('seat').value=C.seat;$('dock').value=C.dock;$('size').value=C.size;$('sizeV').textContent=Math.round(C.size*100)+'%';$('units').value=C.units;$('labels').value=C.labels;$('scale').value=C.scale;$('quantum').value=C.quantum;$('lcd').value=C.lcd;$('fps').value=C.fps;
  C.g.forEach((k,i)=>$('g'+i).value=k);$('gt').value=C.t;for(const k in C.lamps)$('l-'+k)&&($('l-'+k).value=C.lamps[k]);
  let note='Custom mix.';for(const b of $('presets').children){const p=PRESETS[b.dataset.p],on=p.t===C.t&&p.g.join()===C.g.join();b.setAttribute('aria-pressed',on);if(on)note=p.note}$('pnote').textContent=note;
  wide.visible=!C.overlay;document.body.classList.toggle('overlay',C.overlay);dirty=true}

// ================= input =================
const ray=new THREE.Raycaster(),v2=new THREE.Vector2();
const hitAct=e=>{const b=R.domElement.getBoundingClientRect();v2.set((e.clientX-b.left)/b.width*2-1,1-(e.clientY-b.top)/b.height*2);ray.setFromCamera(v2,cam);let o=ray.intersectObjects(pick,true)[0]?.object;while(o&&!o.userData.act)o=o.parent;return o?.userData.act};
let idle;const wake=()=>{document.body.classList.remove('idle');clearTimeout(idle);idle=setTimeout(()=>document.body.classList.add('idle'),3500)};
addEventListener('pointermove',e=>{wake();if(e.pointerType==='mouse'){mx=e.clientX/innerWidth*2-1;my=1-e.clientY/innerHeight*2}if(e.target===R.domElement)R.domElement.style.cursor=hitAct(e)?'pointer':''});
addEventListener('pointerdown',wake);document.documentElement.addEventListener('pointerleave',()=>{mx=my=0});
R.domElement.addEventListener('click',e=>act[hitAct(e)]?.());
addEventListener('keydown',e=>{wake();if(e.ctrlKey&&e.altKey){const f={F7:act.trip,F8:act.sel,F9:toggleLight,F10:act.dim,F11:toggleSound}[e.key];if(f){e.preventDefault();f()}return}if(e.ctrlKey||e.metaKey||e.altKey||e.target.matches('select,input,textarea'))return;const k=e.key.toLowerCase();({l:toggleLight,e:toggleSound,r:testSound,m:act.sel,t:act.trip,s:()=>panel(),f:full,escape:()=>panel(false)})[k]?.()});
addEventListener('pagehide',save);

// ================= live link (only when served by bridge.js on this PC) =================
const say=(bar,l)=>{$('link').textContent=bar;msg=l};
if(LIVE){let seq=0,at=0,lastRx=0;say('Starting','NO SIGNAL');const es=new EventSource('/stream');
  es.addEventListener('state',e=>{const s=JSON.parse(e.data);lastRx=performance.now();if(s!=='ok'){readFrame(null);frame=null}say(...({ok:['Connected, waiting for a vehicle',''],waiting:['Waiting for Star Citizen','NO SIGNAL'],refused:['Passphrase refused, see the bridge window','PASSPHRASE']})[s]||[s,'NO SIGNAL'])});
  es.addEventListener('frame',e=>{const f=JSON.parse(e.data),n=performance.now(),q=Number(f.header?.sequence||0);if(q&&q===seq)return;seq=q;f._dt=clamp((n-(at||n-50))/1000,0,.5);at=lastRx=n;frame=f;say(f.vehicle?.state?'Live':'Connected, no vehicle','')});
  es.onerror=()=>{readFrame(null);say('Bridge closed, start it again','NO SIGNAL')};
  setInterval(()=>{if(at&&!msg&&performance.now()-lastRx>3000){readFrame(null);say('Telemetry stopped','NO SIGNAL')}},1000)}

// ================= go =================
build();buildLamps();sync();readFrame(null);fit();wake();
Promise.all([document.fonts.load('20px Michroma'),document.fonts.load('16px Barlow')]).catch(()=>{}).then(()=>{printFace();for(const l of LAMPS)drawLamp(l[0]);labels.forEach(q=>q.draw());lcd.k=prn.k=rng.k='';
  if(location.hash==='#still')window.dashStill={dialS,C,S,demo,sync,printFace,step,force(){dirty=true}};else requestAnimationFrame(t=>{last=t;requestAnimationFrame(tick)})});
}
