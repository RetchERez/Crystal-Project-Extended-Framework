"""Standalone author support. Patch/recipe helpers mirror extension/build.py.

Only authored recipes and deltas are distributed, never the owned game input.
"""
from pathlib import Path
import hashlib, io, itertools, os, re, shutil, struct, subprocess, zlib

DOTNET = shutil.which('dotnet') or 'dotnet'
REF = Path(os.environ.get('ProgramFiles(x86)', 'C:/Program Files (x86)')) / 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
ASSEMBLIES = ('mscorlib', 'System', 'System.Core', 'System.IO.Compression', 'System.IO.Compression.FileSystem')


def _compiler():
    try:
        result = subprocess.run([DOTNET, '--list-sdks'], capture_output=True, text=True, timeout=20)
        candidates = []
        for line in result.stdout.splitlines():
            match = re.fullmatch(r'([^ ]+) \[(.+)\]', line)
            if match:
                candidate = Path(match[2]) / match[1] / 'Roslyn/bincore/csc.dll'
                if candidate.is_file():
                    candidates.append((tuple(int(n) for n in re.findall(r'\d+', match[1])), candidate))
        if candidates:
            return max(candidates)[1]
    except OSError:
        pass
    return Path('C:/Program Files/dotnet/sdk/Roslyn/bincore/csc.dll')


CSC = _compiler()


def run(args):
    result = subprocess.run([str(a) for a in args], capture_output=True, text=True, timeout=120)
    if result.returncode:
        raise RuntimeError(result.stdout + result.stderr)
    return result.stdout


def compile_cs(output, sources):
    if not CSC.is_file() or not (REF / 'mscorlib.dll').is_file():
        raise RuntimeError('Install a Windows .NET SDK and .NET Framework 4.8 Developer Pack before building author tools')
    run([DOTNET, CSC, '/nologo', '/noconfig', '/nostdlib+', '/target:exe',
         '/platform:x64', '/warnaserror+', '/out:' + str(output),
         *['/reference:' + str(REF / (a + '.dll')) for a in ASSEMBLIES], *sources])


def sha(data):return hashlib.sha256(data).hexdigest()

def digest(path):
    data=path.read_bytes();return dict(sha256=sha(data),crc32=f'{zlib.crc32(data):08x}',bytes=len(data))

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
    from _voxel_world import WorldVoxelData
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
