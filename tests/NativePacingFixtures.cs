using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

if (args.Length != 3)
    throw new ArgumentException("Usage: NativePacingFixtures <game exe> <mod JSON path> <output JSON path>");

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
var party = FormatterServices.GetUninitializedObject(TypeOf("PartyData.Party"));
Write(party, "GameplayFlags", Create(TypeOf("PartyData.GameplayFlags")));
Static("SangServices", "Party", party);
var calculator = TypeOf("Battle.Calculator");
var expNext = (int[])Field(TypeOf("PartyData.CParty"), "EXP_REQ").GetValue(null);
var thresholds = new Dictionary<string, object>();
int cumulative = 0;
for (int level = 1; level <= 61; level++)
{
    thresholds.Add(level.ToString(), new { cumulative, next = expNext[level] });
    cumulative += expNext[level];
}
object Fighter(bool hero, object monster = null)
{
    var result = FormatterServices.GetUninitializedObject(TypeOf(hero ? "Battle.BattlerMember" : "Battle.BattlerMonster"));
    var stats = Create(TypeOf("Battle.BattlerStats"));
    Call(stats.GetType(), stats, "Clear");
    Write(result, "Stats", stats);
    Write(result, "HPCurrent", 100);
    Write(result, "IsPresent", true);
    Write(result, "IsMember", hero);
    Write(result, "IsMonster", !hero);
    Write(result, "Statuses", Create(TypeOf("Battle.StatusCollection")));
    Write(result, "BattlerFlags", Create(TypeOf("Battle.BattlerFlags")));
    if (hero)
    {
        Write(result, "Levels", FormatterServices.GetUninitializedObject(TypeOf("PartyData.LevelsCollection")));
        Write(result, "Job", Published("Jobs", 0));
        Write(result, "JP", Create(TypeOf("PartyData.JPCollection")));
    }
    else
    {
        Write(result, "_data", monster);
        foreach (var field in new[] { "Exp", "JP", "Money", "IsBoss" }) Write(result, field, Read(monster, field));
        Write(result, "Threat", Create(TypeOf("Battle.ThreatCollection")));
        foreach (var field in new[] { "HP", "MP", "PAtk", "PDef", "MDef", "Str", "Dex", "Agi", "Mnd", "Spi", "Vit", "Spd", "Lck", "PPen", "MPen" })
            Write(stats, field, Read(monster, field));
    }
    return result;
}
float Curve(string field, int x)
{
    var curve = Field(TypeOf("Battle.CBattle"), field).GetValue(null);
    return (float)Call(curve.GetType(), curve, "Evaluate", (float)x);
}
var curves = new Dictionary<string, object>();
foreach (var name in new[] { "DIFF_LEVEL_EXP_RATE", "DIFF_LEVEL_JP_RATE" })
    curves.Add(name, Enumerable.Range(-30, 61).ToDictionary(x => x.ToString(), x => Curve(name, x)));
foreach (var name in new[] { "TROOP_SIZE_EXP_RATE", "TROOP_SIZE_JP_RATE" })
    curves.Add(name, Enumerable.Range(1, 8).ToDictionary(x => x.ToString(), x => Curve(name, x)));
curves.Add("CUMULATIVE_JP_RATE", new[] { 0, 100, 500, 1000, 2000, 5000, 10000 }.ToDictionary(x => x.ToString(), x => Curve("CUMULATIVE_JP_RATE", x)));
var hero = Fighter(true);
var troops = new Dictionary<string, object>();
var authoredMonsters = Authored("Monsters").ToDictionary(pair => Number(pair.Native, "ID"), pair => pair);
foreach (var pair in Authored("Troops"))
{
    var rows = Rows(pair.Native, "Members").Where(row => !(bool)Read(row, "BeginBattleDead")).ToArray();
    var monsters = rows.Select(row => Published("Monsters", Number(row, "MonsterID"))).ToArray();
    var fighters = monsters.Select(monster => Fighter(false, monster)).ToArray();
    var xp = new Dictionary<string, int>();
    var deadXp = new Dictionary<string, int>();
    var jpByTotal = new Dictionary<string, object>();
    for (int level = 1; level <= 25; level++)
    {
        Write(Read(hero, "Levels"), "Level", level);
        Write(hero, "HPCurrent", 100);
        xp.Add(level.ToString(), fighters.Sum(foe => (int)Call(calculator, null, "CalculateExpReward", hero, foe, fighters.Length)));
        Write(hero, "HPCurrent", 0);
        deadXp.Add(level.ToString(), fighters.Sum(foe => (int)Call(calculator, null, "CalculateExpReward", hero, foe, fighters.Length)));
    }
    foreach (int total in new[] { 0, 100, 500, 1000, 2000, 5000, 10000 })
    {
        var jp = Create(TypeOf("PartyData.JPCollection"));
        Call(jp.GetType(), jp, "CollectJP", Read(hero, "Job"), total);
        Write(hero, "JP", jp);
        var awards = new Dictionary<string, int>();
        for (int level = 1; level <= 25; level++)
        {
            Write(Read(hero, "Levels"), "Level", level);
            Write(hero, "HPCurrent", 100);
            awards.Add(level.ToString(), fighters.Sum(foe => (int)Call(calculator, null, "CalculateJPReward", hero, foe, fighters.Length)));
        }
        jpByTotal.Add(total.ToString(), awards);
    }
    troops.Add(Number(pair.Source, "ID").ToString(), new {
        name = Read(pair.Source, "Name"), gold = monsters.Sum(m => Number(m, "Money")),
        monster_ids = monsters.Select(m => authoredMonsters.TryGetValue(Number(m, "ID"), out var entry) ? Number(entry.Source, "ID") : Number(m, "ID")).ToArray(),
        monster_levels = monsters.Select(m => Number(m, "Level")).ToArray(),
        monster_is_boss = monsters.Select(m => (bool)Read(m, "IsBoss")).ToArray(),
        raw_xp = monsters.Sum(m => Number(m, "Exp")), raw_jp = monsters.Sum(m => Number(m, "JP")),
        xp_by_party_level = xp, dead_xp_by_party_level = deadXp,
        jp_by_party_level = jpByTotal["0"], jp_by_total_earned = jpByTotal
    });
}
var items = Authored("Items").ToDictionary(pair => Number(pair.Source, "ID").ToString(), pair => (object)new { name = Read(pair.Native, "Name"), cost = Number(pair.Native, "Cost"), capacity = Number(pair.Native, "MaxCapacity") });
var gear = Authored("Equipment").ToDictionary(pair => Number(pair.Source, "ID").ToString(), pair => (object)new { name = Read(pair.Native, "Name"), cost = Number(pair.Native, "Cost") });
int Damage(object user, object target, object ability)
{
    var arguments = new[] { Activator.CreateInstance(TypeOf("Battle.Structs.CalculatedDamage")), user, target, ability };
    foreach (var stage in new[] { "CalculateBaseAttack", "CalculateDefenseReduction", "CalculateDamageNonCrit" })
        Call(calculator, null, stage, arguments);
    return Number(arguments[0], "Damage");
}
object Ability(int id) => Published("Abilities", Resolve("Abilities", id));
int Mod(object equipment, int tag) => equipment == null ? 0 : Rows(equipment, "StatMods").Where(row => Number(row, "Tag") == tag).Sum(row => Number(row, "Value1"));
object Gear(int kind, int tier) => kind < 0 || tier < 0 ? null : Published("Equipment", Resolve("Equipment", 1820 + tier * 20 + kind));
int Stat(object job, int level, string rating, string method)
{
    int field = Number(job, rating + "Rating");
    return (int)Call(calculator, null, method, level, field, level * field, false);
}
var combat = new Dictionary<string, object>();
CampaignMonteCarlo.VerifyOptionalBattle();
CampaignMonteCarlo.ValidateUniteModel();
int[] jobs = { 1, 11, 17, 19 };
var fight = typeof(CampaignMonteCarlo).GetMethod("FightOptional", members);
var walletType = typeof(CampaignMonteCarlo).GetNestedType("Wallet", members);
var vitalsType = typeof(CampaignMonteCarlo).GetNestedType("BattleVitals", members);
var buildCache = new Dictionary<(int, int, int, int), CampaignMonteCarlo.Build>();
CampaignMonteCarlo.Build Build(object monster, int jobId, int level, int tier, int[] moves)
{
    var key = (Number(monster, "ID"), jobId, level, tier);
    if (buildCache.TryGetValue(key, out var cached)) return cached;
    var foe = Fighter(false, monster);
    var ally = Fighter(true);
    var stats = Read(ally, "Stats");
    var job = Published("Jobs", jobId);
    int preferred = Number(job, "PreferredHandAType");
    var canWield = Rows(job, "EquipmentTypes").Select(Convert.ToInt32).ToArray();
    int kind = canWield.Contains(preferred) ? preferred : canWield.Where(k => k < 11).DefaultIfEmpty(-1).First();
    var weapon = Gear(kind, tier);
    var body = Gear(Number(job, "PreferredBodyType"), tier);
    var head = Gear(Number(job, "PreferredHeadType"), tier);
    var ring = Gear(18, tier);
    int hp = Stat(job, level, "HP", "CalculateMemberHP");
    int mp = Stat(job, level, "MP", "CalculateMemberMP") + Mod(ring, 1);
    Write(stats, "HP", hp); Write(stats, "MP", mp);
    Write(stats, "PAtk", weapon != null ? Mod(weapon, 40) : jobId == 5 ? 32 + level * 3 : 18 + level);
    Write(stats, "PDef", 11 + Mod(body, 42) + Mod(head, 42) + level);
    Write(stats, "MDef", 10 + Mod(body, 48) + Mod(head, 48) + level);
    foreach (var field in new[] { "Str", "Dex", "Vit", "Agi", "Mnd", "Spi", "Spd", "Lck" })
        Write(stats, field, Stat(job, level, field, "CalculateMemberStat"));
    Write(stats, "Mnd", Number(stats, "Mnd") + Mod(weapon, 10));
    var learned = Rows(job, "AbilityIDs").Select(Convert.ToInt32).ToHashSet();
    int spell = new[] { 1903, 1901, 1900, 6, 5, 264 }.FirstOrDefault(id => learned.Contains(Resolve("Abilities", id)) && (id != 1903 || level >= 7));
    var build = new CampaignMonteCarlo.Build {
        Hp = hp, Mp = mp, Speed = Number(stats, "Spd"), Armor = Number(stats, "PDef"),
        Melee = Damage(ally, foe, Ability(0)), Spell = spell == 0 ? 0 : Damage(ally, foe, Ability(spell)),
        SpellCost = spell == 0 ? 999 : Number(Ability(spell), "MPCost"),
        SpellCast = spell == 0 ? 0 : Number(Ability(spell), "CTCost"),
        Healing = learned.Contains(7) || learned.Contains(Resolve("Abilities", 1902)) ? -Damage(ally, ally, Ability(1902)) : 0,
        Accuracy = Math.Min(0.97, 0.82 + Number(stats, "Dex") * 0.005),
        Incoming = moves.Select(id => Damage(foe, ally, Published("Abilities", id))).ToArray(),
        UnitePower = Array.Empty<int>()
    };
    buildCache.Add(key, build);
    return build;
}
foreach (var pair in Authored("Troops").Where(p => Number(p.Source, "ID") >= 1900 && Number(p.Source, "ID") < 2200))
{
    var monsters = Rows(pair.Native, "Members").Where(row => !(bool)Read(row, "BeginBattleDead")).Select(row => Published("Monsters", Number(row, "MonsterID"))).ToArray();
    if (monsters.Length == 0 || monsters.Length > 3) continue;
    var foes = monsters.Select((monster, slot) => new CampaignMonteCarlo.Boss {
        Slot = slot, Rank = (bool)Read(monster, "IsBoss") ? 2 : 0,
        UseAuthoredActions = authoredMonsters.TryGetValue(Number(monster, "ID"), out var entry) && Number(entry.Source, "ID") >= 1990 && Number(entry.Source, "ID") <= 1993,
        Name = (string)Read(monster, "Name"), Hp = Number(monster, "HP"), Mp = Number(monster, "MP"), Speed = Number(monster, "Spd"),
        Moves = Rows(monster, "Actions").Select(action => {
            var ability = Published("Abilities", Number(action, "AbilityID"));
            var effect = Rows(ability, "TargetStatuses").FirstOrDefault();
            int hpPercent = 100, prerequisite = -1;
            bool once = false;
            foreach (var condition in Rows(action, "Conds"))
            {
                int variable = Number(condition, "CondVar"), operation = Number(condition, "CondEval"), value = Number(condition, "Value");
                if (variable == 10 && operation == 1 && value < 100) hpPercent = value;
                else if (variable == 60 && operation == 2 && value == 0) once = true;
                else if (variable == 66 && operation == 3 && value == 1) prerequisite = Number(condition, "Data1");
            }
            return new CampaignMonteCarlo.Move { Ability = Number(ability, "ID"), PowerCost = Number(ability, "MPCost"),
                Priority = Number(action, "Priority"), MaxHpPercent = hpPercent, Once = once, AfterAbility = prerequisite,
                CastTime = Number(ability, "CTCost"), Weight = Number(action, "Weight"), All = Number(ability, "Scope") == 1,
                Physical = (bool)Read(ability, "IsPAbil"), Magical = (bool)Read(ability, "IsMAbil"),
                Status = effect == null ? -1 : Number(effect, "StatusID"), Chance = effect == null ? 0 : Number(effect, "Chance"), Turns = effect == null ? 0 : Number(effect, "Count") };
        }).ToArray()
    }).ToArray();
    var fixtures = new Dictionary<string, object>();
    for (int level = 1; level <= 20; level++)
    for (int tier = 0; tier < 4; tier++)
    {
        var matchups = monsters.Select((monster, slot) => jobs.Select(job => Build(monster, job, level, tier, foes[slot].Moves.Select(m => m.Ability).ToArray())).ToArray()).ToArray();
        int wins = 0, turns = 0, damage = 0, knockouts = 0, hpLeft = 0, mpLeft = 0;
        const int samples = 16;
        for (int seed = 0; seed < samples; seed++)
        {
            var supplies = Activator.CreateInstance(walletType, true);
            var vitals = Activator.CreateInstance(vitalsType, true);
            var outcome = ((bool Won, int Rounds, int Knockouts, int DamageTaken, int DamageDealt))fight.Invoke(null,
                new object[] { foes, matchups, supplies, new Random(7717 + seed), false, null, null, vitals });
            if (outcome.Won) wins++;
            // Existing model includes a victory marker in its Rounds result.
            turns += outcome.Rounds - (outcome.Won ? 1 : 0); damage += outcome.DamageTaken; knockouts += outcome.Knockouts;
            hpLeft += ((int[])Read(vitals, "Hp")).Sum(value => Math.Max(0, value));
            mpLeft += ((int[])Read(vitals, "Mp")).Sum(value => Math.Max(0, value));
        }
        fixtures.Add(level + ":" + tier, new {
            win_rate = wins / (double)samples, enemy_turns_mean = turns / (double)samples,
            damage_taken_mean = damage / (double)samples, knockouts_mean = knockouts / (double)samples,
            hp_remaining_mean = hpLeft / (double)samples, mp_remaining_mean = mpLeft / (double)samples,
            party_hp = matchups[0].Sum(member => member.Hp), party_mp = matchups[0].Sum(member => member.Mp),
            melee = matchups.Select(row => row.Select(member => member.Melee).ToArray()).ToArray(),
            incoming = matchups.Select(row => row.Select(member => member.Incoming).ToArray()).ToArray()
        });
    }
    combat.Add(Number(pair.Source, "ID").ToString(), fixtures);
}
var result = new {
    schema = 1, generated_utc = DateTime.UtcNow.ToString("o"),
    executable, modPath, xp_thresholds = thresholds, troops, curves, items, gear, combat, biomes,
    combat_policy = new { jobs, gear = "Preferred weapon, head, body and ring at the same tier. No shield or relic. Full HP/MP at battle entry, no consumables, no Unites/inherited moves.", samples = 16, model = "Existing CampaignMonteCarlo.FightOptional with native damage stages; native battle engine/AI not executed. Learned class spell availability follows the existing harness assumption, without JP gates." },
    limitations = new[] { "Rewards use exact native calculators, neutral boosts, alive party members, normal gameplay flags.", "JP tables depend on accumulated own-job JP and are not flat rewards.", "Gold is per party, XP and JP are per member; no random drops are included.", "Combat stats follow the existing harness fixture formulas, including manual defense baselines. Only growth and damage stages use native calculators; BattlerMember.RecalcStats is not executed.", "No game window, battle controller, AI, save, or full playthrough was started." }
};
var json = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
File.WriteAllText(outputPath, json.Serialize(result));
Console.WriteLine("PASS exact native reward fixtures: " + troops.Count + " troops, levels 1..25, seven JP accumulation buckets; thresholds 1..61");
