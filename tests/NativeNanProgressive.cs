// Actual native conditions, number resolution and persistent variable collections.
// Does not construct GameSystem, show a window or touch saves.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
class NativeNanProgressive
{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 class BoundaryRandom:Random {public int Pick=1;public List<int> Bounds=new List<int>();public override int Next(int max){Bounds.Add(max);if(Pick<1||Pick>max)throw new Exception("Invalid forced native roll");return Pick-1;}}
 static int Main(string[] a){try{Run(a);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args)
 {
  if(args.Length!=3)throw new Exception("Usage: NativeNanProgressive candidate.exe ownedDataDirectory authored-nan.json");
  var data=Path.GetFullPath(args[1]);AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo F(Type t,string n)=>t.GetField(n,All)??throw new MissingFieldException(t.FullName,n);
  object R(object o,string n){var f=o.GetType().GetField(n,All);return f!=null?f.GetValue(o):o.GetType().GetProperty(n,All).GetValue(o,null);}
  int N(object o,string n)=>Convert.ToInt32(R(o,n));
  object New(Type t)=>Activator.CreateInstance(t,true);
  void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
  void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
  object Call(Type t,object o,string n,params object[] v){var m=t.GetMethods(All).Where(x=>x.Name==n&&x.GetParameters().Length==v.Length).Single(x=>x.GetParameters().Select((p,i)=>v[i]==null||p.ParameterType.IsInstanceOfType(v[i])).All(ok=>ok));return m.Invoke(o,v);}
  IEnumerable<object> Rows(object o,string n)=>((IEnumerable)R(o,n)).Cast<object>();
  void Check(bool ok,string message){if(!ok)throw new Exception(message);}
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  var mod=json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{File.ReadAllText(args[2]),T("SangData.SangMod")});
  var source=Rows(mod,"Entities").Single(r=>R(r,"NpcData")!=null&&(string)R(R(r,"NpcData"),"Key")=="HS_HeadquartersSteward");var npc=R(source,"NpcData");
  var actor=FormatterServices.GetUninitializedObject(T("Field.Entity.EntityNpc"));W(actor,"Key","HS_HeadquartersSteward");
  IEnumerable<object> Walk(IEnumerable<object> sourceSteps){foreach(var step in sourceSteps){yield return step;if(N(step,"ActionType")!=3)continue;var d=R(step,"Data");foreach(var child in Walk(Rows(d,"ConditionActionsTrue")))yield return child;foreach(var child in Walk(Rows(d,"ConditionActionsFalse")))yield return child;}}
  var top=Rows(Rows(npc,"Pages").First(),"Actions").ToArray();var all=Walk(top).ToArray();
  var talk=all.Where(a=>N(a,"ActionType")==3).Select(a=>R(a,"Data")).Single(d=>N(R(d,"Condition"),"ConditionType")==4&&(string)R(R(R(d,"Condition"),"Data"),"VariableKey")=="THS_NanConcordChoice"&&N(R(R(d,"Condition"),"Data"),"Number")==7&&Walk(Rows(d,"ConditionActionsTrue")).Any(x=>N(x,"ActionType")==6&&(string)R(R(x,"Data"),"VariableKey")=="THS_NanFirstSayingHeard"));
  var talkSteps=Rows(talk,"ConditionActionsTrue").ToArray();var flat=Walk(talkSteps).ToArray();
  var quotes=flat.Where(a=>N(a,"ActionType")==1).Select(a=>(string)R(R(a,"Data"),"Message")).Distinct().ToArray();
  // The first appearance of each selected quote in authored order is canonical order.
  Check(quotes.Length==20,"Expected20 authored sayings");
  var seals=flat.Where(a=>N(a,"ActionType")==3).Select(a=>R(R(a,"Data"),"Condition")).Where(c=>N(c,"ConditionType")==3).Select(c=>(string)R(R(c,"Data"),"VariableKey")).Where(k=>k.StartsWith("THS_SEAL_")).Distinct().ToArray();
  Check(seals.Length==8,"Need eight actual seal victory flags");
  object variables=null;var party=FormatterServices.GetUninitializedObject(T("PartyData.Party"));S("SangServices","Party",party);
  var mods=FormatterServices.GetUninitializedObject(T("PartyData.ModsCollection"));
  var headers=(IList)New(F(mods.GetType(),"_mods").FieldType);
  var header=json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{File.ReadAllText(args[2]),T("SangData.SangModHeader")});
  headers.Add(header);W(mods,"_mods",headers);W(party,"Mods",mods);
  S("SangServices","FieldState",FormatterServices.GetUninitializedObject(T("Field.FieldState")));
  var rng=new BoundaryRandom();S("GameSystem","Random",rng);
  void SetFlag(string k,bool v)=>Call(variables.GetType(),variables,"SetGlobalFlag",k,v);
  int Num(string k,int scope)=>Convert.ToInt32(scope==2?Call(variables.GetType(),variables,"GetGlobalNumber",k):Call(variables.GetType(),variables,"GetPrivateNumber","HS_HeadquartersSteward",k));
  void SetNum(string k,int scope,int v){if(scope==2)Call(variables.GetType(),variables,"SetGlobalNumber",k,v);else Call(variables.GetType(),variables,"SetPrivateNumber","HS_HeadquartersSteward",k,v);}
  var messages=new List<string>();int rolls=0;
  void Execute(IEnumerable<object> steps){foreach(var a in steps){int kind=N(a,"ActionType");var d=R(a,"Data");if(kind==3){bool yes=(bool)Call(T("Field.ConditionEvaluator"),null,"EvaluateCondition",R(d,"Condition"),actor);Execute(Rows(d,yes?"ConditionActionsTrue":"ConditionActionsFalse"));}else if(kind==1)messages.Add((string)R(d,"Message"));else if(kind==6)SetFlag((string)R(d,"VariableKey"),(bool)R(d,"Flag"));else if(kind==7||kind==16){int value=(int)Call(T("Field.ConditionEvaluator"),null,"ResolveVariableNumber",d,actor);if(N(d,"VariableType")==3)rolls++;string key=(string)R(d,"VariableKey");int scope=N(d,"Scope");SetNum(key,scope,kind==16?Num(key,scope)+value:value);}else if(kind!=0&&kind!=2)throw new Exception("Unexpected Talk gameplay action "+kind);}}
  void Reset(int subset,bool first){variables=New(T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",variables);for(int i=0;i<8;i++)SetFlag(seals[i],(subset&(1<<i))!=0);SetFlag("THS_NanFirstSayingHeard",first);rng.Bounds.Clear();messages.Clear();rolls=0;}
  string Speak(){messages.Clear();Execute(talkSteps);Check(messages.Count==1,"Talk did not speak exactly one quote");return messages[0];}
  const string exact="Sometimes what you think is unimportant is the most important thing. Life is like that.";
  int boundaries=0,cycles=0;
  for(int subset=0;subset<256;subset++){
   int wins=Enumerable.Range(0,8).Count(i=>(subset&(1<<i))!=0),pool=4+2*wins;
   for(int rank=1;rank<=pool;rank++){
    Reset(subset,true);rng.Pick=rank;var said=Speak();Check(rng.Bounds.SequenceEqual(new[]{pool}),"Wrong actual native bag random bound");Check(said==quotes[rank-1],"Native rank chose locked/wrong quote");boundaries++;
   }
   Reset(subset,false);rng.Pick=1;var first=Speak();Check(first==exact&&rolls==0,"First Talk must be exact with no roll");
   var cycle=new List<string>{first};for(int i=1;i<pool;i++)cycle.Add(Speak());Check(cycle.Distinct().Count()==pool&&new HashSet<string>(cycle).SetEquals(quotes.Take(pool)),"First native bag repeats or omits a saying");
   string previous=cycle.Last();cycle.Clear();for(int i=0;i<pool;i++){var line=Speak();Check(line!=previous,"Native bag immediately repeated a quote");cycle.Add(line);previous=line;}
   Check(cycle.Distinct().Count()==pool&&cycle.Contains(exact),"Reset bag lost first saying or repeated before exhaustion");
   if(wins<8){int next=Enumerable.Range(0,8).First(i=>(subset&(1<<i))==0);SetFlag(seals[next],true);var a=Speak();var b=Speak();Check(new HashSet<string>(new[]{a,b}).SetEquals(quotes.Skip(pool).Take(2)),"New victory reset previous heard progress or hid new sayings");}
   cycles++;
  }
  Console.WriteLine("PASS actual native Nan:256 victory subsets; "+boundaries+" rank boundaries;256 first exact quotes and recurring shuffle cycles;4+2 per seal through20; new sayings enter without reset; no immediate repeats. Native conditions/random/variable collections, bounded action interpreter; no game/save writes.");
 }
}
