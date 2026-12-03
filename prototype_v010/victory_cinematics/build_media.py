"""Build a small, voice-free victory cue from the authored instrumental score."""
from pathlib import Path
import subprocess,json,hashlib
ROOT=Path(__file__).resolve().parents[2]
def build_media(output):
 import imageio_ffmpeg
 target=Path(output)/'Content/Audio/BGM/HollowStar/memory-return.mp3';target.parent.mkdir(parents=True,exist_ok=True)
 source=ROOT/'assets/prologue/audio/score.mp3'
 subprocess.run([imageio_ffmpeg.get_ffmpeg_exe(),'-hide_banner','-loglevel','error','-y','-ss','114','-i',str(source),'-t','12','-af','loudnorm=I=-24:TP=-4:LRA=7,afade=t=in:d=0.35,afade=t=out:st=11.0:d=1.0','-ar','44100','-ac','2','-c:a','libmp3lame','-b:a','128k','-map_metadata','-1',str(target)],check=True)
 assert 100000<target.stat().st_size<250000
 return target
if __name__=='__main__':
 import sys
 print(build_media(sys.argv[1]))
