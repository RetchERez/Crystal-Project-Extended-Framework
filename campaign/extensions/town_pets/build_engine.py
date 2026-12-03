from pathlib import Path
import sys,hashlib,subprocess
ROOT=Path(__file__).resolve().parents[3];WORK=Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT/'framework'));from build_runtime import compile_cs
EXPECTED='0247a19ba9343c51ad6467e13a5ce0b521395439282b2ebba7a070435f68acdb'
def build_engine(source,output=None):
 source=Path(source).resolve();output=Path(output or WORK/'Candidate/engine.exe').resolve()
 if source==output or not output.is_relative_to(WORK.resolve()):raise ValueError('Private pet candidate output required')
 if hashlib.sha256(source.read_bytes()).hexdigest()!=EXPECTED:raise ValueError('Unexpected current credits engine input')
 helper=compile_cs(WORK/'Candidate/HollowStar.TownPets.dll',[WORK/'PetSfxRuntime.cs'],library=True)
 subprocess.run(['dotnet','build',str(WORK/'PetPatch.csproj'),'-c','Release','--nologo','-v','quiet'],check=True,capture_output=True,text=True)
 subprocess.run(['dotnet',str(WORK/'bin/Release/net6.0/PetPatch.dll'),str(source),str(output),str(helper),str(output.with_suffix('.scope.json'))],check=True,capture_output=True,text=True)
 return output
if __name__=='__main__':
 import argparse
 parser=argparse.ArgumentParser(description='Patch an explicitly supplied pinned credits engine')
 parser.add_argument('input_engine');parser.add_argument('--output');args=parser.parse_args()
 print(build_engine(args.input_engine,args.output))
