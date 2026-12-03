"""Build the pinned native liftable-pot extension without touching its input."""
from pathlib import Path
import subprocess,json,hashlib,argparse
HERE=Path(__file__).resolve().parent
PIN='598548e441aa155beefda5b57183cf39f30007d550c874bdd34534fd512f79dd'

def build_engine(input_engine,output_engine,qa_path=None,verify_native=True,expected_input_sha256=PIN):
    source=Path(input_engine).resolve();target=Path(output_engine).resolve();qa=Path(qa_path).resolve()if qa_path else target.parent/'liftable_pots_QA.json'
    if source==target:raise ValueError('Private output required')
    if hashlib.sha256(source.read_bytes()).hexdigest()!=expected_input_sha256:raise ValueError('Unsupported input engine SHA256')
    target.parent.mkdir(parents=True,exist_ok=True);qa.parent.mkdir(parents=True,exist_ok=True)
    helper=target.parent/'HollowStar.LiftablePots.dll'
    fx=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319')
    csc=Path('C:/Program Files/dotnet/sdk/6.0.428/Roslyn/bincore/csc.dll')
    subprocess.run(['dotnet',str(csc),'/noconfig','/nostdlib+','/target:library','/optimize+','/deterministic+','/out:'+str(helper),'/reference:'+str(fx/'mscorlib.dll'),'/reference:'+str(fx/'System.dll'),'/reference:'+str(fx/'System.Core.dll'),str(HERE/'Runtime.cs')],check=True)
    subprocess.run(['dotnet','build',str(HERE/'LiftablePotsPatcher.csproj'),'-c','Release','--nologo','-v','quiet'],check=True)
    subprocess.run(['dotnet',str(HERE/'bin/Release/net6.0/LiftablePotsPatcher.dll'),str(source),str(target),str(helper),str(qa),expected_input_sha256],check=True)
    result=json.loads(qa.read_text())
    if verify_native:
        subprocess.run(['dotnet','build',str(HERE/'native/NativePotsCheck.csproj'),'-c','Release','--nologo','-v','quiet'],check=True)
        subprocess.run(['dotnet',str(HERE/'native/bin/Release/net6.0/NativePotsCheck.dll'),str(target),str(helper),str(qa),str(HERE)],check=True)
        result=json.loads(qa.read_text())
    return result

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('input_engine');p.add_argument('output_engine');p.add_argument('--qa');p.add_argument('--skip-native',action='store_true');a=p.parse_args();print(json.dumps(build_engine(a.input_engine,a.output_engine,a.qa,not a.skip_native),indent=2))
