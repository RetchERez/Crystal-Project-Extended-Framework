"""Pinned render-only natural-slope engine patch. By RetchERezzed.

CLI: python build_engine.py INPUT_ENGINE OUTPUT_ENGINE [--qa QA_JSON] [--verify-native]
API: build_engine(input_engine, output_engine, qa_path=None, verify_native=False)
"""
from pathlib import Path
import argparse,hashlib,json,subprocess
HERE=Path(__file__).resolve().parent
PIN='c896cd34396e8a2209928f959898f939560ef36eec5324f5a462b0bdad44aff0'

def build_engine(input_engine,output_engine,qa_path=None,verify_native=False,expected_input_sha256=PIN):
    source=Path(input_engine).resolve();target=Path(output_engine).resolve()
    qa=Path(qa_path).resolve()if qa_path else target.parent/'terrain_scope_QA.json'
    if source==target:raise ValueError('Input overwrite prohibited')
    if hashlib.sha256(source.read_bytes()).hexdigest()!=expected_input_sha256:raise ValueError('Unsupported engine input SHA256')
    subprocess.run(['dotnet','build',str(HERE/'TerrainSlopePatcher.csproj'),'-c','Release','--nologo','-v','quiet'],check=True)
    target.parent.mkdir(parents=True,exist_ok=True);qa.parent.mkdir(parents=True,exist_ok=True)
    subprocess.run(['dotnet',str(HERE/'bin/Release/net6.0/TerrainSlopePatcher.dll'),str(source),str(target),str(qa),expected_input_sha256],check=True)
    result=json.loads(qa.read_text())
    if hashlib.sha256(target.read_bytes()).hexdigest()!=result['output_sha256']:raise ValueError('Output SHA256 mismatch')
    if verify_native:
        project=HERE/'native/NativeSlopeCheck.csproj'
        subprocess.run(['dotnet','build',str(project),'-c','Release','--nologo','-v','quiet'],check=True)
        probe=HERE/'native/bin/Release/net6.0/NativeSlopeCheck.dll';baseline=qa.with_name(qa.stem+'_native_baseline.json');native=qa.with_name(qa.stem+'_native.json')
        subprocess.run(['dotnet',str(probe),str(source),'before',str(baseline)],check=True)
        subprocess.run(['dotnet',str(probe),str(target),'after',str(baseline),str(native)],check=True)
        result['native']=json.loads(native.read_text());qa.write_text(json.dumps(result,indent=2))
    return result

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('input_engine');p.add_argument('output_engine');p.add_argument('--qa');p.add_argument('--verify-native',action='store_true');a=p.parse_args()
    print(json.dumps(build_engine(a.input_engine,a.output_engine,a.qa,a.verify_native),indent=2))
