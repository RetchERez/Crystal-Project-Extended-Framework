using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;

if (args.Length != 3)
    throw new ArgumentException("Usage: NativeStatReload <private game exe> <save copy> <scratch directory>");
var exe = Path.GetFullPath(args[0]);
var game = Path.GetDirectoryName(exe)!;
var scratch = Path.Combine(Path.GetFullPath(args[2]), $"stat-reload-{Guid.NewGuid():N}");
var saveDir = Path.Combine(scratch, "Save");
Directory.CreateDirectory(saveDir);
File.Copy(args[1], Path.Combine(saveDir, "save1.sav"));
AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
{
    var name = new AssemblyName(request.Name);
    var dependency = Path.Combine(game, name.Name + ".dll");
    return File.Exists(dependency) ? Assembly.LoadFrom(dependency) : null;
};
var assembly = Assembly.LoadFrom(exe);
const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
Type GameType(string name) => assembly.GetType("Sang." + name, throwOnError: true)!;
object? Read(object obj, string name) => obj.GetType().GetField(name, flags)!.GetValue(obj);
object? Call(Type type, string name, object? target, params object?[] values) =>
    type.GetMethods(flags).Single(m => m.Name == name && m.GetParameters().Length == values.Length).Invoke(target, values);
void Write(object obj, string name, object value) => obj.GetType().GetField(name, flags)!.SetValue(obj, value);
int Number(object obj, string name) => (int)Read(obj, name)!;
object Create(Type type, params object[] values) =>
    type.GetConstructor(flags & ~BindingFlags.Static, null, values.Select(v => v.GetType()).ToArray(), null)!.Invoke(values);
void SetStatic(string type, string name, object value) => GameType(type).GetField(name, flags)!.SetValue(null, value);
void Init(string type, string method = "Initialize") => Call(GameType(type), method, null);

var dataType = GameType("SangData.SangDataManager");
var data = Create(dataType, Path.Combine(game, "Content", "Database") + Path.DirectorySeparatorChar);
SetStatic("SangServices", "SangDataManager", data);
SetStatic("SangServices", "StartupFlags", Create(GameType("Dev.StartupFlags"), false));
Call(dataType, "Load", data);
SetStatic("SangData.CVocab", "_RANDOM_NAMES_M_ORDER", new List<int>());
SetStatic("SangData.CVocab", "_RANDOM_NAMES_F_ORDER", new List<int>());
Init("PartyData.CParty");
Init("Battle.HMotion");
SetStatic("GameSystem", "SavePath", scratch + Path.DirectorySeparatorChar);
SetStatic("Dev.Logger", "_logExceptionToFile", true);
SetStatic("Dev.Logger", "_logFilename", "native-load.log");
// The game constructors query these presentation caches even for a load with no rendering.
var textures = GameType("Gfx.Cache").GetField("_textures", flags)!;
var cache = (System.Collections.IDictionary)Create(textures.FieldType);
cache.Add("System/NullTexture", null);
textures.SetValue(null, cache);
var dummyMembers = GameType("Window.WindowHelper").GetField("_dummyMembers", flags)!;
dummyMembers.SetValue(null, Create(dummyMembers.FieldType));
SetStatic("SangServices", "Randomizer", Create(GameType("PartyData.Randomizer")));
var saves = GameType("PartyData.SaveDataManager");
Init("PartyData.SaveDataManager");
var partyType = GameType("PartyData.Party");
object Load(int slot, object? party = null)
{
    party ??= Create(partyType);
    SetStatic("SangServices", "Party", party);
    var result = Call(saves, "Load", null, slot, false, party);
    if (Convert.ToInt32(result) != 0)
    {
        var log = Path.Combine(scratch, "native-load.log");
        throw new InvalidOperationException($"Native load failed: {result}\n{(File.Exists(log) ? File.ReadAllText(log) : "")}");
    }
    return party;
}

var party = Load(1);
// Use the same field menu constructor that runs when the field scene is
// rebuilt after loading. Only graphics and localized text are stubbed.
var cWindow = GameType("Window.CWindow");
foreach (var skinFieldName in new[] { "MENU_SKINS", "WIN_SKINS" })
{
    var skinField = cWindow.GetField(skinFieldName, flags)!;
    skinField.SetValue(null, Array.CreateInstance(skinField.FieldType.GetElementType()!, 24));
}
var vocabularyType = GameType("SangData.SangSystemVocabGeneral");
var vocabulary = FormatterServices.GetUninitializedObject(vocabularyType);
foreach (var term in vocabularyType.GetFields(flags).Where(term => !term.IsStatic && term.FieldType == typeof(string)))
    term.SetValue(vocabulary, term.Name);
SetStatic("SangData.CVocab", "G", vocabulary);
cache.Add("Window/Cursor", null);
cache.Add("Window/ScrollIndicator", null);
void ExpectFieldMenu()
{
    var fieldMenuType = GameType("Window.Field.Menu.WindowFieldMenu");
    var fieldMenu = Create(fieldMenuType);
    var menu = Read(fieldMenu, "Menu")!;
    var items = (IList)Read(menu, "Items")!;
    void ExpectRows(string phase)
    {
        if (items.Count != 10 || Number(menu, "LinesCount") != 10 ||
            !ReferenceEquals(items[8], Read(fieldMenu, "HSPartyItem")) ||
            !ReferenceEquals(items[9], Read(fieldMenu, "HSStockSaveItem")) ||
            items.Contains(Read(fieldMenu, "_menuItemDismount")))
            throw new InvalidOperationException($"Field menu {phase} must have Party and Save on separate rows and omit Dismount");
    }
    ExpectRows("on construction");
    Call(fieldMenuType, "RefreshContent", fieldMenu);
    ExpectRows("after refresh");
}
ExpectFieldMenu();
Console.WriteLine("PASS first field menu and refresh after loading the copied save");
var bank = (Array)Read(party, "HSRosterMembers")!;
var active = (int[])Read(party, "HSActiveHeroIds")!;
var members = (Array)Read(party, "Members")!;
var npcType = GameType("Field.Entity.EntityNpc");
var outfitType = GameType("SangEntity.SangEntityNpcOutfit");
object HeroNpc(string key)
{
    var npc = FormatterServices.GetUninitializedObject(npcType);
    Write(npc, "Key", key);
    Write(npc, "HSHallHeroCode", (int)Call(npcType, "HSHallHeroCodeForKey", null, key)!);
    return npc;
}
void ExpectHallVisibility(object npc, int expected)
{
    if ((int)Call(npcType, "HSHallHeroVisibility", npc)! != expected)
        throw new InvalidOperationException($"Unexpected visibility for {Read(npc, "Key")}");
}
var loadedLeader = Number(party, "HSLeaderHeroId");
ExpectHallVisibility(HeroNpc($"HS_Hero_{loadedLeader:00}"), 0);
ExpectHallVisibility(HeroNpc("HS_Ledger"), -1);
string Snapshot(object hero)
{
    var levels = Read(hero, "Levels")!;
    var stats = Read(hero, "Stats")!;
    return string.Join("/", Read(hero, "Name"), Number(Read(hero, "Job")!, "ID"),
        Number(levels, "Level"), Number(levels, "Exp"), Number(levels, "TotalExp"),
        Number(hero, "HPCurrent"), Number(hero, "MPCurrent"), Number(stats, "HP"), Number(stats, "MP"),
        Number(stats, "Str"), Number(stats, "Vit"), Number(stats, "PDef"), Number(stats, "PAtk"));
}
var snapshots = new Dictionary<int, string>();
for (var id = 0; id < bank.Length; id++)
{
    if (bank.GetValue(id) is not { } hero) continue;
    var stats = Read(hero, "Stats")!;
    var levels = Read(hero, "Levels")!;
    if (Number(stats, "HP") <= 0 || Number(stats, "MP") <= 0 || Number(levels, "Level") < 1 ||
        Number(levels, "Exp") < 0 || Number(levels, "TotalExp") < 100 ||
        Convert.ToInt32(Call(levels.GetType(), "GetExpToNextLevel", levels)) < 0 ||
        Number(Read(hero, "Job")!, "ID") != id || Number(hero, "HPCurrent") > Number(stats, "HP") ||
        Number(hero, "MPCurrent") > Number(stats, "MP"))
        throw new InvalidOperationException($"Broken loaded stats for hero {id}: {Snapshot(hero)}");
    snapshots.Add(id, Snapshot(hero));
}
if (snapshots.Count == 0) throw new InvalidOperationException("Fixture has no roster entries");
for (var slot = 0; slot < active.Length; slot++)
    if (active[slot] >= 0 && !ReferenceEquals(members.GetValue(slot), bank.GetValue(active[slot])))
        throw new InvalidOperationException($"Combat slot {slot} is disconnected from the roster");

foreach (var entry in snapshots)
    Console.WriteLine($"Loaded {entry.Key}: {entry.Value}");

// Add a fresh recruit and save them in reserve with partial resources and
// actual earned progression. Then load into the same Party, as in the game.
var reserveId = Enumerable.Range(0, bank.Length).Where(i => bank.GetValue(i) is null).DefaultIfEmpty(-1).First();
if (reserveId < 0 || !(bool)Call(partyType, "HSRegisterHero", party, reserveId)!)
    throw new InvalidOperationException("Test needs an available reserve recruit");
var reserve = bank.GetValue(reserveId)!;
var reserveStats = Read(reserve, "Stats")!;
var reserveLevels = Read(reserve, "Levels")!;
if (Number(reserveLevels, "Level") != 1 || Number(reserve, "HPCurrent") != Number(reserveStats, "HP") ||
    Number(reserve, "MPCurrent") != Number(reserveStats, "MP"))
    throw new InvalidOperationException("A fresh recruit did not start at level 1 with full vitals");

var job = Read(reserve, "Job")!;
var jp = Read(reserve, "JP")!;
Call(jp.GetType(), "CollectJP", jp, job, 37);
var nextLevel = Convert.ToInt32(Call(reserveLevels.GetType(), "GetExpToNextLevel", reserveLevels));
Call(reserveLevels.GetType(), "CollectExp", reserveLevels, nextLevel + 17, reserve);
var equipped = (Array)Read(reserve, "Equipment")!;
var equipmentSlotType = reserve.GetType().GetMethod("CanEquip_IsValid", flags)!.GetParameters()[0].ParameterType;
var gear = (from item in ((Array)Read(data, "Equipment")!).Cast<object>()
            where item != null
            from slot in Enum.GetValues(equipmentSlotType).Cast<object>()
            where (bool)Call(reserve.GetType(), "CanEquip_IsValid", reserve, slot, item)!
            select new { Item = item, Slot = Convert.ToInt32(slot) }).First();
equipped.SetValue(gear.Item, gear.Slot);
Call(reserve.GetType(), "RecalcStats", reserve);
Write(reserve, "HPCurrent", 5);
Write(reserve, "MPCurrent", 3);
var savedReserve = Snapshot(reserve);
var savedActive = active.ToArray();
if (!(bool)Call(saves, "Save", null, 2, party)!)
    throw new InvalidOperationException("Native save failed");
Load(2, party);
var loadedBank = (Array)Read(party, "HSRosterMembers")!;
if (ReferenceEquals(loadedBank, bank) || !savedActive.SequenceEqual((int[])Read(party, "HSActiveHeroIds")!))
    throw new InvalidOperationException("Reload reused the old roster or changed active slots");
foreach (var entry in snapshots)
    if (Snapshot(loadedBank.GetValue(entry.Key)!) != entry.Value)
        throw new InvalidOperationException($"Reload changed stats for hero {entry.Key}");
var loadedReserve = loadedBank.GetValue(reserveId)!;
var loadedJp = Read(loadedReserve, "JP")!;
if (Snapshot(loadedReserve) != savedReserve ||
    Number(((Array)Read(loadedReserve, "Equipment")!).GetValue(gear.Slot)!, "ID") != Number(gear.Item, "ID") ||
    Convert.ToInt32(Call(loadedJp.GetType(), "GetCurrentJP", loadedJp, Read(loadedReserve, "Job"))) != 37)
    throw new InvalidOperationException("Reserve hero lost saved stats, XP, JP, HP, or MP");
if (!(bool)Call(partyType, "HSSwapHero", party, reserveId, 0)! ||
    Snapshot(((Array)Read(party, "Members")!).GetValue(0)!) != savedReserve)
    throw new InvalidOperationException("Switching in the reserve changed its stats");
Console.WriteLine("PASS native save and reload of active and reserve stats, equipment, XP, JP and current vitals");

Call(partyType, "HSBeginGhostStart", party);
if (!(bool)Call(partyType, "HSChooseHero", party, 7)!)
    throw new InvalidOperationException("Could not choose a fresh origin hero");
var starter = ((Array)Read(party, "HSRosterMembers")!).GetValue(7)!;
if (Number(Read(starter, "Levels")!, "Level") != 1 ||
    Number(starter, "HPCurrent") != Number(Read(starter, "Stats")!, "HP"))
    throw new InvalidOperationException("The new origin hero did not start at level 1 with full HP");
Console.WriteLine("PASS fresh origin and reserve initialization");

// Reproduce Ilyra in the Hall. A hidden NPC must stop before reaching
// graphics, even while an in-progress conversation keeps it registered.
var worldType = GameType("Voxel.VoxelWorld");
var world = FormatterServices.GetUninitializedObject(worldType);
var ilyraNpc = Create(npcType, world);
Write(ilyraNpc, "Key", "HS_Hero_13");
Write(ilyraNpc, "HSHallHeroCode", 14);
if (!(bool)Call(partyType, "HSPreviewHero", party, 13)!)
    throw new InvalidOperationException("Could not choose Ilyra");
Call(npcType, "RenderAsActor", ilyraNpc, null, null);
Call(npcType, "RenderShadow", ilyraNpc, null, null);
var entityManagerType = GameType("Field.Entity.EntityManager");
var manager = Create(entityManagerType);
var physicsType = GameType("Field.PhysicsEngine");
var physics = FormatterServices.GetUninitializedObject(physicsType);
var physicsNpcs = (IList)Create(physicsType.GetField("_npcs", flags)!.FieldType);
Call(entityManagerType, "Initialize", manager, world, physics);
var ilyraPhysics = Read(ilyraNpc, "Entity")!;
physicsNpcs.Add(ilyraPhysics);
Write(physics, "_npcs", physicsNpcs);
var npcs = (IList)Read(manager, "Npcs")!;
var unrelatedNpc = HeroNpc("HS_Ledger");
npcs.Add(unrelatedNpc);
npcs.Add(ilyraNpc);
var fieldType = GameType("Field.VoxelField");
RuntimeHelpers.PrepareMethod(fieldType.GetMethod("Update", flags)!.MethodHandle);
var field = FormatterServices.GetUninitializedObject(fieldType);
var actionsType = GameType("Field.EntityAction.EntityActionProcessor");
var actions = FormatterServices.GetUninitializedObject(actionsType);
var queue = Create(actionsType.GetField("_queuedActions", flags)!.FieldType);
Call(queue.GetType(), "Enqueue", queue, new object?[] { null });
Write(actions, "_queuedActions", queue);
Write(field, "_entityActionProcessor", actions);
Write(field, "_entityManager", manager);
Call(fieldType, "HSReconcileHallHeroes", field);
if (!npcs.Contains(ilyraNpc) || !physicsNpcs.Contains(ilyraPhysics))
    throw new InvalidOperationException("Ilyra's live actor was removed during her ongoing dialogue");
Call(queue.GetType(), "Clear", queue);
Call(fieldType, "HSReconcileHallHeroes", field);
if (npcs.Contains(ilyraNpc) || physicsNpcs.Contains(ilyraPhysics) || !npcs.Contains(unrelatedNpc))
    throw new InvalidOperationException("The dialogue ended without removing the duplicate from the field and physics");
Console.WriteLine("PASS native Ilyra sprite and shadow suppression, dialogue boundary and field despawn");
if (!(bool)Call(partyType, "HSPreviewHero", party, 7)!)
    throw new InvalidOperationException("Could not switch back to Kael");
ExpectHallVisibility(ilyraNpc, 1);
// Feed the real mod NPC records into the game's local chunk spawn pass.
Init("Field.CField", "InitializePhysics");
Directory.SetCurrentDirectory(game);
Init("Voxel.CBiome", "InitializeBiomeTypes");
SetStatic("GameSystem", "Random", new Random(24));
var json = GameType("Utility.JsonIO").GetMethod("LoadJsonFile", flags)!.MakeGenericMethod(GameType("SangData.SangMod"));
var mod = json.Invoke(null, new object[] { Path.Combine(game, "Content", "Mods", "The Hollow Star v0.10") })!;
var entityData = ((Array)Read(mod, "Entities")!).Cast<object>().Where(entity =>
    Read(entity, "NpcData") is object npc && (string?)Read(npc, "Key") is "HS_Hero_13" or "HS_Hero_07");
var chunkType = GameType("Voxel.VoxelChunk");
var emptyChunk = FormatterServices.GetUninitializedObject(chunkType);
var localChunk = FormatterServices.GetUninitializedObject(chunkType);
var chunks = Array.CreateInstance(chunkType, 8, 16, 8);
for (var x = 0; x < 8; x++)
    for (var y = 0; y < 16; y++)
        for (var z = 0; z < 8; z++)
            chunks.SetValue(emptyChunk, x, y, z);
var records = (IList)Create(chunkType.GetField("_entityData", flags)!.FieldType);
foreach (var record in entityData) records.Add(record);
if (records.Count != 2) throw new InvalidOperationException("Missing the real Ilyra or Kael NPC record");
Write(localChunk, "_entityData", records);
Write(localChunk, "IsInitialized", true);
chunks.SetValue(localChunk, 0, 0, 0);
Write(world, "_chunks", chunks);
Write(field, "_world", world);
Call(fieldType, "HSReconcileHallHeroes", field);
var returnedNpc = npcs.Cast<object>().Single(npc => (string?)Read(npc, "Key") == "HS_Hero_13");
if (!(bool)Call(npcType, "HasValidOutfit", returnedNpc)! ||
    !physicsNpcs.Contains(Read(returnedNpc, "Entity")) ||
    npcs.Cast<object>().Any(npc => (string?)Read(npc, "Key") == "HS_Hero_07"))
    throw new InvalidOperationException("Native spawn did not restore Ilyra and suppress the selected Kael");
Console.WriteLine("PASS native local spawn restores the previous hero from mod data");

// Preview a second hero. The first hero can return even when an older outfit
// condition would still hide them.
var previousNpc = HeroNpc("HS_Hero_07");
var nextNpc = HeroNpc("HS_Hero_01");
var sharedNpc = HeroNpc("HS_SharedRecruit_01");
ExpectHallVisibility(previousNpc, 0);
ExpectHallVisibility(nextNpc, 1);
ExpectHallVisibility(sharedNpc, 1);
if (!(bool)Call(partyType, "HSPreviewHero", party, 1)!)
    throw new InvalidOperationException("Could not preview the next hero");
ExpectHallVisibility(previousNpc, 1);
ExpectHallVisibility(nextNpc, 0);
ExpectHallVisibility(sharedNpc, 0);
var outfits = Array.CreateInstance(outfitType, 1);
outfits.SetValue(FormatterServices.GetUninitializedObject(outfitType), 0);
Write(nextNpc, "_dataOutfits", outfits);
Write(nextNpc, "_hasValidOutfit", true);
Call(npcType, "RefreshCurrentOutfit", nextNpc);
if ((bool)Read(nextNpc, "_hasValidOutfit")!)
    throw new InvalidOperationException("The controlled hero NPC still has a visible outfit");
if (!(bool)Call(npcType, "HSEvaluateHallOutfit", previousNpc, new object?[] { null })!)
    throw new InvalidOperationException("The previous hero did not pass the outfit condition");
Console.WriteLine("PASS Hall visibility on reload, origin preview switch and shared recruit duplicate");

// Reproduce the one-member screenshot by removing the other members
// before writing a new save.
const int tovanId = 5;
var originalParty = Load(1);
var originalSlots = (int[])Read(originalParty, "HSActiveHeroIds")!;
if (originalSlots.Contains(tovanId))
{
    var tovanSlot = Array.IndexOf(originalSlots, tovanId);
    for (var slot = 0; slot < originalSlots.Length; slot++)
        if (slot != tovanSlot && originalSlots[slot] >= 0 &&
            !(bool)Call(partyType, "HSRemoveHero", originalParty, slot)!)
            throw new InvalidOperationException($"Could not empty slot {slot}");
    if (!(bool)Call(saves, "Save", null, 3, originalParty)!)
        throw new InvalidOperationException("Could not save the one-member Tovan party");
    Load(3, originalParty);
    var soloSlots = (int[])Read(originalParty, "HSActiveHeroIds")!;
    var present = ((Array)Read(originalParty, "Members")!).Cast<object>()
        .Where(member => (bool)Read(member, "IsPresent")!).ToArray();
    if (soloSlots.Count(id => id >= 0) != 1 || soloSlots[tovanSlot] != tovanId ||
        present.Length != 1 || (string?)Read(present[0], "Name") != "Tovan")
        throw new InvalidOperationException("The solo Tovan save reloaded with other combatants");
    ExpectFieldMenu();
    Console.WriteLine("PASS solo Tovan save reload with Brann and Seren in reserve");
}

// The native card measures the saved hero's name even without drawing. Give
// it a font with one fallback glyph and no graphics device.
var fonts = GameType("Gfx.Fonts");
var bitmapFontField = fonts.GetField("_font", flags)!;
var fontType = bitmapFontField.FieldType.GetElementType()!;
var fontCtor = fontType.GetConstructors(flags & ~BindingFlags.Static).Single();
var fontParams = fontCtor.GetParameters();
IList GlyphList(int parameterIndex)
{
    var listType = fontParams[parameterIndex].ParameterType;
    var list = (IList)Create(listType);
    list.Add(Activator.CreateInstance(listType.GetGenericArguments()[0]));
    return list;
}
var font = fontCtor.Invoke(new object?[]
    { null, GlyphList(1), GlyphList(2), new List<char> { '?' }, 16, 0f, GlyphList(6), '?' });
var bitmapFonts = Array.CreateInstance(fontType, 8);
for (var index = 0; index < bitmapFonts.Length; index++)
    bitmapFonts.SetValue(font, index);
bitmapFontField.SetValue(null, bitmapFonts);
foreach (var fieldName in new[] { "_ttfFont", "_scale" })
{
    var fontField = fonts.GetField(fieldName, flags)!;
    fontField.SetValue(null, Array.CreateInstance(fontField.FieldType.GetElementType()!, bitmapFonts.Length));
}

var cardParty = Load(1);
var cardSlots = (int[])Read(cardParty, "HSActiveHeroIds")!;
var cardBank = (Array)Read(cardParty, "HSRosterMembers")!;
var selectorType = GameType("Window.Field.Menu.WindowMemberSelect");
var anchorType = GameType("Window.Anchor");
foreach (var anchor in new[] { "FieldTop", "BotMiddle", "FieldHighMiddle", "FieldMenuRight", "OTopLeft" })
    SetStatic("Window.CAnchor", anchor, FormatterServices.GetUninitializedObject(anchorType));
var selector = Create(selectorType);
var selectorMenu = Read(selector, "Menu")!;
var stockRows = Read(selectorMenu, "Items")!;
Write(selector, "_windowMenuBackground", Create(GameType("Window.Field.Shared.WindowMenuBackground")));
Write(selector, "_windowPartySummary", FormatterServices.GetUninitializedObject(GameType("Window.Field.Menu.WindowPartySummary")));
Call(selectorType, "HSPartySetup", selector);
IList PartyRows() => (IList)Read(selectorMenu, "Items")!;
void ConfirmPartyRow(int rowIndex)
{
    Call(selectorMenu.GetType(), "set_SelectedIndex", selectorMenu, rowIndex);
    var input = FormatterServices.GetUninitializedObject(GameType("Input.InputState"));
    var keys = new bool[16];
    keys[4] = true;
    Write(input, "Input", keys);
    Call(selectorType, "UpdateInput", selector, input);
}
void ExpectHeroCard(object row, object hero)
{
    if (row.GetType() != GameType("Window.Field.Shared.MenuItemMemberSelect") ||
        !ReferenceEquals(Read(row, "_member"), hero))
        throw new InvalidOperationException($"Party card is not bound to {Read(hero, "Name")}");
    var info = Read(row, "_battlerInfo")!;
    if (Number(info, "HPDisplay") != Number(hero, "HPCurrent") ||
        Number(info, "MPDisplay") != Number(hero, "MPCurrent"))
        throw new InvalidOperationException($"Party card displays stale vitals for {Read(hero, "Name")}");
}
if (PartyRows().Count != 4 || Number(selectorMenu, "LinesCount") != 4)
    throw new InvalidOperationException("Party does not use the native four-card layout");
for (var slot = 0; slot < cardSlots.Length; slot++)
    if (cardSlots[slot] >= 0)
        ExpectHeroCard(PartyRows()[slot]!, cardBank.GetValue(cardSlots[slot])!);

var availableSlot = Array.IndexOf(cardSlots, -1);
if (availableSlot < 0)
    throw new InvalidOperationException("Test save needs an empty combat slot");
for (var heroId = 0; heroId < cardBank.Length; heroId++)
    if (!(bool)Call(partyType, "HSRegisterHero", cardParty, heroId)!)
        throw new InvalidOperationException($"Could not register hero {heroId} in the scratch roster");
var reserveIds = Enumerable.Range(0, cardBank.Length).Except(cardSlots).ToArray();
ConfirmPartyRow(availableSlot);
if (PartyRows().Count != reserveIds.Length)
    throw new InvalidOperationException("The reserve page does not contain each eligible hero exactly once");
for (var row = 0; row < reserveIds.Length; row++)
    ExpectHeroCard(PartyRows()[row]!, cardBank.GetValue(reserveIds[row])!);
var lastReserve = reserveIds.Last();
Call(selectorMenu.GetType(), "set_SelectedIndex", selectorMenu, reserveIds.Length - 1);
if (Number(selectorMenu, "_scrollPos") <= 0)
    throw new InvalidOperationException("The native menu did not scroll to the last reserve card");
ConfirmPartyRow(reserveIds.Length - 1);
if (cardSlots[availableSlot] != lastReserve)
    throw new InvalidOperationException("Confirming the last reserve card added the wrong hero");
ExpectHeroCard(PartyRows()[availableSlot]!, cardBank.GetValue(lastReserve)!);
Call(selectorType, "Close", selector);
if (!ReferenceEquals(stockRows, PartyRows()) || (bool)Read(selector, "HSPartyMode")!)
    throw new InvalidOperationException("Closing Party did not restore the stock member selector");
if (!(bool)Call(saves, "Save", null, 4, cardParty)! ||
    ((int[])Read(Load(4, cardParty), "HSActiveHeroIds")!)[availableSlot] != lastReserve)
    throw new InvalidOperationException("The hero added through the card did not survive reload");
Console.WriteLine("PASS native character cards, live stats, full reserve scrolling, and save after selecting a card");

var recruitingParty = Load(1);
var recruitSlots = (int[])Read(recruitingParty, "HSActiveHeroIds")!;
var recruitBank = (Array)Read(recruitingParty, "HSRosterMembers")!;
var recruitFlags = Read(recruitingParty, "EntityVariables")!;
SetStatic("SangServices", "FieldState", FormatterServices.GetUninitializedObject(GameType("Field.FieldState")));
void Recruit(int heroId) => Call(recruitFlags.GetType(), "SetGlobalFlag", recruitFlags, $"HS_Recruited_{heroId:00}", true);
var newRecruits = Enumerable.Range(0, recruitBank.Length).Where(id => recruitBank.GetValue(id) is null).Take(3).ToArray();
var firstGap = Array.IndexOf(recruitSlots, -1);
if (firstGap <= 0 || !(bool)Call(partyType, "HSRemoveHero", recruitingParty, 0)!)
    throw new InvalidOperationException("Recruitment fixture needs two active heroes and a later empty slot");
Recruit(newRecruits[0]);
if (recruitSlots[0] != newRecruits[0] || recruitSlots[firstGap] != -1 ||
    !ReferenceEquals(((Array)Read(recruitingParty, "Members")!).GetValue(0), recruitBank.GetValue(newRecruits[0])))
    throw new InvalidOperationException("The first new recruit did not occupy the earliest gap");
Recruit(newRecruits[1]);
if (recruitSlots[firstGap] != newRecruits[1])
    throw new InvalidOperationException("The next recruit did not fill the remaining slot");
var fullParty = recruitSlots.ToArray();
Recruit(newRecruits[2]);
if (!recruitSlots.SequenceEqual(fullParty) || recruitBank.GetValue(newRecruits[2]) is null)
    throw new InvalidOperationException("Recruiting with a full party displaced an active hero");
if (!(bool)Call(partyType, "HSRemoveHero", recruitingParty, 0)!)
    throw new InvalidOperationException("Could not make an intentional vacancy");
Recruit(newRecruits[0]);
if (recruitSlots[0] != -1)
    throw new InvalidOperationException("Repeating a recruit flag refilled an intentional vacancy");
if (!(bool)Call(saves, "Save", null, 5, recruitingParty)! ||
    !((int[])Read(Load(5, recruitingParty), "HSActiveHeroIds")!).SequenceEqual(recruitSlots))
    throw new InvalidOperationException("Recruitment and the intentional vacancy did not survive reload");
Console.WriteLine("PASS native recruitment fills the first vacancy and preserves a full party, repeat flags, and saved vacancies");
