// Developer-only generation; no credentials or network dependency ship.
import { ElevenLabsClient } from '@elevenlabs/elevenlabs-js';
import { readFile,writeFile,mkdir,rename,stat } from 'node:fs/promises';
import { createWriteStream } from 'node:fs';
import { pipeline } from 'node:stream/promises';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
const root=fileURLToPath(new URL('../',import.meta.url));
const folder=path.join(root,'assets/ending/audio');await mkdir(folder,{recursive:true});
const plan=JSON.parse(await readFile(path.join(root,'canon/ENDING_MUSIC.json'),'utf8'));
const output=path.join(folder,'ending-score.mp3'),manifest=path.join(folder,'generation.json');
const sha=b=>createHash('sha256').update(b).digest('hex');
const request={prompt:plan.prompt,musicLengthMs:plan.music_length_seconds*1000,forceInstrumental:true,modelId:plan.model,outputFormat:plan.output_format};
try{
 const existing=await stat(output).then(()=>true,e=>{if(e.code!=='ENOENT')throw e;return false;});
 if(existing){const prior=JSON.parse(await readFile(manifest,'utf8'));if(prior.signature!==sha(JSON.stringify(request))||prior.sha256!==sha(await readFile(output)))throw Error('Existing ending score differs; preserve it before regenerating.');console.log('VERIFIED existing ending score');}
 else{
  if(!process.env.ELEVENLABS_API_KEY)throw Error('Developer audio credentials unavailable.');
  const result=await new ElevenLabsClient().music.compose(request,{timeoutInSeconds:240,maxRetries:0});
  await pipeline(result,createWriteStream(output+'.pending',{flags:'wx'}));await rename(output+'.pending',output);
  const bytes=await readFile(output);await writeFile(manifest,JSON.stringify({provider:'ElevenLabs',signature:sha(JSON.stringify(request)),sha256:sha(bytes),bytes:bytes.length,request},null,2));console.log('SAVED original65s ending score: '+bytes.length+' bytes');
 }
}catch(e){const secret=process.env.ELEVENLABS_API_KEY??'';const text=String(e.message??e);console.error(secret?text.split(secret).join('[redacted]'):text);process.exitCode=1;}
