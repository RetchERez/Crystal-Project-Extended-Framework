// Developer-only generation. No credentials or external API are used by players.
import { ElevenLabsClient } from '@elevenlabs/elevenlabs-js';
import { createWriteStream } from 'node:fs';
import { mkdir, readFile, writeFile, rename, stat } from 'node:fs/promises';
import { pipeline } from 'node:stream/promises';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
const root = fileURLToPath(new URL('../', import.meta.url));
const dir = path.join(root, 'assets/pets/audio');
await mkdir(dir, { recursive: true });
const manifestFile = path.join(dir, 'generation.json');
const manifest = JSON.parse(await readFile(manifestFile, 'utf8').catch(e => {
  if(e.code !== 'ENOENT') throw e;
  return '{"provider":"ElevenLabs","clips":{}}';
}));
const clips = [
  {key:'cat', prompt:'One friendly domestic cat gives one clear, short natural meow. Gentle small pet interaction sound for a cozy fantasy RPG. Isolated dry recording with a clean quiet tail, no background, no music, no human voice, no purring or repeated meows.'},
  {key:'dog', prompt:'One friendly medium domestic dog gives one short warm woof bark. Gentle pet interaction sound for a cozy fantasy RPG, not aggressive or startling. Isolated dry recording with a clean quiet tail, no background, no music, no human voice, no growling or repeated barking.'}
];
const sha = b => createHash('sha256').update(b).digest('hex');
if(!process.env.ELEVENLABS_API_KEY) throw new Error('Load the author environment before generation');
const client = new ElevenLabsClient();
for(const clip of clips) {
  const output = path.join(dir, clip.key + '.mp3');
  if(manifest.clips[clip.key]) {
    if(sha(await readFile(output)) !== manifest.clips[clip.key].sha256) throw new Error('Existing pet sound differs from provenance');
    console.log('VERIFIED existing ' + clip.key); continue;
  }
  if(await stat(output).then(()=>true,e=>{if(e.code!=='ENOENT')throw e;return false;})) throw new Error('Untracked pet sound exists');
  try {
    console.log('GENERATING ' + clip.key);
    const audio = await client.textToSoundEffects.convert({text:clip.prompt,durationSeconds:2,
      modelId:'eleven_text_to_sound_v2',loop:false,promptInfluence:0.6,outputFormat:'mp3_44100_128'},
      {timeoutInSeconds:120,maxRetries:0});
    await pipeline(audio,createWriteStream(output+'.pending',{flags:'wx'}));
    const data=await readFile(output+'.pending');
    if(data.length<4000)throw new Error('Unexpected pet audio size');
    await rename(output+'.pending',output);
    manifest.clips[clip.key]={prompt:clip.prompt,model:'eleven_text_to_sound_v2',loop:false,
      requestedSeconds:2,format:'mp3_44100_128',bytes:data.length,sha256:sha(data)};
    await writeFile(manifestFile,JSON.stringify(manifest,null,2)+'\n');
    console.log('SAVED '+clip.key+' '+data.length+' bytes');
  } catch(e) {
    console.error(String(e.message??e).split(process.env.ELEVENLABS_API_KEY).join('[redacted]'));
    process.exitCode=1;break;
  }
}
