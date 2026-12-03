"""Package original ending media; no network call occurs during release builds."""
from pathlib import Path
import hashlib,json,shutil,sys
ROOT=Path(__file__).resolve().parents[2]
NAMES=('restored-gate.png','rebuilding.png','nan.png','home.png')
def build_media(output):
 output=Path(output);pictures=output/'Content/HollowStar/Ending';pictures.mkdir(parents=True,exist_ok=True)
 for name in NAMES:shutil.copy2(ROOT/'assets/ending/final'/name,pictures/name)
 source=ROOT/'assets/ending/voice/ending-narrated.mp3';provenance=json.loads(source.with_suffix('.provenance.json').read_text())
 qa=json.loads((ROOT/'work/release_hardening_20261202/audio/QA.json').read_text())
 assert qa['passed'] and qa['decoded_seconds']==65 and qa['full_decode_passed']
 assert hashlib.sha256(source.read_bytes()).hexdigest()==provenance['sha256']==qa['sha256']
 assert provenance['noTimeStretch'] and provenance['noVoiceCloneCreated']
 sys.path.insert(0,str(ROOT/'prototype_v010/tools'));from canonical_ending import PANELS
 assert qa['lines'][0]['text']==PANELS[1]['text']
 assert "Nan: '"+qa['lines'][1]['text']+"'"==PANELS[3]['text']
 for line in qa['lines']:assert line['full_text_aligned'] and line['after_speech_to_panel_seconds']>=.25 and line['minimum_active_voice_margin_db']>=5.9
 target=output/'Content/Audio/BGM/HollowStar/ending.mp3';target.parent.mkdir(parents=True,exist_ok=True)
 # The offline master already has aligned complete voice tails, music ducking
 # and the final cadence. Re-normalizing during packaging would change the mix.
 shutil.copy2(source,target)
 assert 900000<target.stat().st_size<1200000
 return [*(pictures/name for name in NAMES),target]
if __name__=='__main__':
 import sys
 print([str(p)for p in build_media(sys.argv[1])])
