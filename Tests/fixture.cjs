// Local integration fixture. Serves silent PCM, never requests external media.
const http = require("node:http");
const wav = Buffer.alloc(44 + 2 * 8000 * 24);
wav.write("RIFF"); wav.writeUInt32LE(wav.length-8,4); wav.write("WAVEfmt ",8);
wav.writeUInt32LE(16,16); wav.writeUInt16LE(1,20); wav.writeUInt16LE(1,22);
wav.writeUInt32LE(8000,24); wav.writeUInt32LE(16000,28); wav.writeUInt16LE(2,32);
wav.writeUInt16LE(16,34); wav.write("data",36); wav.writeUInt32LE(wav.length-44,40);
const names = ["Polarlicht", "Abendrot", "Wellen", "Stadtlichter", "Heimweg", "Panorama", "Unterwegs", "Morgen"];
const albums=["Horizont","Im Fluss","Nachtlinien","Roter Sand","Blaue Stunde","Reflexion","Im Grünen","Sandstein"];
const artists=["Studio Nord","Studio Nord","Studio Nord","Orion","Küstenklang","Mira","Auftakt","Lichtfeld"];
const tracks=names.map((title,i)=>({id:"t"+i,title,artist:artists[i],album:albums[i],added:100-i,duration:24,codec:"wav",has_cover:true}));
let likes=["t2","t1"];
const lists=[{name:"Abendstimmung",track_ids:["t2","t3","t2"]},{name:"Unterwegs",track_ids:["t5","t4","t6"]}];
const jobs=[];
const episode={id:1,title:"Im Studio",filename:"Podcasts/Studio/Test.wav",duration_seconds:24,position_seconds:5};
const sockets=new Set(), activity=[], commands=[], heard=[];
let lag=0;
// /test/slow?ms=4000 spielt ein träges Gerät: Es führt Befehle erst dann aus, lädt neue Titel und meldet jeden Stand.
let slow=0;
const since=new Map();
// Die Stelle eines spielenden Geräts läuft weiter.
const reached=player=>player.position+(player.paused?0:(Date.now()-(since.get(player.id)||Date.now()))/1000);
const push=message=>{
  const data=Buffer.from(JSON.stringify(message));
  const head=data.length<126?Buffer.from([0x81,data.length]):Buffer.from([0x81,126,data.length>>8,data.length&255]);
  for(const socket of sockets)socket.write(Buffer.concat([head,data]));
};
const report=player=>{const {queue,current,...session}=player;push({type:"playback_state",session})};
function obey(player,action,position){
  if(action==="seek"){player.position=position;since.set(player.id,Date.now());return report(player)}
  const items=player.queue?.items||[], at=items.findIndex(item=>item.track_id===player.track.track_id);
  if(action==="previous"&&reached(player)>3){player.position=0;since.set(player.id,Date.now());return report(player)}
  const next=at+(action==="next"?1:-1);
  if(at<0||next<0||next>=items.length)return;
  // Wie ein echtes Gerät: erst „lädt“ (pausiert am Anfang), dann spielt er.
  Object.assign(player,{track:items[next],position:0,paused:true});player.queue.index=next;report(player);
  setTimeout(()=>{player.paused=false;since.set(player.id,Date.now());report(player)},1500);
}
// „Gemerkt“; /test/saved?status=403 spielt eine gekoppelte App, 404 einen älteren Server.
let saved=[], savedStatus=200;
// Zwei andere Geräte: ein iPhone mit Lautstärke und ein Browser ohne.
const players=[
 {id:"dev2:phone",player:"phone",client:"iPhone · Testhandy",track:{track_id:"t2",title:"Wellen",artist:"Studio Nord",duration:24},paused:false,position:7,volume:0.6,queue:{items:[{track_id:"t1",title:"Abendrot",artist:"Studio Nord",duration:24},{track_id:"t2",title:"Wellen",artist:"Studio Nord",duration:24},{track_id:"t3",title:"Stadtlichter",artist:"Orion",duration:24}],index:1},current:false},
 {id:":tab",player:"tab",client:"Firefox on Windows",track:{track_id:"t5",title:"Panorama",artist:"Mira",duration:24},paused:true,position:12,queue:null,current:false}
];
const server=http.createServer(async(req,res)=>{
 const url=new URL(req.url,"http://127.0.0.1");
 const path=url.pathname;
 const send=data=>{res.setHeader("Content-Type","application/json");res.end(JSON.stringify(data))};
 console.log(req.method,path);
 if(path==="/test/push"){
   let text="";for await(const chunk of req)text+=chunk;
   const data=Buffer.from(text);
   const head=data.length<126?Buffer.from([0x81,data.length]):Buffer.from([0x81,126,data.length>>8,data.length&255]);
   for(const socket of sockets)socket.write(Buffer.concat([head,data]));
   return send({sockets:sockets.size});
 }
 if(path==="/test/activity")return send(activity);
 if(path==="/test/heard")return send(heard);
 if(path==="/test/commands")return send(commands);
 // ?gone=1 meldet die Geräte ab; ?title=… lässt das iPhone etwas spielen, das diese App nicht kennt.
 if(path==="/test/players"){
   if(url.searchParams.has("gone"))players.length=0;
   if(url.searchParams.has("title"))Object.assign(players[0],{track:{track_id:"radio:test",title:url.searchParams.get("title"),artist:"Testsender",duration:0},queue:null,paused:false});
   return send(players);
 }
 if(path==="/test/lag"){lag=Number(url.searchParams.get("ms"))||0;return send({lag});}
 if(path==="/test/slow"){slow=Number(url.searchParams.get("ms"))||0;for(const player of players)since.set(player.id,Date.now());return send({slow});}
 if(path==="/test/saved"){
   savedStatus=Number(url.searchParams.get("status"))||savedStatus;
   if(url.searchParams.has("add"))saved.push({url:url.searchParams.get("add"),name:url.searchParams.get("name"),cover:""});
   if(url.searchParams.has("clear"))saved=[];
   return send({status:savedStatus,links:saved});
 }
 if(path==="/api/server/info")return send({product:"Downtify",server_id:"test",api_version:1,capabilities:{password_sign_in:true,signed_urls:true,playlist_editing:true,lyrics:true,podcasts:true}});
 if(path==="/api/auth/pair"||path==="/api/auth/token")return send({token:"local-test",user:{username:"Testkonto"}});
 if((path.endsWith("/stream") || path.startsWith("/downloads/")) && (url.searchParams.get("sig")==="local" || req.headers.authorization==="Bearer local-test")){
   const range=/bytes=(\d+)-(\d*)/.exec(req.headers.range||"");
   const start=range?Number(range[1]):0, end=range?.[2]?Math.min(Number(range[2]),wav.length-1):wav.length-1;
   if(range){res.statusCode=206;res.setHeader("Content-Range", "bytes "+start+"-"+end+"/"+wav.length)}
   res.setHeader("Content-Type","audio/wav");res.setHeader("Accept-Ranges","bytes");
   res.setHeader("Content-Length",end-start+1);return res.end(wav.subarray(start,end+1));
 }
 if(req.headers.authorization!=="Bearer local-test"){res.writeHead(401);return res.end()}
 if(path==="/api/v1/library")return send({full:true,tracks,cursor:1});
 if(path==="/api/v1/sign"){
   let body="";for await(const chunk of req)body+=chunk;
   return send({urls:[JSON.parse(body).items[0].path+"?sig=local"]});
 }
 let raw=""; for await(const part of req)raw+=part;
 const body=JSON.parse(raw||"{}");
 if(path==="/api/v1/likes"){
  if(req.method==="PUT"){
   likes=likes.filter(id=>id!==body.track_id);
   if(body.liked)likes.unshift(body.track_id);
   return send(body);
  }
  return send({track_ids:likes});
 }
 if(path==="/api/v1/playlists"){
   if(req.method==="POST"){const p={name:body.name,track_ids:[]};lists.push(p);return send(p)}
   return send(lists.map(p=>({...p,mine:true,manual:true,can_edit_tracks:true})));
 }
 if(path==="/api/v1/playlists/tracks"){
   const p=lists.find(p=>p.name===body.name);
   if(!p){res.writeHead(404);return res.end()}
   for(const id of body.add||[])if(!p.track_ids.includes(id))p.track_ids.push(id);
   for(const {track_id,occurrence} of body.remove_entries||[]){
     let i=0;p.track_ids=p.track_ids.filter(id=>id!==track_id||i++!==occurrence);
   }
   return send(p);
 }
 if(path.endsWith("/lyrics"))return send({synced:"[00:00.00]Testzeile eins\n[00:07.12]Testzeile zwei\n[00:15.10]Testzeile drei"});
 if(path==="/api/library/saved-links"){
   if(savedStatus!==200){res.writeHead(savedStatus,{"Content-Type":"application/json"});return res.end('{"detail":"nein"}')}
   if(req.method==="PUT")saved=[...saved.filter(l=>l.url!==body.url),body];
   if(req.method==="DELETE")saved=saved.filter(l=>l.url!==url.searchParams.get("url"));
   return send({links:saved});
 }
 if(path==="/api/discover/listens")return send({ok:true});
 if(path==="/api/songs/search"){
   const q=url.searchParams.get("query");
   const row=(name,id)=>({name,artists:["Teststudio"],album_name:"Online",duration:24,song_id:id});
   return send(q.includes("Lokal")?[row(q,"aaaaaaaaaaa")]:[row(q,"aaaaaaaaaaa"),row(q+" live","bbbbbbbbbbb"),row("Polarlicht","ccccccccccc")]);
 }
 if(path==="/api/activity/playback"){activity.push(body);return send({ok:true})}
 if(path==="/api/auth/status")return send({signed_in:true,via:"device",device:{id:"dev1",name:"Windows · Testgerät"}});
 if(path==="/api/playback/sessions")return send(players);
 if(path==="/api/playback/command"||path==="/api/playback/transfer"){
  commands.push({path,...body});
  // Die Geräte folgen den Befehlen, damit ein Wechsel zu sehen ist.
  const player=players.find(p=>p.id===body.id);
  if(player){
   if(["next","previous","seek"].includes(body.action))setTimeout(()=>obey(player,body.action,body.position),slow);
   if(path.endsWith("/transfer")||body.action==="pause")player.paused=true;
   if(body.action==="play")player.paused=false;
   // Ein echtes Gerät meldet die neue Lautstärke erst später; wie viel später, stellt /test/lag ein.
   if(body.action==="volume")setTimeout(()=>player.volume=body.level,lag);
   if(body.action==="load"){
    const item=body.queue.items[body.queue.index], known=tracks.find(t=>t.id===item.track_id);
    Object.assign(player,{track:{...item,title:item.title||known?.title},queue:body.queue,position:body.position,paused:false});
   }
  }
  return send({ok:true});
 }
 if(path==="/api/stream/file"){res.setHeader("Content-Type","audio/wav");res.setHeader("Content-Length",wav.length);return res.end(wav)}
 if(path==="/api/download/batch"){
  jobs.push({song:body.songs[0],status:"done",progress:100});return send({count:1});
 }
 if(path==="/api/queue")return send(jobs);
 // Für die Mixe: erfundene Titel aus dem Netz. Ähnliche nennen auch die Künstler der Testmediathek.
 const netz=(name,artist,i)=>({name,artists:[artist],album_name:"Online",duration:180+i,song_id:"deezer-"+(1000+i),source:"deezer"});
 if(path==="/api/similar/tracks"){
   const by=url.searchParams.get("artist"), others=[...new Set(artists)].filter(a=>a!==by);
   return send({tracks:Array.from({length:25},(_,i)=>netz("Neues von "+by+" "+(i+1),i%3===0?others[i%others.length]:"Gast "+(i%7),i))});
 }
 if(path==="/api/library/lookup")return send({matches:[]});
 if(path==="/api/url/resolve"){
   const list=url.searchParams.get("url");
   return send({kind:"playlist",name:"Testliste",cover_url:"",tracks:Array.from({length:100},(_,i)=>netz("Titel "+list.slice(-4)+" "+(i+1),"Gast "+(i%9),i))});
 }
 if(path==="/api/podcasts/shows")return send([{id:1,name:"Studiogespräche",episode_count:1}]);
 if(path==="/api/podcasts/shows/1")return send({id:1,name:"Studiogespräche",author:"Studio Nord",description:"Gespräche aus dem Studio.",episode_count:1,enabled:true,interval_minutes:720});
 if(path==="/api/podcasts/shows/1/episodes")return send({episodes:[episode]});
 if(path==="/api/podcasts/episodes/1/playback")return send(Object.assign(episode,body));
 if(path==="/api/podcasts/episodes/1/download")return send(episode);
 if(path.endsWith("/cover")){res.setHeader("Content-Type","image/jpeg");return require("node:fs").createReadStream(__dirname+"/../Assets/Sleeve"+(path.match(/t(\d+)\//)?.[1]||0)+".jpg").pipe(res)}
 res.writeHead(404);res.end();
});
// Nur so viel WebSocket, wie der Test braucht: Handschlag, Textrahmen zum Client und kurze Textrahmen von ihm.
server.on("upgrade",(req,socket)=>{
 if(req.headers.authorization!=="Bearer local-test")return socket.destroy();
 const accept=require("node:crypto").createHash("sha1").update(req.headers["sec-websocket-key"]+"258EAFA5-E914-47DA-95CA-C5AB0DC85B11").digest("base64");
 socket.write("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: "+accept+"\r\n\r\n");
 sockets.add(socket);
 socket.on("data",data=>{
  if((data[0]&15)!==1||(data[1]&127)>=126)return;
  const mask=data.subarray(2,6);
  heard.push(Buffer.from(data.subarray(6,6+(data[1]&127)).map((b,i)=>b^mask[i%4])).toString());
 });
 socket.on("close",()=>sockets.delete(socket));socket.on("error",()=>sockets.delete(socket));
});
server.listen(45819,"127.0.0.1");
