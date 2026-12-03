using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace HollowStar {
public static partial class VictoryRuntime {
 public static void FitVardrekBattleTexture(object battler,object monster){
  if(battler==null||monster==null||Convert.ToString(R(monster,"Name"))!="Vardrek"||Convert.ToString(R(monster,"TexturePath"))!="Monster/HS_Vardrek")return;
  var scale=(Microsoft.Xna.Framework.Vector2)R(battler,"_textureScale");
  W(battler,"_textureScale",scale*.55f);
 }
 public static bool EndingCreditsActive,EndingCheckpointSaved,EndingCheckpointReloadVerified,EndingReturnedToTitle;
 public static string EndingCheckpointPath="",EndingCreditsError="";
 static bool endingCreditsPending;static int endingQuietFrames;static object endingCreditsScene;static long closingBegan;
 const string ClosingThanks="Special thanks to You!";
 static bool VictoryFlag(string key){return (bool)Call(R(S("SangServices","Party"),"EntityVariables"),"GetGlobalFlag",key);}
 public static bool IsSafeEndingSavePath(string profile,string saveDirectory,bool ownCampaign){
  if(!ownCampaign||String.IsNullOrWhiteSpace(profile)||!Path.IsPathRooted(profile)||String.IsNullOrWhiteSpace(saveDirectory))return false;
  return String.Equals(Path.GetFullPath(Path.Combine(profile,"Save")).TrimEnd('\\','/'),Path.GetFullPath(saveDirectory).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase);
 }
 public static void ArmEndingCredits(int id){
  try{if(id==308&&Mode()&&VictoryFlag("THS_UNREMEMBERED_DEFEATED")){endingCreditsPending=true;endingQuietFrames=0;EndingCheckpointSaved=false;EndingCheckpointReloadVerified=false;EndingReturnedToTitle=false;EndingCreditsError="";}}
  catch(Exception e){EndingCreditsError=e.ToString();}
 }
 public static bool SaveEndingCheckpoint(){
  try{
   string root=Path.GetDirectoryName(typeof(VictoryRuntime).Assembly.Location);
   string profile=File.ReadAllText(Path.Combine(root,"profile.txt")).Trim();
   var config=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(root,"framework-runtime.json")));
   bool own=false;foreach(var item in (System.Collections.IEnumerable)config["mods"]){var row=(Dictionary<string,object>)item;if(Convert.ToString(row["id"])=="c9ae41e4-b58e-4979-a186-5e6bf667e4ac")own=true;}
   string configured=Convert.ToString(config["profile"]);
   var save=T("PartyData.SaveDataManager");string directory=(string)F(save,"_saveDir").GetValue(null);
   if(!String.Equals(Path.GetFullPath(profile),Path.GetFullPath(configured),StringComparison.OrdinalIgnoreCase)||!IsSafeEndingSavePath(profile,directory,own)||!Mode()||!VictoryFlag("THS_UNREMEMBERED_DEFEATED"))throw new Exception("Ending checkpoint refused outside the active Hollow Star profile");
   var party=S("SangServices","Party");object activeSlot=R(party,"ActiveSaveSlot");
   Call(party,"RefreshPlayTimeTimestamp");
   bool saved=(bool)Invoke(save,null,"Save",null,party);
   string path=Path.Combine(directory,"autosave.sav");
   if(!saved||!File.Exists(path)||new FileInfo(path).Length<32||!Object.Equals(activeSlot,R(party,"ActiveSaveSlot")))throw new Exception("Native ending autosave did not complete");
   if(!VerifyEndingCheckpointFromDisk(path))throw new Exception("Ending checkpoint reread did not retain final victory");
   EndingCheckpointPath=path;EndingCheckpointSaved=true;EndingCheckpointReloadVerified=true;return true;
  }catch(Exception e){EndingCreditsError=e.ToString();return false;}
 }
 public static bool VerifyEndingCheckpointFromDisk(string path){
  using(var stream=File.OpenRead(path)){
   var raw=new BinaryReader(stream);int version=raw.ReadByte();raw.ReadBoolean();raw.ReadBoolean();
   using(var decoder=(Stream)Activator.CreateInstance(T("Utility.DecoderStream"),stream))
   using(var reader=new BinaryReader(decoder)){
    var header=Activator.CreateInstance(T("PartyData.SaveDataHeader"));Call(header,"Load",reader,version);
    var serializer=F(T("PartyData.SaveDataManager"),"_jsonSerializer").GetValue(null);var json=serializer.GetType().Assembly;
    using(var bson=(IDisposable)Activator.CreateInstance(json.GetType("Newtonsoft.Json.Bson.BsonReader",true),reader)){
     bson.GetType().GetProperty("SupportMultipleContent").SetValue(bson,true,null);
     var root=serializer.GetType().GetMethod("Deserialize",new[]{json.GetType("Newtonsoft.Json.JsonReader",true),typeof(Type)}).Invoke(serializer,new object[]{bson,typeof(object)});
     var token=root.GetType().GetMethod("get_Item",new[]{typeof(string)}).Invoke(root,new object[]{"EntityVariables"});
     if(token==null)return false;
     var variables=token.GetType().GetMethod("ToObject",new[]{typeof(Type)}).Invoke(token,new object[]{R(S("SangServices","Party"),"EntityVariables").GetType()});
     return (bool)Call(variables,"GetGlobalFlag","THS_UNREMEMBERED_DEFEATED");
    }
   }
  }
 }
 public static void AfterEndingFieldUpdate(object scene){
  if(!endingCreditsPending)return;
  try{
   if(Convert.ToString(R(scene,"State"))!="Active"||VictoryFlag("HS_CutscenePlaying")||VictoryFlag("HS_EndingCinematicPlaying")){endingQuietFrames=0;return;}
   var vf=Call(scene,"GetVoxelField");var processor=R(vf,"_entityActionProcessor");
   if((bool)processor.GetType().GetProperty("IsBusy",B).GetValue(processor,null)||(bool)S("SangServices","AutoSaveManager").GetType().GetProperty("IsBusy",B).GetValue(S("SangServices","AutoSaveManager"),null)){endingQuietFrames=0;return;}
   if(++endingQuietFrames<3)return;
   endingCreditsPending=false;
   if(!SaveEndingCheckpoint())return;
   var manager=S("SangServices","SceneManager");var credits=Call(manager,"GetScene","SceneCredits");
   Call(credits,"SetCredits");endingCreditsScene=credits;EndingCreditsActive=true;closingBegan=0;
   Call(scene,"Transition",credits);
  }catch(Exception e){endingCreditsPending=false;EndingCreditsActive=false;EndingCreditsError=e.ToString();}
 }
 public static void AfterCampaignCreditsSetup(object scene){
  if(!EndingCreditsActive||!Object.ReferenceEquals(scene,endingCreditsScene))return;
  try{Call(R(scene,"_windowCredits"),"Setup",true);}catch(Exception e){EndingCreditsError=e.ToString();EndingCreditsActive=false;}
 }
 public static string CampaignClosingMessage(string original){return EndingCreditsActive?ClosingThanks:original;}
 public static bool IgnoreCampaignClosingInput(object window){return EndingCreditsActive;}
 public static void UpdateCampaignClosing(object window){
  if(!EndingCreditsActive||Convert.ToInt32(R(window,"State"))!=5)return;
  if(closingBegan==0){closingBegan=Stopwatch.GetTimestamp();return;}
  if((Stopwatch.GetTimestamp()-closingBegan)/(double)Stopwatch.Frequency>=5.0)TryCloseCampaignCredits(endingCreditsScene);
 }
 public static bool TryCloseCampaignCredits(object scene){
  if(!EndingCreditsActive||!Object.ReferenceEquals(scene,endingCreditsScene))return false;
  try{
   if(!EndingCheckpointSaved)throw new Exception("Ending title transition requires a completed checkpoint");
   var title=Call(S("SangServices","SceneManager"),"GetScene","SceneTitle");
   W(R(scene,"_windowHelp"),"State",Enum.ToObject(F(R(scene,"_windowHelp").GetType(),"State").FieldType,1));
   Invoke(T("Audio.AudioManager"),null,"StopTrack",1.5);
   Call(scene,"Transition",title);EndingReturnedToTitle=true;EndingCreditsActive=false;endingCreditsScene=null;return true;
  }catch(Exception e){EndingCreditsError=e.ToString();EndingCreditsActive=false;return false;}
 }
 public static string AppendCampaignCredits(string original){
  try {
   string root=Path.GetDirectoryName(typeof(VictoryRuntime).Assembly.Location);
   string path=Path.Combine(root,"Content","HollowStar","CREDITS.txt");
   if(!File.Exists(path))return original;
   string text=File.ReadAllText(path,Encoding.UTF8).Trim();
   if(text.Length==0||text[0]!='*'||(original??"").Contains(text))return original;
   return (original??"")+"\n\n"+text;
  }catch{return original;}
 }
}
}
