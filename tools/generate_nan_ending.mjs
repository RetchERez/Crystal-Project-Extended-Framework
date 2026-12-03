// Developer-only generation. Credential contents are never logged or persisted.
import {ElevenLabsClient} from '@elevenlabs/elevenlabs-js';
import {readFile,writeFile,mkdir,stat} from 'node:fs/promises';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const root=fileURLToPath(new URL('../',import.meta.url));
const readJson=async p=>JSON.parse((await readFile(path.join(root,p),'utf8')).replace(/^\uFEFF/,''));
const digest=b=>createHash('sha256').update(b).digest('hex');
const config=await readJson('canon/ENDING_VOICE.json');
const plan=await readJson(config.voice_source);
const source='assets/prologue/audio/'+plan.voice_provenance_manifest;
const origin=await readJson(source);
if(origin.voiceId!==plan.voice_id||origin.name!==plan.voice_name)throw Error('Approved voice provenance mismatch');
const out=path.join(root,'assets/ending/voice');await mkdir(out,{recursive:true});
let client;
try{
 for(const line of config.lines){
  const request={text:line.text,modelId:plan.voice_model,outputFormat:'mp3_44100_128',voiceSettings:plan.voice_settings,seed:line.seed};
  const signature=digest(JSON.stringify({voiceId:plan.voice_id,request}));
  const audio=path.join(out,line.key+'.mp3'),meta=path.join(out,line.key+'.provenance.json');
  const old=await readFile(meta,'utf8').then(JSON.parse,e=>{if(e.code!=='ENOENT')throw e;return null;});
  if(old){
   const alignmentBytes=await readFile(path.join(out,line.key+'.alignment.json'));
   const alignment=JSON.parse(alignmentBytes.toString('utf8'));
   const spoken=alignment.alignment??alignment.normalizedAlignment;
   if(old.signature!==signature||digest(await readFile(audio))!==old.sha256||digest(alignmentBytes)!==old.alignmentSha256||spoken.characters.join('')!==line.text)throw Error('Cached request/audio/alignment changed: '+line.key);
   console.log('VERIFIED '+line.key);continue;
  }
  if(await stat(audio).then(()=>true,e=>{if(e.code!=='ENOENT')throw e;return false;}))throw Error('Untracked audio exists: '+line.key);
  if(!process.env.ELEVENLABS_API_KEY)throw Error('Developer audio credential unavailable in environment');
  client??=new ElevenLabsClient();
  console.log('GENERATING '+line.key);
  const result=await client.textToSpeech.convertWithTimestamps(plan.voice_id,request,{timeoutInSeconds:150,maxRetries:0});
  const bytes=Buffer.from(result.audioBase64,'base64');
  const alignment={alignment:result.alignment,normalizedAlignment:result.normalizedAlignment};
  if(!alignment.alignment?.characters?.length&&!alignment.normalizedAlignment?.characters?.length)throw Error('Provider returned no alignment');
  await writeFile(audio,bytes,{flag:'wx'});
  const alignmentBytes=Buffer.from(JSON.stringify(alignment,null,2)+'\n');
  await writeFile(path.join(out,line.key+'.alignment.json'),alignmentBytes,{flag:'wx'});
  const metadata={signature,sha256:digest(bytes),alignmentSha256:digest(alignmentBytes),bytes:bytes.length,text:line.text,voiceId:plan.voice_id,voiceName:plan.voice_name,model:plan.voice_model,voiceSettings:request.voiceSettings,seed:request.seed,provider:'ElevenLabs',origin:origin.origin,provenanceManifest:source,provenanceSha256:digest(await readFile(path.join(root,source))),requestedCharacters:line.text.length,generatedAt:new Date().toISOString(),alignmentFile:line.key+'.alignment.json'};
  await writeFile(meta,JSON.stringify(metadata,null,2)+'\n',{flag:'wx'});
  console.log('SAVED '+line.key+' '+bytes.length+' bytes');
 }
}catch(e){const secret=process.env.ELEVENLABS_API_KEY??'';let msg=String(e.message??e);if(secret)msg=msg.split(secret).join('[redacted]');console.error(msg);process.exitCode=1;}
