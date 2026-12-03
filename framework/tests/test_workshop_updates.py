"""Authenticate Workshop host discovery without starting a game or update host."""
import ctypes
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
WORK = ROOT / 'work/extended_framework_20261120'
SIGNER = ROOT / 'work/extension_launcher_20261120/BuildSigner.exe'
KEY = ROOT / 'work/extension_launcher_20261120/publisher-private.xml'
SEQUENCE = 2026120302


class WorkshopUpdateTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.compilation = tempfile.TemporaryDirectory(prefix='framework updater probe ', ignore_cleanup_errors=True)
        cls.addClassCleanup(cls.compilation.cleanup)
        area = Path(cls.compilation.name)
        source = area / 'Probe.cs'
        source.write_text('''using System;using System.Linq;using System.Reflection;
using ExtendedFramework.Launcher;
class Probe {static int Main(string[] args) {try {
if(args[0]=="quote") {var method=typeof(WorkshopUpdates).GetMethod("QuoteArgument",BindingFlags.NonPublic|BindingFlags.Static);
Console.WriteLine(Files.Json.Serialize(args.Skip(1).Select(a=>(string)method.Invoke(null,new object[]{a})).ToArray()));}
else if(args[0]=="verify")Console.WriteLine(WorkshopUpdates.Verify(args[1])?"true":"false");
else Console.WriteLine(WorkshopUpdates.Find(args.Skip(2),args[1])??"");
return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}}''')
        cls.probe = area / 'UpdaterProbe.exe'
        compiler = Path('C:/Program Files/dotnet/sdk/9.0.319/Roslyn/bincore/csc.dll')
        refs = Path('C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8')
        arguments = ['dotnet', str(compiler), '/nologo', '/target:exe', '/platform:x64',
                     '/nowarn:0649,0436', '/out:' + str(cls.probe),
                     *['/r:' + str(refs / (name + '.dll')) for name in
                       ('mscorlib', 'System', 'System.Core', 'System.Web.Extensions')],
                     '/r:' + str(WORK / 'Release/Extended Framework.exe'),
                     str(ROOT / 'framework/WorkshopUpdates.cs'), str(WORK / 'TrustedKey.g.cs'), str(source)]
        result = subprocess.run(arguments, capture_output=True, text=True, timeout=30)
        if result.returncode:
            raise AssertionError(result.stdout + result.stderr)
        # CLR assembly resolution requires the real Files/Discovery assembly beside the probe.
        import shutil
        shutil.copy2(WORK / 'Release/Extended Framework.exe', area / 'Extended Framework.exe')

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='framework workshop update ', ignore_cleanup_errors=True)
        self.addCleanup(self.temp.cleanup)
        self.area = Path(self.temp.name)
        self.current = self.area / 'Stable/Extended Framework.exe'
        self.current.parent.mkdir()
        self.current.write_bytes(b'current authenticated fixture host')

    def invoke(self, command, *args):
        result = subprocess.run([str(self.probe), command, *map(str, args)], capture_output=True,
                                text=True, timeout=20, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        return result.stdout.strip()

    def release(self, directory, sequence=SEQUENCE + 1, data=b'new signed fixture host', key=KEY, **overrides):
        directory.mkdir(parents=True, exist_ok=True)
        executable = directory / 'Extended Framework.exe'
        executable.write_bytes(data)
        manifest = dict(schema=1, frameworkId='4578eec0-f114-49c3-943b-7d217e685609',
                        sequence=sequence, protocolVersion=2, apiVersion=1,
                        launcher='Extended Framework.exe', sha256=hashlib.sha256(data).hexdigest())
        manifest.update(overrides)
        path = directory / 'Extended Framework.efmanifest'
        path.write_text(json.dumps(manifest, separators=(',', ':')), encoding='utf-8')
        result = subprocess.run([str(SIGNER), 'sign', str(key), str(path),
                                 str(directory / 'Extended Framework.efsignature')],
                                capture_output=True, text=True, timeout=20)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        return executable

    def test_highest_authenticated_newer_host_at_root_or_one_child_is_selected(self):
        item = self.area / '12345'
        self.release(item, SEQUENCE + 1)
        newest = self.release(item / 'Framework', SEQUENCE + 3)
        self.release(item / 'Ignored/TooDeep', SEQUENCE + 9)
        self.assertEqual(self.invoke('find', self.current, item), str(newest))
        self.assertEqual(self.invoke('verify', newest), 'true')

    def test_same_build_stale_equal_sequence_and_bad_signature_are_ignored(self):
        same = self.area / '1'; self.release(same, SEQUENCE + 3, self.current.read_bytes())
        stale = self.area / '2'; self.release(stale, SEQUENCE - 1)
        equal = self.area / '3'; self.release(equal, SEQUENCE)
        bad = self.area / '4'; self.release(bad)
        (bad / 'Extended Framework.efsignature').write_bytes(b'broken')
        self.assertEqual(self.invoke('find', self.current, same, stale, equal, bad), '')

    def test_portable_setup_cannot_handoff_to_the_previous_workshop_release(self):
        previous = self.area / 'previous-workshop'
        self.release(previous, 2026120204, b'previous private workshop launcher')
        self.assertEqual(self.invoke('find', self.current, previous), '')

    def test_wrong_publisher_manifest_tampering_and_executable_tampering_are_ignored(self):
        private = self.area / 'other-private.xml'; public = self.area / 'other-public.xml'
        result = subprocess.run([str(SIGNER), 'key', str(private), str(public)], capture_output=True, timeout=20)
        self.assertEqual(result.returncode, 0)
        wrong = self.area / '1'; self.release(wrong, key=private)
        raw = self.area / '2'; self.release(raw)
        path = raw / 'Extended Framework.efmanifest'; path.write_bytes(path.read_bytes() + b' ')
        binary = self.area / '3'; executable = self.release(binary); executable.write_bytes(b'tampered')
        self.assertEqual(self.invoke('find', self.current, wrong, raw, binary), '')

    def test_signed_current_sidecar_prevents_downgrade_and_unknown_launcher_is_rejected(self):
        self.release(self.current.parent, SEQUENCE + 5, self.current.read_bytes())
        older = self.area / '1'; self.release(older, SEQUENCE + 4)
        escape = self.area / '2'; self.release(escape, SEQUENCE + 6, launcher='../outside.exe')
        unknown = self.area / '3'; self.release(unknown, SEQUENCE + 7, launcher='other.exe')
        incompatible = self.area / '4'; self.release(incompatible, SEQUENCE + 8, protocolVersion=99)
        self.assertEqual(self.invoke('find', self.current, older, escape, unknown, incompatible), '')

    def test_redirected_item_and_child_paths_are_ignored(self):
        outside = self.area / 'Outside'; self.release(outside)
        item = self.area / '12345'; item.mkdir()
        link = item / 'Framework'
        try:
            link.symlink_to(outside, target_is_directory=True)
        except OSError:
            # Directory junctions do not require Developer Mode or elevation.
            result = subprocess.run(['cmd', '/c', 'mklink', '/J', str(link), str(outside)],
                                    capture_output=True, text=True)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.invoke('find', self.current, item, link), '')

    def test_windows_argument_quoting_round_trips_spaces_quotes_and_trailing_slashes(self):
        values = ['', 'plain', 'two words', 'quote"inside', 'C:\\spaced path\\', '\\\\"', '--campaign']
        quoted = json.loads(self.invoke('quote', *values))
        count = ctypes.c_int()
        shell32 = ctypes.windll.shell32
        shell32.CommandLineToArgvW.argtypes = [ctypes.c_wchar_p, ctypes.POINTER(ctypes.c_int)]
        shell32.CommandLineToArgvW.restype = ctypes.POINTER(ctypes.c_wchar_p)
        pointer = shell32.CommandLineToArgvW('probe.exe ' + ' '.join(quoted), ctypes.byref(count))
        self.assertTrue(pointer)
        try:
            self.assertEqual([pointer[index] for index in range(1, count.value)], values)
        finally:
            ctypes.windll.kernel32.LocalFree(ctypes.cast(pointer, ctypes.c_void_p))


if __name__ == '__main__':
    unittest.main()
