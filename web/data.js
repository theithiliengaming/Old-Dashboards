// Telemetry -> gauges. Edit this file to add gauge or lamp sources.
// not every vehicle reports its power switches: dark only when the game says everything is off and it isn't moving
const powered=v=>!!v&&(!v.power||Object.values(v.power).some(Boolean)||Math.abs(v.flight?.instruments?.speed||0)>1||v.annunciators?.pwr===1);
// A frame is the game's TelemetryStreamResponse as JSON (snake_case). Fields at 0/false are left out by the game.
const clamp=(v,a=0,b=1)=>v<a?a:v>b?b:v;
const known=v=>typeof v==='number'&&v<3e38;            // the game sends FLT_MAX for "no reading"
const num=v=>known(v)?v:0;

// Everything below reads this flattened state S, refreshed once per telemetry frame.
const S={};
function readFrame(f){
  const v=f?.vehicle?.state, fl=v?.flight||{}, i=fl.instruments||{}, a=f?.actor||{}, vit=a.vitals||{}, d=f?.game?.debug||{}, st=fl.settings||{};
  const g=o=>o?clamp(num(o.current)/(num(o.max)||1)):0;
  Object.assign(S,{
    seated:!!v, ship:v?.class_name||'', ground:v?.type===2||v?.type===3||v?.type===4, power:powered(v), engines:powered(v)&&(!v.power||!!v.power.engines||Math.abs(v.flight?.instruments?.speed||0)>1),
    speed:Math.abs(num(i.speed)), h2:clamp(num(i.hydrogen_fuel)), qf:clamp(num(i.quantum_fuel)), g:Math.abs(num(i.g_meter?.current)),
    boostOut:clamp(num(i.boost?.output)), boost:clamp(num(i.boost?.reserves)), boostOn:!!i.boost?.engaged,
    ralt:known(i.radar_altitude)?i.radar_altitude:null, air:num(i.atmospheric_density), climb:num(i.vertical_speed_indicator), hdg:num(i.heading),
    hull:v&&v.health===undefined?1:clamp(num(v?.health)), shield:clamp(num(v?.shields?.level)), faces:v?.shields?.faces||[], hasShield:!!v?.shields,
    landed:!!fl.state?.is_landed, gear:num(fl.state?.gear), vtol:num(fl.state?.vtol),
    coupled:st.ifcs_coupled?!!st.ifcs_coupled.enabled:true, gsafe:st.ifcs_g_safe?!!st.ifcs_g_safe.enabled:true,
    lights:!!v?.lights_enabled, doors:v?.doors, ann:v?.annunciators||{}, mode:num(v?.master_mode?.mode),
    qt:num(v?.quantum_travel?.state), spool:clamp(num(v?.quantum_travel?.spool_ratio)),
    eta:v?.quantum_travel?.eta_seconds, qdist:v?.quantum_travel?.remaining_distance_m,
    hp:g(vit.health), o2:g(vit.oxygen), food:g(vit.hunger), water:g(vit.thirst), body:num(vit.body_temperature?.current), pulse:num(vit.heart_rate),
    ext:num(a.environment?.external_temperature), fps:num(d.fps), ping:num(d.network?.ping_ms),
    cm:(f?.weapons?.countermeasures||[]).reduce((n,c)=>n+num(c.amount),0),
  });
}

// ---- Simulated truck: the game has no RPM, volts, oil pressure or coolant, so these are worked out from flight data ----
const sim={rpm:0,oil:0,volt:0,temp:0,acc:0,last:0,load:0,rev:0,gear:1,since:9,slope:0,pull:0,sacc:0};
// Ground vehicles get a proper automatic: speed at 3,000 rpm in each gear, m/s
const GEARS=[7,13,22,34,52];
function groundBox(dt,signed){
  // slope from climb rate against speed (sine of the angle); meaningless when nearly stopped
  const sl=S.speed>1.5?clamp(S.climb/S.speed,-.6,.6):0; sim.slope+=(sl-sim.slope)*clamp(dt*2.5); sim.sacc+=(clamp(signed,-12,12)-sim.sacc)*clamp(dt*3);
  sim.pull=clamp(sim.sacc/6+sim.slope*4.2);                                            // how hard the engine has to work
  const hold=clamp(-sim.slope*4)*.7, at=g=>S.speed/GEARS[g-1]*3;                        // engine braking downhill
  sim.since+=dt; const now=at(sim.gear);
  if(sim.since>.75){
    if(sim.gear>1&&now<1.05+Math.max(sim.pull*.8,hold)&&at(sim.gear-1)<3.35){sim.gear--;sim.since=0}   // kick down as it bogs
    else if(sim.gear<GEARS.length&&now>1.95+Math.max(sim.pull*1.15,hold*1.4)){sim.gear++;sim.since=0}}
  if(S.speed<.6)sim.gear=1;
  return Math.max(.72+(sim.gear===1?sim.pull*.7:0),at(sim.gear)+sim.pull*.22)}

function stepSim(dt){
  const on=S.seated&&S.power, run=on&&(S.engines||S.speed>1);
  const signed=dt>0?(S.speed-sim.last)/dt:0,a=Math.abs(signed); sim.last=S.speed;
  sim.acc+=(Math.min(a,120)-sim.acc)*clamp(dt*3);
  const load=clamp(sim.acc/(S.ground?9:55)+S.boostOut*.5);
  const f=clamp(S.speed/(S.ground?45:S.mode===1?1200:260),0,1.15);
  let r=0; for(const s of [0,.16,.4,.72]) if(f>=s) r=s;               // four forward gears
  const next={0:.16,.16:.4,.4:.72,.72:1.15}[r];
  const box=S.ground?groundBox(dt,signed):(sim.gear=1,sim.slope=0);
  let rpm=run?S.ground?box:.72+(f-r)/(next-r)*(r?1.15:1.5)+(r?.55:0)+load*.95:0;
  if(S.qt===4) rpm=4.12;                                              // pinned in the red
  if(sim.rev>0){sim.rev-=dt;rpm=Math.max(rpm,3.5)}                    // the Rev button
  sim.load=run?(S.qt===4||sim.rev>0?1:S.ground?sim.pull:load):0;
  const ease=(k,to,t)=>{sim[k]+=(to-sim[k])*clamp(dt/t)};
  ease('rpm',clamp(rpm,0,4.2),S.ground&&sim.since<.5?.16:.3);              // shifts are quick
  ease('oil',run?.34+sim.rpm*.1:0,.6);
  ease('volt',on?(run?.6:.42)-load*.06:0,.6);
  ease('temp',run?.42+load*.28+(S.boost?(1-S.boost)*.14:0)+(S.ann.cool>2?.3:0):0,run?6:20);
}

// ---- Small gauges: lo/hi letters, face style, and v() returning 0..1 ----
// man:1 marks a reading about the player, which keeps working outside a vehicle.
const G={
  oilHull:{w:'HULL',n:'Oil pressure, reads hull health',face:'oil',lo:'L',hi:'H',low:1,v:()=>.12+S.hull*.6},
  voltShield:{w:'SHLD',n:'Voltage, reads shields',face:'volt',lo:'8',hi:'18',low:1,v:()=>S.hasShield?.1+S.shield*.52:sim.volt},
  tempBoost:{w:'BOOST',n:'Coolant temp, reads boost heat',face:'temp',lo:'C',hi:'H',high:1,v:()=>S.boost||S.boostOn?.4+(1-S.boost)*.52:sim.temp},
  oilSim:{w:'OIL',n:'Oil pressure, simulated',face:'oil',lo:'L',hi:'H',low:1,high:1,v:()=>sim.oil},
  voltSim:{w:'VOLT',n:'Voltage, simulated',face:'volt',lo:'8',hi:'18',low:1,high:1,v:()=>sim.volt},
  tempSim:{w:'TEMP',n:'Coolant temp, simulated',face:'temp',lo:'C',hi:'H',high:1,v:()=>sim.temp},
  h2:{w:'FUEL',n:'Fuel, reads hydrogen',face:'fuel',lo:'E',hi:'F',low:1,v:()=>S.h2},
  qf:{n:'Quantum fuel',t:'QTM',lo:'E',hi:'F',low:1,v:()=>S.qf},
  hull:{n:'Hull health',t:'HULL',lo:'0',hi:'100',low:1,v:()=>S.hull},
  shield:{n:'Shields',t:'SHLD',lo:'0',hi:'100',low:1,v:()=>S.shield},
  boost:{n:'Boost reserve',t:'BOOST',lo:'E',hi:'F',low:1,v:()=>S.boost},
  spool:{n:'Quantum spool',t:'SPOOL',lo:'0',hi:'100',v:()=>S.spool},
  gs:{n:'G-force (0 to 12)',t:'G',lo:'0',hi:'12',high:1,v:()=>S.g/12},
  ralt:{n:'Height over ground (0 to 1000 m)',t:'ALT',lo:'0',hi:'1K',v:()=>S.ralt===null?1:S.ralt/1000},
  air:{n:'Air density',t:'ATMO',lo:'0',hi:'1.5',v:()=>S.air/1.5},
  hp:{n:'Player health',t:'HP',lo:'0',hi:'100',low:1,man:1,v:()=>S.hp},
  o2:{n:'Player oxygen',t:'O2',lo:'0',hi:'100',low:1,man:1,v:()=>S.o2},
  food:{n:'Player hunger',t:'FOOD',lo:'E',hi:'F',low:1,man:1,v:()=>S.food},
  water:{n:'Player thirst',t:'WATER',lo:'E',hi:'F',low:1,man:1,v:()=>S.water},
  body:{n:'Body temperature (32 to 42 °C)',t:'BODY',lo:'C',hi:'H',low:1,high:1,man:1,v:()=>(S.body-32)/10},
  ext:{n:'Outside temperature (-100 to 100 °C)',t:'EXT',lo:'C',hi:'H',man:1,v:()=>(S.ext+100)/200},
};
// ---- Large right dial: numbers are reprinted for each source ----
const T={
  rpm:{n:'RPM, simulated from thrust',t:'RPM',sub:['x 1000','TURBO DIESEL'],max:4.3,step:1,minor:.25,y:[3.2,3.65],r:[3.65,4.3],v:()=>sim.rpm},
  g:{n:'G-force',t:'G',sub:['G-FORCE'],max:12,step:2,minor:1,y:[6,8],r:[8,12],v:()=>S.g},
  boost:{n:'Boost output',t:'BOOST',sub:['% OUTPUT'],max:100,step:20,minor:10,y:[70,85],r:[85,100],v:()=>S.boostOut*100},
  shield:{n:'Shields',t:'SHLD',sub:['% SHIELDS'],max:100,step:20,minor:10,y:[25,40],r:[0,25],v:()=>S.shield*100},
  ralt:{n:'Height over ground',t:'ALT',sub:['x 100 M'],max:10,step:2,minor:1,y:[1,2],r:[0,1],v:()=>S.ralt===null?10:S.ralt/100},
  pulse:{n:'Heart rate',t:'BPM',sub:['HEART RATE'],max:200,step:40,minor:20,y:[120,150],r:[150,200],man:1,v:()=>S.pulse},
  fps:{n:'Frame rate (needs debug info)',t:'FPS',sub:['FRAME RATE'],max:160,step:40,minor:20,y:[30,45],r:[0,30],man:1,v:()=>S.fps},
  ping:{n:'Ping (needs debug info)',t:'MS',sub:['PING'],max:300,step:50,minor:25,y:[120,200],r:[200,300],man:1,v:()=>S.ping},
};
// ---- Warning lamps: 0 off, 1 lit, 2 flashing ----
const ann=k=>{const s=S.ann[k]||0;return s===3||s===5?2:s===4||s===6?1:0};
// Shield faces arrive as front, back, left, right on ships with four; others use the overall level
const face=k=>S.power&&S.faces.length?((S.faces.length===4?S.faces[k]:S.shield)<.5?2:0):0;
const L={
  off:{s:'',n:'Not used',v:()=>0},
  lights:{s:'LIGHTS',n:'Vehicle lights on',v:()=>S.lights},
  pwr:{s:'PWR',n:'Power fault or power off',v:()=>S.power?ann('pwr'):1},
  thr:{s:'THR',n:'Engine or thruster fault',v:()=>S.engines?ann('thr'):1},
  gear:{s:'GEAR',n:'Landing gear down',v:()=>S.gear===3?1:S.gear===2||S.gear===4?2:0},
  gsafe:{s:'G-SAFE|OFF',n:'G-safe off',v:()=>!S.gsafe},
  prox:{s:'PROX',n:'Proximity warning',v:()=>ann('prox')},
  hit:{s:'HIT',n:'Taking hits',v:()=>ann('hit')},
  misl:{s:'MISSILE',n:'Missile warning',v:()=>ann('misl')},
  scm:{s:'SCM',n:'SCM mode',v:()=>S.mode===2},
  nav:{s:'NAV',n:'NAV mode',v:()=>S.mode===1},
  decoup:{s:'DECOUP',n:'Decoupled flight, or ground vehicle',v:()=>S.ground||!S.coupled},
  vtol:{s:'VTOL',n:'VTOL deployed',v:()=>S.vtol===3?1:S.vtol===2||S.vtol===4?2:0},
  left:{s:'SHIELD|LEFT',n:'Left shield below half',v:()=>face(2)},
  right:{s:'SHIELD|RIGHT',n:'Right shield below half',v:()=>face(3)},
  front:{s:'SHIELD|FRONT',n:'Front shield below half',v:()=>face(0)},
  back:{s:'SHIELD|REAR',n:'Rear shield below half',v:()=>face(1)},
  wpn:{s:'WPN',n:'Weapon fault',v:()=>ann('wpn')},
  shld:{s:'SHLD',n:'Shield fault',v:()=>ann('shld')},
  cool:{s:'COOL',n:'Cooler fault',v:()=>ann('cool')},
  radr:{s:'RADAR',n:'Radar fault',v:()=>ann('radr')},
  qdrv:{s:'QDRV',n:'Quantum drive fault',v:()=>ann('qdrv')},
  qalign:{s:'QTM',n:'Quantum aligning or traveling',v:()=>S.qt===3?2:S.qt===4?1:0},
  overdrive:{s:'QTM|DRIVE',n:'Overdrive: flashes in a quantum jump',v:()=>S.qt===4?2:0},
  boostLow:{s:'BOOST|LOW',n:'Boost nearly empty',v:()=>S.power&&!S.ground&&S.boost<.2?2:0},
  hullLow:{s:'HULL|LOW',n:'Hull below half',v:()=>S.hull<.5?1:0},
  door:{s:'DOOR',n:'Doors open',v:()=>S.doors?.open_state===1},
};
const PRESETS={
  mix:{n:'Truck face, ship data',note:'The dials keep their truck markings but move with your ship. Oil is hull, volts are shields, coolant is boost heat. RPM is simulated.',g:['oilHull','voltShield','tempBoost','h2'],t:'rpm'},
  truck:{n:'Truck simulation',note:'Oil, volts, coolant and RPM are simulated from acceleration, boost and power. Fuel and speed are real.',g:['oilSim','voltSim','tempSim','h2'],t:'rpm'},
  ship:{n:'Ship labels',note:'The faces are reprinted: hull, shields, boost and hydrogen, with G-force on the big dial. Nothing is simulated.',g:['hull','shield','boost','h2'],t:'g'},
};
// On a hill in first or second the shifter shows 1 or 2.
// Index into "PRND21": P landed, N stopped, 1 VTOL, 2 SCM, D NAV or driving. R never lights: the game sends no reverse.
const selector=()=>!S.seated||!S.power||S.landed?0:S.qt===4?3:S.speed<.5?2:S.ground?(C.labels!=='ship'&&sim.slope>.08&&sim.gear<3?6-sim.gear:3):S.vtol===3?5:S.mode===1?3:4;

// ---- Demo: makes frames in the game's own format ----
const PH=[['Rover',26],['Cold start',9],['Takeoff',11],['SCM',13],['Combat',22],['NAV',15],['Quantum',19],['Landing',22]];
const PSUM=PH.reduce((n,p)=>n+p[1],0);
const demo={t:46,sp:180,h2:.86,boost:1,sh:[1,1,1,1],hull:1};
function demoFrame(dt){
  demo.t+=dt; let t=demo.t%PSUM,p=0; while(t>=PH[p][1]){t-=PH[p][1];p++}
  p--;                                                                // p=-1 is the rover, 0.. the ship
  const G=p<0, on=G||p>0||t>3, eng=G||p>0||t>5;
  if((G||p===0)&&t<1){demo.h2=.93;demo.hull=1;demo.sh=[1,1,1,1];demo.boost=1;if(t<.2)demo.sp=0}
  let tgt=0,acc=30,boost=false,mode=2,qt=2,hit=1,mis=1;
  const hill=G&&t>8&&t<17?.24:G&&t>=17&&t<19?-.12:0;
  if(G){tgt=t<2?0:t<8?26:t<17?8:t<22?34:0;acc=t>22?11:t>8&&t<17?1.9:6}
  if(p===1){tgt=t<3?0:t<7?14:70}
  if(p===2){tgt=t<6?205:t<9?150:215}
  if(p===3){const w=t%7;boost=w>1.5&&w<4.6;tgt=boost?430:170+60*Math.sin(t);acc=boost?85:60;mis=t>9&&t<15?5:1;hit=(t>3&&t<6)||(t>13&&t<15)?5:1;
    if(t>3&&t<7)demo.sh[2]=clamp(demo.sh[2]-dt*.3);if(t>13&&t<16){demo.sh[3]=clamp(demo.sh[3]-dt*.35);demo.sh[1]=clamp(demo.sh[1]-dt*.2);demo.hull=clamp(demo.hull-dt*.09,.3)}}
  if(p===4){mode=1;tgt=t<3?230:1080;acc=130}
  if(p===5){mode=1;qt=t<5?3:t<15?4:5;tgt=t<5?160:t<15?1.6e8:240;acc=qt===4?8e7:qt===5?1.6e8:160}
  if(p===6){tgt=t<6?110:t<11?28:t<16?5:0;acc=60}
  demo.sp+=clamp(tgt-demo.sp,-acc*dt,acc*dt);
  demo.boost=clamp(demo.boost+(boost?-.24:.09)*dt); demo.h2=clamp(demo.h2-dt*(boost?.004:.0012),.05);
  if(p!==3||t<3||(t>8&&t<13)||t>17) demo.sh=demo.sh.map(s=>clamp(s+dt*.12));
  const down=p===0||(p===1&&t<4)||(p===6&&t>11), mov=(p===1&&t>=4&&t<6)||(p===6&&t>9&&t<=11), landed=p===0||(p===1&&t<2.5)||(p===6&&t>17);
  return {vehicle:{state:{class_name:G?'DEMO_ROVER':'DEMO_SHIP',type:G?2:1,lights_enabled:G||(p>0&&p<6),health:demo.hull,
    power:{powerplants:on,engines:eng},shields:{level:on?demo.sh.reduce((a,b)=>a+b)/4:0,faces:on?[...demo.sh]:[0,0,0,0]},
    annunciators:{pwr:1,thr:eng?1:2,hit,misl:mis,prox:p===6&&t>12&&t<17?3:1,cool:1},master_mode:G?undefined:{mode,spooled:true},
    quantum_travel:{state:qt,spool_ratio:p===5?1:p===4?t/15:0,eta_seconds:qt===4?15-t:undefined,remaining_distance_m:qt===4?1.35e9*((15-t)/10)**3:undefined},
    flight:{state:{is_landed:landed,gear:G?0:down?3:mov?(p===1?4:2):1,vtol:(p===1&&t>2)||(p===6&&t>8)?3:1},settings:{ifcs_coupled:{enabled:!(p===3&&t>6&&t<12)},ifcs_g_safe:{enabled:!(p===3&&t>10)}},
      instruments:{speed:demo.sp,hydrogen_fuel:eng?demo.h2:0,quantum_fuel:.71,g_meter:{current:p===3?1+4.5*Math.abs(Math.sin(t*1.1))+(boost?2.5:0):1,max:8},boost:{engaged:boost,output:boost?1:0,reserves:eng&&!G?demo.boost:0},
        radar_altitude:G||p===0?1.4:p===1?1.4+t*t*4:p===6?Math.max(1.4,(17-t)*40):3.4e38,vertical_speed_indicator:demo.sp*hill,atmospheric_density:p<2||p===6?1.1:0,heading:(demo.t*3)%360}}}},
    actor:{vitals:{health:{current:100,max:100},oxygen:{current:1,max:1},hunger:{current:72,max:100},thirst:{current:41,max:100},body_temperature:{current:36.6,max:100},heart_rate:p===3?118:66},environment:{external_temperature:21}},
    weapons:{countermeasures:[{type:1,amount:48},{type:2,amount:5}]},game:{debug:{fps:72,network:{ping_ms:41}}}};
}
