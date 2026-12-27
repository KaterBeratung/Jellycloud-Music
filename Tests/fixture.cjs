// Local integration fixture. Serves silent PCM, never requests external media.
const http = require("node:http");
const wav = Buffer.alloc(44 + 2 * 8000 * 24);
wav.write("RIFF"); wav.writeUInt32LE(wav.length-8,4); wav.write("WAVEfmt ",8);
wav.writeUInt32LE(16,16); wav.writeUInt16LE(1,20); wav.writeUInt16LE(1,22);
wav.writeUInt32LE(8000,24); wav.writeUInt32LE(16000,28); wav.writeUInt16LE(2,32);
wav.writeUInt16LE(16,34); wav.write("data",36); wav.writeUInt32LE(wav.length-44,40);
const names = ["Polarlicht", "Abendrot", "Wellen", "Stadtlichter", "Heimweg", "Panorama", "Unterwegs", "Morgen"];
const albums=["Horizont","Im Fluss","Nachtlinien","Roter Sand","Blaue Stunde","Reflexion","Im Grünen","Sandstein"];
const artists=["Studio Nord","Fjord","Vela","Orion","Küstenklang","Mira","Auftakt","Lichtfeld"];
const tracks=names.map((title,i)=>({id:"t"+i,title,artist:artists[i],album:albums[i],added:100-i,duration:24,codec:"wav",has_cover:true}));
let likes=["t2","t1"];
const lists=[{name:"Abendstimmung",track_ids:["t2","t3","t2"]},{name:"Unterwegs",track_ids:["t5","t4","t6"]}];
const jobs=[];
const episode={id:1,title:"Im Studio",filename:"Podcasts/Studio/Test.wav",duration_seconds:24,position_seconds:5};
http.createServer(async(req,res)=>{
 const url=new URL(req.url,"http://127.0.0.1");
 const path=url.pathname;
 const send=data=>{res.setHeader("Content-Type","application/json");res.end(JSON.stringify(data))};
 console.log(req.method,path);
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
 if(path==="/api/discover/listens")return send({ok:true});
 if(path==="/api/songs/search")return send([{name:url.searchParams.get("query"),artists:["Teststudio"]}]);
 if(path==="/api/download/batch"){
  jobs.push({song:body.songs[0],status:"done",progress:100});return send({count:1});
 }
 if(path==="/api/queue")return send(jobs);
 if(path==="/api/podcasts/shows")return send([{id:1,name:"Studiogespräche",episode_count:1}]);
 if(path==="/api/podcasts/shows/1/episodes")return send({episodes:[episode]});
 if(path==="/api/podcasts/episodes/1/playback")return send(Object.assign(episode,body));
 if(path==="/api/podcasts/episodes/1/download")return send(episode);
 if(path.endsWith("/cover")){res.setHeader("Content-Type","image/jpeg");return require("node:fs").createReadStream(__dirname+"/../Assets/Sleeve"+(path.match(/t(\d+)\//)?.[1]||0)+".jpg").pipe(res)}
 res.writeHead(404);res.end();
}).listen(45819,"127.0.0.1");
