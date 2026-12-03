// By RetchERezzed. Native data/condition/flag persistence proof; no Main/UI/save.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeCompanionStories
{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static int Main(string[] args){try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args)
 {
  if(args.Length!=4)throw new ArgumentException("Usage: NativeCompanionStories GameExe GameDataDirectory ModPath MetricsPath");
  string data=Path.GetFullPath(args[1]),modPath=Path.GetFullPath(args[2]);
  AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo Find(Type t,string n){for(;t!=null;t=t.BaseType){var f=t.GetField(n,All);if(f!=null)return f;}return null;}
  FieldInfo F(Type t,string n)=>Find(t,n)??throw new MissingFieldException(t.FullName,n);
  object R(object o,string n){var f=Find(o.GetType(),n);return f!=null?f.GetValue(o):o.GetType().GetProperty(n,All).GetValue(o,null);}
  void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
  void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
  int N(object o,string n)=>Convert.ToInt32(R(o,n));
  object New(Type t,params object[] v){if(v.Length==0)return Activator.CreateInstance(t,true);var ctor=t.GetConstructor(All&~BindingFlags.Static,null,v.Select(x=>x.GetType()).ToArray(),null);if(ctor==null)throw new MissingMethodException(t.FullName,"constructor");return ctor.Invoke(v);}
  object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
  object Call(Type t,object o,string n,params object[] v)
  {try{return t.GetMethods(All).Where(m=>m.Name==n&&m.GetParameters().Length==v.Length).Single(m=>m.GetParameters().Select((p,i)=>v[i]==null||p.ParameterType.IsByRef||p.ParameterType.IsInstanceOfType(v[i])).All(b=>b)).Invoke(o,v);}catch(TargetInvocationException e){throw new InvalidOperationException(t.FullName+"."+n+": "+e.InnerException,e);}}
  IEnumerable<object> Rows(object o,string n)=>((IEnumerable)R(o,n)).Cast<object>().Where(x=>x!=null);
  void Check(bool b,string m){if(!b)throw new InvalidOperationException(m);}
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  object Parse(string s,Type t)=>json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});
  string Json(object v)=>(string)json.GetMethod("SerializeObject",new[]{typeof(object)}).Invoke(null,new[]{v});
  var authored=Parse(File.ReadAllText(modPath),T("SangData.SangMod"));var header=Parse(File.ReadAllText(modPath),T("SangData.SangModHeader"));
  var sources=Rows(authored,"Entities").ToArray();
  Check(sources.Count(r=>N(r,"ID")>=121000&&N(r,"ID")<121240)==48,"Missing48 actual companion artifacts; fixture requires integrated mod, no synthetic fallback");
  var manager=New(T("SangData.SangDataManager"),Path.Combine(data,"Content","Database")+Path.DirectorySeparatorChar);
  S("SangServices","SangDataManager",manager);S("SangServices","StartupFlags",New(T("Dev.StartupFlags"),false));Call(manager.GetType(),manager,"Load");
  var load=T("Utility.JsonIO").GetMethods(All).Single(m=>m.Name=="LoadJsonFile"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==1);
  var stock=(Array)load.MakeGenericMethod(T("Voxel.BiomeType").MakeArrayType()).Invoke(null,new object[]{Path.Combine(data,"Content","Database","biome")});
  var biomes=(Array)F(T("Voxel.CBiome"),"BIOMES").GetValue(null);Array.Copy(stock,biomes,stock.Length);
  var maps=New(typeof(List<>).MakeGenericType(T("PartyData.ModIDMap")));
  Call(T("PartyData.HMods"),null,"RefreshOrigIDCache",manager,biomes);
  S("SangData.ModManager","_modPaths",new Dictionary<string,string>{{(string)R(authored,"ID"),modPath}});
  Call(manager.GetType(),manager,"ApplyMod",header,maps,false,true,false);Call(T("SangData.DataReferenceUtil"),null,"Validate",manager);Call(T("Voxel.CBiome"),null,"Sanitize");
  var idMap=Call(T("PartyData.HMods"),null,"GetIDMap",maps,(string)R(authored,"ID"));
  var resolved=new Dictionary<string,Dictionary<int,int>>();
  int Resolve(string table,int id)
  {
   if(!resolved.TryGetValue(table,out var map)){map=new Dictionary<int,int>();var list=R(idMap,table);for(int i=0;i<Convert.ToInt32(Call(list.GetType(),list,"get_Count"));i++){var e=Call(list.GetType(),list,"get_Item",i);map.Add(N(e,"OriginalID"),N(e,"NewID"));}resolved.Add(table,map);}
   return map.TryGetValue(id,out var value)?value:id;
  }
  object Record(int id)=>Call(manager.GetType(),manager,"GetModdedEntity",Resolve("Entities",id));
  object Npc(object r)=>R(r,"NpcData");
  IEnumerable<object> Walk(IEnumerable<object> rows){foreach(var a in rows){yield return a;if(N(a,"ActionType")!=3)continue;foreach(var b in Walk(Rows(R(a,"Data"),"ConditionActionsTrue")))yield return b;foreach(var b in Walk(Rows(R(a,"Data"),"ConditionActionsFalse")))yield return b;}}
  var party=Blank(T("PartyData.Party"));var mods=Blank(T("PartyData.ModsCollection"));var headers=(IList)New(F(mods.GetType(),"_mods").FieldType);headers.Add(header);W(mods,"_mods",headers);W(mods,"_idMaps",maps);W(party,"Mods",mods);S("SangServices","Party",party);
  var field=Blank(T("Field.FieldState"));S("SangServices","FieldState",field);S("GameSystem","Random",new Random(1701));Call(T("Common.ListHelper"),null,"Initialize");
  var bank=Array.CreateInstance(T("Battle.BattlerMember"),25);var recruited=new bool[25];recruited[24]=true;
  for(int i=0;i<25;i++){var member=Blank(T("Battle.BattlerMember"));var levels=Blank(T("PartyData.LevelsCollection"));W(levels,"Level",i==0?99:1);W(member,"Levels",levels);W(member,"IsPresent",false);bank.SetValue(member,i);}
  W(party,"HSRosterMembers",bank);W(party,"HSRecruited",recruited);W(party,"HSOriginHeroId",24);W(party,"HSLeaderHeroId",24);
  object variables=null,actor=null;int conditionChecks=0,persistenceChecks=0,originalCalls=0;var rewards=new List<object>();var text=new List<string>();var fights=new List<int>();var chosen=new List<int>();
  object[] original=null,talkCopy=null;bool nextWin=true;int sentinelJob=0;
  void SetFlag(string key,bool value)=>Call(variables.GetType(),variables,"SetGlobalFlag",key,value);
  bool Flag(string key)=>(bool)Call(variables.GetType(),variables,"GetGlobalFlag",key);
  bool Evaluate(object c){conditionChecks++;return(bool)Call(T("Field.ConditionEvaluator"),null,"EvaluateCondition",c,actor);}
  void Reload(){string before=Json(variables);variables=Parse(before,T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",variables);Check(Json(variables)==before,"Native flag collection JSON round trip changed state");persistenceChecks++;}
  void Reset(int level=1){variables=New(T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",variables);W(R(bank.GetValue(24),"Levels"),"Level",level);for(int i=0;i<24;i++){recruited[i]=false;W(R(bank.GetValue(i),"Levels"),"Level",1);}W(R(bank.GetValue(sentinelJob),"Levels"),"Level",99);rewards.Clear();text.Clear();fights.Clear();chosen.Clear();originalCalls=0;nextWin=true;W(field,"PreviousBattleWasVictoryFlag",false);SetFlag("THS_CONCORD_BEGUN",true);}
  void Execute(IEnumerable<object> input,Queue<int> answers)
  {
   var steps=input.ToArray();
   // Talk's original action list is compared byte-for-byte below, then treated
   // as an opaque preserved callback. This test does not replay unrelated quests.
   if(original!=null&&(steps.SequenceEqual(original)||steps.SequenceEqual(talkCopy))){originalCalls++;return;}
   foreach(var a in steps)
   {
    int k=N(a,"ActionType");var d=R(a,"Data");
    if(k==3)Execute(Rows(d,Evaluate(R(d,"Condition"))?"ConditionActionsTrue":"ConditionActionsFalse"),answers);
    else if(k==1)text.Add((string)R(d,"Message"));
    else if(k==6){Check(N(d,"Scope")==2,"Story writes non-global flag");SetFlag((string)R(d,"VariableKey"),(bool)R(d,"Flag"));}
    else if(k==14)
    {
     Check(answers.Count>0,"Unexpected story menu");int answer=answers.Dequeue();var choices=Rows(d,"Choices").Where(c=>Evaluate(R(c,"Condition"))).ToArray();
     Check(choices.Any(c=>N(c,"AnswerVariableValue")==answer),"Unavailable menu answer");
     Call(variables.GetType(),variables,"SetPrivateNumber",(string)R(actor,"Key"),(string)R(d,"AnswerVariableKey"),answer);chosen.Add(answer);
    }
    else if(k==27){fights.Add(N(d,"TroopID"));W(field,"PreviousBattleWasVictoryFlag",nextWin);}
    else if(k==8)rewards.Add(d);
    else Check(k==0||k==2,"Unexpected gameplay/voice/music action "+k);
   }
  }
  void Speak(object row,params int[] answers)
  {
   var npc=Npc(row);actor=Blank(T("Field.Entity.EntityNpc"));W(actor,"Key",R(npc,"Key"));
   var pages=Rows(npc,"Pages").ToArray();Check(pages.Length==1,"Story added cached alternate pages");Check(Evaluate(R(pages[0],"Condition")),"Original page not eligible");
   var pending=new Queue<int>(answers);Execute(Rows(pages[0],"Actions"),pending);Check(pending.Count==0,"Queued answer was not used");
  }
  string State(int job,string suffix)=>"THS_Personal_"+job.ToString("00")+"_"+suffix;
  string[] names={"Brann","Seren","Finn","Lysandra","Maris","Tovan","Selene","Kael","Orren","Cato","Dara","Zahra","Saela","Ilyra","Vesper","Elowen","Eira","Petra","Nyx","Kerris","Ren","Auri","Rill","Mira"};
  string[] regions={"EMBERFALL","GLASSWIND","DUSKWATER","ASTRAVALE","BELLSUNDER","GLASSWIND","GLOAMFEN","THORNWAKE","THORNWAKE","BELLSUNDER","EMBERFALL","SUNCHASM","DUSKWATER","ASTRAVALE","DUSKWATER","GLASSWIND","GLOAMFEN","SUNCHASM","BELLSUNDER","GLOAMFEN","EMBERFALL","ASTRAVALE","SUNCHASM","THORNWAKE"};
  Check(Enum.GetName(T("SangEntity.SangEntityEnums.CollisionType"),0)=="None","Native collision0 is not None");
  var allAnswers=new HashSet<string>();var report=new List<object>();int stateCases=0,lossRetries=0,wrapperChecks=0,rewardCases=0,artifactChecks=0;
  for(int job=0;job<24;job++)
  {
   sentinelJob=(job+1)%24;string jobKey=job.ToString("00"),join="HS_Recruited_"+jobKey,seal="THS_SEAL_"+regions[job],done=State(job,"Done");
   var source=sources.Single(r=>R(r,"NpcData")!=null&&(string)R(Npc(r),"Key")=="HS_GaiaCompanion_"+jobKey);var companion=Record(N(source,"ID"));
   var fieldRecord=Record(121000+job*10);var echo=Record(121001+job*10);Check(fieldRecord!=null&&echo!=null,"Native mod loader omitted story records");
   var outfit=Rows(Npc(companion),"Outfits").First();Check(((string)R(outfit,"Name")).Split('(')[0].Trim()==names[job],"Canonical hero identity changed");
   var top=Rows(Rows(Npc(companion),"Pages").First(),"Actions").ToArray();
   var wrapper=top.Single(a=>N(a,"ActionType")==3&&N(R(R(a,"Data"),"Condition"),"ConditionType")==3&&(string)R(R(R(R(a,"Data"),"Condition"),"Data"),"VariableKey")==join);
   var wd=R(wrapper,"Data");Check(!(bool)R(R(wd,"Condition"),"IsNegation"),"Recruit gate inverted");original=Rows(wd,"ConditionActionsFalse").ToArray();
   var trueSteps=Rows(wd,"ConditionActionsTrue").ToArray();var menu=trueSteps.First(a=>N(a,"ActionType")==14);var md=R(menu,"Data");
   Check((string)R(md,"AnswerVariableKey")=="HS_StoryMenu_"+jobKey&&allAnswers.Add((string)R(md,"AnswerVariableKey")),"Menu shares another hero's answer");
   var choices=Rows(md,"Choices").ToArray();Check(choices.Select(c=>N(c,"AnswerVariableValue")).SequenceEqual(new[]{1,2,0})&&(bool)R(choices[0],"IsDefaultSelected")&&(string)R(choices[0],"Text")=="Talk"&&(string)R(choices[1],"Text")=="Personal Story","Talk must remain default1,PersonalStory2,Leave0");
   var talk=Walk(trueSteps).Single(a=>N(a,"ActionType")==3&&N(R(R(a,"Data"),"Condition"),"ConditionType")==4&&(string)R(R(R(R(a,"Data"),"Condition"),"Data"),"VariableKey")=="HS_StoryMenu_"+jobKey&&N(R(R(R(a,"Data"),"Condition"),"Data"),"Number")==1);
   talkCopy=Rows(R(talk,"Data"),"ConditionActionsTrue").ToArray();Check(Json(original)==Json(talkCopy),"Talk and unrecruited fallback differ");
   var personal=Walk(trueSteps).Single(a=>N(a,"ActionType")==3&&N(R(R(a,"Data"),"Condition"),"ConditionType")==4&&(string)R(R(R(R(a,"Data"),"Condition"),"Data"),"VariableKey")=="HS_StoryMenu_"+jobKey&&N(R(R(R(a,"Data"),"Condition"),"Data"),"Number")==2);
   var personalFlat=Walk(Rows(R(personal,"Data"),"ConditionActionsTrue")).ToArray();
   Check(personalFlat.All(a=>new[]{0,1,2,3,6,8,14,27}.Contains(N(a,"ActionType"))),"Personal story contains voice,cinematic,music or stat action");
   var sealGate=personalFlat.Single(a=>N(a,"ActionType")==3&&N(R(R(a,"Data"),"Condition"),"ConditionType")==3&&(string)R(R(R(R(a,"Data"),"Condition"),"Data"),"VariableKey")==seal);
   var restoredMessages=new HashSet<string>(Walk(Rows(R(sealGate,"Data"),"ConditionActionsTrue")).Where(a=>N(a,"ActionType")==1).Select(a=>(string)R(R(a,"Data"),"Message")));
   foreach(var r in new[]{fieldRecord,echo})
   {
    Check(Walk(Rows(Rows(Npc(r),"Pages").Single(),"Actions")).All(a=>new[]{0,1,2,3,6,8,14,27}.Contains(N(a,"ActionType"))),"Artifact contains gameplay voice/cinematic/music/stat action");
    var o=Rows(Npc(r),"Outfits").Single();var p=Rows(Npc(r),"Pages").Single();
    Check(N(o,"VoxelID")==156&&N(o,"PlayerCollision")==0&&N(o,"NpcCollision")==0,"Record must be nonblocking TableVoxel156");
    Check(N(R(o,"Condition"),"ConditionType")==0&&N(R(p,"Condition"),"ConditionType")==0,"Record availability uses cached story condition");artifactChecks++;
   }
   var echoFlat=Walk(Rows(Rows(Npc(echo),"Pages").First(),"Actions")).ToArray();var battle=echoFlat.Single(a=>N(a,"ActionType")==27);var bd=R(battle,"Data");
   int regionIndex=Array.IndexOf(new[]{"THORNWAKE","GLASSWIND","DUSKWATER","EMBERFALL","ASTRAVALE","GLOAMFEN","SUNCHASM","BELLSUNDER"},regions[job]);Check(N(bd,"TroopID")==Resolve("Troops",1900+10*regionIndex)||N(bd,"TroopID")==Resolve("Troops",1901+10*regionIndex),"Echo introduced a boss or another region troop");
   Check(!(bool)R(bd,"NoLoot")&&!(bool)R(bd,"IsTraining"),"Echo no longer ordinary native battle");
   var ea=echoFlat.Single(a=>N(a,"ActionType")==14);Check((string)R(R(ea,"Data"),"AnswerVariableKey")=="HS_StoryEcho_"+jobKey&&allAnswers.Add((string)R(R(ea,"Data"),"AnswerVariableKey")),"Echo shares another answer key");
   Reset();Speak(companion);Check(originalCalls==1&&chosen.Count==0&&!Flag(done),"Unrecruited wrapper exposed story");SetFlag(join,true);Speak(companion,1);Check(originalCalls==2&&chosen.Last()==1,"Talk failed original callback");Speak(companion,0);Check(originalCalls==2,"Leave invoked original Talk");wrapperChecks++;
   // Same spawned pages, runtime flag changes; no respawn/page refresh needed.
   Reset();SetFlag(join,true);Speak(companion,2);Check(!text.Any(restoredMessages.Contains),"Preseal first visit speaks restored memory");Check(Flag(State(job,"Started"))&&!Flag(done)&&rewards.Count==0,"First visit grants premature resolution");
   SetFlag(seal,true);SetFlag(State(job,"Field"),true);Speak(companion,2);Check(!Flag(done)&&rewards.Count==0,"Missing Echo still resolves");
   SetFlag(State(job,"Field"),false);SetFlag(State(job,"Echo"),true);Speak(companion,2);Check(!Flag(done)&&rewards.Count==0,"Missing field record still resolves");
   for(int reverse=0;reverse<2;reverse++)
   {
    Reset();nextWin=false;Speak(echo,1);Check(!Flag(State(job,"Echo"))&&fights.Count==1,"Loss set Echo victory");Reload();
    nextWin=true;if(reverse==0){Speak(fieldRecord);Reload();Speak(echo,1);}else{Speak(echo,1);Reload();Speak(fieldRecord);}
    Check(Flag(State(job,"Field"))&&Flag(State(job,"Echo"))&&!Flag(join),"Evidence before recruitment or reverse order lost state");Check(fights.Count==2,"Loss/retry did not offer exactly one victory retry");
    int battles=fights.Count;Speak(echo);Check(fights.Count==battles,"Recovered Echo farms a second fight");Reload();lossRetries++;
    SetFlag(seal,true);Speak(companion);Check(!Flag(done)&&rewards.Count==0,"Unrecruited completion paid out");SetFlag(seal,false);SetFlag(join,true);text.Clear();Speak(companion,2);Check(!text.Any(restoredMessages.Contains),"Evidence incorrectly restores memory before seal");Check(!Flag(done)&&rewards.Count==0,"No seal resolved story");
    foreach(string wrong in regions.Distinct().Where(r=>r!=regions[job]))SetFlag("THS_SEAL_"+wrong,true);
    text.Clear();Speak(companion,2);Check(!text.Any(restoredMessages.Contains),"Wrong seal speaks restored memory");Check(!Flag(done)&&rewards.Count==0,"Another region's seal resolved story");SetFlag(seal,true);Speak(companion,2);Check(Flag(done)&&rewards.Count==2,"Matching seal+two records did not resolve once");
    var before=Json(rewards);Reload();Speak(companion,2);Speak(companion,1);Check(Json(rewards)==before,"Reentry/ordinary Talk farms story reward");stateCases++;
   }
   var goldLeaves=personalFlat.Where(a=>N(a,"ActionType")==8&&N(R(a,"Data"),"LootType")==3).Select(a=>N(R(a,"Data"),"LootValue")).ToArray();int baseGold=goldLeaves.Min();Check(baseGold>=25&&baseGold<=65,"Authored base gold outside approved25..65");
   var tierRows=new List<object>();
   foreach(int level in new[]{1,5,11,15})
   {
    Reset(level);SetFlag(join,true);SetFlag(seal,true);SetFlag(State(job,"Field"),true);SetFlag(State(job,"Echo"),true);
    Check(Convert.ToInt32(Call(party.GetType(),party,"HSGetShopLevel"))==level,"UnrecruitedL99 inflated company tier for job"+job+" level"+level);Speak(companion,2);
    int gold=rewards.Where(r=>N(r,"LootType")==3).Sum(r=>N(r,"LootValue")*N(r,"Count"));double multiplier=level==1?1:level==5?1.4:level==11?2:2.6;
    int expected=Math.Max(5,(int)Math.Round(baseGold*multiplier/5)*5);
    Check(gold==expected&&rewards.Count==2&&rewards.Count(r=>N(r,"LootType")==1&&N(r,"LootValue")==Resolve("Items",level==1?1800:1803)&&N(r,"Count")==1)==1,"Wrong authored company gold/tonic tier");
    Reload();Speak(companion,2);Check(rewards.Count==2,"Tier payout repeats after native JSON reload");tierRows.Add(new{level,gold,tonic=level==1?1800:1803});rewardCases++;
   }
   report.Add(new{job,name=names[job],region=regions[job],baseGold,tiers=tierRows});
  }
  Reset();recruited[sentinelJob]=true;Check(Convert.ToInt32(Call(party.GetType(),party,"HSGetShopLevel"))==99,"Benched recruitedL99 omitted from company tier");
  Check(artifactChecks==48&&wrapperChecks==24&&stateCases==48&&lossRetries==48&&rewardCases==96&&allAnswers.Count==48,"Fixture lost required coverage");
  File.WriteAllText(args[3],Json(new{heroes=24,artifactChecks,wrapperChecks,stateCases,lossRetries,rewardCases,conditionChecks,persistenceChecks,uniqueAnswerKeys=allAnswers.Count,authoredTierResults=report,
    limitation="Actual ApplyMod/GetModdedEntity/ConditionEvaluator/global and private collections/native JSON. UI-free action dispatcher records dialogue/reward/battle requests; it supplies outcome flag without running a battle, compares original Talk as opaque preserved callback, and does not exercise controller/UI/inventory or save-file lifecycle. No game entrypoint or live-play claim."}));
  Console.WriteLine("PASS native24 companion stories:48 actual TableVoxel156/CollisionNone artifacts;24 original-Talk wrappers;48 any-order pre-recruit/loss/retry/no-wrong-seal/once-only cases;96 authored company reward tiers;"+persistenceChecks+" nativeJSON reloads;"+conditionChecks+" native condition checks;no voice/game/UI/save");
 }
}
