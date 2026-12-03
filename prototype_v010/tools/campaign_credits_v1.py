"""Build original campaign-only native credits and a bounded consumer bridge."""
from pathlib import Path
import hashlib
import subprocess
import textwrap
import json
ROOT = Path(__file__).resolve().parents[2]
OUTPUT_PATH = 'Content/HollowStar/CREDITS.txt'
PAYLOAD = 'payload/campaign-credits.txt'
PIN = 'b8d1573a94ec5c83b51fa7debf417465e4bd2b6ba82e5f4f4d4339de7021af88'

def credits_text():
    lines = []
    for line in (ROOT/'framework/HOLLOW_STAR_CREDITS.txt').read_text(encoding='utf8').splitlines():
        line = line.strip()
        if not line: continue
        if line.startswith('THE HOLLOW STAR'): lines.append('*The Hollow Star'); continue
        if line == 'SPECIAL THANKS': lines.append('*SpecialThanks'); continue
        if line.startswith('Creative direction'): lines.append('*AI-assisted production')
        if line.startswith('Narration,'): lines.append('*Audio')
        if line.startswith('Original Crystal'): lines.append('*Original game')
        if line.startswith('Mono.Cecil'): lines.append('*Libraries')
        lines.append('|'.join(textwrap.wrap(line, width=64, break_long_words=False, break_on_hyphens=False)))
    text = '\n'.join(lines)+'\n'
    assert text.splitlines()[-1] == 'Dedicated to my mom, Patricia'
    assert chr(0x2014) not in text
    return text

def add_package_credits(manifest, entries):
    data=credits_text().encode('utf8');sha=hashlib.sha256(data).hexdigest()
    manifest['outputs'][:]=[o for o in manifest['outputs'] if o['path']!=OUTPUT_PATH]
    manifest['outputs'].append(dict(path=OUTPUT_PATH,kind='file',source=None,payload=PAYLOAD,sha256=sha,bytes=len(data),payloadSha256=sha))
    entries[PAYLOAD]=data
    return dict(path=OUTPUT_PATH,sha256=sha,bytes=len(data))

def build_engine(source,target,helper,expected_input_sha256=PIN):
    source,target,helper=map(Path,(source,target,helper));target.parent.mkdir(parents=True,exist_ok=True)
    assert source.resolve()!=target.resolve()
    assert hashlib.sha256(source.read_bytes()).hexdigest()==expected_input_sha256
    project=ROOT/'prototype_v010/credits_patch/CreditsPatch.csproj'
    subprocess.run(['dotnet','build',str(project),'-c','Release','--nologo','-v','quiet'],check=True)
    scope=target.with_suffix('.credits-scope.json')
    subprocess.run(['dotnet',str(project.parent/'bin/Release/net6.0/CreditsPatch.dll'),str(source),str(target),str(helper),str(scope),expected_input_sha256],check=True)
    return json.loads(scope.read_text())
