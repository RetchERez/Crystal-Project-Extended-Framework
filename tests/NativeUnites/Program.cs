using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;

if (args.Length < 2 || args.Length > 3)
    throw new ArgumentException("Usage: NativeUnites <Crystal Project.exe> <game dependency directory> [authored mod JSON]");
var dependencyDirectory = Path.GetFullPath(args[1]);
AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
{
    var candidate = Path.Combine(dependencyDirectory, new AssemblyName(request.Name).Name + ".dll");
    return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
};
var game = Assembly.LoadFrom(Path.GetFullPath(args[0]));
const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
Type Native(string name) => game.GetType("Sang." + name, true);
object New(string name) => Activator.CreateInstance(Native(name), true);
object Read(object obj, string name) => obj.GetType().GetField(name, fields).GetValue(obj);
void Write(object obj, string name, object value) => obj.GetType().GetField(name, fields).SetValue(obj, value);
void Global(string name, object value) => Native("SangServices").GetField(name, fields).SetValue(null, value);
object Invoke(Type type, object obj, string method, params object[] values) =>
    type.GetMethods(fields).Single(m => m.Name == method && m.GetParameters().Length == values.Length)
        .Invoke(obj, values);
void Check(bool expression, string message)
{
    if (!expression) throw new InvalidOperationException(message);
}

var rules = Native("Battle.HSUniteRules");
var party = FormatterServices.GetUninitializedObject(Native("PartyData.Party"));
var mods = New("PartyData.ModsCollection");
var header = New("SangData.SangModHeader");
Write(header, "ID", "c9ae41e4-b58e-4979-a186-5e6bf667e4ac");
Invoke(mods.GetType(), mods, "AddMod", header);
var flags = New("PartyData.EntityVariableCollection");
var battle = New("Battle.BattleState");
Write(party, "Mods", mods);
Write(party, "RandomizerFlags", New("PartyData.RandomizerFlags"));
Write(party, "EntityVariables", flags);
Global("Party", party);
Global("BattleState", battle);
Global("FieldState", FormatterServices.GetUninitializedObject(Native("Field.FieldState")));
var members = Array.CreateInstance(Native("Battle.BattlerMember"), 4);
Write(party, "Members", members);
var each = new[] { 9, 4, 1, 3 }.Select((id, index) =>
{
    var member = FormatterServices.GetUninitializedObject(Native("Battle.BattlerMember"));
    Write(member, "IsMember", true);
    foreach (var type in new[] { "BattlerStats", "Turn", "CooldownCollection", "StatusCollection", "BattlerFlags" })
    {
        var field = type == "BattlerStats" ? "Stats" : type == "CooldownCollection" ? "Cooldowns" :
            type == "StatusCollection" ? "Statuses" : type;
        Write(member, field, New("Battle." + type));
    }
    Write(member, "Reactions", Activator.CreateInstance(typeof(System.Collections.Generic.Queue<>).MakeGenericType(Native("Battle.Turn"))));
    Write(member, "Equipment", Array.CreateInstance(Native("SangData.SangEquipment"), 4));
    var job = New("SangData.SangJob");
    Write(job, "ID", id);
    Write(member, "Job", job);
    Write(member, "IsPresent", true);
    Write(member, "HPCurrent", 100);
    Write(member, "MPCurrent", 24);
    members.SetValue(member, index);
    return member;
}).ToArray();
object Turn(int index) => Read(each[index], "Turn");
Type turnState = Native("Battle.Enums.TurnState");
void State(int index, int state) => Write(Turn(index), "State", Enum.ToObject(turnState, state));
int Phase(int index) => Convert.ToInt32(Read(Turn(index), "State"));
bool Usable(int index, object ability) => (bool)Invoke(Native("Battle.BattlerBase"), each[index], "CanUseAbility", ability);
bool Confirm(int index, object ability) => (bool)Invoke(rules, null, "CanConfirm", each[index], ability);
bool Commit(int index) => (bool)Invoke(rules, null, "TryCommit", each[index], Turn(index));
int Mp(int index) => (int)Read(each[index], "MPCurrent");
bool Spent(int index) => (bool)Read(Turn(index), "HSUniteSpent");
void Flag(string key, bool value) => Invoke(flags.GetType(), flags, "SetGlobalFlag", key, value);
object MakeAbility(string marker)
{
    var ability = New("SangData.SangAbility");
    Write(ability, "ID", 2345);
    Write(ability, "Comments", marker);
    Write(ability, "MPCost", 8);
    Write(ability, "IsMAbil", true);
    foreach (var name in new[] { "AbilityMods", "UserStatuses", "TargetStatuses", "EnabledWeaponTypes" })
        Write(ability, name, Array.CreateInstance(ability.GetType().GetField(name, fields).FieldType.GetElementType(), 0));
    return ability;
}
var pair = MakeAbility("THS_UNITE|THS_UNITE_00|9,4");
var trio = MakeAbility("THS_UNITE|THS_UNITE_01|9,4,1");
State(0, 6);
Check(!Usable(0, pair), "Locked Unite is unavailable");
Flag("THS_UNITE_00", true);
Flag("THS_UNITE_01", true);
Check(Usable(0, pair) && Confirm(0, pair) && Usable(0, trio), "Unlocked pair and trio available for initiator");
Check(!Usable(0, MakeAbility("THS_UNITE|THS_UNITE_00|9,4,4")), "Duplicate participants rejected");
State(0, 0);
State(1, 6);
Check(Usable(1, pair), "Both named participants can initiate");
State(1, 0);
State(0, 6);
Write(each[1], "IsPresent", false);
Check(!Confirm(0, pair), "Reserve partner excluded");
Write(each[1], "IsPresent", true);
Write(each[1], "HPCurrent", 0);
Check(!Confirm(0, pair), "KO partner excluded");
Write(each[1], "HPCurrent", 100);
var tags = (IList)Read(Read(each[1], "Stats"), "Tags");
var tag = Native("SangData.SangDataEnums.SangStatModTag");
tags.Add(Enum.ToObject(tag, 530));
Check(!Usable(0, pair), "Disabled partner excluded");
tags.Clear();
tags.Add(Enum.ToObject(tag, 208));
Check(!Usable(0, pair), "Silenced partner excluded from magic Unite");
tags.Clear();
Write(Turn(1), "Ability", pair);
Check(!Confirm(0, pair), "Queued partner excluded");
Write(Turn(1), "Ability", null);
Write(Turn(1), "IsFreeTurn", true);
Check(!Confirm(0, pair), "Native free turn cannot be pledged");
Write(Turn(1), "IsFreeTurn", false);
Write(each[1], "MPCurrent", 7);
Check(!Confirm(0, pair), "Partner with insufficient MP cannot confirm");
Write(Turn(0), "Ability", pair);
((IList)Read(Turn(0), "Targets")).Add(each[2]);
State(0, 15);
Check(!Commit(0) && Mp(0) == 24 && Mp(1) == 7 && !Spent(1), "Invalidated selection commits no resource");
Write(each[1], "MPCurrent", 24);
Write(battle, "EscapeFlag", true);
Check(!Commit(0) && Mp(0) == 24, "Escape commits no resource");
Write(battle, "EscapeFlag", false);
var manager = FormatterServices.GetUninitializedObject(Native("SangData.SangDataManager"));
var abilities = Array.CreateInstance(Native("SangData.SangAbility"), 6);
abilities.SetValue(pair, 1);
abilities.SetValue(trio, 2);
Write(manager, "Abilities", abilities);
Global("SangDataManager", manager);
var list = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(pair.GetType()));
State(0, 6);
Invoke(rules, null, "Append", each[0], Read(each[0], "Job"), list);
Check(list.Count == 2 && list.Contains(pair) && list.Contains(trio), "Native list receives remapped ability objects");
State(0, 15);
Check(Commit(0) && Mp(0) == 16 && Mp(1) == 16 && Mp(2) == 24 && Mp(3) == 24, "Only actual users pay flat MP");
Check(Phase(1) == 0 && Spent(1), "Ordinary partner start ticks preserved on original timeline");
Check(!Commit(0) && Mp(0) == 16 && Mp(1) == 16, "Execution cannot pay twice");
State(2, 6);
Check(!Confirm(2, MakeAbility("THS_UNITE|THS_UNITE_01|1,4")), "Another initiator cannot reserve the same spent partner's native turn");
State(2, 0);
Invoke(Native("Battle.AbilityProcessor"), null, "ResolveAbilityCosts", each[0], pair);
Check(Mp(0) == 16, "Native cost phase cannot charge actor twice");
State(1, 5);
Invoke(rules, null, "GuardTurn", each[1], Turn(1));
Check(Phase(1) == 18 && !Spent(1), "Existing native skip/end handles pledged turn");
Invoke(Turn(0).GetType(), Turn(0), "Clear");
Invoke(Turn(1).GetType(), Turn(1), "Clear");
State(0, 15);
Write(Turn(0), "Ability", trio);
((IList)Read(Turn(0), "Targets")).Add(each[3]);
Check(Commit(0) && Mp(0) == 8 && Mp(1) == 8 && Mp(2) == 16 && Spent(1) && Spent(2) && !Spent(3),
    "Three-way Unite is atomic and leaves the fourth member uninvolved");
Invoke(Turn(2).GetType(), Turn(2), "Clear");
Check(!Spent(2), "Native turn clear resets all transient participation");
Console.WriteLine("PASS native Unite locked, pair/trio menu, restrictions, confirmation, atomic MP, action timing and cleanup");


foreach (var hook in new[]
{
    new[] { "Window.Battle.Command.WindowBattleAbilitySelect", "RefreshContent" },
    new[] { "Window.Battle.Command.WindowBattleTarget", "UpdateInput" },
    new[] { "Battle.TurnProcessor", "ProcessTurn" },
    new[] { "Battle.HTurn", "End" },
    new[] { "Battle.HTurn", "GetIsFreeTurn" },
    new[] { "Battle.HTurn", "GetIsFreeTurnAbility" },
    new[] { "Battle.HTurn", "GetIsRepeatCheese" }
})
    RuntimeHelpers.PrepareMethod(Native(hook[0]).GetMethod(hook[1], fields).MethodHandle);

void AssignJob(int index, int id)
{
    var job = Read(each[index], "Job");
    Write(job, "ID", id);
    Write(job, "AbilityIDs", Array.Empty<int>());
}
IList AsMenu(int index)
{
    var abilityWindow = FormatterServices.GetUninitializedObject(Native("Window.Battle.Command.WindowBattleAbilitySelect"));
    var menu = FormatterServices.GetUninitializedObject(Native("Window.Menu"));
    var menuItem = Native("Window.MenuItemBase");
    var menuItems = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(menuItem));
    Write(menu, "Items", menuItems);
    Write(menu, "_pool", Activator.CreateInstance(typeof(System.Collections.Generic.Stack<>).MakeGenericType(menuItem)));
    Native("Window.WindowBase").GetField("Menu", fields).SetValue(abilityWindow, menu);
    Write(abilityWindow, "_member", each[index]);
    Write(abilityWindow, "_job", Read(each[index], "Job"));
    Write(abilityWindow, "_sortedAbilities", Activator.CreateInstance(list.GetType()));
    Global("UserData", FormatterServices.GetUninitializedObject(Native("PartyData.UserData")));
    Invoke(abilityWindow.GetType(), abilityWindow, "RefreshContent");
    return menuItems;
}
for (var memberIndex = 0; memberIndex < 4; memberIndex++)
{
    Invoke(Turn(memberIndex).GetType(), Turn(memberIndex), "Clear");
    Write(each[memberIndex], "MPCurrent", 24);
    AssignJob(memberIndex, new[] { 9, 4, 1, 3 }[memberIndex]);
}
State(0, 6);
var generatedMenu = AsMenu(0);
Check(generatedMenu.Count == 2 && generatedMenu.Cast<object>().All(item => (bool)Read(item, "IsEnabled") && (bool)Read(item, "_isUsable")),
    "Native ability window actually inserts and enables both eligible test skills");
Console.WriteLine("PASS actual battle ability menu refresh, target input and turn processor CLR hooks");

var partyPair = MakeAbility("THS_UNITE|THS_UNITE_00|9,4|PARTY");
var partyTrio = MakeAbility("THS_UNITE|THS_UNITE_01|9,4,1|PARTY");
var emptyFlags = New("PartyData.EntityVariableCollection");
Write(party, "EntityVariables", emptyFlags);
abilities.SetValue(partyPair, 1);
abilities.SetValue(partyTrio, 2);
Check(AsMenu(0).Count == 2 && Usable(0, partyPair) && Usable(0, partyTrio),
    "Party-only pair and trio appear and work without a learned flag");
Write(each[1], "HPCurrent", 0);
Check(AsMenu(0).Count == 2 && AsMenu(0).Cast<object>().All(item => !(bool)Read(item, "_isUsable"))
    && !Usable(0, partyPair) && !Confirm(0, partyPair), "KO pair partner disables but does not hide both visible commands");
Write(each[1], "HPCurrent", 100);
Write(each[1], "MPCurrent", 7);
Check(AsMenu(0).Count == 2 && AsMenu(0).Cast<object>().All(item => !(bool)Read(item, "_isUsable"))
    && !Usable(0, partyPair) && !Confirm(0, partyPair), "Partner low MP disables but does not hide both visible commands");
Write(each[1], "MPCurrent", 24);
Write(each[2], "IsPresent", false);
Check(AsMenu(0).Count == 1 && Usable(0, partyPair) && !Usable(0, partyTrio), "Reserve third hero hides trio only");
Write(each[2], "IsPresent", true);
Write(each[1], "IsPresent", false);
Invoke(emptyFlags.GetType(), emptyFlags, "SetGlobalFlag", "THS_UNITE_00", true);
Invoke(emptyFlags.GetType(), emptyFlags, "SetGlobalFlag", "THS_UNITE_01", true);
Check(AsMenu(0).Count == 0 && !Usable(0, partyPair) && !Usable(0, partyTrio), "Even prior lesson flags cannot bypass a missing party member");
Write(each[1], "IsPresent", true);
Check(!Usable(0, MakeAbility("THS_UNITE|THS_UNITE_00|9,4|party")), "Mode token is exact and ordinal");
Write(party, "EntityVariables", New("PartyData.EntityVariableCollection"));
foreach (var (ability, size) in new[] { (partyPair, 2), (partyTrio, 3) })
{
    for (var i = 0; i < 4; i++)
    {
        Invoke(Turn(i).GetType(), Turn(i), "Clear");
        Write(each[i], "MPCurrent", 24);
    }
    State(0, 15);
    Write(Turn(0), "Ability", ability);
    ((IList)Read(Turn(0), "Targets")).Add(each[0]);
    Write(each[1], "MPCurrent", 7);
    Check(!Commit(0) && Mp(0) == 24 && Mp(1) == 7 && !Spent(1), "Stale PARTY eligibility costs nothing");
    Write(each[1], "MPCurrent", 24);
    Invoke(rules, null, "GuardTurn", each[0], Turn(0));
    Check(Phase(0) == 15 && Enumerable.Range(0, size).All(i => Mp(i) == 16)
        && Enumerable.Range(1, size - 1).All(Spent) && Enumerable.Range(size, 4 - size).All(i => Mp(i) == 24 && !Spent(i)),
        "Native PARTY pair/trio pays all and only named participants");
}
Console.WriteLine("PASS actual PARTY pair/trio availability, KO and MP visibility, reserve exclusion, and atomic turn/MP commit");

if (party.GetType().GetMethod("HSIsPlayerMember", fields) != null)
{
    var roster = Array.CreateInstance(each[0].GetType(), 25);
    roster.SetValue(each[3], 24);
    Write(party, "HSRosterMembers", roster);
    Write(party, "HSOriginHeroId", 24);
    AssignJob(3, 4);
    for (var i = 0; i < 4; i++)
    {
        Invoke(Turn(i).GetType(), Turn(i), "Clear");
        Write(each[i], "MPCurrent", 24);
    }
    State(0, 15);
    Check(Usable(0, partyPair) && !Usable(3, partyPair), "The same-job player cannot join a named Unite");
    Write(each[1], "IsPresent", false);
    Check(!Usable(0, partyPair), "A same-job player cannot substitute for a named companion");
    Write(each[1], "IsPresent", true);
    Write(Turn(0), "Ability", partyPair);
    ((IList)Read(Turn(0), "Targets")).Add(each[0]);
    Invoke(rules, null, "GuardTurn", each[0], Turn(0));
    Check(Mp(0) == 16 && Mp(1) == 16 && Mp(3) == 24 && !Spent(3),
        "A duplicate player class must not block a named pair or pay its Unite cost");
    Write(party, "HSOriginHeroId", -1);
    AssignJob(3, 3);
    Console.WriteLine("PASS a same-job protagonist neither blocks nor replaces a named Unite partner");
}

Write(party, "EntityVariables", flags);

if (args.Length == 3)
{
    var databaseDirectory = Path.Combine(dependencyDirectory, "Content", "Database") + Path.DirectorySeparatorChar;
    var nativeManagerType = Native("SangData.SangDataManager");
    var nativeManager = Activator.CreateInstance(nativeManagerType, fields, null, new object[] { databaseDirectory }, null);
    Global("SangDataManager", nativeManager);
    Global("StartupFlags", Activator.CreateInstance(Native("Dev.StartupFlags"), fields, null, new object[] { false }, null));
    Native("GameSystem").GetField("Random", fields).SetValue(null, new Random(1701));
    Invoke(nativeManagerType, nativeManager, "Load");
    var loadDatabase = Native("Utility.JsonIO").GetMethods(fields)
        .Single(method => method.Name == "LoadJsonFile" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1);
    var biomes = (Array)Native("Voxel.CBiome").GetField("BIOMES", fields).GetValue(null);
    var stockBiomes = (Array)loadDatabase.MakeGenericMethod(Native("Voxel.BiomeType").MakeArrayType())
        .Invoke(null, new object[] { Path.Combine(databaseDirectory, "biome") });
    Array.Copy(stockBiomes, biomes, stockBiomes.Length);
    var modPath = Path.GetFullPath(args[2]);
    var json = File.ReadAllText(modPath);
    var serialize = Assembly.LoadFrom(Path.Combine(dependencyDirectory, "Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
    var nativeDeserialize = serialize.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) });
    var actualHeader = nativeDeserialize.Invoke(null, new object[] { json, Native("SangData.SangModHeader") });
    var modId = (string)Read(actualHeader, "ID");
    var maps = Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(Native("PartyData.ModIDMap")));
    var hMods = Native("PartyData.HMods");
    Invoke(hMods, null, "RefreshOrigIDCache", nativeManager, biomes);
    Native("SangData.ModManager").GetField("_modPaths", fields).SetValue(null,
        new System.Collections.Generic.Dictionary<string, string> { [modId] = modPath });
    Invoke(nativeManagerType, nativeManager, "ApplyMod", actualHeader, maps, false, true, false);
    Invoke(Native("SangData.DataReferenceUtil"), null, "Validate", nativeManager);
    var realUnites = ((Array)Read(nativeManager, "Abilities")).Cast<object>()
        .Where(value => value != null && ((string)Read(value, "Comments"))?.StartsWith("THS_UNITE|", StringComparison.Ordinal) == true)
        .ToArray();
    Check(realUnites.Length == 1 || realUnites.Length == 10, "Compiled prototype or release contains every authored native Unite");
    foreach (var candidate in realUnites)
    {
        var marker = ((string)Read(candidate, "Comments")).Split('|');
        var combination = marker[2].Split(',').Select(int.Parse).ToArray();
        var count = combination.Length;
        var cohort = combination.Concat(Enumerable.Range(0, 24).Except(combination)).Take(4).ToArray();
        for (var memberIndex = 0; memberIndex < 4; memberIndex++)
        {
            Invoke(Turn(memberIndex).GetType(), Turn(memberIndex), "Clear");
            Write(each[memberIndex], "MPCurrent", 24);
            AssignJob(memberIndex, cohort[memberIndex]);
        }

        State(0, 6);
        if (marker.Length == 3)
        {
            Flag(marker[1], false);
            Check(!Usable(0, candidate) && AsMenu(0).Count == 0, "Locked legacy skill absent from native menu: " + marker[1]);
            Flag(marker[1], true);
        }
        else
        {
            Check(marker.Length == 4 && marker[3] == "PARTY", "Authored RC8 skill uses the PARTY mode: " + marker[1]);
            Flag(marker[1], false);
        }
        var entries = AsMenu(0);
        Check(entries.Count == 1 && ReferenceEquals(Read(entries[0], "_ability"), candidate)
            && (bool)Read(entries[0], "_isUsable"), "Compiled authored ability appears in actual native battle menu: " + marker[1]);
        var cost = (int)Read(candidate, "MPCost");
        Check((int)Read(entries[0], "_mpCost") == cost, "Menu displays flat true Unite payment: " + marker[1]);

        if (marker[1] == "THS_UNITE_00")
        {
            // Reach the real controller confirmation path with native no-audio and combat log objects.
            var targetWindow = FormatterServices.GetUninitializedObject(Native("Window.Battle.Command.WindowBattleTarget"));
            Write(targetWindow, "_battler", each[0]);
            Write(targetWindow, "_turnAbility", candidate);
            Write(targetWindow, "_isSelectingMembers", true);
            var targetMembers = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>)
                .MakeGenericType(Native("Battle.BattlerBase")));
            foreach (var battler in each) targetMembers.Add(battler);
            Write(targetWindow, "_members", targetMembers);
            var inputState = FormatterServices.GetUninitializedObject(Native("Input.InputState"));
            var inputButtons = new bool[12];
            inputButtons[4] = true;
            Write(inputState, "Input", inputButtons);
            Native("Audio.AudioManager").GetField("_effectManager", fields)
                .SetValue(null, New("Audio.Disabled.DisabledEffectManager"));
            Global("CombatLogManager", New("Battle.Log.CombatLogManager"));
            Invoke(Native("Battle.HMotion"), null, "Initialize");
            Write(each[0], "Motion", Activator.CreateInstance(Native("Battle.Motion"), fields, null, new[] { each[0] }, null));
            Write(Turn(0), "Ability", candidate);
            Write(each[1], "MPCurrent", cost - 1);
            Invoke(targetWindow.GetType(), targetWindow, "UpdateInput", inputState);
            Check(Phase(0) == 6 && Mp(0) == 24 && Mp(1) == cost - 1,
                "Real target confirmation rejects a stale partner without charging");
            Write(each[1], "MPCurrent", 24);
            Invoke(targetWindow.GetType(), targetWindow, "UpdateInput", inputState);
            Check(Phase(0) == 7 && Mp(0) == 24 && Mp(1) == 24 && !Spent(1),
                "Real target confirmation charges a native turn without spending MP until effect");
            Console.WriteLine("PASS actual Common Bell target confirmation and stale partner cancellation");
        }
        State(0, 15);
        Write(Turn(0), "Ability", candidate);
        ((IList)Read(Turn(0), "Targets")).Add(each[0]);
        Invoke(rules, null, "GuardTurn", each[0], Turn(0));
        Check(Phase(0) == 15 && Enumerable.Range(0, count).All(i => Mp(i) == 24 - cost)
            && Enumerable.Range(1, count - 1).All(Spent) && Enumerable.Range(count, 4 - count).All(i => Mp(i) == 24 && !Spent(i)),
            "Compiled effect is admitted only after all eligible users pay: " + marker[1]);
        Flag(marker[1], false);
    }
    Console.WriteLine($"PASS native ApplyMod and real battle-menu/commit hooks for {realUnites.Length} authored Unite abilities");
}
