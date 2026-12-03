using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

if (args.Length < 2 || args.Length > 3)
    throw new ArgumentException("Usage: NativeCampaignToggle <game exe> <mod JSON path> [read-only game data directory]");

var executable = Path.GetFullPath(args[0]);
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
var serialize = serializers.GetMethod("SerializeObject", new[] { typeof(object) });
var sourceJson = File.ReadAllText(modPath);
var authored = deserialize.Invoke(null, new object[] { sourceJson, TypeOf("SangData.SangMod") });
bool releaseV10 = (string)Read(authored, "Version") == "1.0";
var modId = (string)Read(authored, "ID");
var header = deserialize.Invoke(null, new object[] { sourceJson, TypeOf("SangData.SangModHeader") });

var mapsType = typeof(List<>).MakeGenericType(TypeOf("PartyData.ModIDMap"));
var maps = Create(mapsType);
var hMods = TypeOf("PartyData.HMods");
Call(hMods, null, "RefreshOrigIDCache", manager, runtimeBiomes);
Call(TypeOf("SangData.ModManager"),null,"Initialize");
Static("SangData.ModManager","_modDirs",new List<string>{Path.GetDirectoryName(modPath)});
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
Static("Audio.AudioManager","_effectManager",Create(TypeOf("Audio.Disabled.DisabledEffectManager")));

var party = Create(partyType);
Static("SangServices", "Party", party);
Call(partyType, party, "Setup");
var headers = Create(typeof(List<>).MakeGenericType(TypeOf("SangData.SangModHeader")));
Call(headers.GetType(), headers, "Add", header);
Static("SangData.ModManager", "_modHeaders", headers);
Static("SangData.ModManager", "_modEditorVersions", new Dictionary<string,int> {{modId,35}});
var windowType = TypeOf("Window.Title.WindowModSelect");
var partyWindowType = TypeOf("Window.Title.WindowPartySetup");
var complete = partyWindowType.GetMethod("OnPopupProgressComplete", members);
// Resolve call tokens in this small callback. An unconditional automatic
// callee is the regression: this callback also serves the user's Mods key.
var code = complete.GetMethodBody().GetILAsByteArray();
var opcodes = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public|BindingFlags.Static)
    .Where(field=>field.FieldType==typeof(System.Reflection.Emit.OpCode))
    .Select(field=>(System.Reflection.Emit.OpCode)field.GetValue(null))
    .ToDictionary(op=>(ushort)op.Value,op=>op);
var calls = new List<MethodBase>();
for(var offset=0;offset<code.Length;) {
    ushort key=code[offset++];
    if(key==0xfe) key=(ushort)(0xfe00|code[offset++]);
    var opcode=opcodes[key];
    if(opcode.OperandType==System.Reflection.Emit.OperandType.InlineMethod)
        calls.Add(game.ManifestModule.ResolveMethod(BitConverter.ToInt32(code,offset)));
    switch(opcode.OperandType) {
        case System.Reflection.Emit.OperandType.InlineNone: break;
        case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
        case System.Reflection.Emit.OperandType.ShortInlineI:
        case System.Reflection.Emit.OperandType.ShortInlineVar: offset+=1; break;
        case System.Reflection.Emit.OperandType.InlineVar: offset+=2; break;
        case System.Reflection.Emit.OperandType.InlineI8:
        case System.Reflection.Emit.OperandType.InlineR: offset+=8; break;
        case System.Reflection.Emit.OperandType.InlineSwitch:
            offset+=4+4*BitConverter.ToInt32(code,offset); break;
        default: offset+=4; break;
    }
}
Check(!calls.Any(m => m.Name == "HSSetupAutomaticCampaign"),
    "Manual Mods header completion unconditionally reapplies Hollow Star instead of opening checkboxes");
Console.WriteLine("PASS manual Mods header callback does not force automatic campaign application");

var glyphRectField = Field(fonts, "_glyphRect");
glyphRectField.SetValue(null, Array.CreateInstance(glyphRectField.FieldType.GetElementType(), 64));
// Measurement-only native menu fixtures. No textures, device or window is opened.
var skinsField = Field(TypeOf("Window.CWindow"), "MENU_SKINS");
var skins = Array.CreateInstance(skinsField.FieldType.GetElementType(), 12);
for(var i=0;i<skins.Length;i++) skins.SetValue(Create(TypeOf("Window.MenuSkin")),i);
skinsField.SetValue(null,skins);
var windowSkinsField = Field(TypeOf("Window.CWindow"), "WIN_SKINS");
var windowSkins = Array.CreateInstance(windowSkinsField.FieldType.GetElementType(), 20);
for(var i=0;i<windowSkins.Length;i++) windowSkins.SetValue(Create(TypeOf("Window.WindowSkin")),i);
windowSkinsField.SetValue(null,windowSkins);
foreach(var key in new[] {"Window/Cursor", "Window/ScrollIndicator"}) cache.Add(key,null);
var window = Create(windowType);
Write(window,"_windowModDetails",Create(TypeOf("Window.Title.WindowModDetails")));
Write(window,"_windowPopup",Create(TypeOf("Window.Shared.WindowPopup")));
Call(windowType,window,"HSSetupLoadedCampaignHeaders",headers);
Check(!(bool)Read(window,"_isAsyncApplyModsActive"),"Manual Mods open started automatic background loading");
Check(!(bool)Read(window,"HSAutomaticCampaign"),"Manual Mods kept its checkbox selection frozen");
Console.WriteLine("PASS manual Mods opens real native checkbox menu without a background application");


var menuType = TypeOf("Window.Menu");
var baseWindowType = TypeOf("Window.WindowBase");
System.Collections.IList MenuItems(object owner) => (System.Collections.IList)Read(Read(owner,"Menu"),"Items");
object Checkbox(object owner) {
    var wrapped = MenuItems(owner).Cast<object>().First(row => row.GetType() == TypeOf("Window.Shared.MenuItemFlashable"));
    return TypeOf("Window.Shared.MenuItemFlashable").GetMethods(members)
        .Single(m=>m.Name=="GetMenuItem" && m.IsGenericMethodDefinition)
        .MakeGenericMethod(TypeOf("Window.Title.MenuItemMod")).Invoke(wrapped,new object[0]);
}
void Pump(object owner) {
    var begin = (System.Threading.ManualResetEventSlim)Read(owner,"_signalMainThreadStart");
    var end = (System.Threading.ManualResetEventSlim)Read(owner,"_signalMainThreadComplete");
    var bg = Read(owner,"_bgThread");
    var deadline = DateTime.UtcNow.AddSeconds(40);
    while(!(bool)Call(bg.GetType(),bg,"get_IsWorkComplete") && DateTime.UtcNow<deadline) {
        if(begin.Wait(20)) {
            begin.Reset();
            Call(managerType,manager,"ApplyLocaleFinalizeStep1_Sync");
            end.Set();
        }
    }
    Check((bool)Call(bg.GetType(),bg,"get_IsWorkComplete"),"Native mod loader failed to finish within forty seconds");
    Check(!(bool)Call(bg.GetType(),bg,"get_IsExceptionRaised"),"Native background loader raised: "+Call(bg.GetType(),bg,"get_Exception"));
    Check(Number(owner,"_asyncApplyModsErrCode")==0,"Native mod application returned an error");
    Call(windowType,owner,"OnPopupProgressComplete");
}
void ApplyCheckbox(object owner, bool enabled) {
    var checkbox = Checkbox(owner);
    Call(checkbox.GetType(),checkbox,"Set",enabled,enabled?1:0,false);
    Call(windowType,owner,"InitAsyncApplyMods");
    // Use the same native background worker as the Apply button, with the
    // fixture driving the native locale main-thread rendezvous.
    var bg = Read(owner,"_bgThread");
    var asyncApply = windowType.GetMethod("AsyncApplyMods",members);
    var work = (System.Threading.ThreadStart)Delegate.CreateDelegate(typeof(System.Threading.ThreadStart),owner,asyncApply);
    Call(bg.GetType(),bg,"Run",work);
    Write(owner,"_confirmType",Enum.ToObject(Field(windowType,"_confirmType").FieldType,1));
    Pump(owner);
}
string StartName() => (string)Read(Records(Read(manager,"System"),"TeleportPoints").GetValue(0),"Name");
int ActiveMembers() => Records(party,"Members").Cast<object>().Count(member=>(bool)Read(member,"IsPresent"));
int ModCount() => ((System.Collections.ICollection)Call(Read(party,"Mods").GetType(),Read(party,"Mods"),"GetModsList")).Count;
var originalStart = StartName();
var originalGameplayFlags = Read(party,"GameplayFlags");
var stockFlags = originalGameplayFlags.GetType().GetFields(members).Where(f=>!f.IsStatic && f.FieldType.IsValueType)
    .ToDictionary(f=>f.Name,f=>f.GetValue(originalGameplayFlags));
// Link the actual navigation graph, not just the mod loader in isolation.
var title = Create(TypeOf("Window.Title.WindowModDetails"));
var playerInput = FormatterServices.GetUninitializedObject(TypeOf("Input.InputState"));
Write(playerInput,"Device",FormatterServices.GetUninitializedObject(TypeOf("Input.InputDeviceKeyboard")));
Static("Input.InputManager","Player1",playerInput);
var startupParty = Create(partyWindowType);
var editorType = TypeOf("Window.Title.WindowMemberSetup");
var editor = Create(editorType);
Write(startupParty,"_windowMemberSetup",editor);
Write(startupParty,"_windowModSelect",window);
Write(startupParty,"_windowPopup",Create(TypeOf("Window.Shared.WindowPopup")));
Write(startupParty,"_windowHelp",Create(TypeOf("Window.Shared.WindowHelp")));
Write(startupParty,"_windowTitleBackground",Create(TypeOf("Window.Title.WindowTitleBackground")));
Write(editor,"_windowPartySetup",startupParty);
Write(editor,"_windowTitleMemberSummary",Create(TypeOf("Window.Title.WindowTitleMemberSummary")));
foreach(var child in new[]{"_windowJobOptions","_windowGenderOptions","_windowTextInput"})
    Write(editor,child,Create(Field(editorType,child).FieldType));
foreach(var pair in new[]{new[]{"_windowJobOptions","_windowTitleJobDetails"},new[]{"_windowGenderOptions","_windowTitleGenderDetails"}}) {
    var picker=Read(editor,pair[0]);
    Write(picker,"_windowTitleMemberSummary",Read(editor,"_windowTitleMemberSummary"));
    Write(picker,pair[1],Create(Field(picker.GetType(),pair[1]).FieldType));
}
Call(baseWindowType,startupParty,"SetLink",title);
Call(baseWindowType,window,"SetLink",startupParty);
// Initial New Game selects Hollow Star, then consumes its one automatic request.
Write(window,"HSAutomaticCampaignRequested",true);
Call(windowType,window,"HSSetupLoadedCampaignHeaders",headers);
Check(!(bool)Read(window,"HSAutomaticCampaignRequested"),"Automatic request was not consumed");
Check(Number(Read(window,"_windowModDetails"),"State")!=3,
    "Automatic startup opened the visible Mods details screen");
// These must return before any graphics access while automatic loading runs.
Call(windowType,window,"Draw");
Call(partyWindowType,startupParty,"Draw");
Pump(window);
Check(Number(editor,"State")==5,"New Game stopped on Traveler instead of opening the hero editor directly");
Check(ReferenceEquals(Read(editor,"_back"),title),"Hero Back leads to Traveler instead of the title");
Check(MenuItems(editor).Count==4 && Number(Read(editor,"Menu"),"LinesCount")==4,
    "Direct startup must show exactly four rows without scrolling");
Check(MenuItems(editor).Cast<object>().Take(3).Select(row=>(string)Read(Read(row,"_menuItem"),"_label"))
    .SequenceEqual(new[]{"Name","Class","Appearance"}),"Direct editor fields differ from the requested screen");
Check(MenuItems(editor).Cast<object>().Take(3).All(row=>(string)Read(Read(Read(row,"_menuItem"),"_menuItem"),"_text")==""),
    "New Game must show blank values until Name, Class and Appearance are explicitly chosen");
var editorPolishFailures = new List<string>();
if ((int)Call(Read(editor,"Menu").GetType(),Read(editor,"Menu"),"get_SelectedIndex") != 0)
    editorPolishFailures.Add("Fresh hero editor must focus Name on the first row");
var summaryDraw=TypeOf("Window.Title.WindowTitleMemberSummary").GetMethod("Draw",members);
var summaryNameToken=BitConverter.GetBytes(partyType.GetMethod("HSTitleHeroNameForEntry",members).MetadataToken);
var summaryCode=summaryDraw.GetMethodBody().GetILAsByteArray();
if (!Enumerable.Range(0,summaryCode.Length-4).Any(i=>summaryCode[i]==0x28 &&
    summaryCode.Skip(i+1).Take(4).SequenceEqual(summaryNameToken)))
    editorPolishFailures.Add("Avatar summary must hide the stock name until explicitly named");
var previewLead=Records(party,"Members").GetValue(0);
Check(!(bool)Call(partyType,null,"HSTitleHeroReady") &&
    (string)Call(partyType,null,"HSTitleHeroNameForEntry",(string)Read(previewLead,"Name"))=="",
    "Unconfirmed default values must neither reveal a name nor permit Start Game");

var previewJob=Read(previewLead,"Job");
for(var previewJobId=0;previewJobId<24;previewJobId++) {
    Write(previewLead,"Job",Records(manager,"Jobs").GetValue(previewJobId));
    if((int)Call(previewLead.GetType(),previewLead,"get_AppearanceJobID")!=0)
        editorPolishFailures.Add("Draft avatar changed away from Hero for class "+previewJobId);
}
Write(previewLead,"Job",previewJob);
Check(editorPolishFailures.Count==0,string.Join("; ",editorPolishFailures));
Console.WriteLine("PASS fresh Name focus, unnamed avatar summary and fixed Hero preview across all 24 classes");
Console.WriteLine("PASS native async New Game enters the four-row hero editor directly with Back linked to title");
Check((bool)Call(partyType,party,"HSIsEnabled"),"Default New Game failed to enable Hollow Star");
Check((bool)Call(partyType,null,"HSUsesTitleHeroSetup"),"Campaign hero setup was not selected");
Check(StartName()=="Lantern Court" && ModCount()==1,"Automatic startup did not load the campaign exactly once");
Check(!(bool)Read(window,"HSAutomaticCampaign"),"Completed automatic load left manual checkboxes frozen");
Console.WriteLine("PASS default New Game still applies Hollow Star once and selects campaign hero setup");
object Input(int button) {
    var state=Create(TypeOf("Input.InputState"));
    ((bool[])Read(state,"Input"))[button]=true;
    return state;
}
void CompleteHeaders() {
    var bg=Read(startupParty,"_bgThread");
    var deadline=DateTime.UtcNow.AddSeconds(20);
    while(!(bool)Call(bg.GetType(),bg,"get_IsWorkComplete") && DateTime.UtcNow<deadline)
        System.Threading.Thread.Sleep(10);
    Check((bool)Call(bg.GetType(),bg,"get_IsWorkComplete") && !(bool)Call(bg.GetType(),bg,"get_IsExceptionRaised"),
        "Native header loading failed: "+Call(bg.GetType(),bg,"get_Exception"));
    Call(partyWindowType,startupParty,"OnPopupProgressComplete");
}
Call(editorType,editor,"UpdateInput",Input(5));
Check(Number(editor,"State")!=5 && !ReferenceEquals(Read(editor,"_back"),startupParty),
    "Editor Back exposed the Traveler screen");
Console.WriteLine("PASS editor Back leaves the hero editor directly");
// Re-enter through the real Party.Setup -> header worker -> header callback -> apply worker.
Call(partyWindowType,startupParty,"Setup");
Check((bool)Read(startupParty,"HSLoadingCampaignHeaders"),"New Game did not mark header loading pending");
Call(partyWindowType,startupParty,"Draw");
CompleteHeaders();
Check((bool)Read(window,"HSAutomaticCampaign"),"New Game header callback did not start automatic Apply");
Call(partyWindowType,startupParty,"Draw");
Call(windowType,window,"Draw");
Pump(window);
Check(Number(editor,"State")==5 && Number(startupParty,"State")!=5,
    "Full native startup did not leave only the hero editor accepting menu input");
Console.WriteLine("PASS full header and Apply workers finish at the hero editor");
// Manual Mods is now optional on the hero editor, not a compulsory startup step.
Call(editorType,editor,"CaptureTextInput","Rowan");
Check((string)Call(partyType,null,"HSTitleHeroNameForEntry",(string)Read(Records(party,"Members").GetValue(0),"Name"))=="Rowan",
    "Avatar summary did not reveal the explicitly chosen name");
Check(!(bool)Call(partyType,null,"HSTitleHeroReady") && (int)Call(partyType,null,"HSTitleNextHeroField")==1,
    "Choosing a name must still require Class and Appearance, focusing Class next");

var draftChoices=Number(party,"HSTitleHeroChoices");
Call(editorType,editor,"UpdateInput",Input(7));
Check((bool)Read(startupParty,"HSLoadingCampaignHeaders") && Number(editor,"State")!=5,
    "Hero editor Mods did not start the manual native header path");
CompleteHeaders();
Check(!(bool)Read(window,"HSAutomaticCampaign") && Number(window,"State")==5,
    "Explicit Mods did not open the selectable native checkbox menu");
Call(windowType,window,"UpdateInput",Input(5));
Check(Number(editor,"State")==5 && Number(party,"HSTitleHeroChoices")==draftChoices &&
    (string)Read(Records(party,"Members").GetValue(0),"Name")=="Rowan",
    "Canceling manual Mods did not return directly with the hero draft intact");
Console.WriteLine("PASS manual Mods cancel preserves the hero draft");
var difficultyType=TypeOf("Window.Title.WindowTitleDifficultySelect");
var difficulty=Create(difficultyType);
Write(startupParty,"_windowTitleDifficultySelect",difficulty);
Write(difficulty,"_windowTitleDifficultyDetails",Create(TypeOf("Window.Title.WindowTitleDifficultyDetails")));
var difficultyList=Field(TypeOf("Window.CWindow"),"SORTED_DIFFICULTIES");
var originalDifficulties=difficultyList.GetValue(null);
difficultyList.SetValue(null,Create(difficultyList.FieldType));
Call(partyType,null,"HSConfirmTitleHeroChoice",Records(party,"Members").GetValue(0),7);
Call(editorType,editor,"RefreshContent");
Call(editorType,editor,"UpdateInput",Input(4));
difficultyList.SetValue(null,originalDifficulties);
Check(Number(difficulty,"State")==5 && ReferenceEquals(Read(difficulty,"_back"),editor),
    "Start Game did not open difficulty selection with the editor as Back target");
Call(difficultyType,difficulty,"UpdateInput",Input(5));
Check(Number(editor,"State")==5 && (string)Read(Records(party,"Members").GetValue(0),"Name")=="Rowan",
    "Difficulty Back lost the draft or returned to Traveler");
Console.WriteLine("PASS full native startup, editor Back, explicit Mods/cancel and Start Game/difficulty Back");
// Reopening the shared callback path must show checked native rows, not reapply.
Call(windowType,window,"HSSetupLoadedCampaignHeaders",headers);
Check(!(bool)Read(window,"_isAsyncApplyModsActive"),"Manual reopen started an automatic loader loop");
Check((bool)Call(TypeOf("Window.Title.MenuItemMod"),Checkbox(window),"GetIsOn"),"Active campaign checkbox not displayed");
ApplyCheckbox(window,false);
Check(!(bool)Call(partyType,party,"HSIsEnabled"),"Unchecked campaign remained enabled after Apply");
Check(!(bool)Call(partyType,null,"HSUsesTitleHeroSetup"),"Stock game still forced campaign hero setup");
Check(StartName()==originalStart && StartName()!="Lantern Court","Stock starting system did not reload");
Check(ModCount()==0 && ActiveMembers()==4,"Stock game did not restore native four-member setup");
var stockInventoryBefore=(string)serialize.Invoke(null,new[]{Read(party,"Items")});
Call(partyType,party,"HSGrantStartingSupplies");
Check((string)serialize.Invoke(null,new[]{Read(party,"Items")})==stockInventoryBefore &&
    !(bool)Call(Read(party,"EntityVariables").GetType(),Read(party,"EntityVariables"),"GetGlobalFlag","HS_TutorialSuppliesTaken"),
    "Campaign starting supplies changed stock inventory or flags after disabling the mod");
foreach(var entry in stockFlags)
    Check(Equals(Field(Read(party,"GameplayFlags").GetType(),entry.Key).GetValue(Read(party,"GameplayFlags")),entry.Value),
        "Stock gameplay flag changed after disabling campaign: "+entry.Key);
var partyWindow = Create(partyWindowType);
Call(partyWindowType,partyWindow,"RefreshContent");
Check(MenuItems(partyWindow).Count==5,"Stock party menu did not expose four members and OK");
Console.WriteLine("PASS uncheck and Apply reload stock system, flags, four members and native party menu");
Call(windowType,window,"HSSetupLoadedCampaignHeaders",headers);
Check(!(bool)Call(TypeOf("Window.Title.MenuItemMod"),Checkbox(window),"GetIsOn"),"Stock reopen silently re-enabled campaign checkbox");
Check(!(bool)Read(window,"_isAsyncApplyModsActive"),"Stock reopen restarted automatic loading");
ApplyCheckbox(window,true);
Check((bool)Call(partyType,party,"HSIsEnabled") && (bool)Call(partyType,null,"HSUsesTitleHeroSetup"),"Manual re-enable failed");
Check(StartName()=="Lantern Court" && ModCount()==1,"Manual re-enable duplicated or lost campaign");
Console.WriteLine("PASS manual re-enable restores campaign without duplicate mod headers");
// A load menu uses the native two-argument overload and the save's required
// mod list. A stale automatic request must not replace that list.
var savedHeader = FormatterServices.GetUninitializedObject(TypeOf("PartyData.SaveDataHeader"));
Write(savedHeader,"Mods",headers);
var saveSlot = FormatterServices.GetUninitializedObject(TypeOf("Window.Shared.MenuItemSaveSlot"));
Write(saveSlot,"_saveDataHeader",savedHeader);
Write(window,"HSAutomaticCampaign",true);
Write(window,"HSAutomaticCampaignRequested",true);
Call(windowType,window,"Setup",headers,saveSlot);
Check(!(bool)Read(window,"HSAutomaticCampaign") && !(bool)Read(window,"HSAutomaticCampaignRequested"),"Save selection retained automatic override state");
Check((bool)Call(TypeOf("Window.Title.MenuItemMod"),Checkbox(window),"GetIsOn"),"Save-required campaign was not selected");
Call(windowType,window,"RefreshSelectedMods");
Check(((System.Collections.ICollection)Read(window,"_selectedMods")).Count==1,"Native saved-mod selection was replaced");
Check(ReferenceEquals(Read(saveSlot,"_saveDataHeader"),savedHeader),"Save header was replaced");
Check(ReferenceEquals(Read(savedHeader,"Mods"),headers),"Save-required mod list was mutated");
Console.WriteLine("PASS save-required mod selection stays native and preserves the save header");
// Finalize each real appearance/class draft using the same native creation hook.
var campaignMods=Read(party,"Mods");
var campaignItemMap=Read(Call(hMods,null,"GetIDMap",Call(campaignMods.GetType(),campaignMods,"GetIDMapsList"),modId),"Items");
int PublishedItem(int original) {
    for(int index=0;index<(int)Call(campaignItemMap.GetType(),campaignItemMap,"get_Count");index++) {
        var row=Call(campaignItemMap.GetType(),campaignItemMap,"get_Item",index);
        if(Number(row,"OriginalID")==original) return Number(row,"NewID");
    }
    throw new InvalidOperationException("Starting item has no native applied ID mapping: "+original);
}
var startingHealing=Records(manager,"Items").GetValue(PublishedItem(1800));
var startingMana=Records(manager,"Items").GetValue(PublishedItem(1801));
// Distinct cached texture identities let native selectors run without a graphics device.
var textureType=TypeOf("Field.Player").GetMethod("GetActorTexture",members).ReturnType;
foreach(var artJob in Records(manager,"Jobs").Cast<object>().Take(24))
foreach(var artField in new[]{"ActorTexturePathM","ActorTexturePathF","MemberTexturePathM","MemberTexturePathF","MemberTexturePathMAlt","MemberTexturePathFAlt"}) {
    var artPath=(string)Read(artJob,artField);
    if(!cache.Contains(artPath)) {
        var art=FormatterServices.GetUninitializedObject(textureType);
        GC.SuppressFinalize(art);
        cache.Add(artPath,art);
    }
}
var nativeFieldPlayer=FormatterServices.GetUninitializedObject(TypeOf("Field.Player"));
void CheckHeroArt(object unit,int chosenAppearance) {
    Write(nativeFieldPlayer,"_member",unit);
    var expectedActor=cache["Actor/Actor_0_"+(chosenAppearance==0?"M":"F")];
    Check(ReferenceEquals(Call(nativeFieldPlayer.GetType(),nativeFieldPlayer,"GetActorTexture"),expectedActor),
        "Actual native field texture changed with the player's class");
    var visualJob=(int)Call(unit.GetType(),unit,"get_AppearanceJobID");
    var expectedBattle=cache["Member/Member_0_"+(chosenAppearance==0?"M":"F")];
    Check(ReferenceEquals(Call(TypeOf("Battle.CBattle"),null,"GetMemberTexture",Records(manager,"Jobs").GetValue(visualJob),Read(unit,"Gender"),false),expectedBattle),
        "Native battle/menu texture changed with the player's class");
}

int Quantity(object owner,object item) => (int)Call(Read(owner,"Items").GetType(),Read(owner,"Items"),"Quantity",item);
for(var appearance=0;appearance<2;appearance++)
for(var jobId=0;jobId<24;jobId++) {
    var draft=Create(partyType);
    Static("SangServices","Party",draft);
    Call(partyType,draft,"Setup");
    Write(draft,"Mods",campaignMods);
    Call(Read(draft,"RandomizerMapping").GetType(),Read(draft,"RandomizerMapping"),"Clear");
    var lead=Records(draft,"Members").GetValue(0);
    Write(lead,"Job",Records(manager,"Jobs").Cast<object>().Single(row=>Number(row,"ID")==jobId));
    Write(lead,"Gender",Records(manager,"Genders").Cast<object>().Single(row=>Number(row,"ID")==appearance));
    var nameEditor=FormatterServices.GetUninitializedObject(editorType);
    Write(nameEditor,"_member",lead);
    Call(editorType,nameEditor,"CaptureTextInput","  Rowan Vale  ");
    Call(partyType,null,"HSConfirmTitleHeroChoice",lead,5);
    Check((bool)Call(partyType,null,"HSTitleHeroReady"),"Hero confirmations failed");
    Call(partyType,draft,"HSFinishTitleNewGame");
    var hero=Records(draft,"HSRosterMembers").GetValue(24);
    Check((string)Read(hero,"Name")=="Rowan Vale" && Number(Read(hero,"Job"),"ID")==jobId &&
        Number(Read(hero,"Gender"),"ID")==appearance && ((int[])Read(draft,"HSActiveHeroIds"))[0]==24 &&
        !((bool[])Read(draft,"HSRecruited")).Take(24).Any(value=>value),
        "Final creation lost name, class, appearance or recruitment state");
    Check((int)Call(hero.GetType(),hero,"get_AppearanceJobID")==0,
        "Confirmed player appearance changed with starting class "+jobId);
        for(var nextJob=0;nextJob<24;nextJob++) {
        Check((bool)Call(partyType,draft,"HSSwitchPlayerJob",nextJob),"Native player job switch rejected "+nextJob);
        Check((int)Call(hero.GetType(),hero,"get_AppearanceJobID")==0 && Number(Read(hero,"Gender"),"ID")==appearance,
            "Player Hero/Heroine appearance changed after native job switch "+nextJob);
        CheckHeroArt(hero,appearance);
    }
    Check((bool)Call(partyType,draft,"HSSwitchPlayerJob",jobId),"Could not restore starting class");
    for(var companionId=0;companionId<24;companionId++) {
        Check((bool)Call(partyType,draft,"HSRegisterHero",companionId),"Companion registration rejected "+companionId);
        var companion=Records(draft,"HSRosterMembers").GetValue(companionId);
        Check((int)Call(companion.GetType(),companion,"get_AppearanceJobID")==companionId &&
            Number(Read(companion,"Job"),"ID")==companionId &&
            Number(Read(companion,"Gender"),"ID")== (int)Call(partyType,null,"HSGetHeroGender",companionId),
            "Player appearance patch changed a companion's native job visual or identity");
        var companionStats=Read(companion,"Stats");
        Write(nativeFieldPlayer,"_member",companion);
        var companionArt=(string)Read(Read(companion,"Job"),Number(Read(companion,"Gender"),"ID")==0?"ActorTexturePathM":"ActorTexturePathF");
        Check(ReferenceEquals(Call(nativeFieldPlayer.GetType(),nativeFieldPlayer,"GetActorTexture"),cache[companionArt]),
            "Player's fixed field texture leaked onto companion "+companionId);
        Write(companionStats,"AppearanceJobOverride",7);
        Check((int)Call(companion.GetType(),companion,"get_AppearanceJobID")==7,"Companion native Mimic appearance override was lost");
        Write(companionStats,"AppearanceJobOverride",null);
    }
    Check(Quantity(draft,startingHealing)==2 && Quantity(draft,startingMana)==2,
        "A confirmed New Game draft did not begin with exactly two healing and two mana supplies");
    var draftFlags=Read(draft,"EntityVariables");
    Check((bool)Call(draftFlags.GetType(),draftFlags,"GetGlobalFlag","HS_TutorialSuppliesTaken") &&
        !(bool)Call(draftFlags.GetType(),draftFlags,"GetGlobalFlag","HS_TutorialComplete") &&
        !(bool)Call(draftFlags.GetType(),draftFlags,"GetGlobalFlag","THS_CONCORD_BEGUN"),
        "Starting supplies must mark only their once guard, without completing tutorial or campaign progression");
    Call(partyType,draft,"HSGrantStartingSupplies");
    Check((bool)Call(partyType,draft,"HSChangePlayerAppearance",1-appearance),"Appearance change fixture failed");
    CheckHeroArt(hero,1-appearance);
    Call(partyType,draft,"HSGrantStartingSupplies");
    Check(Quantity(draft,startingHealing)==2 && Quantity(draft,startingMana)==2,
        "Repeated startup hook or appearance change duplicated starting supplies");
    foreach(var field in new[]{"Items","EntityVariables"}) {
        var value=Read(draft,field);
        var payload=(string)serialize.Invoke(null,new[]{value});
        Write(draft,field,deserialize.Invoke(null,new object[]{payload,value.GetType()}));
    }
    Call(partyType,draft,"HSGrantStartingSupplies");
    Check(Quantity(draft,startingHealing)==2 && Quantity(draft,startingMana)==2,"Reloaded once guard duplicated starting supplies");
    Call(Read(draft,"Items").GetType(),Read(draft,"Items"),"Remove",startingHealing,1);
    Call(partyType,draft,"HSGrantStartingSupplies");
    Check(Quantity(draft,startingHealing)==1 && Quantity(draft,startingMana)==2,"Once guard replenished a consumed starting item");
}
Static("SangServices","Party",party);
Console.WriteLine("PASS all 48 appearance/class drafts finalize into the named protagonist with companions unrecruited");
Console.WriteLine("PASS1152 native job switches keep player Hero/Heroine field/battle art;24 companion job/gender visuals and native Mimic overrides preserved in all48 drafts");
Console.WriteLine("PASS all 48 drafts receive mapped 2 healing/2 mana supplies once; repeat, appearance, reload and consumption never duplicate; stock unchanged");
// Follow the field-loader's actual world/cache/settings/ledger entry methods.
var fieldCache=Create(TypeOf("Voxel.ZCache"),"field");
var fieldCaches=Array.CreateInstance(TypeOf("Voxel.ZCache"),3);fieldCaches.SetValue(fieldCache,0);
Static("Voxel.ZCache","Inst",fieldCaches);
Call(TypeOf("Voxel.ZCache"),null,"HSSelectFieldWorld");
Check((string)Call(fieldCache.GetType(),fieldCache,"GetWorldName")=="hollowstar","Field loader selected the wrong world");
var worldSettings=Create(TypeOf("Voxel.VoxelWorldSettings"));
Check((bool)Call(worldSettings.GetType(),worldSettings,"Load","hollowstar"),"Field world settings could not load");
var worldLedger=Create(TypeOf("Voxel.EntityLedger"));
Call(worldLedger.GetType(),worldLedger,"SetWorld","hollowstar");
Call(worldLedger.GetType(),worldLedger,"LoadLedger");
Console.WriteLine("PASS native field cache selection, TryLoadBinary, world settings and entity ledger loading");
Call(TypeOf("Voxel.CVoxel"),null,"InitializePrimitiveBuilders");
Call(TypeOf("Voxel.CVoxel"),null,"InitializeVoxelTypes");
var cpuWorld=FormatterServices.GetUninitializedObject(TypeOf("Voxel.VoxelWorld"));
// A real voxel-region buffer is required by PhysicsEntity.Setup even when no
// meshes are rendered. Empty CPU cells isolate actor initialization from GPU work.
var chunkType=TypeOf("Voxel.VoxelChunk");
var chunkBuffer=Array.CreateInstance(chunkType,8,16,8);
for(int x=0;x<8;x++)for(int y=0;y<16;y++)for(int z=0;z<8;z++) {
    var chunk=FormatterServices.GetUninitializedObject(chunkType);
    Write(chunk,"WorldCoord",Create(TypeOf("Common.Point3"),288+x*16,y*16,544+z*16));
    Write(chunk,"_data",Array.CreateInstance(TypeOf("Voxel.VoxelInstance"),16,16,16));
    chunkBuffer.SetValue(chunk,x,y,z);
}
Write(cpuWorld,"_chunks",chunkBuffer);
var openingActors=Records(authored,"Entities").Cast<object>().Where(row=>Number(row,"ID")>=114000 && Number(row,"ID")<=114008 && Read(row,"NpcData")!=null).ToArray();
if(!cache.Contains("System/NullTexture"))cache.Add("System/NullTexture",null);
if(!cache.Contains("System/InvisibleTexture"))cache.Add("System/InvisibleTexture",null);
foreach(var row in openingActors)foreach(var outfit in Records(Read(row,"NpcData"),"Outfits")) {
    var texture=(string)Read(outfit,"TextureKey");
    if(texture!=null && !cache.Contains(texture))cache.Add(texture,null);
}
foreach(var row in openingActors) {
    var npc=Create(TypeOf("Field.Entity.EntityNpc"),cpuWorld);
    Console.WriteLine("CHECK native opening actor "+Read(Read(row,"NpcData"),"Key"));
    Call(npc.GetType(),npc,"Setup",row);
}
Console.WriteLine("PASS actual native Setup for all "+openingActors.Length+" opening NPC controllers and props (no rendering)");
if(TypeOf("Window.Narration.WindowNarration").GetMethod("HSAdvanceCutscene",members)==null) {
    foreach(var row in openingActors)foreach(var npcPage in Records(Read(row,"NpcData"),"Pages"))
        foreach(var action in Records(npcPage,"Actions"))
            Check(Convert.ToInt32(Call(action.GetType(),action,"get_ActionType"))!=23,"Direct gameplay fallback must not queue narration");
    Check(!Enum.GetNames(TypeOf("Audio.TrackCue")).Any(name=>name.StartsWith("HSPrologue")),
        "Disabled cinematics must not extend native audio cues");
    Console.WriteLine("PASS direct-gameplay fallback: stock narration untouched; no opening narration actions or cinematic audio cues");
    return;
}
// The cinematic input/timeline runs against native window objects without graphics.
// Native InitializeTrackMetadata creates a GPU ParticleEngine to classify weather.
// Its final validity pass is Enum.IsDefined for every cue. Reproduce only that
// pass in this UI-free fixture, then run the real path validator and audio routing.
var tracks=(Array)Field(TypeOf("Audio.CAudio"),"TRACKS").GetValue(null);
for(int trackIndex=0;trackIndex<tracks.Length;trackIndex++) {
    var metadata=tracks.GetValue(trackIndex);
    Write(metadata,"IsValid",Enum.IsDefined(TypeOf("Audio.TrackCue"),trackIndex));
    tracks.SetValue(metadata,trackIndex);
}
Call(TypeOf("Audio.CAudio"),null,"Validate");
var narrationType=TypeOf("Window.Narration.WindowNarration");
Check(narrationType.GetMethod("HSCutsceneTitleAlpha",members)!=null,
    "Opening needs a silent black title phase before the first image or narration");
Check(narrationType.GetMethod("HSDrawFallingStar",members)!=null,
    "The fall must use the actual sideways player actor through a native renderer");
foreach(var drawMethod in new[]{"Draw","HSDrawCutsceneArt","HSDrawOpeningTitle","HSDrawReadableSubtitle","HSDrawFallingStar","HSPlayLandingImpact"})
    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(narrationType.GetMethod(drawMethod,members).MethodHandle);
Check(narrationType.GetMethod("HSSubtitlePosition",members)!=null,
    "Cinematic subtitles need centered raised positions independent of the stock narration offsets");
var graphicsType=TypeOf("Gfx.Graphics");
var savedWidth=Field(graphicsType,"INTERNAL_RES_WIDTH").GetValue(null);
var savedHeight=Field(graphicsType,"INTERNAL_RES_HEIGHT").GetValue(null);
foreach(var resolution in new[]{new[]{1280,720},new[]{1920,1080},new[]{2560,1080}}) {
    Static("Gfx.Graphics","INTERNAL_RES_WIDTH",resolution[0]);Static("Gfx.Graphics","INTERNAL_RES_HEIGHT",resolution[1]);
    for(int line=0;line<2;line++) {
        var position=Call(narrationType,null,"HSSubtitlePosition",line);
        Check(Math.Abs(Convert.ToSingle(Read(position,"X"))-resolution[0]/2f)<.1f,"Subtitle line is not centered");
        var y=Convert.ToSingle(Read(position,"Y"));
        Check(y>resolution[1]*.69f && y<resolution[1]*.81f,"Subtitle line overlaps controls or bottom bar");
    }
    var titlePosition=Call(narrationType,null,"HSOpeningTitlePosition");
    Check(Math.Abs(Convert.ToSingle(Read(titlePosition,"X"))-resolution[0]/2f)<.1f &&
        Math.Abs(Convert.ToSingle(Read(titlePosition,"Y"))+16f-resolution[1]/2f)<.1f,
        "Opening title must remain centered independently of the subtitle area");
    foreach(var measured in new[]{400,800,1600,2500}) {
        var captionScale=(float)Call(narrationType,null,"HSSubtitleScale",measured);
        Check(captionScale>0 && captionScale<=1.6f && measured*captionScale<=resolution[0]*.841f,"Subtitle text exceeds its safe area");
    }
}
Static("Gfx.Graphics","INTERNAL_RES_WIDTH",savedWidth);Static("Gfx.Graphics","INTERNAL_RES_HEIGHT",savedHeight);
var captionWhite=Call(narrationType,null,"HSSubtitleColor");
Check(Convert.ToUInt32(captionWhite.GetType().GetProperty("PackedValue").GetValue(captionWhite,null))==uint.MaxValue,"Subtitles are not pure white");
Console.WriteLine("PASS centered raised white subtitle positions and safe-width scaling at720p,1080p and ultrawide");
var fallingSource=Call(narrationType,null,"HSFallingHeroSource");
var fallingSampler=Call(narrationType,null,"HSFallingHeroSampler");
Check(fallingSampler.GetType().GetProperty("Filter").GetValue(fallingSampler,null).ToString()=="Point",
    "Falling pixel actor must use crisp Point filtering rather than the painted-image sampler");
Check(Number(fallingSource,"X")==25 && Number(fallingSource,"Y")==36 && Number(fallingSource,"Width")==25 && Number(fallingSource,"Height")==36,
    "Falling actor must sample the calm middle left-facing idle pose, never a running cycle");
Check(Math.Abs((float)Call(narrationType,null,"HSFallingHeroRotation")-(float)Math.PI/2f)<.0001f,"Falling actor must lie sideways");
foreach(var resolution in new[]{new[]{1280,720},new[]{1920,1080},new[]{2560,1080}}) {
    Static("Gfx.Graphics","INTERNAL_RES_WIDTH",resolution[0]);Static("Gfx.Graphics","INTERNAL_RES_HEIGHT",resolution[1]);
    for(int at=0;at<600;at++) {
        var pos=Call(narrationType,null,"HSFallingHeroPosition",at);
        Check(Convert.ToSingle(Read(pos,"X"))>resolution[0]*.47f && Convert.ToSingle(Read(pos,"X"))<resolution[0]*.53f &&
            Convert.ToSingle(Read(pos,"Y"))>resolution[1]*.40f && Convert.ToSingle(Read(pos,"Y"))<resolution[1]*.46f,
            "Falling hero must remain large and centered above the subtitles");
        var distant=(int)Call(narrationType,null,"HSFallingPlaneY",at,100,3600);
        var near=(int)Call(narrationType,null,"HSFallingPlaneY",at,100,510);
        Check(distant>=0 && distant<resolution[1] && near>=0 && near<resolution[1],"Star/cloud parallax left the vertical wrap bounds");
    }
    Check(Math.Abs((float)Call(narrationType,null,"HSFallingHeroScale")*36f/resolution[1]-.28f)<.001f,
        "Native actor must occupy28percent of the screen height before its sideways rotation");
}
Static("Gfx.Graphics","INTERNAL_RES_WIDTH",savedWidth);Static("Gfx.Graphics","INTERNAL_RES_HEIGHT",savedHeight);
var fallLead=Records(party,"Members").GetValue(0);var fallOriginalJob=Read(fallLead,"Job");var fallOriginalGender=Read(fallLead,"Gender");
for(int genderIndex=0;genderIndex<2;genderIndex++)for(int jobIndex=0;jobIndex<24;jobIndex++) {
    Write(fallLead,"Job",Records(manager,"Jobs").GetValue(jobIndex));Write(fallLead,"Gender",Records(manager,"Genders").GetValue(genderIndex));
    Check(ReferenceEquals(Call(narrationType,null,"HSFallingHeroTexture"),cache["Actor/Actor_0_"+(genderIndex==0?"M":"F")]),
        "Native falling shot lost the selected Hero/Heroine or changed with class");
}
Write(fallLead,"Job",fallOriginalJob);Write(fallLead,"Gender",fallOriginalGender);
Console.WriteLine("PASS native falling idle crop, sideways pose, centered motion/parallax at3 resolutions and all48 class/appearance texture selections (no GPU rendering)");

Check(TypeOf("Audio.AudioManager").GetMethod("HSReadCutsceneFrame",members)!=null,
    "Subtitles must use the actual audio playback clock, including delayed track startup");
Check(narrationType.GetMethod("HSCutsceneImageIndex",members)!=null,
    "Cinematic artwork must be mapped independently of narration beat number");
var expectedImages=new[]{0,1,2,3,4,5,6};
for(int index=0;index<expectedImages.Length;index++)
    Check((int)Call(narrationType,null,"HSCutsceneImageIndex",index)==expectedImages[index],
        "Every approved panel, including the restored falling shot, must be selected");
Check(narrationType.GetMethod("HSAdvanceCutscene",members)!=null,
    "The native skippable illustrated prologue is not implemented");
Check(narrationType.GetMethod("HSCutsceneBlackAlpha",members)!=null,
    "Cutscene panels need gentle fades within their authored frame duration");
bool TipEnabled(object owner,int input) => ((System.Collections.IEnumerable)Read(owner,"KeyTips"))
    .Cast<object>().Any(tip=>Number(tip,"InputType")==input && (bool)Read(tip,"IsEnabled"));
var audioCalls=new List<string>();
var musicRecorder=new AudioRecorder(TypeOf("Audio.IMusicManager"),"music",audioCalls);
var ambienceRecorder=new AudioRecorder(TypeOf("Audio.IAmbienceManager"),"ambience",audioCalls);
Static("Audio.AudioManager","_musicManager",musicRecorder.GetTransparentProxy());
Static("Audio.AudioManager","_ambienceManager",ambienceRecorder.GetTransparentProxy());
var timingPath=Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"PROLOGUE_TIMING.json");
Check(File.Exists(timingPath),"Copy canonical timing into the isolated probe directory");
var timing=(CinematicTiming)deserialize.Invoke(null,new object[]{File.ReadAllText(timingPath),typeof(CinematicTiming)});
var welcomeIndex=timing.scenes.Length-1;
var lastIntroIndex=welcomeIndex-1;
var introFrames=timing.scenes.Take(welcomeIndex).Sum(beat=>beat.frames);
var welcomeFrames=timing.scenes[welcomeIndex].frames;
var cinematicFrames=introFrames+welcomeFrames;
var effectiveIntroFrames=(int)Call(narrationType,null,"HSEffectiveIntroFrames");
var landingIndex=(int)Call(narrationType,null,"HSLandingSceneIndex");
var wakeFrame=(int)Call(narrationType,null,"HSLandingWakeFrame");
var handoffFrame=(int)Call(narrationType,null,"HSLandingHandoffFrame");
Check(landingIndex==lastIntroIndex && wakeFrame==180 && (int)Call(narrationType,null,"HSLandingCrashFrame")==120 &&
    effectiveIntroFrames==introFrames && handoffFrame==timing.scenes[landingIndex].frames &&
    handoffFrame>=timing.scenes[landingIndex].voice_end_frame,
    "Field control must wait for the restored cavern narration after the native impact/wake reveal");

Check(timing.scenes.Length==7 && timing.scenes.All(beat=>beat.frames>0) && cinematicFrames<=210*60 && cinematicFrames>90*60,
    "Full older story must use its explicitly approved longer budget");
int subtitleFramesChecked=0;
foreach(var beat in timing.scenes) {
    Check((int)Call(narrationType,null,"HSCutsceneImageIndex",beat.index)==beat.image_index,
        "Installed narration beat selects the wrong approved image");
    Check((int)Call(narrationType,null,"HSCutsceneDuration",beat.index)==beat.frames &&
        (int)Call(narrationType,null,"HSCutsceneAudioCue",beat.index)==(beat.index==welcomeIndex?timing.scenes[welcomeIndex].cue:200) &&
        (int)Call(narrationType,null,"HSCutsceneAudioOffset",beat.index)==(beat.index==welcomeIndex?0:timing.scenes.Take(beat.index).Sum(value=>value.frames)),
        "Native duration, continuous audio cue or device-clock offset disagrees with exported timing");
    for(int at=0;at<beat.frames;at++) {
        var cue=beat.cues.SingleOrDefault(value=>value.start_frame<=at && at<value.end_frame);
        var expected=cue==null?"":cue.text;
        Check((string)Call(narrationType,null,"HSSubtitleAtFrame",beat.index,at)==expected,
            "Native subtitle differs from the voice-aligned cue at frame "+at);
        subtitleFramesChecked++;
    }
}
Console.WriteLine("PASS native image mapping and voice-aligned subtitles on all "+subtitleFramesChecked+" cinematic frames");
Check((string)Call(narrationType,null,"HSCutsceneTitleText")=="~ Prologue ~" && timing.opening.text=="~ Prologue ~",
    "Opening title must use the requested exact text");
Check(timing.opening.title_end_frame<timing.opening.music_start_frame &&
    timing.opening.music_start_frame<timing.opening.image_start_frame &&
    timing.opening.image_start_frame+timing.opening.image_fade_frames<=timing.opening.voice_start_frame,
    "Title must fade completely before music, then image, then Nan and subtitles");
Check(timing.scenes[0].cues.All(cue=>cue.start_frame>=timing.opening.voice_start_frame),
    "Opening subtitle cues start before Nan is allowed to speak");
var continuousFall=Create(narrationType);
Write(continuousFall,"HSCutscenePage",landingIndex-1);Write(continuousFall,"HSCutsceneFrame",timing.scenes[landingIndex-1].frames-1);
var lastFallMotion=(int)Call(narrationType,continuousFall,"HSFallingMotionFrame");
Write(continuousFall,"HSCutscenePage",landingIndex);Write(continuousFall,"HSCutsceneFrame",0);
var firstLandingMotion=(int)Call(narrationType,continuousFall,"HSFallingMotionFrame");
Check(firstLandingMotion==lastFallMotion+1,"Fall-to-landing transition reset the visible motion frame");
var beforeLanding=Call(narrationType,null,"HSFallingHeroPosition",lastFallMotion);
var afterLanding=Call(narrationType,null,"HSFallingHeroPosition",firstLandingMotion);
Check(Math.Abs(Convert.ToSingle(Read(beforeLanding,"X"))-Convert.ToSingle(Read(afterLanding,"X")))<2f &&
    Math.Abs(Convert.ToSingle(Read(beforeLanding,"Y"))-Convert.ToSingle(Read(afterLanding,"Y")))<2f,"Falling hero teleported at landing fade boundary");
var phaseWindow=Create(narrationType);
Write(phaseWindow,"HSCutsceneActive",true);
foreach(var beat in timing.scenes) {
    Write(phaseWindow,"HSCutscenePage",beat.index);
    for(int at=0;at<beat.frames;at++) {
        Write(phaseWindow,"HSCutsceneFrame",at);
        float expectedTitle=0f;
        if(beat.index==0 && at>=timing.opening.title_start_frame && at<timing.opening.title_end_frame) {
            if(at<timing.opening.title_start_frame+timing.opening.title_fade_in_frames)
                expectedTitle=(float)(at-timing.opening.title_start_frame)/timing.opening.title_fade_in_frames;
            else if(at<timing.opening.title_hold_until_frame)expectedTitle=1f;
            else expectedTitle=(float)(timing.opening.title_end_frame-at)/(timing.opening.title_end_frame-timing.opening.title_hold_until_frame);
        }
        Check(Math.Abs((float)Call(narrationType,phaseWindow,"HSCutsceneTitleAlpha")-expectedTitle)<.0001f,
            "Title alpha disagrees with the opening schedule at scene/frame "+beat.index+"/"+at);
        var imageStart=beat.index==0?timing.opening.image_start_frame:0;
        var fadeFrames=beat.index==0?timing.opening.image_fade_frames:36;
        var expectedBlack=at<imageStart?1f:at<imageStart+fadeFrames?1f-(float)(at-imageStart)/fadeFrames:
            at>=beat.frames-36?(float)(at-(beat.frames-36))/36:0f;
        if(beat.index==landingIndex)expectedBlack=at<60?at/60f:at<180?1f:Math.Max(0f,1f-(at-180)/36f);
        if(beat.index==landingIndex-1 && at>=36)expectedBlack=0f;
        Check(Math.Abs((float)Call(narrationType,phaseWindow,"HSCutsceneBlackAlpha")-expectedBlack)<.0001f,
            "Image fade disagrees with title/black/image schedule at scene/frame "+beat.index+"/"+at);
        Check((bool)Call(narrationType,phaseWindow,"HSCutsceneImageVisible")== (at>=imageStart),
            "Artwork or subtitle band is enabled during the black title phase");
    }
}
Console.WriteLine("PASS all"+cinematicFrames+" frames: title fades, black pauses, delayed image, narration/subtitle ordering and panel fades");
// Native SetNarration can run without render assets; apply minimal narration records
// in memory when the older mod under test predates the authored prologue.
var narrationItems=Records(Read(manager,"System"),"NarrationItems");
var narrationRows=narrationItems.Cast<object>().ToList();
for(int index=0;index<timing.scenes.Length;index++) {
    var item=deserialize.Invoke(null,new object[]{"{\"ID\":"+(100+index)+",\"Contents\":\"Native headless narration fixture\",\"MusicCue\":"+(200+index)+"}",narrationItems.GetType().GetElementType()});
    if(!narrationRows.Any(row=>Number(row,"ID")==100+index))narrationRows.Add(item);
}
var updatedNarration=Array.CreateInstance(narrationItems.GetType().GetElementType(),narrationRows.Count);
for(int index=0;index<narrationRows.Count;index++)updatedNarration.SetValue(narrationRows[index],index);
Write(Read(manager,"System"),"NarrationItems",updatedNarration);
var storyFlags=Read(party,"EntityVariables");
void Playing(bool value)=>Call(storyFlags.GetType(),storyFlags,"SetGlobalFlag","HS_CutscenePlaying",value);
object Narration(int index) {
    Playing(true);
    Call(storyFlags.GetType(),storyFlags,"SetGlobalFlag","HS_NanWelcomePlaying",index==welcomeIndex);
    var owner=Create(narrationType);
    var id=Enum.ToObject(Field(TypeOf("Scene.SceneNarration"),"_narrationID").FieldType,100+index);
    // Use the real native initial-narration entry. Internal100..109 are pages.
    var sceneType=TypeOf("Scene.SceneNarration");
    var scene=FormatterServices.GetUninitializedObject(sceneType);
    var managerField=Field(sceneType,"WindowManager");
    var windowManager=Create(managerField.FieldType);
    Write(scene,"WindowManager",windowManager);
    var windows=Read(windowManager,"_windowDictionary");
    Call(windows.GetType(),windows,"Add","WindowNarration",owner);
    Call(windows.GetType(),windows,"Add","WindowHelp",Create(TypeOf("Window.Shared.WindowHelp")));
    Call(sceneType,scene,"SetNarration",Enum.ToObject(id.GetType(),0));
    audioCalls.Clear();
    Call(sceneType,scene,"Setup");
    Check(audioCalls.Last(value=>value.StartsWith("music:Play:"))=="music:Play:"+(index==welcomeIndex?timing.scenes[welcomeIndex].cue:200),
        "Full SceneNarration.Setup replaced Nan's narration with stock music: "+string.Join(", ",audioCalls));
    Check(Read(scene,"_narrationMusic")==null,"Deferred stock narration music can still overwrite the voice");
    Check((bool)Read(owner,"HSCutsceneActive") && Number(owner,"State")==5,
        "Opening input must be available immediately, including during the first fade");
    Check(!TipEnabled(owner,4) && TipEnabled(owner,5),
        "Custom narration must initially display only Skip; Continue is hidden during uninterrupted intro and unfinished welcome");
    if(index>0 && index<welcomeIndex)Call(narrationType,owner,"SetNarration",id);
    Check(Number(owner,"HSCutscenePage")==index,"Native narration selected the wrong internal cinematic panel");
    return owner;
}
for(int index=0;index<timing.scenes.Length;index++) {
    var movie=Narration(index);
    Call(narrationType,movie,"UpdateInput",Input(5));
    Check((bool)Call(narrationType,movie,"GetIsComplete") && Number(movie,"State")==3,
        "Skip did not finish the entire current cutscene");
}
foreach(var at in new[]{0,29,30,60,90,239,240,329,330,359,360,419,420,455,456,479,480}) {
    var movie=Narration(0);
    Write(movie,"HSCutsceneFrame",at);
    audioCalls.Clear();
    Call(narrationType,movie,"UpdateInput",Input(5));
    Check((bool)Call(narrationType,movie,"GetIsComplete") && Number(movie,"State")==3 &&
        audioCalls.Contains("music:Stop:0"),"Skip must stop immediately during every opening phase at frame "+at);
}
// Boundary behavior uses the actual native tick and effect-manager interface.
var effectCalls=new List<string>();
var effectRecorder=new AudioRecorder(TypeOf("Audio.IEffectManager"),"effect",effectCalls);
Static("Audio.AudioManager","_effectManager",effectRecorder.GetTransparentProxy());
var landingMovie=Narration(landingIndex);
Write(landingMovie,"HSCutsceneFrame",118);Call(narrationType,landingMovie,"HSTickCutscene");
Check(effectCalls.Count==0 && !(bool)Call(narrationType,landingMovie,"GetIsComplete"),"Crash played before its one-second black hold");
Call(narrationType,landingMovie,"HSTickCutscene");
Check(effectCalls.SequenceEqual(new[]{"effect:Play:59"}),"Landing must play one native heavy impact at frame120");
for(int hold=0;hold<59;hold++)Call(narrationType,landingMovie,"HSTickCutscene");
Check(effectCalls.Count==1 && !(bool)Call(narrationType,landingMovie,"GetIsComplete"),"Wake must wait one second after the crash");
Call(narrationType,landingMovie,"HSTickCutscene");
Check(!(bool)Call(narrationType,landingMovie,"GetIsComplete"),"Visual waking must not cut off the restored cavern narration");
Write(landingMovie,"HSCutsceneFrame",handoffFrame-1);Call(narrationType,landingMovie,"HSTickCutscene");
Check((bool)Call(narrationType,landingMovie,"GetIsComplete") && Number(landingMovie,"State")==3,"Narrated cavern must return to actual field only after its audio finishes");
Call(narrationType,landingMovie,"HSTickCutscene");Check(effectCalls.Count==1,"Completed landing replayed its crash");
var skippedLanding=Narration(landingIndex);effectCalls.Clear();
Call(narrationType,skippedLanding,"UpdateInput",Input(5));Write(skippedLanding,"HSCutsceneFrame",120);Call(narrationType,skippedLanding,"HSTickCutscene");
Check(effectCalls.Count==0,"Skip allowed a late landing sound");
var replayLanding=Narration(landingIndex);Write(replayLanding,"HSCutsceneFrame",119);Call(narrationType,replayLanding,"HSTickCutscene");
Check(effectCalls.Count==1,"Fresh intro did not reset the impact once guard");
Console.WriteLine("PASS native landing fade/black hold/crash once/one-second wake handoff, immediateSkip with no late sound, and fresh replay");
var natural=Narration(0);
var clockTrack=FormatterServices.GetUninitializedObject(TypeOf("Audio.NAudio.NAudioTrack"));
var clockPlayer=new ClockedWavePlayer();
Write(clockTrack,"_wavePlayer",clockPlayer);
var clockManager=FormatterServices.GetUninitializedObject(TypeOf("Audio.NAudio.NAudioMusicManager"));
Write(clockManager,"_trackActive",clockTrack);
Write(clockManager,"_trackActiveCue",Enum.ToObject(TypeOf("Audio.TrackCue"),200));
Static("Audio.AudioManager","_musicManager",clockManager);
for(int wait=0;wait<120;wait++)Call(narrationType,natural,"HSTickCutscene");
Check(Number(natural,"HSCutsceneFrame")==0,"Subtitle clock ran ahead while narration was still loading");
Write(clockTrack,"_isStarted",true);
clockPlayer.PositionBytes=192000*7+48000;
Call(narrationType,natural,"HSTickCutscene");
Check(Number(natural,"HSCutsceneFrame")==435,"Subtitle clock does not follow played audio samples");
clockPlayer.PositionBytes=192000*10;
Call(narrationType,natural,"HSTickCutscene");
Check(Number(natural,"HSCutsceneFrame")==600,"Skipped render frames changed audio/subtitle synchronization");
clockPlayer.PositionBytes=3200L*timing.scenes[0].frames;
Call(narrationType,natural,"HSTickCutscene");
Check(Number(natural,"HSCutscenePage")==1,"Played samples did not advance the first scheduled panel");
clockPlayer.PositionBytes=3200L*(timing.scenes[0].frames+300);
Call(narrationType,natural,"HSTickCutscene");
Check(Number(natural,"HSCutsceneFrame")==300,"Second panel subtitles did not subtract the continuous audio offset");
Static("Audio.AudioManager","_musicManager",musicRecorder.GetTransparentProxy());
Console.WriteLine("PASS narration startup waits and subtitles follow the hardware playback sample position");
natural=Narration(0);
var ticks=0;
while(!(bool)Call(narrationType,natural,"GetIsComplete") && ticks<effectiveIntroFrames+1) {
    Call(narrationType,natural,"HSTickCutscene");ticks++;
}
Check(ticks==effectiveIntroFrames && Number(natural,"HSCutscenePage")==lastIntroIndex && Number(natural,"State")==3,
    "Natural opening must finish all eight scenes at the exported effective handoff frame count");
var faded=Narration(0);
Write(faded,"HSCutsceneAssetsReady",true);
Call(narrationType,faded,"SetNarration",Enum.ToObject(Field(TypeOf("Scene.SceneNarration"),"_narrationID").FieldType,0));
Check(!(bool)Read(faded,"HSCutsceneAssetsReady"),"A new movie must reload art after manual mod switching clears the texture cache");
Check(Math.Abs((float)Call(narrationType,faded,"HSCutsceneBlackAlpha")-1f)<.001f,"First panel does not fade from black");
Write(faded,"HSCutsceneFrame",timing.opening.image_start_frame+timing.opening.image_fade_frames);
Check(Math.Abs((float)Call(narrationType,faded,"HSCutsceneBlackAlpha"))<.001f,"First image fade-in must finish after the title phase");
Write(faded,"HSCutsceneFrame",timing.scenes[0].frames-1);
Check((float)Call(narrationType,faded,"HSCutsceneBlackAlpha")>.95f,"Panel end must fade toward black within duration");
var fast=Narration(0);
Call(narrationType,fast,"UpdateInput",Input(4));
Check(Number(fast,"HSCutscenePage")==0,"Continue truncated unfinished narration");
audioCalls.Clear();
for(int index=0;index<welcomeIndex;index++) {
    Write(fast,"HSCutscenePage",index);
    Write(fast,"HSCutsceneFrame",timing.scenes[index].voice_end_frame);
    Call(narrationType,fast,"UpdateInput",Input(4));
    Check(Number(fast,"HSCutscenePage")==index && !(bool)Call(narrationType,fast,"GetIsComplete"),
        "Continue must not desynchronize the fixed continuous intro");
}
Check(!audioCalls.Any(),"Continue altered the continuous intro audio");
Call(narrationType,fast,"HSTickCutscene");
Check(!TipEnabled(fast,4),"Intro update re-enabled an unusable Continue prompt");
// Each automatic panel transition must leave the same music playback intact.
fast=Narration(0); audioCalls.Clear();
for(int index=0;index<lastIntroIndex;index++)Call(narrationType,fast,"HSAdvanceCutscene");
Check(Number(fast,"HSCutscenePage")==lastIntroIndex && !audioCalls.Any(),
    "A timed panel transition stopped or restarted the continuous intro audio");
var welcome=Narration(welcomeIndex);
audioCalls.Clear();
Call(narrationType,welcome,"HSPlayCutsceneTrack");
Check(audioCalls.Count>=4 && audioCalls[0]=="music:Stop:0" && audioCalls[1]=="ambience:Stop:0" &&
    audioCalls[2]=="music:Play:"+timing.scenes[welcomeIndex].cue && !audioCalls.Any(value=>value.StartsWith("ambience:Play:")),
    "Nan's voice-only track must start after immediate music and ambience stops, with no ambient layer: "+string.Join(", ",audioCalls));
Console.WriteLine("PASS native Nan handoff stops music and ambience before playing only the independent welcome voice track");
Write(welcome,"HSCutsceneFrame",timing.scenes[welcomeIndex].voice_end_frame);
Call(narrationType,welcome,"HSTickCutscene");
Check(TipEnabled(welcome,4),"Nan's welcome must offer Continue after its final spoken word");
Call(narrationType,welcome,"UpdateInput",Input(4));
Check((bool)Call(narrationType,welcome,"GetIsComplete"),"Nan's completed welcome did not honor Continue");
welcome=Narration(welcomeIndex);
for(int index=0;index<welcomeFrames;index++)Call(narrationType,welcome,"HSTickCutscene");
Check((bool)Call(narrationType,welcome,"GetIsComplete") && Number(welcome,"HSCutscenePage")==welcomeIndex,
    "Nan's welcome did not end independently at its exported duration");
Playing(false);
var vanilla=Create(narrationType);
Call(narrationType,vanilla,"SetNarration",Enum.ToObject(Field(TypeOf("Scene.SceneNarration"),"_narrationID").FieldType,0));
Call(narrationType,vanilla,"Setup");
Check(!(bool)Read(vanilla,"HSCutsceneActive") && Number(vanilla,"State")==3,
    "Stock narration behavior changed outside Hollow Star cutscenes");
Console.WriteLine("PASS native continuous"+(effectiveIntroFrames/60.0)+"-second timeline, fixed panels, immediate Skip, independent Nan greeting and stock fallback; total"+((effectiveIntroFrames+welcomeFrames)/60.0)+"seconds");
Console.WriteLine("PASS full SceneNarration.Setup preserves Nan's voice; intro panel transitions retain one uninterrupted cue200");

public sealed class CinematicTiming {public CinematicBeat[] scenes {get;set;} public CinematicOpening opening {get;set;}}
public sealed class CinematicOpening {
    public string text {get;set;}
    public int title_start_frame {get;set;}
    public int title_fade_in_frames {get;set;}
    public int title_hold_until_frame {get;set;}
    public int title_end_frame {get;set;}
    public int music_start_frame {get;set;}
    public int image_start_frame {get;set;}
    public int image_fade_frames {get;set;}
    public int voice_start_frame {get;set;}
}
public sealed class CinematicBeat {
    public int index {get;set;}
    public int image_index {get;set;}
    public int cue {get;set;}
    public int frames {get;set;}
    public int voice_end_frame {get;set;}
    public CinematicCue[] cues {get;set;}
}
public sealed class ClockedWavePlayer : NAudio.Wave.IWavePlayer, NAudio.Wave.IWavePosition {
    public long PositionBytes;
    public long GetPosition(){return PositionBytes;}
    public NAudio.Wave.WaveFormat OutputWaveFormat {get{return new NAudio.Wave.WaveFormat(48000,16,2);}}
    public NAudio.Wave.PlaybackState PlaybackState {get{return NAudio.Wave.PlaybackState.Playing;}}
    public float Volume {get;set;}
    public event EventHandler<NAudio.Wave.StoppedEventArgs> PlaybackStopped {add{} remove{}}
    public void Play(){} public void Stop(){} public void Pause(){} public void Dispose(){}
    public void Init(NAudio.Wave.IWaveProvider provider){}
}
public sealed class CinematicCue {
    public int start_frame {get;set;}
    public int end_frame {get;set;}
    public string text {get;set;}
}
public sealed class AudioRecorder : System.Runtime.Remoting.Proxies.RealProxy {
    readonly string channel;
    readonly List<string> calls;
    public AudioRecorder(Type type,string channel,List<string> calls):base(type) {this.channel=channel;this.calls=calls;}
    public override System.Runtime.Remoting.Messaging.IMessage Invoke(System.Runtime.Remoting.Messaging.IMessage message) {
        var call=(System.Runtime.Remoting.Messaging.IMethodCallMessage)message;
        var method=(MethodInfo)call.MethodBase;
        if(method.Name=="Stop" || method.Name=="Play")calls.Add(channel+":"+method.Name+":"+(method.Name=="Play"?Convert.ToInt32(call.Args[0]).ToString():Convert.ToString(call.Args[0],System.Globalization.CultureInfo.InvariantCulture)));
        object result=method.ReturnType==typeof(void)?null:method.ReturnType.IsValueType?Activator.CreateInstance(method.ReturnType):null;
        return new System.Runtime.Remoting.Messaging.ReturnMessage(result,null,0,call.LogicalCallContext,call);
    }
}
