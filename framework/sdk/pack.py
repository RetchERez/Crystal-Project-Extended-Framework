"""Build signed Extended Framework schema2 packages; never modify the owned game."""
import argparse
import importlib.util
import json
import os
from pathlib import Path
import re
import sys
import tempfile
import uuid
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[2]
SDK = Path(__file__).resolve().parent
if (ROOT / 'extension/build.py').is_file():
    spec = importlib.util.spec_from_file_location('extension_build', ROOT / 'extension/build.py')
    build = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(build)
else:
    import helpers as build


def guid(value):
    if not isinstance(value, str) or str(uuid.UUID(value)) != value.lower():
        raise ValueError('Package IDs must be hyphenated GUIDs')
    return value.lower()


def positive(value, label):
    if type(value) is not int or not 1 <= value <= 2147483647:
        raise ValueError(label + ' must be a positive 32-bit integer')
    return value


def safe_path(value):
    if not isinstance(value, str) or not value or '\\' in value or ':' in value:
        raise ValueError('Unsafe runtime path: ' + str(value))
    for part in value.split('/'):
        if (part in ('', '.', '..') or part.endswith(('.', ' ')) or
                re.search(r'[\x00-\x1f<>:"|?*]', part) or
                re.match(r'^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)', part, re.I)):
            raise ValueError('Unsafe runtime path: ' + value)
    return value


def runtime_path(value):
    safe_path(value)
    parts = value.lower().split('/')
    controls = {'profile.txt', 'portable.txt', 'steam_appid.txt', 'extension-receipt.json',
                'manifest.json', 'manifest.sig', 'publisher.xml', 'active.json',
                'extendedframework.api.dll', 'extendedframework.runtime.dll',
                'extended framework.exe', 'crystal project extension.exe',
                'extended-mods.json', 'extended-framework.json', 'framework-runtime.json', 'active-mods.json'}
    if (any(p in {'profile', 'profiles', 'save', 'saves', 'runtimes', 'packages', 'trustedkeys', 'framework'} for p in parts)
            or parts[-1] in controls or parts[-1].endswith(('.sav', '.pfx', '.p12', '.key', '.pem'))):
        raise ValueError('Packages cannot contain saves, secrets or framework/profile controls: ' + value)
    return value


def regular(path):
    path = Path(path).absolute()
    for item in (path, *path.parents):
        if item.is_symlink() or (hasattr(item, 'is_junction') and item.is_junction()):
            raise ValueError('Redirected paths are not allowed: ' + str(item))
    return path.resolve()


def tools():
    # Use the existing author helper when present. Rebuilding a standalone helper
    # never loads the built-in publisher key and needs no launcher/Core changes.
    signer = ROOT / 'work/extension_launcher_20261120/BuildSigner.exe'
    if signer.is_file():
        return signer
    directory = SDK / 'build-tools'
    directory.mkdir(parents=True, exist_ok=True)
    signer = directory / 'BuildSigner.exe'
    recipe_source = ROOT / 'extension/WorldRecipe.cs'
    if not recipe_source.is_file():
        recipe_source = SDK / 'WorldRecipe.cs'
    if not signer.is_file():
        build.compile_cs(signer, [SDK / 'BuildSigner.cs', recipe_source])
    return signer


def public_key(private):
    root = ET.fromstring(private.read_bytes())
    if root.tag != 'RSAKeyValue' or any(root.findtext(name) is None for name in ('Modulus', 'Exponent', 'D')):
        raise ValueError('Signing requires your private RSA XML key')
    public = ET.Element('RSAKeyValue')
    for name in ('Modulus', 'Exponent'):
        ET.SubElement(public, name).text = root.findtext(name)
    return ET.tostring(public, encoding='utf-8')


def keygen(private, public):
    private, public = regular(private), regular(public)
    if private == public or private.exists() or public.exists():
        raise ValueError('Choose two new key filenames; existing keys are never overwritten')
    private.parent.mkdir(parents=True, exist_ok=True)
    public.parent.mkdir(parents=True, exist_ok=True)
    build.run([tools(), 'key', private, public])
    print('Created author key. Keep private XML secret; distribute only ' + str(public))


def authored_file(path, game, private):
    path = regular(path)
    if path == private or path.is_relative_to(game):
        raise ValueError('Use an authored file outside the owned game and signing key')
    runtime_path(path.name)
    if any(p.lower() in {'profile', 'profiles', 'save', 'saves'} for p in path.parts):
        raise ValueError('Save/profile sources are forbidden')
    data = path.read_bytes()
    # ElementTree honors XML encodings, including UTF-16. A renamed private key
    # must not slip through a byte-pattern check or a misleading file extension.
    private_xml = False
    if data.lstrip().startswith((b'<', b'\xff\xfe', b'\xfe\xff', b'\xef\xbb\xbf', b'\x00<', b'\x00\x00\xfe\xff')):
        try:
            parsed = ET.fromstring(data)
            private_xml = (parsed.tag.rsplit('}', 1)[-1] == 'RSAKeyValue' and
                           any(child.tag.rsplit('}', 1)[-1] in {'D', 'P', 'Q', 'DP', 'DQ', 'InverseQ'} for child in parsed))
        except ET.ParseError:
            pass
    if private_xml or (b'<RSAKeyValue' in data and re.search(rb'<(?:D|P|Q|DP|DQ|InverseQ)(?:\s[^>]*)?>', data)):
        raise ValueError('Private RSA material cannot enter a package')
    return path, data


def package(project_path, game, private, output):
    project_path, game, private, output = map(regular, (project_path, game, private, output))
    if output.suffix.lower() != '.efmod':
        raise ValueError('Output must have .efmod extension')
    if output.is_relative_to(game) or output in (project_path, private):
        raise ValueError('Output cannot replace game, project or key files')
    project = json.loads(project_path.read_text(encoding='utf-8-sig'))
    package_id = guid(project['campaignId'])
    package_type = project['packageType']
    if package_type not in ('campaign', 'plugin'):
        raise ValueError('packageType must be campaign or plugin')
    sequence = positive(project['sequence'], 'sequence')
    for field, maximum in (('title', 120), ('version', 40)):
        if not isinstance(project.get(field), str) or not project[field].strip() or len(project[field]) > maximum:
            raise ValueError(field + ' must be nonempty text, at most ' + str(maximum) + ' characters')
    dependencies = []
    for dep in project.get('dependencies', []):
        dependencies.append(dict(id=guid(dep['id']), minSequence=positive(dep['minSequence'], 'minSequence')))
    if len(dependencies) > 128 or len({d['id'] for d in dependencies}) != len(dependencies) or package_id in {d['id'] for d in dependencies}:
        raise ValueError('Dependencies must be unique and cannot include this package')
    conflicts = [guid(value) for value in project.get('conflicts', [])]
    supported = [guid(value) for value in project.get('supportedCampaigns', [])]
    if len(set(conflicts)) != len(conflicts) or package_id in conflicts or len(set(supported)) != len(supported):
        raise ValueError('Conflicts and supportedCampaigns must contain unique IDs')
    entry = project.get('entryAssembly')
    entry_type = project.get('entryType')
    if bool(entry) != bool(entry_type) or (package_type == 'plugin' and not entry):
        raise ValueError('Plugins require entryAssembly and entryType; campaigns supply both or neither')
    if entry:
        runtime_path(entry)
        if not entry.startswith('Plugins/' + package_id + '/') or not entry.lower().endswith('.dll'):
            raise ValueError('entryAssembly must be a DLL beneath Plugins/' + package_id + '/')
        if not isinstance(entry_type, str) or not entry_type.strip():
            raise ValueError('entryType must name the IExtendedMod implementation')
    names = project.get('baseFiles', [])
    if not isinstance(names, list):
        raise ValueError('Project baseFiles must be a list of owned relative paths')
    names = ['Crystal Project.exe', *names]
    bases = {}
    for name in names:
        runtime_path(name)
        if name.lower() not in {x.lower() for x in bases}:
            bases[name] = build.digest(regular(game / name))['sha256']
    records = project['outputs']
    if not isinstance(records, list) or not 1 <= len(records) <= 1021:
        raise ValueError('Supply between 1 and 1021 output records')
    public = public_key(private)
    payloads = {}
    outputs = []
    destinations = set()
    # Reject renamed copies too. Size first avoids hashing unrelated owned files.
    owned_candidates = {}
    for candidate in game.rglob('*'):
        if candidate.is_file():
            relative = candidate.relative_to(game).as_posix()
            try:
                runtime_path(relative)
            except ValueError:
                continue
            regular(candidate)
            owned_candidates.setdefault(candidate.stat().st_size, []).append(candidate)
    with tempfile.TemporaryDirectory(prefix='extended author ') as scratch:
        scratch = Path(scratch)
        for i, record in enumerate(records):
            destination = runtime_path(record['path'])
            lowered = destination.lower()
            if package_type == 'plugin' and not destination.startswith('Plugins/' + package_id + '/'):
                raise ValueError('Plugin outputs must stay beneath Plugins/' + package_id + '/')
            if lowered in destinations:
                raise ValueError('Duplicate output path: ' + destination)
            destinations.add(lowered)
            kind = record['kind']
            if kind not in ('file', 'delta', 'world'):
                raise ValueError('Output kind must be file, delta or world')
            if lowered == 'crystal project.exe' and (package_type != 'campaign' or kind != 'delta'):
                raise ValueError('Only a campaign delta may replace Crystal Project.exe')
            source_file, data = authored_file(project_path.parent / record['file'], game, private)
            expected = build.digest(source_file)
            source = None
            if kind == 'file':
                if lowered.startswith(('content/database/', 'content/worlds/')) and lowered.endswith('.dat'):
                    raise ValueError('Native databases/worlds require delta or authored world recipes')
                for candidate in owned_candidates.get(len(data), []):
                    if build.digest(candidate)['sha256'] == expected['sha256']:
                        raise ValueError('Raw owned data cannot be distributed; use a delta')
            elif kind == 'delta':
                source = runtime_path(record['source'])
                if source not in bases:
                    raise ValueError('Delta source must appear in baseFiles: ' + source)
                data, copied = build.engine_delta(regular(game / source).read_bytes(), data)
                if not copied:
                    raise ValueError('Delta copies no owned bytes; do not package full replacement binaries/data')
            else:
                if not lowered.startswith('content/worlds/') or not lowered.endswith('.dat'):
                    raise ValueError('World recipes must output Content/Worlds/*.dat')
                data, _ = build.geometry_recipe(source_file)
                recipe = scratch / ('world-' + str(i) + '.hsrecipe')
                recipe.write_bytes(data)
                reconstructed = scratch / str(i) / Path(destination).name
                reconstructed.parent.mkdir()
                build.run([tools(), 'world', recipe, reconstructed])
                expected = build.digest(reconstructed)
            if len(data) > 512 * 1024 * 1024 or expected['bytes'] > 1024 * 1024 * 1024:
                raise ValueError('Output exceeds loader size limits')
            payload = 'payload/' + str(i) + {'file': '.asset', 'delta': '.hsdelta', 'world': '.hsrecipe'}[kind]
            payloads[payload] = data
            outputs.append(dict(path=destination, kind=kind, source=source, payload=payload,
                                sha256=expected['sha256'], bytes=expected['bytes'], payloadSha256=build.sha(data)))
        if entry and entry.lower() not in destinations:
            raise ValueError('entryAssembly must be an output in this package')
        if entry and not any(o['path'] == entry and o['kind'] == 'file' for o in outputs):
            raise ValueError('entryAssembly must be an authored file output')
        manifest = dict(schema=2, extensionMinVersion=2, apiVersion=1, campaignId=package_id,
                        packageType=package_type, sequence=sequence, title=project['title'],
                        version=project['version'], dependencies=dependencies, conflicts=conflicts,
                        supportedCampaigns=supported, baseFiles=bases, outputs=outputs,
                        entryAssembly=entry, entryType=entry_type)
        raw = (json.dumps(manifest, indent=2, ensure_ascii=False) + '\n').encode('utf8')
        if len(raw) > 4 * 1024 * 1024:
            raise ValueError('Manifest exceeds loader size limit')
        manifest_file = scratch / 'manifest.json'; manifest_file.write_bytes(raw)
        signature_file = scratch / 'manifest.sig'
        build.run([tools(), 'sign', private, manifest_file, signature_file])
        output.parent.mkdir(parents=True, exist_ok=True)
        # No partially built package can replace an earlier good release.
        descriptor, staging = tempfile.mkstemp(prefix=output.name + '.', suffix='.tmp', dir=output.parent)
        os.close(descriptor)
        try:
            with zipfile.ZipFile(staging, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
                for name, data in {'manifest.json': raw, 'manifest.sig': signature_file.read_bytes(),
                                   'publisher.xml': public, **payloads}.items():
                    info = zipfile.ZipInfo(name, date_time=(2026, 11, 20, 0, 0, 0))
                    info.compress_type = zipfile.ZIP_DEFLATED
                    archive.writestr(info, data)
            os.replace(staging, output)
        finally:
            if os.path.exists(staging):
                os.unlink(staging)
    print('Built ' + str(output))
    print(json.dumps(build.digest(output), sort_keys=True))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    if len(sys.argv) > 1 and sys.argv[1] == 'keygen':
        parser.add_argument('command', choices=['keygen'])
        parser.add_argument('--private', required=True, type=Path)
        parser.add_argument('--public', required=True, type=Path)
        args = parser.parse_args()
        operation = lambda: keygen(args.private, args.public)
    else:
        for name in ('project', 'game', 'key', 'out'):
            parser.add_argument('--' + name, required=True, type=Path)
        args = parser.parse_args()
        operation = lambda: package(args.project, args.game, args.key, args.out)
    try:
        operation()
    except (ValueError, KeyError, TypeError, OSError, ET.ParseError, RuntimeError, AssertionError) as error:
        print('error: ' + str(error), file=sys.stderr)
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
