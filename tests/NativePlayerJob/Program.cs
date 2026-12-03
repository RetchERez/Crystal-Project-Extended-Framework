using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;

if (args.Length < 2 || args.Length > 3)
    throw new ArgumentException("Usage: NativePlayerJob <patched game exe> <owned game data directory> [mod JSON]");
string directory = Path.GetFullPath(args[1]);
AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
{
    var dependency = Path.Combine(directory, new AssemblyName(request.Name).Name + ".dll");
    return File.Exists(dependency) ? Assembly.LoadFrom(dependency) : null;
};
var game = Assembly.LoadFrom(Path.GetFullPath(args[0]));
const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
Type TypeOf(string name) => game.GetType("Sang." + name, true);
FieldInfo Field(Type type, string name) => type.GetField(name, flags) ?? throw new MissingFieldException(type.FullName, name);
object Read(object target, string name) => Field(target.GetType(), name).GetValue(target);
void Write(object target, string name, object value) => Field(target.GetType(), name).SetValue(target, value);
void Static(string owner, string name, object value) => Field(TypeOf(owner), name).SetValue(null, value);
object Call(Type type, string method, object target, params object[] values) =>
    type.GetMethods(flags).Single(m => m.Name == method && m.GetParameters().Length == values.Length).Invoke(target, values);
object New(Type type, params object[] values) =>
    Activator.CreateInstance(type, flags & ~BindingFlags.Static, null, values, null);
int Int(object target, string name) => Convert.ToInt32(Read(target, name));
void Check(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

var partyType = TypeOf("PartyData.Party");
var switchMethod = partyType.GetMethod("HSSwitchPlayerJob", flags)
    ?? throw new MissingMethodException(partyType.FullName, "HSSwitchPlayerJob");
var databaseType = TypeOf("SangData.SangDataManager");
var database = New(databaseType, Path.Combine(directory, "Content", "Database") + Path.DirectorySeparatorChar);
Static("SangServices", "SangDataManager", database);
Static("SangServices", "StartupFlags", New(TypeOf("Dev.StartupFlags"), false));
Call(databaseType, "Load", database);
if (args.Length == 3)
{
    var loadDatabase = TypeOf("Utility.JsonIO").GetMethods(flags)
        .Single(method => method.Name == "LoadJsonFile" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1);
    var biomes = (Array)Field(TypeOf("Voxel.CBiome"), "BIOMES").GetValue(null);
    var stockBiomes = (Array)loadDatabase.MakeGenericMethod(TypeOf("Voxel.BiomeType").MakeArrayType())
        .Invoke(null, new object[] { Path.Combine(directory, "Content", "Database", "biome") });
    Array.Copy(stockBiomes, biomes, stockBiomes.Length);
    var path = Path.GetFullPath(args[2]);
    var json = File.ReadAllText(path);
    var convert = Assembly.LoadFrom(Path.Combine(directory, "Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
    var deserialize = convert.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) });
    var header = deserialize.Invoke(null, new object[] { json, TypeOf("SangData.SangModHeader") });
    var modId = (string)Read(header, "ID");
    var maps = New(typeof(List<>).MakeGenericType(TypeOf("PartyData.ModIDMap")));
    Call(TypeOf("PartyData.HMods"), "RefreshOrigIDCache", null, database, biomes);
    Static("SangData.ModManager", "_modPaths", new Dictionary<string, string> { [modId] = path });
    Call(databaseType, "ApplyMod", database, header, maps, false, true, false);
    Call(TypeOf("SangData.DataReferenceUtil"), "Validate", null, database);
}
Call(TypeOf("PartyData.CParty"), "Initialize", null);
Call(TypeOf("Battle.HMotion"), "Initialize", null);
Static("SangServices", "Randomizer", New(TypeOf("PartyData.Randomizer")));
Static("SangData.CVocab", "_RANDOM_NAMES_M_ORDER", new List<int>());
Static("SangData.CVocab", "_RANDOM_NAMES_F_ORDER", new List<int>());
var textureMap = Field(TypeOf("Gfx.Cache"), "_textures");
var cache = (IDictionary)New(textureMap.FieldType);
cache.Add("System/NullTexture", null);
textureMap.SetValue(null, cache);
var dummyMembers = Field(TypeOf("Window.WindowHelper"), "_dummyMembers");
dummyMembers.SetValue(null, New(dummyMembers.FieldType));

var party = New(partyType);
Static("SangServices", "Party", party);
var mapping = Read(party, "RandomizerMapping");
Call(mapping.GetType(), "Clear", mapping);
var partyMods = Read(party, "Mods");
var mod = New(TypeOf("SangData.SangModHeader"));
Write(mod, "ID", "c9ae41e4-b58e-4979-a186-5e6bf667e4ac");
var members = (Array)Read(party, "Members");
var bank = Array.CreateInstance(TypeOf("Battle.BattlerMember"), 25);
Write(party, "HSRosterMembers", bank);
Write(party, "HSRecruited", new bool[25]);
var activeIds = new[] { 4, -1, -1, -1 };
Write(party, "HSActiveHeroIds", activeIds);
void MarkRecruited(int id) => ((bool[])Read(party, "HSRecruited"))[id] = true;
bool Switch(int job, object from = null) => (bool)switchMethod.Invoke(from ?? party, new object[] { job });
var jobEnum = TypeOf("SangData.SangDataEnums.JobID");
var genderEnum = TypeOf("SangData.SangDataEnums.GenderID");
var memberType = TypeOf("Battle.BattlerMember");
object NewHero(int id, string name, int job)
{
    var unit = New(memberType);
    Call(memberType, "Setup", unit, id, name, Enum.ToObject(genderEnum, 0), Enum.ToObject(jobEnum, job), null);
    return unit;
}
var hero = NewHero(24, "Tamsin Rook", 0);
var maris = NewHero(0, "Maris", 4);
members.SetValue(maris, 0);
bank.SetValue(maris, 4);
bank.SetValue(hero, 24);
MarkRecruited(4);
MarkRecruited(24);
Write(hero, "IsPresent", false);
Write(party, "HSOriginHeroId", 24);
Check(!Switch(4), "Stock non-Hollow Star parties cannot switch the custom job");
Call(partyMods.GetType(), "AddMod", partyMods, mod);
Write(party, "HSOriginHeroId", 4);
Check(!Switch(4), "A named or legacy origin cannot use the custom job switch");
Write(party, "HSOriginHeroId", 24);
Write(party, "HSRosterMembers", Array.CreateInstance(memberType, 24));
Check(!Switch(4), "A legacy roster cannot masquerade as a custom origin");
Write(party, "HSRosterMembers", bank);
bank.SetValue(null, 24);
Check(!Switch(4), "Missing custom identity cannot redirect into a named slot");
bank.SetValue(maris, 24);
Check(!Switch(0) && Int(Read(maris, "Job"), "ID") == 4, "Bank alias cannot mutate a named companion");
bank.SetValue(hero, 24);
Check(!Switch(-1) && !Switch(24) && !Switch(int.MaxValue), "Unknown jobs cannot access the native job table");

var jobs = (Array)Read(database, "Jobs");
var warrior = jobs.GetValue(0);
var cleric = jobs.GetValue(4);
var levels = Read(hero, "Levels");
var jp = Read(hero, "JP");
var learned = (Array)Read(hero, "LearnedAbilities");
var firstSkill = ((int[])Read(warrior, "AbilityIDs"))[0];
var otherSkill = ((int[])Read(cleric, "AbilityIDs")).First(id => id != firstSkill);
var abilityRows = (Array)Read(database, "Abilities");
var warriorSkill = abilityRows.GetValue(firstSkill);
var clericSkill = abilityRows.GetValue(otherSkill);
var passiveIds = (Array)Read(hero, "LearnedPassives");
var firstPassive = ((int[])Read(warrior, "PassiveIDs"))[0];
Call(jp.GetType(), "CollectJP", jp, warrior, 19);
Call(jp.GetType(), "CollectJP", jp, cleric, 8);
Call(memberType, "LearnAbility", hero, firstSkill);
Call(memberType, "LearnAbility", hero, otherSkill);
Call(memberType, "UnlockPassive", hero, firstPassive);
var learnedPassive = Convert.ToInt32(passiveIds.GetValue(firstPassive));
Write(hero, "AutoAbilityID", firstSkill);
var nativePassives = (Array)Read(database, "Passives");
var incompatiblePassive = ((int[])Read(cleric, "PassiveIDs")).Select(id => nativePassives.GetValue(id))
    .First(row => Int(row, "PP") > 0 && (bool)Read(row, "IsInnate"));
var equippedPassiveId = Int(incompatiblePassive, "ID");
Call(memberType, "LearnPassive", hero, equippedPassiveId);
Call(memberType, "AddPassive", hero, incompatiblePassive);
var passiveInventory = Read(hero, "Passives");
var equippedPassives = (IList)Call(passiveInventory.GetType(), "GetPassiveList", passiveInventory);
Check(equippedPassives.Contains(incompatiblePassive), "The stock engine can equip the selected off-job learned passive");

var slot0 = Enum.ToObject(TypeOf("SangData.SangDataEnums.EquipmentSlot"), 0);
bool CanEquip(object fighter, object equipment) => (bool)Call(memberType, "CanEquip_IsValid", fighter, slot0, equipment);
var discarded = Read(party, "DiscardedEquipment");
var inventory = Read(party, "Equipment");
var weapon = ((Array)Read(database, "Equipment")).Cast<object>()
    .First(item => item != null && CanEquip(hero, item) && !CanEquip(maris, item));
int Quantity(object collection) => (int)Call(collection.GetType(), "Quantity", collection, weapon);
Call(inventory.GetType(), "Add", inventory, weapon, 1);
Check((bool)Call(memberType, "SetEquipment", hero, slot0, weapon)
    && ReferenceEquals(((Array)Read(hero, "Equipment")).GetValue(0), weapon) && Quantity(inventory) == 0,
    "Actual native character equips job-specific weapon from inventory");
Write(hero, "HPCurrent", 1);
Write(hero, "MPCurrent", 1);
var beforeName = (string)Read(hero, "Name");
var beforeLevel = Int(levels, "Level");
Check((bool)Call(memberType, "HasAbilityInCommand", hero, warriorSkill)
    && !(bool)Call(memberType, "HasAbilityInCommand", hero, clericSkill), "Old job uses only its learned skills");
Check(Switch(4) && ReferenceEquals(Read(hero, "Job"), cleric), "Benched custom member changes to the selected class");
Check(ReferenceEquals(Read(hero, "Growth"), cleric) && ReferenceEquals(Read(hero, "Levels"), levels)
    && Int(levels, "Level") == beforeLevel && (string)Read(hero, "Name") == beforeName,
    "Native class and future growth change while personal history and name survive");
Check(ReferenceEquals(Read(hero, "JP"), jp) && (int)Call(jp.GetType(), "GetCurrentJP", jp, warrior) == 19
    && (int)Call(jp.GetType(), "GetCurrentJP", jp, cleric) == 8, "Job-specific JP survives the switch");
Check(ReferenceEquals(Read(hero, "LearnedAbilities"), learned)
    && Convert.ToInt32(learned.GetValue(firstSkill)) == 2 && Convert.ToInt32(learned.GetValue(otherSkill)) == 2
    && ReferenceEquals(Read(hero, "LearnedPassives"), passiveIds) && Convert.ToInt32(passiveIds.GetValue(firstPassive)) == learnedPassive,
    "Ability and passive lesson progress survive with their original owners");
Check(!(bool)Call(memberType, "HasAbilityInCommand", hero, warriorSkill)
    && (bool)Call(memberType, "HasAbilityInCommand", hero, clericSkill)
    && Read(hero, "AutoAbilityID") == null, "New job exposes its own learned skills and clears unusable auto-ability");
Check(((Array)Read(hero, "Equipment")).GetValue(0) == null && Quantity(inventory) == 1 && Quantity(discarded) == 0,
    "Incompatible gear returns to the native inventory exactly once");
Check(!equippedPassives.Contains(incompatiblePassive) && Convert.ToInt32(passiveIds.GetValue(equippedPassiveId)) == 2,
    "New job removes its redundant equipped passive while retaining native learned progress");
Check(Int(hero, "HPCurrent") == 1 && Int(hero, "MPCurrent") <= 1, "Changing jobs cannot restore HP or MP");
Check(Int(Read(maris, "Job"), "ID") == 4 && ReferenceEquals(members.GetValue(0), maris) && activeIds[0] == 4,
    "Named companion and active slots remain intact after benched switch");
Write(hero, "HPCurrent", 0);
Write(hero, "MPCurrent", 0);
Check(Switch(0) && ReferenceEquals(Read(hero, "Job"), warrior)
    && (bool)Call(memberType, "HasAbilityInCommand", hero, warriorSkill)
    && Int(hero, "HPCurrent") == 0 && Int(hero, "MPCurrent") == 0 && Quantity(inventory) == 1,
    "Round-trip restores original job abilities without reviving, healing or duplicating gear");
// A captured vanilla confirmation and a stock saved template cannot mutate campaign jobs.
var disabledEffect = New(TypeOf("Audio.Disabled.DisabledEffectManager"));
Static("Audio.AudioManager", "_effectManager", disabledEffect);
var stockConfirmType = TypeOf("Window.Field.Shared.WindowLoadoutChangeConfirm");
var stockConfirm = FormatterServices.GetUninitializedObject(stockConfirmType);
Write(stockConfirm, "_member", maris);
Write(stockConfirm, "_setJobTo", warrior);
Call(stockConfirmType, "ApplyChange", stockConfirm);
Check(ReferenceEquals(Read(maris, "Job"), cleric), "Vanilla field confirmation cannot change a named companion");
Write(stockConfirm, "_member", hero);
Write(stockConfirm, "_setJobTo", cleric);
Call(stockConfirmType, "ApplyChange", stockConfirm);
Check(ReferenceEquals(Read(hero, "Job"), warrior), "Vanilla field confirmation cannot bypass the guarded custom job route");
var templateType = TypeOf("PartyData.MemberTemplate");
var template = New(templateType);
Write(template, "JobID", 0);
Write(template, "SubJobID", (int?)0);
Write(template, "PassiveIDs", Array.Empty<int>());
Write(template, "EquipmentIDs", Array.Empty<int?>());
Call(memberType, "UnlockJob", maris, Enum.ToObject(jobEnum, 0));
Call(templateType, "Apply", template, maris, true);
Check(ReferenceEquals(Read(maris, "Job"), cleric) && Read(maris, "SubJob") == null,
    "Native template skips job and subclass changes in Hollow Star");
Console.WriteLine("PASS native custom-only job switching, benched identity, per-job progress, equipment return, auto-ability validation and no recovery");
Console.WriteLine("PASS native stock field confirmation and template cannot bypass campaign job restrictions");


if (Environment.GetEnvironmentVariable("HOLLOW_STAR_REQUIRE_PLAYER_RANKS") == "1")
{
    var rank = memberType.GetMethod("HSGetJobRank", flags)
        ?? throw new MissingMethodException(memberType.FullName, "HSGetJobRank");
    var earned = memberType.GetMethod("HSGetJobEarnedJP", flags)
        ?? throw new MissingMethodException(memberType.FullName, "HSGetJobEarnedJP");
    Static("SangServices", "FieldState", FormatterServices.GetUninitializedObject(TypeOf("Field.FieldState")));
    Write(party, "HSOriginHeroId", -1);
    Write(party, "HSLeaderHeroId", -1);
    bank.SetValue(null, 24);
    ((bool[])Read(party, "HSRecruited"))[24] = false;
    Check((bool)Call(partyType, "HSCreatePlayer", party, 4, "Rowan Gray"),
        "Actual new custom hero is created from the uncommitted ghost");
    var progressHero = bank.GetValue(24);
    var selectedJobs = (Array)Read(progressHero, "LearnedJobs");
    Check(ReferenceEquals(progressHero, members.GetValue(0)) && activeIds[0] == 24,
        "Actual origin is the active custom roster record");
    Check(Convert.ToInt32(selectedJobs.GetValue(4)) >= 1 && Convert.ToInt32(selectedJobs.GetValue(0)) == 0,
        "The native creator initializes only the selected job");
    Check(Switch(0) && Convert.ToInt32(selectedJobs.GetValue(0)) >= 1,
        "The real player switch initializes the selected donor job");
    var activeProgress = Read(progressHero, "Levels");
    var expAtStart = Int(activeProgress, "Exp");
    var levelAtStart = Int(activeProgress, "Level");
    var passiveRows = (Array)Read(database, "Passives");
    var tree = (Array)Read(warrior, "LearnTree");
    var stockNodes = Enumerable.Range(0, tree.Cast<Array>().Max(column => column.Length))
        .SelectMany(y => tree.Cast<Array>().Where(column => y < column.Length).Select(column => column.GetValue(y)))
        .Where(node => Int(node, "NodeType") >= 2)
        .Select(node => (Type: Int(node, "NodeType"), DataId: Int(node, "DataID")))
        .Select(node => (node.Type, Record: (node.Type == 2 ? abilityRows : passiveRows).GetValue(node.DataId)))
        .Where(node => !(bool)Read(node.Record, "IsDefaultLocked") && Int(node.Record, "JP") > 0)
        .Take(4).ToArray();
    Check(stockNodes.Length == 4 && stockNodes.Any(node => node.Type == 3), "Stock skill and passive rank nodes available");
    var rewardType = TypeOf("Window.Battle.End.MemberRewardInfo");
    var award = New(rewardType);
    var disabledAudio = New(TypeOf("Audio.Disabled.DisabledEffectManager"));
    Static("Audio.AudioManager", "_effectManager", disabledAudio);
    bool HasNode((int Type, object Record) node) =>
        Convert.ToInt32(((Array)Read(progressHero, node.Type == 2 ? "LearnedAbilities" : "LearnedPassives"))
            .GetValue(Int(node.Record, "ID"))) == 2;
    int Rank(object subject, object job) => (int)rank.Invoke(subject, new[] { job });
    int Earned(object subject, object job) => (int)earned.Invoke(subject, new[] { job });
    void Reward(object subject, int amount, string phase = "FinishJP")
    {
        Write(award, "Member", subject);
        Write(award, "JPReward", amount);
        Write(award, "_jpPerFrame", 1);
        Call(rewardType, phase, award);
    }

    // An outside grant may add vanilla JP, but it cannot backfill earned class ranks.
    var progressJp = Read(progressHero, "JP");
    Call(progressJp.GetType(), "CollectJP", progressJp, warrior, 999);
    Check(Rank(progressHero, warrior) == 1 && Earned(progressHero, warrior) == 0 && !HasNode(stockNodes[0]),
        "Native non-reward JP cannot backfill ranks or skills");
    // A stale stock skill purchase with ample old JP must still preserve the locked rank node.
    var treeWindowType = TypeOf("Window.Field.Learn.WindowLearnAbilitySelect");
    var treeWindow = FormatterServices.GetUninitializedObject(treeWindowType);
    Write(treeWindow, "_job", warrior);
    Write(treeWindow, "_member", progressHero);
    var firstNode = stockNodes[0];
    var selectedPoint = Enumerable.Range(0, tree.Length)
        .SelectMany(x => Enumerable.Range(0, ((Array)tree.GetValue(x)).Length)
            .Select(y => (X: x, Y: y, Node: ((Array)tree.GetValue(x)).GetValue(y))))
        .Single(point => Int(point.Node, "NodeType") == firstNode.Type && Int(point.Node, "DataID") == Int(firstNode.Record, "ID"));
    var pointType = Field(treeWindowType, "_selectedCoord").FieldType;
    Write(treeWindow, "_selectedCoord", New(pointType, selectedPoint.X, selectedPoint.Y));
    Call(treeWindowType, "OnPopupConfirmationOK", treeWindow);
    Check(!HasNode(firstNode) && (int)Call(progressJp.GetType(), "GetCurrentJP", progressJp, warrior) == 999,
        "Actual stock skill confirmation cannot purchase an automatic node");

    int firstCost = Int(stockNodes[0].Record, "JP");
    Reward(progressHero, firstCost - 1);
    Check(Rank(progressHero, warrior) == 1 && Earned(progressHero, warrior) == firstCost - 1 && !HasNode(stockNodes[0]),
        "Own-job victorious JP remains below the exact first threshold");
    Reward(progressHero, 1, "Update");
    Check(Rank(progressHero, warrior) == 2 && Earned(progressHero, warrior) == firstCost && HasNode(stockNodes[0]),
        "Animated victory JP crosses the exact first threshold and learns the native node");
    Reward(progressHero, stockNodes.Skip(1).Sum(node => Int(node.Record, "JP")));
    Check(Rank(progressHero, warrior) == 5 && stockNodes.All(HasNode), "Bulk victory JP unlocks multiple native thresholds, including passive");
    Check(Int(activeProgress, "Exp") == expAtStart && Int(activeProgress, "Level") == levelAtStart,
        "Job rank advancement never grants character EXP");
    Check(Switch(4) && Rank(progressHero, cleric) == 1 && Earned(progressHero, cleric) == 0,
        "New job starts independently at rank 1 without old JP carry");
    Reward(progressHero, 7);
    Check(Earned(progressHero, cleric) == 7 && Earned(progressHero, warrior) == stockNodes.Sum(node => Int(node.Record, "JP")),
        "Winning in the new job leaves the previous rank counter unchanged");
    Check(Switch(0) && Rank(progressHero, warrior) == 5 && stockNodes.All(HasNode),
        "Returning to the prior job restores that rank and all earned skills");

    Write(progressHero, "IsPresent", false);
    int savedWarriorJp = Earned(progressHero, warrior);
    Reward(progressHero, 8);
    bank.SetValue(null, 4);
    ((bool[])Read(party, "HSRecruited"))[4] = false;
    Check((bool)Call(partyType, "HSRegisterHero", party, 4), "Actual field recruitment creates named Cleric");
    maris = bank.GetValue(4);
    Check((string)Read(maris, "Name") == "Maris" && Convert.ToInt32(((Array)Read(maris, "LearnedJobs")).GetValue(4)) >= 1,
        "Named recruit's fixed job initializes without manual teaching");
    Check((bool)Call(partyType, "HSSwapHero", party, 4, 1), "Actual named recruit enters an active slot");
    Reward(maris, 8);
    Check(Earned(progressHero, warrior) == savedWarriorJp && Earned(maris, cleric) == 8,
        "A benched hero earns no progress and a named companion advances its own class");
    var stockCounter = memberType.GetField("HSJobEarnedJP", flags);
    Check(stockCounter != null && stockCounter.CustomAttributes.Any(attribute => attribute.AttributeType.Name == "JsonPropertyAttribute"),
        "Rank counters use the native member serialization contract");
    var stockJson = Assembly.LoadFrom(Path.Combine(directory, "Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
    string serializedHero = (string)stockJson.GetMethod("SerializeObject", new[] { typeof(object) })
        .Invoke(null, new[] { progressHero });
    var reloadedHero = stockJson.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) })
        .Invoke(null, new object[] { serializedHero, memberType });
    bank.SetValue(reloadedHero, 24);
    Check(Rank(reloadedHero, warrior) == 5 && Earned(reloadedHero, cleric) == 7,
        "Native serializer round trip preserves this hero's independent job ranks");
    Check((string)Call(memberType, "HSGetJobRankLabel", null, "Warrior", reloadedHero, warrior) == "Warrior  Rank 5",
        "Native job-menu label exposes the current rank");
    RuntimeHelpers.PrepareMethod(TypeOf("Window.Shared.MenuItemJob").GetMethod("Draw", flags).MethodHandle);
    RuntimeHelpers.PrepareMethod(TypeOf("Window.Battle.End.WindowReward").GetMethod("RefreshContent", flags).MethodHandle);
    Console.WriteLine("PASS native earned and independent job ranks, automatic stock skill/passive unlock, and no character EXP carry");
    Console.WriteLine("PASS native manual skill purchase is disabled and rank survives serialization");

    var battleStateType = TypeOf("Battle.BattleState");
    var training = New(battleStateType);
    Write(training, "IsTraining", true);
    Static("SangServices", "BattleState", training);
    var clericBeforeTraining = Earned(maris, cleric);
    Reward(maris, 120);
    Check(Earned(maris, cleric) == clericBeforeTraining, "Training rewards cannot advance an earned job rank");
    Static("SangServices", "BattleState", null);

    var masteryTotal = 0;
    Predicate<object> normalPaidNode = record =>
        Int(record, "JP") > 0 && !(bool)Read(record, "IsDefaultLocked")
        && !(((string)Read(record, "Comments")) ?? "").StartsWith("THS_UNITE|", StringComparison.Ordinal);
    for (var classIndex = 0; classIndex < 24; classIndex++)
    {
        var classRecord = jobs.GetValue(classIndex);
        var partyMember = NewHero(0, "Roster progression probe", classIndex);
        bank.SetValue(partyMember, classIndex);
        members.SetValue(partyMember, 0);
        activeIds[0] = classIndex;
        Write(partyMember, "IsPresent", true);
        var loadedJobs = (Array)Read(partyMember, "LearnedJobs");
        Check(Convert.ToInt32(loadedJobs.GetValue(classIndex)) == 0,
            "Legacy-form native member begins with the RC10 locked job initialization");
        Reward(partyMember, 10000);
        Check(Convert.ToInt32(loadedJobs.GetValue(classIndex)) >= 1,
            "First actual victory reward repairs the old roster member's current job");
        var jobNodes = ((Array)Read(classRecord, "LearnTree")).Cast<Array>().SelectMany(column => column.Cast<object>());
        var paidNodes = jobNodes.Where(node => Int(node, "NodeType") >= 2)
            .Select(node => (Type: Int(node, "NodeType"), Id: Int(node, "DataID")))
            .Select(node => (node.Type, node.Id, Record: (node.Type == 2 ? abilityRows : passiveRows).GetValue(node.Id)))
            .Where(node => normalPaidNode(node.Record)).ToArray();
        if (classIndex == 21)
        {
            var summonTree = (Array)Read(classRecord, "LearnTree");
            var discovered = Enumerable.Range(0, summonTree.Length)
                .SelectMany(x => Enumerable.Range(0, ((Array)summonTree.GetValue(x)).Length)
                    .Select(y => (X: x, Y: y, Node: ((Array)summonTree.GetValue(x)).GetValue(y))))
                .Where(node => Int(node.Node, "NodeType") == 2
                    && new[] { "PrereqLeft", "PrereqMiddle", "PrereqRight" }.All(flag => !(bool)Read(node.Node, flag)))
                .Select(node => Int(node.Node, "DataID"))
                .First(id => (bool)Read(abilityRows.GetValue(id), "IsDefaultLocked") && Int(abilityRows.GetValue(id), "JP") > 0);
            var learnedSummons = (Array)Read(partyMember, "LearnedAbilities");
            Check(Convert.ToInt32(learnedSummons.GetValue(discovered)) == 0,
                "Job rank alone cannot grant an undiscovered Summon");
            Call(memberType, "UnlockAbility", partyMember, discovered);
            Check(Convert.ToInt32(learnedSummons.GetValue(discovered)) == 2,
                "Native discovery automatically completes an already-earned Summon rank node");
        }
        foreach (var node in paidNodes)
        {
            var learnedField = node.Type == 2 ? "LearnedAbilities" : "LearnedPassives";
            Check(Convert.ToInt32(((Array)Read(partyMember, learnedField)).GetValue(node.Id)) == 2,
                $"Class {classIndex} did not auto-learn stocked node {node.Type}:{node.Id} after max own JP");
            masteryTotal++;
        }
    }
    Console.WriteLine($"PASS all 24 native jobs auto-learned {masteryTotal} ordinary paid tree nodes at mastery");
}
