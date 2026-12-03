"""Build the shared .NET Framework 4.8 API, runtime and offline bootstrap tool."""
from pathlib import Path
import json
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SOURCE = Path(__file__).resolve().parent
OUTPUT = ROOT / 'work/extended_framework_20261120/Runtime'
CSC = Path('C:/Program Files/dotnet/sdk/9.0.319/Roslyn/bincore/csc.dll')
REF = Path('C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8')
CECIL = Path('C:/Program Files/dotnet/sdk/6.0.428/Sdks/Microsoft.NET.ILLink.Tasks/tools/net472/Mono.Cecil.dll')


def compile_cs(output, sources, references=(), library=False, assembly_name=None):
    """Compile against desktop .NET references, with no NuGet or network access."""
    output = Path(output)
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='extended-csc-') as temporary:
        compiled = Path(temporary) / ((assembly_name + output.suffix) if assembly_name else output.name)
        args = ['dotnet', str(CSC), '/nologo', '/noconfig', '/nostdlib+', '/platform:anycpu',
                '/deterministic+', '/optimize+', '/warnaserror+', '/nowarn:1701,0649',
                '/target:' + ('library' if library else 'exe'), '/out:' + str(compiled)]
        args += ['/reference:' + str(REF / (name + '.dll')) for name in
                 ('mscorlib', 'System', 'System.Core', 'System.Web.Extensions')]
        args += ['/reference:' + str(reference) for reference in references]
        args += [str(source) for source in sources]
        result = subprocess.run(args, capture_output=True, text=True, timeout=60)
        if result.returncode:
            raise RuntimeError(result.stdout + result.stderr)
        shutil.copy2(compiled, output)
    return output


def build():
    """Return absolute artifact paths keyed api/runtime/bootstrap/cecil."""
    OUTPUT.mkdir(parents=True, exist_ok=True)
    api = compile_cs(OUTPUT / 'ExtendedFramework.Api.dll', [SOURCE / 'runtime/Api.cs'], library=True)
    runtime = compile_cs(OUTPUT / 'ExtendedFramework.Runtime.dll', [SOURCE / 'runtime/RuntimeHost.cs', SOURCE / 'runtime/NativeMenuBridge.cs'],
                         references=[api], library=True)
    cecil = OUTPUT / 'Mono.Cecil.dll'
    shutil.copy2(CECIL, cecil)
    bootstrap = compile_cs(OUTPUT / 'ExtendedFramework.Bootstrap.exe', [SOURCE / 'bootstrap/Program.cs'],
                           references=[cecil, REF / 'Facades/netstandard.dll'])
    return dict(api=api.resolve(), runtime=runtime.resolve(), bootstrap=bootstrap.resolve(), cecil=cecil.resolve())


if __name__ == '__main__':
    print(json.dumps({key: str(value) for key, value in build().items()}, indent=2))
