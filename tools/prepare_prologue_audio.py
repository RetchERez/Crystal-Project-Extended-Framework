"""Reproducible, offline-only voice/music mixing and verification (Python 3.11 stdlib).

Run: py -3.11 tools/prepare_prologue_audio.py [--verify]
FFmpeg can be overridden with --ffmpeg. No generation API or credential access.
MP3 packets have encoder padding; gapless decoded sample counts define exact duration.
"""
from __future__ import annotations

import argparse
from array import array
import hashlib
import json
import math
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import textwrap
import zlib

ROOT = Path(__file__).resolve().parents[1]
RATE = 48000
CHANNELS = 2
VOICE_LUFS = -18
MUSIC_LUFS = -22
MIX_LUFS = -16
MAX_TRUE_PEAK = -2.5
STORY_WPM = 116


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def run(ffmpeg, args):
    proc = subprocess.run([str(ffmpeg), '-hide_banner', '-nostdin', *args],
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if proc.returncode:
        raise RuntimeError(proc.stderr.decode('utf-8', 'replace'))
    return proc


def measure(ffmpeg, path, target=VOICE_LUFS, true_peak=MAX_TRUE_PEAK):
    result = run(ffmpeg, ['-i', str(path), '-af',
        f'loudnorm=I={target}:TP={true_peak}:LRA=11:print_format=json', '-f', 'null', '-'])
    log = result.stderr.decode('utf-8', 'replace')
    return json.loads(log[log.rfind('{'):log.rfind('}') + 1])


def pcm_stats(ffmpeg, path):
    pcm = run(ffmpeg, ['-v', 'error', '-i', str(path), '-ar', str(RATE),
        '-ac', str(CHANNELS), '-f', 'f32le', '-']).stdout
    values = array('f')
    values.frombytes(pcm)
    if not values or len(values) % CHANNELS:
        raise ValueError('Invalid or empty PCM: ' + str(path))
    peak = max(abs(v) for v in values)
    rms = math.sqrt(sum(v * v for v in values) / len(values))
    frames = len(values) // CHANNELS
    return dict(sample_frames=frames, decoded_seconds=frames / RATE,
                rms=rms, rms_dbfs=20 * math.log10(max(rms, 1e-15)),
                peak=peak, peak_dbfs=20 * math.log10(max(peak, 1e-15)))


def subtitle_cues(text, alignment, seconds, delay):
    if ''.join(alignment['characters']) != text:
        raise ValueError('Speech alignment differs from canonical subtitle text.')
    starts = alignment['characterStartTimesSeconds']
    ends = alignment['characterEndTimesSeconds']
    if len(starts) != len(text) or len(ends) != len(text):
        raise ValueError('Speech alignment character counts differ.')
    if any(not 0 <= a <= b for a, b in zip(starts, ends)) or any(a > b for a, b in zip(starts, starts[1:])):
        raise ValueError('Speech alignment has invalid timestamps.')
    if ends[-1] + delay > seconds:
        raise ValueError('Speech alignment extends beyond scene duration.')
    words = list(re.finditer(r'\S+', text))
    chunks = []
    cursor = 0
    while cursor < len(words):
        first = cursor
        candidates = []
        while cursor < len(words):
            candidate = text[words[first].start():words[cursor].end()]
            lines = textwrap.wrap(candidate, width=48, break_long_words=False, break_on_hyphens=False)
            if len(candidate) > 90 or len(lines) > 2 or any(len(line) > 48 for line in lines):
                break
            candidates.append(cursor)
            cursor += 1
        if not candidates:
            raise ValueError('Subtitle contains a word too long for its display.')
        last = candidates[-1]
        # Keep short sentences as individual dramatic beats.
        sentence_ends = [i for i in candidates if words[i].group()[-1] in '.!?']
        if sentence_ends:
            last = sentence_ends[0]
        start_char, end_char = words[first].start(), words[last].end()
        chunk = text[start_char:end_char]
        chunks.append(dict(start_frame=math.ceil((starts[start_char] + delay) * 60),
            spoken_end_frame=math.ceil((ends[end_char - 1] + delay) * 60),
            text='\n'.join(textwrap.wrap(chunk, width=48, break_long_words=False, break_on_hyphens=False))))
        cursor = last + 1
    for i, chunk in enumerate(chunks):
        chunk['end_frame'] = chunks[i+1]['start_frame'] if i+1 < len(chunks) else seconds*60
        if chunk['start_frame'] >= chunk['end_frame']:
            raise ValueError('Subtitle alignment yields an empty cue.')
        if chunk['end_frame'] < chunk['spoken_end_frame']:
            raise ValueError('Subtitle would disappear before its spoken words finish.')
    if ' '.join(' '.join(c['text'].split()) for c in chunks) != text:
        raise ValueError('Subtitle segmentation lost canonical words.')
    return chunks


def voice_timing(text, alignment):
    source_seconds = alignment['characterEndTimesSeconds'][-1] - alignment['characterStartTimesSeconds'][0]
    source_wpm = len(text.split()) / source_seconds * 60
    tempo = STORY_WPM / source_wpm if source_wpm > STORY_WPM else 1.0
    adjusted = dict(alignment)
    for key in ('characterStartTimesSeconds', 'characterEndTimesSeconds'):
        adjusted[key] = [t / tempo for t in alignment[key]]
    return tempo, adjusted, source_wpm


def sentence_pauses(text, alignment, minimum=.65, first_minimum=None):
    """Plan source-time silence cuts and move the exact same speech alignment."""
    if ''.join(alignment['characters']) != text:
        raise ValueError('Speech alignment differs from canonical text.')
    adjusted={key:list(value) if isinstance(value,list) else value for key,value in alignment.items()}
    edits=[]
    for number,match in enumerate(re.finditer(r'''[.!?]+["'\u2019\u201d]?\s+(?=\S)''',text)):
        previous=match.start()+len(match.group().rstrip())-1
        following=match.end()
        end=alignment['characterEndTimesSeconds'][previous]
        start=alignment['characterStartTimesSeconds'][following]
        target=first_minimum if number==0 and first_minimum is not None else minimum
        addition=max(0.0,target-(start-end))
        if addition<=1e-6:continue
        edits.append(dict(cut_seconds=(end+start)/2,insert_seconds=addition,
                          following_char_index=following,pause_seconds=start-end+addition))
        for key in ('characterStartTimesSeconds','characterEndTimesSeconds'):
            for index in range(following,len(text)):adjusted[key][index]+=addition
    return adjusted,edits


def apply_pause_edits(ffmpeg,source,output,edits,speech_end):
    """Splice exact silence into normalized PCM, with3ms joins to avoid clicks."""
    data=run(ffmpeg,['-v','error','-i',str(source),'-ar',str(RATE),'-ac',str(CHANNELS),'-f','f32le','-']).stdout
    samples=array('f');samples.frombytes(data)
    result=array('f');cursor=0;fade_frames=round(.003*RATE)
    for edit in edits:
        cut=round(edit['cut_seconds']*RATE)*CHANNELS
        if not cursor<=cut<=len(samples):raise ValueError('Sentence pause falls outside speech PCM.')
        segment=array('f',samples[cursor:cut])
        if cursor:
            for frame in range(min(fade_frames,len(segment)//CHANNELS)):
                for channel in range(CHANNELS):segment[frame*CHANNELS+channel]*=frame/fade_frames
        for frame in range(min(fade_frames,len(segment)//CHANNELS)):
            for channel in range(CHANNELS):segment[len(segment)-(frame+1)*CHANNELS+channel]*=frame/fade_frames
        result.extend(segment)
        result.extend(array('f',[0.0])*(round(edit['insert_seconds']*RATE)*CHANNELS))
        cursor=cut
    tail=array('f',samples[cursor:])
    if cursor:
        for frame in range(min(fade_frames,len(tail)//CHANNELS)):
            for channel in range(CHANNELS):tail[frame*CHANNELS+channel]*=frame/fade_frames
    result.extend(tail)
    # Trim only the trailing padding after the aligned last word.
    result=result[:round((speech_end+.25)*RATE)*CHANNELS]
    raw=output.with_suffix('.f32');raw.write_bytes(result.tobytes())
    run(ffmpeg,['-f','f32le','-ar',str(RATE),'-ac',str(CHANNELS),'-i',str(raw),'-c:a','pcm_f32le','-y',str(output)])
    return pcm_stats(ffmpeg,output)


def normalize(ffmpeg, source, output, target, start=None, duration=None, tempo=1.0, peak=-3):
    args = ['-i', str(source)]
    if start is not None:
        args.extend(['-ss', str(start)])
    if duration is not None:
        args.extend(['-t', str(duration)])
    if tempo != 1.0:
        args.extend(['-af', f'atempo={tempo:.12f}'])
    # Measure exactly the selected source segment, then normalize it in two passes.
    selected = output.with_name(output.stem + '_source.wav')
    run(ffmpeg, [*args, '-ar', str(RATE), '-ac', str(CHANNELS),
                 '-c:a', 'pcm_f32le', '-y', str(selected)])
    measured = measure(ffmpeg, selected, target, peak)
    filt = (f'loudnorm=I={target}:TP={peak}:LRA=11:linear=true:'
            f'measured_I={measured["input_i"]}:measured_TP={measured["input_tp"]}:'
            f'measured_LRA={measured["input_lra"]}:measured_thresh={measured["input_thresh"]}:'
            f'offset={measured["target_offset"]}:'
            'print_format=json')
    run(ffmpeg, ['-i', str(selected), '-af', filt, '-ar', str(RATE), '-ac',
                 str(CHANNELS), '-c:a', 'pcm_f32le', '-y', str(output)])
    return dict(source_loudness=measured, normalized_loudness=measure(ffmpeg, output),
                normalized_pcm=pcm_stats(ffmpeg, output))


def verify_file(ffmpeg, path, row):
    if sha(path) != row['sha256']:
        raise ValueError('Output hash mismatch: ' + str(path))
    stats = pcm_stats(ffmpeg, path)
    if stats['sample_frames'] != row['seconds'] * RATE:
        raise ValueError('Decoded duration mismatch: ' + str(path))
    loudness = measure(ffmpeg, path)
    if float(loudness['input_tp']) > MAX_TRUE_PEAK:
        raise ValueError('True peak exceeds headroom: ' + str(path))
    return stats, loudness


def export_timing(rows,plan):
    """The same verified mixes supply both native subtitles and audio deadlines."""
    scenes = [dict(index=r['index'], frames=r['frames'], seconds=r['seconds'],
                   cue=r['cue'], path=r['path'], sha256=r['sha256'], cues=r['cues'],
                   voice_end_frame=math.ceil(r['actual_voice_end_seconds'] * 60),
                   image_index=r['image_index'], audio_cue=r['audio_cue'],
                   audio_offset_frames=r['audio_offset_frames']) for r in rows]
    (ROOT/'canon/PROLOGUE_TIMING.json').write_text(json.dumps(dict(fps=60,opening=plan['opening'],landing=plan.get('landing'),duration_policy=plan.get('duration_policy',{'max_total_seconds':90}),scenes=scenes),indent=2)+'\n',encoding='utf-8')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--ffmpeg', type=Path)
    parser.add_argument('--verify', action='store_true')
    args = parser.parse_args()
    ffmpeg = args.ffmpeg or shutil.which('ffmpeg')
    if not ffmpeg or not Path(ffmpeg).is_file():
        raise FileNotFoundError('Pass an available ffmpeg executable with --ffmpeg.')
    audio = ROOT / 'assets/prologue/audio'
    output = ROOT / 'assets/prologue/mixed'
    output.mkdir(parents=True, exist_ok=True)
    plan = json.loads((ROOT / 'canon/PROLOGUE.json').read_text(encoding='utf-8'))
    generation = json.loads((audio / 'generation.json').read_text(encoding='utf-8-sig'))
    scenes = [*plan['scenes'], plan['welcome']]
    intro_count=len(plan['scenes'])
    intro_seconds=sum(s['seconds'] for s in plan['scenes'])
    welcome_seconds=plan['welcome']['seconds']
    maximum=plan.get('duration_policy',{}).get('max_total_seconds',90)
    if intro_count<2 or intro_seconds!=plan['total_seconds'] or min(s['seconds']for s in scenes)<=0 or intro_seconds+welcome_seconds>maximum or maximum>210:
        raise ValueError('Cinematic duration exceeds the authored user-approved budget.')
    inputs = {}
    for key in ['score', *('voice_' + str(i) for i,s in enumerate(scenes) if not s.get('silent'))]:
        record = generation['clips'][key]
        source = audio / (key + '.mp3')
        if sha(source) != record['sha256']:
            raise ValueError('Generated input hash mismatch: ' + key)
        if key.startswith('voice_'):
            scene = scenes[int(key.split('_')[1])]
            if record['text'] != scene['text']:
                raise ValueError('Generated speech differs from canon: ' + key)
            if record['voiceId'] != scene.get('voice_id', plan['voice_id']) or record['model'] != plan['voice_model']:
                raise ValueError('Generated narrator differs from canon: ' + key)
        inputs[key] = dict(sha256=record['sha256'], bytes=source.stat().st_size,
                          generation_signature=record['signature'],
                          spoken_signature=record.get('spokenSignature'))
        if key.startswith('voice_'):
            inputs[key]['alignment_sha256'] = sha(audio / (key + '.alignment.json'))
            inputs[key]['voice_id'] = record['voiceId']
            inputs[key]['provenance'] = record.get('provenance')
    fingerprint_data = dict(inputs=inputs, plan=plan, tool_sha256=sha(Path(__file__)),
                            ffmpeg_sha256=sha(Path(ffmpeg)), rate=RATE, channels=CHANNELS,
                            voice_lufs=VOICE_LUFS, music_lufs=MUSIC_LUFS, mix_lufs=MIX_LUFS)
    fingerprint = hashlib.sha256(json.dumps(fingerprint_data, sort_keys=True).encode()).hexdigest()
    manifest_path = output / 'mix.json'
    previous = json.loads(manifest_path.read_text()) if manifest_path.exists() else {}
    if previous.get('fingerprint') == fingerprint:
        for row in previous['tracks']:
            verify_file(ffmpeg, output / row['file'], row)
            print('VERIFIED', row['file'], row['seconds'], 'seconds', row['sha256'])
        export_timing(previous['scenes'],plan)
        return
    if args.verify:
        raise ValueError('Mix manifest is absent or stale. Run without --verify to prepare it.')
    rows = []
    score_offset = 0
    tracks = []
    with tempfile.TemporaryDirectory(prefix='hollow_star_mix_') as scratch:
        scratch = Path(scratch)
        for i, scene in enumerate(scenes):
            seconds = scene['seconds']
            if scene.get('silent'):
                lane=scratch/f'intro_voice_{i}.wav'
                run(ffmpeg,['-f','lavfi','-i','anullsrc=r=48000:cl=stereo','-t',str(seconds),'-c:a','pcm_f32le','-y',str(lane)])
                rows.append(dict(index=i,key=scene['key'],cue=200+i,seconds=seconds,frames=seconds*60,
                    image_index=scene['image_index'],sample_rate=RATE,channels=CHANNELS,
                    narrator=plan['voice_name'],narrator_voice_id=plan['voice_id'],voice_delay_seconds=0,
                    voice_seconds=0,voice_tempo_factor=1,voice_pitch_preserved=True,source_words_per_minute=0,
                    final_words_per_minute=0,sentence_pause_edits=[],actual_voice_start_seconds=0,
                    actual_voice_end_seconds=0,cues=[],score_offset_seconds=score_offset-plan['opening']['music_start_frame']/60,
                    voice_source=None,music_present=True,music_source=inputs['score'],mix_inputs=['continuous_intro_score'],
                    mix_filter='Silent landing; one native crash occurs after the black pause.',voice_measurements=None,music_measurements=None))
                score_offset+=seconds
                print('PREPARED silent landing lane',i,flush=True)
                continue
            voice = audio / f'voice_{i}.mp3'
            source_alignment = json.loads((audio / f'voice_{i}.alignment.json').read_text())['alignment']
            tempo, alignment, source_wpm = voice_timing(scene['text'], source_alignment)
            voice_normalized=scratch/f'voice_{i}_normalized.wav'
            voice_pcm=scratch/f'voice_{i}.wav'
            voice_measurements=normalize(ffmpeg,voice,voice_normalized,VOICE_LUFS,tempo=tempo)
            alignment,pauses=sentence_pauses(scene['text'],alignment,
                scene.get('minimum_sentence_pause_seconds',.65),scene.get('first_sentence_pause_seconds'))
            voice_stats=apply_pause_edits(ffmpeg,voice_normalized,voice_pcm,pauses,alignment['characterEndTimesSeconds'][-1])
            voice_seconds=voice_stats['decoded_seconds']
            delay=scene.get('voice_delay_seconds',.5)
            if voice_seconds + delay > seconds - 0.4:
                raise ValueError(f'Voice {i} cannot fit intact within its scene.')
            has_music=i<intro_count
            offset=max(0,score_offset-plan['opening']['music_start_frame']/60) if has_music else None
            # Each panel contributes only padded speech. The score is normalized
            # once and mixed once across all intro panels, with no internal fades.
            music_measurements = None
            delay_ms=round(delay*1000)
            filters = (f'[0:a]adelay={delay_ms}|{delay_ms},apad,atrim=end_sample={seconds * RATE},'
                f'alimiter=limit=0.78:level=false:latency=true,atrim=end_sample={seconds * RATE}[mix]')
            input_args = ['-i', str(voice_pcm)]
            lane = scratch / f'intro_voice_{i}.wav'
            run(ffmpeg, [*input_args, '-filter_complex', filters, '-map', '[mix]',
                '-ar', str(RATE), '-ac', str(CHANNELS), '-c:a', 'pcm_f32le', '-y', str(lane)])
            rows.append(dict(index=i, key=scene['key'], cue=200+i, seconds=seconds,
                frames=seconds*60,image_index=scene['image_index'],sample_rate=RATE,channels=CHANNELS,
                narrator=scene.get('voice_name', plan['voice_name']),
                narrator_voice_id=scene.get('voice_id', plan['voice_id']),
                voice_delay_seconds=delay, voice_seconds=voice_seconds,
                voice_tempo_factor=tempo, voice_pitch_preserved=True,
                source_words_per_minute=source_wpm,
                final_words_per_minute=len(scene['text'].split())/(alignment['characterEndTimesSeconds'][-1]-alignment['characterStartTimesSeconds'][0])*60,
                sentence_pause_edits=pauses,paused_pcm=voice_stats,
                actual_voice_start_seconds=delay+alignment['characterStartTimesSeconds'][0],
                actual_voice_end_seconds=delay+alignment['characterEndTimesSeconds'][-1],
                cues=subtitle_cues(scene['text'], alignment, seconds, delay),
                score_offset_seconds=offset, voice_source=inputs[f'voice_{i}'],
                music_present=has_music, music_source=inputs['score'] if has_music else None,
                mix_inputs=[f'voice_{i}', 'continuous_intro_score'] if has_music else [f'voice_{i}'],
                mix_filter=filters, voice_measurements=voice_measurements,
                music_measurements=None))
            score_offset+=seconds if has_music else 0
            print('PREPARED speech lane', i, flush=True)
        # Decode/encode the intro only once. There are no MP3 boundaries, score
        # normalization resets, fades, stops or play calls at panel transitions.
        score_pcm = scratch / 'continuous_score.wav'
        music_seconds=plan['music_length_seconds']
        music_measurements=normalize(ffmpeg,audio/'score.mp3',score_pcm,MUSIC_LUFS,0,music_seconds)
        concat_file = scratch / 'voices.txt'
        concat_file.write_text(''.join("file '"+(scratch/f'intro_voice_{i}.wav').as_posix()+"'\n" for i in range(intro_count)))
        voices_pcm = scratch / 'intro_voices.wav'
        run(ffmpeg, ['-f', 'concat', '-safe', '0', '-i', str(concat_file), '-c:a', 'pcm_f32le', '-y', str(voices_pcm)])
        intro_premix = scratch / 'intro_premix.wav'
        continuous_filter = (f'[0:a]apad,atrim=end_sample={intro_seconds*RATE}[voice];'
            f'[1:a]afade=t=in:st=0:d=0.7,afade=t=out:st={music_seconds-1}:d=1,'
            f'adelay={round(plan["opening"]["music_start_frame"]/60*1000)}|{round(plan["opening"]["music_start_frame"]/60*1000)},apad,atrim=end_sample={intro_seconds*RATE}[music];'
            '[voice][music]amix=inputs=2:duration=longest:normalize=0,'
            f'alimiter=limit=0.78:level=false:latency=true,atrim=end_sample={intro_seconds*RATE}[mix]')
        run(ffmpeg, ['-i', str(voices_pcm), '-i', str(score_pcm), '-filter_complex', continuous_filter,
            '-map', '[mix]', '-ar', str(RATE), '-ac', str(CHANNELS), '-c:a', 'pcm_f32le', '-y', str(intro_premix)])
        intro_final = scratch / 'intro_final.wav'
        normalize(ffmpeg,intro_premix,intro_final,MIX_LUFS,peak=-2.8)
        def encode(source, filename, seconds, cue, music_present):
            destination = output / filename
            pending = scratch / filename
            run(ffmpeg, ['-i', str(source), '-ar', str(RATE), '-ac', str(CHANNELS),
                '-c:a', 'libmp3lame', '-b:a', '192k', '-write_xing', '1', '-map_metadata', '-1', '-y', str(pending)])
            stats, loudness = pcm_stats(ffmpeg, pending), measure(ffmpeg, pending)
            if stats['sample_frames'] != seconds * RATE or float(loudness['input_tp']) > MAX_TRUE_PEAK:
                raise ValueError('Cinematic track failed exact-duration/peak guard: ' + filename)
            track = dict(file=filename, path='HollowStar/Prologue/'+filename, cue=cue,
                seconds=seconds, sha256=sha(pending), crc32=f'{zlib.crc32(pending.read_bytes()):08x}',
                bytes=pending.stat().st_size, music_present=music_present,
                measured_loudness=loudness, **stats)
            shutil.copyfile(pending, destination)
            print('PREPARED', filename, seconds, 'seconds', loudness['input_i'], 'LUFS', loudness['input_tp'], 'dBTP', flush=True)
            return track
        track = encode(intro_final, 'intro.mp3', intro_seconds, 200, True)
        track.update(mix_filter=continuous_filter, music_measurements=music_measurements)
        tracks.append(track)
        offset = 0
        for row in rows[:intro_count]:
            row.update(file=track['file'], path=track['path'], native_path=track['path'],
                sha256=track['sha256'], crc32=track['crc32'], bytes=track['bytes'],
                audio_cue=200, audio_offset_frames=offset, audio_track_seconds=intro_seconds,
                music_measurements=music_measurements, mix_filter=continuous_filter,
                playback=f'Single uninterrupted {intro_seconds}-second cue200')
            offset += row['frames']
        welcome_final = scratch / 'welcome_final.wav'
        normalize(ffmpeg,scratch/f'intro_voice_{intro_count}.wav',welcome_final,MIX_LUFS,peak=-2.8)
        welcome=encode(welcome_final,'welcome.mp3',welcome_seconds,200+intro_count,False)
        tracks.append(welcome)
        rows[intro_count].update(file=welcome['file'],path=welcome['path'],native_path=welcome['path'],
            sha256=welcome['sha256'], crc32=welcome['crc32'], bytes=welcome['bytes'],
            audio_cue=200+intro_count,audio_offset_frames=0,audio_track_seconds=welcome_seconds)
        # Retire earlier separate mixed intro assets only after both replacements
        # passed verification; the task's explicit backup retains rollback bytes.
        for index in range(len(scenes)):
            (output/f'scene_{index}.mp3').unlink(missing_ok=True)
    manifest=dict(schema=3,tracks=tracks,continuous_intro=True,opening=plan['opening'],intro_scene_count=intro_count,
        provider='ElevenLabs', offline_runtime=True,
        fingerprint=fingerprint, author='By RetchERezzed',
        narration_target_lufs=VOICE_LUFS, music_target_lufs=MUSIC_LUFS, mix_target_lufs=MIX_LUFS,
        true_peak_limit_dbtp=MAX_TRUE_PEAK, prologue_seconds=intro_seconds,
        prologue_frames=intro_seconds*60, welcome_seconds=welcome_seconds, welcome_frames=welcome_seconds*60,
        welcome_music=False,
        sample_rate=RATE, channels=CHANNELS,
        duration_definition='Exact gapless decoded PCM duration; MP3 packet padding is excluded.',
        subtitle_timing='60fps; start inclusive/end exclusive; blank before aligned speech; sentence cues hold through pauses.',
        listening_review='Objective loudness, true-peak, sample-count and alignment checks only; no subjective listening tool available.',
        fingerprint_inputs=fingerprint_data, scenes=rows)
    pending_manifest = output / 'mix.pending.json'
    pending_manifest.write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
    pending_manifest.replace(manifest_path)
    export_timing(rows,plan)
    print('WROTE', manifest_path)


if __name__ == '__main__':
    main()
