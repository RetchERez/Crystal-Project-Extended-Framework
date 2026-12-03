from pathlib import Path
import subprocess,json,hashlib
ROOT=Path(__file__).resolve().parents[2];SOURCE=Path(__file__).resolve().parent
PIN='4a1d6536c2fa28a8fbff05d6f5ff0286ac0a9c9a3319c6272a53be228b269b93'
def build_engine(input_engine,output_engine,expected_input_sha256=PIN):
 source=Path(input_engine).resolve();target=Path(output_engine).resolve();target.parent.mkdir(parents=True,exist_ok=True)
 assert source!=target and hashlib.sha256(source.read_bytes()).hexdigest()==expected_input_sha256
 helper=target.parent/'HollowStar.Victory.dll';fx=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319');game=Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
 args=['dotnet','C:/Program Files/dotnet/sdk/6.0.428/Roslyn/bincore/csc.dll','/noconfig','/nostdlib+','/target:library','/optimize+','/deterministic+','/nowarn:0649','/out:'+str(helper)]+['/reference:'+str(fx/(x+'.dll'))for x in('mscorlib','System','System.Core','System.Web.Extensions')]+['/reference:'+str(game/'FNA.dll'),str(SOURCE/'Runtime.cs'),str(SOURCE/'EndingPresentation.cs'),str(SOURCE/'CreditsPresentation.cs')]
 subprocess.run(args,check=True);subprocess.run(['dotnet','build',str(SOURCE/'VictoryPatcher.csproj'),'-c','Release','--nologo','-v','quiet'],check=True)
 scope=target.parent/'scope.json';subprocess.run(['dotnet',str(SOURCE/'bin/Release/net6.0/VictoryPatcher.dll'),str(source),str(target),str(helper),str(scope),expected_input_sha256],check=True)
 data=json.loads(scope.read_text());receipt=target.parent/"native-verification.json"
 if receipt.exists():
  proof=json.loads(receipt.read_text());data["native_verified"]=proof.get("passed",False) and proof.get("engine_sha256")==data["output_sha256"] and proof.get("helper_sha256")==data["helper_sha256"]
 scope.write_text(json.dumps(data,indent=2));return data
if __name__=='__main__':
 import sys
 build_engine(sys.argv[1],sys.argv[2])
