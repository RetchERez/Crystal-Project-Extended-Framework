using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

if (args.Length != 3)
    throw new ArgumentException("Usage: NativeTutorialBalance <game exe> <mod JSON path> <output JSON path>");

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
// Optional, explicitly recorded, scratch-only parameter sweep. Never writes authored JSON.
var serializer=new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength=int.MaxValue };
string tuningPath=Environment.GetEnvironmentVariable("HOLLOW_STAR_BALANCE_TUNING");
var tuning=string.IsNullOrEmpty(tuningPath)?null:serializer.Deserialize<Dictionary<string,int>>(File.ReadAllText(tuningPath));
if(tuning!=null) foreach(var pair in tuning) {
 var parts=pair.Key.Split('_');
 if(parts.Length==2 && int.TryParse(parts[0],out int id))
   Write(Published("Monsters",Resolve("Monsters",id)),parts[1],pair.Value);
}
object[] Troop(int id) {
 var rows=Rows(Published("Troops",Resolve("Troops",id)),"Members").ToArray();
 if(tuning!=null && id==4601 && tuning.TryGetValue("second_count",out int count))
   rows=Enumerable.Repeat(rows[0],count).ToArray();
 Check(rows.Length>0,"Empty tutorial troop "+id);
 Check(rows.All(row=>!(bool)Read(row,"BeginBattleDead")),"Dead tutorial troop member");
 return rows.Select(row=> {
   int runtimeId=Number(row,"MonsterID");
   var original=Rows(authored,"Monsters").Single(m=>Resolve("Monsters",Number(m,"ID"))==runtimeId);
   return Monster(Number(original,"ID"));
 }).ToArray();
}
var troops=new[]{Troop(4600),Troop(4601)};
var attack=Published("Abilities",0);
foreach(var foe in troops.SelectMany(t=>t)) {
 var data=Read(foe,"_data");
 Check(Number(data,"Level")==1 && !((bool)Read(data,"IsBoss")),"Tutorial must remain level-one ordinary opponents");
 Check(Rows(data,"Actions").Count()==1 && Rows(data,"Actions").All(a=>Number(a,"AbilityID")==0),"Tutorial AI must only Attack");
}
object Damage(object user,object target,object ability) => Call(calculator,null,"CalculateDamage",user,target,ability,false);
int Hit(object user,object target,object ability) => Number(Call(calculator,null,"CalculateHitChance",user,target,ability),"HitChance");
int Crit(object user,object target,object ability) => Number(Call(calculator,null,"CalculateCritChance",user,target,ability),"CritChance");
int Bound(object user,object target,object ability,bool maximum,bool impossibleCrit=false) {
 int value=Number(Call(calculator,null,"CalculateDamage",user,target,ability,maximum && (impossibleCrit || Crit(user,target,ability)>0)),"Damage");
 int variance=(int)Call(calculator,null,"CalculateVariance",value,user,target,ability);
 return Math.Max(1,value+(maximum?variance:-variance));
}
var resolver=TypeOf("Battle.RollResolver");
int Roll(object user,object target,object ability) {
 if(!(bool)Call(resolver,null,"ResolveHit",Hit(user,target,ability),user,target))return 0;
 bool critical=(bool)Call(resolver,null,"ResolveCrit",Crit(user,target,ability),user,target);
 return Number(Call(resolver,null,"ResolveDamage",critical,user,target,ability),"Damage");
}
int NextTT(object actor,object ability) {
 var turn=Read(actor,"Turn"); Write(turn,"Ability",ability);
 return Math.Max(1,(int)Call(TypeOf("Battle.HTurn"),null,"GetNextTurnTT",actor,turn,false));
}
var tonic=Published("Items",Resolve("Items",1800));
var tonicAbility=Published("Abilities",Number(tonic,"AbilityID"));
foreach(int itemId in new[]{1800,1801}) {
 var inventory=Read(party,"Items");
 Call(inventory.GetType(),inventory,"Add",Published("Items",Resolve("Items",itemId)),2);
}
Check((bool)Call(TypeOf("SangData.HItem"),null,"CanUseItemAbility",tonic,tonicAbility),"Crate tonic not usable through native item rules");
Check(!(bool)Call(TypeOf("SangData.HAbility"),null,"IsForFieldOnly",tonicAbility),"Crate tonic field-only");

// Fixed neutral start uses the native BattleStart timing formula. Adverse starts
// allow every enemy one full attack before the first player action, then normal TT.
// Basic-only and tonic-only arithmetic intentionally exclude skill/status/reaction AI.
FightResult Simulate(object hero,object[] enemies,int seed,bool adverse,int tonicBudget,bool enemyFirst,bool splitTargets,int startingHP=-1,bool impossibleCrit=false) {
 Static("GameSystem","Random",new Random(seed));
 Call(hero.GetType(),hero,"RecoverAll");
 foreach(var foe in enemies)Call(foe.GetType(),foe,"RecoverAll");
 int maxHP=Number(Read(hero,"Stats"),"HP");
 if(startingHP>=0)Write(hero,"HPCurrent",startingHP);
 var basic=Call(hero.GetType(),hero,"get_BasicAttack");
 var times=new int[enemies.Length+1];
 var actors=new[]{hero}.Concat(enemies).ToArray();
 for(int i=0;i<times.Length;i++) {
   var stats=Read(actors[i],"Stats");
   times[i]=Math.Max(0,Number(stats,"TT")+Number(stats,"TTAtBattleStart"));
 }
 if(enemyFirst) { times[0]=NextTT(hero,basic); for(int i=1;i<times.Length;i++)times[i]=0; }
 int hp=startingHP<0?maxHP:startingHP,minimumHP=hp,actions=0,enemyActions=0,tonics=0,elapsed=0,damageTaken=0,lastTarget=-1;
 int initialHP=hp;
 int burst=enemies.Sum(foe=>Bound(foe,hero,attack,true,impossibleCrit));
 while(hp>0 && enemies.Any(foe=>Number(foe,"HPCurrent")>0) && actions<100 && enemyActions<400) {
   int chosen=-1;
   for(int i=0;i<times.Length;i++) {
     if(i>0 && Number(actors[i],"HPCurrent")<=0)continue;
     if(chosen<0 || times[i]<times[chosen] || (times[i]==times[chosen] && enemyFirst && i>chosen))chosen=i;
   }
   elapsed=times[chosen];
   if(chosen==0) {
     actions++;
     if(tonics<tonicBudget && hp<=burst*2 && hp<maxHP) {
       int healing=-Number(Damage(hero,hero,tonicAbility),"Damage");
       Check(healing>0,"Tonic has no positive healing");
       hp=Math.Min(maxHP,hp+healing); Write(hero,"HPCurrent",hp);tonics++;
       times[0]+=NextTT(hero,tonicAbility);
     } else {
       int target=Array.FindIndex(enemies,foe=>Number(foe,"HPCurrent")>0);
       if(splitTargets) {
         int alternative=Array.FindIndex(enemies,lastTarget+1,foe=>Number(foe,"HPCurrent")>0);
         if(alternative>=0)target=alternative;
       }
       lastTarget=target;
       var foe=enemies[target];
       int damage=adverse?Bound(hero,foe,basic,false):Roll(hero,foe,basic);
       Write(foe,"HPCurrent",Math.Max(0,Number(foe,"HPCurrent")-damage));
       times[0]+=NextTT(hero,basic);
     }
   } else {
     var foe=actors[chosen];
     int damage=adverse?Bound(foe,hero,attack,true,impossibleCrit):Roll(foe,hero,attack);
     hp=Math.Max(0,hp-damage); Write(hero,"HPCurrent",hp); damageTaken+=damage;
     minimumHP=Math.Min(minimumHP,hp); enemyActions++;
     times[chosen]+=NextTT(foe,attack);
   }
 }
 return new FightResult { seed=seed,adverse=adverse,enemy_first=enemyFirst,split_targets=splitTargets,
   victory=hp>0 && enemies.All(foe=>Number(foe,"HPCurrent")<=0),hero_actions=actions,enemy_actions=enemyActions,
   tonics=tonics,tonic_budget=tonicBudget,remaining_hp=hp,minimum_hp=minimumHP,initial_hp=initialHP,max_hp=maxHP,damage_taken=damageTaken,elapsed_tt=elapsed };
}
object NewHero(int gender,int job) {
 var variables=Read(party,"EntityVariables"); Call(variables.GetType(),variables,"SetGlobalNumber","HS_PlayerGender",gender);
 ((Array)Read(party,"HSRosterMembers")).SetValue(null,24); ((bool[])Read(party,"HSRecruited"))[24]=false;
 Write(party,"HSOriginHeroId",-1); Write(party,"HSLeaderHeroId",-1);
 Check((bool)Call(partyType,party,"HSCreatePlayer",job,"Balance Hero"),"Native creator failed job "+job);
 var hero=((Array)Read(party,"HSRosterMembers")).GetValue(24);
 Check(((int[])Read(party,"HSActiveHeroIds")).Count(id=>id>=0)==1,"Tutorial requires sole active protagonist");
 return hero;
}
var heroes=new List<object>(); var gateFailures=new List<string>();
var appearanceBaselines=new Dictionary<int,string>();
var firstAdverse=new List<FightResult>();var secondAdverse=new List<FightResult>();
var seeds=Enumerable.Range(0,64).Select(i=>1701+i*7919).ToArray();
for(int gender=0;gender<2;gender++) for(int job=0;job<24;job++) {
 var hero=NewHero(gender,job);var stats=Read(hero,"Stats");var nativeJob=Read(hero,"Job");
 Check(Number(Read(hero,"Gender"),"ID")==gender,"Native creator ignored selected appearance");
 Check(Number(nativeJob,"ID")==job,"Native creator ignored selected job");
 var equipment=((Array)Read(hero,"Equipment")).Cast<object>().Select(row=>row==null?(int?)null:Number(row,"ID")).ToArray();
 Check(equipment.All(id=>id==null),"Starter loadout changed: rebalance and explicitly review this gate");
 string appearanceSignature=string.Join(",",new[]{"HP","MP","PAtk","PDef","MDef","Spd","TT"}.Select(name=>Number(stats,name)))+":"+string.Join(",",equipment);
 if(gender==0)appearanceBaselines[job]=appearanceSignature;
 else Check(appearanceBaselines[job]==appearanceSignature,"Appearance unexpectedly changes combat stats/loadout");
 var basic=Call(hero.GetType(),hero,"get_BasicAttack");
 var battles=new List<object>();var adverseResults=new List<FightResult>();
 for(int fight=0;fight<2;fight++) {
   var enemies=troops[fight];
   Check(enemies.All(foe=>Hit(hero,foe,basic)==100),"Basic hit must stay guaranteed "+job);
   var sampled=new List<FightResult>();
   foreach(int seed in seeds) sampled.Add(Simulate(hero,enemies,seed,false,0,false,false));
   Check(serializer.Serialize(sampled[0])==serializer.Serialize(Simulate(hero,enemies,seeds[0],false,0,false,false)),"Seeded simulation is not deterministic");
   var adverse=Simulate(hero,enemies,1701,true,0,true,false);
   var split=Simulate(hero,enemies,1701,true,0,true,true);
   var sensitivity=Simulate(hero,enemies,1701,true,2,true,true,-1,true);
   int minimumTonics=-1;FightResult rescue=null;
   for(int budget=0;budget<=2;budget++) {
     var candidate=Simulate(hero,enemies,1701,true,budget,true,true);
     if(candidate.victory) {minimumTonics=budget;rescue=candidate;break;}
   }
   if(minimumTonics<0)gateFailures.Add($"G{gender} {job}: encounter {fight+1} fails with both supplied tonics under adverse split targeting");
   if(sampled.Any(r=>!r.victory))gateFailures.Add($"G{gender} {job}: encounter {fight+1} sampled Attack-only defeat");
   if(fight==0 && (!adverse.victory || adverse.hero_actions>6))gateFailures.Add($"G{gender} {job}: teaching encounter exceeds 6 basics or fails adverse no-item clear");
   if(fight==1 && sampled.Max(r=>r.hero_actions)>12)gateFailures.Add($"G{gender} {job}: second encounter exceeds 12 basics");
   if(fight==1 && sampled.Average(r=>r.damage_taken)<=((List<FightResult>)((Dictionary<string,object>)battles[0])["samples"]).Average(r=>r.damage_taken))
     gateFailures.Add($"G{gender} {job}: second encounter does not increase typical damage pressure");
   adverseResults.Add(adverse);
   if(fight==0)firstAdverse.Add(adverse);else secondAdverse.Add(adverse);
   battles.Add(new Dictionary<string,object>{{"fight",fight+1},{"enemy_count",enemies.Length},{"samples",sampled},{"adverse_focus",adverse},
     {"adverse_split",split},{"minimum_tonics_in_tested_policy",minimumTonics},{"tonic_rescue",rescue},
     {"impossible_every_hit_critical_sensitivity",sensitivity},
     {"model",new{player_min_damage=enemies.Select(f=>Bound(hero,f,basic,false)).ToArray(),
       enemy_legal_max_damage=enemies.Select(f=>Bound(f,hero,attack,true)).ToArray(),
       enemy_noncritical_damage=enemies.Select(f=>Number(Damage(f,hero,attack),"Damage")).ToArray(),
       enemy_native_crit_chance=enemies.Select(f=>Crit(f,hero,attack)).ToArray(),
       enemy_hit=enemies.Select(f=>Hit(f,hero,attack)).ToArray(),hero_hit=enemies.Select(f=>Hit(hero,f,basic)).ToArray(),
       native_tt=NextTT(hero,basic),enemy_tt=enemies.Select(f=>NextTT(f,attack)).ToArray()}}});
 }
 // Optional spring: retain actual first-fight HP and share the same two tonics.
 var skippedSpringSamples=new List<FightResult>();
 foreach(int seed in seeds) {
   var first=Simulate(hero,troops[0],seed,false,2,false,false);
   var second=Simulate(hero,troops[1],seed,false,2-first.tonics,false,false,first.remaining_hp);
   skippedSpringSamples.Add(second);
   if(!first.victory || !second.victory)gateFailures.Add($"G{gender} {job}: skipped spring sampled run fails with shared two-tonic supply");
 }
 var skippedFirst=Simulate(hero,troops[0],1701,true,0,true,true);
 FightResult skippedAdverse=null;int skippedMinimumTonics=-1;
 for(int budget=0;budget<=2;budget++) {
   skippedAdverse=Simulate(hero,troops[1],1701,true,budget,true,true,skippedFirst.remaining_hp);
   if(skippedAdverse.victory){skippedMinimumTonics=budget;break;}
 }
 if(!skippedAdverse.victory)gateFailures.Add($"G{gender} {job}: skipped spring legal adverse split run fails with two tonics");
 // Count rewards for every troop member through the actual native collector.
 var levels=Read(hero,"Levels");int startLevel=Number(levels,"Level");
 var xp=new List<int>();var jp=new List<int>();var ranks=new List<int>();
 foreach(var troop in troops) {
   int experience=0,jobPoints=0;
   foreach(var foe in troop) {
     experience+=(int)Call(calculator,null,"CalculateExpReward",hero,foe,1);
     jobPoints+=(int)Call(calculator,null,"CalculateJPReward",hero,foe,1);
   }
   var reward=Create(TypeOf("Window.Battle.End.MemberRewardInfo"));
   Write(reward,"Member",hero);Write(reward,"JPReward",jobPoints);Write(reward,"_jpPerFrame",1);
   Call(reward.GetType(),reward,"FinishJP");Call(levels.GetType(),levels,"CollectExp",experience,hero);
   xp.Add(experience);jp.Add(jobPoints);ranks.Add((int)Call(hero.GetType(),hero,"HSGetJobRank",nativeJob));
 }
 Check((int)Call(hero.GetType(),hero,"HSGetJobEarnedJP",nativeJob)==jp.Sum(),"Victory JP preservation failed");
 // Equipment is native creator output, never injected for favorable results.
 Console.WriteLine($"G{gender} {job} {Read(nativeJob,"Name")} HP {Number(stats,"HP")} basics {adverseResults[0].hero_actions}/{adverseResults[1].hero_actions} loss {adverseResults[0].damage_taken}/{adverseResults[1].damage_taken} surviving {adverseResults[0].victory}/{adverseResults[1].victory}");
 heroes.Add(new{gender,job,name=Read(nativeJob,"Name"),hp=Number(stats,"HP"),mp=Number(stats,"MP"),
   initial_level=startLevel,level_after=Number(levels,"Level"),xp,jp,ranks,equipped_runtime_ids=equipment,battles,
   skipped_spring_samples=skippedSpringSamples,skipped_spring_adverse=skippedAdverse,
   skipped_spring_minimum_tonics_in_tested_policy=skippedMinimumTonics});
}
if(troops[0].Length!=1)gateFailures.Add("First encounter must remain one opponent for teaching target selection");
if(troops[1].Length!=2)gateFailures.Add("Second encounter must introduce a two-opponent group");
if(secondAdverse.Zip(firstAdverse,(second,first)=>second.hero_actions>first.hero_actions && second.damage_taken>first.damage_taken).Any(b=>!b))
 gateFailures.Add("Second encounter must increase both action count and damage pressure for every job/appearance");
if(firstAdverse.Count(r=>(double)r.damage_taken/r.max_hp>=0.08)<36)
 gateFailures.Add("First encounter must produce at least 8% adverse health pressure for 75% of builds");
if(secondAdverse.Count(r=>(double)r.damage_taken/r.max_hp>=0.20)<36)
 gateFailures.Add("Second encounter must produce at least 20% adverse health pressure for 75% of builds");
var supplies=new[]{1800,1801}.Select(id=>{
 var item=Published("Items",Resolve("Items",id));var ability=Published("Abilities",Number(item,"AbilityID"));
 return new{authored_id=id,name=Read(item,"Name"),quantity=2,native_usable=(bool)Call(TypeOf("SangData.HItem"),null,"CanUseItemAbility",item,ability),
   field_only=Call(TypeOf("SangData.HAbility"),null,"IsForFieldOnly",ability),native_recovery=-Number(Damage(NewHero(0,0),NewHero(0,0),ability),"Damage")};
}).ToArray();
var troopDefinitions=troops.Select((troop,index)=>new{authored_id=4600+index,members=troop.Select(foe=>new{
  monster_name=Read(Read(foe,"_data"),"Name"),hp=Number(Read(foe,"Stats"),"HP"),patk=Number(Read(foe,"Stats"),"PAtk"),
  pdef=Number(Read(foe,"Stats"),"PDef"),mdef=Number(Read(foe,"Stats"),"MDef"),speed=Number(Read(foe,"Stats"),"Spd")}).ToArray()}).ToArray();
File.WriteAllText(outputPath,serializer.Serialize(new{heroes,troopDefinitions,supplies,seeds,normal_difficulty=Read(normal,"Name"),
 tuning_path=tuningPath,tuning,gate_failures=gateFailures,passed=gateFailures.Count==0,limitations=new[]{
 "No entrypoint, window, live battle controller, enemy AI, skill strategy or player input ran; this is a native-formula sequence simulation, not live victory proof.",
 "Actual native HSCreatePlayer, damage/hit/critical/variance calculators, RollResolver, HTurn.GetNextTurnTT and EXP/JP reward collectors execute on CLR objects.",
 "Monster constructor requires a graphics texture. Base state is copied from a native member fixture before native monster RecalcStats/RecoverAll.",
 "Neutral timing uses TT+TTAtBattleStart; adverse timing gives all enemies the first action and ties. Script spark collision initiative/animation controller remains untested.",
 "Legal adverse rolls force minimum noncritical player damage, maximum legal enemy variance and guaranteed enemy hits; criticals are used only if native critical chance is positive. Split-target alternate retains both enemies longer.",
 "The impossible-every-hit-critical trace is a separate non-gating sensitivity check and is explicitly not a legal trace for zero-critical enemies.",
 "HP subtraction/healing, initiative selection and defeated-enemy removal are harness arithmetic. Native passive reactions, statuses, AP triggers, controller hooks and attack multihit effects are not simulated.",
 "Spring-visited fights start fully recovered. Separate skipped-spring runs carry HP and share the original two-tonic supply. No JP spending, purchase, grind or level improvement is used. Native creator loadout is retained.",
 "Tonic budget records the minimum successful budget within a fixed heal-when-HP<=two-enemy-bursts policy, not a globally optimal strategy. Each item costs a normal native item turn.",
 "Basic-only seeded failures are a gate; no class is allowed to rely on skills or consumables for ordinary deterministic samples. Native class differences and Monk unarmed strength remain."}}));
Console.WriteLine($"{(gateFailures.Count==0?"PASS":"FAIL")} tutorial pacing/survival gates; {heroes.Count} native job/appearance combinations, {seeds.Length} seeds per encounter plus adverse focused/split traces.");
foreach(var failure in gateFailures)Console.WriteLine("FAIL "+failure);
if(gateFailures.Count>0 && Environment.GetEnvironmentVariable("HOLLOW_STAR_BALANCE_EXPLORE")!="1")Environment.ExitCode=1;

class FightResult {
 public int seed,hero_actions,enemy_actions,tonics,tonic_budget,remaining_hp,minimum_hp,initial_hp,max_hp,damage_taken,elapsed_tt;
 public bool adverse,enemy_first,split_targets,victory;
}
