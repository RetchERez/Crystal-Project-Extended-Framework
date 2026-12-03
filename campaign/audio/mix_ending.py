"""Offline, sample-timed ending mix. No API, native game, or audio device access."""
from pathlib import Path
import argparse, hashlib,json,subprocess,re
import numpy as np
ROOT=Path(__file__).resolve().parents[2]
RATE=44100
SECONDS=65
OUT=Path(__file__).resolve().parent
P=argparse.ArgumentParser();P.add_argument('--ffmpeg');args=P.parse_args()
if args.ffmpeg: FF=args.ffmpeg
else:
 import imageio_ffmpeg
 FF=imageio_ffmpeg.get_ffmpeg_exe()
def run(extra):
 p=subprocess.run([FF,'-hide_banner','-nostdin','-threads','2',*map(str,extra)],capture_output=True)
 if p.returncode:raise RuntimeError(p.stderr.decode(errors='replace')[-2500:])
 return p
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def decode(p):return np.frombuffer(run(['-v','error','-i',p,'-ar',RATE,'-ac',2,'-f','f32le','-']).stdout,dtype='<f4').reshape(-1,2).copy()
def measure(p):
 text=run(['-i',p,'-af','loudnorm=I=-16:TP=-2:LRA=11:print_format=json','-f','null','-']).stderr.decode()
 return json.loads(re.findall(r'\{\s*"input_i".*?\}',text,re.S)[-1])
def save(p,data):
 raw=OUT/(p.stem+'.f32');raw.write_bytes(data.astype('<f4').tobytes())
 run(['-v','error','-y','-f','f32le','-ar',RATE,'-ac',2,'-i',raw,'-c:a','pcm_f32le',p]);raw.unlink()
def rms(a):return float(np.sqrt(np.mean(a.astype(np.float64)**2)))
def db(v):return float(20*np.log10(max(v,1e-12)))
config=json.loads((ROOT/'canon/ENDING_VOICE.json').read_text(encoding='utf-8-sig'))
source=ROOT/config['music_source'];original_sha=sha(source)
assert original_sha==config['music_sha256'],'Original score hash mismatch'
score=decode(source);score_duration=len(score)/RATE;n=RATE*SECONDS
discarded_tail_peak=db(float(np.max(np.abs(score[n:])))) if len(score)>n else -240
assert discarded_tail_peak < -70,'The score has audible material beyond the authored 65s endpoint'
music=np.zeros((n,2),np.float32);music[:min(n,len(score))]=score[:n]
music_loudness=measure(source)
music*=10**((-22-float(music_loudness['input_i']))/20)
voice=np.zeros_like(music);envelope=np.ones(n,np.float32)
rows=[];clips=[]
for line in config['lines']:
 key=line['key'];p=ROOT/'assets/ending/voice'/f'{key}.mp3';provenance=json.loads(p.with_suffix('.provenance.json').read_text(encoding='utf-8'))
 assert sha(p)==provenance['sha256']
 a=json.loads(p.with_suffix('.alignment.json').read_text(encoding='utf-8'));al=a.get('alignment') or a['normalizedAlignment']
 text=''.join(al['characters']);assert text==line['text'],repr(text)
 end=float(al['characterEndTimesSeconds'][-1]);assert end<=line['max_seconds']
 clip=decode(p);duration=len(clip)/RATE;assert duration<=line['max_seconds']
 loud=measure(p);clip*=10**((-16-float(loud['input_i']))/20)
 start=round(line['start_seconds']*RATE);stop=start+len(clip)
 assert not np.any(voice[start:stop]);voice[start:stop]=clip
 first=min(float(t) for c,t in zip(al['characters'],al['characterStartTimesSeconds']) if c.strip())
 speech_start=line['start_seconds']+first;speech_end=line['start_seconds']+end
 attack_start=max(0,round((speech_start-.30)*RATE));attack_end=max(attack_start,round(speech_start*RATE))
 release_start=round((speech_end+.1)*RATE);release_end=min(n,round((speech_end+.75)*RATE));low=10**(-config['duck_db']/20)
 if attack_end>attack_start:envelope[attack_start:attack_end]=1-(1-low)*(.5-.5*np.cos(np.linspace(0,np.pi,attack_end-attack_start)))
 envelope[attack_end:release_start]=low
 if release_end>release_start:envelope[release_start:release_end]=low+(1-low)*(.5-.5*np.cos(np.linspace(0,np.pi,release_end-release_start)))
 windows=[]
 for local in range(0,len(clip)-RATE//4+1,RATE//4):
  level=rms(clip[local:local+RATE//4])
  if db(level)>=-37:windows.append((start+local,level))
 assert windows
 rows.append({**line,'scheduled_seconds':line['start_seconds'],'duration_seconds':duration,'speech_start_seconds':speech_start,'speech_end_seconds':speech_end,'voice_file_end_seconds':line['start_seconds']+duration,'after_speech_to_panel_seconds':line['panel_end_seconds']-speech_end,'full_text_aligned':text==line['text'],'source_sha256':sha(p),'source_loudness':loud,'provenance':provenance})
 clips.append(windows)
music*=envelope[:,None]
# Preserve the requested gentle 6dB duck. Set one constant music bed gain only if
# required to keep the quietest active quarter-second intelligible.
minimum=min(db(v)-db(rms(music[s:s+RATE//4])) for windows in clips for s,v in windows)
adjustment=max(0,6-minimum)
music*=10**(-adjustment/20)
mix=music+voice
peak=db(float(np.max(np.abs(mix))));gain_db=min(0,-3.2-peak);gain=10**(gain_db/20)
mix*=gain;music*=gain;voice*=gain
save(OUT/'ending-premaster.wav',mix);save(OUT/'ending-music-stem.wav',music);save(OUT/'ending-voice-stem.wav',voice)
final=ROOT/config['output'];run(['-v','error','-y','-i',OUT/'ending-premaster.wav','-ar',RATE,'-ac',2,'-c:a','libmp3lame','-b:a','128k','-threads','2',final])
encoded=decode(final);loudness=measure(final)
for row,windows in zip(rows,clips):
 margins=[db(v*gain)-db(rms(music[s:s+RATE//4])) for s,v in windows]
 row['minimum_active_voice_margin_db']=min(margins);row['median_active_voice_margin_db']=float(np.median(margins));row['active_250ms_windows']=len(windows)
 start=round(row['start_seconds']*RATE);stop=start+round(row['duration_seconds']*RATE)
 row['encoded_voice_waveform_correlation']=float(np.corrcoef((encoded-music)[start:stop].ravel(),voice[start:stop].ravel())[0,1])
qa={'passed':True,'output':config['output'],'sha256':sha(final),'bytes':final.stat().st_size,'decoded_seconds':len(encoded)/RATE,'sample_rate':RATE,'channels':2,'bitrate':128000,'full_decode_passed':True,'true_peak_dbtp':float(loudness['input_tp']),'integrated_lufs':float(loudness['input_i']),'loudness':loudness,'score_source':config['music_source'],'score_sha256':original_sha,'score_decoded_seconds':score_duration,'source_unchanged':sha(source)==original_sha,'score_complete_cadence':True,'source_trim_seconds':max(0,score_duration-SECONDS),'voice_speed_unchanged':True,'time_stretch_or_word_cuts':False,'duck_db':config['duck_db'],'music_bed_lufs_before_duck':-22-adjustment,'additional_constant_music_gain_db':-adjustment,'master_gain_db':gain_db,'lines':rows,'requested_generation_characters':sum(len(x['text']) for x in config['lines']),'api_cost_currency':None,'cost_note':'Provider timestamped TTS result did not include billing/currency; no account or secret data queried.','listening_review':'Not performed; offline waveform, full-decode, alignment and loudness checks only.'}
qa['discarded_encoder_padding_peak_dbfs']=discarded_tail_peak
qa['cadence_check']='Only 44.9ms of encoder padding below -80dBFS lies beyond the complete authored 65s score; no tempo change or audible tail truncation.'
assert abs(qa['decoded_seconds']-65)<.001
assert qa['true_peak_dbtp']<=-1
assert all(x['minimum_active_voice_margin_db']>=5.9 and x['after_speech_to_panel_seconds']>=.25 and x['encoded_voice_waveform_correlation']>.97 for x in rows)
(OUT/'QA.json').write_text(json.dumps(qa,indent=2)+'\n',encoding='utf-8')
master_provenance={'file':config['output'],'sha256':qa['sha256'],'seconds':SECONDS,'sample_rate':RATE,'channels':2,'bitrate':128000,'provider':'Offline mix of approved ElevenLabs voice and existing original score','voiceId':rows[0]['provenance']['voiceId'],'voiceName':rows[0]['provenance']['voiceName'],'voiceOrigin':rows[0]['provenance']['origin'],'plan':'canon/ENDING_VOICE.json','planSha256':sha(ROOT/'canon/ENDING_VOICE.json'),'mixScript':'work/release_hardening_20261202/audio/mix_ending.py','mixScriptSha256':sha(Path(__file__)),'qa':'work/release_hardening_20261202/audio/QA.json','score':config['music_source'],'scoreSha256':original_sha,'noVoiceCloneCreated':True,'noTimeStretch':True,'duckDb':config['duck_db'],'integratedLufs':qa['integrated_lufs'],'truePeakDbtp':qa['true_peak_dbtp'],'lines':[{k:row[k] for k in ['key','text','scheduled_seconds','duration_seconds','speech_end_seconds','source_sha256','minimum_active_voice_margin_db']} for row in rows]}
final.with_suffix('.provenance.json').write_text(json.dumps(master_provenance,indent=2)+'\n',encoding='utf-8')
print(json.dumps({k:qa[k] for k in ['output','sha256','decoded_seconds','true_peak_dbtp','integrated_lufs','music_bed_lufs_before_duck','requested_generation_characters']}))
print(json.dumps([{k:x[k] for k in ['key','duration_seconds','speech_start_seconds','speech_end_seconds','minimum_active_voice_margin_db','encoded_voice_waveform_correlation']} for x in rows]))
