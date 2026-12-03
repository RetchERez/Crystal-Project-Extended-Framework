using System;using System.IO;using System.Linq;using System.Reflection;using System.Diagnostics;
partial class NativeSeamlessWorld {
 static void CheckCanonicalMovies(){
  string cwd=Environment.CurrentDirectory;Environment.CurrentDirectory=Path.GetDirectoryName(game.Location);
  var helper=Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(game.Location),"HollowStar.Victory.dll")).GetType("HollowStar.VictoryRuntime",true);
  object H(string name,params object[] args){return helper.GetMethod(name,All).Invoke(null,args);}
  var party=F(T("SangServices"),"Party").GetValue(null);var vars=R(party,"EntityVariables");
  void Flag(string key,bool v){Call(vars.GetType(),vars,"SetGlobalFlag",key,v);}
  W(R(party,"RandomizerMapping"),"Music",Enumerable.Range(0,209).ToArray());
  var tracks=(Array)F(T("Audio.CAudio"),"TRACKS").GetValue(null);var metadata=tracks.GetValue(208);W(metadata,"IsValid",true);tracks.SetValue(metadata,208);
  object scene=null;
  object Movie(){
   Flag("THS_UNREMEMBERED_DEFEATED",true);Flag("HS_EndingCinematicPlaying",true);Flag("HS_CutscenePlaying",true);Flag("HS_VictoryCinematicPlaying",true);Flag("HS_NanWelcomePlaying",false);
   var win=New(T("Window.Narration.WindowNarration"));
   Check((int)H("ResolveNarration",win,0)==308,"Ending must outrank stale regional movie flag");
   scene=Blank(T("Scene.SceneNarration"));var wm=New(F(T("Scene.SceneNarration"),"WindowManager").FieldType);W(scene,"WindowManager",wm);var dict=R(wm,"_windowDictionary");Call(dict.GetType(),dict,"Add","WindowNarration",win);Call(dict.GetType(),dict,"Add","WindowHelp",New(T("Window.Shared.WindowHelp")));
   Call(scene.GetType(),scene,"SetNarration",Enum.ToObject(F(T("Scene.SceneNarration"),"_narrationID").FieldType,0));Call(scene.GetType(),scene,"Setup");
   Check((bool)H("IsActive",win)&&!(bool)R(win,"HSCutsceneActive"),"Ending hijacked by intro");return win;
  }
  void At(object win,int f){var playback=helper.GetField("current",All).GetValue(null);W(playback,"Began",Stopwatch.GetTimestamp()-(long)((f/60.0+.001)*Stopwatch.Frequency));Call(win.GetType(),win,"Update");}
  object Input(bool pressed){var input=New(T("Input.InputState"));((bool[])R(input,"Input"))[5]=pressed;return input;}
  foreach(int f in new[]{30,600,1400,2200,3100,3750}){
   var win=Movie();At(win,f);Call(win.GetType(),win,"UpdateInput",Input(true));Check(!(bool)Call(win.GetType(),win,"GetIsComplete"),"Held input skipped ending");Call(win.GetType(),win,"UpdateInput",Input(false));Call(win.GetType(),win,"UpdateInput",Input(true));Check((bool)Call(win.GetType(),win,"GetIsComplete"),"Ending skip failed");H("Close",scene);
   Check(!(bool)Call(vars.GetType(),vars,"GetGlobalFlag","HS_EndingCinematicPlaying")&&!(bool)Call(vars.GetType(),vars,"GetGlobalFlag","HS_CutscenePlaying"),"Ending flags leaked after skip");
   Check((bool)Call(vars.GetType(),vars,"GetGlobalFlag","THS_UNREMEMBERED_DEFEATED"),"Skip removed final victory");
  }
  var natural=Movie();At(natural,721);Check(!(bool)Call(natural.GetType(),natural,"GetIsComplete"),"Ending inherited12second cap");At(natural,3899);Check(!(bool)Call(natural.GetType(),natural,"GetIsComplete"),"Ending cut final cadence short");At(natural,3900);Check((bool)Call(natural.GetType(),natural,"GetIsComplete"),"Ending failed65second completion");H("Close",scene);
  Check(!(bool)Call(vars.GetType(),vars,"GetGlobalFlag","HS_EndingCinematicPlaying"),"Natural ending leaked mode");
  Check((int)helper.GetField("ErrorCount").GetValue(null)==0,"Ending runtime fault: "+helper.GetField("LastError").GetValue(null));
  Environment.CurrentDirectory=cwd;Console.WriteLine("PASS7canonical ending cases: all6panel skip phases, heldinput rejection,65s completion/cadence, finalvictory preserved, allmode cleanup, scene0 priority over stale regionalflag.");
 }
}
