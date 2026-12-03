"""Exercise setup process ordering without touching a running Steam client."""
from pathlib import Path
import importlib.util
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
HARNESS = r'''
using System;
using System.Collections.Generic;
using System.IO;
using ExtendedFramework.Launcher;
namespace ExtendedFramework.Launcher {
 public sealed class SteamSetupTarget {
  public readonly string SteamDirectory,AccountId,ConfigPath;
  public SteamSetupTarget(string root,string account){SteamDirectory=root;AccountId=account;ConfigPath=Path.Combine(root,"userdata",account,"config","localconfig.vdf");}
 }
 public sealed class SteamSetupStatus {public bool Enabled,CanEnable,CanRestore;public string Message,LaunchOption;}
 public static class SteamSetup {
  public static bool QueryRunning,QueryFailure;public static int ProcessChecks;
  public static bool IsSteamRunning(SteamSetupTarget t){ProcessChecks++;if(QueryFailure)throw new IOException("Unverifiable process");return QueryRunning;}
  public static SteamSetupTarget Discover(){throw new Exception("No live discovery in this test");}
  public static SteamSetupStatus Inspect(SteamSetupTarget t,string l,string r){throw new Exception("No live inspect in this test");}
  public static SteamSetupStatus Enable(SteamSetupTarget t,string l,string r){throw new Exception("No live writes in this test");}
  public static SteamSetupStatus Restore(SteamSetupTarget t,string l,string r){throw new Exception("No live writes in this test");}
 }
 public static class SteamEnable {public static object Prepare(string root){throw new Exception("No real launcher copy in this test");}}
}
sealed class FakePlatform:ISteamSetupPlatform {
 public List<string> Events=new List<string>();public bool Running=true,Game,Stop=true,Same=true,Already,Custom,WriteFailure,FailureStatus,GameAfterPrepare,GameAfterStop,AccountAfterPrepare,AccountAfterStop,ClearAccountOnStop;public int Starts;
 public SteamSetupTarget Target=new SteamSetupTarget(Path.GetFullPath("fixture-steam"),"123");
 public SteamSetupTarget Discover(){Events.Add("discover");return Target;}
 public SteamSetupStatus Inspect(SteamSetupTarget t){Events.Add("inspect");return new SteamSetupStatus{Enabled=Already,CanEnable=!Custom,CanRestore=Already,Message=Custom?"Custom launch options": "Ready"};}
 public bool AnyGameRunning(){Events.Add("games");return Game;}
 public bool SteamRunning(SteamSetupTarget t){return Running;}
 public void PrepareLauncher(){Events.Add("prepare");if(GameAfterPrepare)Game=true;if(AccountAfterPrepare)Same=false;}
 public void RequestSteamExit(SteamSetupTarget t){Events.Add("stop");if(ClearAccountOnStop)Same=true;}
 public bool WaitForSteamExit(SteamSetupTarget t){Events.Add("wait");if(Stop)Running=false;if(GameAfterStop)Game=true;if(AccountAfterStop)Same=false;return Stop;}
 public bool AccountUnchanged(SteamSetupTarget t){Events.Add("account");return Same;}
 public SteamSetupStatus Apply(SteamSetupTarget t,bool enable){Events.Add(enable?"enable":"restore");if(Running)throw new Exception("Write while Steam is running");if(WriteFailure)throw new IOException("Simulated atomic write failure");if(FailureStatus)return new SteamSetupStatus{Message="Configuration verification failed"};Already=enable;return new SteamSetupStatus{Enabled=enable,CanEnable=true,CanRestore=enable,Message="Done"};}
 public void StartSteam(SteamSetupTarget t){Events.Add("start");Starts++;Running=true;}
}
static class Probe {
 static void Check(bool b,string text){if(!b)throw new Exception(text);}
 static void Main(string[] args){
  var f=new FakePlatform();string mode=args[0];
  if(mode=="game")f.Game=true;if(mode=="custom")f.Custom=true;if(mode=="timeout")f.Stop=false;if(mode=="account")f.AccountAfterStop=true;if(mode=="failure")f.WriteFailure=true;
  if(mode=="already"||mode=="restore")f.Already=true;if(mode=="stopped")f.Running=false;if(mode=="statusfailure")f.FailureStatus=true;if(mode=="late-game")f.GameAfterPrepare=true;if(mode=="post-stop-game")f.GameAfterStop=true;
  if(mode=="late-account"){f.AccountAfterPrepare=true;f.ClearAccountOnStop=true;}
  bool failed=false;SteamSetupStatus result=null;
  try{result=SteamSetupCoordinator.Run(f,mode!="restore",null);}catch(InvalidOperationException){failed=true;}catch(IOException){failed=true;}
  var events=string.Join(",",f.Events);
  if(mode=="normal")Check(result.Enabled&&events=="discover,inspect,games,prepare,games,account,stop,wait,account,games,enable,start","Wrong normal ordering: "+events);
  if(mode=="restore")Check(!result.Enabled&&events=="discover,inspect,games,games,account,stop,wait,account,games,restore,start","Wrong restore ordering: "+events);
  if(mode=="game"||mode=="custom")Check(failed&&!f.Events.Contains("stop")&&!f.Events.Contains("enable"),"Unsafe early side effect");
  if(mode=="timeout")Check(failed&&!f.Events.Contains("enable")&&f.Starts==0,"Timeout changed configuration");
  if(mode=="account")Check(failed&&!f.Events.Contains("enable")&&f.Starts==1,"Account changed or Steam not restored");
  if(mode=="failure"||mode=="statusfailure")Check(failed&&f.Starts==1,"Failed write did not restore Steam");
  if(mode=="already")Check(result.Enabled&&events=="discover,inspect","Idempotent setup restarted Steam");
  if(mode=="stopped")Check(result.Enabled&&!f.Events.Contains("stop")&&f.Starts==1,"Stopped Steam path incorrect");
  if(mode=="late-game")Check(failed&&!f.Events.Contains("stop")&&!f.Events.Contains("enable"),"Game opened during preparation was ignored");
  if(mode=="post-stop-game")Check(failed&&!f.Events.Contains("enable")&&f.Starts==1,"Game opened before write was ignored");
  if(mode=="late-account")Check(failed&&!f.Events.Contains("stop")&&!f.Events.Contains("enable"),"Preparation-time account switch was masked by shutdown");
  if(mode=="shared-query") {
   var system=new SystemSteamSetupPlatform(System.IO.Path.GetFullPath("fixture-framework"));
   SteamSetup.QueryRunning=false;Check(!system.SteamRunning(f.Target)&&SteamSetup.ProcessChecks==1,"Stopped-state query did not use backend guard");
   SteamSetup.QueryRunning=true;Check(system.SteamRunning(f.Target)&&SteamSetup.ProcessChecks==2,"Running-state query did not use backend guard");
   SteamSetup.QueryFailure=true;Check(system.SteamRunning(f.Target)&&SteamSetup.ProcessChecks==3,"Unknown state must not authorize a write");
  }
  Console.WriteLine("PASS "+mode);
 }
}'''


class SetupProcessTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        spec = importlib.util.spec_from_file_location("setup_test_build", ROOT / "framework/build_runtime.py")
        cls.build = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(cls.build)
        cls.temp = tempfile.TemporaryDirectory(prefix="steam-setup-process-")
        area = Path(cls.temp.name)
        source = area / "Probe.cs"
        source.write_text(HARNESS)
        cls.exe = cls.build.compile_cs(area / "Probe.exe", [source, ROOT / "framework/SteamSetupProcess.cs"])

    @classmethod
    def tearDownClass(cls):
        from framework.test_support import cleanup_scratch
        cleanup_scratch(cls.temp)

    def case(self, name):
        r = subprocess.run([str(self.exe), name], capture_output=True, text=True, timeout=15)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertIn("PASS " + name, r.stdout)

    def test_enable_waits_for_steam_then_checks_account_then_writes(self): self.case("normal")
    def test_restore_uses_same_safe_restart_flow(self): self.case("restore")
    def test_running_game_prevents_shutdown_and_writes(self): self.case("game")
    def test_custom_launch_options_prevent_shutdown_and_writes(self): self.case("custom")
    def test_graceful_shutdown_timeout_never_writes_or_kills(self): self.case("timeout")
    def test_account_switch_aborts_write_and_restores_steam(self): self.case("account")
    def test_write_failure_still_restarts_previously_running_steam(self): self.case("failure")
    def test_backend_failure_status_is_not_reported_as_success(self): self.case("statusfailure")
    def test_already_enabled_does_not_restart_steam(self): self.case("already")
    def test_initially_stopped_steam_is_started_after_success(self): self.case("stopped")
    def test_game_started_during_preparation_prevents_shutdown(self): self.case("late-game")
    def test_game_started_after_shutdown_prevents_configuration_write(self): self.case("post-stop-game")
    def test_account_changed_during_preparation_is_checked_before_shutdown(self): self.case("late-account")
    def test_system_platform_shares_backend_guard_and_refuses_unknown_state(self): self.case("shared-query")
