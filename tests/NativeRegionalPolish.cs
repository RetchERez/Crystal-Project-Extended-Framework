using System;
using System.Linq;
using System.Collections.Generic;
partial class NativeSeamlessWorld
{
 static string RecoveryVariable(object condition){return (string)R(R(condition,"Data"),"VariableKey");}
 static void CheckRegionalPolish(object authored)
 {
  var sources=Rows(authored,"Entities").Where(e=>N(e,"ID")>=128000&&N(e,"ID")<128048).ToArray();Check(sources.Length==48,"Missing recovery/navigation entities");
  var actors=sources.Where(e=>(N(e,"ID")-128000)%6<4).Select(e=>Call(manager.GetType(),manager,"GetModdedEntity",Resolve("Entities",N(e,"ID")))).ToArray();
  var party=F(T("SangServices"),"Party").GetValue(null);object previous=R(party,"EntityVariables"),oldBank=R(party,"HSRosterMembers"),oldRecruited=R(party,"HSRecruited");
  var keys=actors.Select(e=>RecoveryVariable(R(Rows(R(e,"NpcData"),"Outfits").Single(),"Condition"))).Distinct().OrderBy(x=>x).ToArray();
  Check(keys.Length==8,"Recovery did not use eight independent flags");int checks=0;
  var bank=Array.CreateInstance(T("Battle.BattlerMember"),25);var recruited=new bool[25];recruited[24]=true;
  for(int i=0;i<25;i++){var member=Blank(T("Battle.BattlerMember"));var level=Blank(T("PartyData.LevelsCollection"));W(level,"Level",15);W(member,"Levels",level);W(member,"IsPresent",false);bank.SetValue(member,i);}
  W(party,"HSRosterMembers",bank);W(party,"HSRecruited",recruited);
  try
  {
   for(int mask=0;mask<256;mask++)
   {
    object variables=New(T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",variables);
    for(int i=0;i<8;i++)Call(variables.GetType(),variables,"SetGlobalFlag",keys[i],(mask&(1<<i))!=0);
    variables=Deserialize(Serialize(variables),variables.GetType());W(party,"EntityVariables",variables);
    foreach(var actor in actors)
    {
     var outfit=Rows(R(actor,"NpcData"),"Outfits").Single();var condition=R(outfit,"Condition");string key=(string)R(R(condition,"Data"),"VariableKey");bool expected=(mask&(1<<Array.IndexOf(keys,key)))!=0;
     Check(NativeCondition(condition)==expected,"Wrong-region recovery or persistence failure");Check(N(outfit,"PlayerCollision")==0&&!(bool)R(outfit,"KeepSpawned"),"Recovery blocks paths or remains globally spawned");checks++;
    }
   }
   int thankful=0;
   foreach(var actor in actors)
   {
    var npc=R(actor,"NpcData");var actions=AllActions(Rows(Rows(npc,"Pages").First(),"Actions")).ToArray();
    Check(!actions.Any(a=>N(a,"ActionType")==6||N(a,"ActionType")==8),"Gratitude introduced a quest flag or payout");
    if(actions.Any(a=>N(a,"ActionType")==1&&Convert.ToString(R(R(a,"Data"),"Message")).IndexOf("thank",StringComparison.OrdinalIgnoreCase)>=0))thankful++;
   }
   Check(thankful==8,"Expected one naturally thankful resident in each region");
   foreach(var source in Rows(authored,"Entities").Where(e=>R(e,"NpcData")!=null))
   foreach(var page in Rows(R(source,"NpcData"),"Pages"))
   foreach(var a in AllActions(Rows(page,"Actions")))
   {
    int kind=N(a,"ActionType");if(kind!=3&&kind!=6)continue;var data=R(a,"Data");string key="";
    if(kind==3){var c=R(data,"Condition");if(N(c,"ConditionType")==3||N(c,"ConditionType")==4)key=Convert.ToString(R(R(c,"Data"),"VariableKey"));}
    else key=Convert.ToString(R(data,"VariableKey"));
    Check(!(key.StartsWith("THS_LocalRoutes_",StringComparison.Ordinal)&&(key.EndsWith("_Accepted",StringComparison.Ordinal)||key.EndsWith("_Surveyed",StringComparison.Ordinal))),"Unwanted survey tracking survived");
   }

  }
  finally{W(party,"EntityVariables",previous);W(party,"HSRosterMembers",oldBank);W(party,"HSRecruited",oldRecruited);}
  Console.WriteLine("PASS regional recovery: "+checks+" actual native outfit flag evaluations across256states and native JSON persistence;8thankful residents/no survey quest or extra payout;48grounded entities checked by native world harness; no save writing.");
 }
}
