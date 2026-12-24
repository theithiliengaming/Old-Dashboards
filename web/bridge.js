// Truck dash bridge: reads Star Citizen's local telemetry service and shows the panel at http://localhost:8795
// Needs Node.js 18 or newer and nothing else. Read-only: it never sends an action to the game.
// It listens on this PC only, and nothing leaves this PC.
'use strict';
const http=require('http'),http2=require('http2'),fs=require('fs'),path=require('path'),readline=require('readline'),{spawnSync}=require('child_process');
const GAME=process.env.SC_ADDR||'127.0.0.1:2942', PORT=+process.env.DASH_PORT||8795, SVC='/sc.game.telemetry.v1.GameTelemetryService/TelemetryStream';
const PASSFILE=path.join(__dirname,'passphrase.dat');

// ---- protobuf: only the fields the dash can use (Star Citizen SDK 5.0.0, sc.game.telemetry.v1) ----
// Player name, credits, location, contract and shard are left out on purpose.
// f float, d double, v varint, s text, m message, * repeated
const Gauge={1:['current','f'],2:['max','f']}, Av={1:['enabled','v'],2:['active','v']};
const Vehicle={2:['class_name','s'],4:['type','v'],5:['lights_enabled','v'],
  6:['doors',{1:['open_state','v'],2:['lock_state','v']}],
  7:['annunciators',Object.fromEntries(['pwr','wpn','thr','shld','cool','qdrv','radr','prox','hit','misl'].map((n,i)=>[i+1,[n,'v']]))],
  8:['flight',{1:['state',{1:['is_landed','v'],2:['gear','v'],3:['vtol','v']}],2:['settings',{1:['ifcs_coupled',Av],4:['ifcs_g_safe',Av]}],
    3:['instruments',{1:['speed','f'],2:['hydrogen_fuel','f'],3:['quantum_fuel','f'],4:['g_meter',Gauge],5:['boost',{1:['engaged','v'],2:['output','f'],3:['reserves','f'],4:['critical','v']}],
      6:['altitude','f'],7:['radar_altitude','f'],8:['vertical_speed_indicator','f'],9:['atmospheric_density','f'],10:['heading','f']}]}],
  9:['power',Object.fromEntries(['powerplants','engines','weapons','coolers','life_support','gravity_generators','sensors','shield_generators','shield_emitters'].map((n,i)=>[i+1,[n,'v']]))],
  10:['shields',{1:['level','f'],2:['faces','f*']}],11:['health','f'],12:['master_mode',{1:['mode','v'],2:['spooled','v']}],
  13:['quantum_travel',{1:['state','v'],2:['spool_ratio','f'],3:['calibration_ratio','f'],5:['eta_seconds','f'],6:['remaining_distance_m','d']}]};
const Frame={1:['header',{1:['sequence','v']}],3:['vehicle',{2:['state',Vehicle]}],4:['weapons',{5:['countermeasures',{1:['type','v'],2:['amount','v']},'*']}],
  6:['actor',{1:['vitals',{1:['health',Gauge],2:['oxygen',Gauge],3:['hunger',Gauge],4:['thirst',Gauge],5:['body_temperature',Gauge],7:['heart_rate','f']}],3:['environment',{1:['external_temperature','f']}]}],
  9:['game',{1:['state','v'],5:['debug',{1:['fps','f'],7:['network',{1:['ping_ms','f']}]}]}]};
function decode(b,T,p=0,end=b.length){
  const o={};
  const vi=()=>{let r=0,m=1,x;do{if(p>=end)throw Error('short varint');x=b[p++];r+=(x&127)*m;m*=128}while(x&128);return r};
  while(p<end){
    const tag=vi(),n=Math.floor(tag/8),w=tag&7,F=T[n];let val;
    if(w===0)val=vi();
    else if(w===1){val=F&&F[1]==='d'?b.readDoubleLE(p):undefined;p+=8}
    else if(w===5){val=b.readFloatLE(p);p+=4}
    else if(w===2){const l=vi(),e=p+l;if(e>end)throw Error('short field');
      if(F&&typeof F[1]==='object')val=decode(b,F[1],p,e);
      else if(F&&F[1]==='s')val=b.toString('utf8',p,e);
      else if(F&&F[1]==='f*'){val=[];for(let q=p;q+4<=e;q+=4)val.push(b.readFloatLE(q))}
      p=e}
    else throw Error('wire type '+w);
    if(!F||val===undefined)continue;
    if(F[1]==='f*')o[F[0]]=(o[F[0]]||[]).concat(val);
    else if(F[2]==='*')(o[F[0]]||=[]).push(val);
    else o[F[0]]=val;
  }
  return o;
}

// ---- passphrase: encrypted for this Windows user (DPAPI), or kept in memory only elsewhere ----
const ps=(script,input)=>{const r=spawnSync('powershell.exe',['-NoProfile','-NonInteractive','-Command',script],{input,encoding:'utf8',windowsHide:true});return r.status===0?r.stdout.trim():''};
function loadPass(){if(process.env.SC_PASS)return process.env.SC_PASS;if(process.platform!=='win32'||!fs.existsSync(PASSFILE))return '';
  return ps('$s=[Console]::In.ReadToEnd().Trim()|ConvertTo-SecureString;[Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($s))',fs.readFileSync(PASSFILE,'utf8'))}
function savePass(p){if(process.platform!=='win32')return;const e=ps('ConvertTo-SecureString ([Console]::In.ReadToEnd().Trim()) -AsPlainText -Force|ConvertFrom-SecureString',p);if(e)fs.writeFileSync(PASSFILE,e)}
let pass=loadPass(), saved=pass, asking=false;
function ask(why){if(asking)return;asking=true;console.log('\n'+why+'\nIn the game: Options > Comms, FOIP, VR & Head Tracking > Game Telemetry Passphrase (click it to copy).');
  const rl=readline.createInterface({input:process.stdin,output:process.stdout});
  rl.question('Paste the passphrase here and press Enter: ',a=>{rl.close();asking=false;a=a.trim();if(!/^[\x20-\x7e]{1,128}$/.test(a))return ask('That does not look like a passphrase.');pass=a;connect()});
  rl.on('close',()=>{if(asking&&!process.stdin.isTTY)asking=false})}

// ---- pages waiting for data ----
const pages=new Set(); let state='waiting';
const push=(ev,data)=>{const s=`event: ${ev}\ndata: ${data}\n\n`;for(const r of pages)if(r.writableLength<65536)r.write(s)};
function setState(s){if(s===state)return;state=s;push('state',JSON.stringify(s));console.log({ok:'Connected to Star Citizen.',waiting:'Waiting for Star Citizen (is Game Telemetry set to Yes?)...',refused:'The game refused the passphrase.'}[s])}

// ---- the game: one gRPC stream over plain HTTP/2 ----
let session=null,retry=null;
function connect(){
  clearTimeout(retry); if(session){const s=session;session=null;s.destroy()}
  const s=session=http2.connect('http://'+GAME); let status=null,buf=Buffer.alloc(0),done=false;
  const stop=()=>{if(done||session!==s)return;done=true;session=null;s.destroy();
    if(status===16||status===7){setState('refused');return ask('Star Citizen refused the passphrase. It changes when you press Regenerate.')}
    setState('waiting');retry=setTimeout(connect,status===8?1200:3000)};
  s.on('error',stop);s.on('close',stop);
  const q=s.request({':method':'POST',':path':SVC,'content-type':'application/grpc','te':'trailers','user-agent':'truck-dash/1.0',...(pass?{authorization:'Bearer '+pass}:{})});
  const grab=h=>{if(h['grpc-status']!==undefined)status=+h['grpc-status']};
  q.on('response',grab);q.on('trailers',grab);q.on('error',stop);q.on('close',stop);q.on('end',stop);
  q.on('data',d=>{buf=buf.length?Buffer.concat([buf,d]):d;
    while(buf.length>=5){const n=buf.readUInt32BE(1);if(n>4<<20)return stop();if(buf.length<5+n)break;const m=buf.subarray(5,5+n);buf=buf.subarray(5+n);
      let f;try{f=decode(m,Frame)}catch(e){console.log('Skipped a frame it could not read: '+e.message);continue}
      if(state!=='ok'){setState('ok');if(pass&&pass!==saved){savePass(pass);saved=pass}}
      if(pages.size)push('frame',JSON.stringify(f))}});
  q.end(Buffer.alloc(5)); // empty TelemetryStreamRequest
}

// ---- web page, this PC only ----
const FILES={'/':['index.html','text/html; charset=utf-8'],'/index.html':['index.html','text/html; charset=utf-8'],'/data.js':['data.js','text/javascript'],'/dash.js':['dash.js','text/javascript'],'/sound.js':['sound.js','text/javascript'],'/three.min.js':['three.min.js','text/javascript'],
  ...Object.fromEntries(['michroma-latin-400-normal','barlow-latin-400-normal','barlow-latin-600-normal'].map(f=>[`/fonts/${f}.woff2`,[`fonts/${f}.woff2`,'font/woff2']]))};
const server=http.createServer((q,r)=>{
  if(![`localhost:${PORT}`,`127.0.0.1:${PORT}`].includes(q.headers.host)){r.writeHead(403);return r.end()}   // stops other sites reaching it by a trick name
  const u=q.url.split('?')[0];
  if(u==='/stream'){r.writeHead(200,{'content-type':'text/event-stream','cache-control':'no-store','x-content-type-options':'nosniff'});r.write(`event: state\ndata: ${JSON.stringify(state)}\n\n`);pages.add(r);q.on('close',()=>pages.delete(r));return}
  const f=FILES[u];if(!f){r.writeHead(404);return r.end()}
  let b=fs.readFileSync(path.join(__dirname,f[0]));if(f[0]==='index.html')b=b.toString().replace('<html lang="en">','<html lang="en" data-bridge="1">');
  r.writeHead(200,{'content-type':f[1],'cache-control':'no-cache'});r.end(b)});
server.on('error',e=>{console.log(e.code==='EADDRINUSE'?`The dash is already running at http://localhost:${PORT}`:e.message);process.exit(1)});
server.listen(PORT,'127.0.0.1',()=>{console.log(`Truck dash: http://localhost:${PORT}\nKeep this window open while you play. Close it to stop.`);
  if(process.platform==='win32'&&!process.env.DASH_NO_OPEN)spawnSync('cmd',['/c','start','',`http://localhost:${PORT}`],{windowsHide:true});
  if(pass)connect();else ask('First run: the game needs to know this app is yours.')});
