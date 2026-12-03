// Developer-only original voice previews. No reference audio, cloning or real-person imitation.
import {ElevenLabsClient} from '@elevenlabs/elevenlabs-js';
import {readFile,writeFile,mkdir} from 'node:fs/promises';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const root=fileURLToPath(new URL('../',import.meta.url));
const output=path.join(root,'assets/prologue/audio/nan_storyteller_v2');await mkdir(output,{recursive:true});
const manifestPath=path.join(output,'voice_design.json');
const digest=b=>createHash('sha256').update(b).digest('hex');
const voiceDescription='An unmistakably elderly woman of seventy-five, a grandmother and experienced storyteller addressing a room. A full, solid, resonant female alto with clearly aged vocal folds and the lived-in authority of a village elder. Fully voiced, well-supported speech, rounded chest resonance, precise consonants, steady natural vowels. Unhurried spoken storytelling with generous pauses between sentences, around 110 to 120 words per minute. Warm, plainspoken, attentive and occasionally stern. She speaks clearly and audibly to a person several feet away. Ordinary conversational projection throughout, consistent presence and natural human expression. Dry studio recording. Avoid breathy, hushed, whispered or ASMR delivery, young timbre, vocal fry, theatrical cackling, wobble, singing, echo and imitation of any real person.';
const request={voiceDescription,modelId:'eleven_multilingual_ttv_v2',outputFormat:'mp3_44100_128',
 text:"Come closer, dear. I'm Nan. Sit a while, and I'll tell you how it began. We thought the old castle was empty. Then the names started disappearing. Not from the books, mind you. From the people who loved them.",
 autoGenerateText:false,loudness:0,seed:19112027,guidanceScale:6,shouldEnhance:false};
const client=new ElevenLabsClient();
try{
 let manifest=await readFile(manifestPath,'utf8').then(JSON.parse,e=>{if(e.code!=='ENOENT')throw e;return null;});
 if(!manifest){
  const result=await client.textToVoice.design(request,{timeoutInSeconds:180,maxRetries:0});
  const previews=[];
  for(let i=0;i<result.previews.length;i++){
   const row=result.previews[i],bytes=Buffer.from(row.audioBase64,'base64');const file=`preview_${i}.mp3`;
   await writeFile(path.join(output,file),bytes,{flag:'wx'});
   previews.push({index:i,file,generatedVoiceId:row.generatedVoiceId,durationSeconds:row.durationSecs,mediaType:row.mediaType,sha256:digest(bytes),bytes:bytes.length});
  }
  manifest={provider:'ElevenLabs',method:'textToVoice.design',originalSynthetic:true,noReferenceRecording:true,noVoiceCloning:true,noRealPersonImitation:true,
   signature:digest(JSON.stringify(request)),request,previewText:result.text,previews};
  await writeFile(manifestPath,JSON.stringify(manifest,null,2)+'\n',{flag:'wx'});
 }
 const selected=process.argv[2];
 if(selected!==undefined && !manifest.savedVoice){
  const index=Number(selected);const preview=manifest.previews.find(p=>p.index===index);if(!preview)throw Error('Invalid preview index');
  const result=await client.textToVoice.create({voiceName:'Nan - Clear Elder Storyteller',voiceDescription,generatedVoiceId:preview.generatedVoiceId,
   labels:{gender:'female',age:'old',use_case:'narration',character:'Nan'}},{timeoutInSeconds:120,maxRetries:0});
  manifest.selectionIndex=index;manifest.selectionBasis='User preview choice when supplied; otherwise the measured unhurried-pace candidate, pending subjective listening.';
  manifest.savedVoice={voiceId:result.voiceId,name:result.name,category:result.category,description:result.description,labels:result.labels};
  await writeFile(manifestPath,JSON.stringify(manifest,null,2)+'\n');
 }
 console.log(JSON.stringify({previews:manifest.previews.map(p=>({index:p.index,file:p.file,seconds:p.durationSeconds})),savedVoice:manifest.savedVoice?.name??null}));
}catch(error){const key=process.env.ELEVENLABS_API_KEY??'';console.error(key?String(error.message??error).split(key).join('[redacted]'):String(error.message??error));process.exitCode=1;}
