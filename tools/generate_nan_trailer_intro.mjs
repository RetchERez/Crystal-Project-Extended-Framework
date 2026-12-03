import { ElevenLabsClient } from '@elevenlabs/elevenlabs-js';
import { readFile,writeFile,mkdir } from 'node:fs/promises';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
const root=fileURLToPath(new URL('../',import.meta.url));
const plan=JSON.parse(await readFile(path.join(root,'canon/PROLOGUE.json'),'utf8'));
const provenance=JSON.parse(await readFile(path.join(root,'assets/prologue/audio',plan.voice_provenance_manifest),'utf8'));
if(provenance.voiceId!==plan.voice_id||provenance.name!==plan.voice_name)throw Error('Nan voice provenance mismatch');
const out=path.join(root,'work/trailer_20261123/Audio');await mkdir(out,{recursive:true});
const request={text:"Hi, I'm Nan!",modelId:plan.voice_model,outputFormat:'mp3_44100_128',voiceSettings:plan.voice_settings,seed:171925};
try{
 if(!process.env.ELEVENLABS_API_KEY)throw Error('Developer audio credentials unavailable');
 const result=await new ElevenLabsClient().textToSpeech.convertWithTimestamps(plan.voice_id,request,{timeoutInSeconds:120,maxRetries:0});
 const bytes=Buffer.from(result.audioBase64,'base64');await writeFile(path.join(out,'nan-intro.mp3'),bytes);
 await writeFile(path.join(out,'nan-intro.alignment.json'),JSON.stringify(result.alignment??result.normalizedAlignment,null,2));
 await writeFile(path.join(out,'nan-intro.provenance.json'),JSON.stringify({text:request.text,voiceId:plan.voice_id,voiceName:plan.voice_name,origin:provenance.origin,sha256:createHash('sha256').update(bytes).digest('hex'),model:plan.voice_model,voiceSettings:request.voiceSettings},null,2));console.log('Saved approved-voice Nan trailer greeting');
}catch(e){const secret=process.env.ELEVENLABS_API_KEY??'';const t=String(e.message??e);console.error(secret?t.split(secret).join('[redacted]'):t);process.exitCode=1;}
