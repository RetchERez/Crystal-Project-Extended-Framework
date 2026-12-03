"""Compile the real Steam transaction; never touch installed Steam or its accounts."""
from pathlib import Path
import importlib.util
import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import time
import unittest
from framework.test_support import cleanup_scratch

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / 'framework/SteamSetup.cs'
BASE = b'// retained header\r\n"UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "apps" { "55" { "LaunchOptions" "other" } "1637730" { "LastPlayed" "123" } } } } } "friends" "keep" }\r\n'
HARNESS = r'''
using System;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Web.Script.Serialization;
using ExtendedFramework.Launcher;
class Harness {
 static void Main(string[] a) {
  if(a[0]=="wait") {
   File.WriteAllText(a[1],"ready");
   while(!File.Exists(a[2])) System.Threading.Thread.Sleep(20);
   return;
  }
  var t = new SteamSetupTarget(a[1], a[2]);
  SteamSetupStatus s;
  if(a[0]=="locked") {
   using(var f = File.Open(t.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read))
    s=SteamSetup.Enable(t,a[3],a[4]);
  } else if(a[0]=="stale") {
   byte[] before=File.ReadAllBytes(t.ConfigPath);
   File.AppendAllText(t.ConfigPath,"\n// concurrent preference");
   try {
    typeof(SteamSetup).GetMethod("Commit",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{t,before,before});
    throw new Exception("stale write accepted");
   } catch(TargetInvocationException e) { Console.WriteLine(e.InnerException.GetType().Name); return; }
  } else if(a[0]=="inspect") s=SteamSetup.Inspect(t,a[3],a[4]);
  else if(a[0]=="restore") s=SteamSetup.Restore(t,a[3],a[4]);
  else s=SteamSetup.Enable(t,a[3],a[4]);
  if(a[0]=="privacy") {
   var directory=Directory.GetDirectories(Path.Combine(a[4],"SteamSetup"))[0];
   if(!Directory.GetAccessControl(directory).AreAccessRulesProtected) throw new Exception("Backup directory inherits broad permissions");
   foreach(var file in Directory.GetFiles(directory))
    foreach(FileSystemAccessRule rule in File.GetAccessControl(file).GetAccessRules(true,true,typeof(SecurityIdentifier)))
     if(rule.AccessControlType==AccessControlType.Allow && !rule.IdentityReference.Equals(WindowsIdentity.GetCurrent().User) &&
        !rule.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)))
      throw new Exception("Backup file is readable by another principal");
  }
  Console.WriteLine(new JavaScriptSerializer().Serialize(s));
 }
}
'''


class SteamSetupTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not SOURCE.exists():
            return
        cls.compiled = tempfile.TemporaryDirectory(prefix='steam setup compiled ')
        cls.addClassCleanup(cleanup_scratch, cls.compiled)
        area = Path(cls.compiled.name)
        fixture = area / 'Harness.cs'
        fixture.write_text(HARNESS)
        spec = importlib.util.spec_from_file_location('steam_setup_build', ROOT / 'framework/build_runtime.py')
        builder = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(builder)
        cls.exe = area / 'Harness.exe'
        builder.compile_cs(cls.exe, [SOURCE, fixture])

    def setUp(self):
        self.assertTrue(SOURCE.exists(), 'Steam preference transaction backend is missing')
        self.temp = tempfile.TemporaryDirectory(prefix='steam setup state ')
        self.addCleanup(cleanup_scratch, self.temp)
        self.area = Path(self.temp.name)
        self.steam = self.area / 'Steam'
        self.config = self.steam / 'userdata/123/config/localconfig.vdf'
        self.config.parent.mkdir(parents=True)
        self.config.write_bytes(BASE)
        self.state = self.area / 'Private Framework'
        self.launcher = str(self.area / 'Framework/Extended Framework.exe')

    def run_backend(self, mode='enable', account='123', launcher=None):
        p = subprocess.run([str(self.exe), mode, str(self.steam), account,
                            launcher or self.launcher, str(self.state)], capture_output=True, text=True, timeout=30)
        self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
        return json.loads(p.stdout)

    def test_enable_idempotent_and_exact_undo_preserves_other_account_and_app(self):
        other = self.steam / 'userdata/456/config/localconfig.vdf'
        other.parent.mkdir(parents=True)
        other.write_bytes(b'other account private data')
        self.assertTrue(self.run_backend('inspect')['CanEnable'])
        first = self.run_backend()
        self.assertTrue(first['Enabled'], first)
        enabled = self.config.read_bytes()
        self.assertIn(b'"55" { "LaunchOptions" "other" }', enabled)
        self.assertTrue(self.run_backend()['Enabled'])
        self.assertEqual(enabled, self.config.read_bytes())
        self.assertTrue(self.run_backend('inspect')['CanRestore'])
        self.assertFalse(self.run_backend('restore')['Enabled'])
        self.assertEqual(BASE, self.config.read_bytes())
        self.assertEqual(b'other account private data', other.read_bytes())

    def test_later_preferences_preserved_and_only_owned_leaf_removed(self):
        self.run_backend()
        later = self.config.read_bytes().replace(b'"friends" "keep"', b'"friends" "changed"')
        self.config.write_bytes(later)
        self.run_backend('restore')
        result = self.config.read_bytes()
        self.assertIn(b'"friends" "changed"', result)
        self.assertNotIn(b'--steam', result)
        self.assertIn(b'"LastPlayed" "123"', result)

    def test_existing_empty_leaf_is_restored_after_later_changes(self):
        before = BASE.replace(b'"LastPlayed" "123"', b'"LaunchOptions" "" "LastPlayed" "123"')
        self.config.write_bytes(before)
        self.run_backend()
        self.config.write_bytes(self.config.read_bytes().replace(b'"friends" "keep"', b'"friends" "new"'))
        self.run_backend('restore')
        self.assertIn(b'"LaunchOptions" ""', self.config.read_bytes())
        self.assertIn(b'"friends" "new"', self.config.read_bytes())

    def test_custom_options_never_overwritten_including_after_enable(self):
        custom = BASE.replace(b'"LastPlayed" "123"', b'"LaunchOptions" "--custom"')
        self.config.write_bytes(custom)
        self.assertFalse(self.run_backend()['Enabled'])
        self.assertEqual(custom, self.config.read_bytes())
        self.config.write_bytes(BASE)
        owned = self.run_backend()['LaunchOption']
        data = self.config.read_bytes().replace(owned.replace('\\', '\\\\').replace('"', '\\"').encode(), b'--custom')
        self.config.write_bytes(data)
        status = self.run_backend('restore')
        self.assertFalse(status['CanRestore'])
        self.assertEqual(data, self.config.read_bytes())

    def test_missing_parents_are_created_and_exactly_undone(self):
        for before in (b'"UserLocalConfigStore" { "unrelated" "yes" }', b'"UserLocalConfigStore" {}'):
            with self.subTest(before=before):
                self.config.write_bytes(before)
                self.assertTrue(self.run_backend()['Enabled'])
                self.run_backend('restore')
                self.assertEqual(before, self.config.read_bytes())

    def test_comments_escaped_quotes_braces_and_utf8_preserved(self):
        before = b'\xef\xbb\xbf' + BASE.replace(b'"friends" "keep"', b'"friends" "a\\"b { \\n }" /* { comment } */ // quote "\n')
        self.config.write_bytes(before)
        self.assertTrue(self.run_backend()['Enabled'])
        self.run_backend('restore')
        self.assertEqual(before, self.config.read_bytes())

    def test_duplicate_malformed_and_unknown_account_refused_without_writes(self):
        for before in (BASE.replace(b'"LastPlayed" "123"', b'"LaunchOptions" "" "launchoptions" ""'),
                       BASE + b'"UserLocalConfigStore" {}', BASE[:-4],
                       BASE.replace(b'"friends" "keep"', b'"friends" "bad\\q"'),
                       b'"UserLocalConfigStore" { "Software" "not-an-object" }'):
            with self.subTest(before=before):
                self.config.write_bytes(before)
                self.assertFalse(self.run_backend()['Enabled'])
                self.assertEqual(before, self.config.read_bytes())
        self.assertFalse(self.run_backend(account='999')['Enabled'])
        self.assertFalse(self.run_backend(account='../123')['Enabled'])

    def test_manual_owned_option_without_receipt_can_restore(self):
        owned = ('"' + self.launcher + '" --steam %command%').replace('\\', '\\\\').replace('"', '\\"')
        self.config.write_bytes(BASE.replace(b'"LastPlayed" "123"', ('"LaunchOptions" "' + owned + '"').encode()))
        self.assertTrue(self.run_backend('inspect')['Enabled'])
        self.assertTrue(self.run_backend('inspect')['CanRestore'])
        self.run_backend('restore')
        self.assertNotIn(b'--steam', self.config.read_bytes())

    def test_corrupt_receipt_or_backup_refused(self):
        self.run_backend()
        receipt = next(self.state.rglob('transaction.receipt'))
        original = receipt.read_bytes()
        receipt.write_bytes(b'corrupt')
        enabled = self.config.read_bytes()
        self.assertFalse(self.run_backend('restore')['CanRestore'])
        self.assertEqual(enabled, self.config.read_bytes())
        receipt.write_bytes(original)
        backup = next(self.state.rglob('before.vdf'))
        backup.write_bytes(b'corrupt')
        self.assertFalse(self.run_backend('restore')['CanRestore'])
        self.assertEqual(enabled, self.config.read_bytes())

    def test_failed_replace_keeps_receipt_and_can_retry(self):
        self.assertFalse(self.run_backend('locked')['Enabled'])
        self.assertEqual(BASE, self.config.read_bytes())
        self.assertTrue(list(self.state.rglob('transaction.receipt')))
        self.assertTrue(self.run_backend()['Enabled'])
        self.run_backend('restore')
        self.assertEqual(BASE, self.config.read_bytes())

    def test_pending_receipt_cannot_overwrite_later_preferences(self):
        self.assertFalse(self.run_backend('locked')['Enabled'])
        later = BASE.replace(b'"friends" "keep"', b'"friends" "new"')
        self.config.write_bytes(later)
        self.assertFalse(self.run_backend()['Enabled'])
        self.assertEqual(later, self.config.read_bytes())

    def test_manual_disable_and_later_preferences_can_enable_again(self):
        owned = self.run_backend()['LaunchOption']
        literal = owned.replace('\\', '\\\\').replace('"', '\\"').encode()
        later = self.config.read_bytes().replace(literal, b'').replace(b'"friends" "keep"', b'"friends" "changed"')
        self.config.write_bytes(later)
        self.assertTrue(self.run_backend('inspect')['CanEnable'])
        self.assertTrue(self.run_backend()['Enabled'])
        history = list(self.state.glob('SteamSetup/*/History/*/before.vdf'))
        self.assertEqual(len(history), 1)
        self.assertEqual(history[0].read_bytes(), BASE)
        self.run_backend('restore')
        self.assertEqual(later, self.config.read_bytes())

    def test_running_matching_steam_refuses_write_but_other_directory_is_allowed(self):
        # Both processes below are this test's harmless compiled fixture, never Steam.
        for matches in (True, False):
            with self.subTest(matches=matches):
                directory = self.steam if matches else self.area / 'Other Steam'
                directory.mkdir(exist_ok=True)
                executable = directory / 'steam.exe'
                shutil.copy2(self.exe, executable)
                ready, stop = directory / 'ready', directory / 'stop'
                process = subprocess.Popen([str(executable), 'wait', str(ready), str(stop)], creationflags=subprocess.CREATE_NO_WINDOW)
                try:
                    deadline = time.monotonic() + 10
                    while not ready.exists() and time.monotonic() < deadline:
                        time.sleep(.02)
                    self.assertTrue(ready.exists(), 'Harmless process fixture did not start')
                    status = self.run_backend()
                    self.assertEqual(status['Enabled'], not matches, status)
                    if matches:
                        self.assertEqual(BASE, self.config.read_bytes())
                        self.assertFalse(list(self.state.rglob('transaction.receipt')))
                    else:
                        restored = self.run_backend('restore')
                        self.assertTrue(restored['CanEnable'], {'restore': restored, 'fixturePid': process.pid, 'fixtureExited': process.poll()})
                        self.assertFalse(restored['Enabled'], restored)
                        self.assertEqual(BASE, self.config.read_bytes(), restored)
                finally:
                    stop.write_text('stop')
                    process.wait(timeout=10)
                    # wait() alone retains Popen's Windows process handle. Release
                    # our fixture handle before the next subtest. Other system
                    # handles may still retain a zero-thread process entry.
                    process._handle.Close()

    def test_terminated_fixture_with_retained_handle_does_not_block_enable(self):
        executable = self.steam / 'steam.exe'
        shutil.copy2(self.exe, executable)
        ready, stop = self.steam / 'ready', self.steam / 'stop'
        process = subprocess.Popen([str(executable), 'wait', str(ready), str(stop)], creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            deadline = time.monotonic() + 10
            while not ready.exists() and time.monotonic() < deadline:
                time.sleep(.02)
            self.assertTrue(ready.exists(), 'Harmless process fixture did not start')
            stop.write_text('stop')
            self.assertEqual(process.wait(timeout=10), 0)
            # Deliberately retain the native handle: Windows may enumerate this
            # terminated steam.exe even though it has no execution threads.
            status = self.run_backend()
            self.assertTrue(status['Enabled'], {'status': status, 'terminatedFixturePid': process.pid})
        finally:
            stop.write_text('stop')
            process.wait(timeout=10)
            process._handle.Close()

    def test_stale_snapshot_guard_refuses_conflicting_write(self):
        p = subprocess.run([str(self.exe), 'stale', str(self.steam), '123', self.launcher, str(self.state)], capture_output=True, text=True)
        self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
        self.assertIn('IOException', p.stdout)
        self.assertEqual(BASE + b'\n// concurrent preference', self.config.read_bytes())

    def test_receipts_and_backups_allow_only_current_user_and_system(self):
        self.assertTrue(self.run_backend('privacy')['Enabled'])

    def test_configuration_over_read_bound_is_refused(self):
        before = BASE + b' ' * (32 * 1024 * 1024)
        self.config.write_bytes(before)
        self.assertFalse(self.run_backend()['Enabled'])
        self.assertEqual(hashlib.sha256(before).digest(), hashlib.sha256(self.config.read_bytes()).digest())
        self.assertFalse(list(self.state.rglob('transaction.receipt')))

    def test_redirected_config_path_refused(self):
        destination = self.area / 'redirected'
        destination.mkdir()
        copy = destination / 'localconfig.vdf'
        copy.write_bytes(BASE)
        self.config.unlink()
        self.config.parent.rmdir()
        p = subprocess.run(['cmd', '/c', 'mklink', '/J', str(self.config.parent), str(destination)], capture_output=True, text=True)
        self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
        self.addCleanup(lambda: os.rmdir(self.config.parent))
        self.assertFalse(self.run_backend()['Enabled'])
        self.assertEqual(BASE, copy.read_bytes())

    def test_redirected_private_state_path_refused(self):
        destination = self.area / 'other private folder'
        destination.mkdir()
        p = subprocess.run(['cmd', '/c', 'mklink', '/J', str(self.state), str(destination)], capture_output=True, text=True)
        self.assertEqual(p.returncode, 0, p.stdout + p.stderr)
        self.addCleanup(lambda: os.rmdir(self.state))
        self.assertFalse(self.run_backend()['Enabled'])
        self.assertEqual(BASE, self.config.read_bytes())
        self.assertEqual([], list(destination.iterdir()))


if __name__ == '__main__':
    unittest.main()
