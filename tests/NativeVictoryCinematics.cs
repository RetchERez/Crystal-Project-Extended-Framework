using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Collections.Generic;
using System.Runtime.Remoting.Proxies;
using System.Runtime.Remoting.Messaging;
partial class NativeSeamlessWorld {
 static void CheckVictoryCinematics(object authored){
  string victoryCwd=Environment.CurrentDirectory;Environment.CurrentDirectory=Path.GetDirectoryName(game.Location);
  var helper=Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(game.Location),"HollowStar.Victory.dll")).GetType("HollowStar.VictoryRuntime",true);
  object H(string n,params object[] args){return helper.GetMethod(n,BindingFlags.Public|BindingFlags.Static).Invoke(null,args);}
  var party=F(T("SangServices"),"Party").GetValue(null);var vars=R(party,"EntityVariables");void Flag(string k,bool v){Call(vars.GetType(),vars,"SetGlobalFlag",k,v);}void Region(int r){Call(vars.GetType(),vars,"SetGlobalNumber","HS_VictoryCinematicRegion",r);}
  S("Gfx.Fonts","_digitWidth",new int[8]);
  foreach(var f in T("Gfx.Fonts").GetFields(All).Where(f=>f.IsStatic&&f.FieldType==T("Common.MutableString")))f.SetValue(null,New(f.FieldType,256));
  var fontField=F(T("Gfx.Fonts"),"_font");var fontType=fontField.FieldType.GetElementType();var ctor=fontType.GetConstructors(All&~BindingFlags.Static).Single();var pars=ctor.GetParameters();
  System.Collections.IList Glyph(int n){var list=(System.Collections.IList)New(pars[n].ParameterType);list.Add(Activator.CreateInstance(pars[n].ParameterType.GetGenericArguments()[0]));return list;}
  var font=ctor.Invoke(new object[]{null,Glyph(1),Glyph(2),new List<char>{'?'},16,0f,Glyph(6),'?'});var fonts=Array.CreateInstance(fontType,8);for(int i=0;i<8;i++)fonts.SetValue(font,i);fontField.SetValue(null,fonts);
  foreach(var name in new[]{"_ttfFont","_scale"}){var f=F(T("Gfx.Fonts"),name);f.SetValue(null,Array.CreateInstance(f.FieldType.GetElementType(),8));}
  S("SangServices","UserData",Blank(T("PartyData.UserData")));
  Call(T("Common.StringInterpreter"),null,"Initialize");Call(T("Common.ListHelper"),null,"Initialize");Call(T("Input.InputDeviceKeyboard"),null,"Initialize");Call(T("Input.InputDeviceXInput"),null,"Initialize");Call(T("Map.CMap"),null,"Initialize");Call(T("Audio.CAudio"),null,"Initialize");Call(T("PartyData.CQuest"),null,"Initialize");Call(T("SangData.CVocab"),null,"Initialize");
  var tracks=(Array)F(T("Audio.CAudio"),"TRACKS").GetValue(null);var track=tracks.GetValue(207);W(track,"IsValid",true);tracks.SetValue(track,207);
  var dummy=F(T("Window.WindowHelper"),"_dummyMembers");dummy.SetValue(null,New(dummy.FieldType));
  foreach(var f in T("Window.WindowHelper").GetFields(All).Where(f=>f.IsStatic)){if(f.FieldType==T("Common.MutableString"))f.SetValue(null,New(f.FieldType,256));if(f.FieldType==T("Common.MultilineString"))f.SetValue(null,New(f.FieldType,256,10,42,12));}
  S("SangServices","Randomizer",New(T("PartyData.Randomizer")));Call(T("PartyData.Randomizer"),null,"Initialize");
  var mapping=New(T("PartyData.RandomizerMapping"));W(mapping,"Music",Enumerable.Range(0,208).ToArray());W(party,"RandomizerMapping",mapping);S("SangServices","FieldState",New(T("Field.FieldState")));
  var audio=new List<string>();S("Audio.AudioManager","_musicManager",new VictoryAudioRecorder(T("Audio.IMusicManager"),"music",audio).GetTransparentProxy());S("Audio.AudioManager","_ambienceManager",new VictoryAudioRecorder(T("Audio.IAmbienceManager"),"ambience",audio).GetTransparentProxy());
  object Input(bool skip){var input=New(T("Input.InputState"));var buttons=(bool[])R(input,"Input");buttons[5]=skip;return input;}
  void At(object win,int frame){var current=helper.GetField("current",All).GetValue(null);W(current,"Began",Stopwatch.GetTimestamp()-(long)((frame/60.0+.001)*Stopwatch.Frequency));Call(win.GetType(),win,"Update");}
  object scene=null;
  object Movie(int region){
   Flag("HS_CutscenePlaying",true);Flag("HS_VictoryCinematicPlaying",true);Region(region);Flag("HS_NanWelcomePlaying",false);
   var win=New(T("Window.Narration.WindowNarration"));
   scene=Blank(T("Scene.SceneNarration"));var wm=New(F(T("Scene.SceneNarration"),"WindowManager").FieldType);W(scene,"WindowManager",wm);var dict=R(wm,"_windowDictionary");Call(dict.GetType(),dict,"Add","WindowNarration",win);Call(dict.GetType(),dict,"Add","WindowHelp",New(T("Window.Shared.WindowHelp")));
   // Production uses native scene0, avoiding the native nonzero Steam restart route.
   Call(scene.GetType(),scene,"SetNarration",Enum.ToObject(F(T("Scene.SceneNarration"),"_narrationID").FieldType,0));audio.Clear();Call(scene.GetType(),scene,"Setup");
   Check((bool)H("IsActive",win)&&!(bool)R(win,"HSCutsceneActive"),"Victory was hijacked by prologue or failed setup");Check(N(win,"State")==5&&(float)R(win,"_visibility")==1f,"Victory window invisible or blocked");Check(audio.Count(x=>x=="music:Play:207")==1&&!audio.Any(x=>x.StartsWith("ambience:Play:",StringComparison.Ordinal)),"Victory soundtrack overlap or wrong cue: "+string.Join(",",audio)+"; "+helper.GetField("LastError").GetValue(null));Check(R(scene,"_narrationMusic")==null,"Stock scene music remained queued");return win;
  }
  int cases=0;
  for(int region=0;region<8;region++){
   foreach(int frame in new[]{30,180,360,650}){
    var win=Movie(region);At(win,frame);Call(win.GetType(),win,"UpdateInput",Input(true));Check(!(bool)Call(win.GetType(),win,"GetIsComplete"),"Held Skip skipped without release");Call(win.GetType(),win,"UpdateInput",Input(false));Call(win.GetType(),win,"UpdateInput",Input(true));Check((bool)Call(win.GetType(),win,"GetIsComplete")&&N(win,"State")==3,"Skip did not release native window");H("Close",scene);Check(!(bool)Call(vars.GetType(),vars,"GetGlobalFlag","HS_CutscenePlaying")&&!(bool)Call(vars.GetType(),vars,"GetGlobalFlag","HS_VictoryCinematicPlaying"),"Skip leaked cinematic mode");cases++;
   }
   var natural=Movie(region);At(natural,360);string caption=(string)H("CaptionAt",300+region,360);Check(caption.Contains("remembers.")&&caption.Length>60,"Unique memory caption missing");At(natural,720);Check((bool)Call(natural.GetType(),natural,"GetIsComplete"),"Natural scene never completes");H("Close",scene);cases++;
  }
  // Remove only fixture content, then exercise the actual SetNarration and Setup hooks.
  var configField=helper.GetField("config",All);var goodConfig=configField.GetValue(null);configField.SetValue(null,null);var configPath=Path.Combine(Path.GetDirectoryName(helper.Assembly.Location),"Content/HollowStar/Victory/scenes.json");var configText=File.ReadAllText(configPath);
  try{File.Delete(configPath);Flag("HS_VictoryCinematicPlaying",true);Region(0);Flag("HS_CutscenePlaying",true);var missing=New(T("Window.Narration.WindowNarration"));Call(missing.GetType(),missing,"SetNarration",Enum.ToObject(F(T("Scene.SceneNarration"),"_narrationID").FieldType,0));Call(missing.GetType(),missing,"Setup");Check((bool)Call(missing.GetType(),missing,"GetIsComplete")&&N(missing,"State")==3&&!((bool)H("IsForWindow",missing)),"Missing config trapped narration");Check(!(bool)Call(vars.GetType(),vars,"GetGlobalFlag","HS_CutscenePlaying"),"Missing config leaked music mode");Check((int)helper.GetField("ErrorCount").GetValue(null)==1,"Expected missing-config diagnostic absent");}
  finally{File.WriteAllText(configPath,configText);configField.SetValue(null,goodConfig);helper.GetField("ErrorCount").SetValue(null,0);helper.GetField("LastError").SetValue(null,"");}
  Flag("HS_VictoryCinematicPlaying",false);Flag("HS_CutscenePlaying",true);var ordinary=New(T("Window.Narration.WindowNarration"));Check((int)H("ResolveNarration",ordinary,0)==0,"Victory resolver hijacked prologue");Call(ordinary.GetType(),ordinary,"SetNarration",Enum.ToObject(F(T("Scene.SceneNarration"),"_narrationID").FieldType,0));Check((bool)R(ordinary,"HSCutsceneActive")&&!(bool)H("IsForWindow",ordinary),"Ordinary prologue setup altered");Flag("HS_CutscenePlaying",false);
  Check((int)helper.GetField("ErrorCount").GetValue(null)==0,"Victory helper fault: "+helper.GetField("LastError").GetValue(null));
  Environment.CurrentDirectory=victoryCwd;
  Console.WriteLine("PASS40native victory playback/skip cases:8regions x4skip phases+natural completion; held-key rejection, real scene0 Setup, one quiet cue, unique subtitles, completion state, mode cleanup and prologue negative control; no game window/save writing.");
 }
}
public sealed class VictoryAudioRecorder:RealProxy {
 readonly string channel;readonly List<string> calls;public VictoryAudioRecorder(Type t,string c,List<string> list):base(t){channel=c;calls=list;}
 public override IMessage Invoke(IMessage message){var call=(IMethodCallMessage)message;var method=(MethodInfo)call.MethodBase;if(method.Name=="Play"||method.Name=="Stop")calls.Add(channel+":"+method.Name+":"+(method.Name=="Play"?Convert.ToInt32(call.Args[0]).ToString():Convert.ToString(call.Args[0],System.Globalization.CultureInfo.InvariantCulture)));object value=method.ReturnType==typeof(void)?null:method.ReturnType.IsValueType?Activator.CreateInstance(method.ReturnType):null;return new ReturnMessage(value,null,0,call.LogicalCallContext,call);}
}
