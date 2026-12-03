"""Build the isolated encounter-only revision from the verified frozen baseline."""
from pathlib import Path
import hashlib
import json
import subprocess
import sys

ROOT=Path(__file__).resolve().parents[2]
WORK=ROOT/'work/monster_variety_20261120'
GAME=Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
from campaign_data import read_database
from encounter_variety import apply_variety, ROLES
from terrain_art import read_pack, decode_rgba


def build(base_engine=None,expected_engine_sha256='9be6a77fb37b31837f5f28cfc923c85c699a094c6db219c13a22ac2e2f6dcb90'):
    baseline=WORK/'Baseline'
    engine=Path(base_engine) if base_engine else baseline/'engine.exe'
    assert hashlib.sha256(engine.read_bytes()).hexdigest()==expected_engine_sha256
    assert hashlib.sha256((baseline/'mod.json').read_bytes()).hexdigest()=='a7d891632cc5138ccd11cb1d1d677031f1f8fdb04ba06a61d9aa54338bc57484'
    pinned=json.loads((WORK/'input-checksums.json').read_text())
    for path, digest in pinned.items():
        assert hashlib.sha256((GAME/path).read_bytes()).hexdigest()==digest,path
    candidate=WORK/'Candidate';candidate.mkdir(exist_ok=True)
    original=json.loads((baseline/'mod.json').read_text(encoding='utf-8-sig'))
    mod, report=apply_variety(original,read_database(GAME,'monster'),read_database(GAME,'ability'))
    # Validate actual packed native textures, including alternate art.
    _, images=read_pack(GAME/'Content/Textures/Monster.dat')
    for monster in mod['Monsters']:
        if monster['ID'] not in report['new_monsters']:continue
        for key in ('TexturePath','TexturePathAlt'):
            path=monster.get(key)
            if path:
                key=path.split('/',1)[1]
                assert key in images,(monster['Name'],path)
                width,height,_=decode_rgba(images[key])
                assert width>0 and height>0,(monster['Name'],path)
    target=candidate/'HollowStar.json';target.write_text(json.dumps(mod,indent=2,ensure_ascii=False)+'\n',encoding='utf8')
    (WORK/'coverage.json').write_text(json.dumps(report,indent=2)+'\n')
    config=WORK/'roles.json';config.write_text(json.dumps(dict(roles=ROLES)))
    project=ROOT/'prototype_v010/encounter_patch/EncounterPatch.csproj'
    result=subprocess.run(['dotnet','build',str(project),'-c','Release','--nologo'],capture_output=True,text=True)
    assert result.returncode==0,result.stdout+result.stderr
    result=subprocess.run(['dotnet',str(project.parent/'bin/Release/net6.0/EncounterPatch.dll'),str(engine),str(candidate/'Crystal Project.exe'),str(config),expected_engine_sha256],capture_output=True,text=True)
    assert result.returncode==0,result.stdout+result.stderr
    (WORK/'engine-scope.json').write_text(result.stdout)
    print('Built encounter candidate:',report['total_distinct_placed_monsters'],'placed monsters,',report['total_distinct_placed_groups'],'groups; 9 bosses. No game launched.')
    return candidate


if __name__=='__main__':build()
