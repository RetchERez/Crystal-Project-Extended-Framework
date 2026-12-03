using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

if (args.Length < 2 || args.Length > 3)
    throw new ArgumentException("Usage: NativeCampaignData <game exe> <mod JSON path> [world path]");

var executable = Path.GetFullPath(args[0]);
var modPath = Path.GetFullPath(args[1]);
var worldPath = args.Length == 3 ? Path.GetFullPath(args[2]) : null;
var gameDirectory = Path.GetDirectoryName(executable);
AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
{
    var candidate = Path.Combine(gameDirectory, new AssemblyName(request.Name).Name + ".dll");
    return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
};

var game = Assembly.LoadFrom(executable);
const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
Type TypeOf(string name) => game.GetType("Sang." + name, true);
FieldInfo Field(Type owner, string name) => owner.GetField(name, members)
    ?? throw new MissingFieldException(owner.FullName, name);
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

void EqualFields(object before, object after, string context, params string[] fields)
{
    foreach (var field in fields)
        Check(Equals(Read(before, field), Read(after, field)), $"{context} changed its {field} value");
}

int CheckRows(object original, object result, string field, string context, Action<object, object> check)
{
    var expected = Rows(original, field).ToArray();
    var actual = Rows(result, field).ToArray();
    Check(expected.Length == actual.Length, $"{context} changed its {field} row count");
    for (var index = 0; index < expected.Length; index++)
        check(expected[index], actual[index]);
    return actual.Length;
}

var authoredAbilityIds = Rows(authored, "Abilities").Select(row => Number(row, "ID")).ToHashSet();
var nativeAbilityIds = authoredAbilityIds.Select(id => Resolve("Abilities", id)).ToHashSet();
var learnedAbilities = new HashSet<int>();
foreach (var (source, native) in Authored("Jobs"))
{
    var sourceSkillIds = Records(source, "AbilityIDs").Cast<int>().Where(authoredAbilityIds.Contains).ToArray();
    var expectedSkills = sourceSkillIds.Select(id => Resolve("Abilities", id)).OrderBy(id => id).ToArray();
    var jobSkills = Records(native, "AbilityIDs").Cast<int>().Where(nativeAbilityIds.Contains).OrderBy(id => id).ToArray();
    var learnedNodes = Records(native, "LearnTree").Cast<Array>().SelectMany(column => column.Cast<object>())
        .Where(node => Number(node, "NodeType") == 2 && nativeAbilityIds.Contains(Number(node, "DataID")))
        .Select(node => Number(node, "DataID")).OrderBy(id => id).ToArray();
    Check(expectedSkills.SequenceEqual(jobSkills) && expectedSkills.SequenceEqual(learnedNodes),
        $"Job {Read(native, "Name")} has inconsistent custom ability and learn-tree references");
    learnedAbilities.UnionWith(jobSkills);
}

var abilities = 0;
foreach (var (source, native) in Authored("Abilities"))
{
    var context = $"Ability {Read(native, "Name")}";
    EqualFields(source, native, context, "MPCost", "JP", "BasePower", "ScalingPower");
    foreach (var field in new[] { "AnimationID", "UsageAnimationID" })
        if (Read(source, field) is int expected)
            Reference("Animations", expected, Number(native, field), context);
    foreach (var field in new[] { "TargetStatuses", "UserStatuses" })
        CheckRows(source, native, field, context,
            (expected, actual) => Reference("Statuses", Number(expected, "StatusID"), Number(actual, "StatusID"), context));
    if (Number(source, "ID") >= 2320 && Number(source, "ID") <= 2341)
    {
        CheckRows(source, native, "AbilityMods", context, (left, right) =>
        {
            EqualFields(left, right, context, "Tag", "Value2");
            if (Number(left, "Tag") == 123)
                Reference("Items", Number(left, "Value1"), Number(right, "Value1"), context);
            else
                EqualFields(left, right, context, "Value1");
        });
    }
    if (Number(source, "ID") >= 3800)
    {
        CheckRows(source, native, "AbilityMods", context, (left, right) =>
        {
            EqualFields(left, right, context, "Tag", "Value2");
            if (Number(left, "Tag") == 133)
            {
                Check(Number(left, "Value1") >= 4000, $"{context} transforms a training actor into a core monster");
                Reference("Monsters", Number(left, "Value1"), Number(right, "Value1"), context);
            }
        });
    }
    abilities++;
}
Check(abilities >= 6 && learnedAbilities.Count >= 6, "Campaign job magic is missing from the native tables or learn trees");
Console.WriteLine($"PASS {abilities} custom abilities and {learnedAbilities.Count} job learn-tree references");

var equipment = 0;
foreach (var (source, native) in Authored("Equipment"))
{
    var context = $"Equipment {Read(native, "Name")}";
    EqualFields(source, native, context, "TexturePath", "TextureIndex", "Level", "Cost", "EquipmentType");
    CheckRows(source, native, "StatMods", context, (expected, actual) =>
        EqualFields(expected, actual, context, "Tag", "Value1", "Value2", "Value3"));
    if (Number(source, "ID") < 6000) equipment++;
}
Check(equipment == 93, $"Expected 93 campaign gear and relic records, found {equipment}");

const int veteranIdStart = 2200;
const int veteranRealmCount = 8;
const int veteranOuterThreshold = 4;
bool IsVeteran(int id) => id >= veteranIdStart && id < veteranIdStart + veteranRealmCount;
bool IsCampaignTroop(int id) => id >= 1900 && id <= 1993 || IsVeteran(id);
// The scripted opening owns4600..4601; they are ordinary rewarded encounters.
bool IsArchiveMonster(int id) => id >= 4000 && id < 4600;
bool IsArchiveNpc(string key) => key.StartsWith("THS_Archive_", StringComparison.Ordinal) || key == "THS_ItemArchive" || key == "THS_Armory";
void CheckEnemyCondition(object left, object right, string context)
{
    EqualFields(left, right, context, "CondGroup", "CondVar", "CondEval", "Not", "Value");
    string table;
    switch (Number(left, "CondVar"))
    {
        case 44:
            table = "Difficulties";
            break;
        case 7: case 17: case 27: case 37: case 64: case 65: case 95: case 97:
            table = "Statuses";
            break;
        case 46: case 62: case 63: case 66: case 99:
            table = "Abilities";
            break;
        default:
            table = null;
            break;
    }
    if (table != null) Reference(table, Number(left, "Data1"), Number(right, "Data1"), context);
    else EqualFields(left, right, context, "Data1");
    bool nested = Read(left, "SubConds") != null;
    Check(nested == (Read(right, "SubConds") != null), $"{context} changed nested action conditions");
    if (nested)
        CheckRows(left, right, "SubConds", context, (before, after) => CheckEnemyCondition(before, after, context));
}

var archiveMonsters = new HashSet<int>();
var archiveTroops = new HashSet<int>();
var archiveTroopMembers = new HashSet<int>();
var monsterScripts = 0;
var monsters = 0;
foreach (var (source, native) in Authored("Monsters"))
{
    var context = $"Monster {Read(native, "Name")}";
    EqualFields(source, native, context, "TexturePath", "HP", "Level", "IsBoss", "Exp", "JP", "Money");
    var id = Number(source, "ID");
    if (IsCampaignTroop(id))
        Check(Read(native, "TexturePath") is string, $"{context} has no battle sprite");
    if (IsArchiveMonster(id))
    {
        archiveMonsters.Add(Number(native, "ID"));
        Check(Number(native, "Exp") == 0 && Number(native, "JP") == 0 && Number(native, "Money") == 0 &&
              !Rows(native, "ItemDrops").Any() && !Rows(native, "ItemSteals").Any(), $"{context} has training rewards");
        if ((bool)Read(native, "IsPvp"))
        {
            Reference("Jobs", Number(source, "PvpJobID"), Number(native, "PvpJobID"), context);
            Reference("Genders", Number(source, "PvpGenderID"), Number(native, "PvpGenderID"), context);
            if (Read(source, "PvpWeaponID") is int weapon)
                Reference("Equipment", weapon, Number(native, "PvpWeaponID"), context);
        }
    }
    monsterScripts += CheckRows(source, native, "Actions", context, (expected, actual) =>
    {
        Reference("Abilities", Number(expected, "AbilityID"), Number(actual, "AbilityID"), context);
        if (Read(expected, "AllyMonsterIDFilter") is int ally)
            Reference("Monsters", ally, Number(actual, "AllyMonsterIDFilter"), context);
        EqualFields(expected, actual, context, "Priority", "Weight", "HasDialogue", "Dialogue");
        CheckRows(expected, actual, "Conds", context, (left, right) => CheckEnemyCondition(left, right, context));
    });
    foreach (var field in new[] { "ItemDrops", "ItemSteals" })
        CheckRows(source, native, field, context, (expected, actual) =>
        {
            var loot = Number(expected, "LootType");
            if (loot == 1) Reference("Items", Number(expected, "ItemID"), Number(actual, "ItemID"), context);
            if (loot == 2) Reference("Equipment", Number(expected, "EquipmentID"), Number(actual, "EquipmentID"), context);
        });
    if (IsCampaignTroop(id)) monsters++;
}
var troops = 0;
foreach (var (source, native) in Authored("Troops"))
{
    var context = $"Troop {Read(native, "Name")}";
    bool campaignTroop = IsCampaignTroop(Number(source, "ID"));
    bool archiveTroop = Number(source, "ID") >= 2600;
    if (archiveTroop) archiveTroops.Add(Number(native, "ID"));
    Check(CheckRows(source, native, "Members", context, (expected, actual) =>
    {
        Reference("Monsters", Number(expected, "MonsterID"), Number(actual, "MonsterID"), context);
        EqualFields(expected, actual, context, "PosX", "PosY", "PosZ", "BeginBattleDead");
        if (archiveTroop) archiveTroopMembers.Add(Number(actual, "MonsterID"));
    }) > 0, $"{context} must have a member");
    if (campaignTroop) troops++;
}
var veteranCount = Rows(authored, "Monsters").Count(row => IsVeteran(Number(row, "ID")));
Check((veteranCount == 0 || veteranCount == veteranRealmCount) &&
      monsters == 36 + veteranCount && troops == 36 + veteranCount && monsterScripts >= monsters,
      "Campaign monster, troop or script count is incomplete");
foreach (var (source, native) in Authored("Sparks"))
    EqualFields(source, native, "Spark profile", "HazardImmune", "AlertDist", "AggroDist", "WanderType");
Console.WriteLine($"PASS {monsters} custom monsters, {monsterScripts} monster action references and {troops} troops");

var mapItems = new Dictionary<int, object>();
var hasMap = (bool[])Field(biomeType, "HAS_MAP").GetValue(null);
foreach (var (source, native) in Authored("Items"))
{
    if (Read(source, "AbilityID") is int ability)
        Reference("Abilities", ability, Number(native, "AbilityID"), $"Item {Read(native, "Name")}");
    if (Read(source, "MapForBiomeID") is int biome)
    {
        EqualFields(source, native, $"Chart {Read(native, "Name")}", "MapForBiomeID");
        Check(biome > 0 && biome < stockBiomes.Length && stockBiomes.GetValue(biome) != null &&
              Resolve("Biomes", biome) == biome && hasMap[biome], $"Chart biome {biome} is absent, remapped or inactive");
        mapItems.Add(biome, native);
    }
}
var authoredLocalBiomes = Authored("Biomes").Where(pair => mapItems.ContainsKey(Number(pair.Native, "ID"))).ToArray();
Check(mapItems.Count == 27 && authoredLocalBiomes.Length == 27, "Expected 27 independently mapped settlements and dungeons");
var expectedLayerCounts = new Dictionary<int, int> { { 1, 10 }, { 4, 8 }, { 5, 9 } };
var layers = new Dictionary<int, int>();
foreach (var (source, native) in authoredLocalBiomes)
{
    var id = Number(native, "ID");
    EqualFields(source, native, $"Biome {id}", "MapLayer", "BaseID", "IsMapOnly", "IsMapAlt");
    Check(Number(native, "BaseID") == 0 && !(bool)Read(native, "IsMapOnly") && !(bool)Read(native, "IsMapAlt") &&
          mapItems.ContainsKey(id), $"Biome {id} is missing an independent, usable chart");
    var layer = Number(native, "MapLayer");
    layers[layer] = layers.TryGetValue(layer, out var count) ? count + 1 : 1;
}
Check(expectedLayerCounts.Count == layers.Count &&
      expectedLayerCounts.All(entry => layers.TryGetValue(entry.Key, out var count) && count == entry.Value),
    "Wrong count of native settlement, outer dungeon or inner dungeon layers");

var partyType = TypeOf("PartyData.Party");
var party = FormatterServices.GetUninitializedObject(partyType);
var variables = Create(TypeOf("PartyData.EntityVariableCollection"));
var fieldState = FormatterServices.GetUninitializedObject(TypeOf("Field.FieldState"));
Write(party, "EntityVariables", variables);
Write(party, "Atlas", Create(TypeOf("PartyData.AtlasCollection")));
Write(party, "Items", Create(TypeOf("PartyData.ItemCollection")));
Write(party, "DiscardedItems", Create(TypeOf("PartyData.ItemCollection")));
Write(party, "Achievements", Create(TypeOf("PartyData.AchievementCollection")));
var mods = FormatterServices.GetUninitializedObject(TypeOf("PartyData.ModsCollection"));
var modList = Create(Field(mods.GetType(), "_mods").FieldType);
Write(mods, "_mods", modList);
Call(modList.GetType(), modList, "Add", header);
Write(party, "Mods", mods);
Static("SangServices", "Party", party);

if (Environment.GetEnvironmentVariable("HOLLOW_STAR_AUDIO_PROBE") == "1")
    NativeAudioChecks.Run(game, gameDirectory, party, fieldState, authored, manager);

if (Environment.GetEnvironmentVariable("HOLLOW_STAR_PLAYER_PROBE") == "1")
{
    Check(partyType.GetMethod("HSCreatePlayer", members) != null, "Missing customizable protagonist entry point");
    var textures = Field(TypeOf("Gfx.Cache"), "_textures");
    var cache = (System.Collections.IDictionary)Create(textures.FieldType);
    cache.Add("System/NullTexture", null);
    textures.SetValue(null, cache);
    var dummyMembers = Field(TypeOf("Window.WindowHelper"), "_dummyMembers");
    dummyMembers.SetValue(null, Create(dummyMembers.FieldType));
    Static("SangServices", "FieldState", fieldState);
    Static("SangServices", "Randomizer", Create(TypeOf("PartyData.Randomizer")));
    Static("SangData.CVocab", "_RANDOM_NAMES_M_ORDER", new List<int>());
    Static("SangData.CVocab", "_RANDOM_NAMES_F_ORDER", new List<int>());
    Call(TypeOf("PartyData.CParty"), null, "Initialize");
    Call(TypeOf("Battle.HMotion"), null, "Initialize");
    if (releaseV10 || (string)Read(authored, "Version") == "1.0.1")
    {
        Call(TypeOf("Common.ListHelper"), null, "Initialize");
        var vocabulary = Create(TypeOf("SangData.SangSystemVocabGeneral"));
        foreach (var term in vocabulary.GetType().GetFields(members).Where(field => !field.IsStatic && field.FieldType == typeof(string)))
            term.SetValue(vocabulary, term.Name);
        Static("SangData.CVocab", "G", vocabulary);
        Static("Audio.AudioManager", "_effectManager", Create(TypeOf("Audio.Disabled.DisabledEffectManager")));
        var appearances = Rows(manager, "Genders").Where(row => Number(row, "ID") < 2).ToArray();
        Check(appearances.Length == 2 && appearances.All(row => row.GetType().GetFields(members)
            .Where(field => field.Name.StartsWith("Boost", StringComparison.Ordinal))
            .All(field => !(bool)field.GetValue(row))), "Both appearances must have neutral, identical stat modifiers");
        Check((string)Call(partyType, null, "HSAppearanceDetailText", "Slight Boost To") == "Appearance Only",
              "The appearance detail screen still promises stat bonuses");
        var editorType = TypeOf("Window.Title.WindowMemberSetup");
        var titlePartyType = TypeOf("Window.Title.WindowPartySetup");
        var titleGenderType = TypeOf("Window.Title.WindowGenderOptions");
        var titleClassType = TypeOf("Window.Title.WindowJobOptions");
        var titleDifficultyType = TypeOf("Window.Title.WindowTitleDifficultySelect");
        foreach (var type in new[] { editorType, titlePartyType, titleGenderType, titleClassType, titleDifficultyType })
        foreach (var name in new[] { "Setup", "UpdateInput", "RefreshContent" })
            System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(
                type.GetMethods(members).Single(method => method.Name == name && method.DeclaringType == type).MethodHandle);

        object Draft()
        {
            object draft = Create(partyType);
            Static("SangServices", "Party", draft);
            Call(partyType, draft, "Setup");
            var book = Read(draft, "Mods");
            Call(book.GetType(), book, "AddMod", header);
            Call(book.GetType(), book, "AddIDMap", idMap);
            Call(Read(draft, "RandomizerMapping").GetType(), Read(draft, "RandomizerMapping"), "Clear");
            Write(draft, "Difficulty", Published("Difficulties", 0));
            Call(partyType, null, "HSResetTitleHeroChoices");
            return draft;
        }
        bool Ready() => (bool)Call(partyType, null, "HSTitleHeroReady");
        var skin = TypeOf("Window.MenuSkin");
        Static("Window.CWindow", "MENU_SKINS", Array.CreateInstance(skin, 20));
        var baseWindow = TypeOf("Window.WindowBase");
        object WindowMenu(object window) => Field(baseWindow, "Menu").GetValue(window);
        System.Collections.IList MenuItems(object menu) => (System.Collections.IList)Read(menu, "Items");
        void Select(object menu, int row) => Call(menu.GetType(), menu, "set_SelectedIndex", row);
        for (int appearance = 0; appearance < 2; appearance++)
        for (int startingJob = 0; startingJob < 24; startingJob++)
        {
            var draft = Draft();
            var lead = Records(draft, "Members").GetValue(0);
            Check((bool)Call(partyType, null, "HSUsesTitleHeroSetup") && !Ready(), "Title setup opened with stale confirmations");
            var editor = FormatterServices.GetUninitializedObject(editorType);
            Write(editor, "_member", lead);
            var jobRecord = Published("Jobs", startingJob);
            var genderRecord = Published("Genders", appearance);
            string appearanceName = (string)Call(partyType, null, "HSTitleAppearanceName", genderRecord);
            Check(appearanceName == (appearance == 0 ? "Hero" : "Heroine"), "Title appearance name changed");
            Call(editorType, editor, "CaptureTextInput", " ");
            Check(!Ready() && Number(draft, "HSTitleHeroChoices") == 0, "Whitespace confirmed a title name");
            Write(lead, "Job", jobRecord);
            Write(lead, "Gender", genderRecord);
            Call(partyType, null, "HSConfirmTitleHeroChoice", lead, 1);
            Call(partyType, null, "HSConfirmTitleHeroChoice", lead, 4);
            Check(!Ready(), "Name was optional at the title");
            Call(editorType, editor, "CaptureTextInput", "  Rowan Vale  ");
            Check(Ready() && (string)Read(lead, "Name") == "Rowan Vale", "A valid title name did not confirm");
            string StatSnapshot(object member) => string.Join("|", Read(member, "Stats").GetType().GetFields(members)
                .Where(field => !field.IsStatic && field.FieldType == typeof(int))
                .Select(field => field.Name + "=" + field.GetValue(Read(member, "Stats"))));
            Call(lead.GetType(), lead, "SetGender", Published("Genders", 0));
            var heroStats = StatSnapshot(lead);
            Call(lead.GetType(), lead, "SetGender", Published("Genders", 1));
            Check(StatSnapshot(lead) == heroStats, $"Appearance changes stats for class {startingJob}");
            Call(lead.GetType(), lead, "SetGender", genderRecord);
            if (appearance == 1 && startingJob == 23)
            {
                Call(partyType, draft, "SetupNewGame");
            }
            else
                Call(partyType, draft, "HSFinishTitleNewGame");
            var created = Records(draft, "HSRosterMembers").GetValue(24);
            var flags = Read(draft, "EntityVariables");
            Check(created != null && !ReferenceEquals(created, lead) && (string)Read(created, "Name") == "Rowan Vale" &&
                  Number(Read(created, "Gender"), "ID") == appearance && Number(Read(created, "Job"), "ID") == startingJob &&
                  ((int[])Read(draft, "HSActiveHeroIds")).SequenceEqual(new[] { 24, -1, -1, -1 }) &&
                  ((bool[])Read(draft, "HSRecruited")).Take(24).All(joined => !joined) && !Ready() &&
                  (bool)Call(flags.GetType(), flags, "GetGlobalFlag", "HS_OriginCommitted") &&
                  (bool)Call(flags.GetType(), flags, "GetGlobalFlag", "HS_TitleArrival"),
                  $"Title construction lost appearance {appearance}, class {startingJob}, name, or starting roster");
        }
        var menuDraft = Draft();
        var titleWindow = Create(titlePartyType);
        var creationWindow = Create(editorType);
        Write(creationWindow, "_windowPartySetup", titleWindow);
        var titleMenu = WindowMenu(titleWindow);
        var creationMenu = WindowMenu(creationWindow);
        Call(titlePartyType, titleWindow, "RefreshContent");
        Check(MenuItems(titleMenu).Count == 2 && (string)Call(partyType, null, "HSTitleContinueLabel") == "Create Hero",
              "An incomplete hero must have a single Create Hero action");
        Select(titleMenu, 0);
        Call(editorType, creationWindow, "RefreshContent");
        Check(MenuItems(creationMenu).Count == 4 && (int)Call(creationMenu.GetType(), creationMenu, "get_SelectedIndex") == 2 &&
              (string)Read(MenuItems(creationMenu)[3], "_text") == "Start Game",
              "The editor should offer three fields and one Start Game action and focus Appearance first");
        Check(Number(creationMenu, "LinesCount") == 4 && Number(creationWindow, "_lines") == 4,
              "All four hero editor rows must fit without scrolling");
        var fieldLabels = MenuItems(creationMenu).Cast<object>().Take(3)
            .Select(row => (string)Read(Read(row, "_menuItem"), "_label")).ToArray();
        Check(fieldLabels.SequenceEqual(new[] { "Name", "Class", "Appearance" }),
              "Hero creation must offer exactly one Name, Class, and Appearance entry");
        Call(editorType, creationWindow, "RefreshContent");
        Check(MenuItems(creationMenu).Count == 4, "Refreshing the editor duplicated a row");
        var menuLead = Records(menuDraft, "Members").GetValue(0);
        Call(TypeOf("Window.CWindow"), null, "InitializeSortedLists");
        var inputType = TypeOf("Input.InputState");
        object Input(int button)
        {
            var input = FormatterServices.GetUninitializedObject(inputType);
            var pressed = new bool[16];
            pressed[button] = true;
            Write(input, "Input", pressed);
            return input;
        }
        void StubDetail(object window, string field) =>
            Write(window, field, FormatterServices.GetUninitializedObject(Field(window.GetType(), field).FieldType));
        object Picker(Type type, string detailField)
        {
            var picker = Create(type);
            Write(picker, "_member", menuLead);
            StubDetail(picker, "_windowTitleMemberSummary");
            StubDetail(picker, detailField);
            Call(type, picker, "RefreshContent");
            return picker;
        }
        var genderPicker = Picker(titleGenderType, "_windowTitleGenderDetails");
        Check(MenuItems(WindowMenu(genderPicker)).Count == 2, "Title must offer both appearances");
        Call(titleGenderType, genderPicker, "UpdateInput", Input(5));
        Check(Number(menuDraft, "HSTitleHeroChoices") == 0, "Back confirmed an appearance");
        Select(WindowMenu(genderPicker), 1);
        Call(titleGenderType, genderPicker, "UpdateInput", Input(4));
        Call(editorType, creationWindow, "RefreshContent");
        Check((int)Call(creationMenu.GetType(), creationMenu, "get_SelectedIndex") == 0, "Appearance did not advance to Name");
        Check((string)Read(MenuItems(creationMenu)[3], "_text") == "Start Game", "A second name action appeared after choosing appearance");
        Call(editorType, creationWindow, "CaptureTextInput", "Rowan");
        Call(editorType, creationWindow, "RefreshContent");
        Check((int)Call(creationMenu.GetType(), creationMenu, "get_SelectedIndex") == 1, "Name did not advance to Class");
        Check((string)Read(MenuItems(creationMenu)[3], "_text") == "Start Game", "The start action changed after entering the name");
        var classPicker = Picker(titleClassType, "_windowTitleJobDetails");
        Check(MenuItems(WindowMenu(classPicker)).Count == 24, "Title must present all 24 starting classes");
        Call(titleClassType, classPicker, "UpdateInput", Input(5));
        Check(!Ready(), "Back confirmed a class");
        Select(WindowMenu(classPicker), 23);
        Call(titleClassType, classPicker, "UpdateInput", Input(4));
        Call(editorType, creationWindow, "RefreshContent");
        Call(titlePartyType, titleWindow, "RefreshContent");
        Check(MenuItems(creationMenu).Count == 4 && (int)Call(creationMenu.GetType(), creationMenu, "get_SelectedIndex") == 3 &&
              (string)Call(partyType, null, "HSTitleContinueLabel") == "Start Game" &&
              (string)Read(MenuItems(creationMenu)[3], "_text") == "Start Game",
              "A complete hero must have a visible Start Game action");
        var difficultyWindow = Create(titleDifficultyType);
        Write(titleWindow, "_windowTitleDifficultySelect", difficultyWindow);
        StubDetail(difficultyWindow, "_windowTitleDifficultyDetails");
        StubDetail(creationWindow, "_windowTitleMemberSummary");
        Write(creationWindow, "_windowJobOptions", classPicker);
        Write(creationWindow, "_windowGenderOptions", genderPicker);
        StubDetail(creationWindow, "_windowTextInput");
        // Navigation runs headless. Difficulty text layout itself needs loaded graphics fonts.
        var difficultyList = Field(TypeOf("Window.CWindow"), "SORTED_DIFFICULTIES");
        var originalList = difficultyList.GetValue(null);
        difficultyList.SetValue(null, Create(difficultyList.FieldType));
        try { Call(editorType, creationWindow, "UpdateInput", Input(4)); }
        finally { difficultyList.SetValue(null, originalList); }
        Check(ReferenceEquals(Field(baseWindow, "_back").GetValue(difficultyWindow), creationWindow) &&
              Number(difficultyWindow, "State") == 5,
              "Start Game in the hero editor did not open difficulty selection directly");
        // The linked editor is verified above. Avoid its graphics-only summary refresh in this fixture.
        Field(baseWindow, "_back").SetValue(difficultyWindow, null);
        Call(titleDifficultyType, difficultyWindow, "UpdateInput", Input(5));
        Check(Ready() && (string)Read(menuLead, "Name") == "Rowan", "Difficulty Back lost the title character");
        Console.WriteLine("PASS all 48 title appearance/class pairs create one named Lantern Court protagonist before field start");
        Console.WriteLine("PASS four visible hero editor rows with one Name entry, Start Game opens difficulty, and Back preserves the hero");
    }
    var playerTest = Create(partyType);
    Static("SangServices", "Party", playerTest);
    Call(partyType, playerTest, "Setup");
    var playerFlags = Read(playerTest, "EntityVariables");
    var slots = Records(playerTest, "Members");
    var randomizerMapping = Read(playerTest, "RandomizerMapping");
    Call(randomizerMapping.GetType(), randomizerMapping, "Clear");
    var playerMods = Create(mods.GetType());
    Call(playerMods.GetType(), playerMods, "AddMod", header);
    Call(playerMods.GetType(), playerMods, "AddIDMap", idMap);
    Write(playerTest, "Mods", playerMods);
    Write(playerTest, "Difficulty", Rows(manager, "Difficulties").Single(row => (string)Read(row, "Name") == "Normal"));
    Static("SangServices", "Party", playerTest);
    Call(partyType, playerTest, "HSBeginGhostStart");
    var roster = Records(playerTest, "HSRosterMembers");
    var isRecruited = (bool[])Read(playerTest, "HSRecruited");
    var activeIds = (int[])Read(playerTest, "HSActiveHeroIds");

    Check(roster.Length == 25 && isRecruited.Length == 25 && !isRecruited.Any(value => value),
          "Fresh Lantern Court must leave all 24 named companions unrecruited");
    bool Pick(int job, string name) => (bool)Call(partyType, playerTest, "HSCreatePlayer", job, name);
    Check(!Pick(-1, "Aster") && !Pick(24, "Aster") && !Pick(0, " ") &&
          !Pick(0, "abcdefghijklmnopq") && !Pick(0, null), "Invalid protagonist input was accepted");
    Call(playerFlags.GetType(), playerFlags, "SetGlobalNumber", "HS_PlayerGender", 1);
    var nameWindowType = TypeOf("Window.Shared.WindowTextInput");
    var nameWindow = FormatterServices.GetUninitializedObject(nameWindowType);
    Write(nameWindow, "HSPlayerNameOwner", playerTest);
    Check((bool)Call(nameWindowType, nameWindow, "HSCapturePlayerName", " Aster "),
          "Native naming callback could not accept the chosen name");
    var setupActionType = TypeOf("Field.EntityAction.EntityAction");
    Call(setupActionType, null, "HSHandlePlayerSetupFlag", playerFlags, "HS_PlayerClass_00", true, null);
    Check(!Pick(1, "Other"), "Protagonist should be created once");
    var hero = roster.GetValue(24);
    var heroType = hero.GetType();
    Check(ReferenceEquals(hero, slots.GetValue(0)) && activeIds.SequenceEqual(new[] {24, -1, -1, -1}) &&
          Number(playerTest, "HSOriginHeroId") == 24 &&
          (string)Read(hero, "Name") == "Aster" && Number(Read(hero, "Job"), "ID") == 0 &&
          Number(Read(hero, "Gender"), "ID") == 1 && Read(playerTest, "HSPendingPlayerName") == null &&
          isRecruited[24] && !isRecruited.Take(24).Any(value => value) &&
          (bool)Call(playerFlags.GetType(), playerFlags, "GetGlobalFlag", "HS_OriginCommitted"),
          "Native creation must distinguish protagonist identity, starting class and recruitment");

    bool hasRecruitCatchUp = heroType.GetMethod("HSInitializeRecruitProgress", members) != null;
    int recruitLevel = hasRecruitCatchUp ? 12 : 1;
    var levelTable = (int[])Field(TypeOf("PartyData.CParty"), "EXP_REQ").GetValue(null);
    int recruitXp = levelTable.Skip(1).Take(recruitLevel - 1).Sum();
    int recruitJp = recruitXp * 9 / 100;
    var heroLevels = Read(hero, "Levels");
    if (hasRecruitCatchUp)
    {
        Call(heroLevels.GetType(), heroLevels, "CollectExp", recruitXp, hero);
        Check(Number(heroLevels, "Level") == recruitLevel, "The late-recruit fixture failed to level its protagonist");
    }

    string RecruitFlag(int id) => $"HS_Recruited_{id:00}";
    bool Flag(string key) => (bool)Call(playerFlags.GetType(), playerFlags, "GetGlobalFlag", key);
    void SetFlag(string key) => Call(playerFlags.GetType(), playerFlags, "SetGlobalFlag", key, true);
    bool releaseRecruitment = releaseV10 || (string)Read(authored, "Version") is "1.0.0" or "1.0.1";
    Action reloadCompanions = null;
    var relocations = new List<(object Home, object Gaia)>();
    if (releaseRecruitment)
    {
        Call(TypeOf("Field.CField"), null, "InitializePhysics");
        var residentKeys = Rows(authored, "Entities").Where(row => Read(row, "NpcData") != null)
            .ToDictionary(row => (string)Read(Read(row, "NpcData"), "Key"));
        object Companion(string key)
        {
            var source = residentKeys[key];
            var published = Call(managerType, manager, "GetModdedEntity", Resolve("Entities", Number(source, "ID")));
            var npc = Read(published, "NpcData");
            var outfit = Rows(npc, "Outfits").Single();
            var texture = (string)Read(outfit, "TextureKey");
            if (!cache.Contains(texture)) cache.Add(texture, null);
            return published;
        }

        var voxel = FormatterServices.GetUninitializedObject(TypeOf("Voxel.VoxelWorld"));
        var boundsField = Field(voxel.GetType(), "_globalIndexBounds");
        var bounds = Activator.CreateInstance(boundsField.FieldType);
        Write(bounds, "XPos", 15);
        Write(bounds, "ZPos", 15);
        boundsField.SetValue(voxel, bounds);
        var chunkType = TypeOf("Voxel.VoxelChunk");
        var empty = FormatterServices.GetUninitializedObject(chunkType);
        var chunks = Array.CreateInstance(chunkType, 16, 16, 16);
        for (int x = 0; x < 16; x++)
        for (int y = 0; y < 16; y++)
        for (int z = 0; z < 16; z++)
            chunks.SetValue(empty, x, y, z);
        Write(voxel, "_chunks", chunks);
        Write(voxel, "_invalidChunk", empty);

        var entityManagerType = TypeOf("Field.Entity.EntityManager");
        var placementPhysics = TypeOf("Field.PhysicsEngine");
        var physics = FormatterServices.GetUninitializedObject(placementPhysics);
        var physicsNpcs = (System.Collections.IList)Create(Field(placementPhysics, "_npcs").FieldType);
        Write(physics, "_npcs", physicsNpcs);
        var entities = Create(entityManagerType);
        Call(entityManagerType, entities, "Initialize", voxel, physics);
        Static("Field.EntityAction.EntityAction", "_entityManager", entities);
        var nativeActions = FormatterServices.GetUninitializedObject(setupActionType);
        var npcs = (System.Collections.IList)Read(entities, "Npcs");
        object Spawn(object record)
        {
            Call(entityManagerType, entities, "SpawnEntity", record);
            return npcs.Cast<object>().SingleOrDefault(npc => Number(npc, "ID") == Number(record, "ID"));
        }
        IEnumerable<object> Steps(object record)
        {
            foreach (var page in Rows(Read(record, "NpcData"), "Pages"))
            {
                IEnumerable<object> Visit(object script, string steps)
                {
                    foreach (var step in Rows(script, steps))
                    {
                        yield return step;
                        if (Value(step, "ActionType") != 3) continue;
                        foreach (var child in Visit(Read(step, "Data"), "ConditionActionsTrue")) yield return child;
                        foreach (var child in Visit(Read(step, "Data"), "ConditionActionsFalse")) yield return child;
                    }
                }
                foreach (var step in Visit(page, "Actions")) yield return step;
            }
        }

        for (var companion = 0; companion < 24; companion++)
        {
            SetFlag(RecruitFlag(companion));
            var home = Companion($"HS_Hero_{companion:00}");
            var gaia = Companion($"HS_GaiaCompanion_{companion:00}");
            relocations.Add((home, gaia));
            object local = Spawn(home);
            object earlyArrival = Spawn(gaia);
            Check(local != null && earlyArrival == null,
                $"Companion {companion} pre-recruitment state home={local != null} gaia={earlyArrival != null} flag={Flag(RecruitFlag(companion))}; " +
                $"native NPCs {string.Join(",", npcs.Cast<object>().Select(npc => (string)Read(npc, "Key") + "/" + Number(npc, "ID")))}");
        }
        Check(!isRecruited.Take(24).Any(value => value) && Enumerable.Range(0, 24).All(id => !Flag(RecruitFlag(id))),
              "Recruitment flags or the bank accepted a companion before Nan's charge");
        Console.WriteLine("PASS native roster and persistent recruit flags reject all 24 companions before Nan's charge");
        SetFlag("THS_CONCORD_BEGUN");
        for (var companion = 0; companion < relocations.Count; companion++)
        {
            var (home, gaia) = relocations[companion];
            var actor = Spawn(home);
            var body = Read(actor, "Entity");
            SetFlag(RecruitFlag(companion));
            var refresh = Steps(home).Single(step => Value(step, "ActionType") == 48);
            Call(setupActionType, nativeActions, "InterpretNpcActionStep", refresh);
            Check(!npcs.Contains(actor) && !physicsNpcs.Contains(body), $"Companion {companion} did not leave the local NPC and physics lists");
            Check(Spawn(home) == null && Spawn(gaia) != null, $"Companion {companion} did not move to Gaia");
        }

        var gaiaFirst = relocations[0].Gaia;
        var gaiaActor = Spawn(gaiaFirst);
        Write(playerTest, "HSLeaderHeroId", 0);
        Check((int)Call(gaiaActor.GetType(), gaiaActor, "HSHallHeroVisibility") == 0,
            "The walking companion duplicates their own NPC actor at headquarters");
        Write(playerTest, "HSLeaderHeroId", 24);

        void CheckReloadedHome()
        {
            foreach (var existing in npcs.Cast<object>().ToArray())
                Call(entityManagerType, entities, "DespawnNpc", existing);
            int savedLeader = Number(playerTest, "HSLeaderHeroId");
            for (int id = 0; id < relocations.Count; id++)
            {
                var (home, gaia) = relocations[id];
                Check(Spawn(home) == null, $"Recruited companion {id} returned to their old location");
                var actor = Spawn(gaia);
                Check((actor != null) == (id != savedLeader), $"Companion {id} has the wrong Gaia visibility with leader {savedLeader}");
                if (actor != null)
                    Call(entityManagerType, entities, "DespawnNpc", actor);
            }
            if (savedLeader >= 0 && savedLeader < 24)
            {
                Write(playerTest, "HSLeaderHeroId", 24);
                Check(Spawn(relocations[savedLeader].Gaia) != null,
                    "Returning control to the protagonist did not restore the companion at Gaia");
                Write(playerTest, "HSLeaderHeroId", savedLeader);
            }
        }
        reloadCompanions = CheckReloadedHome;
        Console.WriteLine("PASS native spawn and targeted dialogue refresh moved all 24 companions from their home sites to Gaia's Spear");
    }
    else
    {
        for (var companion = 0; companion < 24; companion++)
            SetFlag(RecruitFlag(companion));
    }
    var warrior = roster.GetValue(0);
    Check(isRecruited.Take(24).All(value => value) && roster.Cast<object>().Distinct().Count() == 25 &&
          ReferenceEquals(hero, slots.GetValue(0)) && ReferenceEquals(warrior, slots.GetValue(1)) &&
          Number(Read(warrior, "Job"), "ID") == 0 && Number(Read(hero, "Job"), "ID") == 0,
          "All named recruits, including the player's duplicate starting class, must be independently recruitable");
    Check((bool)Call(partyType, playerTest, "HSIsPlayerMember", hero) &&
          !(bool)Call(partyType, playerTest, "HSIsPlayerMember", warrior), "Player identity must use the roster object");

    if (hasRecruitCatchUp)
    {
        for (int id = 0; id < 24; id++)
        {
            var recruit = roster.GetValue(id);
            var job = Read(recruit, "Job");
            Check(Number(Read(recruit, "Levels"), "Level") == recruitLevel && Number(job, "ID") == id &&
                  (int)Call(heroType, recruit, "HSGetJobEarnedJP", job) == recruitJp,
                  $"Companion {id} did not join with the player level and its own earned job ranks");
        }
        var recruitAbilities = (int[])Read(warrior, "LearnedAbilities");
        Check(Rows(manager, "Abilities").Any(ability =>
                Number(ability, "JP") > 0 && recruitAbilities[Number(ability, "ID")] >= 2 &&
                ((int[])Read(Read(warrior, "Job"), "AbilityIDs")).Contains(Number(ability, "ID"))),
              "A late Warrior did not arrive with any ranked combat ability already learned");
        Call(heroLevels.GetType(), heroLevels, "CollectExp", levelTable[recruitLevel], hero);
        SetFlag(RecruitFlag(0));
        Check(ReferenceEquals(warrior, roster.GetValue(0)) && Number(Read(warrior, "Levels"), "Level") == recruitLevel,
              "Rewriting a recruitment flag reapplied catch-up to an existing companion");
        for (int job = 0; job < 24; job++)
            Check((bool)Call(partyType, playerTest, "HSSwitchPlayerJob", job) && Number(Read(hero, "Job"), "ID") == job,
                  $"The protagonist could not switch directly to job {job}");
        Check((bool)Call(partyType, playerTest, "HSSwitchPlayerJob", 0), "Could not restore the protagonist's fixture job");
        Console.WriteLine("PASS all 24 playable recruits catch up to the protagonist, learn their earned ranks, and keep progress on repeat recruitment");
        Console.WriteLine("PASS protagonist can choose any of the 24 jobs");
    }

    var first = Read(hero, "Job");
    var second = Published("Jobs", 5);
    var jp = Read(hero, "JP");
    Call(jp.GetType(), jp, "CollectJP", first, 13);
    Check((bool)Call(partyType, playerTest, "HSRemoveHero", 0), "Could not bench player");
    var appearanceProgressFields = new[] {
        "Name", "Job", "SubJob", "Levels", "JP", "HSJobEarnedJP", "LearnedJobs",
        "LearnedAbilities", "LearnedPassives", "Equipment", "Passives", "AutoAbilityID",
        "HSInheritedAbilityId", "HSInheritedAbilityJobId",
    };
    var serializeAppearanceProgress = serializers.GetMethod("SerializeObject", new[] { typeof(object) });
    string AppearanceProgress() => (string)serializeAppearanceProgress.Invoke(null, new object[] {
        appearanceProgressFields.ToDictionary(field => field, field => Read(hero, field)),
    });
    var progressBeforeAppearance = AppearanceProgress();
    var companionAppearance = Read(warrior, "Gender");
    var statsBeforeAppearance = string.Join("|", Read(hero, "Stats").GetType().GetFields(members)
        .Where(field => !field.IsStatic && field.FieldType == typeof(int))
        .Select(field => field.Name + "=" + field.GetValue(Read(hero, "Stats"))));
    var hpBeforeAppearance = Number(hero, "HPCurrent");
    var mpBeforeAppearance = Number(hero, "MPCurrent");
    Check(!(bool)Call(partyType, playerTest, "HSChangePlayerAppearance", -1) &&
          !(bool)Call(partyType, playerTest, "HSChangePlayerAppearance", 2),
          "Invalid appearance choices must be rejected");
    foreach (int appearance in new[] { 0, 1, 0, 1 })
    {
        Call(setupActionType, null, "HSHandlePlayerSetupFlag", playerFlags, $"HS_Appearance_{appearance}", true, null);
        Check(Number(Read(hero, "Gender"), "ID") == appearance &&
              (int)Call(playerFlags.GetType(), playerFlags, "GetGlobalNumber", "HS_PlayerGender") == appearance &&
              ReferenceEquals(Read(warrior, "Gender"), companionAppearance) &&
              ReferenceEquals(Read(hero, "JP"), jp) && ReferenceEquals(Read(hero, "Job"), first) &&
              Number(hero, "HPCurrent") == hpBeforeAppearance && Number(hero, "MPCurrent") == mpBeforeAppearance,
              "Changing a benched protagonist's appearance changed resources, progress, or a companion");
        var statsAfterAppearance = string.Join("|", Read(hero, "Stats").GetType().GetFields(members)
            .Where(field => !field.IsStatic && field.FieldType == typeof(int))
            .Select(field => field.Name + "=" + field.GetValue(Read(hero, "Stats"))));
        Check(statsAfterAppearance == statsBeforeAppearance, "Appearance keeper changed combat stats");
        Check(AppearanceProgress() == progressBeforeAppearance,
              "Appearance change altered name, class, level, job points, learned skills, passives, or equipment");
    }
    Console.WriteLine("PASS equal appearance stats for all 24 classes and repeated free NPC changes while the protagonist is benched");
    Check((bool)Call(partyType, playerTest, "HSSwitchPlayerJob", 5) &&
          ReferenceEquals(Read(hero, "Job"), second), "Changing the benched player's job should act on the real roster record");
    Call(jp.GetType(), jp, "CollectJP", second, 7);
    Check((bool)Call(partyType, playerTest, "HSSwitchPlayerJob", 0) &&
          (int)Call(jp.GetType(), jp, "GetCurrentJP", first) == 13 &&
          (int)Call(jp.GetType(), jp, "GetCurrentJP", second) == 7 &&
          (int)Call(Read(warrior, "JP").GetType(), Read(warrior, "JP"), "GetCurrentJP", first) == recruitJp,
          "JP should survive a job round trip without leaking into a same-class companion");
    Check((bool)Call(partyType, playerTest, "HSSwapHero", 24, 0) && ReferenceEquals(slots.GetValue(0), hero),
          "Benched player must be able to rejoin the active party");
    progressBeforeAppearance = AppearanceProgress();
    Check((bool)Call(partyType, playerTest, "HSChangePlayerAppearance", 0) &&
          Number(Read(hero, "Gender"), "ID") == 0 &&
          (bool)Call(partyType, playerTest, "HSChangePlayerAppearance", 1),
          "The active protagonist cannot change appearance in both directions");
    Check(AppearanceProgress() == progressBeforeAppearance,
          "Active appearance changes modified character identity, progress, skills, or equipment");
    Console.WriteLine("PASS appearance changes preserve name, class, level, all job JP, skills, passives and equipment while active or benched");
    slots.SetValue(warrior, 0);
    Call(partyType, playerTest, "HSRebindActive");
    Check(ReferenceEquals(slots.GetValue(0), hero), "Player identity must rebind from bank ID 24 on load");

    var staging = Environment.GetEnvironmentVariable("HOLLOW_STAR_PLAYER_NATIVE_SAVE_DIR");
    if (!string.IsNullOrEmpty(staging))
    {
        Call(heroType, null, "HSAwardOwnJobJP", jp, first, 500, hero);
        var rank = (int)Call(heroType, hero, "HSGetJobRank", first);
        Check(rank > 1 && (int)Call(heroType, hero, "HSGetJobEarnedJP", first) == 500,
              "Own battle rewards must raise the protagonist's first job rank");
        var expectedJp = (int)Call(jp.GetType(), jp, "GetCurrentJP", first);
        var scratch = Path.Combine(Path.GetFullPath(staging), "player-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(scratch, "Save"));
        Static("GameSystem", "SavePath", scratch + Path.DirectorySeparatorChar);
        Static("Dev.Logger", "_logExceptionToFile", true);
        Static("Dev.Logger", "_logFilename", "native-player-save.log");
        var saves = TypeOf("PartyData.SaveDataManager");
        Call(saves, null, "Initialize");
        Check((bool)Call(saves, null, "Save", 1, playerTest), "Native protagonist save failed");
        var loadResult = Call(saves, null, "Load", 1, false, playerTest);
        var saveLog = Path.Combine(scratch, "native-player-save.log");
        Check(Convert.ToInt32(loadResult) == 0, $"Native protagonist reload failed ({loadResult}): " +
              (File.Exists(saveLog) ? File.ReadAllText(saveLog) : "no logger output"));
        if (releaseRecruitment)
        {
            playerFlags = Read(playerTest, "EntityVariables");
            Check(Flag("THS_CONCORD_BEGUN") && Enumerable.Range(0, 24).All(id => Flag(RecruitFlag(id))),
                  "Reload dropped Nan's charge or one of the companion move flags");
            reloadCompanions();
            Console.WriteLine("PASS native save and reload agrees on all 24 regional departures and Gaia arrivals");
        }
        var storedBank = Records(playerTest, "HSRosterMembers");
        var stored = storedBank.GetValue(24);
        var storedJp = Read(stored, "JP");
        Check(storedBank.Length == 25 && !ReferenceEquals(stored, hero) &&
              ReferenceEquals(stored, Records(playerTest, "Members").GetValue(0)) &&
              Number(playerTest, "HSOriginHeroId") == 24 && (string)Read(stored, "Name") == "Aster" &&
              Number(Read(stored, "Gender"), "ID") == 1 &&
              (int)Call(Read(playerTest, "EntityVariables").GetType(), Read(playerTest, "EntityVariables"),
                  "GetGlobalNumber", "HS_PlayerGender") == 1 &&
              (int)Call(storedJp.GetType(), storedJp, "GetCurrentJP", first) == expectedJp &&
              (int)Call(storedJp.GetType(), storedJp, "GetCurrentJP", second) == 7 &&
              (int)Call(heroType, stored, "HSGetJobEarnedJP", first) == 500 &&
              (int)Call(heroType, stored, "HSGetJobRank", first) == rank &&
              Number(Read(storedBank.GetValue(0), "Job"), "ID") == 0,
              "Saved protagonist, appearance, job JP, active references or same-job companion changed");
        if (hasRecruitCatchUp)
        {
            var savedRecruit = storedBank.GetValue(0);
            int loadedLevel = Number(Read(savedRecruit, "Levels"), "Level");
            int loadedJp = (int)Call(heroType, savedRecruit, "HSGetJobEarnedJP", first);
            Check(loadedLevel == recruitLevel && loadedJp == recruitJp,
                  $"A late companion loaded at level {loadedLevel} with {loadedJp} earned JP, expected {recruitLevel}/{recruitJp}");
            var beforeLearn = (int[])Read(warrior, "LearnedAbilities");
            var afterLearn = (int[])Read(savedRecruit, "LearnedAbilities");
            var lost = Enumerable.Range(0, beforeLearn.Length)
                .Where(id => beforeLearn[id] >= 2 && afterLearn[id] < 2).ToArray();
            Check(lost.Length == 0, $"Save/reload lost late companion abilities {string.Join(",", lost)}");
        }
        Console.WriteLine("PASS native save-file round trip for 25 identities, name, appearance, active party and independent JP");
    }

    Static("SangServices", "Party", party);
    Console.WriteLine("PASS player creation, all 24 world companions including the duplicate job, job change from reserve, per-job JP and bank rebinding");
}

var physicsType = TypeOf("Field.PhysicsEntity");
var playerBody = FormatterServices.GetUninitializedObject(physicsType);
var sparkRuntime = TypeOf("Field.Entity.EntitySpark");
var playerType = TypeOf("Field.Player");
var playerEntity = FormatterServices.GetUninitializedObject(playerType);
Write(playerEntity, "Entity", playerBody);
var actionType = TypeOf("Field.EntityAction.EntityAction");
var sparkAction = FormatterServices.GetUninitializedObject(actionType);
Field(actionType, "_player").SetValue(null, playerEntity);
foreach (int biome in Enumerable.Range(150, 35))
{
    Write(playerBody, "BiomeID", (byte)biome);
    var safe = biome == 158 || biome == 183 || (biome >= 167 && biome <= 174);
    Check((bool)Call(sparkRuntime, null, "HSIsSafeSettlement", playerBody) == safe,
          $"Wrong encounter protection for biome {biome}");
    if (!safe) continue;
    Write(sparkAction, "_isActive", true);
    Call(actionType, sparkAction, "InterpretSparkAction");
    Check(!(bool)Read(sparkAction, "_isActive"), $"Queued encounter started in safe biome {biome}");
}
Console.WriteLine("PASS ten native safe biomes reject queued spark encounters");

if (releaseV10 || (string)Read(authored, "Version") is "1.0.0-rc.9" or "1.0.0-rc.10" or "1.0.0-rc.11" or "1.0.0-rc.12" or "1.0.0-rc.13" or "1.0.0" or "1.0.1")
{
    var processorType = TypeOf("Field.EntityAction.EntityActionProcessor");
    var processor = FormatterServices.GetUninitializedObject(processorType);
    var encounterGrid = File.ReadAllText(Path.Combine(gameDirectory, "HollowStarPatch", "travel-encounters.txt"));
    Check(encounterGrid.Length == 65536, "Missing travel encounter fixture map");
    int Zone(int x, int z) => (int)Call(processorType, null, "HSGetTravelZone", x, z);
    int Roll(int x, int z, int mount) => (int)Call(processorType, processor, "HSRollTravelTroop", x, z, mount);
    int State() => (int)Read(processor, "_hsTravelSteps");
    for (var i = 0; i < encounterGrid.Length; i++)
        Check(Zone(i % 256, i / 256) == encounterGrid[i] - 'a', "Engine travel grid differs from authored zones");
    Check(Zone(-1, 0) == 0 && Zone(0, 256) == 0, "Invalid travel coordinates should be safe");

    for (var type = 1; type <= 9; type++)
    {
        for (var id = 2118 + type * 2; id <= 2119 + type * 2; id++)
        {
            var mob = Published("Monsters", Resolve("Monsters", id));
            var troop = Published("Troops", Resolve("Troops", id));
            Check(Records(troop, "Members").Length == 1 &&
                  Number(Records(troop, "Members").GetValue(0), "MonsterID") == Number(mob, "ID") &&
                  Number(mob, "Exp") <= 42 && Number(mob, "Level") == 2,
                  "Overworld troop is missing its low-reward regional enemy");
        }
    }

    var land = Enumerable.Range(0, 65534).First(i => i % 256 < 254 && encounterGrid[i] == 'b' && encounterGrid[i + 1] == 'b' && encounterGrid[i + 2] == 'b');
    var x = land % 256;
    var z = land / 256;
    for (var sample = 0; sample < 200; sample++)
    {
        Call(processorType, processor, "HSResetTravelEncounters");
        Check(Roll(x, z, 0) == 0 && State() >= 30 && State() <= 50, "Invalid foot travel interval");
        for (var idle = 0; idle < 100; idle++)
            Check(Roll(x, z, 0) == 0, "Standing still emitted a travel encounter");
        var steps = State();
        for (var step = 1; step < steps; step++)
            Check(Roll(x + step % 2, z, 0) == 0, "Travel encounter occurred before the sampled interval");
        Check(new[] { 2120, 2121 }.Contains(Roll(x + steps % 2, z, 0)), "Wrong regional overworld encounter");
    }
    Check(Roll(255, 0, 5) == 0 && State() >= 46 && State() <= 66, "Invalid coastal ship encounter interval");
    Write(processor, "_hsTravelSteps", 1);
    Check(new[] { 2136, 2137 }.Contains(Roll(0, 0, 5)), "Ocean seam did not count as one sailing step");
    Check(Roll(1, 0, 0) == 0 && Roll(x, z, 3) == 0, "Foot in water or owl in flight rolled an encounter");
    foreach (var mount in new[] { 1, 7, 8, 10, 11, 12, 13, 14 })
    {
        Call(processorType, processor, "HSResetTravelEncounters");
        Roll(x, z, 0);
        Write(processor, "_hsTravelSteps", 1);
        for (var step = 0; step < 1000; step++)
            Check(Roll(x + step % 2, z, mount) == 0, $"Quintar mount {mount} rolled a random overworld battle");
        Check((int)Read(processor, "_hsTravelMode") == 0, "Quintar riding retained a pending foot encounter");
        Check(Roll(x, z, 0) == 0 && State() >= 30 && State() <= 50,
              "Dismounting a Quintar should begin a fresh walking interval");
    }
    Console.WriteLine("PASS all eight Quintar riding types suppress random overworld battles and safely reset walking encounters");
    Check(Roll(x, z, 0) == 0, "Arrival should start the travel interval");
    Write(processor, "_hsTravelSteps", 1);
    Check(Roll(x + 2, z, 0) == 0 && State() != 1, "A teleport consumed an encounter step");
    Check(Roll(128, 143, 0) == 0 && (int)Read(processor, "_hsTravelMode") == 0,
          "Gaia's Spear approach must clear the encounter interval");

    // Arm a real action queue with the mod's native remapped troop references.
    Write(mods, "_idMaps", maps);
    Static("SangServices", "FieldState", fieldState);
    Write(processor, "_player", playerEntity);
    foreach (var fieldName in new[] { "_queuedActions", "_actionPool" })
        Write(processor, fieldName, Create(Field(processorType, fieldName).FieldType));
    var queue = (System.Collections.ICollection)Read(processor, "_queuedActions");
    var coordinateType = Field(physicsType, "Coord").FieldType;
    var positionType = Field(physicsType, "Pos").FieldType;
    Write(playerBody, "Pos", Create(positionType, (float)x, 229f, (float)z));
    Write(playerBody, "Coord", Create(coordinateType, x + 1, 229, z));
    Write(playerBody, "IsGrounded", true);
    Write(playerBody, "BiomeID", (byte)185);
    Roll(x, z, 0);
    Write(processor, "_hsTravelSteps", 1);
    Write(fieldState, "IsPaused", true);
    Call(processorType, processor, "HSCheckTravelEncounter");
    Check(queue.Count == 0 && State() == 1, "Opening field menu should pause travel encounters");
    Write(fieldState, "IsPaused", false);
    Write(playerEntity, "_mountType", Enum.ToObject(Field(playerType, "_mountType").FieldType, 1));
    Call(processorType, processor, "HSCheckTravelEncounter");
    Check(queue.Count == 0, "Native Quintar movement queued a random battle");
    Write(playerEntity, "_mountType", Enum.ToObject(Field(playerType, "_mountType").FieldType, 0));
    Roll(x, z, 0);
    Write(processor, "_hsTravelSteps", 1);
    Call(processorType, processor, "HSCheckTravelEncounter");
    Check(queue.Count == 1, "Eligible overworld movement did not queue native battle action");
    Call(processorType, processor, "HSCheckTravelEncounter");
    Check(queue.Count == 1, "Busy processor started a second battle");
    var queuedAction = Call(queue.GetType(), queue, "Peek");
    var encounterSpark = Read(queuedAction, "_spark");
    var selectedTroop = Call(sparkRuntime, encounterSpark, "GetTroopData");
    Check(new[] { Resolve("Troops", 2120), Resolve("Troops", 2121) }.Contains(Number(selectedTroop, "ID")),
          "Battle action did not receive the native remapped troop");
    foreach (var id in new[] { 1900, 1901, 1910, 1931, 1971, 1991, 1992, 1993 })
        Check(Number(Published("Troops", Resolve("Troops", id)), "SortOrder") == id,
              "Patrol texture identifier changed while remapping");
    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(
        sparkRuntime.GetMethod("RefreshDifficultyRating", members).MethodHandle);
    Console.WriteLine("PASS native overworld travel pacing, protected approaches, wrap, menu and a queued remapped battle; patrol render hook compiled");
}

var relicMemberType = TypeOf("Battle.BattlerMember");
var relicMember = FormatterServices.GetUninitializedObject(relicMemberType);
Write(relicMember, "Job", Published("Jobs", 0));
var slotType = relicMemberType.GetMethod("CanEquip_Selectable", members).GetParameters()[0].ParameterType;
var accessory = Enum.ToObject(slotType, 4);
var relicSlot = Enum.ToObject(slotType, 5);
var ring = Published("Equipment", Resolve("Equipment", 1838));
var equipmentHelpers = TypeOf("SangData.HEquipment");
foreach (var id in Enumerable.Range(2100, 17))
{
    var relic = Published("Equipment", Resolve("Equipment", id));
    Check((bool)Call(relicMemberType, relicMember, "CanEquip_Selectable", relicSlot, relic) &&
          !(bool)Call(relicMemberType, relicMember, "CanEquip_Selectable", accessory, relic) &&
          Equals(Call(equipmentHelpers, null, "GetComparableSlotForEquipment", relicMember, relic), relicSlot),
          $"Equipment rejected or misrouted relic {id}");
}
Check(!(bool)Call(relicMemberType, relicMember, "CanEquip_Selectable", relicSlot, ring) &&
      Equals(Call(equipmentHelpers, null, "GetComparableSlotForEquipment", relicMember, ring), accessory),
      "Regular accessory leaked into the relic slot");
Console.WriteLine("PASS 17 relics are assigned to their native equipment row");

var voxelTypes = TypeOf("Voxel.CVoxel");
var inDirectory = Environment.CurrentDirectory;
try
{
    Environment.CurrentDirectory = gameDirectory;
    Call(voxelTypes, null, "InitializePrimitiveBuilders");
    Call(voxelTypes, null, "InitializeVoxelTypes");
}
finally
{
    Environment.CurrentDirectory = inDirectory;
}
var types = (Array)Field(voxelTypes, "TYPES").GetValue(null);
foreach (var id in new[] { 62, 216, 217 })
{
    var voxel = types.GetValue(id);
    bool ramp = id != 62;
    Check(Number(voxel, "ID") == id && Number(voxel, "PrimitiveBuilder") == (ramp ? 56 : 40) &&
          !(bool)Read(voxel, "IsInvalid") && !(bool)Read(voxel, "IsSlide") &&
          (bool)Read(voxel, "HasFacing") && (bool)Read(voxel, "CollidesSubUnit"),
          $"Native shape registry misconfigured walkable incline {id}");
    var treads = Rows(voxel, "BoundingBoxes").ToArray();
    Check(treads.Length == (ramp ? 4 : 2) &&
          treads.Select(tread => (float)Read(tread, "YPos"))
              .SequenceEqual(ramp ? new[] { 1f, .75f, .5f, .25f } : new[] { 1f, .5f }),
          $"Native incline {id} has invalid collision treads");
    var voxelInstanceType = TypeOf("Voxel.VoxelInstance");
    var block = Activator.CreateInstance(voxelInstanceType);
    Write(block, "TypeID", (byte)id);
    Write(block, "Lighting", (ushort)0x000F);
    var neighbors = Array.CreateInstance(voxelInstanceType, 3, 3, 3);
    neighbors.SetValue(block, 1, 1, 1);
    var vertexBuffer = Array.CreateInstance(TypeOf("Gfx.VoxelVertex"), 256);
    var builders = (Array)Field(voxelTypes, "PRIMITIVE_BUILDERS").GetValue(null);
    var mesh = builders.GetValue(ramp ? 56 : 40);
    var build = mesh.GetType().GetMethod("Build");
    var origin = Activator.CreateInstance(build.GetParameters()[2].ParameterType);
    var triangles = (int)build.Invoke(mesh, new object[] { vertexBuffer, 0, origin, neighbors });
    Check(triangles > 0, $"Native mesh builder emitted no incline geometry for {id}");
}
Console.WriteLine("PASS native stair and 45-degree wedge meshes with non-sliding collision treads");

var recipePath = Environment.GetEnvironmentVariable("HOLLOW_STAR_TERRAIN_CATALOG");
if (recipePath != null)
{
    var ids = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(recipePath), @"""id""\s*:\s*(\d+)");
    Check(ids.Count == 73, "The landscape atlas is missing authored variants");
    foreach (System.Text.RegularExpressions.Match match in ids)
    {
        var id = int.Parse(match.Groups[1].Value);
        var type = types.GetValue(id);
        Check(Number(type, "ID") == id && Number(type, "PrimitiveBuilder") == 1 && Number(type, "MaxVariant") == 0 && (bool)Read(type, "Collides") &&
              !(bool)Read(type, "IsInvalid"), $"Native terrain edge {id} is not a solid walking surface");
    }
    foreach (var id in new[] {166, 199, 200, 219})
    {
        var type = types.GetValue(id);
        Check(Equals(Read(type, "TexTopU"), Read(type, "TexSideU")) &&
              Equals(Read(type, "TexTopV"), Read(type, "TexSideV")),
              $"Natural rock {id} has a mismatched cliff face");
    }
    Console.WriteLine("PASS 73 native solid landscape materials, fixed texture variants and matched natural cliff faces");
}
for (var tile = 0; tile <= 255; tile++)
    Check((bool)Call(physicsType, null, "HSIsLandingPlain", (byte)tile) == (tile == 218),
          $"Owl accepted a forbidden tile {tile}");
var flightRef = Field(playerType, "HSActiveOwl");
flightRef.SetValue(null, playerEntity);
Write(playerEntity, "_mountType", Enum.ToObject(Field(playerType, "_mountType").FieldType, 3));
var vector3 = Field(physicsType, "Pos").FieldType;
foreach (var (height, expected) in new[] { (229f, 1), (238f, 0), (239f, -1) })
{
    Write(playerBody, "Pos", Create(vector3, 128f, height, 143f));
    Write(playerBody, "Vel", Create(vector3, 0f, 0f, 0f));
    Call(physicsType, playerBody, "HSApplyOwlForces");
    Check(Math.Sign((float)Read(Read(playerBody, "Vel"), "Y")) == expected,
          $"Native owl force moves away from cruise height at {height}");
}
Call(playerType, playerEntity, "SetMountType",
     Enum.ToObject(Field(playerType, "_mountType").FieldType, 0), null, false);
Check(Number(playerEntity, "_mountType") == 3, "Owl dismounted without a valid landing surface");
flightRef.SetValue(null, null);
Console.WriteLine("PASS native owl ascent, cruise, landing classification and unsafe dismount rejection");
Static("SangServices", "FieldState", fieldState);
var evaluator = TypeOf("Field.ConditionEvaluator");
bool Evaluate(object condition, object npc = null) => (bool)Call(evaluator, null, "EvaluateCondition", condition, npc);
// Sample centennial stats so the native Easy/Hard rounding leaves exact
// percentages. Use the actual loaded Party difficulty and monster recalc.
var difficultyFields = new[]
{
    "MonsterHPRate", "BossHPRate", "MonsterMPRate", "BossMPRate",
    "MonsterStrRate", "MonsterVitRate", "MonsterDexRate", "MonsterAgiRate", "MonsterMndRate",
    "MonsterSpiRate", "MonsterSpdRate", "MonsterLckRate", "MonsterPAtkRate", "MonsterPDefRate",
    "MonsterMDefRate", "MemberHitChanceMod", "MonsterHitChanceMod",
};
var expectedRates = new[]
{
    (Name: "Normal", Rates: new[] { 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 100, 0, 0 }),
    (Name: "Easy", Rates: new[] { 80, 80, 100, 100, 90, 90, 90, 80, 80, 90, 90, 80, 80, 80, 80, 5, -2 }),
    (Name: "Hard", Rates: new[] { 130, 130, 100, 100, 100, 100, 100, 100, 120, 100, 100, 100, 120, 110, 110, 0, 0 }),
};
var battlerMonster = TypeOf("Battle.BattlerMonster");
var sampleData = Create(TypeOf("SangData.SangMonster"));
foreach (var stat in new[] { "HP", "MP", "Str", "Vit", "Dex", "Agi", "Mnd", "Spi", "Spd", "Lck", "PAtk", "PDef", "MDef" })
    Write(sampleData, stat, stat == "HP" ? 1000 : 100);
Write(sampleData, "StatMods", Array.CreateInstance(TypeOf("SangData.SangStatMod"), 0));
Write(party, "GameplayFlags", FormatterServices.GetUninitializedObject(TypeOf("PartyData.GameplayFlags")));
for (int id = 0; id < expectedRates.Length; id++)
{
    var difficulty = Published("Difficulties", id);
    var sample = expectedRates[id];
    Check((string)Read(difficulty, "Name") == sample.Name &&
          difficultyFields.Select(field => Number(difficulty, field)).SequenceEqual(sample.Rates),
          $"Difficulty {id} lost its native stock rates");
    Write(party, "Difficulty", difficulty);
    foreach (var boss in new[] { false, true })
    {
        var selected = Call(partyType, party, "GetDifficulty", boss);
        Check(ReferenceEquals(selected, difficulty), $"Party did not select native {sample.Name}");
        var fighter = FormatterServices.GetUninitializedObject(battlerMonster);
        var statsType = TypeOf("Battle.BattlerStats");
        Write(fighter, "_data", sampleData);
        Write(fighter, "Difficulty", selected);
        Write(fighter, "IsBoss", boss);
        Write(fighter, "BaseStats", Create(statsType));
        Write(fighter, "EquipStats", Create(statsType));
        Call(battlerMonster, fighter, "RecalcBaseStats");
        Call(battlerMonster, fighter, "RecalcEquipStats");
        var stats = Read(fighter, "BaseStats");
        Check(Number(stats, "HP") == sample.Rates[boss ? 1 : 0] * 10 &&
              Number(stats, "MP") == sample.Rates[boss ? 3 : 2] &&
              Number(stats, "Mnd") == sample.Rates[8] && Number(stats, "Spd") == sample.Rates[10],
            $"Native {(boss ? "boss" : "monster")} did not apply {sample.Name} base rates");
        var equipmentStats = Read(fighter, "EquipStats");
        Check(Number(equipmentStats, "PAtk") == sample.Rates[12] && Number(equipmentStats, "PDef") == sample.Rates[13] &&
              Number(equipmentStats, "MDef") == sample.Rates[14], $"Native {sample.Name} attack and defense rates were bypassed");
    }
    Console.WriteLine($"PASS native {sample.Name}: HP {sample.Rates[0]}%, boss HP {sample.Rates[1]}%, " +
        $"PAtk {sample.Rates[12]}%, PDef/MDef {sample.Rates[13]}%/{sample.Rates[14]}%, " +
        $"Mnd/Spd {sample.Rates[8]}%/{sample.Rates[10]}%, member/monster hit modifiers {sample.Rates[15]}/{sample.Rates[16]}");
}
Write(party, "Difficulty", Published("Difficulties", 0));
var atlasType = TypeOf("Map.CMap");
foreach (var chart in mapItems)
{
    Check(!(bool)Call(atlasType, null, "IsMapUnlocked", chart.Key), $"Chart {chart.Key} is unlocked before acquisition");
    Call(partyType, party, "AcquireItem", chart.Value, 1);
    Check((bool)Call(atlasType, null, "IsMapUnlocked", chart.Key), $"Chart {chart.Key} failed to unlock through native acquisition");
}
Console.WriteLine($"PASS {mapItems.Count} stable local charts activate and unlock through native inventory acquisition");

var npcBattles = new Dictionary<string, int>();
var npcVeteranBattles = new Dictionary<string, int>();
var patrolTroops = new HashSet<int>();
var bossVictoryFlags = new Dictionary<string, string>();
var thresholdFlags = new Dictionary<string, string>();
var grantedCharts = new HashSet<int>();
var chartIds = mapItems.Values.Select(chart => Number(chart, "ID")).ToHashSet();
var shops = 0;
var archiveShops = 0;
var archiveTrials = new HashSet<int>();
var itemArchiveStock = new HashSet<int>();
var armoryStock = new HashSet<int>();
var versionUnderTest = (string)Read(authored, "Version");
bool hasGaiaUpgrades = releaseV10 || versionUnderTest == "1.0.1";
var upgradeNames = new[] { "Weapons", "Armor", "Items", "Inn" };
var upgradeCosts = new int[upgradeNames.Length];
var serviceRates = new int[upgradeNames.Length];
var stockRows = 0;
var practicalShops = new List<object>();
var marketStock = new List<(int LootType, int Id, string Gate, int CostRate, int MinimumLevel)>();
var openingGifts = new Dictionary<(int LootType, int Id), int>();
var treasureCount = 0;
var patrols = 0;
var thresholds = 0;
var sealTests = 0;
var innCount = 0;
var nanQuotes = 0;
const string crownPassage = "THS_CROWN_PASSAGE_CLEARED";
const string outerCountKey = "THS_OUTER_GUARDIANS_DEFEATED";
const string reinforcedKey = "THS_OUTER_GUARDIANS_REINFORCED";
var reinforcementChecks = new Dictionary<string, HashSet<int>>();
var reinforcedBranches = new HashSet<string>();
bool crownVictory = false, crownGate = false;

string TestGlobalFlag(object condition, string context)
{
    var data = Read(condition, "Data");
    var key = (string)Read(data, "VariableKey");
    Check(Value(condition, "ConditionType") == 3 && Number(data, "Scope") == 2 &&
          (key.StartsWith("THS_BOSS_", StringComparison.Ordinal) || key == "THS_CONCORD_BEGUN" || key == "THS_CONCORD_STOCK_UNLOCKED" || key == reinforcedKey || key == crownPassage),
        $"{context} must test its native campaign gate");
    Call(variables.GetType(), variables, "SetGlobalFlag", key, false);
    Check(!Evaluate(condition), $"{context} opens without its outer victory");
    Call(variables.GetType(), variables, "SetGlobalFlag", key, true);
    Check(Evaluate(condition), $"{context} stays closed after its outer victory");
    Call(variables.GetType(), variables, "SetGlobalFlag", key, false);
    return key;
}

int TestNan(object npc, Array actions)
{
    const string sayingKey = "THS_NansSaying";
    const string requestedQuote = "Sometimes what you think is unimportant is the most important thing. Life is like that.";
    var outfit = Rows(npc, "Outfits").Single();
    Check((string)Read(outfit, "Name") == "Nan" && (string)Read(outfit, "TextureKey") == "Actor/Npc_Nan",
        "The headquarters steward must retain Nan's native identity");
    IEnumerable<object> Walk(IEnumerable<object> source) {
        foreach(var step in source) {
            yield return step;
            if(Value(step,"ActionType")!=3)continue;
            var data=Read(step,"Data");
            foreach(var child in Walk(Rows(data,"ConditionActionsTrue")))yield return child;
            foreach(var child in Walk(Rows(data,"ConditionActionsFalse")))yield return child;
        }
    }
    var top=actions.Cast<object>().ToArray();
    Check(!top.Any(step=>Value(step,"ActionType")==7),"Nan must not roll a forced saying before her menu");
    var all=Walk(top).ToArray();
    Check(all.Any(step=>Value(step,"ActionType")==14 && Rows(Read(step,"Data"),"Choices").Any(c=>(string)Read(c,"Text")=="Talk")),"Nan's optional Talk menu is missing");
    var talk=all.Where(step=>Value(step,"ActionType")==3).Select(step=>Read(step,"Data")).Single(data=> {
        var condition=Read(data,"Condition");
        return Value(condition,"ConditionType")==4 && (string)Read(Read(condition,"Data"),"VariableKey")=="THS_NanConcordChoice" && Number(Read(condition,"Data"),"Number")==7 && Walk(Rows(data,"ConditionActionsTrue")).Any(step=>Value(step,"ActionType")==6 && (string)Read(Read(step,"Data"),"VariableKey")=="THS_NanFirstSayingHeard");
    });
    var talkSteps=Walk(Rows(talk,"ConditionActionsTrue")).ToArray();
    var quoteMessages=talkSteps.Where(step=>Value(step,"ActionType")==1).Select(step=>(string)Read(Read(step,"Data"),"Message")).Distinct().ToArray();
    Check(quoteMessages.Length==20 && quoteMessages.Contains(requestedQuote),"Nan needs20 distinct optional sayings, including the requested first saying");
    var rolls=talkSteps.Where(step=>Value(step,"ActionType")==7 && (string)Read(Read(step,"Data"),"VariableKey")==sayingKey && Number(Read(step,"Data"),"VariableType")==3).ToArray();
    Check(rolls.Length==20 && rolls.Select(step=>Number(Read(step,"Data"),"Number")).OrderBy(n=>n).SequenceEqual(Enumerable.Range(1,20)),"Nan's shuffle bag needs bounded1..20 native rolls");
    Static("GameSystem","Random",new Random(1701));
    foreach(var roll in rolls) {
        var data=Read(roll,"Data");int upper=Number(data,"Number");
        var resolver=evaluator.GetMethod("ResolveVariableNumber",members,null,new[]{data.GetType(),TypeOf("Field.Entity.EntityNpc")},null);
        var observed=new HashSet<int>();
        for(int trial=0;trial<1024;trial++) {
            int value=(int)resolver.Invoke(null,new object[]{data,null});
            Check(value>=1 && value<=upper,"Nan native random escaped its bounded bag");observed.Add(value);
        }
        Check(observed.SetEquals(Enumerable.Range(1,upper)),"Nan native random omitted a bag boundary");
    }
    return quoteMessages.Length;
}

var authoredFieldFlags = new HashSet<string>();
var authoredFieldFlagChecks = new HashSet<string>();
void CheckActions(Array before, Array after, string npcKey, bool postgame = false)
{
    Check(before.Length == after.Length, $"Native NPC {npcKey} changed its action sequence");
    for (var index = 0; index < before.Length; index++)
    {
        var source = before.GetValue(index);
        var native = after.GetValue(index);
        var action = Value(source, "ActionType");
        Check(action == Value(native, "ActionType"), $"NPC {npcKey} action {index} changed type");
        var expected = Read(source, "Data");
        var actual = Read(native, "Data");
        var context = $"NPC {npcKey} action {action}";
        bool optionalArchive = IsArchiveNpc(npcKey);
        int upgrade = Array.FindIndex(upgradeNames, name => npcKey == "THS_GaiaUpgrade_" + name);
        switch (action)
        {
            case 14 when npcKey.StartsWith("THS_QuintarStable_", StringComparison.Ordinal):
                CheckRows(expected, actual, "Choices", context, (left, right) =>
                {
                    EqualFields(left, right, context, "Text", "Cost", "IsCostOfItem", "AnswerVariableValue");
                    Check(!(bool)Read(right, "IsCostOfItem"), "Quintar purchases must charge gold");
                });
                break;
            case 14 when upgrade >= 0:
                CheckRows(expected, actual, "Choices", context, (left, right) =>
                {
                    EqualFields(left, right, context, "Text", "Cost", "IsCostOfItem", "AnswerVariableValue");
                    int cost = Number(right, "Cost");
                    if (cost > 0)
                    {
                        Check(!(bool)Read(right, "IsCostOfItem") && upgradeCosts[upgrade] == 0,
                              "Gaia needs one persistent gold purchase per service");
                        upgradeCosts[upgrade] = cost;
                    }
                });
                break;
            case 48:
                EqualFields(expected, actual, context, "NpcKey", "RefreshCurrentOutfit");
                break;
            case 3:
                var criterion = Read(actual, "Condition");
                var data = Read(criterion, "Data");
                Check(Value(Read(expected, "Condition"), "ConditionType") == Value(criterion, "ConditionType"),
                    $"{context} changed its condition type");
                if (Value(criterion, "ConditionType") == 3 && Number(data, "Scope") == 2)
                    authoredFieldFlagChecks.Add((string)Read(data, "VariableKey"));
                if (Value(criterion, "ConditionType") == 4 &&
                    (string)Read(data, "VariableKey") == "THS_SEALS_RESTORED" && Number(data, "Number") == 8)
                {
                    Call(variables.GetType(), variables, "SetGlobalNumber", "THS_SEALS_RESTORED", 7);
                    Check(!Evaluate(criterion), "Final seal count accepts only seven seals");
                    Call(variables.GetType(), variables, "SetGlobalNumber", "THS_SEALS_RESTORED", 8);
                    Check(Evaluate(criterion), "Final seal count rejects all eight seals");
                    sealTests++;
                }
                if (Value(criterion, "ConditionType") == 4 && (string)Read(data, "VariableKey") == outerCountKey)
                {
                    int boundary = Number(data, "Number");
                    var setter = Rows(actual, "ConditionActionsTrue").Single();
                    var setData = Read(setter, "Data");
                    Check(Value(setter, "ActionType") == 6 && (string)Read(setData, "VariableKey") == reinforcedKey &&
                          Number(setData, "Scope") == 2 && (bool)Read(setData, "Flag"),
                          $"{context} must set the native reinforcement flag");
                    if (!reinforcementChecks.TryGetValue(npcKey, out var boundaries))
                    {
                        boundaries = new HashSet<int>();
                        reinforcementChecks.Add(npcKey, boundaries);
                    }
                    Check(boundaries.Add(boundary), $"{context} duplicates a reinforcement count branch");
                    for (int actualCount = 0; actualCount <= 8; actualCount++)
                    {
                        Call(variables.GetType(), variables, "SetGlobalNumber", outerCountKey, actualCount);
                        Check(Evaluate(criterion) == (actualCount == boundary), $"{context} has a broken native count check");
                    }
                }
                if (Value(criterion, "ConditionType") == 3 && (string)Read(data, "VariableKey") == reinforcedKey)
                {
                    TestGlobalFlag(criterion, context);
                    var veteranBattle = Rows(actual, "ConditionActionsTrue").Single(step => Value(step, "ActionType") == 27);
                    var regularBattle = Rows(actual, "ConditionActionsFalse").Single(step => Value(step, "ActionType") == 27);
                    int veteran = Number(Read(veteranBattle, "Data"), "TroopID");
                    int regular = Number(Read(regularBattle, "Data"), "TroopID");
                    Check(Enumerable.Range(0, veteranRealmCount).Any(realm =>
                        npcKey == "THS_First_" + realm &&
                        veteran == Resolve("Troops", veteranIdStart + realm) &&
                        regular == Resolve("Troops", 1902 + 10 * realm)),
                        $"{context} does not switch between the correct outer guardian profiles");
                    reinforcedBranches.Add(npcKey);
                }
                if (Value(criterion, "ConditionType") == 3 && (string)Read(data, "VariableKey") == crownPassage &&
                    npcKey == "THS_HeartBelow")
                {
                    TestGlobalFlag(criterion, context);
                    crownGate = true;
                }
                bool finaleWon = Value(criterion, "ConditionType") == 3 &&
                    (string)Read(data, "VariableKey") == "THS_UNREMEMBERED_DEFEATED" &&
                    Number(data, "Scope") == 2 && (bool)Read(data, "Flag") && !(bool)Read(criterion, "IsNegation");
                CheckActions(Records(expected, "ConditionActionsTrue"), Records(actual, "ConditionActionsTrue"), npcKey, postgame || finaleWon);
                CheckActions(Records(expected, "ConditionActionsFalse"), Records(actual, "ConditionActionsFalse"), npcKey, postgame);
                break;
            case 5:
                if (!optionalArchive) practicalShops.Add(actual);
                if (optionalArchive)
                {
                    Check(postgame, $"{context} opens before the finale victory");
                    archiveShops++;
                }
                else shops++;
                int rows = CheckRows(expected, actual, "Stock", context, (left, right) =>
                {
                    var loot = Number(left, "LootType");
                    Check(loot == 1 || loot == 2, $"{context} contains unsupported shop stock");
                    Reference(loot == 1 ? "Items" : "Equipment", Number(left, "LootValue"), Number(right, "LootValue"), context);
                    EqualFields(left, right, context, "LootType", "CostRate");
                    Check(Number(right, "CostRate") > 0, $"{context} has an unintended zero stock cost rate");
                    var itemCondition = Read(right, "Condition");
                    if (optionalArchive)
                    {
                        if (npcKey == "THS_ItemArchive")
                        {
                            Check(loot == 1 && itemArchiveStock.Add(Number(right, "LootValue")),
                                "Item archive has duplicate or invalid stock");
                        }
                        if (npcKey == "THS_Armory")
                        {
                            Check(loot == 2 && Number(left, "LootValue") >= 6000 &&
                                  armoryStock.Add(Number(right, "LootValue")), "Armory has duplicate or invalid stock");
                        }
                    }
                    else
                    {
                        string ShopGate(object criterion)
                        {
                            if ((bool)Read(criterion, "IsNegation")) return null;
                            int tag = Value(criterion, "ConditionType");
                            if (tag == 3) return TestGlobalFlag(criterion, context);
                            if (tag != 2 || Number(Read(criterion, "Data"), "Op") != 0) return null;
                            var operation = Read(criterion, "Data");
                            var left = ShopGate(Read(operation, "LHS"));
                            var right = ShopGate(Read(operation, "RHS"));
                            Check(left == null || right == null || left == right, "Shop has conflicting regional gates");
                            return left ?? right;
                        }
                        var stockGate = ShopGate(itemCondition);
                        int ShopLevel(object criterion)
                        {
                            if ((bool)Read(criterion, "IsNegation")) return 1;
                            int tag = Value(criterion, "ConditionType");
                            if (tag == 12) return Number(Read(criterion, "Data"), "Count");
                            if (tag != 2 || Number(Read(criterion, "Data"), "Op") != 0) return 1;
                            var operation = Read(criterion, "Data");
                            return Math.Max(ShopLevel(Read(operation, "LHS")), ShopLevel(Read(operation, "RHS")));
                        }
                        int minimumLevel = ShopLevel(itemCondition);
                        Check(minimumLevel >= 1 && minimumLevel <= 99, "Invalid shop level requirement");
                        int rate = Number(right, "CostRate");
                        if (upgrade < 0)
                            marketStock.Add((loot, Number(right, "LootValue"), stockGate, rate, minimumLevel));
                        else
                        {
                            Check(serviceRates[upgrade] == 0 || serviceRates[upgrade] == rate,
                                  "Gaia upgrade stock must have a consistent rate");
                            serviceRates[upgrade] = rate;
                        }
                    }
                });
                if (!optionalArchive) stockRows += rows;
                break;
            case 6:
                EqualFields(expected, actual, context, "Scope", "VariableKey", "Flag");
                if (Number(actual, "Scope") == 2 && (bool)Read(actual, "Flag"))
                    authoredFieldFlags.Add((string)Read(actual, "VariableKey"));
                break;
            case 8:
                EqualFields(expected, actual, context, "LootType", "Count", "Redirect");
                var lootType = Number(actual, "LootType");
                var lootId = Number(actual, "LootValue");
                if (npcKey == "HS_HeadquartersSteward" && (lootType == 3 || lootType == 1 && lootId >= 1800 && lootId <= 1804))
                    openingGifts.Add((lootType, lootId), Number(actual, "Count"));
                if (lootType == 1 || lootType == 2)
                    Reference(lootType == 1 ? "Items" : "Equipment", Number(expected, "LootValue"), lootId, context);
                if (lootType == 1 && chartIds.Contains(lootId))
                    grantedCharts.Add(lootId);
                break;
            case 15:
                if (!optionalArchive) innCount++;
                EqualFields(expected, actual, context, "Message");
                break;
            case 26:
                EqualFields(expected, actual, context, "MountType", "DisableSetHomePoint", "DisableSetSafeCoord", "PlaySound");
                break;
            case 51:
                EqualFields(expected, actual, context, "IsRelative", "CollisionFree", "PostMoveFacing");
                EqualFields(Read(expected, "Offset"), Read(actual, "Offset"), context, "X", "Y", "Z");
                break;
            case 38:
                EqualFields(expected, actual, context, "TrackCue", "NoFade", "Loop", "ApplyToBattle", "ExceptForVictory");
                Check(npcKey == "THS_HeartBelow" && Number(actual, "TrackCue") == 21 &&
                      (bool)Read(actual, "ApplyToBattle") && (bool)Read(actual, "ExceptForVictory"),
                      "Final score override must preserve native victory music");
                break;
            case 27:
                var troop = Number(actual, "TroopID");
                Reference("Troops", Number(expected, "TroopID"), troop, context);
                if (optionalArchive)
                {
                    Check(postgame && (bool)Read(actual, "IsTraining") && (bool)Read(actual, "NoLoot") && archiveTrials.Add(troop),
                        $"{context} must be a unique, no-loot training offer");
                    break;
                }
                Check(Rows(Published("Troops", troop), "Members").Any(member =>
                    (bool)Read(Published("Monsters", Number(member, "MonsterID")), "IsBoss")),
                    $"{context} has no custom boss member");
                Check(!(bool)Read(actual, "IsTraining") && !(bool)Read(actual, "NoLoot"), $"{context} is a training or no-reward battle");
                var outcomeIndex = index + 1;
                if (npcKey == "THS_HeartBelow")
                {
                    Check(outcomeIndex < after.Length && Value(after.GetValue(outcomeIndex), "ActionType") == 40 &&
                          index > 0 && Value(after.GetValue(index - 1), "ActionType") == 38,
                          "Final score must be set before combat and unconditionally restored before checking either result");
                    outcomeIndex++;
                }
                Check(outcomeIndex < after.Length && Value(after.GetValue(outcomeIndex), "ActionType") == 3,
                    $"{context} needs an outcome condition after battle and audio cleanup");
                var outcomeBranch = Read(after.GetValue(outcomeIndex), "Data");
                var previousVictory = Read(outcomeBranch, "Condition");
                Check(Value(previousVictory, "ConditionType") == 22 &&
                    Rows(outcomeBranch, "ConditionActionsTrue").Any(step => Value(step, "ActionType") == 6) &&
                    !Rows(outcomeBranch, "ConditionActionsFalse").Any(step => Value(step, "ActionType") == 6),
                    $"{context} does not restrict its quest flag to victory");
                Write(fieldState, "PreviousBattleWasVictoryFlag", false);
                Check(!Evaluate(previousVictory), $"{context} grants its victory branch after a non-win");
                Write(fieldState, "PreviousBattleWasVictoryFlag", true);
                Check(Evaluate(previousVictory), $"{context} does not grant its victory branch after a win");
                if (IsVeteran(Number(expected, "TroopID")))
                {
                    int realm = Number(expected, "TroopID") - veteranIdStart;
                    Check(npcKey == "THS_First_" + realm, $"{context} refers to another guardian's veteran profile");
                    npcVeteranBattles.Add(npcKey, troop);
                }
                else
                    npcBattles.Add(npcKey, troop);
                var flagStep = Rows(outcomeBranch, "ConditionActionsTrue").First(step => Value(step, "ActionType") == 6);
                var flagData = Read(flagStep, "Data");
                Check(Number(flagData, "Scope") == 2 && (bool)Read(flagData, "Flag"),
                    $"{context} must set a permanent global victory flag");
                var flag = (string)Read(flagData, "VariableKey");
                if (bossVictoryFlags.TryGetValue(npcKey, out var existingFlag))
                    Check(flag == existingFlag, $"{context} must use the same victory flag in both profiles");
                else
                    bossVictoryFlags.Add(npcKey, flag);
                break;
        }
    }
}

var uniteTutors = new Dictionary<string, Array>();
foreach (var entity in Rows(authored, "Entities"))
{
    var id = Number(entity, "ID");
    var native = Call(managerType, manager, "GetModdedEntity", Resolve("Entities", id));
    Check(native != null, $"Native loader omitted placed entity {id}");
    EqualFields(entity, native, $"Entity {id}", "EntityType");
    var sourceNpc = Read(entity, "NpcData");
    if (sourceNpc != null)
    {
        var npc = Read(native, "NpcData");
        var key = (string)Read(sourceNpc, "Key");
        Check((string)Read(npc, "Key") == key, $"Entity {id} lost NPC key {key}");
        CheckRows(sourceNpc, npc, "Pages", key, (expected, actual) =>
        {
            var actions = Records(actual, "Actions");
            if (key.StartsWith("THS_Threshold_", StringComparison.Ordinal))
            {
                var gate = actions.Cast<object>().Single(step => Value(step, "ActionType") == 3);
                thresholdFlags.Add(key, TestGlobalFlag(Read(Read(gate, "Data"), "Condition"), key));
                thresholds++;
            }
            if (key == "HS_HeadquartersSteward")
                nanQuotes = TestNan(npc, actions);
            if (key.StartsWith("THS_UniteTutor_", StringComparison.Ordinal))
                uniteTutors.Add(key, actions);
            CheckActions(Records(expected, "Actions"), actions, key);
        });
    }

    var sourceSpark = Read(entity, "SparkData");
    var sourceTreasure = Read(entity, "TreasureData");
    if (sourceTreasure != null)
    {
        var nativeTreasure = Read(native, "TreasureData");
        var lootType = Number(sourceTreasure, "LootType");
        EqualFields(sourceTreasure, nativeTreasure, $"Cache {id}", "LootType");
        Reference(lootType == 1 ? "Items" : "Equipment", Number(sourceTreasure, "LootValue"),
                  Number(nativeTreasure, "LootValue"), $"Cache {id}");
        treasureCount++;
    }
    if (sourceSpark != null)
    {
        var spark = Read(native, "SparkData");
        Reference("Sparks", Number(sourceSpark, "SparkID"), Number(spark, "SparkID"), $"Spark entity {id}");
        Check(CheckRows(sourceSpark, spark, "TroopPages", $"Spark entity {id}", (expected, actual) =>
        {
            Reference("Troops", Number(expected, "TroopID"), Number(actual, "TroopID"), $"Spark {id}");
            Check(Number(actual, "Rate") > 0 && !(bool)Read(actual, "IsNegation") &&
                Read(actual, "MinDifficultyID") == null && Evaluate(Read(actual, "Condition")),
                $"Spark {id} has no unconditional positive-weight troop");
        }) == 1, $"Spark {id} needs exactly one troop page");
        var sparkType = TypeOf("Field.Entity.EntitySpark");
        var runtime = FormatterServices.GetUninitializedObject(sparkType);
        Write(runtime, "_troopPages", Records(spark, "TroopPages"));
        var troop = Call(sparkType, runtime, "GetTroopData");
        var actualId = Number(troop, "ID");
        var expectedId = Number(Rows(sourceSpark, "TroopPages").Single(), "TroopID");
        Reference("Troops", expectedId, actualId, $"Spark {id} native selection");
        if (veteranCount > 0 && id == 100303)
        {
            Check(expectedId == 1991 && (string)Read(spark, "SetGlobalFlagOnVictory") == crownPassage &&
                  (bool)Read(spark, "GlobalFlagOnVictoryIsTrue") && !(bool)Read(spark, "GlobalFlagOnVictoryIsTemp") &&
                  !(bool)Read(spark, "UnSetGlobalFlagOnSpawn") &&
                  (bool)Read(Published("Sparks", Number(spark, "SparkID")), "HazardImmune"),
                  "The Rootworn Keeper needs a permanent crown passage victory flag");
            Write(runtime, "Entity", FormatterServices.GetUninitializedObject(TypeOf("Field.PhysicsEntity")));
            Write(runtime, "_setGlobalFlagOnVictory", crownPassage);
            Write(runtime, "_globalFlagOnVictoryIsTrue", true);
            Call(variables.GetType(), variables, "SetGlobalFlag", crownPassage, false);
            Call(sparkType, runtime, "Defeat");
            Call(variables.GetType(), variables, "ClearTemp");
            Check((bool)Call(variables.GetType(), variables, "GetGlobalFlag", crownPassage),
                "Native Rootworn Keeper victory did not open the crown passage");
            crownVictory = true;
        }
        patrolTroops.Add(actualId);
        patrols++;
    }
}

Check(npcBattles.Count == 17 && npcBattles.Values.Distinct().Count() == 17 &&
      Enumerable.Range(0, 8).All(index => npcBattles.ContainsKey("THS_First_" + index) &&
                                          npcBattles.ContainsKey("THS_Inner_" + index)) &&
      npcBattles.ContainsKey("THS_HeartBelow"), "Expected eight first Archdemons, eight inner Archdemons and the finale");
Check(npcVeteranBattles.Count == veteranCount && npcVeteranBattles.Values.Distinct().Count() == veteranCount,
    "Each veteran outer guardian needs its own alternate native battle");
Check(thresholds == 8 && sealTests > 0 && patrolTroops.Count == 19,
    "Missing inner thresholds, finale seal test or dungeon patrol troops");
Check(bossVictoryFlags.Values.Distinct().Count() == 17 &&
      Enumerable.Range(0, 8).All(index => thresholdFlags["THS_Threshold_" + index] == bossVictoryFlags["THS_First_" + index] &&
                                          bossVictoryFlags["THS_Inner_" + index].StartsWith("THS_SEAL_", StringComparison.Ordinal)) &&
      bossVictoryFlags["THS_HeartBelow"] == "THS_UNREMEMBERED_DEFEATED",
      "A boss victory flag is missing, duplicated or assigned to the wrong gate");
Check(nanQuotes == 20, "The generated headquarters encounter with Nan is missing");
Check(grantedCharts.SetEquals(chartIds) && shops == (hasGaiaUpgrades ? 10 : 7) && innCount == (veteranCount == 0 ? 8 : 9),
    $"Missing local chart grants, shop stock or inn: {grantedCharts.Count} grants, {shops} shops and {innCount} inns");
if (veteranCount > 0)
{
    var expectedCounts = Enumerable.Range(veteranOuterThreshold, 9 - veteranOuterThreshold);
    Check(reinforcedBranches.Count == veteranRealmCount && reinforcementChecks.Count == veteranRealmCount &&
          reinforcementChecks.Values.All(counts => counts.SetEquals(expectedCounts)),
          "All eight outer guardians need a native four-victory reinforcement threshold");
    Check(crownVictory && crownGate, "The mandatory finale patrol must open the throne through its native victory flag");
    Console.WriteLine("PASS eight outer guardians select their reinforced profiles at four victories, and the Rootworn Keeper opens the crown passage");
}
Console.WriteLine($"PASS {npcBattles.Count} scripted boss troops, {patrols} patrols across {patrolTroops.Count} native patrol troops, {thresholds} inner thresholds and the final seal condition");
Console.WriteLine($"PASS {equipment} gear records, {stockRows} stock entries across {shops} shops and {innCount} inn actions");
if (hasGaiaUpgrades)
{
    var expectedShopRates = releaseV10 ? new[] { 100, 100, 100, 0 } : new[] { 75, 75, 70, 0 };
    Check(upgradeCosts.SequenceEqual(new[] { 240, 220, 140, 120 }) && serviceRates.SequenceEqual(expectedShopRates),
          "Gaia's four prices, shop rates, or inn offer were not applied");
    Console.WriteLine("PASS native Gaia upgrade gold prices, three shop catalogs and the independent inn");
}

if (archiveMonsters.Count > 0)
{
    var labOnly = new HashSet<int> { 0, 16, 80, 81, 82, 83, 84, 85, 202, 203, 204, 205, 206, 280, 281, 282 };
    var coveredMonsters = stockMonsterIds.Where(id => !labOnly.Contains(id))
        .Select(id => Resolve("Monsters", 4000 + id));
    Check(archiveTrials.SetEquals(archiveTroops) && archiveMonsters.SetEquals(archiveTroopMembers) &&
          archiveMonsters.SetEquals(coveredMonsters),
        "Archive training menus, native troops and in-game stock monster coverage differ");
    Console.WriteLine($"PASS {archiveTrials.Count} optional native training troops cover {archiveMonsters.Count} stock monster variants without progression rewards");
}
if (itemArchiveStock.Count > 0)
{
    var liveStock = new HashSet<int> { 0, 1, 2, 8, 9, 10, 11, 14, 18, 20, 34, 35, 38, 47, 54, 102, 132, 142, 145, 152, 171, 263 };
    var coveredItems = stockItemIds.Select(id => liveStock.Contains(id) ? id : Resolve("Items", 2900 + id));
    Check(itemArchiveStock.SetEquals(coveredItems) && archiveShops >= 8,
        "Item archive must offer every stock item as an original provision or a harmless replica");
    foreach (int id in stockItemIds.Where(id => !liveStock.Contains(id)))
    {
        var replica = Published("Items", Resolve("Items", 2900 + id));
        Check(Read(replica, "AbilityID") == null && Read(replica, "MapForBiomeID") == null &&
              Read(replica, "IncreaseMaxCapacityForItemID") == null && Number(replica, "SpecialBonus") == 0 &&
              !(bool)Read(replica, "IsConsumable"), $"Archive item replica of stock {id} is not inert");
    }
    Console.WriteLine($"PASS item archive resolves all {itemArchiveStock.Count} collectibles and original stock provisions");
}
var armoryEquipment = Rows(authored, "Equipment").Where(gear => Number(gear, "ID") >= 6000)
    .Select(gear => Resolve("Equipment", Number(gear, "ID"))).ToHashSet();
if (armoryEquipment.Count > 0)
{
    Check(armoryStock.SetEquals(armoryEquipment) &&
          armoryStock.SetEquals(stockEquipmentIds.Select(id => Resolve("Equipment", 6000 + id))),
        "Armory must offer every original equipment clone exactly once");
    Console.WriteLine($"PASS optional postgame armory resolves all {armoryStock.Count} stock equipment variants");
}
if (requireArchives)
    Check(archiveMonsters.Count > 0 && itemArchiveStock.Count > 0 && armoryStock.Count > 0,
        "The complete build needs all three optional postgame archives");
Check(treasureCount == 43, "Campaign cache count is incomplete");
Console.WriteLine($"PASS {treasureCount} placed caches with native item and equipment references");
NativeShopChecks.Run(game, party, practicalShops);
Console.WriteLine($"PASS native Nan random number evaluation selects all {nanQuotes} individual quotes");

if (worldPath != null)
{
    var mapDataType = TypeOf("Map.VoxelMapData");
    var worldCacheType = TypeOf("Voxel.ZCache");
    var worldCache = FormatterServices.GetUninitializedObject(worldCacheType);
    Write(worldCache, "_worldName", Path.GetFileNameWithoutExtension(worldPath));
    var worlds = Array.CreateInstance(worldCacheType, 1);
    worlds.SetValue(worldCache, 0);
    Static("Voxel.ZCache", "Inst", worlds);
    Static("Map.VoxelMapData", "_cachedBinaryBytes", File.ReadAllBytes(worldPath));
    Static("Map.VoxelMapData", "_cachedBinaryZCacheIndex", 0);

    var collectionType = TypeOf("Map.VoxelMapCollection");
    var collection = Create(collectionType);
    var worldMap = Read(collection, "_worldMap");
    Check((bool)Call(mapDataType, worldMap, "LoadBinary", 0), "Field archive has no native world map");
    var localMaps = Records(collection, "_biomeMaps");
    foreach (var id in mapItems.Keys)
    {
        var map = localMaps.GetValue(id);
        Check(map != null && (bool)Call(mapDataType, map, "LoadBinary", 0) &&
              Number(map, "LengthX") > 0 && Number(map, "LengthY") > 0, $"Field archive has no native local map for biome {id}");
    }

    var pointType = collectionType.GetMethods(members)
        .Single(method => method.Name == "GetMapAt" && method.GetParameters().Length == 2)
        .GetParameters()[0].ParameterType;
    var mapLayerType = TypeOf("SangData.SangDataEnums.MapLayer");
    foreach (var id in mapItems.Keys)
    {
        var map = localMaps.GetValue(id);
        var data = Records(map, "Data");
        var originX = Number(map, "OriginX");
        var originZ = Number(map, "OriginY");
        var layer = Enum.ToObject(mapLayerType, Number(Published("Biomes", id), "MapLayer"));
        var found = false;
        for (var x = 0; x < data.GetLength(0) && !found; x++)
        for (var z = 0; z < data.GetLength(1) && !found; z++)
        {
            if (Number(data.GetValue(x, z), "TypeID") == 255)
                continue;
            var point = Create(pointType, originX + x, originZ + z);
            var selected = Call(collectionType, collection, "GetMapAt", point, layer);
            found = ReferenceEquals(selected, map);
        }
        Check(found, $"Native Atlas layer lookup could not select local map {id} at any rendered tile");
    }
    Check(mapItems.Keys.All(id => Number(Published("Biomes", id), "MapLayer") != 0),
          "Lower area charts cover the travel chart");
    Check(Number(Published("Biomes", 185), "MapLayer") == 0, "The upper overworld must open the travel chart");
    var voxelWorldType = TypeOf("Voxel.VoxelWorld");
    var voxelWorld = FormatterServices.GetUninitializedObject(voxelWorldType);
    var globalBounds = Field(voxelWorldType, "_globalIndexBounds");
    var bounds = Activator.CreateInstance(globalBounds.FieldType);
    Write(bounds, "XPos", Number(worldMap, "LengthX") / 16 - 1);
    Write(bounds, "ZPos", Number(worldMap, "LengthY") / 16 - 1);
    globalBounds.SetValue(voxelWorld, bounds);
    var wrap = voxelWorldType.GetMethod("WrapTest", members);
    var vector = wrap.GetParameters()[0].ParameterType.GetElementType();
    foreach (var test in new[] {
        (x: -0.25f, z: 120f, dx: 256f, dz: 0f), (x: 256.25f, z: 120f, dx: -256f, dz: 0f),
        (x: 120f, z: -0.25f, dx: 0f, dz: 256f), (x: 120f, z: 256.25f, dx: 0f, dz: -256f),
    })
    {
        var arguments = new[] { Create(vector, test.x, test.z), Activator.CreateInstance(vector) };
        Check((bool)wrap.Invoke(voxelWorld, arguments) &&
              (float)Read(arguments[1], "X") == test.dx && (float)Read(arguments[1], "Y") == test.dz,
              $"Native world wrap failed at ({test.x}, {test.z})");
    }
    Console.WriteLine("PASS native east, west, north, and south wrapping on the 256-tile overworld");
    Console.WriteLine($"PASS native world binary loader and Atlas layer lookup for world map and {mapItems.Count} local maps");
}

var uniteRecords = Authored("Abilities").Where(pair =>
{
    int id = Number(pair.Source, "ID");
    return id >= 2300 && id < 2310 ||
        ((string)Read(pair.Source, "Comments"))?.StartsWith("THS_UNITE|", StringComparison.Ordinal) == true;
}).OrderBy(pair => Number(pair.Source, "ID")).ToArray();
var uniteCatalog = new List<CampaignMonteCarlo.Unite>();
if (uniteRecords.Length > 0 || Environment.GetEnvironmentVariable("HOLLOW_STAR_BALANCE_PROBE") == "unite")
{
    Check(uniteRecords.Length == 10 && uniteTutors.Count == 10, "The Unite catalog needs ten native abilities and tutors");
    var countedJobs = new HashSet<int>();
    var requiredStory = new[]
    {
        "THS_Activity_Bellsunder_Done", "THS_Activity_Thornwake_Done", "THS_Activity_Glasswind_Done",
        "THS_Activity_Duskwater_Done", "THS_Activity_Emberfall_Done", "THS_Activity_Astravale_Done",
        "THS_Activity_Sunchasm_Done", "THS_BOSS_AZRAKAR", "THS_SEAL_GLOAMFEN", "THS_BOSS_NAMARIS",
    };

    for (int slot = 0; slot < uniteRecords.Length; slot++)
    {
        var (source, native) = uniteRecords[slot];
        int id = Number(source, "ID");
        string name = (string)Read(native, "Name");
        string flag = $"THS_UNITE_{slot:00}";
        string tutor = $"THS_UniteTutor_{slot:00}";
        string marker = (string)Read(source, "Comments");
        var sections = marker?.Split('|');
        Check(id == 2300 + slot && sections != null && (sections.Length == 3 || sections.Length == 4 && sections[3] == "PARTY") &&
            sections[0] == "THS_UNITE" && sections[1] == flag && marker == (string)Read(native, "Comments"),
            $"Unite {name} has a missing or changed native marker");
        var jobs = sections[2].Split(',').Select(int.Parse).ToArray();
        Check(jobs.Length == (slot < 6 ? 2 : 3) && jobs.All(job => job >= 0 && job < 24 && countedJobs.Add(job)),
            $"Unite {name} has an invalid roster: {sections[2]}");
        Check(!learnedAbilities.Contains(Number(native, "ID")), $"{name} cannot bypass its lesson through a job's skill tree");
        EqualFields(source, native, name, "Target", "Scope", "ScopeLocked", "MPCost", "CTCost", "CDCost", "HPCost", "APCost",
                    "BasePAtkRate", "ScalingPAtkRate", "BasePower", "ScalingPower", "IsPAbil", "IsMAbil", "BattleDisabled", "FieldEnabled");
        Check(Number(native, "MPCost") >= 6 && Number(native, "MPCost") <= 10 &&
            new[] {"CTCost", "CDCost", "HPCost", "APCost"}.All(field => Number(native, field) == 0) &&
            (bool)Read(native, "ScopeLocked") && !(bool)Read(native, "BattleDisabled") && !(bool)Read(native, "FieldEnabled"),
            $"Unite {name} changed its turn/MP cost or can be used in the field");
        int target = Number(native, "Target");
        var uniteMods = Rows(native, "AbilityMods").ToArray();
        bool clearDebuffs = uniteMods.Any(row => Number(row, "Tag") == 75 && Number(row, "Value1") == 2);
        Check(uniteMods.Length == (clearDebuffs ? 1 : 0) && (target == 0 || (target == 1 && Number(native, "Scope") == 1)),
            $"Unite {name} uses a scope or effect not implemented by the balance model");
        var move = new CampaignMonteCarlo.Unite
        {
            Index = slot, Name = name, Flag = flag, Jobs = jobs, Cost = Number(native, "MPCost"),
            Enemy = target == 0, All = Number(native, "Scope") == 1,
            Physical = (bool)Read(native, "IsPAbil"), Magical = (bool)Read(native, "IsMAbil"),
            ClearDebuffs = clearDebuffs, PartyOnly = sections.Length == 4,
        };
        CampaignMonteCarlo.UniteEffect Effect(object effect)
        {
            int statusId = Number(effect, "StatusID");
            var status = Published("Statuses", statusId);
            var rates = Rows(status, "StatMods").ToDictionary(row => Number(row, "Tag"), row => Number(row, "Value1"));
            Check((bool)Read(status, "DecrementOnEachUserTurn") && rates.Keys.All(tag => tag is 200 or 201 or 202 or 203 or 270),
                $"Unite {name} uses a status {statusId} whose timing or effect the model does not implement");
            return new CampaignMonteCarlo.UniteEffect
            {
                Id = statusId, Chance = Number(effect, "Chance"), Turns = Number(effect, "Count"), Rates = rates,
            };
        }
        move.TargetStatuses = Rows(native, "TargetStatuses").Select(Effect).ToArray();
        move.UserStatuses = Rows(native, "UserStatuses").Select(Effect).ToArray();
        if (id == 2300)
            Check(jobs.SequenceEqual(new[] {9, 4}) && move.Cost == 8 && move.All && !move.Enemy &&
                clearDebuffs && Number(native, "BasePower") < 0, "Common Bell must heal and remove Slow for all living allies");

        var unlockPaths = new List<object[]>();
        void Visit(IEnumerable<object> actions, object[] positiveConditions)
        {
            foreach (var step in actions)
            {
                int kind = Value(step, "ActionType");
                var data = Read(step, "Data");
                if (move.PartyOnly)
                    Check(kind is 0 or 1 or 2 or 3 or 61, $"{name} clue must be read-only dialogue");
                if (kind == 3)
                {
                    var condition = Read(data, "Condition");
                    Visit(Rows(data, "ConditionActionsTrue"), positiveConditions.Concat(new[] {condition}).ToArray());
                    Visit(Rows(data, "ConditionActionsFalse"), positiveConditions);
                }
                else if (kind == 6 && (string)Read(data, "VariableKey") == flag)
                {
                    Check(Number(data, "Scope") == 2 && (bool)Read(data, "Flag"), $"{name} legacy lesson flag must save persistently");
                    unlockPaths.Add(positiveConditions);
                }
            }
        }
        Visit(uniteTutors[tutor].Cast<object>(), Array.Empty<object>());

        void VerifyFlagCondition(object criterion)
        {
            var data = Read(criterion, "Data");
            var key = (string)Read(data, "VariableKey");
            Check(Number(data, "Scope") == 2 && (bool)Read(data, "Flag") && !(bool)Read(criterion, "IsNegation"),
                $"{name} uses an invalid native gate for {key}");
            // Avoid the recruit callback's unrelated roster creation in this condition fixture.
            Static("SangServices", "Party", null);
            Call(variables.GetType(), variables, "SetGlobalFlag", key, false);
            Static("SangServices", "Party", party);
            Check(!Evaluate(criterion), $"{name} accepted an unset {key}");
            Static("SangServices", "Party", null);
            Call(variables.GetType(), variables, "SetGlobalFlag", key, true);
            Static("SangServices", "Party", party);
            Check(Evaluate(criterion), $"{name} rejected a set {key}");
            Static("SangServices", "Party", null);
            Call(variables.GetType(), variables, "SetGlobalFlag", key, false);
            Static("SangServices", "Party", party);
        }

        if (move.PartyOnly)
        {
            Check(!authoredFieldFlags.Contains(flag) && !authoredFieldFlagChecks.Contains(flag),
                $"{name} must use the active party without a stored lesson");
            Check(move.Available(0, 0, 0), $"{name} needs to be available without story progress");
        }
        else
        {
            Check(unlockPaths.Count == 1, $"{name} must have one legacy lesson that sets {flag}");
            var unlockPath = unlockPaths[0];
            Check(unlockPath.Any(condition => Value(condition, "ConditionType") == 4 &&
                (string)Read(Read(condition, "Data"), "VariableKey") == "THS_UniteLesson" &&
                Number(Read(condition, "Data"), "Number") == 1 && !(bool)Read(condition, "IsNegation")),
                $"{name} legacy lesson must require choosing practice");
            var gates = unlockPath.Where(condition => Value(condition, "ConditionType") == 3)
                .ToDictionary(condition => (string)Read(Read(condition, "Data"), "VariableKey"));
            var recruitKeys = jobs.Select(job => $"HS_Recruited_{job:00}").ToArray();
            Check(recruitKeys.All(gates.ContainsKey) && gates.Count == recruitKeys.Length + 1,
                $"{name} legacy lesson must check each named recruit and one ordinary story goal");
            foreach (var criterion in gates.Values)
                VerifyFlagCondition(criterion);
            var storyGate = gates.Keys.Single(key => !key.StartsWith("HS_Recruited_", StringComparison.Ordinal));
            Check(storyGate == requiredStory[slot] && authoredFieldFlags.Contains(storyGate),
                $"{name} has a wrong or missing prerequisite story event: {storyGate}");
            for (int realm = 0; realm < 8; realm++)
            {
                string inner = bossVictoryFlags["THS_Inner_" + realm];
                string actGate = "THS_Activity_" + inner.Substring("THS_SEAL_".Length) + "_Done";
                if (storyGate == inner) move.RequiredInner = realm;
                if (storyGate == bossVictoryFlags["THS_First_" + realm]) move.RequiredOuter = realm;
                if (string.Equals(storyGate, actGate, StringComparison.OrdinalIgnoreCase)) move.RequiredActivity = realm;
            }
            Check(new[] {move.RequiredActivity, move.RequiredOuter, move.RequiredInner}.Count(gate => gate >= 0) == 1,
                $"{name} gating story event is not implemented in the route model: {storyGate}");
            Check(!move.Available(0, 0, 0) && move.Available(255, 255, 255), $"{name} has an incorrect chronology");
            Call(variables.GetType(), variables, "SetGlobalFlag", move.Flag, true);
        }
        uniteCatalog.Add(move);
    }
    Check(countedJobs.SetEquals(Enumerable.Range(0, 24)), "All 24 canonical jobs must have a Unite");
    bool partyOnly = uniteCatalog[0].PartyOnly;
    Check(uniteCatalog.All(move => move.PartyOnly == partyOnly),
        "The campaign cannot mix immediate active-party Unites and legacy tutor lessons");
    if (partyOnly)
    {
        Check(uniteCatalog.All(move => !(bool)Call(variables.GetType(), variables, "GetGlobalFlag", move.Flag)),
            "Party-only combinations must leave learned flags unset on a new file");
        Console.WriteLine("PASS native PARTY markers, spell costs and scopes, 24 named members and read-only clues without learned flags");
    }
    else
    {
        Call(variables.GetType(), variables, "ClearTemp");
        var jsonAssembly = serializers.Assembly;
        var serializerType = jsonAssembly.GetType("Newtonsoft.Json.JsonSerializer", true);
        var jsonWriter = jsonAssembly.GetType("Newtonsoft.Json.JsonWriter", true);
        var jsonReader = jsonAssembly.GetType("Newtonsoft.Json.JsonReader", true);
        var bsonWriter = jsonAssembly.GetType("Newtonsoft.Json.Bson.BsonWriter", true);
        var bsonReader = jsonAssembly.GetType("Newtonsoft.Json.Bson.BsonReader", true);
        var saveSerializer = serializerType.GetMethod("CreateDefault", Type.EmptyTypes).Invoke(null, null);
        using var savedFlags = new MemoryStream();
        using (var writer = (IDisposable)Activator.CreateInstance(bsonWriter, savedFlags))
        {
            serializerType.GetMethod("Serialize", new[] {jsonWriter, typeof(object)})
                .Invoke(saveSerializer, new object[] {writer, variables});
        }
        using var loadedFlags = new MemoryStream(savedFlags.ToArray());
        using var reader = (IDisposable)Activator.CreateInstance(bsonReader, loadedFlags);
        var reloadedFlags = serializerType.GetMethod("Deserialize", new[] {jsonReader, typeof(Type)})
            .Invoke(saveSerializer, new object[] {reader, variables.GetType()});
        Check(uniteCatalog.All(move => (bool)Call(reloadedFlags.GetType(), reloadedFlags, "GetGlobalFlag", move.Flag)),
            "Native variable serialization dropped a learned Unite");
        Console.WriteLine("PASS native legacy Unite markers, spell costs and scopes, 24 named members, tutor prerequisites and durable flags");
    }
    CampaignMonteCarlo.ValidateUniteModel();
}

var balanceMode = Environment.GetEnvironmentVariable("HOLLOW_STAR_BALANCE_PROBE");
if (balanceMode is "1" or "campaign" or "exhaustive" or "unite" or "angel" or "angel-control" or "angel-optional")
{
    object Fighter(bool hero, int hp, int attack, int guard, int mainStat)
    {
        var fighter = FormatterServices.GetUninitializedObject(TypeOf(hero ? "Battle.BattlerMember" : "Battle.BattlerMonster"));
        var stats = Create(TypeOf("Battle.BattlerStats"));
        Call(stats.GetType(), stats, "Clear");
        foreach (var tag in new[] { "Str", "Dex", "Agi", "Mnd", "Spi", "Vit", "Spd", "Lck" })
            Write(stats, tag, mainStat);
        Write(stats, "HP", hp);
        Write(stats, "PAtk", attack);
        Write(stats, "PDef", guard);
        Write(stats, "MDef", guard);
        Write(fighter, "Stats", stats);
        Write(fighter, "Statuses", Create(TypeOf("Battle.StatusCollection")));
        Write(fighter, "BattlerFlags", Create(TypeOf("Battle.BattlerFlags")));
        if (!hero) Write(fighter, "Threat", Create(TypeOf("Battle.ThreatCollection")));
        Write(fighter, "HPCurrent", hp);
        Write(fighter, "IsMember", hero);
        Write(fighter, "IsMonster", !hero);
        return fighter;
    }

    int Damage(object user, object target, int abilityId) =>
        NativeDamage(user, target, Published("Abilities", Resolve("Abilities", abilityId)));

    int NativeDamage(object user, object target, object ability)
    {
        var arguments = new[] { Activator.CreateInstance(TypeOf("Battle.Structs.CalculatedDamage")), user, target, ability };
        var calculator = TypeOf("Battle.Calculator");
        // The pure native calculator stages work without a live threat table.
        // Situational modifiers, initiative and player strategy are sampled separately.
        foreach (var stage in new[] { "CalculateBaseAttack", "CalculateDefenseReduction", "CalculateDamageNonCrit" })
            Call(calculator, null, stage, arguments);
        return Number(arguments[0], "Damage");
    }

    if (releaseV10 || (string)Read(authored, "Version") is "1.0.0-rc.13" or "1.0.0" or "1.0.1")
    {
        var native = Published("Monsters", Resolve("Monsters", 1990));
        int maximum = Number(native, "HP");
        var fixture = Fighter(false, maximum, 0, 0, 0);
        var history = Activator.CreateInstance(TypeOf("Battle.MonsterAIProperties"));
        Call(history.GetType(), history, "Initialize");
        Call(history.GetType(), history, "Clear");
        Write(fixture, "AIProperties", history);
        var evaluation = TypeOf("Battle.HMonsterAIEvaluation");
        object and = Enum.ToObject(TypeOf("SangData.SangDataEnums.ActionConditionGroup"), 1);
        bool Condition(int id, int percent)
        {
            Write(fixture, "HPCurrent", maximum * percent / 100);
            int publishedId = Resolve("Abilities", id);
            var script = Rows(native, "Actions").Single(action => Number(action, "AbilityID") == publishedId);
            return (bool)Call(evaluation, null, "EvaluateActionConditions",
                Records(script, "Conds"), and, fixture, null, null, null, Published("Abilities", publishedId));
        }

        Check(!Condition(1988, 90) && Condition(1988, 65) && !Condition(1989, 30),
            "Native first finale phase did not respect its HP gate, or the follow-up started early");
        Call(history.GetType(), history, "SelectAbility", Resolve("Abilities", 1988));
        Write(fixture, "AIProperties", history);
        Check(!Condition(1988, 30) && !Condition(1989, 45) && Condition(1989, 30),
            "Native follow-up did not honor the first cast, the one-use gate, or its own HP gate");
        Call(history.GetType(), history, "SelectAbility", Resolve("Abilities", 1989));
        Write(fixture, "AIProperties", history);
        Check(!Condition(1989, 20), "Native follow-up signature was eligible twice");
        Console.WriteLine("PASS native enemy action evaluator applies both final-boss HP gates, prerequisite and once-per-battle limits");
    }

    if (balanceMode is "campaign" or "exhaustive" or "unite" or "angel" or "angel-control" or "angel-optional")
    {
        var nativeCalculator = TypeOf("Battle.Calculator");
        var partyConfig = TypeOf("PartyData.CParty");
        Call(partyConfig, null, "Initialize");
        var expNext = (int[])Field(partyConfig, "EXP_REQ").GetValue(null);
        bool simulateAngel = balanceMode is "angel" or "angel-control" or "angel-optional";
        var exhaustive = balanceMode is "exhaustive" or "unite" or "angel" or "angel-control" or "angel-optional";
        var profiles = Authored("Monsters").Where(pair =>
        {
            int id = Number(pair.Source, "ID");
            return IsCampaignTroop(id) && ((bool)Read(pair.Native, "IsBoss") || id >= 1991);
        }).ToArray();
        string version = (string)Read(authored, "Version");
        bool hasCastlePhases = releaseV10 || version is "1.0.0-rc.13" or "1.0.0" or "1.0.1";
        const int normalEncounterCount = 20;
        int ProfileSlot(int id) => IsVeteran(id) ? normalEncounterCount + id - veteranIdStart
            : id >= 1990 ? id - 1990 + 16 : (id - 1900) / 10 * 2 + id % 10 - 2;
        var entries = profiles.Select(pair => (Slot: ProfileSlot(Number(pair.Source, "ID")), pair.Source, pair.Native))
            .ToList();
        int nextProfile = normalEncounterCount + veteranCount;
        Dictionary<int, CampaignMonteCarlo.OptionalEncounter> optional = null;
        if (balanceMode == "angel-optional")
        {
            CampaignMonteCarlo.VerifyOptionalBattle();
            var optionalMonsters = Authored("Monsters").ToDictionary(pair => Number(pair.Native, "ID"));
            var optionalTroops = Authored("Troops").ToDictionary(pair => Number(pair.Source, "ID"));
            var profileByMonster = entries.ToDictionary(row => Number(row.Native, "ID"), row => row.Slot);
            optional = new Dictionary<int, CampaignMonteCarlo.OptionalEncounter>();
            var optionalIds = Enumerable.Range(2120, 18)
                .Concat(Enumerable.Range(0, 8).SelectMany(realm => new[] { 1900 + realm * 10, 1901 + realm * 10 }))
                .Concat(new[] { 1992, 1993 });
            foreach (var id in optionalIds)
            {
                var troop = optionalTroops[id];
                var slots = Rows(troop.Native, "Members").Select(member =>
                {
                    Check(!(bool)Read(member, "BeginBattleDead"), $"Optional campaign troop {id} starts with a dead enemy");
                    int monsterId = Number(member, "MonsterID");
                    if (profileByMonster.TryGetValue(monsterId, out var slot))
                        return slot;
                    var monster = optionalMonsters[monsterId];
                    profileByMonster.Add(monsterId, nextProfile);
                    entries.Add((nextProfile, monster.Source, monster.Native));
                    return nextProfile++;
                }).ToArray();
                Check(slots.Length == (id >= 1900 && id <= 1971 && id % 10 == 1 ? 2 : 1),
                    $"Unexpected number of enemies in optional troop {id}");
                optional.Add(id, new CampaignMonteCarlo.OptionalEncounter
                {
                    Id = id,
                    Name = (string)Read(troop.Native, "Name"),
                    Profiles = slots,
                });
            }
            Console.WriteLine($"PASS native optional battle fixtures: {optional.Count} pre-finale troops " +
                $"({optional.Values.Count(t => t.Profiles.Length == 2)} simultaneous enemy pairs).");
        }
        var nativeBosses = new object[nextProfile];
        var enemies = new CampaignMonteCarlo.Boss[nextProfile];
        foreach (var (actualSlot, original, native) in entries)
        {
            int id = Number(original, "ID");
            bool veteran = IsVeteran(id);
            var hp = Number(native, "HP");
            var fighter = Fighter(false, hp, Number(native, "PAtk"), Number(native, "PDef"), Number(native, "Str"));
            foreach (var field in new[] { "Dex", "Agi", "Mnd", "Spi", "Vit", "Spd", "Lck", "MDef", "MP", "PPen", "MPen" })
                Write(Read(fighter, "Stats"), field, Number(native, field));
            nativeBosses[actualSlot] = fighter;
            bool authoredActions = hasCastlePhases && id >= 1990 && id <= 1993;
            // The castle's phases are read from the exact authored conditions validated
            // against the published native records above.
            var moves = Rows(original, "Actions").Select(action =>
            {
                var abilityId = Number(action, "AbilityID");
                var ability = Published("Abilities", Resolve("Abilities", abilityId));
                var effect = Rows(ability, "TargetStatuses").FirstOrDefault();
                int hpPercent = 100, prerequisite = -1;
                bool once = false;
                if (authoredActions)
                foreach (var condition in Rows(action, "Conds"))
                {
                    int variable = Number(condition, "CondVar"), operation = Number(condition, "CondEval");
                    int value = Number(condition, "Value");
                    Check(Number(condition, "CondGroup") == 0 && !(bool)Read(condition, "Not"),
                          "Castle model expects direct AND conditions");
                    if (variable == 10 && operation == 1 && value < 100)
                        hpPercent = value;
                    else if (variable == 60 && operation == 2 && value == 0)
                        once = true;
                    else if (variable == 66 && operation == 3 && value == 1)
                        prerequisite = Number(condition, "Data1");
                    else
                        throw new InvalidOperationException($"{id} uses an unsupported castle action condition");
                }
                return new CampaignMonteCarlo.Move
                {
                    Ability = abilityId, Priority = Number(action, "Priority"), MaxHpPercent = hpPercent,
                    Once = once, AfterAbility = prerequisite,
                    PowerCost = Number(ability, "MPCost"),
                    CastTime = Number(ability, "CTCost"),
                    Weight = Number(action, "Weight"),
                    All = Number(ability, "Scope") == 1,
                    Physical = (bool)Read(ability, "IsPAbil"), Magical = (bool)Read(ability, "IsMAbil"),
                    Status = effect == null ? -1 : Number(effect, "StatusID"),
                    Chance = effect == null ? 0 : Number(effect, "Chance"),
                    Turns = effect == null ? 0 : Number(effect, "Count"),
                };
            }).ToArray();
            enemies[actualSlot] = new CampaignMonteCarlo.Boss
            {
                Slot = actualSlot, UseAuthoredActions = authoredActions, Rank = actualSlot >= normalEncounterCount + veteranCount ? 0
                    : veteran ? 1 : id == 1990 ? 3 : id > 1990 ? 0 : id % 10 - 1,
                Name = (string)Read(native, "Name"),
                Hp = hp, Mp = Number(native, "MP"), Speed = Number(native, "Spd"),
                Experience = Number(native, "Exp"), Gold = Number(native, "Money"),
                JobPoints = Number(native, "JP"), Moves = moves,
            };
        }

        if (hasCastlePhases)
            CampaignMonteCarlo.VerifyFinalePhases(enemies[16]);

        object Job(int id) => Published("Jobs", id);
        bool CanWield(object job, int kind) => Rows(job, "EquipmentTypes").Any(row => Convert.ToInt32(row) == kind);
        int BodyType(object job) => Number(job, "PreferredBodyType");
        int WeaponType(object job) => CanWield(job, Number(job, "PreferredHandAType"))
            ? Number(job, "PreferredHandAType")
            : Rows(job, "EquipmentTypes").Select(row => Convert.ToInt32(row)).Where(kind => kind < 11).DefaultIfEmpty(-1).First();
        object Gear(int kind, int tier) => kind < 0 || tier < 0 ? null
            : Published("Equipment", Resolve("Equipment", 1820 + tier * 20 + kind));
        int Mod(object gear, int tag) => gear == null ? 0 : Rows(gear, "StatMods")
            .Where(mod => Number(mod, "Tag") == tag).Sum(mod => Number(mod, "Value1"));
        int Price(int jobId, int tier, bool body)
        {
            var job = Job(jobId);
            var gear = Gear(body ? BodyType(job) : WeaponType(job), tier);
            return gear == null ? 0 : Number(gear, "Cost");
        }
        int Stat(object job, int level, string rating, string method)
        {
            int field = Number(job, rating + "Rating");
            return (int)Call(nativeCalculator, null, method, level, field, level * field, false);
        }
        (object Ally, object Job, object Stats, int HP, int MP, int Defense) AllyFor(
            int jobId, int level, int weaponTier, int armorTier, int relicIndex)
        {
            var job = Job(jobId);
            var weapon = Gear(WeaponType(job), weaponTier);
            var armor = Gear(BodyType(job), armorTier);
            var head = exhaustive || armorTier <= 0 ? null : Gear(Number(job, "PreferredHeadType"), armorTier - 1);
            var relic = relicIndex < 0 ? null : Published("Equipment", Resolve("Equipment", 2100 + relicIndex));
            int hp = Stat(job, level, "HP", "CalculateMemberHP") + Mod(relic, 0);
            int mp = Stat(job, level, "MP", "CalculateMemberMP") + Mod(relic, 1);
            int attack = (weapon != null ? Mod(weapon, 40) : jobId == 5 ? 32 + level * 3 : 18 + level) + Mod(relic, 40);
            int defense = 11 + Mod(armor, 42) + Mod(head, 42) + level + Mod(relic, 42);
            int magicDefense = 10 + Mod(armor, 48) + Mod(head, 48) + level + Mod(relic, 48);
            var ally = Fighter(true, hp, attack, defense, 0);
            var stats = Read(ally, "Stats");
            foreach (var field in new[] { "Str", "Dex", "Vit", "Agi", "Mnd", "Spi", "Spd", "Lck" })
                Write(stats, field, Stat(job, level, field, "CalculateMemberStat"));
            Write(stats, "Mnd", Number(stats, "Mnd") + Mod(weapon, 10) + Mod(relic, 10));
            Write(stats, "Spd", Number(stats, "Spd") + Mod(relic, 12));
            Write(stats, "MDef", magicDefense);
            return (ally, job, stats, hp, mp, defense);
        }
        CampaignMonteCarlo.Build Build(int slot, int jobId, int level, int weaponTier, int armorTier, int relicIndex)
        {
            var (ally, job, stats, hp, mp, defense) = AllyFor(jobId, level, weaponTier, armorTier, relicIndex);
            var learned = Rows(job, "AbilityIDs").Select(Convert.ToInt32).ToHashSet();
            var spell = new[] { 1903, 1901, 1900, 6, 5, 264 }.FirstOrDefault(id => learned.Contains(Resolve("Abilities", id))
                                                                                  && (id != 1903 || level >= 7));
            var mana = spell == 0 ? 999 : Number(Published("Abilities", Resolve("Abilities", spell)), "MPCost");
            var cast = spell == 0 ? 0 : Number(Published("Abilities", Resolve("Abilities", spell)), "CTCost");
            var healing = learned.Contains(7) || learned.Contains(Resolve("Abilities", 1902))
                ? -Damage(ally, ally, 1902) : 0;
            var unitePower = new int[(balanceMode == "unite" || simulateAngel) ? uniteCatalog.Count : 0];
            if (unitePower.Length > 0)
            foreach (var move in uniteCatalog.Where(move => move.Jobs.Contains(jobId)))
            {
                if (move.PartyOnly && level == 1 && relicIndex < 0)
                    Check(mp >= move.Cost, $"{move.Name} costs job {jobId} more MP than a fresh level-one hero has");
                var native = uniteRecords[move.Index].Native;
                if (Number(native, "BasePower") != 0 || Number(native, "BasePAtkRate") != 0)
                {
                    int result = Damage(ally, move.Enemy ? nativeBosses[slot] : ally, 2300 + move.Index);
                    Check(move.Enemy ? result > 0 : result < 0, $"{move.Name} returned the wrong native damage/healing sign");
                    unitePower[move.Index] = result;
                }
            }
            return new CampaignMonteCarlo.Build
            {
                Hp = hp, Mp = mp, Speed = Number(stats, "Spd"), Armor = defense,
                Melee = Damage(ally, nativeBosses[slot], 0),
                Spell = spell == 0 ? 0 : Damage(ally, nativeBosses[slot], spell),
                SpellCost = mana, SpellCast = cast, Healing = healing,
                Accuracy = Math.Min(0.97, 0.82 + Number(stats, "Dex") * 0.005),
                UnitePower = unitePower,
                Incoming = enemies[slot].Moves.Select(move => Damage(nativeBosses[slot], ally, move.Ability)).ToArray(),
            };
        }
        CampaignMonteCarlo.InheritedAction BuildInherited(int slot, int job, int level, int weapon,
            int armor, int relic, CampaignMonteCarlo.InheritedSkill skill)
        {
            var (ally, _, _, _, _, _) = AllyFor(job, level, weapon, armor, relic);
            var ability = skill.EffectiveAbility;
            var damage = NativeDamage(ally, skill.Healing ? ally : nativeBosses[slot], ability);
            return new CampaignMonteCarlo.InheritedAction { Skill = skill, Power = skill.Healing ? -damage : damage };
        }
        var prices = Enumerable.Range(1800, 5).Select(id => Number(Published("Items", Resolve("Items", id)), "Cost")).ToArray();
        int samples = int.TryParse(Environment.GetEnvironmentVariable("HOLLOW_STAR_SIM_SAMPLES"), out var requested) ? requested : 1200;
        var adverse = Environment.GetEnvironmentVariable("HOLLOW_STAR_SIM_ADVERSE") == "1";
        if (exhaustive)
        {
            var difficulty = Published("Difficulties", 0);
            Check((string)Read(difficulty, "Name") == "Normal" &&
                  new[] { "MonsterHPRate", "BossHPRate", "MonsterSpdRate", "MonsterPAtkRate", "MonsterPDefRate", "MonsterMDefRate" }
                      .All(field => Number(difficulty, field) == 100), "Exhaustive model expects native Normal combat multipliers");

            CampaignMonteCarlo.Offer Offer(int type, object record)
            {
                if (record == null) return null;
                var id = Number(record, "ID");
                var matches = marketStock.Where(stock => stock.LootType == type && stock.Id == id).ToArray();
                if (matches.Length == 0) return null;
                var result = new CampaignMonteCarlo.Offer { Price = Number(record, "Cost"), Capacity = Number(record, "MaxCapacity"), MinimumLevel = matches.Min(stock => stock.MinimumLevel) };
                foreach (var stock in matches)
                {
                    Check(stock.CostRate == 100, "The exhaustive market fixture requires unmodified stock prices");
                    switch (stock.Gate)
                    {
                        case null:
                        case "THS_CONCORD_BEGUN":
                            result.RealmMask = 256;
                            break;
                        case "THS_CONCORD_STOCK_UNLOCKED":
                            result.RealmMask |= 255;
                            break;
                        default:
                            result.RealmMask |= Enumerable.Range(0, 8).Where(index => bossVictoryFlags["THS_First_" + index] == stock.Gate)
                                .Select(index => 1 << index).Single();
                            break;
                    }
                }
                return result;
            }

            var gear = new CampaignMonteCarlo.Offer[24, 4, 2];
            for (var jobId = 0; jobId < 24; jobId++)
            for (var tier = 0; tier < 4; tier++)
            {
                gear[jobId, tier, 0] = Offer(2, Gear(WeaponType(Job(jobId)), tier));
                gear[jobId, tier, 1] = Offer(2, Gear(BodyType(Job(jobId)), tier));
            }
            var supplies = Enumerable.Range(1800, 5).Select(id => Offer(1, Published("Items", Resolve("Items", id)))).ToArray();
            var gifts = Enumerable.Range(1800, 5).Select(id => openingGifts.TryGetValue((1, Resolve("Items", id)), out int count) ? count : 0).ToArray();
            var gold = 10 + openingGifts.Keys.Where(key => key.LootType == 3).Sum(key => key.Id);
            var inherited = balanceMode is "angel" or "angel-optional"
                ? AngelInheritedCatalog.Read(game, manager, header, hasCastlePhases || version == "1.0.0-rc.12")
                : simulateAngel ? Enumerable.Range(0, 24).Select(_ => Array.Empty<CampaignMonteCarlo.InheritedSkill>()).ToArray()
                : null;
            CampaignMonteCarlo.RunExhaustive(enemies, expNext, Build, gear, supplies, gifts, gold, veteranOuterThreshold, adverse,
                (balanceMode == "unite" || simulateAngel) ? uniteCatalog.ToArray() : null, inherited, BuildInherited, optional,
                hasGaiaUpgrades && Environment.GetEnvironmentVariable("HOLLOW_STAR_GAIA_SPENDING") == "1"
                    ? new CampaignMonteCarlo.GaiaEconomy { Costs = upgradeCosts, Rates = serviceRates } : null);
        }
        else
            CampaignMonteCarlo.Run(enemies, expNext, Build, Price, prices, samples, adverse, veteranOuterThreshold);
        return;
    }

    const int trialsPerCase = 600;
    const int randomSeed = 13471;
    var rng = new Random(randomSeed);
    Console.WriteLine("Boss,Tier,Party,Gear,Trials,Wins,MedianRounds,MedianTonics");
    foreach (var (_, boss) in Authored("Monsters").Where(pair =>
        IsCampaignTroop(Number(pair.Source, "ID")) && (bool)Read(pair.Native, "IsBoss")))
    {
        var level = Number(boss, "Level");
        var tier = level < 7 ? 0 : level < 14 ? 1 : 2;
        var guardianHp = Number(boss, "HP");
        var guardian = Fighter(false, guardianHp, Number(boss, "PAtk"), Number(boss, "PDef"), Number(boss, "Str"));
        Write(Read(guardian, "Stats"), "Mnd", Number(boss, "Mnd"));
        Write(Read(guardian, "Stats"), "MDef", Number(boss, "MDef"));
        var actionIds = Rows(boss, "Actions").Select(action => Number(action, "AbilityID")).ToArray();
        foreach (var setup in new[] { (4, false), (3, false), (4, true), (3, true) })
        {
            var size = setup.Item1;
            var undergeared = setup.Item2;
            var gear = undergeared ? Math.Max(0, tier - 1) : tier;
            var maxHp = new[] { 161, 117, 109, 130 }.Take(size).Select(hp => hp + tier * 100).ToArray();
            var allies = maxHp.Select((hp, i) => Fighter(true, hp,
                (new[] { 40, 38, 32, 37 })[i] + gear * 16 - (undergeared ? 6 : 0),
                (new[] { 38, 28, 22, 31 })[i] + gear * 12,
                (new[] { 16, 16, 19, 15 })[i] + tier * 6)).ToArray();
            var attacks = allies.Select((ally, i) => Math.Max(1, Damage(ally, guardian, i == 2 ? 1900 : 0))).ToArray();
            var response = actionIds.Select(id => allies.Select(ally => Math.Max(1, Damage(guardian, ally, id))).ToArray()).ToArray();
            Check(attacks.All(value => value > 1) && response.All(row => row.All(value => value > 1)),
                  $"Native damage fixture has invalid damage for {Read(boss, "Name")}");
            var wins = new List<int>();
            var heals = new List<int>();
            for (var trial = 0; trial < trialsPerCase; trial++)
            {
                var hp = (int[])maxHp.Clone();
                var foe = guardianHp;
                var tonicCount = 0;
                var signatureUsed = false;
                var relief = tier == 0 ? 50 : 105;
                for (var round = 1; round <= 35; round++)
                {
                    for (var actor = 0; actor < size; actor++)
                    {
                        if (hp[actor] <= 0)
                            continue;
                        var wounded = Enumerable.Range(0, size).Where(i => hp[i] > 0 && hp[i] * 100 < maxHp[i] * 46)
                            .OrderBy(i => hp[i] / (double)maxHp[i]).DefaultIfEmpty(-1).First();
                        if (wounded != -1 && tonicCount < (undergeared ? 2 : 5) && rng.NextDouble() < 0.72)
                        {
                            hp[wounded] = Math.Min(maxHp[wounded], hp[wounded] + relief);
                            tonicCount++;
                        }
                        else if (rng.NextDouble() > 0.10)
                        {
                            foe -= Math.Max(1, (int)(attacks[actor] * (0.84 + rng.NextDouble() * 0.42)));
                        }
                        if (foe <= 0)
                            break;
                    }
                    if (foe <= 0)
                    {
                        wins.Add(round);
                        heals.Add(tonicCount);
                        break;
                    }
                    var living = Enumerable.Range(0, size).Where(i => hp[i] > 0).ToArray();
                    if (living.Length == 0)
                        break;
                    var signature = tier > 0 && foe * 100 < guardianHp * 55 && !signatureUsed;
                    var move = signature ? actionIds.Length - 1 : rng.NextDouble() < 0.25 ? 1 : 0;
                    signatureUsed |= signature;
                    var target = living[rng.Next(living.Length)];
                    if (signature && tier > 0)
                    {
                        foreach (var i in living)
                            hp[i] -= Math.Max(1, response[move][i] * 3 / 4);
                    }
                    else
                    {
                        hp[target] -= Math.Max(1, (int)(response[move][target] * (0.84 + rng.NextDouble() * 0.42)));
                    }
                }
            }
            int Median(List<int> values) => values.Count == 0 ? 0 : values.OrderBy(value => value).ElementAt(values.Count / 2);
            Console.WriteLine($"\"{Read(boss, "Name")}\",{tier + 1},{size},{(undergeared ? "light" : "intended")},{trialsPerCase},{wins.Count},{Median(wins)},{Median(heals)}");
        }
    }
    Console.WriteLine($"Seed {randomSeed}; {17 * 4 * trialsPerCase} encounter trials. Simulated rounds, neutral status/gear fixtures.");
}
