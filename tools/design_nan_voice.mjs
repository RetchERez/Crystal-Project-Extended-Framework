// Developer-only original synthetic voice design. No reference recording or cloning.
import { ElevenLabsClient } from '@elevenlabs/elevenlabs-js';
import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
const root=fileURLToPath(new URL('../',import.meta.url));
const output=path.join(root,'assets/prologue/audio/nan_original_v1');
await mkdir(output,{recursive:true});
const manifestPath=path.join(output,'voice_design.json');
const digest=b=>createHash('sha256').update(b).digest('hex');
const voiceDescription='An original elderly woman, about seventy years old, telling a dark fantasy story with quiet authority and human kindness. Her English voice is a warm, weathered low-to-mid alto, naturally aged with a faint dry grain and subtle breath texture, steady and clear rather than frail. Mature grandmotherly presence, thoughtful, grounded and quietly grave. Understated expressive acting suitable for a beautifully voiced fantasy anime elder and audiobook storyteller. Gentle rounded vowels, crisp consonants, restrained emotion and natural connected phrasing at a measured conversational pace around 145 to 155 words per minute. Soft warmth beneath serious memories. No young bright or sunny timbre, no coquettish delivery, no witch cackle, no exaggerated creak, no whispering, no singing, no imitation of a real person. Clean close studio recording.';
const request={voiceDescription,modelId:'eleven_multilingual_ttv_v2',
  outputFormat:'mp3_44100_128',text:"Easy, dear. I'm Nan. I felt the roots tremble when you fell. There is a free bed and a place at the table. But beyond our shelter, the castle's bells are ringing. The hillside breaks beneath you. Somewhere ahead, water runs toward daylight.",
  autoGenerateText:false,loudness:0,seed:17192026,guidanceScale:5,shouldEnhance:false};
const signature=digest(JSON.stringify(request));
let manifest;
try{manifest=JSON.parse(await readFile(manifestPath,'utf8'));}catch(e){if(e.code!=='ENOENT')throw e;}
if(manifest && manifest.signature!==signature)throw Error('Voice design changed. Archive explicitly rather than spending again.');
const client=new ElevenLabsClient();
try{
  if(!manifest){
    const result=await client.textToVoice.design(request,{timeoutInSeconds:180,maxRetries:0});
    const previews=[];
    for(let i=0;i<result.previews.length;i++){
      const preview=result.previews[i],bytes=Buffer.from(preview.audioBase64,'base64');
      const file=`preview_${i}.mp3`;
      await writeFile(path.join(output,file),bytes,{flag:'wx'});
      previews.push({index:i,file,generatedVoiceId:preview.generatedVoiceId,
        durationSeconds:preview.durationSecs,mediaType:preview.mediaType,
        sha256:digest(bytes),bytes:bytes.length});
    }
    manifest={provider:'ElevenLabs',method:'textToVoice.design',originalSynthetic:true,
      noReferenceRecording:true,noVoiceCloning:true,noRealPersonImitation:true,
      signature,request,previewText:result.text,previews,selectionIndex:0,
      selectionBasis:'First original generated candidate, following the explicit elderly-female design brief. No subjective listening tool available.'};
    await writeFile(manifestPath,JSON.stringify(manifest,null,2)+'\n',{flag:'wx'});
    console.log('DESIGNED '+previews.length+' original voice previews');
  }
  if(!manifest.savedVoice){
    const result=await client.textToVoice.create({voiceName:'Nan - Elder Hearthkeeper (Original)',
      voiceDescription,generatedVoiceId:manifest.previews[manifest.selectionIndex].generatedVoiceId,
      labels:{gender:'female',age:'old',use_case:'narration',character:'Nan'}},
      {timeoutInSeconds:120,maxRetries:0});
    manifest.savedVoice={voiceId:result.voiceId,name:result.name,category:result.category,
      description:result.description,labels:result.labels};
    await writeFile(manifestPath,JSON.stringify(manifest,null,2)+'\n');
    console.log('SAVED ORIGINAL VOICE '+result.voiceId+' '+result.name);
  }else console.log('VERIFIED ORIGINAL VOICE '+manifest.savedVoice.voiceId);
}catch(error){
  const secret=process.env.ELEVENLABS_API_KEY??'';
  console.error(secret?String(error.message??error).split(secret).join('[redacted]'):String(error.message??error));
  process.exitCode=1;
}
