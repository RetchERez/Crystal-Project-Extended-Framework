"""Render the real setup window offscreen and exercise its fake-platform actions."""
from pathlib import Path
import importlib.util
import subprocess
import tempfile
import unittest
from framework.tests.test_steam_setup_process import HARNESS
from framework.test_support import cleanup_scratch

ROOT = Path(__file__).resolve().parents[2]
UI_PROBE = r'''
static class WindowProbe {
 [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]static extern System.IntPtr CreateDesktop(string n,System.IntPtr d,System.IntPtr m,int f,uint a,System.IntPtr s);
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]struct Startup {public int cb;public string reserved,desktop,title;public int x,y,w,h,xc,yc,fill,flags;public short show,bytes;public System.IntPtr extra,input,output,error;}
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct ProcessInfo {public System.IntPtr process,thread;public int pid,tid;}
 [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]static extern bool CreateProcess(string exe,System.Text.StringBuilder cmd,System.IntPtr pa,System.IntPtr ta,bool inherit,uint flags,System.IntPtr env,string cwd,ref Startup startup,out ProcessInfo process);
 [System.Runtime.InteropServices.DllImport("kernel32.dll")]static extern uint WaitForSingleObject(System.IntPtr h,uint timeout);
 [System.Runtime.InteropServices.DllImport("kernel32.dll")]static extern bool GetExitCodeProcess(System.IntPtr h,out uint code);
 [System.Runtime.InteropServices.DllImport("kernel32.dll")]static extern bool CloseHandle(System.IntPtr h);
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool CloseDesktop(System.IntPtr h);
 static void Check(bool b,string text){if(!b)throw new System.Exception(text);}
 [System.STAThread]static void Main(string[] args){
  if(args.Length==2&&args[0]=="--child") {try{Child(args[1]);}catch(System.Exception e){System.IO.File.WriteAllText(System.IO.Path.Combine(args[1],"ui-error.txt"),e.ToString());System.Environment.ExitCode=1;}return;}
  string name="FrameworkSetupTest_"+System.Guid.NewGuid().ToString("N");var desktop=CreateDesktop(name,System.IntPtr.Zero,System.IntPtr.Zero,0,0x01ff,System.IntPtr.Zero);Check(desktop!=System.IntPtr.Zero,"Private test desktop unavailable");
  var si=new Startup{cb=System.Runtime.InteropServices.Marshal.SizeOf(typeof(Startup)),desktop="WinSta0\\"+name};ProcessInfo pi;string exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
  Check(CreateProcess(exe,new System.Text.StringBuilder("\""+exe+"\" --child \""+args[0]+"\""),System.IntPtr.Zero,System.IntPtr.Zero,false,0x08000000,System.IntPtr.Zero,System.IO.Path.GetDirectoryName(exe),ref si,out pi),"Private UI child could not start");
  CloseHandle(pi.thread);try {if(WaitForSingleObject(pi.process,25000)!=0){System.Diagnostics.Process.GetProcessById(pi.pid).Kill();throw new System.Exception("Private UI test timed out");}uint code;Check(GetExitCodeProcess(pi.process,out code)&&code==0,"Private UI test failed: "+(System.IO.File.Exists(System.IO.Path.Combine(args[0],"ui-error.txt"))?System.IO.File.ReadAllText(System.IO.Path.Combine(args[0],"ui-error.txt")):"no result"));}finally{CloseHandle(pi.process);CloseDesktop(desktop);}
  Console.WriteLine("PASS hidden setup form, direct launch routing, actions and six layouts");
 }
 static void Child(string output){
  System.Windows.Forms.Application.EnableVisualStyles();System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
  using(var host=new System.Windows.Forms.Form{Width=100,Height=100,ShowInTaskbar=false}) {
   host.Shown+=async(sender,eventArgs)=>{try{await CheckWindows(output);}catch(System.Exception e){System.IO.File.WriteAllText(System.IO.Path.Combine(output,"ui-error.txt"),e.ToString());System.Environment.ExitCode=1;}finally{host.Close();}};
   System.Windows.Forms.Application.Run(host);
  }
 }
 static async System.Threading.Tasks.Task CheckWindows(string output){
  var options=new System.Collections.Generic.Dictionary<string,string>();
  Check(SteamSetupWindow.ShouldShow(options,0),"Fresh launcher must offer setup");options["--campaign"]="test";Check(!SteamSetupWindow.ShouldShow(options,2),"Campaign shortcut must launch directly");options.Clear();options["--steam"]="true";Check(!SteamSetupWindow.ShouldShow(options,1),"Steam Play must launch directly");options.Clear();options["--setup"]="true";Check(SteamSetupWindow.ShouldShow(options,1),"Setup flag must open setup");options["--headless"]="true";Check(!SteamSetupWindow.ShouldShow(options,2),"Headless must never open setup");
  foreach(string mode in new[]{"ready","enabled","custom"}) {
   var p=new FakePlatform{Already=mode=="enabled",Custom=mode=="custom"};
   using(var form=new SteamSetupWindow(System.IO.Path.GetFullPath("fixture-framework"),p)) {
    form.Show();await System.Threading.Tasks.Task.Delay(40);
    var enable=(System.Windows.Forms.Button)form.Controls.Find("enableSteam",true)[0];var restore=(System.Windows.Forms.Button)form.Controls.Find("restoreVanilla",true)[0];var play=(System.Windows.Forms.Button)form.Controls.Find("playFramework",true)[0];
    Check(play.Enabled,"Direct Play must remain available");Check(enable.Enabled==(mode=="ready"),"Enable state incorrect: "+mode);Check(restore.Enabled==(mode=="enabled"),"Restore state incorrect");
    foreach(System.Drawing.Size size in new[]{new System.Drawing.Size(620,420),new System.Drawing.Size(530,300)}) {
     form.ClientSize=size;form.PerformLayout();await System.Threading.Tasks.Task.Delay(40);form.Refresh();
     using(var b=new System.Drawing.Bitmap(form.Width,form.Height)) {
      form.DrawToBitmap(b,new System.Drawing.Rectangle(0,0,b.Width,b.Height));int dark=0;
      for(int y=40;y<b.Height-10;y++)for(int x=20;x<b.Width-20;x++){var c=b.GetPixel(x,y);if(c.R<120&&c.G<120&&c.B<120)dark++;}
      Check(dark>1500,"Form content was not rendered");b.Save(System.IO.Path.Combine(output,mode+"-"+size.Width+".png"));
     }
    }
    if(mode=="ready") {
     p.Game=true;
     typeof(System.Windows.Forms.Button).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(enable,new object[]{System.EventArgs.Empty});
     var blocked=System.Diagnostics.Stopwatch.StartNew();while(blocked.ElapsedMilliseconds<5000&&!enable.Enabled)await System.Threading.Tasks.Task.Delay(10);
     Check(enable.Enabled&&p.Starts==0,"Close-games error must allow retry without restarting Steam");p.Game=false;
     typeof(System.Windows.Forms.Button).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(enable,new object[]{System.EventArgs.Empty});
     var timer=System.Diagnostics.Stopwatch.StartNew();while(timer.ElapsedMilliseconds<5000&&(!p.Already||!restore.Enabled))await System.Threading.Tasks.Task.Delay(10);
     Check(p.Already&&p.Starts==1,"Enable button did not perform setup");Check(!enable.Enabled&&restore.Enabled,"UI did not update after enabling");
    }
    if(mode=="enabled") {
     typeof(System.Windows.Forms.Button).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(restore,new object[]{System.EventArgs.Empty});
     var timer=System.Diagnostics.Stopwatch.StartNew();while(timer.ElapsedMilliseconds<5000&&(p.Already||!enable.Enabled))await System.Threading.Tasks.Task.Delay(10);
     Check(!p.Already&&p.Starts==1,"Restore button did not restore vanilla");
    }
    form.Close();
   }
  }
 }

}'''


class SetupWindowTests(unittest.TestCase):
    def test_hidden_layout_and_real_button_handlers(self):
        spec = importlib.util.spec_from_file_location("setup_ui_build", ROOT / "framework/build_runtime.py")
        build = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(build)
        temporary = tempfile.TemporaryDirectory(prefix="steam-setup-ui-")
        self.addCleanup(cleanup_scratch, temporary)
        area = Path(temporary.name)
        source = area / "WindowProbe.cs"
        source.write_text(HARNESS.replace("static void Main(string[] args)", "static void Unused(string[] args)") + UI_PROBE)
        exe = build.compile_cs(area / "WindowProbe.exe", [source, ROOT / "framework/SteamSetupProcess.cs", ROOT / "framework/SteamSetupWindow.cs"],
                               [build.REF / "System.Windows.Forms.dll", build.REF / "System.Drawing.dll"])
        output = ROOT / "work/one_click_setup_20261202/UI"
        output.mkdir(parents=True, exist_ok=True)
        r = subprocess.run([str(exe), str(output)], capture_output=True, text=True, timeout=30)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertIn("PASS hidden setup form", r.stdout)
        self.assertEqual(len(list(output.glob("*.png"))), 6)
