"""Build the connected world from verified locally owned native input."""
from pathlib import Path
import json
import sys
from seamless_world import build_world

if __name__=='__main__':
    if len(sys.argv)!=4:
        raise SystemExit('Usage: seamless_build.py <original field.dat> <hollowstar.dat> <export folder>')
    print(json.dumps(build_world(*(Path(value) for value in sys.argv[1:])),indent=2))
