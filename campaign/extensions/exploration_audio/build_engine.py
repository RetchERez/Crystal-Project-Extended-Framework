"""Bounded one-method cave ambience branch; never overwrite its input."""
from pathlib import Path
import hashlib,json,subprocess
ROOT=Path(__file__).resolve().parents[3]
WORK=Path(__file__).resolve().parent
EXPECTED_INPUT_SHA='d3b020add83e9fc473849571f612c64fcc40d2c024b26f9e666b5d2fa662f21e'
def build_engine(source,output=None):
 source=Path(source).resolve();output=Path(output or WORK/'Candidate/engine.exe').resolve()
 if source==output:raise ValueError('Source overwrite prohibited')
 if hashlib.sha256(source.read_bytes()).hexdigest()!=EXPECTED_INPUT_SHA:raise ValueError('Unexpected current rounded-engine input')
 if not output.is_relative_to(WORK.resolve()):raise ValueError('Audio candidate must remain inside dedicated work directory')
 WORK.mkdir(exist_ok=True);output.parent.mkdir(exist_ok=True)
 subprocess.run(['dotnet','build',str(WORK/'AudioPatch.csproj'),'-c','Release','--nologo','-v','quiet'],check=True,capture_output=True,text=True)
 receipt=output.with_suffix('.scope.json')
 subprocess.run(['dotnet',str(WORK/'bin/Release/net6.0/AudioPatch.dll'),str(source),str(output),str(receipt)],check=True,capture_output=True,text=True)
 return output
if __name__=='__main__':
 import argparse
 parser=argparse.ArgumentParser(description='Patch an explicitly supplied pinned rounded-terrain engine')
 parser.add_argument('input_engine');parser.add_argument('--output');args=parser.parse_args()
 print(build_engine(args.input_engine,args.output))
