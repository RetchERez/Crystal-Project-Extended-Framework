"""Actual .NET Framework native CPU meshes; never starts graphics or audio."""
from pathlib import Path
import subprocess,sys,shutil,json
SOURCE=Path(__file__).resolve().parent
def verify(engine,baseline=None):
 engine=Path(engine).resolve();out=engine.parent;fx=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319');probe=out/'NativeCheck.exe'
 args=['dotnet','C:/Program Files/dotnet/sdk/6.0.428/Roslyn/bincore/csc.dll','/noconfig','/nostdlib+','/target:exe','/optimize+','/out:'+str(probe)]
 args+=['/reference:'+str(fx/(x+'.dll')) for x in ('mscorlib','System','System.Core','System.Web.Extensions')]
 subprocess.run(args+[str(SOURCE/'NativeCheck.cs')],check=True)
 subprocess.run([str(probe),str(engine),str(out/'native-QA.json')],check=True)
 if baseline:subprocess.run([str(probe),str(Path(baseline).resolve()),str(out/'upstream-capacity-QA.json'),'capacity-baseline'],check=True)
 for mode in ('missing','invalid'):
  stage=out/('config-'+mode);stage.mkdir(exist_ok=True)
  for source in (engine,out/'HollowStar.RoundedTerrain.dll',probe):shutil.copyfile(source,stage/source.name)
  if mode=='invalid':(stage/'HollowStar.RoundedTerrain.json').write_text('{"schema":3,"cells":[],"full_cells":[],"lookup":[]}')
  subprocess.run([str(stage/probe.name),str(stage/engine.name),str(out/('config-'+mode+'-QA.json')),'fallback'],check=True)
 return json.loads((out/'native-QA.json').read_text())
if __name__=='__main__':verify(sys.argv[1],sys.argv[2] if len(sys.argv)>2 else None)
