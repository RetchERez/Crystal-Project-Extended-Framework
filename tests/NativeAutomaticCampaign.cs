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
Directory.SetCurrentDirectory(gameDirectory);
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
for (var attempt = 0; attempt < 2; attempt++)
{
var party = Create(partyType);
Static("SangServices", "Party", party);
Call(partyType, party, "Setup");
var headers = Create(typeof(List<>).MakeGenericType(TypeOf("SangData.SangModHeader")));
Call(headers.GetType(), headers, "Add", header);
Static("SangData.ModManager", "_modHeaders", headers);
Static("SangData.ModManager", "_modEditorVersions", new Dictionary<string,int> {{modId,35}});
var windowType = TypeOf("Window.Title.WindowModSelect");
var window = FormatterServices.GetUninitializedObject(windowType);
var selected = Call(windowType, null, "HSSelectAutomaticCampaign", headers);
Write(window, "_selectedMods", selected);
Write(window, "HSAutomaticCampaign", true);
var begin = new System.Threading.ManualResetEventSlim(false);
var end = new System.Threading.ManualResetEventSlim(false);
Write(window, "_signalMainThreadStart", begin);
Write(window, "_signalMainThreadComplete", end);
Exception failure = null;
var worker = new System.Threading.Thread(() => {
    try { Call(windowType, window, "AsyncApplyMods"); }
    catch(Exception e) { failure = e; }
});
worker.IsBackground = true;
worker.Start();
var deadline = DateTime.UtcNow.AddSeconds(50);
while(worker.IsAlive && DateTime.UtcNow < deadline) {
    if(begin.Wait(25)) {
        begin.Reset();
        Call(managerType, manager, "ApplyLocaleFinalizeStep1_Sync");
        end.Set();
    }
}
if(worker.IsAlive) throw new Exception("Native campaign loading deadlocked.");
if(failure != null) throw failure;
Check(Number(window, "_asyncApplyModsErrCode") == 0, "Native automatic mod application failed");
Check((bool)Call(partyType, party, "HSIsEnabled"), "Campaign was not automatically enabled");
Check((bool)Call(partyType, null, "HSUsesTitleHeroSetup"), "New Game did not select modern hero creation");
Check((string)Read(Records(Read(manager,"System"),"TeleportPoints").GetValue(0),"Name") == "Lantern Court", "Wrong campaign starting area");
Check(((System.Collections.ICollection)Call(Read(party,"Mods").GetType(), Read(party,"Mods"), "GetModsList")).Count == 1, "Campaign duplicated");
Console.WriteLine("PASS native cold database to automatic full campaign application, locale synchronization, hero creation mode and Lantern Court start");

}
