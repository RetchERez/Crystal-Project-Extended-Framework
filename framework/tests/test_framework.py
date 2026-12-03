from framework.test_support import cleanup_scratch
"""Integration against the real shared launcher, with owned-game console fixtures."""
from pathlib import Path
import hashlib, importlib.util, json, os, shutil, subprocess, tempfile, unittest, zipfile

ROOT=Path(__file__).resolve().parents[2]
WORK=ROOT/'work/extended_framework_20261120'
EXE=WORK/'Release/Extended Framework.exe'
SIGNER=ROOT/'work/extension_launcher_20261120/BuildSigner.exe'
KEY=ROOT/'work/extension_launcher_20261120/publisher-private.xml'
CAMPAIGN='11111111-1111-4111-8111-111111111111'
OTHER='22222222-2222-4222-8222-222222222222'
ADDON='33333333-3333-4333-8333-333333333333'
DEPENDENCY='44444444-4444-4444-8444-444444444444'
def sha(data):return hashlib.sha256(data).hexdigest()

class FrameworkTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not EXE.exists():return
        spec=importlib.util.spec_from_file_location('legacy_build',ROOT/'extension/build.py')
        cls.build=importlib.util.module_from_spec(spec);spec.loader.exec_module(cls.build)
        cls.fixtures=WORK/'Integration';cls.fixtures.mkdir(exist_ok=True)
        source=cls.fixtures/'GameProbe.cs'
        source.write_text('public class GameProbe {public static int Value=1;public static void Main(string[] args){System.IO.File.WriteAllText(args[0],Value.ToString());}}')
        cls.build.compile_cs(cls.fixtures/'Fixture.exe',[source])
        source=cls.fixtures/'ProbeMod.cs'
        source.write_text('using ExtendedFramework;public class ProbeMod:IExtendedMod {public void Initialize(IModContext context){context.GameAssembly.GetType("GameProbe").GetField("Value").SetValue(null,9);context.Log("probe initialized");}}')
        refs=['/reference:'+str(cls.build.REF/(a+'.dll'))for a in cls.build.ASSEMBLIES]
        cls.build.run(['dotnet',cls.build.CSC,'/nologo','/noconfig','/nostdlib+','/target:library','/out:'+str(cls.fixtures/'ProbeMod.dll'),*refs,'/reference:'+str(WORK/'Runtime/ExtendedFramework.Api.dll'),source])
    def setUp(self):
        self.assertTrue(EXE.is_file(),'Shared Extended Framework launcher has not been built')
        self.temp=tempfile.TemporaryDirectory(prefix='extended framework ');self.addCleanup(cleanup_scratch,self.temp)
        self.area=Path(self.temp.name);self.game=self.area/'Owned game';self.game.mkdir()
        shutil.copy2(self.fixtures/'Fixture.exe',self.game/'Crystal Project.exe')
        (self.game/'vanilla.sav').write_bytes(b'untouched original save')
        self.root=self.area/'Framework';self.packages=self.root/'Packages';self.packages.mkdir(parents=True)
        self.before={p.name:sha(p.read_bytes())for p in self.game.iterdir()}
    def package(self,id=CAMPAIGN,kind='campaign',sequence=1,deps=None,conflicts=None,supported=None,extra=None,key=KEY,publisher=None,overrides=None):
        outputs=[];payloads={}
        if kind=='plugin':
            data=(self.fixtures/'ProbeMod.dll').read_bytes();path='Plugins/'+id+'/ProbeMod.dll'
            outputs.append(dict(path=path,kind='file',source=None,payload='payload/code',sha256=sha(data),bytes=len(data),payloadSha256=sha(data)));payloads['payload/code']=data
        if extra:
            path,data=extra;payload='payload/extra';outputs.append(dict(path=path,kind='file',payload=payload,sha256=sha(data),bytes=len(data),payloadSha256=sha(data)));payloads[payload]=data
        manifest=dict(schema=2,extensionMinVersion=2,apiVersion=1,campaignId=id,packageType=kind,title='Independent '+kind+' '+id[:4],version='1.0',sequence=sequence,
            dependencies=deps or [],conflicts=conflicts or [],supportedCampaigns=supported or [],
            baseFiles={'Crystal Project.exe':sha((self.game/'Crystal Project.exe').read_bytes())},outputs=outputs,
            entryAssembly=('Plugins/'+id+'/ProbeMod.dll')if kind=='plugin'else None,entryType='ProbeMod'if kind=='plugin'else None)
        if overrides:manifest.update(overrides)
        raw=json.dumps(manifest,separators=(',',':')).encode();source=self.area/'manifest.json';source.write_bytes(raw)
        signature=self.area/'manifest.sig';subprocess.run([str(SIGNER),'sign',str(key),str(source),str(signature)],check=True,capture_output=True)
        package=self.packages/(id+'-'+str(sequence)+'.efmod')
        with zipfile.ZipFile(package,'w')as z:
            z.writestr('manifest.json',raw);z.write(signature,'manifest.sig')
            if publisher:z.write(publisher,'publisher.xml')
            for name,data in payloads.items():z.writestr(name,data)
        return package
    def run_launcher(self,*args,success=True):
        report=self.area/'report.json';report.unlink(missing_ok=True)
        result=subprocess.run([str(EXE),'--headless','--root',str(self.root),'--game',str(self.game),'--report',str(report),*args],capture_output=True,text=True,timeout=60)
        actual=json.loads(report.read_text())if report.exists()else {}
        if success:self.assertEqual(result.returncode,0,result.stdout+result.stderr)
        else:self.assertNotEqual(result.returncode,0,result.stdout+result.stderr)
        self.assertEqual(self.before,{p.name:sha(p.read_bytes())for p in self.game.iterdir()},'Owned game/save changed')
        return actual
    def prepare(self,id=CAMPAIGN,mods='',success=True):return self.run_launcher('--prepare-only','--campaign',id,'--mods',mods,success=success)
    def test_independent_campaign_without_hollow_star(self):
        self.package();p=self.prepare()
        self.assertEqual(p['campaignId'],CAMPAIGN);self.assertEqual([m['id']for m in p['mods']],[CAMPAIGN])
        self.assertTrue((Path(p['runtime'])/'ExtendedFramework.Runtime.dll').is_file())
    def test_real_addon_executes_through_injected_framework(self):
        self.package();self.package(ADDON,'plugin');p=self.prepare(mods=ADDON)
        output=self.area/'result.txt';r=subprocess.run([str(Path(p['runtime'])/'Crystal Project.exe'),str(output)],capture_output=True,text=True,timeout=20)
        self.assertEqual(r.returncode,0,r.stdout+r.stderr);self.assertEqual(output.read_text(),'9')
        self.assertIn('probe initialized',(Path(p['profile'])/'Logs/extended-framework.log').read_text())
    def test_dependency_order_and_active_list(self):
        self.package();self.package(DEPENDENCY,'plugin');self.package(ADDON,'plugin',deps=[dict(id=DEPENDENCY,minSequence=1)])
        p=self.prepare(mods=ADDON);self.assertEqual([m['id']for m in p['mods']],[CAMPAIGN,DEPENDENCY,ADDON])
    def test_missing_dependency_and_cycle_rejected(self):
        self.package();self.package(ADDON,'plugin',deps=[dict(id=DEPENDENCY,minSequence=2)])
        self.assertIn('Missing dependency',self.prepare(mods=ADDON,success=False)['error'])
        self.package(DEPENDENCY,'plugin',2,deps=[dict(id=ADDON,minSequence=1)])
        self.assertIn('cycle',self.prepare(mods=ADDON,success=False)['error'])
    def test_conflicts_and_wrong_campaign_rejected(self):
        self.package();self.package(DEPENDENCY,'plugin');self.package(ADDON,'plugin',conflicts=[DEPENDENCY])
        self.assertIn('conflicts',self.prepare(mods=ADDON+','+DEPENDENCY,success=False)['error'])
        self.package(ADDON,'plugin',2,supported=[OTHER]);self.assertIn('does not support',self.prepare(mods=ADDON,success=False)['error'])
    def test_duplicate_runtime_paths_rejected(self):
        self.package(extra=('Plugins/'+ADDON+'/ProbeMod.dll',b'collision'));self.package(ADDON,'plugin')
        self.assertIn('same runtime path',self.prepare(mods=ADDON,success=False)['error'])
    def test_profile_isolation_and_downgrade_after_other_campaign(self):
        self.package(sequence=2);first=self.prepare();self.package(OTHER);other=self.prepare(OTHER)
        self.assertNotEqual(first['profile'],other['profile'])
        self.package(ADDON,'plugin');with_addon=self.prepare(mods=ADDON);self.assertNotEqual(first['profile'],with_addon['profile'])
        (Path(first['profile'])/'sentinel.sav').write_bytes(b'keep')
        (self.packages/(CAMPAIGN+'-2.efmod')).unlink();self.package(sequence=1)
        self.assertIn('newer',self.run_launcher('--prepare-only','--campaign',CAMPAIGN,'--package',str(self.packages/(CAMPAIGN+'-1.efmod')),success=False)['error'].lower());self.assertEqual((Path(first['profile'])/'sentinel.sav').read_bytes(),b'keep')
    def test_trust_independent_author_and_tampering(self):
        key=self.area/'author-private.xml';public=self.area/'author-public.xml'
        subprocess.run([str(SIGNER),'key',str(key),str(public)],capture_output=True,check=True)
        package=self.package(key=key,publisher=public)
        self.assertIn('not installed or trusted',self.prepare(success=False)['error'])
        self.run_launcher('--list','--trust-key',str(public));self.prepare()
        with zipfile.ZipFile(package)as z:entries={name:z.read(name)for name in z.namelist()}
        entries['manifest.sig']=b'bad signature'
        with zipfile.ZipFile(package,'w')as z:
            for name,data in entries.items():z.writestr(name,data)
        # The cached verified package remains available; explicitly tampered input must fail.
        self.run_launcher('--prepare-only','--campaign',CAMPAIGN,'--package',str(package),success=False)
    def test_cache_repair_and_profile_preserved(self):
        self.package();p=self.prepare();profile=Path(p['profile']);(profile/'sentinel.sav').write_bytes(b'keep')
        self.assertTrue(self.prepare()['reused'])
        (Path(p['runtime'])/'ExtendedFramework.Runtime.dll').write_bytes(b'tampered')
        repaired=self.prepare();self.assertFalse(repaired['reused']);self.assertEqual(profile,Path(repaired['profile']));self.assertEqual((profile/'sentinel.sav').read_bytes(),b'keep')
    def test_noncanonical_id_and_malformed_package_do_not_break_catalog(self):
        self.package()
        self.package(ADDON,'plugin',overrides={'campaignId':'ABCDEFAB-1234-4234-8234-1234567890AB'})
        catalog=self.run_launcher('--list')
        self.assertTrue(any('canonical' in message for message in catalog['diagnostics']))
        self.package(ADDON,'plugin',overrides={'outputs':[None]})
        catalog=self.run_launcher('--list')
        self.assertTrue(any('output' in message.lower() for message in catalog['diagnostics']))
        self.prepare()
    def test_multiple_explicit_packages_and_saved_addon_selection(self):
        campaign=self.package();addon=self.package(ADDON,'plugin')
        p=self.run_launcher('--prepare-only','--campaign',CAMPAIGN,'--mods',ADDON,'--package',str(campaign),'--package',str(addon))
        again=self.run_launcher('--prepare-only','--campaign',CAMPAIGN)
        self.assertEqual(p['profile'],again['profile']);self.assertEqual([m['id']for m in again['mods']],[CAMPAIGN,ADDON])
    def test_catalog_has_no_fixed_campaign_filter(self):
        self.package();self.package(OTHER);self.package(ADDON,'plugin')
        p=self.run_launcher('--list');ids={m['id']for m in p['mods']}
        self.assertTrue({CAMPAIGN,OTHER,ADDON}.issubset(ids))
    def test_steam_enable_is_opt_in_and_does_not_edit_steam(self):
        result=self.run_launcher('--enable-steam')
        self.assertFalse(result['steamConfigurationChanged']);self.assertFalse(result['gameLaunched'])
        self.assertIn('--steam %command%',result['launchOption'])
        self.assertTrue(Path(result['launcher']).is_file());self.assertFalse((self.root/'Profiles').exists())
    def test_headless_setup_alias_only_prepares_the_launcher(self):
        result=self.run_launcher('--setup')
        self.assertFalse(result['steamConfigurationChanged']);self.assertFalse(result['gameLaunched'])
        self.assertIn('--steam %command%',result['launchOption'])
        self.assertTrue(Path(result['launcher']).is_file());self.assertFalse((self.root/'Profiles').exists())
    def test_fresh_steam_start_selects_the_only_explicit_campaign(self):
        self.package(id='4b3887af-245f-4bee-8356-33c0ec6e3e3a')
        campaign=self.package()
        result=self.run_launcher('--prepare-only','--steam','--package',str(campaign))
        self.assertEqual(result['campaignId'],CAMPAIGN)
    def test_remembered_stock_selection_is_not_replaced_by_a_new_campaign(self):
        stock='4b3887af-245f-4bee-8356-33c0ec6e3e3a';stock_package=self.package(id=stock);campaign=self.package()
        selection=self.root/'Framework/native-selection.json';selection.parent.mkdir(parents=True)
        selection.write_text(json.dumps(dict(campaign=stock,mods=[])))
        result=self.run_launcher('--prepare-only','--steam','--package',str(stock_package),'--package',str(campaign))
        self.assertEqual(result['campaignId'],stock)
    def test_multiple_explicit_campaigns_keep_the_stock_default(self):
        stock=self.package(id='4b3887af-245f-4bee-8356-33c0ec6e3e3a');first=self.package();second=self.package(OTHER)
        result=self.run_launcher('--prepare-only','--steam','--package',str(stock),'--package',str(first),'--package',str(second))
        self.assertEqual(result['campaignId'],'4b3887af-245f-4bee-8356-33c0ec6e3e3a')
    def test_uninstalled_remembered_campaign_falls_back_to_the_single_campaign(self):
        campaign=self.package();selection=self.root/'Framework/native-selection.json';selection.parent.mkdir(parents=True)
        selection.write_text(json.dumps(dict(campaign=OTHER,mods=[])))
        result=self.run_launcher('--prepare-only','--steam','--package',str(campaign))
        self.assertEqual(result['campaignId'],CAMPAIGN)
    def test_temporary_stock_default_does_not_disable_a_later_campaign_download(self):
        source=self.area/'NoopGame.cs';source.write_text('public class GameProbe {public static void Main(){}}')
        self.build.compile_cs(self.game/'Crystal Project.exe',[source])
        self.before={p.name:sha(p.read_bytes())for p in self.game.iterdir()}
        stock=self.package(id='4b3887af-245f-4bee-8356-33c0ec6e3e3a')
        self.run_launcher('--steam','--package',str(stock))
        self.assertFalse((self.root/'Framework/native-selection.json').exists())
        campaign=self.package()
        result=self.run_launcher('--prepare-only','--steam','--package',str(campaign))
        self.assertEqual(result['campaignId'],CAMPAIGN)
    def test_workshop_package_does_not_create_a_local_fallback_copy(self):
        package=self.package()
        managed=self.area/'Steam Library/steamapps/workshop/content/1637730/12345/campaign.efmod'
        managed.parent.mkdir(parents=True);shutil.move(str(package),managed)
        result=self.run_launcher('--prepare-only','--campaign',CAMPAIGN,'--package',str(managed))
        self.assertEqual(result['campaignId'],CAMPAIGN)
        self.assertEqual(list(self.packages.glob('*.hspack')),[])
    def test_native_catalog_tracks_all_signed_packages_and_isolated_session(self):
        self.package();self.package(OTHER);self.package(ADDON,'plugin');p=self.prepare()
        runtime=Path(p['runtime']);catalog=json.loads((runtime/'framework-catalog.json').read_text())
        self.assertEqual(catalog['currentCampaign'],CAMPAIGN)
        self.assertTrue({CAMPAIGN,OTHER,ADDON}.issubset({m['id']for m in catalog['packages']}))
        header=json.loads((runtime/'Framework/Native Catalog'/f'{ADDON}.json').read_text())
        self.assertEqual(header['ID'],ADDON);self.assertEqual(header['Entities'],[]);self.assertIsNone(header['System'])
        first=json.loads((runtime/'framework-session.json').read_text())
        self.prepare();second=json.loads((runtime/'framework-session.json').read_text())
        self.assertNotEqual(first['nonce'],second['nonce'])
    def test_native_switch_relaunches_only_after_child_releases_profile_lock(self):
        source=self.area/'SwitchGame.cs'
        source.write_text('''using System;using System.IO;using System.Collections.Generic;using System.Web.Script.Serialization;
public class SwitchGame {public static void Main(){var root=AppDomain.CurrentDomain.BaseDirectory;var json=new JavaScriptSerializer();
var catalog=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(root,"framework-catalog.json")));
var session=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(root,"framework-session.json")));
var config=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(root,"framework-runtime.json")));
File.WriteAllText(Path.Combine((string)config["profile"],"visited.txt"),(string)catalog["currentCampaign"]);
if((string)catalog["currentCampaign"]=="11111111-1111-4111-8111-111111111111")File.WriteAllText(Path.Combine(root,"framework-switch-request.json"),
json.Serialize(new{nonce=(string)session["nonce"],sourceCampaign=(string)session["sourceCampaign"],campaign="22222222-2222-4222-8222-222222222222",mods=new string[0]}));}}''')
        self.build.compile_cs(self.game/'Crystal Project.exe',[source])
        self.before={p.name:sha(p.read_bytes())for p in self.game.iterdir()}
        self.package();self.package(OTHER)
        result=self.run_launcher('--campaign',CAMPAIGN)
        self.assertEqual(result['campaignId'],OTHER)
        for id in [CAMPAIGN,OTHER]:self.assertEqual((self.root/'Profiles'/id/'visited.txt').read_text(),id)
    def test_invalid_headless_option_never_opens_an_error_dialog(self):
        result=subprocess.run([str(EXE),'--headless','--unknown-test-option'],capture_output=True,text=True,timeout=8)
        self.assertNotEqual(result.returncode,0);self.assertIn('Unknown',result.stderr)

if __name__=='__main__':unittest.main()
