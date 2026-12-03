// Developer-only asset generation. The distributed game has no API dependency.
import { ElevenLabsClient } from "@elevenlabs/elevenlabs-js";
import { createWriteStream } from "node:fs";
import { readFile, writeFile, mkdir, rename, stat } from "node:fs/promises";
import { createHash } from "node:crypto";
import { pipeline } from "node:stream/promises";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = fileURLToPath(new URL("../", import.meta.url));
const plan = JSON.parse(await readFile(path.join(root, "canon/AMBIENCE_LOOPS.json"), "utf8"));
const destination = path.join(root, "assets/ambience");
await mkdir(destination, { recursive: true });
const manifestPath = path.join(destination, "generation.json");
const manifest = JSON.parse(await readFile(manifestPath, "utf8").catch(error => {
  if (error.code !== "ENOENT") throw error;
  return '{"provider":"ElevenLabs","clips":{}}';
}));
const digest = bytes => createHash("sha256").update(bytes).digest("hex");
if (!process.env.ELEVENLABS_API_KEY) throw new Error("Use npm run generate:ambience so Node loads .env.local.");
const client = new ElevenLabsClient();
const selected = process.argv[2];
if (plan.some(clip => clip.prompt.length > 450)) throw new Error("Ambience prompts must fit the API's 450-character limit.");
if (selected && !plan.some(clip => clip.key === selected)) throw new Error("Unknown ambience key.");
for (const clip of plan.filter(clip => !selected || clip.key === selected)) {
  const output = path.join(destination, clip.key + ".mp3");
  const prior = manifest.clips[clip.key];
  if (prior) {
    if (digest(await readFile(output)) !== prior.sha256) throw new Error("Existing ambience differs from its manifest: " + clip.key);
    if (prior.prompt !== clip.prompt) throw new Error("Prompt changed for an existing clip. Review before spending credits again: " + clip.key);
    console.log("VERIFIED existing " + clip.key);
    continue;
  }
  if (await stat(output).then(() => true, error => {
    if (error.code !== "ENOENT") throw error;
    return false;
  })) throw new Error("Untracked audio already exists; refusing to regenerate: " + clip.key);
  console.log("GENERATING " + clip.key);
  try {
    const audio = await client.textToSoundEffects.convert({
      text: clip.prompt,
      durationSeconds: 20,
      modelId: "eleven_text_to_sound_v2",
      loop: true,
      promptInfluence: 0.5,
      outputFormat: "mp3_44100_128",
    }, { timeoutInSeconds: 180, maxRetries: 0 });
    await pipeline(audio, createWriteStream(output + ".pending", { flags: "wx" }));
    const bytes = await readFile(output + ".pending");
    if (bytes.length < 12000) throw new Error("Generated audio is unexpectedly short.");
    await rename(output + ".pending", output);
    manifest.clips[clip.key] = { prompt: clip.prompt, model: "eleven_text_to_sound_v2", loop: true,
      requestedSeconds: 20, format: "mp3_44100_128", bytes: bytes.length, sha256: digest(bytes) };
    await writeFile(manifestPath, JSON.stringify(manifest, null, 2) + "\n");
    console.log("SAVED " + clip.key + " " + bytes.length + " bytes");
  } catch (error) {
    console.error(String(error.message ?? error).split(process.env.ELEVENLABS_API_KEY).join("[redacted]"));
    process.exitCode = 1;
    break;
  }
}
