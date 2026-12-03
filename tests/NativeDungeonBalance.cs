using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

if (args.Length != 3)
    throw new ArgumentException("Usage: NativeDungeonBalance <game exe> <mod JSON path> <output JSON path>");

var executable = Path.GetFullPath(args[0]);
var modPath = Path.GetFullPath(args[1]);
var outputPath = Path.GetFullPath(args[2]);
var gameDirectory = Environment.GetEnvironmentVariable("HOLLOW_STAR_NATIVE_DATA_DIRECTORY") ?? Path.GetDirectoryName(executable);
AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
{
    var candidate = Path.Combine(gameDirectory, new AssemblyName(request.Name).Name + ".dll");
    return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
};

var game = Assembly.LoadFrom(executable);
const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
Type TypeOf(string name) => game.GetType("Sang." + name, true);
FieldInfo Field(Type owner, string name) {
    for(var t=owner;t!=null;t=t.BaseType) { var f=t.GetField(name,members); if(f!=null)return f; }
    throw new MissingFieldException(owner.FullName,name);
}
object Read(object owner, string name) => Field(owner.GetType(), name).GetValue(owner);
void Write(object owner, string name, object value) => Field(owner.GetType(), name).SetValue(owner, value);
void Static(string owner, string name, object value) => Field(TypeOf(owner), name).SetValue(null, value);
int Number(object owner, string name) => Convert.ToInt32(Read(owner, name));
object Create(Type type, params object[] values) =>
    type.GetConstructor(members & ~BindingFlags.Static, null, values.Select(value => value.GetType()).ToArray(), null)
        .Invoke(values);
object Call(Type owner, object target, string name, params object[] values) =>
    owner.GetMethods(members).Single(method => method.Name == name && method.GetParameters().Length == values.Length)
        .Invoke(target, values);
Array Records(object owner, string field) => (Array)Read(owner, field);
IEnumerable<object> Rows(object owner, string field) => Records(owner, field).Cast<object>().Where(row => row != null);
int Value(object row, string property) => Convert.ToInt32(row.GetType().GetProperty(property, members).GetValue(row, null));
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var managerType = TypeOf("SangData.SangDataManager");
var databaseDirectory = Path.Combine(gameDirectory, "Content", "Database") + Path.DirectorySeparatorChar;
var manager = Create(managerType, databaseDirectory);
Static("SangServices", "SangDataManager", manager);
Static("SangServices", "StartupFlags", Create(TypeOf("Dev.StartupFlags"), false));
Static("GameSystem", "Random", new Random(1701));
Call(managerType, manager, "Load");
var stockItemIds = Rows(manager, "Items").Select(row => Number(row, "ID")).ToHashSet();
var stockEquipmentIds = Rows(manager, "Equipment")
    .Where(row => !((string)Read(row, "Name")).StartsWith("Test ", StringComparison.Ordinal))
    .Select(row => Number(row, "ID")).ToHashSet();
var stockMonsterIds = Rows(manager, "Monsters").Select(row => Number(row, "ID")).ToHashSet();
bool requireArchives = Environment.GetEnvironmentVariable("HOLLOW_STAR_REQUIRE_ARCHIVES") == "1";

var loadDatabase = TypeOf("Utility.JsonIO").GetMethods(members)
    .Single(method => method.IsGenericMethodDefinition && method.Name == "LoadJsonFile" && method.GetParameters().Length == 1);
var stockBiomes = (Array)loadDatabase.MakeGenericMethod(TypeOf("Voxel.BiomeType").MakeArrayType())
    .Invoke(null, new object[] { Path.Combine(databaseDirectory, "biome") });
var biomeType = TypeOf("Voxel.CBiome");
var runtimeBiomes = (Array)Field(biomeType, "BIOMES").GetValue(null);
Array.Copy(stockBiomes, runtimeBiomes, stockBiomes.Length);

var serializers = Assembly.LoadFrom(Path.Combine(gameDirectory, "Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
var deserialize = serializers.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) });
var sourceJson = File.ReadAllText(modPath);
var authored = deserialize.Invoke(null, new object[] { sourceJson, TypeOf("SangData.SangMod") });
bool releaseV10 = (string)Read(authored, "Version") == "1.0";
var modId = (string)Read(authored, "ID");
var header = deserialize.Invoke(null, new object[] { sourceJson, TypeOf("SangData.SangModHeader") });

var mapsType = typeof(List<>).MakeGenericType(TypeOf("PartyData.ModIDMap"));
var maps = Create(mapsType);
var hMods = TypeOf("PartyData.HMods");
Call(hMods, null, "RefreshOrigIDCache", manager, runtimeBiomes);
Static("SangData.ModManager", "_modPaths", new Dictionary<string, string> { { modId, modPath } });
Call(managerType, manager, "ApplyMod", header, maps, false, true, false);
Call(TypeOf("SangData.DataReferenceUtil"), null, "Validate", manager);
Call(biomeType, null, "Sanitize");
Console.WriteLine("PASS native campaign JSON application and data validation");

var idMap = Call(hMods, null, "GetIDMap", maps, modId);
var resolvedIds = new Dictionary<string, Dictionary<int, int>>();
int Resolve(string table, int id)
{
    if (!resolvedIds.TryGetValue(table, out var ids))
    {
        ids = new Dictionary<int, int>();
        var list = Read(idMap, table);
        for (var index = 0; index < (int)Call(list.GetType(), list, "get_Count"); index++)
        {
            var entry = Call(list.GetType(), list, "get_Item", index);
            ids.Add(Number(entry, "OriginalID"), Number(entry, "NewID"));
        }
        resolvedIds.Add(table, ids);
    }
    return ids.TryGetValue(id, out var mapped) ? mapped : id;
}

object Published(string table, int id)
{
    var records = table == "Biomes" ? runtimeBiomes : Records(manager, table);
    if (id < 0 || id >= records.Length || records.GetValue(id) is not object row)
        throw new InvalidOperationException($"Missing runtime {table} ID {id}");
    Check(Number(row, "ID") == id, $"Invalid ID at {table}[{id}]");
    return row;
}

void Reference(string table, int expectedId, int actualId, string context)
{
    Check(actualId == Resolve(table, expectedId),
        $"{context} references {table} ID {actualId}, expected mapped ID for {expectedId}");
    Published(table, actualId);
}

IEnumerable<(object Source, object Native)> Authored(string table)
{
    foreach (var original in Rows(authored, table))
    {
        var id = Number(original, "ID");
        var result = Published(table, Resolve(table, id));
        Check(Equals(Read(original, "Name"), Read(result, "Name")), $"{table} ID {id} lost its authored name");
        yield return (original, result);
    }
}

// This entry point never constructs GameSystem or calls the game entry point.
// It invokes data-only initialization and calculators on isolated CLR objects.
var biomes = Rows(authored, "Biomes").ToDictionary(row => Number(row, "ID").ToString(), row => {
    int runtime = Resolve("Biomes", Number(row, "ID"));
    var native = runtimeBiomes.GetValue(runtime);
    return (object)new { name = Read(native, "Name"), runtime_id = runtime,
        stored_base_id = Number(native, "BaseID"), resolved_base_id = Convert.ToInt32(Call(biomeType, null, "GetBaseBiomeID", (byte)runtime)) };
});
if (Environment.GetEnvironmentVariable("HOLLOW_STAR_NATIVE_BIOMES_ONLY") == "1")
{
    var biomeJson = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    File.WriteAllText(outputPath, biomeJson.Serialize(new { biomes, none_id = Field(biomeType, "BIOME_ID_NONE").GetValue(null), modPath }));
    Console.WriteLine("PASS exact native biome resolution: " + biomes.Count + " authored biomes");
    return;
}

Call(TypeOf("PartyData.CParty"), null, "Initialize");
Call(TypeOf("Battle.CBattle"), null, "Initialize");
Call(TypeOf("Battle.HMotion"), null, "Initialize");
Static("SangServices", "Randomizer", Create(TypeOf("PartyData.Randomizer")));
Static("SangData.CVocab", "_RANDOM_NAMES_M_ORDER", new List<int>());
Static("SangData.CVocab", "_RANDOM_NAMES_F_ORDER", new List<int>());
var textures=Field(TypeOf("Gfx.Cache"),"_textures");
var cache=(System.Collections.IDictionary)Create(textures.FieldType);
cache.Add("System/NullTexture",null); textures.SetValue(null,cache);
var dummy=Field(TypeOf("Window.WindowHelper"),"_dummyMembers"); dummy.SetValue(null,Create(dummy.FieldType));
Static("SangServices","FieldState",FormatterServices.GetUninitializedObject(TypeOf("Field.FieldState")));
Static("Audio.AudioManager","_effectManager",Create(TypeOf("Audio.Disabled.DisabledEffectManager")));
var fonts = TypeOf("Gfx.Fonts");
Static("Gfx.Fonts", "_digitWidth", new int[8]);
foreach(var field in fonts.GetFields(members).Where(f => f.IsStatic && f.FieldType == TypeOf("Common.MutableString")))
    field.SetValue(null, Create(field.FieldType, 256));
var bitmapFontField = fonts.GetField("_font", members)!;
var fontType = bitmapFontField.FieldType.GetElementType()!;
var fontCtor = fontType.GetConstructors(members & ~BindingFlags.Static).Single();
var fontParams = fontCtor.GetParameters();
System.Collections.IList GlyphList(int parameterIndex)
{
    var listType = fontParams[parameterIndex].ParameterType;
    var list = (System.Collections.IList)Create(listType);
    list.Add(Activator.CreateInstance(listType.GetGenericArguments()[0]));
    return list;
}
var font = fontCtor.Invoke(new object[]
    { null, GlyphList(1), GlyphList(2), new List<char> { '?' }, 16, 0f, GlyphList(6), '?' });
var bitmapFonts = Array.CreateInstance(fontType, 8);
for (var index = 0; index < bitmapFonts.Length; index++)
    bitmapFonts.SetValue(font, index);
bitmapFontField.SetValue(null, bitmapFonts);
foreach (var fieldName in new[] { "_ttfFont", "_scale" })
{
    var fontField = fonts.GetField(fieldName, members)!;
    fontField.SetValue(null, Array.CreateInstance(fontField.FieldType.GetElementType()!, bitmapFonts.Length));
}


var partyType=TypeOf("PartyData.Party");
var party=Create(partyType); Static("SangServices","Party",party);
Call(Read(party,"RandomizerMapping").GetType(),Read(party,"RandomizerMapping"),"Clear");
Call(Read(party,"Mods").GetType(),Read(party,"Mods"),"AddMod",header);
Write(Read(party,"Mods"),"_idMaps",maps);
Write(party,"HSRosterMembers",Array.CreateInstance(TypeOf("Battle.BattlerMember"),25));
Write(party,"HSRecruited",new bool[25]);
Write(party,"HSActiveHeroIds",new[]{-1,-1,-1,-1});
Write(party,"HSOriginHeroId",-1);
var calculator=TypeOf("Battle.Calculator");
var normal=Rows(manager,"Difficulties").Single(row=>(string)Read(row,"Name")=="Normal");
Write(party,"Difficulty",normal);
object Monster(int id) {
 var data=Published("Monsters",Resolve("Monsters",id));
 // The native monster constructor demands a real threat-indicator texture.
 // Copy only native base-constructor state from an ordinary member; never construct a graphics device.
 var foe=FormatterServices.GetUninitializedObject(TypeOf("Battle.BattlerMonster"));
 var baseFixture=Create(TypeOf("Battle.BattlerMember"));
 foreach(var f in TypeOf("Battle.BattlerBase").GetFields(members).Where(f=>!f.IsStatic)) f.SetValue(foe,f.GetValue(baseFixture));
 Write(foe,"IsMember",false); Write(foe,"IsMonster",true);
 Write(foe,"Threat",Create(TypeOf("Battle.ThreatCollection")));
 Write(foe,"_data",data); Write(foe,"Difficulty",normal);
 foreach(var f in new[]{"IsBoss","Exp","JP","Money","Actions"})Write(foe,f,Read(data,f));
 Call(foe.GetType(),foe,"RecalcStats"); Call(foe.GetType(),foe,"RecoverAll");
 Write(foe,"IsPresent",true); return foe;
}

object SetupMonster(int id) {
 var foe=Monster(id);
 Write(foe,"ThreatDisplay",FormatterServices.GetUninitializedObject(TypeOf("Battle.BattlerDisplay.ThreatDisplay")));
 Write(foe,"AIAction",Create(TypeOf("Battle.MonsterAIAction")));
 foreach(var name in new[]{"LootDrops","LootSteals"})Write(foe,name,Create(Field(foe.GetType(),name).FieldType));
 var ai=Activator.CreateInstance(TypeOf("Battle.MonsterAIProperties"));Call(ai.GetType(),ai,"Initialize");Write(foe,"AIProperties",ai);
 var row=Activator.CreateInstance(TypeOf("SangData.SangTroopMember"));Write(row,"MonsterID",Resolve("Monsters",id));
 Call(foe.GetType(),foe,"Setup",4,row);
 return foe;
}
object NewHero(int job,int level,int tier) {
 var variables=Read(party,"EntityVariables");Call(variables.GetType(),variables,"SetGlobalNumber","HS_PlayerGender",0);
 Records(party,"HSRosterMembers").SetValue(null,24);((bool[])Read(party,"HSRecruited"))[24]=false;
 Write(party,"HSOriginHeroId",-1);Write(party,"HSLeaderHeroId",-1);
 Check((bool)Call(partyType,party,"HSCreatePlayer",job,"Dungeon Hero"),"Native creator failed");
 var hero=Records(party,"HSRosterMembers").GetValue(24);
 var heroLevels=Read(hero,"Levels");var experienceTable=(int[])Field(TypeOf("PartyData.CParty"),"EXP_REQ").GetValue(null);
 int totalExperience=Enumerable.Range(1,level-1).Sum(i=>experienceTable[i]);
 Call(heroLevels.GetType(),heroLevels,"CollectExp",totalExperience,hero);
 Check(Number(heroLevels,"Level")==level,"Native XP collector did not reach requested fixture level");
 if(tier>=0) {
   var jobData=Read(hero,"Job");
   var kinds=new[]{Number(jobData,"PreferredHandAType"),-1,Number(jobData,"PreferredHeadType"),Number(jobData,"PreferredBodyType"),18};
   var equipment=Records(hero,"Equipment");
   for(int slot=0;slot<Math.Min(kinds.Length,equipment.Length);slot++) {
      int kind=kinds[slot];if(kind<0||kind>18)continue;
      equipment.SetValue(Published("Equipment",Resolve("Equipment",1820+tier*20+kind)),slot);
   }
 }
 Call(hero.GetType(),hero,"RecalcStats");Call(hero.GetType(),hero,"RecoverAll");return hero;
}
void Party(int job,int level,int count,int tier) {
 var heroes=Enumerable.Range(0,count).Select(i=>NewHero((job+7*i)%24,level,tier)).ToArray();
 var slots=Records(party,"Members");
 for(int i=0;i<4;i++) {
   if(i<count) slots.SetValue(heroes[i],i);
   else {var unused=Create(TypeOf("Battle.BattlerMember"));Write(unused,"IsPresent",false);slots.SetValue(unused,i);}
 }
 Write(party,"HSActiveHeroIds",Enumerable.Range(0,4).Select(i=>i<count?(i==0?24:(job+7*i)%24):-1).ToArray());
 var bank=Array.CreateInstance(TypeOf("Battle.BattlerMember"),25);var recruited=new bool[25];
 for(int i=0;i<count;i++){int identity=i==0?24:(job+7*i)%24;bank.SetValue(heroes[i],identity);recruited[identity]=true;}
 Write(party,"HSRosterMembers",bank);Write(party,"HSRecruited",recruited);Write(party,"HSOriginHeroId",24);Write(party,"HSLeaderHeroId",24);
 Write(party,"HSDungeonSnapshot",null);
}
var fieldState=Create(TypeOf("Field.FieldState"));Static("SangServices","FieldState",fieldState);
Static("SangServices","GraphicsData",FormatterServices.GetUninitializedObject(TypeOf("PartyData.GraphicsData")));
Static("Voxel.CVoxel","PRECALC_LIGHTING",Enumerable.Range(0,256).Select(i=>i/255f).ToArray());
var fieldScene=FormatterServices.GetUninitializedObject(TypeOf("Scene.SceneField"));
var windowManager=FormatterServices.GetUninitializedObject(TypeOf("Window.WindowManager"));
var windowDictionary=(System.Collections.IDictionary)Create(Field(windowManager.GetType(),"_windowDictionary").FieldType);
var location=FormatterServices.GetUninitializedObject(TypeOf("Window.Field.Notification.WindowLocation"));
Type windowBase=TypeOf("Window.WindowBase");windowBase.GetField("State",members).SetValue(location,Enum.ToObject(windowBase.GetField("State",members).FieldType,5));
windowDictionary.Add("WindowLocation",location);Write(windowManager,"_windowDictionary",windowDictionary);
TypeOf("Scene.SceneBase").GetField("WindowManager",members).SetValue(fieldScene,windowManager);
var sceneManager=FormatterServices.GetUninitializedObject(TypeOf("Scene.SceneManager"));
var sceneDictionary=(System.Collections.IDictionary)Create(Field(sceneManager.GetType(),"_sceneDictionary").FieldType);
sceneDictionary.Add("SceneField",fieldScene);Write(sceneManager,"_sceneDictionary",sceneDictionary);Static("SangServices","SceneManager",sceneManager);
var output=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=int.MaxValue};
void Enter(int biome) {
 byte runtime=(byte)Resolve("Biomes",biome);byte baseId=(byte)Call(TypeOf("Voxel.CBiome"),null,"GetBaseBiomeID",runtime);
 Write(fieldState,"LocationName",Read(runtimeBiomes.GetValue(baseId),"Name"));
 try { Call(fieldState.GetType(),fieldState,"SetBiome",runtime,false); }
 catch(TargetInvocationException e) {Console.WriteLine("SetBiome fixture failure IL="+new System.Diagnostics.StackTrace(e.InnerException,true).GetFrame(0).GetILOffset()+" biome="+biome);throw;}
}
int[] ActiveIds() => (int[])Read(party,"HSActiveHeroIds");
object[] Active() => Records(party,"Members").Cast<object>().Where(h=>(bool)Read(h,"IsPresent")).ToArray();
object Ability(int id)=>Published("Abilities",Resolve("Abilities",id));
int Damage(object user,object target,object ability) => Number(Call(calculator,null,"CalculateDamage",user,target,ability,false),"Damage");
int Hit(object user,object target,object ability) => Number(Call(calculator,null,"CalculateHitChance",user,target,ability),"HitChance");
int NextTT(object actor,object ability) {var turn=Read(actor,"Turn");Write(turn,"Ability",ability);return Math.Max(1,(int)Call(TypeOf("Battle.HTurn"),null,"GetNextTurnTT",actor,turn,false));}
var aiType=TypeOf("Battle.MonsterAI");var ai=Create(aiType);Static("SangServices","MonsterAI",ai);
var troop=FormatterServices.GetUninitializedObject(TypeOf("Battle.Troop"));Static("SangServices","Troop",troop);
void TroopActors(object[] foes) {
 var rows=Array.CreateInstance(TypeOf("Battle.BattlerMonster"),foes.Length);
 for(int i=0;i<foes.Length;i++)rows.SetValue(foes[i],i);Write(troop,"Monsters",rows);Write(troop,"MonsterCount",foes.Length);
}
object Select(object foe) {Call(aiType,ai,"SetPreferredAction",foe,false);return Read(Read(foe,"AIAction"),"Ability");}
var resolver=TypeOf("Battle.RollResolver");
int Roll(object user,object target,object ability) {
 if(!(bool)Call(resolver,null,"ResolveHit",Hit(user,target,ability),user,target))return 0;
 int critical=Number(Call(calculator,null,"CalculateCritChance",user,target,ability),"CritChance");
 bool crit=(bool)Call(resolver,null,"ResolveCrit",critical,user,target);
 return Number(Call(resolver,null,"ResolveDamage",crit,user,target,ability),"Damage");
}
int casts=0,mpSpent=0;
object HealAbility(object hero) {
 int job=Number(Read(hero,"Job"),"ID");return job==4?Ability(7):job==14?Ability(315):null;
}
bool TryCastHeal(object caster,object[] targets,double threshold,bool reserve) {
 var ability=HealAbility(caster);if(ability==null||Number(caster,"HPCurrent")<=0||!(bool)Call(caster.GetType(),caster,"HasAbilityInCommand",ability))return false;
 var target=targets.Where(h=>Number(h,"HPCurrent")>0).OrderBy(h=>(double)Number(h,"HPCurrent")/Number(Read(h,"Stats"),"HP")).FirstOrDefault();
 if(target==null||Number(target,"HPCurrent")>=Number(Read(target,"Stats"),"HP")*threshold)return false;
 int cost=(int)Call(TypeOf("SangData.HAbility"),null,"CalculateAbilityMPCost",ability,caster);
 if(Number(caster,"MPCurrent")<cost+(reserve?6:0))return false;
 int before=Number(caster,"MPCurrent");Call(caster.GetType(),caster,"SpendAbilityCost",ability);mpSpent+=before-Number(caster,"MPCurrent");
 Call(target.GetType(),target,"ApplyDamage",Damage(caster,target,ability),Read(ability,"Attribute"),false);casts++;return true;
}
object Simulate(object[] foes,int seed,bool adverse=false,bool recoverHeroes=true,int tonicBudget=2,bool legalHealing=false) {
 var heroes=Active();var actors=heroes.Concat(foes).ToArray();var times=new int[actors.Length];var skip=new int[heroes.Length];
 Static("GameSystem","Random",new Random(seed));TroopActors(foes);
 foreach(var actor in actors)if(recoverHeroes||foes.Contains(actor))Call(actor.GetType(),actor,"RecoverAll");
 foreach(var foe in foes) {var history=Read(foe,"AIProperties");Call(history.GetType(),history,"Clear");Write(foe,"AIProperties",history);}
 for(int i=0;i<times.Length;i++)times[i]=Math.Max(0,Number(Read(actors[i],"Stats"),"TT")+Number(Read(actors[i],"Stats"),"TTAtBattleStart"));
 if(adverse)for(int i=heroes.Length;i<times.Length;i++)times[i]=0;
 int actions=0,enemyActions=0,damageTaken=0,tonics=0,knockouts=0;var abilitiesUsed=new List<int>();
 var tonic=Ability(1902); // Healing fixture below uses the real tonic ability.
 var tonicItem=Published("Items",Resolve("Items",1800));tonic=Published("Abilities",Number(tonicItem,"AbilityID"));
 while(heroes.Any(h=>Number(h,"HPCurrent")>0)&&foes.Any(f=>Number(f,"HPCurrent")>0)&&actions<150&&enemyActions<300) {
   int chosen=-1;
   for(int i=0;i<actors.Length;i++)if(Number(actors[i],"HPCurrent")>0&&(chosen<0||times[i]<times[chosen]||(times[i]==times[chosen]&&i>=heroes.Length)))chosen=i;
   if(chosen<0)break;var actor=actors[chosen];
   if(chosen<heroes.Length) {
      actions++;
      if(skip[chosen]>0) {skip[chosen]--;times[chosen]+=NextTT(actor,Ability(0));continue;}
      if(legalHealing&&TryCastHeal(actor,heroes,.45,false)) {times[chosen]+=NextTT(actor,HealAbility(actor));continue;}
      int maxHp=Number(Read(actor,"Stats"),"HP");
      if(tonics<tonicBudget&&Number(actor,"HPCurrent")<maxHp/3) {
        int heal=-Damage(actor,actor,tonic);Check(heal>0,"Tonic fixture did not heal");
        Write(actor,"HPCurrent",Math.Min(maxHp,Number(actor,"HPCurrent")+heal));tonics++;times[chosen]+=NextTT(actor,tonic);continue;
      }
      var target=foes.First(f=>Number(f,"HPCurrent")>0);var ability=Call(actor.GetType(),actor,"get_BasicAttack");
      int value=adverse?Math.Max(1,Damage(actor,target,ability)-(int)Call(calculator,null,"CalculateVariance",Damage(actor,target,ability),actor,target,ability)):Roll(actor,target,ability);
      Write(target,"HPCurrent",Math.Max(0,Number(target,"HPCurrent")-value));times[chosen]+=NextTT(actor,ability);
   } else {
      enemyActions++;var ability=Select(actor);abilitiesUsed.Add(Number(ability,"ID"));var history=Read(actor,"AIProperties");Call(history.GetType(),history,"SelectAbility",Number(ability,"ID"));Write(actor,"AIProperties",history);
      var targets=heroes.Where(h=>Number(h,"HPCurrent")>0).ToArray();
      if(Number(ability,"Scope")!=1)targets=new[]{targets.OrderBy(h=>Number(h,"HPCurrent")).First()};
      foreach(var target in targets) {
        int value=adverse?Damage(actor,target,ability)+(int)Call(calculator,null,"CalculateVariance",Damage(actor,target,ability),actor,target,ability):Roll(actor,target,ability);
        if(value>0){damageTaken+=value;Write(target,"HPCurrent",Math.Max(0,Number(target,"HPCurrent")-value));if(Number(target,"HPCurrent")==0)knockouts++;}
        foreach(var effect in Rows(ability,"TargetStatuses")) {
           string name=(string)Read(Published("Statuses",Number(effect,"StatusID")),"Name");
           if(name=="Confusion"||name=="Daze"||name=="Sleep"||name=="Stop") {
             int index=Array.IndexOf(heroes,target);if(adverse||new Random(seed+enemyActions).Next(100)<Number(effect,"Chance"))skip[index]=Math.Max(skip[index],Math.Min(2,Number(effect,"Count")));
           }
        }
      }
      times[chosen]+=NextTT(actor,ability);
   }
 }
 return new {win=heroes.Any(h=>Number(h,"HPCurrent")>0)&&foes.All(f=>Number(f,"HPCurrent")==0),actions,enemy_actions=enemyActions,tonics,knockouts,damage_taken=damageTaken,enemy_abilities=abilitiesUsed};
}
int[] dungeonBiomes={157,154,152,153,150,155,156,151};int[] innerBiomes={166,163,161,162,159,164,165,160};
var nativeJsonSerialize=serializers.GetMethod("SerializeObject",new[]{typeof(object)});
string Json(object value)=>(string)nativeJsonSerialize.Invoke(null,new[]{value});
object RoundTrip(object value)=>deserialize.Invoke(null,new object[]{Json(value),value.GetType()});
// Exercise actual overwritten biome slots and the real SetBiome entry hook.
Party(0,5,4,1);
for(int realm=0;realm<8;realm++) {
 Enter(183);Enter(dungeonBiomes[realm]);var first=(int[])Read(party,"HSDungeonSnapshot");
 Check(first[0]==realm+1,"Native dungeon entry misclassified identity-mapped biome");
 Enter(innerBiomes[realm]);Check(ReferenceEquals(first,Read(party,"HSDungeonSnapshot")),"Inner wing reset the same regional entry snapshot");
 Write(party,"HSDungeonSnapshot",RoundTrip(first));var reloaded=Read(party,"HSDungeonSnapshot");
 Enter(dungeonBiomes[realm]);Check(ReferenceEquals(reloaded,Read(party,"HSDungeonSnapshot")),"Serialized snapshot reset on same-region reload");
}
var synthetic=Create(TypeOf("PartyData.ModIDMapList"));
Check((int)Call(partyType,null,"HSScaleOriginalID",synthetic,157)==157,"Empty native ID map lost identity fallback");
Call(synthetic.GetType(),synthetic,"Add",1902,6000);
Check((int)Call(partyType,null,"HSScaleOriginalID",synthetic,6000)==1902&&
      (int)Call(partyType,null,"HSScaleOriginalID",synthetic,1902)==-1,"Displaced original ID was mistaken for owned campaign content");
Enter(183);Enter(157);var stable=Read(party,"HSDungeonSnapshot");var originalRecord=Published("Monsters",Resolve("Monsters",1902));var originalText=Json(originalRecord);
var originalHero=Active()[0];Write(Read(originalHero,"Levels"),"Level",7);Call(originalHero.GetType(),originalHero,"RecalcStats");
var beforeLevel=SetupMonster(1902);Check(ReferenceEquals(stable,Read(party,"HSDungeonSnapshot"))&&Number(Read(beforeLevel,"_data"),"Level")==5,"Ordinary level-up changed entry strength");
int stableHP=Number(Read(beforeLevel,"Stats"),"HP");Call(beforeLevel.GetType(),beforeLevel,"HSApplyDungeonScale");Call(beforeLevel.GetType(),beforeLevel,"RecalcStats");
Check(Number(Read(beforeLevel,"Stats"),"HP")==stableHP&&Json(originalRecord)==originalText,"Recalculation compounded scaling or mutated source data");
var strongParty=Active();var strongIds=ActiveIds().ToArray();
var weakHero=NewHero(4,1,-1);
var swappedSlots=Records(party,"Members");swappedSlots.SetValue(weakHero,0);
for(int slot=1;slot<4;slot++){var unused=Create(TypeOf("Battle.BattlerMember"));Write(unused,"IsPresent",false);swappedSlots.SetValue(unused,slot);}
Write(party,"HSActiveHeroIds",new[]{24,-1,-1,-1});Enter(157);var weak=SetupMonster(1902);
Check(((int[])Read(party,"HSDungeonSnapshot"))[2]==1&&Number(Read(weak,"_data"),"Level")==1,"Swapping to weak heroes left an old strong snapshot");
var nativeSlots=Records(party,"Members");for(int slot=0;slot<4;slot++)nativeSlots.SetValue(strongParty[slot],slot);Write(party,"HSActiveHeroIds",strongIds);
Enter(157);var strongAgain=SetupMonster(1902);
Check(((int[])Read(party,"HSDungeonSnapshot"))[2]==4&&Number(Read(strongAgain,"_data"),"Level")>=5,"Swapping back retained the weak-party budget");
Enter(183);Enter(157);Check(!ReferenceEquals(stable,Read(party,"HSDungeonSnapshot")),"Leaving and reentering failed to refresh entry strength");
// The selected difficulty must remain meaningful after safety calibration.
var difficultyControl=new List<object>();
foreach(string name in new[]{"Easy","Normal","Hard"}) {
 Write(party,"Difficulty",Rows(manager,"Difficulties").Single(row=>(string)Read(row,"Name")==name));
 Party(0,12,4,1);Enter(183);Enter(157);var foe=SetupMonster(1902);
 difficultyControl.Add(new{name,hp=Number(Read(foe,"Stats"),"HP"),damage=Damage(foe,Active()[0],Ability(0)),rate=Number(foe,"HSDungeonDamageRate")});
}
int Control(int index,string name)=>(int)difficultyControl[index].GetType().GetProperty(name).GetValue(difficultyControl[index]);
Check(Control(0,"damage")<Control(1,"damage")&&Control(1,"damage")<Control(2,"damage"),"Scaling erased Easy/Normal/Hard outgoing damage ordering");
Write(party,"Difficulty",normal);
Party(0,12,4,1);Enter(183);Enter(157);var tutorial=SetupMonster(4600);
Check(ReferenceEquals(Read(tutorial,"_data"),Published("Monsters",Resolve("Monsters",4600)))&&Number(tutorial,"HSDungeonDamageRate")==0,"Starter cave was scaled");
var modsCollection=Read(party,"Mods");var modHeaders=Read(modsCollection,"_mods");Write(modsCollection,"_mods",Create(modHeaders.GetType()));
var stockControl=SetupMonster(1902);Check(ReferenceEquals(Read(stockControl,"_data"),originalRecord)&&Number(stockControl,"HSDungeonDamageRate")==0,"Disabled campaign changed native monster data");
Write(modsCollection,"_mods",modHeaders);
Console.WriteLine("PASS actual SetBiome identity slots, inner-room/reload stability, level-up stability, safe bidirectional party swaps, source immutability, tutorial/stock exclusion and difficulty ordering");
string[] victoryFlags={"THS_BOSS_VEYRA","THS_BOSS_KORVANE","THS_BOSS_MOURNWAKE","THS_BOSS_AZRAKAR","THS_BOSS_SEREPHOS","THS_BOSS_EIDRA","THS_BOSS_NAMARIS","THS_BOSS_THRENODY"};
void ClearVictories(){var variables=Read(party,"EntityVariables");foreach(var key in victoryFlags)Call(variables.GetType(),variables,"SetGlobalFlag",key,false);}
int[] Award(object[] foes) {
 int leaderXp=0,leaderJp=0,index=0;
 foreach(var hero in Active()) {
  int xp=foes.Sum(foe=>(int)Call(calculator,null,"CalculateExpReward",hero,foe,foes.Length));
  int jp=foes.Sum(foe=>(int)Call(calculator,null,"CalculateJPReward",hero,foe,foes.Length));
  if(index++==0){leaderXp=xp;leaderJp=jp;}
  Call(TypeOf("Battle.BattlerMember"),null,"HSAwardOwnJobJP",Read(hero,"JP"),Read(hero,"Job"),jp,hero);
  Call(Read(hero,"Levels").GetType(),Read(hero,"Levels"),"CollectExp",xp,hero);
 }
 return new[]{leaderXp,leaderJp};
}
var trajectories=new List<object>();
foreach(int groups in new[]{0,2,4,8,12})for(int first=0;first<8;first++) {
 Party(0,1,4,0);ClearVictories();int gold=175;var entries=new List<int>();var regionGold=new List<int>();var stages=new List<object>();
 for(int stage=0;stage<8;stage++) {
   int realm=(first+stage)%8;Enter(183);Enter(dungeonBiomes[realm]);entries.Add(Number(Read(Active()[0],"Levels"),"Level"));int earned=0,xpEarned=0,jpEarned=0;
   for(int group=0;group<groups;group++) {
     var foes=new[]{SetupMonster(1900+10*realm),SetupMonster(1901+10*realm)};
     earned+=foes.Sum(foe=>Number(foe,"Money"));var reward=Award(foes);xpEarned+=reward[0];jpEarned+=reward[1];
   }
   int preBossLevel=Number(Read(Active()[0],"Levels"),"Level");
   var bossFoe=SetupMonster(1902+10*realm);int bossLevel=Number(Read(bossFoe,"_data"),"Level"),bossHp=Number(Read(bossFoe,"Stats"),"HP");
   var bossTrials=new List<object>();
   for(int seed=0;seed<8;seed++)bossTrials.Add(Simulate(new[]{bossFoe},1701+seed*7919,seed==7));
   earned+=Number(bossFoe,"Money");var bossReward=Award(new[]{bossFoe});xpEarned+=bossReward[0];jpEarned+=bossReward[1];
   stages.Add(new{stage,realm,entry_level=entries.Last(),pre_boss_level=preBossLevel,boss_snapshot_level=bossLevel,boss_hp=bossHp,leader_xp=xpEarned,leader_jp=jpEarned,boss_leader_xp=bossReward[0],boss_leader_jp=bossReward[1],boss_trials=bossTrials});
   var variables=Read(party,"EntityVariables");Call(variables.GetType(),variables,"SetGlobalFlag",victoryFlags[realm],true);
   gold+=earned;regionGold.Add(earned);
 }
 int finalLevel=Number(Read(Active()[0],"Levels"),"Level");
 int finalJp=(int)Call(Read(Active()[0],"JP").GetType(),Read(Active()[0],"JP"),"GetTotalJP",Read(Active()[0],"Job"));
 trajectories.Add(new{groups,first,entry_levels=entries,final_level=finalLevel,jp=finalJp,gold,region_gold=regionGold,exceeds_previous_level17_bound=finalLevel>17,stages});
 Check(finalLevel>=(groups==0?9:10),"Eight-region native reward trajectory stagnates");
 // Preserve the established low-density bound; higher-density routes are measured
 // against it rather than silently treating their extra levels as a tuned target.
 if(groups<=4)Check(finalLevel<=17,"Established low-density trajectory overlevels");
}
Console.WriteLine("PASS40 actual-native reward trajectories: eight first regions x0/2/4/8/12 normal groups, including mount-enabled encounter avoidance, native EXP/JP collectors");
Party(0,12,4,1);ClearVictories();Enter(183);Enter(157);var fullReward=SetupMonster(1900);
var firstReward=new[]{Number(fullReward,"Exp"),Number(fullReward,"JP"),Number(fullReward,"Money")};
var repeatVariables=Read(party,"EntityVariables");Call(repeatVariables.GetType(),repeatVariables,"SetGlobalFlag",victoryFlags[0],true);
var repeatFoe=SetupMonster(1900);var repeatReward=new[]{Number(repeatFoe,"Exp"),Number(repeatFoe,"JP"),Number(repeatFoe,"Money")};
Check(repeatReward.Zip(firstReward,(a,b)=>a<=Math.Max(1,b/4)).All(x=>x),"Cleared-region replay rewards were not bounded");ClearVictories();
// Actual native spark assessment uses effective encounter levels, not old data.
var sparkTextureField=Field(TypeOf("Field.CField"),"SPARK_TEX");var sparkTextures=Array.CreateInstance(sparkTextureField.FieldType.GetElementType(),2);
for(int i=0;i<2;i++)sparkTextures.SetValue(Array.CreateInstance(sparkTextureField.FieldType.GetElementType().GetElementType(),5),i);sparkTextureField.SetValue(null,sparkTextures);
int Threat(int troopId) {
 var spark=FormatterServices.GetUninitializedObject(TypeOf("Field.Entity.EntitySpark"));
 var pages=Array.CreateInstance(TypeOf("SangEntity.SangEntitySparkTroopPage"),1);var page=Activator.CreateInstance(pages.GetType().GetElementType());
 Write(page,"TroopID",Resolve("Troops",troopId));pages.SetValue(page,0);Write(spark,"_troopPages",pages);
 var sparkData=Create(TypeOf("SangData.SangSpark"));Write(sparkData,"Name","Threat fixture");Write(spark,"_data",sparkData);
 Call(spark.GetType(),spark,"RefreshDifficultyRating");return Number(spark,"_difficultyRating");
}
Party(0,22,4,3);Enter(175);Check(Threat(1900)==2&&Threat(1901)==2,"Outdoor threat colors use stale authored levels");
Enter(157);Check(Threat(1900)==2,"Dungeon threat colors disagree with the entry snapshot");
Check(Threat(4600)==0,"Tutorial threat assessment changed");
Console.WriteLine("PASS native spark threat assessment follows scaled campaign levels and preserves tutorial coloring");
var results=new List<object>();var failures=new List<string>();
for(int job=0;job<24;job++)foreach(int count in new[]{3,4})foreach(int level in new[]{1,5,12,22})foreach(int tier in new[]{-1,0,level>=15?3:level>=11?2:level>=5?1:0}.Distinct()) {
 Party(job,level,count,tier);
 for(int realm=0;realm<8;realm++) {
   Enter(183);Enter(dungeonBiomes[realm]);int id=1902+10*realm;var foe=SetupMonster(id);TroopActors(new[]{foe});
   int hp=Number(Read(foe,"Stats"),"HP");int xp=Number(foe,"Exp");
   Check(Number(Read(foe,"_data"),"Level")==level,"Entry snapshot did not use active level");
   Check(xp==((int[])Field(TypeOf("PartyData.CParty"),"EXP_REQ").GetValue(null))[level],"Main boss reward is not normalized to native level gap");
   for(int seed=0;seed<8;seed++) {
     var result=Simulate(new[]{foe},1701+seed*7919,seed==7);results.Add(new{job,count,level,tier,realm,id,hp,xp,result});
     bool win=(bool)result.GetType().GetProperty("win").GetValue(result);
     if(!win&&failures.Count<100)failures.Add($"job{job}/party{count}/L{level}/gear{tier}/realm{realm}/seed{seed}");
   }
 }
}
var ordinaryResults=new List<object>();
int Property(object row,string name)=>(int)row.GetType().GetProperty(name).GetValue(row);
string GearKey(object row)=>string.Join(":",new[]{"job","count","level","realm"}.Select(name=>Property(row,name)));
var basicHp=results.Where(row=>Property(row,"tier")==0).GroupBy(GearKey).ToDictionary(group=>group.Key,group=>Property(group.First(),"hp"));
double maxGearHpRatio=results.Where(row=>Property(row,"tier")>0).Max(row=>(double)Property(row,"hp")/basicHp[GearKey(row)]);
Check(maxGearHpRatio<=1.25,"Advanced gear increased same-level/class boss HP by more than25percent");
foreach(int job in new[]{0,4,5,11,17,23})foreach(int count in new[]{3,4})foreach(int level in new[]{1,5,12,22})foreach(int tier in new[]{-1,level>=15?3:level>=11?2:level>=5?1:0}) {
 Party(job,level,count,tier);ClearVictories();
 for(int realm=0;realm<8;realm++)foreach(bool outdoor in new[]{false,true}) {
  Enter(183);Enter(outdoor?175:dungeonBiomes[realm]);int startId=outdoor?2120+2*realm:1900+10*realm;
  var foes=new[]{SetupMonster(startId),SetupMonster(startId+1)};
  var result=Simulate(foes,1701,false);ordinaryResults.Add(new{job,count,level,tier,realm,outdoor,result});
  if(!(bool)result.GetType().GetProperty("win").GetValue(result))failures.Add($"ordinary job{job}/party{count}/L{level}/gear{tier}/realm{realm}/outdoor{outdoor}");
 }
}
var finaleResults=new List<object>();var finaleAbilities=new HashSet<int>();
for(int job=0;job<24;job++)foreach(int count in new[]{3,4})foreach(int level in new[]{9,10,14,18})foreach(int tier in new[]{0,level>=15?3:level>=11?2:1}) {
 Party(job,level,count,tier);Enter(183);Enter(184);var foe=SetupMonster(1990);
 for(int seed=0;seed<4;seed++) {
  var result=Simulate(new[]{foe},1701+seed*7919);finaleResults.Add(new{job,count,level,tier,result});
  foreach(int id in (List<int>)result.GetType().GetProperty("enemy_abilities").GetValue(result))finaleAbilities.Add(id);
  if(!(bool)result.GetType().GetProperty("win").GetValue(result))failures.Add($"finale job{job}/party{count}/L{level}/gear{tier}/seed{seed}");
 }
}
Check(finaleAbilities.Contains(Resolve("Abilities",1988))&&finaleAbilities.Contains(Resolve("Abilities",1989)),"Finale phases were scaled out of the actual native AI selection");
var soloResults=new List<object>();
foreach(int job in new[]{0,4,5,11,23})foreach(int level in new[]{1,12})foreach(int tier in new[]{-1,0,2}.Distinct()) {
 Party(job,level,1,tier);Enter(183);Enter(157);var result=Simulate(new[]{SetupMonster(1902)},1701);soloResults.Add(new{job,level,tier,result});
}
// Native publication must preserve the basic-cache policy without changing the
// advanced finale caches or scripted victory rewards.
var regionalCacheBiomes = Enumerable.Range(150, 8).Concat(Enumerable.Range(159, 24)).ToHashSet();
var cachePolicyChecks = new List<object>();
foreach (var source in Rows(authored, "Entities")) {
 var loot=Read(source,"TreasureData");
 if(loot==null || !regionalCacheBiomes.Contains(Number(source,"BiomeID")))continue;
 int kind=Number(loot,"LootType"), value=Number(loot,"LootValue");
 if(kind==2 && value>=1820 && value<=1898) {
  Check(value<=1838,"Regional cache retained advanced Concord gear: "+Number(source,"ID"));
  var published=Published("Equipment",Resolve("Equipment",value));
  Check(Number(published,"Level")==1,"Published basic cache equipment has advanced native level");
  cachePolicyChecks.Add(new{entity=Number(source,"ID"),item=value,name=Read(published,"Name")});
 }
 if(kind==1)Check(value!=1803 && value!=1804,"Regional cache retained advanced HP/MP supply");
}
Check(cachePolicyChecks.Count==64,"Expected64 regional basic equipment cache records");
Console.WriteLine("PASS native cache policy:64 basic Concord equipment caches; no advanced regional HP/MP supply caches");
// Bounded wallet replay. Shopping occurs only in Lantern Court initially and
// each newly cleared region's town. No remote refills or paid HQ construction.
var walletResults=new List<object>();
string[] realmNames={"Thornwake","Glasswind","Duskwater","Emberfall","Astravale","Gloamfen","Sunchasm","Bellsunder"};
foreach(int groups in new[]{3,8,12})foreach(int lead in new[]{0,4,5,11,17,23})foreach(int first in new[]{0,3,6}) {
 Party(lead,1,4,-1);ClearVictories();int gold=175,tonics=2,salts=0,purchases=0,sales=0,healingSpent=0,freeGear=0,restReturns=0,battleWipes=0;
 var pendingSales=new List<object>();var gearLedger=new List<object>();var walletEntries=new List<object>();
 int TonicPrice=Number(Published("Items",Resolve("Items",1800)),"Cost"),SaltPrice=Number(Published("Items",Resolve("Items",1802)),"Cost");
 int GearId(int kind,int tier)=>1820+tier*20+kind;
 int Preferred(object hero,int slot)=>Number(Read(hero,"Job"),slot==0?"PreferredHandAType":"PreferredBodyType");
 bool Usable(object hero,int kind)=>Rows(Read(hero,"Job"),"EquipmentTypes").Select(Convert.ToInt32).Contains(kind);
 void Equip(object hero,int slot,object item,bool bought) {
   var equipment=Records(hero,"Equipment");var old=equipment.GetValue(slot);
   if(old!=null)pendingSales.Add(old);equipment.SetValue(item,slot);Call(hero.GetType(),hero,"RecalcStats");
   gearLedger.Add(new{job=Number(Read(hero,"Job"),"ID"),slot,name=Read(item,"Name"),cost=bought?Number(item,"Cost"):0,free=!bought});
 }
 void Shop(bool initial) {
   foreach(var item in pendingSales){int amount=Number(item,"Cost")/2;gold+=amount;sales+=amount;}pendingSales.Clear();
   if(initial)foreach(var hero in Active())foreach(int slot in new[]{0,3}) {
      int kind=Preferred(hero,slot);if(kind<0||kind>18||!Usable(hero,kind))continue;
      var item=Published("Equipment",Resolve("Equipment",GearId(kind,0)));int price=Number(item,"Cost");
      Check(gold>=price,"Four-member starter weapon/body budget exceeds starting funds");gold-=price;purchases+=price;Equip(hero,slot,item,true);
   }
   int desired=Number(Read(Active()[0],"Levels"),"Level")>=15?3:Number(Read(Active()[0],"Levels"),"Level")>=11?2:Number(Read(Active()[0],"Levels"),"Level")>=5?1:0;
   if(!initial&&desired>0)foreach(int slot in new[]{0,3}) {
      foreach(var hero in Active().OrderBy(h=>{var item=Records(h,"Equipment").GetValue(slot);return item==null?0:Number(item,"Level");})) {
       int kind=Preferred(hero,slot);if(kind<0||kind>18||!Usable(hero,kind))continue;
       var item=Published("Equipment",Resolve("Equipment",GearId(kind,desired)));var old=Records(hero,"Equipment").GetValue(slot);
       if(old!=null&&Number(old,"Level")>=Number(item,"Level"))continue;
       int price=Number(item,"Cost"),resale=old==null?0:Number(old,"Cost")/2;
       if(gold+resale<price+TonicPrice*6+SaltPrice)break;
       if(old!=null){gold+=resale;sales+=resale;Records(hero,"Equipment").SetValue(null,slot);}
       gold-=price;purchases+=price;Equip(hero,slot,item,true);break;
      }
   }
   while(tonics<6&&gold>=TonicPrice){gold-=TonicPrice;healingSpent+=TonicPrice;tonics++;}
   if(salts<1&&gold>=SaltPrice){gold-=SaltPrice;healingSpent+=SaltPrice;salts++;}
 }
 Shop(true);
 for(int stage=0;stage<8;stage++) {
   int realm=(first+stage)%8;Enter(183);foreach(var hero in Active())Call(hero.GetType(),hero,"RecoverAll"); // Existing free Gaia rest before each expedition.
   var fieldCacheRow=Rows(authored,"Entities").Single(row=>(string)Read(row,"Comments")==realmNames[realm]+" exploration cache 1");
   var cacheData=Read(fieldCacheRow,"TreasureData");var gift=Published("Equipment",Resolve("Equipment",Number(cacheData,"LootValue")));int kind=Number(gift,"EquipmentType");
   Check(Number(cacheData,"LootValue")>=1820 && Number(cacheData,"LootValue")<=1838 && Number(gift,"Level")==1,"Regional field cache must provide basic Concord gear before its local victory");
   int targetSlot=kind<11?0:kind>=15&&kind<=17?3:kind>=12&&kind<=14?2:kind==18?4:1;
   var receiver=Active().Where(h=>Usable(h,kind)).FirstOrDefault(h=>Records(h,"Equipment").GetValue(targetSlot)==null||Number(Records(h,"Equipment").GetValue(targetSlot),"Level")<Number(gift,"Level"));
   if(receiver!=null){Equip(receiver,targetSlot,gift,false);freeGear++;}
   Enter(dungeonBiomes[realm]);int entry=Number(Read(Active()[0],"Levels"),"Level"),restsBefore=restReturns;object bossTrace=null;
   for(int encounter=0;encounter<=groups;encounter++) {
      var foes=encounter==groups?new[]{SetupMonster(1902+10*realm)}:new[]{SetupMonster(1900+10*realm),SetupMonster(1901+10*realm)};
      var result=Simulate(foes,1701+stage*31+encounter,false,false,Math.Min(2,tonics));tonics-=(int)result.GetType().GetProperty("tonics").GetValue(result);
      if(!(bool)result.GetType().GetProperty("win").GetValue(result)) {
        battleWipes++;restReturns++;Enter(183);foreach(var hero in Active())Call(hero.GetType(),hero,"RecoverAll");Enter(dungeonBiomes[realm]);
        foes=encounter==groups?new[]{SetupMonster(1902+10*realm)}:new[]{SetupMonster(1900+10*realm),SetupMonster(1901+10*realm)};
        result=Simulate(foes,1702+stage*31+encounter,false,false,Math.Min(2,tonics));tonics-=(int)result.GetType().GetProperty("tonics").GetValue(result);
      }
      Check((bool)result.GetType().GetProperty("win").GetValue(result),"Bounded route could not recover without grinding");
      if(encounter==groups)bossTrace=new{pre_boss_level=Number(Read(Active()[0],"Levels"),"Level"),snapshot_level=Number(Read(foes[0],"_data"),"Level"),hp=Number(Read(foes[0],"Stats"),"HP"),result};
      gold+=foes.Sum(foe=>Number(foe,"Money"));Award(foes);
      foreach(var hero in Active()) {
        if(Number(hero,"HPCurrent")==0&&salts>0) {
          var reviveItem=Published("Items",Resolve("Items",1802));var ability=Published("Abilities",Number(reviveItem,"AbilityID"));
          int value=-Damage(Active().First(h=>Number(h,"HPCurrent")>0),hero,ability);Write(hero,"HPCurrent",Math.Max(1,value));salts--;
        }
        int maxHp=Number(Read(hero,"Stats"),"HP");
        while(Number(hero,"HPCurrent")>0&&Number(hero,"HPCurrent")<maxHp*3/4&&tonics>0) {
          var tonicItem=Published("Items",Resolve("Items",1800));var ability=Published("Abilities",Number(tonicItem,"AbilityID"));
          int value=-Damage(hero,hero,ability);Check(value>0,"Native field tonic has no healing");Write(hero,"HPCurrent",Math.Min(maxHp,Number(hero,"HPCurrent")+value));tonics--;
        }
      }
      if(Active().Any(h=>Number(h,"HPCurrent")==0)||Active().Any(h=>Number(h,"HPCurrent")<Number(Read(h,"Stats"),"HP")/3)) {
        restReturns++;Enter(183);foreach(var hero in Active())Call(hero.GetType(),hero,"RecoverAll");Enter(dungeonBiomes[realm]);
      }
   }
   var variables=Read(party,"EntityVariables");Call(variables.GetType(),variables,"SetGlobalFlag",victoryFlags[realm],true);
   Enter(183);Shop(false);walletEntries.Add(new{realm,entry,gold,tonics,salts,purchases,healingSpent,restReturns,region_rest_returns=restReturns-restsBefore,boss=bossTrace});
 }
 walletResults.Add(new{groups,lead,first,final_level=Number(Read(Active()[0],"Levels"),"Level"),gold,purchases,sales,healingSpent,freeGear,restReturns,battleWipes,gearLedger,walletEntries});
 Check(gold>=0,"Modest starter/upgrades/recovery policy overspent its route wallet");
}
Check(trajectories.Count==40,"Expected40 reward trajectories");
Check(walletResults.Count==54,"Expected18 original plus36 expanded wallet routes");
// Corrected comparison: authored6single+2pair formations and separate8pair
// stress controls. Legal learned healing only; generic inventory ability284 is
// not a job battle command. Historical walletResults above remains unchanged.
void PartyJobs(int[] jobs) {
 var heroes=jobs.Select(j=>NewHero(j,1,-1)).ToArray();var slots=Records(party,"Members");for(int i=0;i<4;i++)slots.SetValue(heroes[i],i);
 var bank=Array.CreateInstance(TypeOf("Battle.BattlerMember"),25);var recruited=new bool[25];int[] ids={24,jobs[1],jobs[2],jobs[3]};
 for(int i=0;i<4;i++){bank.SetValue(heroes[i],ids[i]);recruited[ids[i]]=true;}
 Write(party,"HSRosterMembers",bank);Write(party,"HSRecruited",recruited);Write(party,"HSActiveHeroIds",ids);Write(party,"HSOriginHeroId",24);Write(party,"HSLeaderHeroId",24);Write(party,"HSDungeonSnapshot",null);
}
var correctedWalletResults=new List<object>();
foreach(bool stressPairs in new[]{false,true})foreach(string policy in new[]{"none","cleric","warlock"})foreach(int camps in new[]{0,1,2})foreach(int first in new[]{0,3,6}) {
 PartyJobs(policy=="cleric"?new[]{0,7,4,18}:policy=="warlock"?new[]{0,7,14,18}:new[]{0,7,6,18});ClearVictories();
 int gold=175,purchases=0,sales=0,healingSpent=0,campUses=0,retreats=0,wipes=0,tonicsUsed=0,brewUsed=0,dropsUsed=0,saltsUsed=0;casts=0;mpSpent=0;
 var stock=new Dictionary<int,int>{{1800,2},{1801,0},{1802,0},{1803,0},{1804,0}};var stages=new List<object>();
 int Price(int id)=>Number(Published("Items",Resolve("Items",id)),"Cost");
 int Capacity(int id)=>Number(Published("Items",Resolve("Items",id)),"MaxCapacity");
 void BuyTo(int id,int desired){desired=Math.Min(desired,Capacity(id));while(stock[id]<desired&&gold>=Price(id)){stock[id]++;gold-=Price(id);healingSpent+=Price(id);}}
 void Shop(bool initial) {
  int desired=Number(Read(Active()[0],"Levels"),"Level")>=15?3:Number(Read(Active()[0],"Levels"),"Level")>=11?2:Number(Read(Active()[0],"Levels"),"Level")>=5?1:0;
  foreach(int slot in new[]{0,3})foreach(var hero in Active()){
   var jd=Read(hero,"Job");int kind=Number(jd,slot==0?"PreferredHandAType":"PreferredBodyType");if(kind<0||kind>18)continue;
   if(!Rows(jd,"EquipmentTypes").Select(Convert.ToInt32).Contains(kind))continue;
   var item=Published("Equipment",Resolve("Equipment",1820+desired*20+kind));var eq=Records(hero,"Equipment");var old=eq.GetValue(slot);if(old!=null&&Number(old,"Level")>=Number(item,"Level"))continue;
   int price=Number(item,"Cost"),refund=old==null?0:Number(old,"Cost")/2;
   int reserve=initial?0:Price(1800)*12+Price(1802)+(policy=="none"?0:Price(1801)*2);
   if(gold+refund<price+reserve)continue;
   gold+=refund;sales+=refund;gold-=price;purchases+=price;eq.SetValue(item,slot);Call(hero.GetType(),hero,"RecalcStats");if(!initial)break;
  }
  BuyTo(1800,12);BuyTo(1802,1);if(policy!="none")BuyTo(1801,2);
  if(!initial&&Number(Read(Active()[0],"Levels"),"Level")>=5)BuyTo(1803,2);
 }
 bool UseFieldItem(int id,object target){if(stock[id]<=0)return false;var item=Published("Items",Resolve("Items",id));var ability=Published("Abilities",Number(item,"AbilityID"));
  if(id==1802){int heal=-Damage(Active().First(h=>Number(h,"HPCurrent")>0),target,ability);Write(target,"HPCurrent",Math.Max(1,heal));saltsUsed++;}
  else {Call(target.GetType(),target,"ApplyDamage",Damage(target,target,ability),Read(ability,"Attribute"),false);if(id==1800)tonicsUsed++;if(id==1801)dropsUsed++;if(id==1803)brewUsed++;}
  stock[id]--;return true;
 }
 void FieldRecover(double threshold){
  foreach(var hero in Active())if(Number(hero,"HPCurrent")==0)UseFieldItem(1802,hero);
  foreach(var caster in Active())if(HealAbility(caster)!=null){
   if(Number(caster,"MPCurrent")<8&&stock[1801]>0)UseFieldItem(1801,caster);
   while(TryCastHeal(caster,Active(),threshold,true)){}
  }
  foreach(var hero in Active())while(Number(hero,"HPCurrent")>0&&Number(hero,"HPCurrent")<Number(Read(hero,"Stats"),"HP")*threshold){
   int missing=Number(Read(hero,"Stats"),"HP")-Number(hero,"HPCurrent");if(missing>=150&&UseFieldItem(1803,hero))continue;if(!UseFieldItem(1800,hero))break;
  }
 }
 Shop(true);bool complete=true;
 for(int stage=0;stage<8;stage++){
  int realm=(first+stage)%8;Enter(183);foreach(var hero in Active())Call(hero.GetType(),hero,"RecoverAll");Enter(dungeonBiomes[realm]);
  int entry=Number(Read(Active()[0],"Levels"),"Level"),income=0,beforeSpent=healingSpent,beforeCasts=casts,beforeTonic=tonicsUsed,beforeBrew=brewUsed,beforeDrop=dropsUsed,beforeCamp=campUses;bool stageWon=true;var fights=new List<object>();
  // Full exploration walk0-1-2-3-7-6-5-4camp-8-9-10camp-11boss.
  int[] encounterOrder={0,1,2,5,4,3,6,7};
  for(int fight=0;fight<=8;fight++){
   if(fight==6&&camps==2||fight==8&&camps>=1){foreach(var hero in Active())Call(hero.GetType(),hero,"RecoverAll");campUses++;}
   bool boss=fight==8;bool pair=!boss&&(stressPairs||encounterOrder[fight]%4==3);
   if(boss)FieldRecover(.85);
   var foes=boss?new[]{SetupMonster(1902+realm*10)}:pair?new[]{SetupMonster(1900+realm*10),SetupMonster(1901+realm*10)}:new[]{SetupMonster(1900+realm*10)};
   var result=Simulate(foes,1701+stage*31+fight,false,false,0,policy!="none");bool won=(bool)result.GetType().GetProperty("win").GetValue(result);
   fights.Add(new{fight,boss,monsters=foes.Length,won,damage=(int)result.GetType().GetProperty("damage_taken").GetValue(result),actions=(int)result.GetType().GetProperty("actions").GetValue(result)});
   if(!won){wipes++;stageWon=false;complete=false;break;}
   int earned=foes.Sum(f=>Number(f,"Money"));gold+=earned;income+=earned;Award(foes);
   bool campNext=fight==5&&camps==2||fight==7&&camps>=1;
   if(!boss&&!campNext)FieldRecover(.65);
   if(!boss&&!campNext&&Active().Any(h=>Number(h,"HPCurrent")==0||Number(h,"HPCurrent")<Number(Read(h,"Stats"),"HP")/3))retreats++;
  }
  stages.Add(new{stage,realm,entry_level=entry,won=stageWon,income,gold,tonics_used=tonicsUsed-beforeTonic,deepbrews_used=brewUsed-beforeBrew,aether_drops_used=dropsUsed-beforeDrop,healing_casts=casts-beforeCasts,camps_used=campUses-beforeCamp,healing_stock=stock.Select(kv=>new{id=kv.Key,count=kv.Value}).ToArray(),fights});
  if(!stageWon)break;
  Call(Read(party,"EntityVariables").GetType(),Read(party,"EntityVariables"),"SetGlobalFlag",victoryFlags[realm],true);Enter(183);Shop(false);
 }
 correctedWalletResults.Add(new{stress_pairs=stressPairs,policy,camps,first,complete,final_level=Number(Read(Active()[0],"Levels"),"Level"),gold,purchases,sales,healingSpent,campUses,low_hp_or_ko_warnings=retreats,wipes,tonicsUsed,brewUsed,dropsUsed,saltsUsed,healingCasts=casts,mpSpent,stages});
 Console.WriteLine("route "+correctedWalletResults.Count+" pairs="+stressPairs+" "+policy+" camps="+camps+" first="+first+" complete="+complete+" healGold="+healingSpent+" tonic="+tonicsUsed+" cast="+casts);
}
Check(correctedWalletResults.Count==54,"Corrected recovery comparison lost policy/order coverage");
var correctedRecoveryLimitations="Native creator/Normal scaling/AI/rolls/HP+MP ApplyDamage/SpendAbilityCost/EXP/JP with inherited bounded scheduler and selected skip effects. Original33792 matrix and historical54wallets retained unchanged, including their abstract generic-tonic battle allowance; those legacy cases do not prove player command availability. Corrected model uses no generic inventory potion casts in battle: learnedJP0ClericCure/WarlockHeal only; field inventory recovery between fights. Three representative compositions/three order rotations/one seed family, not anyparty/live proof. Field revival uses native magnitude/manualHP, not complete KO/status lifecycle. Stockcap12; one salt/twoMPdrops/twoDeepbrews when unlocked; maximumone weapon/bodyupgrade per cleared-town visit after recoveryreserve. No quest/cache gold or loot credited. Actualnewformation pattern6single+2pair; 8pairs separate stress. Full-exploration modeledpath meets midcampRoom4after6ordinary fights and prebossRoom10after8; hypothetical0/1/2camp policies use each once, not unlimited backtracking. FreeHQonlybetween expeditions; no forced mid-expeditionreturn or snapshotrefresh. Basic attacks except healing, so offensiveMPconsumption, diverse status/DOT/reaction tactics and player timing remain unmodeled.";

Check(results.Count==33792,"Combat matrix lost coverage");
File.WriteAllText(outputPath,output.Serialize(new{cases=results.Count,failures,difficultyControl,trajectories,firstReward,repeatReward,maxGearHpRatio,results,ordinaryResults,finaleResults,soloResults,walletResults,correctedWalletResults,correctedRecoveryLimitations,cachePolicyChecks,limitations="Actual native creator, monster Setup, AI choice/condition selection, damage/hit/variance/roll/initiative helpers. Scheduler and selected disable skips are a fixture; DOT/status/reaction/controller lifecycle is not complete gameplay. Reward trajectories freeze dungeon entry scaling, award leader XP/JP through native collectors, and sample eight fully recovered basic-attack boss trials per stage. Higher-density levels above the previous17 bound are reported as findings, not silently blessed as a tuned target. Wallet retains18 original3-group routes and adds36 at8/12 groups; no remote purchases, equips one basic Concord field1 cache per region, buys weapon/body starter gear and at most one useful weapon/body upgrade per cleared town. Free-Gaia rest retraces assume passed enemies can be avoided; their walking time and respawn fights are not replayed. No quest/cache gold is credited. The unarmed safety exception can reduce boss HP more sharply than ordinary basic-to-advanced gear adjustments; solo is informational challenge only."}));
Console.WriteLine("Native dungeon sweep cases="+results.Count+" failures="+failures.Count);
Check(failures.Count==0,"Native dungeon balance fixture failures: "+string.Join(",",failures.Take(6)));
