"""Build the portable Extension and signed, patch-only Hollow Star package."""
from pathlib import Path
import argparse, hashlib, io, itertools, json, shutil, struct, subprocess, sys, time, zipfile, zlib

ROOT=Path(__file__).resolve().parents[1]
SOURCE=Path(__file__).resolve().parent
WORK=ROOT/'work/extension_launcher_20261120'
RELEASE=WORK/'Release'
GAME=Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
INSTALLED=Path(__import__('os').environ.get('HOLLOW_STAR_RUNTIME', str(Path.home() / 'HollowStar-Developer-Runtime')))
CSC=Path('C:/Program Files/dotnet/sdk/9.0.319/Roslyn/bincore/csc.dll')
REF=Path('C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8')
ASSEMBLIES=('mscorlib','System','System.Core','System.Drawing','System.Windows.Forms',
    'System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem','Microsoft.CSharp')

def run(args):
    result=subprocess.run([str(a)for a in args],capture_output=True,text=True)
    if result.returncode: raise RuntimeError(result.stdout+result.stderr)
    return result.stdout
def sha(data):return hashlib.sha256(data).hexdigest()
def digest(path):
    data=path.read_bytes();return dict(sha256=sha(data),crc32=f'{zlib.crc32(data):08x}',bytes=len(data))
def jsonfile(path,data):path.write_text(json.dumps(data,indent=2,ensure_ascii=False)+'\n',encoding='utf8')

def stage_workshop_uploads(destination,launcher,package):
    """Stage raw Extension files, with no vanilla-readable mod metadata."""
    destination=Path(destination)
    payloads={
        'Crystal Project Extension/Crystal Project Extension.exe':Path(launcher),
        'The Hollow Star - Extension Campaign/Hollow Star.hspack':Path(package),
    }
    if destination.exists():
        for path in destination.rglob('*'):
            if path.is_file()and path.relative_to(destination).as_posix()not in payloads:
                raise ValueError('Unexpected upload file or native JSON marker/header: '+str(path))
    for relative,source in payloads.items():
        if not source.is_file():raise ValueError('Missing Extension payload: '+str(source))
        target=destination/relative;target.parent.mkdir(parents=True,exist_ok=True)
        temporary=target.with_name(target.name+'.copy-'+str(time.time_ns()))
        try:
            shutil.copy2(source,temporary)
            if digest(source)!=digest(temporary):raise ValueError('Extension payload copy failed verification')
            temporary.replace(target)
        finally:
            if temporary.exists():temporary.unlink()
    return {name:destination/name for name in payloads}

def refresh_delivery():
    launcher=RELEASE/'Crystal Project Extension.exe';package=RELEASE/'Hollow Star.hspack'
    stage_workshop_uploads(RELEASE/'Workshop Uploads',launcher,package)
    legacy=RELEASE/'Workshop Projects'
    if legacy.exists():
        # Preserve obsolete authoring projects outside every player/upload folder.
        backup=WORK/'Before marker removal'/str(time.time_ns())/'Workshop Projects'
        assert legacy.resolve().is_relative_to(RELEASE.resolve())
        assert backup.resolve().is_relative_to(WORK.resolve())
        backup.parent.mkdir(parents=True,exist_ok=True);legacy.rename(backup)
    shutil.copy2(SOURCE/'README.txt',RELEASE/'README.txt')
    (RELEASE/'WORKSHOP_UPLOAD.txt').write_text(
        'EXTENSION-ONLY WORKSHOP UPLOADS\nBy RetchERezzed\n\n'
        'Upload the contents of each separate folder under Workshop Uploads using\n'
        'a Steam Workshop UGC folder uploader. No items have been published yet.\n'
        'Crystal Project consumer App ID:1637730.\n\n'
        'Do not publish these with Crystal Edit or add a native mod JSON header.\n'
        'Its normal mod-project publishing format recreates the vanilla listing.\n'
        'Keep CHECKSUMS.json and this authoring note outside the uploaded folders.\n'
        'Extension discovers the signed .hspack directly; it needs no marker.\n',encoding='utf8')
    jsonfile(RELEASE/'CHECKSUMS.json',{p.relative_to(RELEASE).as_posix():digest(p)for p in sorted(RELEASE.rglob('*'))if p.is_file()and p.name!='CHECKSUMS.json'})
def compile_cs(output,sources,winexe=False,resource=None):
    args=['dotnet',CSC,'/nologo','/noconfig','/nostdlib+','/platform:x64','/warnaserror+',
        '/nowarn:1701,0649','/target:'+('winexe'if winexe else'exe'),'/out:'+str(output)]
    args+=['/reference:'+str(REF/(a+'.dll'))for a in ASSEMBLIES]
    args+=['/win32manifest:'+str(ROOT/'prototype_v010/workshop/Setup.manifest')]
    if resource:args+=['/resource:'+str(resource)+',Extension.HollowStar.hspack']
    args+=sources;run(args)

def engine_delta(original,target):
    # Reuse owned byte ranges. Only inserted/changed bytes enter the patch.
    block=32;index={}
    for p in range(0,len(original)-block+1,16):index.setdefault(original[p:p+block],[]).append(p)
    out=io.BytesIO();out.write(b'HSDIFF1\0'+struct.pack('<i',len(target)))
    pending=bytearray();p=0;copied=0
    def flush():
        if pending:out.write(b'\x01'+struct.pack('<i',len(pending))+pending);pending.clear()
    while p<len(target):
        candidates=index.get(target[p:p+block],())if p+block<=len(target)else()
        best=0;offset=0
        for start in candidates[:8]:
            size=block;maximum=min(len(original)-start,len(target)-p)
            while size+1024<=maximum and original[start+size:start+size+1024]==target[p+size:p+size+1024]:size+=1024
            while size<maximum and original[start+size]==target[p+size]:size+=1
            if size>best:best=size;offset=start
        if best:
            flush();out.write(b'\x00'+struct.pack('<ii',offset,best));copied+=best;p+=best
        else:pending.append(target[p]);p+=1
    flush();out.write(b'\xff');return out.getvalue(),copied

def geometry_recipe(path):
    sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
    from voxel_world import WorldVoxelData
    world=WorldVoxelData(path)
    assert world.index_text==b'', 'No stock entities may enter an authored recipe'
    out=io.BytesIO();out.write(b'HSGEOM1\0')
    def data(b):out.write(struct.pack('<i',len(b))+b)
    data(world.config.encode());out.write(struct.pack('<i',world.count))
    slices=0
    for x,z in world.index:
        with world.chunk_zip(x,z) as chunk:
            entries=chunk.namelist();out.write(struct.pack('<iii',x,z,len(entries)))
            for name in entries:
                raw=chunk.read(name);assert len(raw)==16397 and raw[0]==7
                out.write(struct.pack('<i',int(name[1:-4]))+raw[5:13])
                words=struct.unpack_from('<4096I',raw,13)
                runs=[(len(list(g)),word)for word,g in itertools.groupby(words)]
                out.write(struct.pack('<i',len(runs)))
                for length,word in runs:out.write(struct.pack('<iI',length,word))
                slices+=1
    maps=[n for n in world.zip.namelist()if n.startswith('map/')]
    out.write(struct.pack('<i',len(maps)))
    for name in maps:data(name.encode());data(world.zip.read(name))
    compress=zlib.compressobj(9,zlib.DEFLATED,-15)
    return compress.compress(out.getvalue())+compress.flush(),dict(chunks=world.count,slices=slices,charts=len(maps),original_geometry=False)

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--compile-only',action='store_true');parser.add_argument('--package-only',action='store_true');args=parser.parse_args()
    WORK.mkdir(exist_ok=True);RELEASE.mkdir(exist_ok=True)
    if args.package_only:
        refresh_delivery();print('Staged header-free Extension uploads; launcher and campaign binaries unchanged',flush=True);return
    stub=WORK/'TrustedKey.g.cs'
    if not stub.exists():stub.write_text('namespace CrystalProjectExtension { static class TrustedKey { public const string PublicXml=""; } }')
    common=[SOURCE/'Core.cs',SOURCE/'WorldRecipe.cs',stub]
    signer=WORK/'BuildSigner.exe';compile_cs(signer,[*common,SOURCE/'BuildTools.cs'])
    run([signer,'key',WORK/'publisher-private.xml',WORK/'publisher-public.xml'])
    key=(WORK/'publisher-public.xml').read_text()
    stub.write_text('namespace CrystalProjectExtension { static class TrustedKey { public const string PublicXml='+json.dumps(key)+'; } }')
    compile_cs(signer,[*common,SOURCE/'BuildTools.cs'])
    package=RELEASE/'Hollow Star.hspack'
    if not args.compile_only:
        release=json.loads((INSTALLED/'RELEASE_CHECKSUMS.json').read_text())
        for name,expected in release['runtime'].items():assert digest(INSTALLED/name)==expected,name
        # Branding is applied only to the distributable Extension engine, never
        # to Steam, the existing private install, or any save/profile folder.
        badge_work=ROOT/'work/extension_badge_20261120';badge_work.mkdir(exist_ok=True)
        run(['dotnet','build',SOURCE/'branding/TitleBadge.csproj','-c','Release','--nologo'])
        badge_engine=badge_work/'Extension Engine.exe'
        badge_log=run(['dotnet',SOURCE/'branding/bin/Release/net6.0/TitleBadge.dll','patch',INSTALLED/'Crystal Project.exe',badge_engine])
        (badge_work/'patch-scope.json').write_text(badge_log)
        base={}
        for p in sorted(GAME.rglob('*')):
            if not p.is_file():continue
            name=p.relative_to(GAME).as_posix()
            if (len(p.relative_to(GAME).parts)>1 and not name.startswith('Content/'))or name.startswith('Content/Mods/'):continue
            if name.lower()in('portable.txt','profile.txt','steam_appid.txt')or p.suffix.lower()=='.sav':continue
            base[name]=digest(p)['sha256']
        assert base['Crystal Project.exe']=='bd1ad18037edaa96250c52446e83c4cbc44cff0e833edbeaf570ed328748cff4'
        payloads={};outputs=[]
        for i,(name,expected)in enumerate(release['runtime'].items()):
            if name=='TEST_THIS_BUILD.txt':continue
            target=(INSTALLED/name).read_bytes();kind='file';source=None
            if name=='Crystal Project.exe':
                target=badge_engine.read_bytes();expected=digest(badge_engine)
                target,copied=engine_delta((GAME/name).read_bytes(),target);kind='delta';source=name
                jsonfile(WORK/'engine-delta.json',dict(copy_bytes=copied,literal_and_instruction_bytes=len(target),original_executable_in_package=False))
            elif name=='Content/Worlds/hollowstar.dat':
                target,geometry=geometry_recipe(INSTALLED/name);kind='world'
                recipe=WORK/'geometry.hsrecipe';recipe.write_bytes(target)
                generated=WORK/'hollowstar.dat'
                if generated.exists():generated.unlink()
                run([signer,'world',recipe,generated]);expected=digest(generated)
                jsonfile(WORK/'geometry-recipe.json',{**geometry,'native_output':expected,'recipe':digest(recipe)})
            payload='payload/'+str(i)+('.hsdelta'if kind=='delta'else'.hsrecipe'if kind=='world'else'.asset')
            payloads[payload]=target
            outputs.append(dict(path=name,kind=kind,source=source,payload=payload,sha256=expected['sha256'],bytes=expected['bytes'],payloadSha256=sha(target)))
        manifest=dict(schema=1,extensionMinVersion=1,sequence=2026112004,campaignId='c9ae41e4-b58e-4979-a186-5e6bf667e4ac',
            title='The Hollow Star',version='1.0',baseFiles=base,outputs=outputs)
        manifest_path=WORK/'manifest.json';jsonfile(manifest_path,manifest)
        run([signer,'sign',WORK/'publisher-private.xml',manifest_path,WORK/'manifest.sig'])
        with zipfile.ZipFile(package,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=9)as archive:
            archive.write(manifest_path,'manifest.json');archive.write(WORK/'manifest.sig','manifest.sig')
            for name,data in payloads.items():archive.writestr(name,data)
        print(f'Built signed package: {len(base)} owned inputs, {len(outputs)} campaign outputs',flush=True)
    compile_cs(RELEASE/'Crystal Project Extension.exe',[*common,SOURCE/'Discovery.cs',SOURCE/'Program.cs'],True,package if package.exists()else None)
    if package.exists():
        refresh_delivery()
    print('Compiled one-click Extension launcher',flush=True)

if __name__=='__main__':main()
