"""Build the campaign-independent framework, optionally assembling a separate campaign."""
from pathlib import Path
import argparse,hashlib,json,os,shutil,subprocess,sys,time,zipfile

ROOT=Path(__file__).resolve().parents[1]
SOURCE=Path(__file__).resolve().parent
WORK=ROOT/'work/extended_framework_20261120'
RELEASE=WORK/'Release'
GAME=Path(os.environ.get('CRYSTAL_PROJECT_GAME','C:/Program Files (x86)/Steam/steamapps/common/Crystal Project'))
SIGNING_KEY=Path(os.environ.get('EXTENDED_FRAMEWORK_SIGNING_KEY',str(ROOT/'work/extension_launcher_20261120/publisher-private.xml')))
ASSEMBLIES=('mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem','Microsoft.CSharp')

def run(args):
    result=subprocess.run([str(a)for a in args],capture_output=True,text=True,timeout=120)
    if result.returncode:raise RuntimeError(result.stdout+result.stderr)
    return result.stdout

def digest(path):
    import zlib
    b=Path(path).read_bytes();return dict(sha256=hashlib.sha256(b).hexdigest(),crc32=f'{zlib.crc32(b):08x}',bytes=len(b))

def jsonfile(path,value):Path(path).write_text(json.dumps(value,indent=2,ensure_ascii=False)+'\n',encoding='utf8')

def stock_inputs():
    catalog=json.loads((SOURCE/'supported-game-files.json').read_text())
    for name,expected in catalog['files'].items():
        if digest(GAME/name)['sha256']!=expected:raise ValueError('Unsupported owned game file: '+name)
    return catalog['files']

def build(include_hollow_star=True):
    sys.path.insert(0,str(SOURCE))
    from build_runtime import build as runtime_build,compile_cs,CSC,REF
    kernel=runtime_build();WORK.mkdir(parents=True,exist_ok=True);RELEASE.mkdir(parents=True,exist_ok=True)
    public=(SOURCE/'publisher-public.xml').read_text().strip()
    key=WORK/'TrustedKey.g.cs';key.write_text('namespace ExtendedFramework.Launcher { static class TrustedKey { public const string PublicXml='+json.dumps(public)+'; } }')
    output=RELEASE/'Extended Framework.exe'
    args=['dotnet',CSC,'/nologo','/noconfig','/nostdlib+','/platform:x64','/warnaserror+','/nowarn:1701,0649','/deterministic+','/target:winexe','/out:'+str(output),'/win32manifest:'+str(SOURCE/'Setup.manifest')]
    args+=['/reference:'+str(REF/(a+'.dll'))for a in ASSEMBLIES]
    args+=['/resource:'+str(path)+',Kernel.'+path.name for path in kernel.values()]
    # Keep the third-party notice inside the single-file setup download too.
    args+=['/resource:'+str(SOURCE/'MONO_CECIL_LICENSE.txt')+',Licenses.Mono.Cecil.txt']
    run([*args,*sorted(SOURCE.glob('*.cs')),key])
    sdk=RELEASE/'Author SDK'
    if sdk.exists():
        backup=WORK/'Previous SDK'/str(time.time_ns());backup.parent.mkdir(exist_ok=True);sdk.rename(backup)
    shutil.copytree(SOURCE/'sdk',sdk,ignore=shutil.ignore_patterns('__pycache__','*.pyc'))
    shutil.copy2(kernel['api'],sdk/'ExtendedFramework.Api.dll')
    for source,target in [('HOW_TO_USE.txt','HOW TO USE.txt'),('MONO_CECIL_LICENSE.txt','MONO CECIL LICENSE.txt'),('START_HERE.txt','START HERE.txt'),('Enable Extended Framework.cmd','Enable Extended Framework.cmd')]:shutil.copy2(SOURCE/source,RELEASE/target)
    packages=RELEASE/'Packages';packages.mkdir(exist_ok=True)
    vanilla=dict(schema=2,extensionMinVersion=2,apiVersion=1,sequence=1,campaignId='4b3887af-245f-4bee-8356-33c0ec6e3e3a',packageType='campaign',title='Crystal Project (Extended Framework)',version='1.0',baseFiles=stock_inputs(),outputs=[],dependencies=[],conflicts=[],supportedCampaigns=[])
    manifest=WORK/'stock-campaign-manifest.json';jsonfile(manifest,vanilla)
    signer=compile_cs(WORK/'FrameworkBuildSigner.exe',[SOURCE/'sdk/BuildSigner.cs',SOURCE/'sdk/WorldRecipe.cs'],[REF/'System.IO.Compression.dll',REF/'System.IO.Compression.FileSystem.dll'])
    signature=WORK/'stock-campaign.sig';run([signer,'sign',SIGNING_KEY,manifest,signature])
    with zipfile.ZipFile(packages/'Crystal Project - Extended Framework.efmod','w',compression=zipfile.ZIP_DEFLATED)as archive:
        archive.write(manifest,'manifest.json');archive.write(signature,'manifest.sig')
    if include_hollow_star:
        # Optional campaign assembly is outside the framework-only build path.
        from prepare_hollow_star import prepare
        from marker import produce
        shutil.copy2(prepare(),packages/'Hollow Star.hspack')
        produce(RELEASE/'Vanilla Notice'/'The Hollow Star - Framework Required.json')
    jsonfile(RELEASE/'CHECKSUMS.json',{p.relative_to(RELEASE).as_posix():digest(p)for p in sorted(RELEASE.rglob('*'))if p.is_file()and p.name!='CHECKSUMS.json'and '__pycache__'not in p.parts})
    print('Built independent Extended Framework'+(' and a separate campaign package.'if include_hollow_star else' without any campaign package.'),flush=True)
    return output

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--framework-only',action='store_true');args=parser.parse_args()
    if args.framework_only:
        RELEASE=WORK/'Framework Only'
        if RELEASE.exists():
            backup=WORK/'Previous Framework Only'/str(time.time_ns());backup.parent.mkdir(exist_ok=True)
            assert RELEASE.resolve().is_relative_to(WORK.resolve())and backup.resolve().is_relative_to(WORK.resolve())
            RELEASE.rename(backup)
    build(not args.framework_only)
