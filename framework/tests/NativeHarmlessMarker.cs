using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

try
{
if (args.Length < 2 || args.Length > 3)
    throw new ArgumentException("Usage: NativeHarmlessMarker <game exe> <marker JSON path> [read-only game data directory]");

// Console-only native data fixture. No entrypoint, graphics device, file save or import.
var executable = Path.GetFullPath(args[0]);
using (var hash = System.Security.Cryptography.SHA256.Create())
    if (BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(executable))).Replace("-", "").ToLowerInvariant()
        != "718e43e25668c373247c56e32f2028b8a5cef3d80deb0517d628881d9f09158e")
        throw new Exception("Only the unmodified Steam executable is accepted");
var modPath = Path.GetFullPath(args[1]);
var gameDirectory = args.Length == 3 ? Path.GetFullPath(args[2]) : Path.GetDirectoryName(executable);
Directory.SetCurrentDirectory(gameDirectory);
AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
{
    var candidate = Path.Combine(gameDirectory, new AssemblyName(request.Name).Name + ".dll");
    return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
};

var game = Assembly.LoadFrom(executable);
const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
Type TypeOf(string name) => game.GetType("Sang." + name, true);
FieldInfo Field(Type owner, string name) {
    for(var type=owner;type!=null;type=type.BaseType) {
        var field=type.GetField(name,members);
        if(field!=null) return field;
    }
    throw new MissingFieldException(owner.FullName,name);
}
object Read(object owner, string name) => Field(owner.GetType(), name).GetValue(owner);
void Write(object owner, string name, object value) => Field(owner.GetType(), name).SetValue(owner, value);
void Static(string owner, string name, object value) => Field(TypeOf(owner), name).SetValue(null, value);
object Create(Type type, params object[] values) =>
    type.GetConstructor(members & ~BindingFlags.Static, null, values.Select(value => value.GetType()).ToArray(), null)
        .Invoke(values);
object Call(Type owner, object target, string name, params object[] values) =>
    owner.GetMethods(members).Single(method => method.Name == name && method.GetParameters().Length == values.Length)
        .Invoke(target, values);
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
var loadDatabase = TypeOf("Utility.JsonIO").GetMethods(members)
    .Single(method => method.IsGenericMethodDefinition && method.Name == "LoadJsonFile" && method.GetParameters().Length == 1);
var stockBiomes = (Array)loadDatabase.MakeGenericMethod(TypeOf("Voxel.BiomeType").MakeArrayType())
    .Invoke(null, new object[] { Path.Combine(databaseDirectory, "biome") });
var biomeType = TypeOf("Voxel.CBiome");
var runtimeBiomes = (Array)Field(biomeType, "BIOMES").GetValue(null);
Array.Copy(stockBiomes, runtimeBiomes, stockBiomes.Length);

var serializers = Assembly.LoadFrom(Path.Combine(gameDirectory, "Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
var deserialize = serializers.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) });
var serialize = serializers.GetMethod("SerializeObject", new[] { typeof(object) });
var sourceJson = File.ReadAllText(modPath);
var authored = deserialize.Invoke(null, new object[] { sourceJson, TypeOf("SangData.SangMod") });
var modId = (string)Read(authored, "ID");
Check(modId == "779423f9-8781-480d-9d0a-5faf6812d047", "Wrong marker identity");
Check(modId != "c9ae41e4-b58e-4979-a186-5e6bf667e4ac", "Marker must not be campaign");
// Inspect actual deserialized native fields, not an invented JSON schema.
foreach (var field in authored.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance)) {
    var value = field.GetValue(authored);
    if (field.FieldType.IsArray)
        Check(value is Array && ((Array)value).Length == 0, "Notice contains records: " + field.Name);
    if (field.Name == "System" || field.Name == "Fonts")
        Check(value == null, "Notice contains authored data: " + field.Name);
    if (field.FieldType == typeof(bool)) Check(!(bool)value, "Notice sets native flag: " + field.Name);
}

var mapsType = typeof(List<>).MakeGenericType(TypeOf("PartyData.ModIDMap"));
var maps = Create(mapsType);
var hMods = TypeOf("PartyData.HMods");
Call(hMods, null, "RefreshOrigIDCache", manager, runtimeBiomes);
Call(TypeOf("SangData.ModManager"),null,"Initialize");
Static("SangData.ModManager","_modDirs",new List<string>{Path.GetDirectoryName(modPath)});
Static("GameSystem", "SavePath", Path.GetDirectoryName(modPath) + Path.DirectorySeparatorChar);
Static("Utility.SteamManager", "_isInitialized", false);
var nativeHeaders = (System.Collections.IList)Call(TypeOf("SangData.ModManager"), null, "LoadAllHeaders");
Check(nativeHeaders.Count == 1, "Native loader must discover exactly one marker");
var header = nativeHeaders[0];
Check((string)Read(header, "ID") == modId, "Native loader discovered wrong ID");
Check((string)Read(header, "Title") == "The Hollow Star (requires Extended Framework)", "Native title mismatch");
Check((string)Read(header, "Author") == "RetchERezzed", "Native author mismatch");
Console.WriteLine("PASS native header visible: " + Read(header, "Title"));
// Exercise the real Workshop folder ingestion without initializing Steam APIs.
Static("SangData.ModManager", "_modDirs", new List<string>());
Static("Utility.SteamManager", "_workshopFiles", new List<string>());
Static("Utility.SteamManager", "_isInitialized", true);
Call(TypeOf("Utility.SteamManager"), null, "LoadWorkshopItemFromFile", Path.GetDirectoryName(modPath));
var workshopHeaders = (System.Collections.IList)Call(TypeOf("SangData.ModManager"), null, "LoadAllHeaders");
Check(workshopHeaders.Count == 1 && (string)Read(workshopHeaders[0], "ID") == modId,
    "Workshop loader must expose only the same harmless notice");
Console.WriteLine("PASS native Workshop folder ingestion exposes the same notice");

// Native data/loading execution with measurement-only font fixtures. No window or graphics device is opened.
var textures = Field(TypeOf("Gfx.Cache"), "_textures");
var cache = (System.Collections.IDictionary)Create(textures.FieldType);
cache.Add("System/NullTexture", null);
textures.SetValue(null, cache);
var dummy = Field(TypeOf("Window.WindowHelper"), "_dummyMembers");
dummy.SetValue(null, Create(dummy.FieldType));
foreach(var field in TypeOf("Window.WindowHelper").GetFields(members).Where(f => f.IsStatic)) {
    if(field.FieldType == TypeOf("Common.MutableString")) field.SetValue(null, Create(field.FieldType, 256));
    if(field.FieldType == TypeOf("Common.MultilineString")) field.SetValue(null, Create(field.FieldType, 256, 10, 42, 12));
}
Static("SangServices", "Randomizer", Create(TypeOf("PartyData.Randomizer")));
Call(TypeOf("PartyData.Randomizer"), null, "Initialize");
Static("SangData.CVocab", "_RANDOM_NAMES_M_ORDER", new List<int>());
Static("SangData.CVocab", "_RANDOM_NAMES_F_ORDER", new List<int>());
Call(TypeOf("PartyData.CParty"), null, "Initialize");
Call(TypeOf("Battle.HMotion"), null, "Initialize");
Call(TypeOf("Common.StringInterpreter"), null, "Initialize");
Call(TypeOf("Common.ListHelper"), null, "Initialize");
Static("SangServices", "UserData", FormatterServices.GetUninitializedObject(TypeOf("PartyData.UserData")));
Call(TypeOf("Input.InputDeviceKeyboard"), null, "Initialize");
Call(TypeOf("Input.InputDeviceXInput"), null, "Initialize");
foreach(var name in new[] {"Map.CMap", "PartyData.CQuest", "Audio.CAudio"})
    Call(TypeOf(name), null, "Initialize");
Static("Field.CField", "PHYS", Array.CreateInstance(TypeOf("Field.PhysicsPreset"), 35));
Static("SangServices", "FieldState", Create(TypeOf("Field.FieldState")));
var sceneManager = FormatterServices.GetUninitializedObject(TypeOf("Scene.SceneManager"));
Write(sceneManager, "_sceneList", Create(Field(sceneManager.GetType(), "_sceneList").FieldType));
Static("SangServices", "SceneManager", sceneManager);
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

var partyType = TypeOf("PartyData.Party");
Call(TypeOf("SangData.CVocab"), null, "Initialize");
Static("SangServices", "Bulletin", Create(TypeOf("Field.Bulletin")));
Static("Audio.AudioManager","_effectManager",Create(TypeOf("Audio.Disabled.DisabledEffectManager")));

var party = Create(partyType);
Static("SangServices", "Party", party);
Call(partyType, party, "Setup");
string Json(object value) => (string)serialize.Invoke(null, new object[] { value });
object ListOf(string type) => Create(typeof(List<>).MakeGenericType(TypeOf(type)));
var emptyHeaders = ListOf("SangData.SangModHeader");
var selectedHeaders = ListOf("SangData.SangModHeader");
Call(selectedHeaders.GetType(), selectedHeaders, "Add", header);
var mode = Enum.ToObject(TypeOf("PartyData.Enums.PatchMode"), 0);
// Force the same stock sanitation pass on both sides of the comparison.
Call(managerType, manager, "DoApplyPatches", mode, null, emptyHeaders, maps, true, false, false);
var stock = managerType.GetFields(BindingFlags.Public | BindingFlags.Instance)
    .Where(f => !f.IsStatic).ToDictionary(f => f.Name, f => Json(f.GetValue(manager)));
var stockBiomesJson = Json(runtimeBiomes);
var privateState = new[] { "_moddedEntities", "_localizedEntities", "_localizedHomePoints",
    "_hasModdedAnimations", "_hasModdedBiomes", "_activeHasCustomVocabWindows" }
    .ToDictionary(name => name, name => Json(Read(manager, name)));
var partyState = partyType.GetFields(BindingFlags.Public | BindingFlags.Instance)
    .Where(f => !f.IsStatic && f.Name != "Mods")
    .ToDictionary(f => f.Name, f => Json(f.GetValue(party)));
Call(managerType, manager, "ApplyPatches", mode, null, selectedHeaders, maps);
foreach (var field in managerType.GetFields(BindingFlags.Public | BindingFlags.Instance))
    Check(stock[field.Name] == Json(field.GetValue(manager)), "Database/system changed: " + field.Name);
foreach (var pair in privateState)
    Check(pair.Value == Json(Read(manager, pair.Key)), "Native override state changed: " + pair.Key);
Check(stockBiomesJson == Json(runtimeBiomes), "Native biomes changed");
foreach (var field in partyType.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.Name != "Mods")) {
    var left = partyState[field.Name]; var right = Json(field.GetValue(party));
    var position = Enumerable.Range(0, Math.Min(left.Length, right.Length)).FirstOrDefault(i => left[i] != right[i]);
    Check(left == right, "Party/gameplay state changed: " + field.Name + " at " + position +
        " BEFORE=" + left.Substring(Math.Max(0, position-60), Math.Min(left.Length-Math.Max(0, position-60), 180)) +
        " AFTER=" + right.Substring(Math.Max(0, position-60), Math.Min(right.Length-Math.Max(0, position-60), 180)));
}
Check(((System.Collections.IList)Read(manager, "_activeMods")).Count == 1, "Apply did not retain selected header");
Check(((System.Collections.ICollection)Read(manager, "_moddedEntities")).Count == 0, "Entity overrides present");
Check(!(bool)Read(authored, "HasCustomContent"), "Custom content enabled");
Check(!Directory.Exists(Path.Combine(Path.GetDirectoryName(modPath), Path.GetFileNameWithoutExtension(modPath))),
    "Notice must not carry a native content override folder");
Console.WriteLine("PASS selected marker leaves stock gameplay unchanged: " + stock.Count +
    " database/system fields, biomes, entities, native override flags and " + partyState.Count + " party fields");
// Mirror native explicit-selection metadata without writing a save.
var partyMods = Read(party, "Mods");
Call(partyMods.GetType(), partyMods, "AddMod", header);
foreach (var map in (System.Collections.IList)maps)
    Call(partyMods.GetType(), partyMods, "AddIDMap", map);
var metadataJson = Json(partyMods);
Check(metadataJson.Contains(modId), "Native selected metadata did not retain notice");
Check(!metadataJson.Contains("c9ae41e4-b58e-4979-a186-5e6bf667e4ac"), "Native marker metadata impersonates campaign");
Console.WriteLine("PASS marker metadata cannot satisfy Hollow Star campaign identity");
Console.WriteLine("NOTE explicit vanilla selection may record notice identity and native modded status in save metadata; no save written");
Call(managerType, manager, "ApplyPatches", mode, null, emptyHeaders, ListOf("PartyData.ModIDMap"));
foreach (var field in managerType.GetFields(BindingFlags.Public | BindingFlags.Instance))
    Check(stock[field.Name] == Json(field.GetValue(manager)), "Deselect changed stock data: " + field.Name);
Console.WriteLine("PASS native deselection returns identical stock database/system fields");

}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
return 0;
