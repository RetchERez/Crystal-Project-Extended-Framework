"""Compile the original lifecycle sample against the shipped API, as a .NET 4.8 DLL."""
import argparse
import importlib.util
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
if (ROOT / 'extension/build.py').is_file():
    spec = importlib.util.spec_from_file_location('extension_build', ROOT / 'extension/build.py')
    build = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(build)
else:
    import helpers as build


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--api', required=True, type=Path, help='Shipped ExtendedFramework.Api.dll')
    parser.add_argument('--out', type=Path, default=Path(__file__).parent / 'sample/build/HelloMod.dll')
    args = parser.parse_args()
    if not args.api.is_file():
        parser.error('API reference does not exist; build the framework release first')
    args.out.parent.mkdir(parents=True, exist_ok=True)
    try:
        build.run(['dotnet', build.CSC, '/nologo', '/noconfig', '/nostdlib+', '/target:library',
                   '/platform:x64', '/warnaserror+', '/out:' + str(args.out.absolute()),
                   '/reference:' + str(build.REF / 'mscorlib.dll'),
                   '/reference:' + str(build.REF / 'System.dll'),
                   '/reference:' + str(args.api.absolute()),
                   Path(__file__).parent / 'sample/HelloMod.cs'])
    except (RuntimeError, OSError) as error:
        print(str(error), file=sys.stderr)
        return 1
    print('Built ' + str(args.out))
    return 0


if __name__ == '__main__':
    sys.exit(main())
