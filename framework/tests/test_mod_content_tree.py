"""Verify signed nested content against real Core.cs without starting a game."""
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

from framework.test_support import cleanup_scratch

ROOT = Path(__file__).resolve().parents[2]
HARNESS = r'''
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using ExtendedFramework.Launcher;

namespace ExtendedFramework.Launcher {
    static class TrustedKey { public static string PublicXml; }
    // Isolate content-tree validation from engine bootstrap and native startup.
    static class FrameworkKernel {
        public static void Install(string r,string p,List<ActiveMod> a,CampaignManifest m) {}
        public static bool Verify(string r,string p,List<ActiveMod> a,CampaignManifest m) { return true; }
    }
}
static class ContentTreeProbe {
    static void Entry(ZipArchive zip,string name,byte[] bytes) {
        using(var stream=zip.CreateEntry(name).Open())stream.Write(bytes,0,bytes.Length);
    }
    public static void Main(string[] args) {
        string root=args[0],mode=args[1],runtime=Path.Combine(root,"Runtime"),profile=Path.Combine(root,"Profile");
        Directory.CreateDirectory(runtime);Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(runtime,"steam_appid.txt"),"1637730");
        File.WriteAllText(Path.Combine(runtime,"profile.txt"),profile);
        byte[] png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl6hAAAAABJRU5ErkJggg==");
        string relative=mode=="flat"?"Content/Mods/Campaign.json":"Content/Mods/OriginalArt/Actors/Pet.png";
        string image=Path.Combine(runtime,relative.Replace('/',Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(image));File.WriteAllBytes(image,png);
        var manifest=new CampaignManifest { schema=2,extensionMinVersion=2,apiVersion=1,sequence=1,
            campaignId="11111111-1111-4111-8111-111111111111",packageType="campaign",title="Content fixture",version="1",
            baseFiles=new Dictionary<string,string>{{"Crystal Project.exe",Files.Hash(new byte[0])}},
            outputs=new List<OutputFile>{new OutputFile {path=relative,kind="file",payload="payload/image",
                sha256=Files.Hash(png),payloadSha256=Files.Hash(png),bytes=png.Length}}};
        using(var rsa=new RSACryptoServiceProvider(2048)) {
            rsa.PersistKeyInCsp=false;TrustedKey.PublicXml=rsa.ToXmlString(false);
            byte[] raw=Encoding.UTF8.GetBytes(Files.Json.Serialize(manifest));
            using(var archive=new MemoryStream()) {
                using(var zip=new ZipArchive(archive,ZipArchiveMode.Create,true)) {
                    Entry(zip,"manifest.json",raw);Entry(zip,"manifest.sig",rsa.SignData(raw,CryptoConfig.MapNameToOID("SHA256")));
                    Entry(zip,"publisher.xml",Encoding.UTF8.GetBytes(TrustedKey.PublicXml));Entry(zip,"payload/image",png);
                }
                archive.Position=0;
                using(var package=new CampaignPackage(archive,"in-memory signed test")) {
                    string mods=Path.Combine(runtime,"Content","Mods");
                    if(mode=="extra-root")File.WriteAllText(Path.Combine(mods,"extra.txt"),"unapproved");
                    if(mode=="extra-nested")File.WriteAllText(Path.Combine(Path.GetDirectoryName(image),"extra.png"),"unapproved");
                    if(mode=="extra-dir")Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(image),"Empty"));
                    if(mode=="vanilla-json")File.WriteAllText(Path.Combine(mods,"VanillaEditorMod.json"),"{}");
                    if(mode=="tampered")File.WriteAllText(image,"changed signed output");
                    if(mode=="junction") {
                        string target=Path.Combine(root,"External");Directory.CreateDirectory(target);
                        var start=new System.Diagnostics.ProcessStartInfo("cmd.exe","/c mklink /J \""+Path.Combine(mods,"Redirected")+"\" \""+target+"\"") {
                            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                        using(var process=System.Diagnostics.Process.Start(start)) {
                            process.StandardOutput.ReadToEnd();string error=process.StandardError.ReadToEnd();process.WaitForExit();
                            if(process.ExitCode!=0)throw new Exception("Junction fixture failed: "+error);
                        }
                    }
                    bool valid=false;
                    try {valid=(bool)typeof(ExtensionSession).GetMethod("VerifyRuntime",BindingFlags.Static|BindingFlags.NonPublic)
                        .Invoke(null,new object[]{runtime,profile,package});}
                    catch(TargetInvocationException error) {
                        if(!(error.InnerException is IOException))throw;
                    }
                    finally {if(mode=="junction")Directory.Delete(Path.Combine(mods,"Redirected"));}
                    Console.WriteLine(valid?"accepted":"rejected");
                }
            }
        }
    }
}
'''


class ModContentTreeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory(prefix='framework-content-validator-')
        cls.addClassCleanup(cleanup_scratch, cls.temp)
        area = Path(cls.temp.name)
        fixture = area / 'Probe.cs'
        fixture.write_text(HARNESS, encoding='utf-8')
        spec = importlib.util.spec_from_file_location('content_tree_builder', ROOT / 'framework/build_runtime.py')
        builder = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(builder)
        cls.exe = area / 'Probe.exe'
        builder.compile_cs(cls.exe, [ROOT / 'framework' / name for name in
                           ('Core.cs', 'ModResolver.cs', 'PublisherTrust.cs', 'WorldRecipe.cs')] + [fixture],
                           references=[builder.REF / 'System.IO.Compression.dll',
                                       builder.REF / 'System.IO.Compression.FileSystem.dll'])

    def probe(self, mode):
        with tempfile.TemporaryDirectory(prefix='framework-content-case-') as directory:
            result = subprocess.run([str(self.exe), directory, mode], capture_output=True, text=True, timeout=20)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            return result.stdout.strip()

    def test_signed_nested_png_and_ancestor_directories_accepted(self):
        self.assertEqual(self.probe('nested'), 'accepted')

    def test_declared_flat_native_mod_still_accepted(self):
        self.assertEqual(self.probe('flat'), 'accepted')

    def test_undeclared_root_file_rejected(self):
        self.assertEqual(self.probe('extra-root'), 'rejected')

    def test_undeclared_nested_file_rejected(self):
        self.assertEqual(self.probe('extra-nested'), 'rejected')

    def test_undeclared_empty_subdirectory_rejected(self):
        self.assertEqual(self.probe('extra-dir'), 'rejected')

    def test_unsigned_vanilla_editor_mod_still_rejected(self):
        self.assertEqual(self.probe('vanilla-json'), 'rejected')

    def test_tampered_signed_image_rejected(self):
        self.assertEqual(self.probe('tampered'), 'rejected')

    def test_reparse_directory_rejected(self):
        self.assertEqual(self.probe('junction'), 'rejected')
