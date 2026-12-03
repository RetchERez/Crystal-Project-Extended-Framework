"""Stage two raw Workshop folders and private author files. Never uploads anything."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile
import zlib

SOURCE = Path(__file__).resolve().parent
ROOT = SOURCE.parents[1]
DEFAULT_RELEASE = ROOT/'work/extended_framework_20261120/Release'
DEFAULT_OUTPUT = ROOT/'work/extended_framework_workshop_20261120/Review'
DEFAULT_SIGNING_KEY = ROOT/'work/extension_launcher_20261120/publisher-private.xml'
SIGNER = ROOT/'work/extension_launcher_20261120/BuildSigner.exe'
FRAMEWORK_TITLE = 'Extended Framework'
CAMPAIGN_TITLE = 'The Hollow Star'
STOCK_PACKAGE = 'Crystal Project - Extended Framework.efmod'
HOLLOW_PACKAGE = 'Hollow Star.hspack'
NOTICE = 'The Hollow Star - Framework Required.json'
BUNDLE = 'Extended Framework - Workshop Review.zip'
ZIP_SUM = 'PORTABLE ZIP CHECKSUMS.json'
SKIP_PARTS = {'__pycache__', 'build', 'build-tools', 'bin', 'obj'}
VALVE = 'https://partner.steamgames.com/doc/features/workshop/implementation'


def digest(data):
    return dict(sha256=hashlib.sha256(data).hexdigest(), crc32=f'{zlib.crc32(data):08x}', bytes=len(data))


def regular(path):
    path = Path(path).absolute()
    for part in (path, *path.parents):
        if part.is_symlink() or (hasattr(part, 'is_junction') and part.is_junction()):
            raise ValueError('Redirected input/output path: '+str(part))
    return path.resolve()


def relative(name):
    if not name or '\\' in name or ':' in name or name.startswith('/'):
        raise ValueError('Unsafe archive path: '+name)
    if any(p in {'', '.', '..'} or p.endswith(('.', ' ')) for p in name.split('/')):
        raise ValueError('Unsafe archive path: '+name)
    return PurePosixPath(name)


def audit(name, data, depth=0):
    """Inspect actual upload bytes, including SDK/package ZIP members."""
    path = relative(name)
    lowered = name.lower()
    parts = tuple(p.lower() for p in path.parts)
    if (any(p in {'profile', 'profiles', 'save', 'saves'} for p in parts)
            or any(s.lower() in {'.sav', '.pfx', '.p12', '.pem', '.key'} for s in path.suffixes)
            or path.name.lower() in {'crystal project.exe', 'crystal edit.exe', 'publisher-private.xml'}
            or (path.suffix.lower() == '.dat' and any(p in {'database', 'worlds'} for p in parts))):
        raise ValueError('Forbidden owned game/save/secret file: '+name)
    if b'-----BEGIN PRIVATE KEY-----' in data or b'-----BEGIN RSA PRIVATE KEY-----' in data:
        raise ValueError('Private key material: '+name)
    if data.lstrip().startswith((b'<', b'\xff\xfe', b'\xfe\xff', b'\xef\xbb\xbf', b'\x00<')):
        try:
            root = ET.fromstring(data)
            if root.tag.rsplit('}', 1)[-1] == 'RSAKeyValue' and any(
                    child.tag.rsplit('}', 1)[-1] in {'D', 'P', 'Q', 'DP', 'DQ', 'InverseQ'} for child in root):
                raise ValueError('Private RSA key material: '+name)
        except ET.ParseError:
            pass
    if path.suffix.lower() in {'.zip', '.efmod', '.hspack'}:
        if depth > 4:
            raise ValueError('Too many nested archives: '+name)
        try:
            with zipfile.ZipFile(io.BytesIO(data)) as archive:
                unique = set()
                for entry in archive.infolist():
                    if entry.is_dir():
                        continue
                    if entry.filename.lower() in unique or entry.file_size > 512*1024*1024:
                        raise ValueError('Duplicate or oversized archive member: '+entry.filename)
                    unique.add(entry.filename.lower())
                    audit(entry.filename, archive.read(entry), depth+1)
                if path.suffix.lower() in {'.efmod', '.hspack'}:
                    manifest = json.loads(archive.read('manifest.json'))
                    if 'manifest.sig' not in archive.namelist():
                        raise ValueError('Signed package is missing its signature: '+name)
                    for output in manifest['outputs']:
                        owned = output['path'].lower()
                        if owned == 'crystal project.exe' and output['kind'] != 'delta':
                            raise ValueError('Full game executable output is forbidden: '+name)
                        if (owned.startswith(('content/database/', 'content/worlds/'))
                                and owned.endswith('.dat') and output['kind'] == 'file'):
                            raise ValueError('Raw owned database/world output is forbidden: '+name)
        except (zipfile.BadZipFile, KeyError, TypeError, json.JSONDecodeError) as error:
            raise ValueError('Invalid packaged archive '+name+': '+str(error)) from error


def workshop_id(value):
    if value is None:
        return None
    if not re.fullmatch(r'[1-9][0-9]{0,19}', str(value)) or int(value) >= 2**64:
        raise ValueError('Workshop IDs must be real positive 64-bit decimal IDs, or omitted')
    return str(value)


def link(identifier):
    return ('https://steamcommunity.com/sharedfiles/filedetails/?id='+identifier) if identifier else None


def zip_bytes(files):
    result = io.BytesIO()
    with zipfile.ZipFile(result, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for name, data in sorted(files.items()):
            relative(name)
            info = zipfile.ZipInfo(name, date_time=(2026, 11, 20, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            archive.writestr(info, data)
    return result.getvalue()


def previews(destination):
    """Original code-drawn title cards; no game art or edited reference images."""
    from PIL import Image, ImageDraw, ImageFont
    destination.mkdir(parents=True)
    font_path = Path('C:/Windows/Fonts/segoeui.ttf')
    bold_path = Path('C:/Windows/Fonts/seguisb.ttf')
    def font(size, bold=False):
        candidate = bold_path if bold else font_path
        return ImageFont.truetype(str(candidate), size) if candidate.is_file() else ImageFont.load_default(size=size)
    for title, filename, accent in [('Extended Framework', 'Extended Framework.png', (130,191,224)),
                                    ('The Hollow Star', 'The Hollow Star.png', (230,179,107))]:
        image = Image.new('RGB', (1024,576), (12,18,29))
        draw = ImageDraw.Draw(image)
        for y in range(576):
            draw.line((0,y,1024,y), fill=(12+y//90,18+y//100,29+y//70))
        draw.line((64,65,960,65), fill=accent, width=2)
        draw.text((64,88), 'BY RETCHEREZZED', fill=accent, font=font(19,True))
        if title == 'Extended Framework':
            for i in range(3):
                draw.rounded_rectangle((749-i*18,174+i*25,914-i*18,282+i*25), radius=12,
                                       fill=(23+i*7,37+i*8,54+i*9), outline=accent, width=2)
            draw.text((60,170), 'EXTENDED', fill=(240,243,245), font=font(66,True))
            draw.text((60,245), 'FRAMEWORK', fill=(240,243,245), font=font(66,True))
            subtitle = 'ONE CAMPAIGN. COMPATIBLE ADD-ONS.'
            detail = 'Crystal Project  |  Windows x64  |  .NET Framework 4.8'
        else:
            draw.ellipse((738,159,920,341), outline=accent, width=3)
            draw.ellipse((765,186,893,314), outline=(63,54,46), width=2)
            draw.polygon([(829,133),(839,234),(873,250),(839,266),(829,367),(819,266),(785,250),(819,234)], fill=accent)
            draw.ellipse((811,232,847,268), fill=(12,18,29))
            draw.text((60,170), 'THE', fill=accent, font=font(30,True))
            draw.text((60,215), 'HOLLOW STAR', fill=(244,239,230), font=font(63,True))
            subtitle = 'A CAMPAIGN FOR CRYSTAL PROJECT'
            detail = 'Requires Extended Framework  |  Choose it in the native Mods menu'
        draw.text((64,378), subtitle, fill=accent, font=font(23,True))
        draw.text((64,433), detail, fill=(183,193,205), font=font(21))
        draw.line((64,508,960,508), fill=(63,76,91), width=1)
        draw.text((64,526), 'ORIGINAL TITLE CARD  /  WORKSHOP REVIEW', fill=(123,140,158), font=font(15))
        target = destination/filename
        image.save(target, format='PNG', optimize=True)
        if target.stat().st_size >= 1024*1024:
            raise ValueError('Preview exceeds 1 MiB')


def vdf(title, identifier, content, preview, description):
    def quote(value):
        return str(value).replace('\\','\\\\').replace('"','\\"').replace('\r','').replace('\n','\\n')
    values = dict(appid='1637730', publishedfileid=identifier or '0', contentfolder=content.as_posix(),
                  previewfile=preview.as_posix(), visibility='2', title=title,
                  description=description, changenote='Private review candidate; no public release claimed.')
    return '"workshopitem"\n{\n'+''.join('  "'+key+'" "'+quote(value)+'"\n' for key,value in values.items())+'}\n'


def stage(release, destination, framework_id=None, hollow_star_id=None, signing_key=None, sequence=2026112001):
    release, destination = regular(release), regular(destination)
    framework_id, hollow_star_id = workshop_id(framework_id), workshop_id(hollow_star_id)
    if type(sequence) is not int or not 1 <= sequence <= 2147483647:
        raise ValueError('Host sequence must be a positive 32-bit release number')
    signing_key = regular(signing_key or DEFAULT_SIGNING_KEY)
    if not signing_key.is_file():
        raise ValueError('The author signing key is required outside the upload folder')
    if signing_key.is_relative_to(destination):
        raise ValueError('Signing key cannot reside in the staged review')
    if framework_id and framework_id == hollow_star_id:
        raise ValueError('Framework and campaign must be different Workshop items')
    if destination.exists():
        raise ValueError('Choose a new --out directory; existing review folders are preserved')
    if destination.is_relative_to(release) or release.is_relative_to(destination):
        raise ValueError('Stage outside the source release')
    expected = json.loads((release/'CHECKSUMS.json').read_text(encoding='utf-8-sig'))
    def read(name):
        relative(name)
        file = regular(release/name)
        data = file.read_bytes()
        if expected.get(name) != digest(data):
            raise ValueError('Release checksum mismatch or undeclared source file: '+name)
        audit(name, data)
        return data
    framework_exe = read('Extended Framework.exe')
    stock = read('Packages/'+STOCK_PACKAGE)
    hollow = read('Packages/'+HOLLOW_PACKAGE)
    for package, identifier in ((stock,'4b3887af-245f-4bee-8356-33c0ec6e3e3a'),
                                (hollow,'c9ae41e4-b58e-4979-a186-5e6bf667e4ac')):
        with zipfile.ZipFile(io.BytesIO(package)) as archive:
            manifest = json.loads(archive.read('manifest.json'))
            if manifest.get('campaignId') != identifier:
                raise ValueError('Campaign identity differs from its intended Workshop item')
    if hollow in framework_exe:
        raise ValueError('The framework executable must not embed the Hollow Star campaign')
    notice = read('Vanilla Notice/'+NOTICE)
    record = json.loads(notice)
    if record.get('ID') != '779423f9-8781-480d-9d0a-5faf6812d047' or record.get('System') is not None:
        raise ValueError('Expected the distinct harmless native notice identity')
    if any(record.get(table) not in (None,[]) for table in ('Abilities','Animations','Biomes','Difficulties','Equipment',
            'Genders','Items','Jobs','Monsters','Passives','Recipes','Sparks','Statuses','Troops','Entities')):
        raise ValueError('Native notice contains gameplay data')
    sdk_files = {}
    for file in sorted((release/'Author SDK').rglob('*')):
        if file.is_file() and not any(part in SKIP_PARTS for part in file.relative_to(release/'Author SDK').parts):
            name = file.relative_to(release/'Author SDK').as_posix()
            sdk_files[name] = read('Author SDK/'+name)
    if not sdk_files:
        raise ValueError('Author SDK is missing')
    sdk_archive = zip_bytes(sdk_files)
    audit('Author SDK.zip', sdk_archive)
    cecil_license = read('MONO CECIL LICENSE.txt')
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='workshop-stage-', dir=destination.parent) as temporary:
        stage_root = Path(temporary)/'Review'; stage_root.mkdir()
        upload = stage_root/'Upload Folders'
        framework = upload/FRAMEWORK_TITLE; framework.mkdir(parents=True)
        campaign = upload/CAMPAIGN_TITLE; campaign.mkdir()
        publisher = stage_root/'Publisher Files'; publisher.mkdir()
        def textfile(path, text):
            path.write_text(text, encoding='utf8', newline='\n')
        def template(name):
            text = (SOURCE/name).read_text(encoding='utf8')
            if not framework_id:
                text = text.replace('[url={{FRAMEWORK_LINK}}]Extended Framework[/url]',
                                    '[b]Extended Framework[/b] (item link pending private creation)')
            if not hollow_star_id:
                text = text.replace('[url={{HOLLOW_STAR_LINK}}]The Hollow Star campaign[/url]',
                                    '[b]The Hollow Star campaign[/b] (item link pending private creation)')
            return text.replace('{{FRAMEWORK_LINK}}',
                link(framework_id) or '[Framework Workshop item link pending private creation]').replace('{{HOLLOW_STAR_LINK}}',
                link(hollow_star_id) or '[Hollow Star Workshop item link pending private creation]')
        (framework/'Extended Framework.exe').write_bytes(framework_exe)
        host_manifest = dict(schema=1,frameworkId='4578eec0-f114-49c3-943b-7d217e685609',
                             sequence=sequence,protocolVersion=2,apiVersion=1,
                             launcher='Extended Framework.exe',sha256=digest(framework_exe)['sha256'])
        textfile(framework/'Extended Framework.efmanifest', json.dumps(host_manifest,indent=2)+'\n')
        signed = subprocess.run([str(SIGNER),'sign',str(signing_key),
            str(framework/'Extended Framework.efmanifest'),str(framework/'Extended Framework.efsignature')],
            capture_output=True,text=True,timeout=30,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
        if signed.returncode:
            raise ValueError('Author signing failed: '+signed.stdout+signed.stderr)
        (framework/STOCK_PACKAGE).write_bytes(stock)
        (framework/'Author SDK.zip').write_bytes(sdk_archive)
        (framework/'MONO CECIL LICENSE.txt').write_bytes(cecil_license)
        textfile(framework/'LICENSE.txt', template('LICENSE.txt'))
        textfile(framework/'READ ME.txt', template('FRAMEWORK_README.txt'))
        textfile(framework/'ONE-TIME ENABLE.txt', template('ONE_TIME_ENABLE.txt'))
        (framework/'Enable Extended Framework.cmd').write_bytes(
            b'@echo off\r\n"%~dp0Extended Framework.exe" --enable-steam\r\n')
        (campaign/HOLLOW_PACKAGE).write_bytes(hollow)
        (campaign/NOTICE).write_bytes(notice)
        textfile(campaign/'READ ME.txt', template('HOLLOW_STAR_README.txt'))
        for name in ('PUBLISHER_INSTRUCTIONS.txt','Extended Framework.bbcode.txt','The Hollow Star.bbcode.txt'):
            textfile(publisher/name, template(name))
        previews(publisher/'Previews')
        for title, identifier in ((FRAMEWORK_TITLE,framework_id),(CAMPAIGN_TITLE,hollow_star_id)):
            textfile(publisher/(title+'.vdf'), vdf(title,identifier,
                destination/'Upload Folders'/title, destination/'Publisher Files/Previews'/(title+'.png'),
                (publisher/(title+'.bbcode.txt')).read_text(encoding='utf8')))
        bindings = dict(appid=1637730, frameworkId=framework_id, hollowStarId=hollow_star_id,
                        hollowStarRequiredItems=[framework_id] if framework_id else [],
                        requiredItemsMustBeSetByPublisher=True, visibility=2, uploaded=False,
                        valveDocumentation=VALVE)
        textfile(publisher/'workshop-bindings.json', json.dumps(bindings,indent=2)+'\n')
        # Preserve an exact input snapshot for author review, outside both UGC folders.
        textfile(publisher/'SOURCE_CHECKSUMS.json', json.dumps(expected,indent=2)+'\n')
        files = {}
        for file in sorted(stage_root.rglob('*')):
            if file.is_file():
                files[file.relative_to(stage_root).as_posix()] = digest(file.read_bytes())
        textfile(stage_root/'CHECKSUMS.json', json.dumps(dict(schema=1,files=files),indent=2)+'\n')
        bundle = zip_bytes({file.relative_to(stage_root).as_posix():file.read_bytes()
                            for file in stage_root.rglob('*') if file.is_file()})
        (stage_root/BUNDLE).write_bytes(bundle)
        textfile(stage_root/ZIP_SUM, json.dumps({BUNDLE:digest(bundle)},indent=2)+'\n')
        verify(stage_root)
        stage_root.rename(destination)
    return dict(root=str(destination), bundle=str(destination/BUNDLE),
                framework=str(destination/'Upload Folders'/FRAMEWORK_TITLE),
                hollowStar=str(destination/'Upload Folders'/CAMPAIGN_TITLE), uploaded=False)


def verify(root):
    root = regular(root)
    expected = json.loads((root/'CHECKSUMS.json').read_text(encoding='utf8'))['files']
    found = {file.relative_to(root).as_posix() for file in root.rglob('*') if file.is_file()}
    if found != set(expected)|{'CHECKSUMS.json',BUNDLE,ZIP_SUM}:
        raise ValueError('Undeclared or missing file in review folder')
    for name, value in expected.items():
        relative(name)
        data = regular(root/name).read_bytes()
        if digest(data) != value:
            raise ValueError('Review checksum mismatch: '+name)
        if name.startswith('Upload Folders/'):
            audit(name,data)
    bundle = (root/BUNDLE).read_bytes()
    if json.loads((root/ZIP_SUM).read_text())[BUNDLE] != digest(bundle):
        raise ValueError('Portable ZIP checksum mismatch')
    with zipfile.ZipFile(io.BytesIO(bundle)) as archive:
        if set(archive.namelist()) != set(expected)|{'CHECKSUMS.json'}:
            raise ValueError('Portable ZIP contents differ from staged review')
        for name in archive.namelist():
            if archive.read(name) != (root/name).read_bytes():
                raise ValueError('Portable ZIP differs from staged file: '+name)
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--release',type=Path,default=DEFAULT_RELEASE)
    parser.add_argument('--out',type=Path,default=DEFAULT_OUTPUT)
    parser.add_argument('--framework-id')
    parser.add_argument('--hollow-star-id')
    parser.add_argument('--key',type=Path,default=None,help='Private author key outside uploaded files')
    parser.add_argument('--sequence',type=int,default=2026112001,help='Increasing host release sequence')
    parser.add_argument('--verify',type=Path,help='Verify an existing review folder without restaging')
    args = parser.parse_args()
    try:
        if args.verify:
            verify(args.verify); print('Verified review folder and portable ZIP')
        else:
            print(json.dumps(stage(args.release,args.out,args.framework_id,args.hollow_star_id,args.key,args.sequence),indent=2))
    except (ValueError, OSError, KeyError, TypeError, ET.ParseError, zipfile.BadZipFile) as error:
        print('error: '+str(error),file=sys.stderr); return 1
    return 0


if __name__ == '__main__': sys.exit(main())
