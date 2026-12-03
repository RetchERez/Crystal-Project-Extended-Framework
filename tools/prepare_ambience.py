"""Developer-only offline mix preparation; no generation or API requests."""
import argparse
import array
import hashlib
import json
import math
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('ffmpeg', type=Path)
    args = parser.parse_args()
    assets = ROOT / 'assets/ambience'
    clips = json.loads((ROOT / 'canon/AMBIENCE_LOOPS.json').read_text())
    source_manifest = json.loads((assets / 'generation.json').read_text())['clips']
    destination = assets / 'mixed'
    destination.mkdir(exist_ok=True)
    report = dict(recipe='20-second mono 44.1kHz MP3; target RMS -24.44dBFS; pre-encode limiter -10.46dBFS; native bed gain 0.24-0.38', clips={})

    def decode(path):
        pcm = subprocess.run([str(args.ffmpeg), '-v', 'error', '-i', str(path), '-t', '20',
                              '-ac', '1', '-ar', '44100', '-f', 'f32le', '-'], check=True, capture_output=True).stdout
        samples = array.array('f', pcm)
        if len(samples) < 880000:
            raise ValueError('Incomplete decode: ' + path.name)
        rms = math.sqrt(sum(x*x for x in samples) / len(samples))
        peak = max(abs(x) for x in samples)
        return rms, peak

    for clip in clips:
        name = clip['key'] + '.mp3'
        source = assets / name
        digest = hashlib.sha256(source.read_bytes()).hexdigest()
        if digest != source_manifest[clip['key']]['sha256']:
            raise ValueError('Generated source hash differs: ' + name)
        rms, peak = decode(source)
        if rms < .000001:
            raise ValueError('Silent source requires review: ' + name)
        gain = .06 / rms
        target = destination / name
        subprocess.run([str(args.ffmpeg), '-v', 'error', '-y', '-i', str(source), '-t', '20',
                        '-af', f'volume={gain:.9f},alimiter=limit=0.3:level=false:latency=true',
                        '-ac', '1', '-ar', '44100', '-c:a', 'libmp3lame', '-b:a', '128k', str(target)], check=True)
        mixed_rms, mixed_peak = decode(target)
        print(f"MEASURE {clip['key']} rms={mixed_rms:.4f} peak={mixed_peak:.4f}", flush=True)
        if not .02 < mixed_rms < .08 or mixed_peak > .5:
            raise ValueError('Mixed ambience requires review: ' + name)
        report['clips'][clip['key']] = dict(source_sha256=digest, sha256=hashlib.sha256(target.read_bytes()).hexdigest(),
                                           source_rms=rms, source_peak=peak, gain=gain,
                                           mixed_rms=mixed_rms, mixed_peak=mixed_peak)
        print(f"MIXED {clip['key']} rms={mixed_rms:.4f} peak={mixed_peak:.4f}")
    (destination / 'mix.json').write_text(json.dumps(report, indent=2) + '\n')


if __name__ == '__main__':
    main()
