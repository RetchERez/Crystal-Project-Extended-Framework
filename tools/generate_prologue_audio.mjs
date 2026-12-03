// Developer-only ElevenLabs generation. No network dependency or credentials ship.
import { ElevenLabsClient } from '@elevenlabs/elevenlabs-js';
import { readFile, writeFile, mkdir, stat, rename } from 'node:fs/promises';
import { createWriteStream } from 'node:fs';
import { pipeline } from 'node:stream/promises';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
const root=fileURLToPath(new URL('../',import.meta.url));
const plan=JSON.parse(await readFile(path.join(root,'canon/PROLOGUE.json'),'utf8'));
const output=path.join(root,'assets/prologue/audio'); await mkdir(output,{recursive:true});
const manifestPath=path.join(output,'generation.json');
const manifest=JSON.parse(await readFile(manifestPath,'utf8').catch(e=>{if(e.code!=='ENOENT')throw e;return '{"provider":"ElevenLabs","clips":{}}';}));
const digest=b=>createHash('sha256').update(b).digest('hex');
if(!process.env.ELEVENLABS_API_KEY)throw Error('Load the developer .env.local file.');
const client=new ElevenLabsClient();
const selected=process.argv[2];
const provenanceManifest=plan.voice_provenance_manifest;
const provenancePath=path.join(output,provenanceManifest);
const verifiedVoice=JSON.parse(await readFile(provenancePath,'utf8'));
const available=await client.voices.getAll();
if(!available.voices.some(v=>v.voiceId===plan.voice_id && v.name===plan.voice_name))throw Error('Selected existing user voice is missing or renamed.');
if(verifiedVoice.voiceId!==plan.voice_id || verifiedVoice.name!==plan.voice_name)throw Error('Voice provenance does not match canonical voice.');
async function existing(key,signature,spokenSignature,metadata){
  const row=manifest.clips[key],file=path.join(output,key+'.mp3');
  if(row){
    if(digest(await readFile(file))!==row.sha256)throw Error('Existing asset bytes changed: '+key);
    const identicalSpeech=spokenSignature && (row.spokenSignature===spokenSignature ||
      (!row.spokenSignature && row.text===metadata.text && row.voiceId===metadata.voiceId && row.model===metadata.model));
    if(row.signature!==signature && !identicalSpeech)throw Error('Existing asset request changed: '+key+'; archive it explicitly before regeneration.');
    // Context guides delivery but is never spoken. Preserve the original request signature
    // and verified audio when only neighbouring narration changed.
    if(spokenSignature){row.spokenSignature=spokenSignature;row.currentContextSignature=signature;}
    await writeFile(manifestPath,JSON.stringify(manifest,null,2)+'\n');
    console.log('VERIFIED '+key);return true;
  }
  if(await stat(file).then(()=>true,e=>{if(e.code!=='ENOENT')throw e;return false;}))throw Error('Untracked output exists: '+key);
  return false;
}
async function record(key,signature,metadata){const bytes=await readFile(path.join(output,key+'.mp3'));manifest.clips[key]={signature,sha256:digest(bytes),bytes:bytes.length,...metadata};await writeFile(manifestPath,JSON.stringify(manifest,null,2)+'\n');console.log('SAVED '+key+' '+bytes.length+' bytes');}
try {
  const voices=[...plan.scenes,{...plan.welcome,isWelcome:true}];
  for(let index=0;index<voices.length;index++){
    const scene=voices[index],key='voice_'+index;
    if(scene.silent){console.log('SILENT '+key);continue;}
    if(selected && selected!=='voices' && selected!==key)continue;
    const voiceId=scene.voice_id??plan.voice_id,voiceName=scene.voice_name??plan.voice_name;
    const request={text:scene.text,modelId:plan.voice_model,outputFormat:'mp3_44100_128',
      voiceSettings:plan.voice_settings??{stability:0.74,similarityBoost:0.8,style:scene.isWelcome?0.08:0.12,useSpeakerBoost:true,speed:scene.isWelcome?0.78:0.84},
      previousText:scene.isWelcome?undefined:plan.scenes[index-1]?.text,nextText:scene.isWelcome?undefined:plan.scenes[index+1]?.text,seed:scene.voice_seed??171919+index};
    const signature=digest(JSON.stringify({voice:voiceId,request}));
    const {previousText,nextText,...spokenRequest}=request;
    const spokenSignature=digest(JSON.stringify({voice:voiceId,request:spokenRequest}));
    const metadata={voice:voiceName,voiceId,model:plan.voice_model,text:scene.text,spokenSignature,
      voiceSettings:request.voiceSettings,delivery:plan.delivery??'Warm expressive animated-fantasy storytelling, fully voiced, clear and unhurried.',
      provenance:{method:'Existing user-created ElevenLabs voice',origin:verifiedVoice.origin,
        metadataManifest:provenanceManifest,metadataManifestSha256:digest(await readFile(provenancePath))}};
    if(await existing(key,signature,spokenSignature,metadata))continue;
    console.log('GENERATING '+key);
    const result=await client.textToSpeech.convertWithTimestamps(voiceId,request,{timeoutInSeconds:180,maxRetries:0});
    await writeFile(path.join(output,key+'.mp3'),Buffer.from(result.audioBase64,'base64'),{flag:'wx'});
    await writeFile(path.join(output,key+'.alignment.json'),JSON.stringify({alignment:result.alignment,normalizedAlignment:result.normalizedAlignment},null,2)+'\n');
    await record(key,signature,metadata);
  }
  const prompt=plan.music_prompt??'Original instrumental 16-bit fantasy JRPG introduction, 130 seconds, no vocals.';
  const musicSeconds=plan.music_length_seconds??130;
  const key='score',request=plan.music_composition_plan
    ?{compositionPlan:plan.music_composition_plan,respectSectionsDurations:true,seed:20261119,modelId:'music_v1',outputFormat:'mp3_44100_128'}
    :{prompt,musicLengthMs:musicSeconds*1000,forceInstrumental:true,modelId:'music_v1',outputFormat:'mp3_44100_128'};
  const signature=digest(JSON.stringify(request));
  if((!selected || selected==='score') && !await existing(key,signature)){
    console.log('GENERATING score');
    const audio=await client.music.compose(request,{timeoutInSeconds:240,maxRetries:0});
    await pipeline(audio,createWriteStream(path.join(output,key+'.pending'),{flags:'wx'}));
    await rename(path.join(output,key+'.pending'),path.join(output,key+'.mp3'));
    await record(key,signature,{model:request.modelId,prompt,compositionPlan:plan.music_composition_plan,requestedSeconds:musicSeconds});
  }
} catch(error){console.error(String(error.message??error).split(process.env.ELEVENLABS_API_KEY).join('[redacted]'));process.exitCode=1;}
