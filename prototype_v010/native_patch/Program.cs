using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

// An isolated private-test patch for the inspected Crystal Project build.
// It adds a serialized hero bank, a ghost start, and first-hero selection.
// Native gameplay and save compatibility still require in-game verification.
if (args.Length != 4)
    throw new ArgumentException("Usage: HollowStar.Patcher <owned Crystal Project.exe> <different output path> <canonical roster.json> <encounter grid>");
var input = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
var canonPath = Path.GetFullPath(args[2]);
if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Input overwrite prohibited");
const string expected = "bd1ad18037edaa96250c52446e83c4cbc44cff0e833edbeaf570ed328748cff4";
var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input))).ToLowerInvariant();
if (hash != expected) throw new InvalidOperationException($"Unsupported game assembly SHA256 {hash}");
using var canonDoc = JsonDocument.Parse(File.ReadAllBytes(canonPath));
var heroNames = new string[24];
var heroGenderIds = new int[24];
var seenHeroIds = new bool[24];
foreach (var row in canonDoc.RootElement.EnumerateArray())
{
    var id = row.GetProperty("job_id").GetInt32();
    if (id < 0 || id >= 24 || seenHeroIds[id])
        throw new InvalidOperationException("Canonical roster has duplicate or invalid job ID");
    seenHeroIds[id] = true;
    var canonicalName = row.GetProperty("name").GetString() ??
        throw new InvalidOperationException("Canonical hero name absent");
    if (string.IsNullOrWhiteSpace(canonicalName) || canonicalName != canonicalName.Trim() || canonicalName.Contains(' '))
        throw new InvalidOperationException("Canonical hero name must be one first name");
    heroNames[id] = canonicalName;
    var genderId = row.GetProperty("gender_id").GetInt32();
    if (genderId is not (0 or 1))
        throw new InvalidOperationException("Canonical hero gender ID invalid");
    heroGenderIds[id] = genderId;
}
if (seenHeroIds.Any(seen => !seen))
    throw new InvalidOperationException("Canonical roster must contain all 24 job IDs");
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(input)!);
var assembly = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { AssemblyResolver = resolver });
if (assembly.Name.Version?.ToString() != "1.7.0.1" || assembly.MainModule.Architecture != TargetArchitecture.AMD64)
    throw new InvalidOperationException("Unsupported CLR build");
var module = assembly.MainModule;
if (Environment.GetEnvironmentVariable("HS_INSPECT_METHODS") is { Length: > 0 } inspect)
{
    foreach (var name in inspect.Split(',', StringSplitOptions.RemoveEmptyEntries))
    {
        if (name.StartsWith("CALLERS:", StringComparison.OrdinalIgnoreCase))
        {
            var target = name[8..];
            foreach (var owner in module.Types.SelectMany(t => t.Methods).Where(m => m.HasBody))
                if (owner.Body.Instructions.Any(i => i.Operand is MethodReference called &&
                    called.FullName.Contains(target, StringComparison.OrdinalIgnoreCase)))
                    Console.WriteLine(owner.FullName);
            continue;
        }
        var methods = module.Types.SelectMany(t => t.Methods)
            .Where(m => m.FullName.Contains(name, StringComparison.OrdinalIgnoreCase));
        foreach (var method in methods)
        {
            Console.WriteLine(method.FullName);
            if (method.HasBody)
                foreach (var instruction in method.Body.Instructions)
                    Console.WriteLine($"  {instruction}");
        }
    }
    return;
}
var party = module.GetType("Sang.PartyData.Party") ?? throw new InvalidOperationException("Party type absent");
var member = module.GetType("Sang.Battle.BattlerMember") ?? throw new InvalidOperationException("BattlerMember type absent");
if (party.Fields.Any(f => f.Name.StartsWith("HS", StringComparison.Ordinal)))
    throw new InvalidOperationException("Hollow Star fields already present");
var jsonProperty = party.Fields.Single(f => f.Name == "History").CustomAttributes
    .Single(a => a.AttributeType.Name == "JsonPropertyAttribute");
FieldDefinition AddField(string name, TypeReference type)
{
    var field = new FieldDefinition(name, FieldAttributes.Public, type);
    field.CustomAttributes.Add(new CustomAttribute(module.ImportReference(jsonProperty.Constructor)));
    party.Fields.Add(field);
    return field;
}
var bank = AddField("HSRosterMembers", new ArrayType(member));
var active = AddField("HSActiveHeroIds", new ArrayType(module.TypeSystem.Int32));
var recruited = AddField("HSRecruited", new ArrayType(module.TypeSystem.Boolean));
var origin = AddField("HSOriginHeroId", module.TypeSystem.Int32);
var leader = AddField("HSLeaderHeroId", module.TypeSystem.Int32);
var members = party.Fields.Single(f => f.Name == "Members");
var battlerBase = member.BaseType.Resolve() ?? throw new InvalidOperationException("BattlerBase absent");
var memberId = battlerBase.Fields.Single(f => f.Name == "ID");
var isPresent = battlerBase.Fields.Single(f => f.Name == "IsPresent");
var memberName = battlerBase.Fields.Single(f => f.Name == "Name");
var swap = new MethodDefinition("HSSwapHero", MethodAttributes.Public | MethodAttributes.HideBySig,
    module.TypeSystem.Boolean);
swap.Parameters.Add(new ParameterDefinition("heroId", ParameterAttributes.None, module.TypeSystem.Int32));
swap.Parameters.Add(new ParameterDefinition("slot", ParameterAttributes.None, module.TypeSystem.Int32));
swap.Body.InitLocals = true;
swap.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // outgoing ID
swap.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // scan index
party.Methods.Add(swap);
var il = swap.Body.GetILProcessor();
var fail = Instruction.Create(OpCodes.Ldc_I4_0);
var loop = Instruction.Create(OpCodes.Ldloc_1);
var skip = Instruction.Create(OpCodes.Nop);
var afterLoop = Instruction.Create(OpCodes.Nop);
var afterLeader = Instruction.Create(OpCodes.Nop);
void CheckArray(FieldReference f, int count, bool legacyRosterLength = false)
{
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, f); il.Emit(OpCodes.Brfalse, fail);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, f); il.Emit(OpCodes.Ldlen); il.Emit(OpCodes.Conv_I4);
    il.Emit(OpCodes.Ldc_I4, count); il.Emit(legacyRosterLength ? OpCodes.Blt_Un : OpCodes.Bne_Un, fail);
}
CheckArray(bank, PlayerRosterPatch.PlayerId, legacyRosterLength: true);
CheckArray(active, 4);
CheckArray(recruited, PlayerRosterPatch.PlayerId, legacyRosterLength: true);
CheckArray(members, 4);
il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Blt, fail);
foreach (var field in new[] { bank, recruited })
{
    il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field);
    il.Emit(OpCodes.Ldlen); il.Emit(OpCodes.Conv_I4); il.Emit(OpCodes.Bge_Un, fail);
}
il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Blt, fail);
il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldc_I4_4); il.Emit(OpCodes.Bge, fail);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, recruited); il.Emit(OpCodes.Ldarg_1);
il.Emit(OpCodes.Ldelem_U1); il.Emit(OpCodes.Brfalse, fail);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, bank); il.Emit(OpCodes.Ldarg_1);
il.Emit(OpCodes.Ldelem_Ref); il.Emit(OpCodes.Brfalse, fail);
il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Stloc_1);
il.Emit(OpCodes.Br, loop);
var scan = Instruction.Create(OpCodes.Ldloc_1);
il.Append(scan); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Beq, skip);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, active); il.Emit(OpCodes.Ldloc_1);
il.Emit(OpCodes.Ldelem_I4); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Beq, fail);
il.Append(skip);
il.Emit(OpCodes.Ldloc_1); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc_1);
il.Append(loop); il.Emit(OpCodes.Ldc_I4_4); il.Emit(OpCodes.Blt, scan);
il.Append(afterLoop);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, active); il.Emit(OpCodes.Ldarg_2);
il.Emit(OpCodes.Ldelem_I4); il.Emit(OpCodes.Stloc_0);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, members); il.Emit(OpCodes.Ldarg_2);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, bank); il.Emit(OpCodes.Ldarg_1);
il.Emit(OpCodes.Ldelem_Ref); il.Emit(OpCodes.Stelem_Ref);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, members); il.Emit(OpCodes.Ldarg_2);
il.Emit(OpCodes.Ldelem_Ref); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Stfld, memberId);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, members); il.Emit(OpCodes.Ldarg_2);
il.Emit(OpCodes.Ldelem_Ref); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Stfld, isPresent);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, active); il.Emit(OpCodes.Ldarg_2);
il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stelem_I4);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, leader); il.Emit(OpCodes.Ldloc_0);
il.Emit(OpCodes.Bne_Un, afterLeader);
il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, leader);
il.Append(afterLeader);
il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ret);
il.Append(fail); il.Emit(OpCodes.Ret);

var removeHero = new MethodDefinition("HSRemoveHero",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
removeHero.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
removeHero.Body.InitLocals = true;
removeHero.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // scan
removeHero.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // outgoing
party.Methods.Add(removeHero);
var removeIl = removeHero.Body.GetILProcessor();
var removeFail = Instruction.Create(OpCodes.Ldc_I4_0);
var removeFoundOther = Instruction.Create(OpCodes.Nop);
var removeScanNext = Instruction.Create(OpCodes.Ldloc_0);
var removeScanCheck = Instruction.Create(OpCodes.Ldloc_0);
var removeLeaderDone = Instruction.Create(OpCodes.Nop);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldfld, active); removeIl.Emit(OpCodes.Brfalse, removeFail);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldfld, members); removeIl.Emit(OpCodes.Brfalse, removeFail);
removeIl.Emit(OpCodes.Ldarg_1); removeIl.Emit(OpCodes.Ldc_I4_0); removeIl.Emit(OpCodes.Blt, removeFail);
removeIl.Emit(OpCodes.Ldarg_1); removeIl.Emit(OpCodes.Ldc_I4_4); removeIl.Emit(OpCodes.Bge, removeFail);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldfld, active);
removeIl.Emit(OpCodes.Ldarg_1); removeIl.Emit(OpCodes.Ldelem_I4); removeIl.Emit(OpCodes.Stloc_1);
removeIl.Emit(OpCodes.Ldloc_1); removeIl.Emit(OpCodes.Ldc_I4_0); removeIl.Emit(OpCodes.Blt, removeFail);
removeIl.Emit(OpCodes.Ldc_I4_0); removeIl.Emit(OpCodes.Stloc_0); removeIl.Emit(OpCodes.Br, removeScanCheck);
var removeScan = Instruction.Create(OpCodes.Ldloc_0);
removeIl.Append(removeScan); removeIl.Emit(OpCodes.Ldarg_1); removeIl.Emit(OpCodes.Beq, removeScanNext);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldfld, active);
removeIl.Emit(OpCodes.Ldloc_0); removeIl.Emit(OpCodes.Ldelem_I4);
removeIl.Emit(OpCodes.Ldc_I4_0); removeIl.Emit(OpCodes.Bge, removeFoundOther);
removeIl.Append(removeScanNext); removeIl.Emit(OpCodes.Ldc_I4_1);
removeIl.Emit(OpCodes.Add); removeIl.Emit(OpCodes.Stloc_0);
removeIl.Append(removeScanCheck); removeIl.Emit(OpCodes.Ldc_I4_4);
removeIl.Emit(OpCodes.Blt, removeScan);
removeIl.Emit(OpCodes.Br, removeFail);
removeIl.Append(removeFoundOther);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldfld, members);
removeIl.Emit(OpCodes.Ldarg_1); removeIl.Emit(OpCodes.Ldelem_Ref);
removeIl.Emit(OpCodes.Ldc_I4_0); removeIl.Emit(OpCodes.Stfld, isPresent);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldfld, active);
removeIl.Emit(OpCodes.Ldarg_1); removeIl.Emit(OpCodes.Ldc_I4_M1); removeIl.Emit(OpCodes.Stelem_I4);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldfld, leader);
removeIl.Emit(OpCodes.Ldloc_1); removeIl.Emit(OpCodes.Bne_Un, removeLeaderDone);
removeIl.Emit(OpCodes.Ldarg_0); removeIl.Emit(OpCodes.Ldarg_0);
removeIl.Emit(OpCodes.Ldfld, active); removeIl.Emit(OpCodes.Ldloc_0);
removeIl.Emit(OpCodes.Ldelem_I4); removeIl.Emit(OpCodes.Stfld, leader);
removeIl.Append(removeLeaderDone); removeIl.Emit(OpCodes.Ldc_I4_1); removeIl.Emit(OpCodes.Ret);
removeIl.Append(removeFail); removeIl.Emit(OpCodes.Ret);

var setLeader = new MethodDefinition("HSSetLeader",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
setLeader.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
party.Methods.Add(setLeader);
var leadIl = setLeader.Body.GetILProcessor();
var leadFail = Instruction.Create(OpCodes.Ldc_I4_0);
leadIl.Emit(OpCodes.Ldarg_0); leadIl.Emit(OpCodes.Ldfld, active); leadIl.Emit(OpCodes.Brfalse, leadFail);
leadIl.Emit(OpCodes.Ldarg_0); leadIl.Emit(OpCodes.Ldfld, members); leadIl.Emit(OpCodes.Brfalse, leadFail);
leadIl.Emit(OpCodes.Ldarg_1); leadIl.Emit(OpCodes.Ldc_I4_0); leadIl.Emit(OpCodes.Blt, leadFail);
leadIl.Emit(OpCodes.Ldarg_1); leadIl.Emit(OpCodes.Ldc_I4_4); leadIl.Emit(OpCodes.Bge, leadFail);
leadIl.Emit(OpCodes.Ldarg_0); leadIl.Emit(OpCodes.Ldfld, active);
leadIl.Emit(OpCodes.Ldarg_1); leadIl.Emit(OpCodes.Ldelem_I4);
leadIl.Emit(OpCodes.Ldc_I4_0); leadIl.Emit(OpCodes.Blt, leadFail);
leadIl.Emit(OpCodes.Ldarg_0); leadIl.Emit(OpCodes.Ldfld, members);
leadIl.Emit(OpCodes.Ldarg_1); leadIl.Emit(OpCodes.Ldelem_Ref);
leadIl.Emit(OpCodes.Brfalse, leadFail);
leadIl.Emit(OpCodes.Ldarg_0); leadIl.Emit(OpCodes.Ldfld, members);
leadIl.Emit(OpCodes.Ldarg_1); leadIl.Emit(OpCodes.Ldelem_Ref);
leadIl.Emit(OpCodes.Ldfld, isPresent); leadIl.Emit(OpCodes.Brfalse, leadFail);
leadIl.Emit(OpCodes.Ldarg_0); leadIl.Emit(OpCodes.Ldarg_0);
leadIl.Emit(OpCodes.Ldfld, active); leadIl.Emit(OpCodes.Ldarg_1);
leadIl.Emit(OpCodes.Ldelem_I4); leadIl.Emit(OpCodes.Stfld, leader);
leadIl.Emit(OpCodes.Ldc_I4_1); leadIl.Emit(OpCodes.Ret);
leadIl.Append(leadFail); leadIl.Emit(OpCodes.Ret);

// Keep battle slots fixed while cycling the visible field leader.
var cycleLeader = new MethodDefinition("HSCycleFieldLeader",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
cycleLeader.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
cycleLeader.Body.InitLocals = true;
cycleLeader.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // current slot
cycleLeader.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // scan count
cycleLeader.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // candidate slot
party.Methods.Add(cycleLeader);
var cycleIl = cycleLeader.Body.GetILProcessor();
var cycleFail = Instruction.Create(OpCodes.Ldc_I4_0);
var cycleInit = Instruction.Create(OpCodes.Nop);
var cycleFind = Instruction.Create(OpCodes.Ldloc_1);
var cycleFindNext = Instruction.Create(OpCodes.Ldloc_1);
var cycleSearch = Instruction.Create(OpCodes.Nop);
var cycleCandidate = Instruction.Create(OpCodes.Nop);
var cycleCandidateNext = Instruction.Create(OpCodes.Ldloc_1);
cycleIl.Emit(OpCodes.Ldarg_0); cycleIl.Emit(OpCodes.Ldfld, active); cycleIl.Emit(OpCodes.Brfalse, cycleFail);
cycleIl.Emit(OpCodes.Ldarg_0); cycleIl.Emit(OpCodes.Ldfld, members); cycleIl.Emit(OpCodes.Brfalse, cycleFail);
cycleIl.Emit(OpCodes.Ldarg_1); cycleIl.Emit(OpCodes.Ldc_I4_1); cycleIl.Emit(OpCodes.Beq, cycleInit);
cycleIl.Emit(OpCodes.Ldarg_1); cycleIl.Emit(OpCodes.Ldc_I4_M1); cycleIl.Emit(OpCodes.Bne_Un, cycleFail);
cycleIl.Append(cycleInit);
cycleIl.Emit(OpCodes.Ldc_I4_0); cycleIl.Emit(OpCodes.Stloc_0);
cycleIl.Emit(OpCodes.Ldc_I4_0); cycleIl.Emit(OpCodes.Stloc_1);
cycleIl.Append(cycleFind);
cycleIl.Emit(OpCodes.Ldc_I4_4); cycleIl.Emit(OpCodes.Bge, cycleSearch);
cycleIl.Emit(OpCodes.Ldarg_0); cycleIl.Emit(OpCodes.Ldfld, active); cycleIl.Emit(OpCodes.Ldloc_1);
cycleIl.Emit(OpCodes.Ldelem_I4); cycleIl.Emit(OpCodes.Ldarg_0); cycleIl.Emit(OpCodes.Ldfld, leader);
cycleIl.Emit(OpCodes.Bne_Un, cycleFindNext);
cycleIl.Emit(OpCodes.Ldloc_1); cycleIl.Emit(OpCodes.Stloc_0);
cycleIl.Append(cycleFindNext); cycleIl.Emit(OpCodes.Ldc_I4_1); cycleIl.Emit(OpCodes.Add);
cycleIl.Emit(OpCodes.Stloc_1); cycleIl.Emit(OpCodes.Br, cycleFind);
cycleIl.Append(cycleSearch); cycleIl.Emit(OpCodes.Ldc_I4_1); cycleIl.Emit(OpCodes.Stloc_1);
cycleIl.Append(cycleCandidateNext); cycleIl.Emit(OpCodes.Ldc_I4_4); cycleIl.Emit(OpCodes.Bge, cycleFail);
cycleIl.Emit(OpCodes.Ldloc_0); cycleIl.Emit(OpCodes.Ldarg_1); cycleIl.Emit(OpCodes.Add);
cycleIl.Emit(OpCodes.Ldc_I4_4); cycleIl.Emit(OpCodes.Add);
cycleIl.Emit(OpCodes.Ldc_I4_4); cycleIl.Emit(OpCodes.Rem); cycleIl.Emit(OpCodes.Stloc_2);
cycleIl.Emit(OpCodes.Ldarg_0); cycleIl.Emit(OpCodes.Ldfld, active); cycleIl.Emit(OpCodes.Ldloc_2);
cycleIl.Emit(OpCodes.Ldelem_I4); cycleIl.Emit(OpCodes.Ldc_I4_0); cycleIl.Emit(OpCodes.Blt, cycleCandidate);
cycleIl.Emit(OpCodes.Ldarg_0); cycleIl.Emit(OpCodes.Ldfld, members); cycleIl.Emit(OpCodes.Ldloc_2);
cycleIl.Emit(OpCodes.Ldelem_Ref); cycleIl.Emit(OpCodes.Brfalse, cycleCandidate);
cycleIl.Emit(OpCodes.Ldarg_0); cycleIl.Emit(OpCodes.Ldloc_2);
cycleIl.Emit(OpCodes.Call, setLeader); cycleIl.Emit(OpCodes.Ret);
cycleIl.Append(cycleCandidate); cycleIl.Emit(OpCodes.Ldloc_0);
cycleIl.Emit(OpCodes.Ldarg_1); cycleIl.Emit(OpCodes.Add); cycleIl.Emit(OpCodes.Stloc_0);
cycleIl.Emit(OpCodes.Ldloc_1); cycleIl.Emit(OpCodes.Ldc_I4_1); cycleIl.Emit(OpCodes.Add);
cycleIl.Emit(OpCodes.Stloc_1); cycleIl.Emit(OpCodes.Br, cycleCandidateNext);
cycleIl.Append(cycleFail); cycleIl.Emit(OpCodes.Ret);

// The Hall is a separate world asset. Select it only for a save or New Game
// whose mod list actually contains The Hollow Star. The unmodified field.dat
// remains in the private copy for games with the mod unchecked.
var zcache = module.GetType("Sang.Voxel.ZCache") ?? throw new InvalidOperationException("ZCache absent");
var services = module.GetType("Sang.SangServices") ?? throw new InvalidOperationException("SangServices absent");
var modHeader = module.GetType("Sang.SangData.SangModHeader") ?? throw new InvalidOperationException("SangModHeader absent");
var modsCollection = module.GetType("Sang.PartyData.ModsCollection") ?? throw new InvalidOperationException("ModsCollection absent");
var fieldScene = module.GetType("Sang.Field.VoxelField") ?? throw new InvalidOperationException("VoxelField absent");
var worldName = zcache.Fields.Single(f => f.Name == "_worldName");
var cachedZip = zcache.Fields.Single(f => f.Name == "_cachedZipFile");
var instances = zcache.Fields.Single(f => f.Name == "Inst");
var servicesParty = services.Fields.Single(f => f.Name == "Party");

// These windows are constructed before the hero bank replaces the stock
// party objects. Battle setup calls ClearSavedMenuPos before the first turn.
// Rebind its object-to-slot lookup while clearing the previous battle's cursor.
foreach (var windowName in new[] { "WindowBattleCommand", "WindowBattleAbilitySelect" })
{
    var window = module.GetType($"Sang.Window.Battle.Command.{windowName}")!;
    var index = window.Fields.Single(f => f.Name == "_savedMemberMenuPosIndex");
    var previous = window.Fields.Single(f => f.Name == "_previousMember");
    var add = window.Methods.Single(m => m.Name == ".ctor").Body.Instructions
        .Select(i => i.Operand)
        .OfType<MethodReference>()
        .Single(m => m.Name == "Add" && m.DeclaringType.FullName == index.FieldType.FullName);
    var clear = new MethodReference("Clear", module.TypeSystem.Void, add.DeclaringType) { HasThis = true };
    var reset = window.Methods.Single(m => m.Name == "ClearSavedMenuPos");
    var exit = reset.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
    var slot = new VariableDefinition(module.TypeSystem.Int32);
    reset.Body.Variables.Add(slot);
    var body = reset.Body.GetILProcessor();
    void Insert(Instruction instruction) => body.InsertBefore(exit, instruction);
    var rebindSlot = Instruction.Create(OpCodes.Ldarg_0);
    Insert(Instruction.Create(OpCodes.Ldarg_0));
    Insert(Instruction.Create(OpCodes.Ldnull));
    Insert(Instruction.Create(OpCodes.Stfld, previous));
    Insert(Instruction.Create(OpCodes.Ldarg_0));
    Insert(Instruction.Create(OpCodes.Ldfld, index));
    Insert(Instruction.Create(OpCodes.Callvirt, clear));
    Insert(Instruction.Create(OpCodes.Ldc_I4_0));
    Insert(Instruction.Create(OpCodes.Stloc, slot));
    Insert(rebindSlot);
    Insert(Instruction.Create(OpCodes.Ldfld, index));
    Insert(Instruction.Create(OpCodes.Ldsfld, servicesParty));
    Insert(Instruction.Create(OpCodes.Ldfld, members));
    Insert(Instruction.Create(OpCodes.Ldloc, slot));
    Insert(Instruction.Create(OpCodes.Ldelem_Ref));
    Insert(Instruction.Create(OpCodes.Callvirt, add));
    Insert(Instruction.Create(OpCodes.Ldloc, slot));
    Insert(Instruction.Create(OpCodes.Ldc_I4_1));
    Insert(Instruction.Create(OpCodes.Add));
    Insert(Instruction.Create(OpCodes.Stloc, slot));
    Insert(Instruction.Create(OpCodes.Ldloc, slot));
    Insert(Instruction.Create(OpCodes.Ldc_I4_4));
    Insert(Instruction.Create(OpCodes.Blt, rebindSlot));
}

var playerType = module.GetType("Sang.Field.Player") ?? throw new InvalidOperationException("Player type absent");
var playerTexture = playerType.Methods.Single(m => m.Name == "GetActorTexture" && m.Parameters.Count == 0);
var cacheTexture = module.GetType("Sang.Gfx.Cache")!.Methods.Single(m => m.Name == "Texture" && m.Parameters.Count == 1);
var textureIl = playerTexture.Body.GetILProcessor();
var normalTexture = playerTexture.Body.Instructions[0];
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Ldsfld, servicesParty));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Brfalse, normalTexture));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Ldsfld, servicesParty));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Ldfld, origin));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Ldc_I4_M1));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Bne_Un, normalTexture));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Ldstr, "Actor/Effect_Sparkle"));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Call, cacheTexture));
textureIl.InsertBefore(normalTexture, Instruction.Create(OpCodes.Ret));
var partyMods = party.Fields.Single(f => f.Name == "Mods");
var headerId = modHeader.Fields.Single(f => f.Name == "ID");
var getMods = modsCollection.Methods.Single(m => m.Name == "GetModsList");
var tryLoad = zcache.Methods.Single(m => m.Name == "TryLoadBinary");
var core = module.AssemblyReferences.Single(r => r.Name == "mscorlib");
var ilistType = new TypeReference("System.Collections", "IList", module, core);
var icollectionType = new TypeReference("System.Collections", "ICollection", module, core);
var disposableType = new TypeReference("System", "IDisposable", module, core);
var invalidDataType = new TypeReference("System", "InvalidOperationException", module, core);
var getItem = new MethodReference("get_Item", module.TypeSystem.Object, ilistType) { HasThis = true };
getItem.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
var getCount = new MethodReference("get_Count", module.TypeSystem.Int32, icollectionType) { HasThis = true };
var dispose = new MethodReference("Dispose", module.TypeSystem.Void, disposableType) { HasThis = true };
var equals = new MethodReference("op_Equality", module.TypeSystem.Boolean, module.TypeSystem.String);
equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var invalidDataCtor = new MethodReference(".ctor", module.TypeSystem.Void, invalidDataType) { HasThis = true };
invalidDataCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var selectWorld = new MethodDefinition("HSSelectFieldWorld",
    MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
selectWorld.Body.InitLocals = true;
selectWorld.Body.Variables.Add(new VariableDefinition(zcache));
selectWorld.Body.Variables.Add(new VariableDefinition(ilistType));
selectWorld.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
zcache.Methods.Add(selectWorld);
var choose = selectWorld.Body.GetILProcessor();
var doneScan = Instruction.Create(OpCodes.Nop);
var scanNext = Instruction.Create(OpCodes.Nop);
var scanCheck = Instruction.Create(OpCodes.Nop);
var reload = Instruction.Create(OpCodes.Nop);
var noCache = Instruction.Create(OpCodes.Nop);
var success = Instruction.Create(OpCodes.Ret);
choose.Emit(OpCodes.Ldsfld, instances); choose.Emit(OpCodes.Ldc_I4_0); choose.Emit(OpCodes.Ldelem_Ref); choose.Emit(OpCodes.Stloc_0);
choose.Emit(OpCodes.Ldloc_0); choose.Emit(OpCodes.Ldstr, "field"); choose.Emit(OpCodes.Stfld, worldName);
choose.Emit(OpCodes.Ldsfld, servicesParty); choose.Emit(OpCodes.Brfalse, doneScan);
choose.Emit(OpCodes.Ldsfld, servicesParty); choose.Emit(OpCodes.Ldfld, partyMods); choose.Emit(OpCodes.Brfalse, doneScan);
choose.Emit(OpCodes.Ldsfld, servicesParty); choose.Emit(OpCodes.Ldfld, partyMods);
choose.Emit(OpCodes.Callvirt, getMods);
choose.Emit(OpCodes.Castclass, ilistType);
choose.Emit(OpCodes.Stloc_1);
choose.Emit(OpCodes.Ldc_I4_0); choose.Emit(OpCodes.Stloc_2); choose.Emit(OpCodes.Br, scanCheck);
var scanStart = Instruction.Create(OpCodes.Ldloc_1);
choose.Append(scanStart); choose.Emit(OpCodes.Ldloc_2);
choose.Emit(OpCodes.Callvirt, getItem);
choose.Emit(OpCodes.Castclass, modHeader); choose.Emit(OpCodes.Ldfld, headerId);
choose.Emit(OpCodes.Ldstr, "c9ae41e4-b58e-4979-a186-5e6bf667e4ac");
choose.Emit(OpCodes.Call, equals);
choose.Emit(OpCodes.Brfalse, scanNext);
choose.Emit(OpCodes.Ldloc_0); choose.Emit(OpCodes.Ldstr, "hollowstar"); choose.Emit(OpCodes.Stfld, worldName);
choose.Emit(OpCodes.Br, doneScan);
choose.Append(scanNext); choose.Emit(OpCodes.Ldloc_2); choose.Emit(OpCodes.Ldc_I4_1); choose.Emit(OpCodes.Add); choose.Emit(OpCodes.Stloc_2);
choose.Append(scanCheck); choose.Emit(OpCodes.Ldloc_2); choose.Emit(OpCodes.Ldloc_1);
choose.Emit(OpCodes.Callvirt, getCount);
choose.Emit(OpCodes.Blt, scanStart);
choose.Append(doneScan);
choose.Emit(OpCodes.Ldloc_0); choose.Emit(OpCodes.Ldfld, cachedZip); choose.Emit(OpCodes.Brfalse, noCache);
choose.Emit(OpCodes.Ldloc_0); choose.Emit(OpCodes.Ldfld, cachedZip);
choose.Emit(OpCodes.Callvirt, dispose);
choose.Emit(OpCodes.Ldloc_0); choose.Emit(OpCodes.Ldnull); choose.Emit(OpCodes.Stfld, cachedZip);
choose.Append(noCache);
choose.Emit(OpCodes.Ldloc_0); choose.Emit(OpCodes.Callvirt, tryLoad); choose.Emit(OpCodes.Brtrue, success);
choose.Emit(OpCodes.Ldstr, "Hollow Star field world could not be loaded");
choose.Emit(OpCodes.Newobj, invalidDataCtor);
choose.Emit(OpCodes.Throw); choose.Append(success);
var setupField = fieldScene.Methods.Single(m => m.Name == "SetupAsync");
var applyPatches = module.GetType("Sang.SangData.SangDataManager")!.Methods.Single(m => m.Name == "ApplyPatches");
var applyCall = setupField.Body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference m && m.Resolve() == applyPatches);
setupField.Body.GetILProcessor().InsertAfter(applyCall, Instruction.Create(OpCodes.Call, selectWorld));

// A new Hollow Star game starts with a temporary visible placeholder and no
// combatants. The placeholder is never entered into the persistent hero bank.
// The fixed four-element native array remains intact for engine compatibility.
var isEnabled = new MethodDefinition("HSIsEnabled",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
isEnabled.Body.InitLocals = true;
isEnabled.Body.Variables.Add(new VariableDefinition(ilistType));
isEnabled.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
party.Methods.Add(isEnabled);
var enabledIl = isEnabled.Body.GetILProcessor();
var enabledNo = Instruction.Create(OpCodes.Ldc_I4_0);
var enabledYes = Instruction.Create(OpCodes.Ldc_I4_1);
var enabledCheck = Instruction.Create(OpCodes.Ldloc_1);
var enabledNext = Instruction.Create(OpCodes.Nop);
enabledIl.Emit(OpCodes.Ldarg_0); enabledIl.Emit(OpCodes.Ldfld, partyMods); enabledIl.Emit(OpCodes.Brfalse, enabledNo);
enabledIl.Emit(OpCodes.Ldarg_0); enabledIl.Emit(OpCodes.Ldfld, partyMods); enabledIl.Emit(OpCodes.Callvirt, getMods);
enabledIl.Emit(OpCodes.Castclass, ilistType); enabledIl.Emit(OpCodes.Stloc_0);
enabledIl.Emit(OpCodes.Ldc_I4_0); enabledIl.Emit(OpCodes.Stloc_1); enabledIl.Emit(OpCodes.Br, enabledCheck);
var enabledScan = Instruction.Create(OpCodes.Ldloc_0);
enabledIl.Append(enabledScan); enabledIl.Emit(OpCodes.Ldloc_1); enabledIl.Emit(OpCodes.Callvirt, getItem);
enabledIl.Emit(OpCodes.Castclass, modHeader); enabledIl.Emit(OpCodes.Ldfld, headerId);
enabledIl.Emit(OpCodes.Ldstr, "c9ae41e4-b58e-4979-a186-5e6bf667e4ac"); enabledIl.Emit(OpCodes.Call, equals);
enabledIl.Emit(OpCodes.Brtrue, enabledYes);
enabledIl.Append(enabledNext); enabledIl.Emit(OpCodes.Ldloc_1); enabledIl.Emit(OpCodes.Ldc_I4_1);
enabledIl.Emit(OpCodes.Add); enabledIl.Emit(OpCodes.Stloc_1);
enabledIl.Append(enabledCheck); enabledIl.Emit(OpCodes.Ldloc_0); enabledIl.Emit(OpCodes.Callvirt, getCount);
enabledIl.Emit(OpCodes.Blt, enabledScan);
enabledIl.Append(enabledNo); enabledIl.Emit(OpCodes.Ret);
enabledIl.Append(enabledYes); enabledIl.Emit(OpCodes.Ret);

// This campaign reserves the second native accessory row for its boss relics.
var nativeEquipment = module.GetType("Sang.SangData.SangEquipment")!;
var relicMarker = nativeEquipment.Fields.Single(f => f.Name == "Comments");
var isRelic = new MethodDefinition("HSIsArchdemonRelic",
    MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
isRelic.Parameters.Add(new ParameterDefinition("equipment", ParameterAttributes.None, nativeEquipment));
member.Methods.Add(isRelic);
var relicIL = isRelic.Body.GetILProcessor();
var noRelic = Instruction.Create(OpCodes.Ldc_I4_0);
relicIL.Emit(OpCodes.Ldarg_0); relicIL.Emit(OpCodes.Brfalse, noRelic);
relicIL.Emit(OpCodes.Ldarg_0); relicIL.Emit(OpCodes.Ldfld, relicMarker);
relicIL.Emit(OpCodes.Ldstr, "Hollow Star Archdemon relic"); relicIL.Emit(OpCodes.Call, equals);
relicIL.Emit(OpCodes.Ret);
relicIL.Append(noRelic); relicIL.Emit(OpCodes.Ret);

void InsertPrefix(MethodDefinition method, params Instruction[] instructions)
{
    var methodIL = method.Body.GetILProcessor();
    var first = method.Body.Instructions[0];
    foreach (var instruction in instructions)
        methodIL.InsertBefore(first, instruction);
}

var canEquipRelic = member.Methods.Single(m => m.Name == "CanEquip_Selectable");
var stockEquipCheck = canEquipRelic.Body.Instructions[0];
var checkRelicSlot = Instruction.Create(OpCodes.Ldarg_1);
InsertPrefix(canEquipRelic,
    Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Brfalse, stockEquipCheck),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Brfalse, stockEquipCheck),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Callvirt, isEnabled),
    Instruction.Create(OpCodes.Brfalse, stockEquipCheck),
    Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldc_I4_5),
    Instruction.Create(OpCodes.Beq, checkRelicSlot),
    Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Call, isRelic),
    Instruction.Create(OpCodes.Brfalse, stockEquipCheck),
    checkRelicSlot, Instruction.Create(OpCodes.Ldc_I4_5), Instruction.Create(OpCodes.Ceq),
    Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Call, isRelic),
    Instruction.Create(OpCodes.And), Instruction.Create(OpCodes.Ret));

var equipmentHelpers = module.GetType("Sang.SangData.HEquipment")!;
var comparableSlot = equipmentHelpers.Methods.Single(m => m.Name == "GetComparableSlotForEquipment");
var stockComparison = comparableSlot.Body.Instructions[0];
var equipmentTypeField = nativeEquipment.Fields.Single(f => f.Name == "EquipmentType");
var getSlotKind = equipmentHelpers.Methods.Single(m => m.Name == "GetEquipmentSlotType");
InsertPrefix(comparableSlot,
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Brfalse, stockComparison),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Callvirt, isEnabled),
    Instruction.Create(OpCodes.Brfalse, stockComparison),
    Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldfld, equipmentTypeField),
    Instruction.Create(OpCodes.Call, getSlotKind), Instruction.Create(OpCodes.Ldc_I4_3),
    Instruction.Create(OpCodes.Bne_Un, stockComparison),
    Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, isRelic),
    Instruction.Create(OpCodes.Ldc_I4_4), Instruction.Create(OpCodes.Add), Instruction.Create(OpCodes.Ret));

var memberMenu = module.GetType("Sang.Window.Field.Member.WindowMemberMenu")!;
var refreshEquipment = memberMenu.Methods.Single(m => m.Name == "RefreshEquipContent");
var relicRowIndex = refreshEquipment.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldc_I4_7);
var setRowLabel = module.GetType("Sang.Window.Shared.MenuItemLabel")!.Methods
    .Single(m => m.Name == "SetLabel" && m.Parameters.Count == 1);
var rowLookup = relicRowIndex.Next.Next.Next;
var originalRowText = Instruction.Create(OpCodes.Ldsfld,
    module.GetType("Sang.SangData.CVocab")!.Fields.Single(f => f.Name == "EQUIP_SLOT_NAME"));
var setRelicLabel = Instruction.Create(OpCodes.Callvirt, setRowLabel);
var refreshRelicUI = refreshEquipment.Body.GetILProcessor();
var reloadRow = rowLookup.Next;
foreach (var instruction in new[]
{
    Instruction.Create(OpCodes.Dup),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Brfalse, originalRowText),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Callvirt, isEnabled),
    Instruction.Create(OpCodes.Brfalse, originalRowText),
    Instruction.Create(OpCodes.Ldstr, "Relic"), Instruction.Create(OpCodes.Br, setRelicLabel),
    originalRowText, Instruction.Create(OpCodes.Ldc_I4_5), Instruction.Create(OpCodes.Ldelem_Ref),
    setRelicLabel
})
    refreshRelicUI.InsertBefore(reloadRow, instruction);

// Check both sides of a spark encounter, including a collision queued at a boundary.
var sparkType = module.GetType("Sang.Field.Entity.EntitySpark")!;
var physicsEntity = module.GetType("Sang.Field.PhysicsEntity")!;
var sparkEntity = sparkType.BaseType.Resolve().Fields.Single(f => f.Name == "Entity");
var physicsBiome = physicsEntity.Fields.Single(f => f.Name == "BiomeID");
var safeSettlement = new MethodDefinition("HSIsSafeSettlement",
    MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
safeSettlement.Parameters.Add(new ParameterDefinition("entity", ParameterAttributes.None, physicsEntity));
safeSettlement.Body.InitLocals = true;
safeSettlement.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
sparkType.Methods.Add(safeSettlement);
var safeIL = safeSettlement.Body.GetILProcessor();
var outsideSettlement = Instruction.Create(OpCodes.Ldc_I4_0);
var checkCampaign = Instruction.Create(OpCodes.Ldsfld, servicesParty);
safeIL.Emit(OpCodes.Ldarg_0); safeIL.Emit(OpCodes.Brfalse, outsideSettlement);
safeIL.Emit(OpCodes.Ldarg_0); safeIL.Emit(OpCodes.Ldfld, physicsBiome); safeIL.Emit(OpCodes.Stloc_0);
safeIL.Emit(OpCodes.Ldloc_0); safeIL.Emit(OpCodes.Ldc_I4, 158); safeIL.Emit(OpCodes.Beq, checkCampaign);
safeIL.Emit(OpCodes.Ldloc_0); safeIL.Emit(OpCodes.Ldc_I4, 183); safeIL.Emit(OpCodes.Beq, checkCampaign);
safeIL.Emit(OpCodes.Ldloc_0); safeIL.Emit(OpCodes.Ldc_I4, 167); safeIL.Emit(OpCodes.Blt, outsideSettlement);
safeIL.Emit(OpCodes.Ldloc_0); safeIL.Emit(OpCodes.Ldc_I4, 174); safeIL.Emit(OpCodes.Bgt, outsideSettlement);
safeIL.Append(checkCampaign); safeIL.Emit(OpCodes.Brfalse, outsideSettlement);
safeIL.Emit(OpCodes.Ldsfld, servicesParty); safeIL.Emit(OpCodes.Callvirt, isEnabled); safeIL.Emit(OpCodes.Ret);
safeIL.Append(outsideSettlement); safeIL.Emit(OpCodes.Ret);

var sparkCheck = sparkType.Methods.Single(m => m.Name == "CheckCond");
InsertPrefix(sparkCheck, Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Call, safeSettlement),
    Instruction.Create(OpCodes.Brfalse, sparkCheck.Body.Instructions[0]),
    Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Ret));
var sparkUpdate = sparkType.Methods.Single(m => m.Name == "Update");
var stockSparkUpdate = sparkUpdate.Body.Instructions[0];
var checkPlayer = Instruction.Create(OpCodes.Ldarg_1);
var stopChase = sparkType.Methods.Single(m => m.Name == "StopChasing");
var respawnSpark = sparkType.Methods.Single(m => m.Name == "RefreshPosition");
InsertPrefix(sparkUpdate,
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, sparkEntity),
    Instruction.Create(OpCodes.Call, safeSettlement), Instruction.Create(OpCodes.Brfalse, checkPlayer),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, stopChase),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, respawnSpark),
    Instruction.Create(OpCodes.Ret),
    checkPlayer, Instruction.Create(OpCodes.Call, safeSettlement), Instruction.Create(OpCodes.Brfalse, stockSparkUpdate),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, stopChase));

var entityActionType = module.GetType("Sang.Field.EntityAction.EntityAction")!;
var interpretSpark = entityActionType.Methods.Single(m => m.Name == "InterpretSparkAction");
var actionPlayerField = entityActionType.Fields.Single(f => f.Name == "_player");
var playerEntity = actionPlayerField.FieldType.Resolve().Fields.Single(f => f.Name == "Entity");
var actionActiveField = entityActionType.Fields.Single(f => f.Name == "_isActive");
var stockSparkAction = interpretSpark.Body.Instructions[0];
InsertPrefix(interpretSpark,
    Instruction.Create(OpCodes.Ldsfld, actionPlayerField), Instruction.Create(OpCodes.Brfalse, stockSparkAction),
    Instruction.Create(OpCodes.Ldsfld, actionPlayerField), Instruction.Create(OpCodes.Ldfld, playerEntity),
    Instruction.Create(OpCodes.Call, safeSettlement), Instruction.Create(OpCodes.Brfalse, stockSparkAction),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldc_I4_0),
    Instruction.Create(OpCodes.Stfld, actionActiveField), Instruction.Create(OpCodes.Ret));

// Use the native wedge mesh and four shallow collision treads. This keeps
// horizontal input under the player's control and lets the normal resolver step up.
var voxelTypes = module.GetType("Sang.Voxel.CVoxel")!;
var voxelType = module.GetType("Sang.Voxel.VoxelType")!;
var voxels = voxelTypes.Fields.Single(f => f.Name == "TYPES");
var initializeVoxels = voxelTypes.Methods.Single(m => m.Name == "InitializeVoxelTypes");
var box = module.GetType("Sang.Common.Boxf")!;
var boxCtor = box.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 6);
var boxesField = voxelType.Fields.Single(f => f.Name == "BoundingBoxes");
var voxelId = voxelType.Fields.Single(f => f.Name == "ID");
var builder = voxelType.Fields.Single(f => f.Name == "PrimitiveBuilder");
var voxelName = voxelType.Fields.Single(f => f.Name == "Name");
var installRamps = new MethodDefinition("HSInstallRamps",
    MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
voxelTypes.Methods.Add(installRamps);
installRamps.Body.InitLocals = true;
installRamps.Body.Variables.Add(new VariableDefinition(new ArrayType(box)));
var rampsIL = installRamps.Body.GetILProcessor();
rampsIL.Emit(OpCodes.Ldc_I4_4); rampsIL.Emit(OpCodes.Newarr, box); rampsIL.Emit(OpCodes.Stloc_0);
for (int i = 0; i < 4; i++)
{
    rampsIL.Emit(OpCodes.Ldloc_0); rampsIL.Emit(OpCodes.Ldc_I4, i);
    foreach (float value in new[] { 0f, 0f, i / 4f, 1f, 1f - i / 4f, (i + 1) / 4f })
        rampsIL.Emit(OpCodes.Ldc_R4, value);
    rampsIL.Emit(OpCodes.Newobj, boxCtor); rampsIL.Emit(OpCodes.Stelem_Any, box);
}
foreach (var (id, source, name) in new[] { (216, 62, "Lumber ramp"), (217, 174, "Stone ramp") })
{
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, id);
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, source);
    rampsIL.Emit(OpCodes.Ldelem_Any, voxelType); rampsIL.Emit(OpCodes.Stelem_Any, voxelType);
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, id); rampsIL.Emit(OpCodes.Ldelema, voxelType);
    rampsIL.Emit(OpCodes.Ldc_I4, id); rampsIL.Emit(OpCodes.Stfld, voxelId);
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, id); rampsIL.Emit(OpCodes.Ldelema, voxelType);
    rampsIL.Emit(OpCodes.Ldc_I4, 56); rampsIL.Emit(OpCodes.Stfld, builder);
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, id); rampsIL.Emit(OpCodes.Ldelema, voxelType);
    rampsIL.Emit(OpCodes.Ldstr, name); rampsIL.Emit(OpCodes.Stfld, voxelName);
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, id); rampsIL.Emit(OpCodes.Ldelema, voxelType);
    rampsIL.Emit(OpCodes.Ldloc_0); rampsIL.Emit(OpCodes.Stfld, boxesField);
}
// The texture installer paints only these formerly empty atlas cells.
var terrainRecipesPath = Path.Combine(Path.GetDirectoryName(canonPath)!, "TERRAIN_EDGES.json");
using var terrainRecipes = JsonDocument.Parse(File.ReadAllBytes(terrainRecipesPath));
var topU = voxelType.Fields.Single(f => f.Name == "TexTopU");
var topV = voxelType.Fields.Single(f => f.Name == "TexTopV");

void InstallGroundTile(int id, int source, int u, int v, string title, bool allFaces = false)
{
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, id);
    rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, source);
    rampsIL.Emit(OpCodes.Ldelem_Any, voxelType); rampsIL.Emit(OpCodes.Stelem_Any, voxelType);
    void Set(FieldDefinition field, Instruction value)
    {
        rampsIL.Emit(OpCodes.Ldsfld, voxels); rampsIL.Emit(OpCodes.Ldc_I4, id);
        rampsIL.Emit(OpCodes.Ldelema, voxelType); rampsIL.Append(value); rampsIL.Emit(OpCodes.Stfld, field);
    }
    Set(voxelId, Instruction.Create(OpCodes.Ldc_I4, id));
    Set(voxelName, Instruction.Create(OpCodes.Ldstr, title));
    Set(topU, Instruction.Create(OpCodes.Ldc_R4, u / 24f + 1f / 432));
    Set(topV, Instruction.Create(OpCodes.Ldc_R4, v / 24f + 1f / 432));
    Set(voxelType.Fields.Single(f => f.Name == "MaxVariant"), Instruction.Create(OpCodes.Ldc_I4_0));
    if (allFaces)
        foreach (var face in new[] { "Side", "Bot" })
        {
            Set(voxelType.Fields.Single(f => f.Name == "Tex" + face + "U"), Instruction.Create(OpCodes.Ldc_R4, u / 24f + 1f / 432));
            Set(voxelType.Fields.Single(f => f.Name == "Tex" + face + "V"), Instruction.Create(OpCodes.Ldc_R4, v / 24f + 1f / 432));
        }
}
const int landingPlain = 218;
InstallGroundTile(landingPlain, 17, 0, 2, "Open plains");
foreach (var recipe in terrainRecipes.RootElement.EnumerateArray())
    InstallGroundTile(recipe.GetProperty("id").GetInt32(), recipe.GetProperty("base").GetInt32(),
        recipe.GetProperty("u").GetInt32(), recipe.GetProperty("v").GetInt32(),
        recipe.GetProperty("family").GetString() + " terrain",
        recipe.TryGetProperty("all_faces", out var faces) && faces.GetBoolean());
rampsIL.Emit(OpCodes.Ret);
var voxelLoadIL = initializeVoxels.Body.GetILProcessor();
var voxelLoadDone = initializeVoxels.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
voxelLoadIL.InsertBefore(voxelLoadDone, Instruction.Create(OpCodes.Call, installRamps));

// Fly in the travel layer using the stock owl sprite and horizontal input.
var flightPlayerType = actionPlayerField.FieldType.Resolve();
var activeOwl = new FieldDefinition("HSActiveOwl", FieldAttributes.Assembly | FieldAttributes.Static, flightPlayerType);
flightPlayerType.Fields.Add(activeOwl);
var owlMount = flightPlayerType.Fields.Single(f => f.Name == "_mountType");
var nativeSetMount = flightPlayerType.Methods.Single(m => m.Name == "SetMountType");
var nativePlayerInput = flightPlayerType.Methods.Single(m => m.Name == "UpdateInput");
var physicsWorld = physicsEntity.Fields.Single(f => f.Name == "_world");
var position = physicsEntity.Fields.Single(f => f.Name == "Pos");
var xyz = position.FieldType.Resolve();
var xyzY = module.ImportReference(xyz.Fields.Single(f => f.Name == "Y"));
var velocity = physicsEntity.Fields.Single(f => f.Name == "Vel");
var groundedCoord = physicsEntity.Fields.Single(f => f.Name == "Coord");
var coordY = groundedCoord.FieldType.Resolve().Fields.Single(f => f.Name == "Y");
var grav = physicsEntity.Fields.Single(f => f.Name == "Gravity_Air");
var setPosition = physicsEntity.Methods.Single(m => m.Name == "SetPos");
var readVoxel = physicsWorld.FieldType.Resolve().Methods.Single(m => m.Name == "GetVoxel");
var voxelInstance = readVoxel.ReturnType.Resolve();
var blockType = voxelInstance.Fields.Single(f => f.Name == "TypeID");
const float travelFloor = 228f;
const float owlCruiseY = 238f;

var isPlain = new MethodDefinition("HSIsLandingPlain",
    MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
isPlain.Parameters.Add(new ParameterDefinition("type", ParameterAttributes.None, module.TypeSystem.Byte));
physicsEntity.Methods.Add(isPlain);
var plainIL = isPlain.Body.GetILProcessor();
plainIL.Emit(OpCodes.Ldarg_0);
plainIL.Emit(OpCodes.Ldc_I4, landingPlain);
plainIL.Emit(OpCodes.Ceq); plainIL.Emit(OpCodes.Ret);

var canLandOwl = new MethodDefinition("HSCanLandOwl",
    MethodAttributes.Assembly | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
physicsEntity.Methods.Add(canLandOwl);
canLandOwl.Body.InitLocals = true;
canLandOwl.Body.Variables.Add(new VariableDefinition(groundedCoord.FieldType));
canLandOwl.Body.Variables.Add(new VariableDefinition(readVoxel.ReturnType));
var canLandIL = canLandOwl.Body.GetILProcessor();
var denyLanding = Instruction.Create(OpCodes.Ldc_I4_0);
canLandIL.Emit(OpCodes.Ldarg_0); canLandIL.Emit(OpCodes.Ldfld, physicsWorld); canLandIL.Emit(OpCodes.Brfalse, denyLanding);
canLandIL.Emit(OpCodes.Ldarg_0); canLandIL.Emit(OpCodes.Ldfld, groundedCoord); canLandIL.Emit(OpCodes.Stloc_0);
canLandIL.Emit(OpCodes.Ldloca_S, canLandOwl.Body.Variables[0]);
canLandIL.Emit(OpCodes.Ldc_I4, (int)travelFloor); canLandIL.Emit(OpCodes.Stfld, coordY);
canLandIL.Emit(OpCodes.Ldarg_0); canLandIL.Emit(OpCodes.Ldfld, physicsWorld);
canLandIL.Emit(OpCodes.Ldloc_0); canLandIL.Emit(OpCodes.Callvirt, readVoxel); canLandIL.Emit(OpCodes.Stloc_1);
canLandIL.Emit(OpCodes.Ldloca_S, canLandOwl.Body.Variables[1]); canLandIL.Emit(OpCodes.Ldfld, blockType);
canLandIL.Emit(OpCodes.Call, isPlain); canLandIL.Emit(OpCodes.Ret);
canLandIL.Append(denyLanding); canLandIL.Emit(OpCodes.Ret);

var nativePlayerCtor = flightPlayerType.Methods.Single(m => m.IsConstructor && !m.IsStatic);
var nativePlayerCtorReturn = nativePlayerCtor.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
var playerCtorIL = nativePlayerCtor.Body.GetILProcessor();
playerCtorIL.InsertBefore(nativePlayerCtorReturn, Instruction.Create(OpCodes.Ldnull));
playerCtorIL.InsertBefore(nativePlayerCtorReturn, Instruction.Create(OpCodes.Stsfld, activeOwl));

var nativeInputStart = nativePlayerInput.Body.Instructions[0];
InsertPrefix(nativePlayerInput,
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, owlMount),
    Instruction.Create(OpCodes.Ldc_I4_3), Instruction.Create(OpCodes.Bne_Un, nativeInputStart),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, playerEntity),
    Instruction.Create(OpCodes.Ldflda, position), Instruction.Create(OpCodes.Ldfld, xyzY),
    Instruction.Create(OpCodes.Ldc_R4, travelFloor), Instruction.Create(OpCodes.Blt_Un, nativeInputStart),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Brfalse, nativeInputStart),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Callvirt, isEnabled),
    Instruction.Create(OpCodes.Brfalse, nativeInputStart),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Stsfld, activeOwl));

var owlForces = new MethodDefinition("HSApplyOwlForces",
    MethodAttributes.Assembly | MethodAttributes.HideBySig, module.TypeSystem.Void);
physicsEntity.Methods.Add(owlForces);
var owlForceIL = owlForces.Body.GetILProcessor();
var normalForces = Instruction.Create(OpCodes.Ret);
var lower = Instruction.Create(OpCodes.Ldc_R4, 0.18f);
var higher = Instruction.Create(OpCodes.Ldc_R4, -0.13f);
var writeAltitudeVelocity = Instruction.Create(OpCodes.Stfld, xyzY);
foreach (var step in new[]
{
    Instruction.Create(OpCodes.Ldsfld, activeOwl), Instruction.Create(OpCodes.Brfalse, normalForces),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldsfld, activeOwl),
    Instruction.Create(OpCodes.Ldfld, playerEntity), Instruction.Create(OpCodes.Bne_Un, normalForces),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldc_R4, 0f), Instruction.Create(OpCodes.Stfld, grav),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldflda, velocity),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldflda, position), Instruction.Create(OpCodes.Ldfld, xyzY),
    Instruction.Create(OpCodes.Ldc_R4, owlCruiseY - 0.18f), Instruction.Create(OpCodes.Blt, lower),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldflda, position), Instruction.Create(OpCodes.Ldfld, xyzY),
    Instruction.Create(OpCodes.Ldc_R4, owlCruiseY + 0.18f), Instruction.Create(OpCodes.Bgt, higher),
    Instruction.Create(OpCodes.Ldc_R4, 0f), Instruction.Create(OpCodes.Br, writeAltitudeVelocity),
    lower, Instruction.Create(OpCodes.Br, writeAltitudeVelocity),
    higher, writeAltitudeVelocity, normalForces
})
    owlForceIL.Append(step);
var forces = physicsEntity.Methods.Single(m => m.Name == "ApplyForce");
var forcesIL = forces.Body.GetILProcessor();
foreach (var forceReturn in forces.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
{
    forceReturn.OpCode = OpCodes.Ldarg_0;
    var control = Instruction.Create(OpCodes.Call, owlForces);
    forcesIL.InsertAfter(forceReturn, control);
    forcesIL.InsertAfter(control, Instruction.Create(OpCodes.Ret));
}

var stockMountStart = nativeSetMount.Body.Instructions[0];
var allowMountChange = Instruction.Create(OpCodes.Ldnull);
var nativeLanding = new VariableDefinition(position.FieldType);
nativeSetMount.Body.Variables.Add(nativeLanding);
nativeSetMount.Body.InitLocals = true;
var rejectDismount = Instruction.Create(OpCodes.Ret);
InsertPrefix(nativeSetMount,
    Instruction.Create(OpCodes.Ldsfld, activeOwl), Instruction.Create(OpCodes.Ldarg_0),
    Instruction.Create(OpCodes.Bne_Un, stockMountStart),
    Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldc_I4_3),
    Instruction.Create(OpCodes.Beq, stockMountStart),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, playerEntity),
    Instruction.Create(OpCodes.Callvirt, canLandOwl), Instruction.Create(OpCodes.Brfalse, rejectDismount),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, playerEntity),
    Instruction.Create(OpCodes.Ldfld, position), Instruction.Create(OpCodes.Stloc_S, nativeLanding),
    Instruction.Create(OpCodes.Ldloca_S, nativeLanding), Instruction.Create(OpCodes.Ldc_R4, travelFloor + 1f),
    Instruction.Create(OpCodes.Stfld, xyzY),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, playerEntity),
    Instruction.Create(OpCodes.Ldloc_S, nativeLanding), Instruction.Create(OpCodes.Callvirt, setPosition),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, playerEntity),
    Instruction.Create(OpCodes.Ldflda, velocity), Instruction.Create(OpCodes.Ldc_R4, 0f), Instruction.Create(OpCodes.Stfld, xyzY),
    allowMountChange, Instruction.Create(OpCodes.Stsfld, activeOwl), Instruction.Create(OpCodes.Br, stockMountStart),
    rejectDismount);

var physicsPresets = module.GetType("Sang.Field.CField")!.Methods.Single(m => m.Name == "InitializePhysics");
physicsPresets.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "Rental Salmon").Operand = "Coastal Ship";

var ghostStart = new MethodDefinition("HSBeginGhostStart",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
ghostStart.Body.InitLocals = true;
ghostStart.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
party.Methods.Add(ghostStart);
var ghostIl = ghostStart.Body.GetILProcessor();
var ghostDone = Instruction.Create(OpCodes.Ret);
var ghostLoopCheck = Instruction.Create(OpCodes.Ldloc_0);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Call, isEnabled); ghostIl.Emit(OpCodes.Brfalse, ghostDone);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Ldc_I4, PlayerRosterPatch.RosterSize); ghostIl.Emit(OpCodes.Newarr, member); ghostIl.Emit(OpCodes.Stfld, bank);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Ldc_I4_4); ghostIl.Emit(OpCodes.Newarr, module.TypeSystem.Int32); ghostIl.Emit(OpCodes.Stfld, active);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Ldc_I4, PlayerRosterPatch.RosterSize); ghostIl.Emit(OpCodes.Newarr, module.TypeSystem.Boolean); ghostIl.Emit(OpCodes.Stfld, recruited);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Ldc_I4_M1); ghostIl.Emit(OpCodes.Stfld, origin);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Ldc_I4_M1); ghostIl.Emit(OpCodes.Stfld, leader);
ghostIl.Emit(OpCodes.Ldc_I4_0); ghostIl.Emit(OpCodes.Stloc_0); ghostIl.Emit(OpCodes.Br, ghostLoopCheck);
var ghostLoop = Instruction.Create(OpCodes.Ldarg_0);
ghostIl.Append(ghostLoop); ghostIl.Emit(OpCodes.Ldfld, active); ghostIl.Emit(OpCodes.Ldloc_0);
ghostIl.Emit(OpCodes.Ldc_I4_M1); ghostIl.Emit(OpCodes.Stelem_I4);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Ldfld, members); ghostIl.Emit(OpCodes.Ldloc_0);
ghostIl.Emit(OpCodes.Ldelem_Ref); ghostIl.Emit(OpCodes.Ldc_I4_0); ghostIl.Emit(OpCodes.Stfld, isPresent);
ghostIl.Emit(OpCodes.Ldloc_0); ghostIl.Emit(OpCodes.Ldc_I4_1); ghostIl.Emit(OpCodes.Add); ghostIl.Emit(OpCodes.Stloc_0);
ghostIl.Append(ghostLoopCheck); ghostIl.Emit(OpCodes.Ldc_I4_4); ghostIl.Emit(OpCodes.Blt, ghostLoop);
ghostIl.Emit(OpCodes.Ldarg_0); ghostIl.Emit(OpCodes.Ldfld, members); ghostIl.Emit(OpCodes.Ldc_I4_0);
ghostIl.Emit(OpCodes.Ldelem_Ref); ghostIl.Emit(OpCodes.Ldstr, "Unbound"); ghostIl.Emit(OpCodes.Stfld, memberName);
ghostIl.Append(ghostDone);
var setupNewGame = party.Methods.Single(m => m.Name == "SetupNewGame");
var setupReturn = setupNewGame.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
var startHook = setupNewGame.Body.GetILProcessor();
var startInstruction = Instruction.Create(OpCodes.Ldarg_0);
startHook.InsertBefore(setupReturn, startInstruction);
startHook.InsertBefore(setupReturn, Instruction.Create(OpCodes.Call, ghostStart));
foreach (var branch in setupNewGame.Body.Instructions.Where(i => i.Operand == setupReturn))
    branch.Operand = startInstruction;

// The original party window is still the route to the mod picker. After the
// user enables Hollow Star, omit all four character choices and go straight
// to difficulty. Difficulty Back returns to the title menu.
var titleHeroMode = TitleHeroSetupPatch.InstallMode(module, isEnabled);
var titleParty = module.GetType("Sang.Window.Title.WindowPartySetup") ?? throw new InvalidOperationException("Party setup window absent");
var modSelectWindow = module.GetType("Sang.Window.Title.WindowModSelect") ?? throw new InvalidOperationException("Mod select window absent");
var baseWindow = module.GetType("Sang.Window.WindowBase") ?? throw new InvalidOperationException("WindowBase absent");
var difficultyWindow = module.GetType("Sang.Window.Title.WindowTitleDifficultySelect") ?? throw new InvalidOperationException("Difficulty window absent");
var difficultyField = titleParty.Fields.Single(f => f.Name == "_windowTitleDifficultySelect");
var backField = baseWindow.Fields.Single(f => f.Name == "_back");
var getBack = new MethodDefinition("HSGetBack",
    MethodAttributes.Public | MethodAttributes.HideBySig, baseWindow);
baseWindow.Methods.Add(getBack);
var getBackIl = getBack.Body.GetILProcessor();
getBackIl.Emit(OpCodes.Ldarg_0);
getBackIl.Emit(OpCodes.Ldfld, backField);
getBackIl.Emit(OpCodes.Ret);
var closeWindow = baseWindow.Methods.Single(m => m.Name == "Close");
var setLink = baseWindow.Methods.Single(m => m.Name == "SetLink" && m.Parameters.Count == 1);
var setupDifficulty = difficultyWindow.Methods.Single(m => m.Name == "Setup");
var advance = new MethodDefinition("HSAdvanceFromMod",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
titleParty.Methods.Add(advance);
var advanceIl = advance.Body.GetILProcessor();
var advanceDone = Instruction.Create(OpCodes.Ret);
advanceIl.Emit(OpCodes.Ldsfld, servicesParty); advanceIl.Emit(OpCodes.Brfalse, advanceDone);
advanceIl.Emit(OpCodes.Ldsfld, servicesParty); advanceIl.Emit(OpCodes.Callvirt, isEnabled);
advanceIl.Emit(OpCodes.Brfalse, advanceDone);
advanceIl.Emit(OpCodes.Ldarg_0); advanceIl.Emit(OpCodes.Callvirt, closeWindow);
advanceIl.Emit(OpCodes.Ldarg_0); advanceIl.Emit(OpCodes.Ldfld, difficultyField);
advanceIl.Emit(OpCodes.Ldarg_0); advanceIl.Emit(OpCodes.Callvirt, getBack);
advanceIl.Emit(OpCodes.Callvirt, setLink);
advanceIl.Emit(OpCodes.Ldarg_0); advanceIl.Emit(OpCodes.Ldfld, difficultyField);
advanceIl.Emit(OpCodes.Callvirt, setupDifficulty);
advanceIl.Append(advanceDone);
var setupPartyWindow = titleParty.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 0);
var partySetupReturn = setupPartyWindow.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
var setupPartyIl = setupPartyWindow.Body.GetILProcessor();
setupPartyIl.InsertBefore(partySetupReturn, Instruction.Create(OpCodes.Ldarg_0));
setupPartyIl.InsertBefore(partySetupReturn, Instruction.Create(OpCodes.Call, advance));

var refreshParty = titleParty.Methods.Single(m => m.Name == "RefreshContent");
var clearMenu = refreshParty.Body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt &&
    i.Operand is MethodReference m && m.Name == "Clear" &&
    m.DeclaringType.FullName.StartsWith("System.Collections.Generic.List`1<Sang.Window.MenuItemBase>"));
var okField = titleParty.Fields.Single(f => f.Name == "_okMenuItem");
var okLoad = refreshParty.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldfld && i.Operand == okField);
var addOkStart = okLoad.Previous?.Previous?.Previous?.Previous ??
    throw new InvalidOperationException("Party OK menu sequence absent");
if (addOkStart.OpCode != OpCodes.Ldarg_0)
    throw new InvalidOperationException("Party OK menu sequence changed");
var refreshIl = refreshParty.Body.GetILProcessor();
var afterClear = clearMenu.Next ?? throw new InvalidOperationException("Party menu clear has no successor");
refreshIl.InsertBefore(afterClear, Instruction.Create(OpCodes.Call, titleHeroMode));
refreshIl.InsertBefore(afterClear, Instruction.Create(OpCodes.Brtrue, afterClear));
refreshIl.InsertBefore(afterClear, Instruction.Create(OpCodes.Ldsfld, servicesParty));
refreshIl.InsertBefore(afterClear, Instruction.Create(OpCodes.Callvirt, isEnabled));
refreshIl.InsertBefore(afterClear, Instruction.Create(OpCodes.Brtrue, addOkStart));

var completeMod = modSelectWindow.Methods.Single(m => m.Name == "OnPopupProgressComplete");
var navigateBack = baseWindow.Methods.Single(m => m.Name == "NavigateBack");
var returnFromMod = completeMod.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
    i.Operand is MethodReference m && m.Resolve() == navigateBack);
if (returnFromMod.Next?.OpCode != OpCodes.Ret)
    throw new InvalidOperationException("Mod completion return sequence changed");
completeMod.Body.InitLocals = true;
var linkedParty = new VariableDefinition(titleParty);
completeMod.Body.Variables.Add(linkedParty);
var modIl = completeMod.Body.GetILProcessor();
var modReturn = returnFromMod.Next;
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Ldarg_0));
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Callvirt, getBack));
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Isinst, titleParty));
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Stloc, linkedParty));
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Ldloc, linkedParty));
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Brfalse, modReturn));
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Ldloc, linkedParty));
modIl.InsertBefore(modReturn, Instruction.Create(OpCodes.Callvirt, advance));

// A hero NPC's recruitment flag chooses the first real party member.
// The starter's complete BattlerMember object is stored under its immutable
// canonical job ID. The temporary placeholder is discarded from slot zero.
var nameForId = new MethodDefinition("HSNameForId",
    MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.String);
nameForId.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
party.Methods.Add(nameForId);
var nameIl = nameForId.Body.GetILProcessor();
for (var id = 0; id < heroNames.Length; id++)
{
    var nextName = Instruction.Create(OpCodes.Nop);
    nameIl.Emit(OpCodes.Ldarg_0); nameIl.Emit(OpCodes.Ldc_I4, id);
    nameIl.Emit(OpCodes.Bne_Un, nextName);
    nameIl.Emit(OpCodes.Ldstr, heroNames[id]); nameIl.Emit(OpCodes.Ret);
    nameIl.Append(nextName);
}
nameIl.Emit(OpCodes.Ldnull); nameIl.Emit(OpCodes.Ret);

// Old Hollow Star saves contain the original full names in their binary
// headers. Normalize only the in-memory header used by save/load menus.
// The serialized save and its actual party member records are left intact.
var saveHeader = module.GetType("Sang.PartyData.SaveDataHeader")!;
var saveHeaderMember = module.GetType("Sang.PartyData.SaveDataHeaderMember")!;
var savedMods = saveHeader.Fields.Single(f => f.Name == "Mods");
var isModded = saveHeader.Fields.Single(f => f.Name == "IsModded");
var headerMembers = saveHeader.Fields.Single(f => f.Name == "Members");
var headerName = saveHeaderMember.Fields.Single(f => f.Name == "Name");
var headerJob = saveHeaderMember.Fields.Single(f => f.Name == "JobID");
var headerPresent = saveHeaderMember.Fields.Single(f => f.Name == "IsPresent");
var modId = module.GetType("Sang.SangData.SangModHeader")!.Fields.Single(f => f.Name == "ID");
var iList = new TypeReference("System.Collections", "IList", module, module.TypeSystem.CoreLibrary);
var iCollection = new TypeReference("System.Collections", "ICollection", module, module.TypeSystem.CoreLibrary);
var listCount = new MethodReference("get_Count", module.TypeSystem.Int32, iCollection) { HasThis = true };
var listItem = new MethodReference("get_Item", module.TypeSystem.Object, iList) { HasThis = true };
listItem.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
var stringEquals = new MethodReference("Equals", module.TypeSystem.Boolean, module.TypeSystem.String);
stringEquals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
stringEquals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var stringConcat = new MethodReference("Concat", module.TypeSystem.String, module.TypeSystem.String);
stringConcat.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
stringConcat.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var stringStartsWith = new MethodReference("StartsWith", module.TypeSystem.Boolean, module.TypeSystem.String) { HasThis = true };
stringStartsWith.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var normalizeHeader = new MethodDefinition("HSNormalizeHeaderNames",
    MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
normalizeHeader.Body.InitLocals = true;
normalizeHeader.Body.Variables.Add(new VariableDefinition(iList)); // 0: mod headers
normalizeHeader.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // 1: mod index
normalizeHeader.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32)); // 2: member index
normalizeHeader.Body.Variables.Add(new VariableDefinition(module.TypeSystem.String)); // 3: canonical name
saveHeader.Methods.Add(normalizeHeader);
var nh = normalizeHeader.Body.GetILProcessor();
var modCheck = Instruction.Create(OpCodes.Ldloc_1);
var modNext = Instruction.Create(OpCodes.Ldloc_1);
var foundMod = Instruction.Create(OpCodes.Ldc_I4_0);
var memberCheck = Instruction.Create(OpCodes.Ldloc_2);
var memberNext = Instruction.Create(OpCodes.Ldloc_2);
var normalizeDone = Instruction.Create(OpCodes.Ret);
nh.Emit(OpCodes.Ldarg_0); nh.Emit(OpCodes.Ldfld, isModded); nh.Emit(OpCodes.Brfalse, normalizeDone);
nh.Emit(OpCodes.Ldarg_0); nh.Emit(OpCodes.Ldfld, savedMods); nh.Emit(OpCodes.Isinst, iList);
nh.Emit(OpCodes.Stloc_0); nh.Emit(OpCodes.Ldloc_0); nh.Emit(OpCodes.Brfalse, normalizeDone);
nh.Emit(OpCodes.Ldc_I4_0); nh.Emit(OpCodes.Stloc_1);
nh.Emit(OpCodes.Br, modCheck);
nh.Append(modNext); nh.Emit(OpCodes.Ldc_I4_1); nh.Emit(OpCodes.Add); nh.Emit(OpCodes.Stloc_1);
nh.Append(modCheck); nh.Emit(OpCodes.Ldloc_0); nh.Emit(OpCodes.Callvirt, listCount);
nh.Emit(OpCodes.Bge, normalizeDone);
nh.Emit(OpCodes.Ldloc_0); nh.Emit(OpCodes.Ldloc_1); nh.Emit(OpCodes.Callvirt, listItem);
nh.Emit(OpCodes.Castclass, modId.DeclaringType); nh.Emit(OpCodes.Ldfld, modId);
nh.Emit(OpCodes.Ldstr, "c9ae41e4-b58e-4979-a186-5e6bf667e4ac");
nh.Emit(OpCodes.Call, stringEquals); nh.Emit(OpCodes.Brtrue, foundMod);
nh.Emit(OpCodes.Br, modNext);
nh.Append(foundMod); nh.Emit(OpCodes.Stloc_2);
nh.Emit(OpCodes.Br, memberCheck);
nh.Append(memberNext); nh.Emit(OpCodes.Ldc_I4_1); nh.Emit(OpCodes.Add); nh.Emit(OpCodes.Stloc_2);
nh.Append(memberCheck); nh.Emit(OpCodes.Ldarg_0); nh.Emit(OpCodes.Ldfld, headerMembers);
nh.Emit(OpCodes.Ldlen); nh.Emit(OpCodes.Conv_I4); nh.Emit(OpCodes.Bge, normalizeDone);
nh.Emit(OpCodes.Ldarg_0); nh.Emit(OpCodes.Ldfld, headerMembers); nh.Emit(OpCodes.Ldloc_2);
nh.Emit(OpCodes.Ldelema, saveHeaderMember); nh.Emit(OpCodes.Ldfld, headerPresent);
nh.Emit(OpCodes.Brfalse, memberNext);
nh.Emit(OpCodes.Ldarg_0); nh.Emit(OpCodes.Ldfld, headerMembers); nh.Emit(OpCodes.Ldloc_2);
nh.Emit(OpCodes.Ldelema, saveHeaderMember); nh.Emit(OpCodes.Ldfld, headerJob);
nh.Emit(OpCodes.Call, nameForId); nh.Emit(OpCodes.Stloc_3);
nh.Emit(OpCodes.Ldloc_3); nh.Emit(OpCodes.Brfalse, memberNext);
nh.Emit(OpCodes.Ldarg_0); nh.Emit(OpCodes.Ldfld, headerMembers); nh.Emit(OpCodes.Ldloc_2);
nh.Emit(OpCodes.Ldelema, saveHeaderMember); nh.Emit(OpCodes.Ldfld, headerName);
nh.Emit(OpCodes.Ldloc_3); nh.Emit(OpCodes.Ldstr, " "); nh.Emit(OpCodes.Call, stringConcat);
nh.Emit(OpCodes.Callvirt, stringStartsWith); nh.Emit(OpCodes.Brfalse, memberNext);
nh.Emit(OpCodes.Ldarg_0); nh.Emit(OpCodes.Ldfld, headerMembers); nh.Emit(OpCodes.Ldloc_2);
nh.Emit(OpCodes.Ldelema, saveHeaderMember); nh.Emit(OpCodes.Ldloc_3);
nh.Emit(OpCodes.Stfld, headerName); nh.Emit(OpCodes.Br, memberNext);
nh.Append(normalizeDone);
var loadHeader = saveHeader.Methods.Single(m => m.Name == "Load" && m.Parameters.Count == 2);
var loadHeaderIl = loadHeader.Body.GetILProcessor();
foreach (var ret in loadHeader.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
{
    loadHeaderIl.InsertBefore(ret, Instruction.Create(OpCodes.Ldarg_0));
    loadHeaderIl.InsertBefore(ret, Instruction.Create(OpCodes.Call, normalizeHeader));
}

var chooseHero = new MethodDefinition("HSChooseHero",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
chooseHero.Parameters.Add(new ParameterDefinition("heroId", ParameterAttributes.None, module.TypeSystem.Int32));
chooseHero.Body.InitLocals = true;
chooseHero.Body.Variables.Add(new VariableDefinition(member)); // chosen native record
var memberSetup = member.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 5);
var levelsField = member.Fields.Single(f => f.Name == "Levels");
var levelsType = levelsField.FieldType.Resolve();
var levelField = levelsType.Fields.Single(f => f.Name == "Level");
var expField = levelsType.Fields.Single(f => f.Name == "Exp");
var collectExp = levelsType.Methods.Single(m => m.Name == "CollectExp");
var expRequired = module.GetType("Sang.PartyData.CParty").Fields.Single(f => f.Name == "EXP_REQ");
var hpCurrent = battlerBase.Fields.Single(f => f.Name == "HPCurrent");
var mpCurrent = battlerBase.Fields.Single(f => f.Name == "MPCurrent");
var recoverHero = battlerBase.Methods.Single(m => m.Name == "RecoverAll" && m.Parameters.Count == 0);
var mathType = new TypeReference("System", "Math", module, module.TypeSystem.CoreLibrary);
MethodReference IntMath(string name)
{
    var method = new MethodReference(name, module.TypeSystem.Int32, mathType);
    method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
    method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
    return method;
}
var maxInt = IntMath("Max");
var minInt = IntMath("Min");

// Level zero is the engine's pre-creation state. Give that record the
// native XP cost of its first level while preserving saved current vitals.
var ensureStartingLevel = new MethodDefinition("HSEnsureStartingLevel",
    MethodAttributes.Private | MethodAttributes.Static, module.TypeSystem.Void);
ensureStartingLevel.Parameters.Add(new ParameterDefinition(member));
ensureStartingLevel.Body.InitLocals = true;
ensureStartingLevel.Body.Variables.Add(new VariableDefinition(levelsType));
ensureStartingLevel.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
ensureStartingLevel.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
party.Methods.Add(ensureStartingLevel);
var levelIl = ensureStartingLevel.Body.GetILProcessor();
var levelDone = Instruction.Create(OpCodes.Ret);
levelIl.Emit(OpCodes.Ldarg_0); levelIl.Emit(OpCodes.Ldfld, levelsField); levelIl.Emit(OpCodes.Stloc_0);
levelIl.Emit(OpCodes.Ldloc_0); levelIl.Emit(OpCodes.Ldfld, levelField); levelIl.Emit(OpCodes.Ldc_I4_0);
levelIl.Emit(OpCodes.Bgt, levelDone);
levelIl.Emit(OpCodes.Ldloc_0); levelIl.Emit(OpCodes.Ldloc_0); levelIl.Emit(OpCodes.Ldfld, expField);
levelIl.Emit(OpCodes.Ldc_I4_0); levelIl.Emit(OpCodes.Call, maxInt); levelIl.Emit(OpCodes.Stfld, expField);
levelIl.Emit(OpCodes.Ldarg_0); levelIl.Emit(OpCodes.Ldfld, hpCurrent); levelIl.Emit(OpCodes.Stloc_1);
levelIl.Emit(OpCodes.Ldarg_0); levelIl.Emit(OpCodes.Ldfld, mpCurrent); levelIl.Emit(OpCodes.Stloc_2);
levelIl.Emit(OpCodes.Ldloc_0); levelIl.Emit(OpCodes.Ldsfld, expRequired);
levelIl.Emit(OpCodes.Ldc_I4_0); levelIl.Emit(OpCodes.Ldelem_I4); levelIl.Emit(OpCodes.Ldarg_0);
levelIl.Emit(OpCodes.Callvirt, collectExp); levelIl.Emit(OpCodes.Pop);
levelIl.Emit(OpCodes.Ldarg_0); levelIl.Emit(OpCodes.Ldloc_1); levelIl.Emit(OpCodes.Stfld, hpCurrent);
levelIl.Emit(OpCodes.Ldarg_0); levelIl.Emit(OpCodes.Ldloc_2); levelIl.Emit(OpCodes.Stfld, mpCurrent);
levelIl.Append(levelDone);
var nullableJob = memberSetup.Parameters[4].ParameterType;
var genderForId = new MethodDefinition("HSGetHeroGender",
    MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
    memberSetup.Parameters[2].ParameterType);
genderForId.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
party.Methods.Add(genderForId);
var genderIl = genderForId.Body.GetILProcessor();
for (var id = 0; id < heroGenderIds.Length; id++)
{
    var nextGender = Instruction.Create(OpCodes.Nop);
    genderIl.Emit(OpCodes.Ldarg_0); genderIl.Emit(OpCodes.Ldc_I4, id);
    genderIl.Emit(OpCodes.Bne_Un, nextGender);
    genderIl.Emit(OpCodes.Ldc_I4, heroGenderIds[id]); genderIl.Emit(OpCodes.Ret);
    genderIl.Append(nextGender);
}
genderIl.Emit(OpCodes.Ldc_I4_0); genderIl.Emit(OpCodes.Ret);
chooseHero.Body.Variables.Add(new VariableDefinition(nullableJob));
party.Methods.Add(chooseHero);
var pickIl = chooseHero.Body.GetILProcessor();
var pickFail = Instruction.Create(OpCodes.Ldc_I4_0);
var pickExisting = Instruction.Create(OpCodes.Nop);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Call, isEnabled); pickIl.Emit(OpCodes.Brfalse, pickFail);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, origin);
pickIl.Emit(OpCodes.Ldc_I4_M1); pickIl.Emit(OpCodes.Bne_Un, pickFail);
pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Ldc_I4_0); pickIl.Emit(OpCodes.Blt, pickFail);
pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Ldc_I4, 24); pickIl.Emit(OpCodes.Bge, pickFail);
void PickCheckArray(FieldReference field, int count)
{
    pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, field); pickIl.Emit(OpCodes.Brfalse, pickFail);
    pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, field); pickIl.Emit(OpCodes.Ldlen);
    pickIl.Emit(OpCodes.Conv_I4); pickIl.Emit(OpCodes.Ldc_I4, count);
    pickIl.Emit(count == PlayerRosterPatch.PlayerId ? OpCodes.Blt_Un : OpCodes.Bne_Un, pickFail);
}
PickCheckArray(bank, 24);
PickCheckArray(active, 4);
PickCheckArray(recruited, 24);
PickCheckArray(members, 4);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, bank); pickIl.Emit(OpCodes.Ldarg_1);
pickIl.Emit(OpCodes.Ldelem_Ref); pickIl.Emit(OpCodes.Stloc_0);
pickIl.Emit(OpCodes.Ldloc_0); pickIl.Emit(OpCodes.Brtrue, pickExisting);
pickIl.Emit(OpCodes.Newobj, member.Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0));
pickIl.Emit(OpCodes.Stloc_0);
pickIl.Emit(OpCodes.Ldloca_S, chooseHero.Body.Variables[1]); pickIl.Emit(OpCodes.Initobj, nullableJob);
pickIl.Emit(OpCodes.Ldloc_0); pickIl.Emit(OpCodes.Ldc_I4_0);
pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Call, nameForId);
pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Call, genderForId);
pickIl.Emit(OpCodes.Ldarg_1); // original JobID, never a class switch
pickIl.Emit(OpCodes.Ldloc_1); pickIl.Emit(OpCodes.Callvirt, memberSetup);
pickIl.Emit(OpCodes.Ldloc_0); pickIl.Emit(OpCodes.Call, ensureStartingLevel);
pickIl.Emit(OpCodes.Ldloc_0); pickIl.Emit(OpCodes.Callvirt, recoverHero);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, bank);
pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Ldloc_0); pickIl.Emit(OpCodes.Stelem_Ref);
pickIl.Append(pickExisting);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, members);
pickIl.Emit(OpCodes.Ldc_I4_0); pickIl.Emit(OpCodes.Ldloc_0); pickIl.Emit(OpCodes.Stelem_Ref);
pickIl.Emit(OpCodes.Ldloc_0); pickIl.Emit(OpCodes.Ldc_I4_1); pickIl.Emit(OpCodes.Stfld, isPresent);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, active);
pickIl.Emit(OpCodes.Ldc_I4_0); pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Stelem_I4);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldfld, recruited);
pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Ldc_I4_1); pickIl.Emit(OpCodes.Stelem_I1);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Stfld, origin);
pickIl.Emit(OpCodes.Ldarg_0); pickIl.Emit(OpCodes.Ldarg_1); pickIl.Emit(OpCodes.Stfld, leader);
pickIl.Emit(OpCodes.Ldc_I4_1); pickIl.Emit(OpCodes.Ret);
pickIl.Append(pickFail); pickIl.Emit(OpCodes.Ret);

// Register the independent hero record before adding it to any combat slot.
var registerHero = new MethodDefinition("HSRegisterHero",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
registerHero.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
registerHero.Body.InitLocals = true;
registerHero.Body.Variables.Add(new VariableDefinition(member));
registerHero.Body.Variables.Add(new VariableDefinition(nullableJob));
party.Methods.Add(registerHero);
var regIl = registerHero.Body.GetILProcessor();
var regFail = Instruction.Create(OpCodes.Ldc_I4_0);
var regAlreadyMade = Instruction.Create(OpCodes.Nop);
regIl.Emit(OpCodes.Ldarg_0); regIl.Emit(OpCodes.Ldfld, origin);
regIl.Emit(OpCodes.Ldc_I4_0); regIl.Emit(OpCodes.Blt, regFail);
regIl.Emit(OpCodes.Ldarg_1); regIl.Emit(OpCodes.Ldc_I4_0); regIl.Emit(OpCodes.Blt, regFail);
regIl.Emit(OpCodes.Ldarg_1); regIl.Emit(OpCodes.Ldc_I4, 24); regIl.Emit(OpCodes.Bge, regFail);
regIl.Emit(OpCodes.Ldarg_0); regIl.Emit(OpCodes.Ldfld, bank); regIl.Emit(OpCodes.Brfalse, regFail);
regIl.Emit(OpCodes.Ldarg_0); regIl.Emit(OpCodes.Ldfld, recruited); regIl.Emit(OpCodes.Brfalse, regFail);
regIl.Emit(OpCodes.Ldarg_0); regIl.Emit(OpCodes.Ldfld, bank);
regIl.Emit(OpCodes.Ldarg_1); regIl.Emit(OpCodes.Ldelem_Ref);
regIl.Emit(OpCodes.Stloc_0); regIl.Emit(OpCodes.Ldloc_0);
regIl.Emit(OpCodes.Brtrue, regAlreadyMade);
regIl.Emit(OpCodes.Newobj, member.Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0));
regIl.Emit(OpCodes.Stloc_0);
regIl.Emit(OpCodes.Ldloca_S, registerHero.Body.Variables[1]); regIl.Emit(OpCodes.Initobj, nullableJob);
regIl.Emit(OpCodes.Ldloc_0); regIl.Emit(OpCodes.Ldc_I4_0);
regIl.Emit(OpCodes.Ldarg_1); regIl.Emit(OpCodes.Call, nameForId);
regIl.Emit(OpCodes.Ldarg_1); regIl.Emit(OpCodes.Call, genderForId);
regIl.Emit(OpCodes.Ldarg_1);
regIl.Emit(OpCodes.Ldloc_1); regIl.Emit(OpCodes.Callvirt, memberSetup);
regIl.Emit(OpCodes.Ldloc_0); regIl.Emit(OpCodes.Call, ensureStartingLevel);
regIl.Emit(OpCodes.Ldloc_0); regIl.Emit(OpCodes.Callvirt, recoverHero);
regIl.Emit(OpCodes.Ldloc_0); regIl.Emit(OpCodes.Ldc_I4_0); regIl.Emit(OpCodes.Stfld, isPresent);
regIl.Emit(OpCodes.Ldarg_0); regIl.Emit(OpCodes.Ldfld, bank);
regIl.Emit(OpCodes.Ldarg_1); regIl.Emit(OpCodes.Ldloc_0); regIl.Emit(OpCodes.Stelem_Ref);
regIl.Append(regAlreadyMade);
regIl.Emit(OpCodes.Ldarg_0); regIl.Emit(OpCodes.Ldfld, recruited);
regIl.Emit(OpCodes.Ldarg_1); regIl.Emit(OpCodes.Ldc_I4_1); regIl.Emit(OpCodes.Stelem_I1);
regIl.Emit(OpCodes.Ldc_I4_1); regIl.Emit(OpCodes.Ret);
regIl.Append(regFail); regIl.Emit(OpCodes.Ret);

var onRecruitFlag = new MethodDefinition("HSOnRecruitFlag",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
onRecruitFlag.Parameters.Add(new ParameterDefinition("key", ParameterAttributes.None, module.TypeSystem.String));
onRecruitFlag.Parameters.Add(new ParameterDefinition("value", ParameterAttributes.None, module.TypeSystem.Boolean));
onRecruitFlag.Body.InitLocals = true;
onRecruitFlag.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
onRecruitFlag.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
party.Methods.Add(onRecruitFlag);
var flagIl = onRecruitFlag.Body.GetILProcessor();
var flagDone = Instruction.Create(OpCodes.Ret);
var startsWith = new MethodReference("StartsWith", module.TypeSystem.Boolean, module.TypeSystem.String) { HasThis = true };
startsWith.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
var substring = new MethodReference("Substring", module.TypeSystem.String, module.TypeSystem.String) { HasThis = true };
substring.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
var tryParse = new MethodReference("TryParse", module.TypeSystem.Boolean,
    new TypeReference("System", "Int32", module, core));
tryParse.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
tryParse.Parameters.Add(new ParameterDefinition(new ByReferenceType(module.TypeSystem.Int32)));
var arrayType = new TypeReference("System", "Array", module, module.TypeSystem.CoreLibrary);
var arrayIndexOf = new MethodReference("IndexOf", module.TypeSystem.Int32, arrayType);
arrayIndexOf.Parameters.Add(new ParameterDefinition(arrayType));
arrayIndexOf.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
flagIl.Emit(OpCodes.Ldarg_2); flagIl.Emit(OpCodes.Brfalse, flagDone);
flagIl.Emit(OpCodes.Ldarg_1); flagIl.Emit(OpCodes.Brfalse, flagDone);
flagIl.Emit(OpCodes.Ldarg_1); flagIl.Emit(OpCodes.Ldstr, "HS_Recruited_");
flagIl.Emit(OpCodes.Callvirt, startsWith); flagIl.Emit(OpCodes.Brfalse, flagDone);
flagIl.Emit(OpCodes.Ldarg_1); flagIl.Emit(OpCodes.Ldc_I4, 13);
flagIl.Emit(OpCodes.Callvirt, substring); flagIl.Emit(OpCodes.Ldloca_S, onRecruitFlag.Body.Variables[0]);
flagIl.Emit(OpCodes.Call, tryParse); flagIl.Emit(OpCodes.Brfalse, flagDone);
flagIl.Emit(OpCodes.Ldarg_0); flagIl.Emit(OpCodes.Ldloc_0);
flagIl.Emit(OpCodes.Call, chooseHero); flagIl.Emit(OpCodes.Brtrue, flagDone);
// Auto-fill only on the first recruitment. Returning an existing hero to
// reserve stays intentional even if the dialogue flag is written again.
flagIl.Emit(OpCodes.Ldloc_0); flagIl.Emit(OpCodes.Ldc_I4, 24);
flagIl.Emit(OpCodes.Bge_Un, flagDone);
flagIl.Emit(OpCodes.Ldarg_0); flagIl.Emit(OpCodes.Ldfld, recruited);
flagIl.Emit(OpCodes.Brfalse, flagDone);
flagIl.Emit(OpCodes.Ldarg_0); flagIl.Emit(OpCodes.Ldfld, recruited);
flagIl.Emit(OpCodes.Ldloc_0); flagIl.Emit(OpCodes.Ldelem_U1);
flagIl.Emit(OpCodes.Brtrue, flagDone);
flagIl.Emit(OpCodes.Ldarg_0); flagIl.Emit(OpCodes.Ldloc_0);
flagIl.Emit(OpCodes.Call, registerHero); flagIl.Emit(OpCodes.Brfalse, flagDone);
flagIl.Emit(OpCodes.Ldarg_0); flagIl.Emit(OpCodes.Ldfld, active);
flagIl.Emit(OpCodes.Brfalse, flagDone);
flagIl.Emit(OpCodes.Ldarg_0); flagIl.Emit(OpCodes.Ldfld, active);
flagIl.Emit(OpCodes.Ldc_I4_M1); flagIl.Emit(OpCodes.Box, module.TypeSystem.Int32);
flagIl.Emit(OpCodes.Call, arrayIndexOf); flagIl.Emit(OpCodes.Stloc_1);
flagIl.Emit(OpCodes.Ldloc_1); flagIl.Emit(OpCodes.Ldc_I4_0);
flagIl.Emit(OpCodes.Blt, flagDone);
flagIl.Emit(OpCodes.Ldarg_0); flagIl.Emit(OpCodes.Ldloc_0); flagIl.Emit(OpCodes.Ldloc_1);
flagIl.Emit(OpCodes.Call, swap); flagIl.Emit(OpCodes.Pop);
flagIl.Append(flagDone);
var variableType = module.GetType("Sang.PartyData.EntityVariableCollection") ??
    throw new InvalidOperationException("EntityVariableCollection absent");
var setGlobalFlag = variableType.Methods.Single(m => m.Name == "SetGlobalFlag");
// In the named campaign, Nan's charge must precede any new recruit flag.
var getGlobalFlag = variableType.Methods.Single(m => m.Name == "GetGlobalFlag");
var originalFlagSetter = setGlobalFlag.Body.Instructions[0];
InsertPrefix(setGlobalFlag,
    Instruction.Create(OpCodes.Ldarg_2), Instruction.Create(OpCodes.Brfalse, originalFlagSetter),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Brfalse, originalFlagSetter),
    Instruction.Create(OpCodes.Ldsfld, servicesParty), Instruction.Create(OpCodes.Ldfld, origin),
    Instruction.Create(OpCodes.Ldc_I4, 24), Instruction.Create(OpCodes.Bne_Un, originalFlagSetter),
    Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Brfalse, originalFlagSetter),
    Instruction.Create(OpCodes.Ldarg_1), Instruction.Create(OpCodes.Ldstr, "HS_Recruited_"),
    Instruction.Create(OpCodes.Callvirt, startsWith), Instruction.Create(OpCodes.Brfalse, originalFlagSetter),
    Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldstr, "THS_CONCORD_BEGUN"),
    Instruction.Create(OpCodes.Call, getGlobalFlag), Instruction.Create(OpCodes.Brtrue, originalFlagSetter),
    Instruction.Create(OpCodes.Ret));
var flagReturn = setGlobalFlag.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
var setterIl = setGlobalFlag.Body.GetILProcessor();
var setterStart = Instruction.Create(OpCodes.Ldsfld, servicesParty);
setterIl.InsertBefore(flagReturn, setterStart);
setterIl.InsertBefore(flagReturn, Instruction.Create(OpCodes.Brfalse, flagReturn));
setterIl.InsertBefore(flagReturn, Instruction.Create(OpCodes.Ldsfld, servicesParty));
setterIl.InsertBefore(flagReturn, Instruction.Create(OpCodes.Ldarg_1));
setterIl.InsertBefore(flagReturn, Instruction.Create(OpCodes.Ldarg_2));
setterIl.InsertBefore(flagReturn, Instruction.Create(OpCodes.Callvirt, onRecruitFlag));

// Hall origin selection is a preview until the center guide starts the game.
// A second choice removes the previous preview record and restores that NPC.
var previewHero = new MethodDefinition("HSPreviewHero",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
previewHero.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
party.Methods.Add(previewHero);
var previewIl = previewHero.Body.GetILProcessor();
var previewFail = Instruction.Create(OpCodes.Ldc_I4_0);
var previewSame = Instruction.Create(OpCodes.Ldc_I4_1);
var previewChoose = Instruction.Create(OpCodes.Ldarg_0);
previewIl.Emit(OpCodes.Ldarg_1); previewIl.Emit(OpCodes.Ldc_I4_0); previewIl.Emit(OpCodes.Blt, previewFail);
previewIl.Emit(OpCodes.Ldarg_1); previewIl.Emit(OpCodes.Ldc_I4, 24); previewIl.Emit(OpCodes.Bge, previewFail);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, bank); previewIl.Emit(OpCodes.Brfalse, previewFail);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, recruited); previewIl.Emit(OpCodes.Brfalse, previewFail);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, active); previewIl.Emit(OpCodes.Brfalse, previewFail);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, members); previewIl.Emit(OpCodes.Brfalse, previewFail);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, origin);
previewIl.Emit(OpCodes.Ldarg_1); previewIl.Emit(OpCodes.Beq, previewSame);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, origin);
previewIl.Emit(OpCodes.Ldc_I4_0); previewIl.Emit(OpCodes.Blt, previewChoose);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, members);
previewIl.Emit(OpCodes.Ldc_I4_0); previewIl.Emit(OpCodes.Ldelem_Ref);
previewIl.Emit(OpCodes.Ldc_I4_0); previewIl.Emit(OpCodes.Stfld, isPresent);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, recruited);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, origin);
previewIl.Emit(OpCodes.Ldc_I4_0); previewIl.Emit(OpCodes.Stelem_I1);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, bank);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, origin);
previewIl.Emit(OpCodes.Ldnull); previewIl.Emit(OpCodes.Stelem_Ref);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldfld, active);
previewIl.Emit(OpCodes.Ldc_I4_0); previewIl.Emit(OpCodes.Ldc_I4_M1); previewIl.Emit(OpCodes.Stelem_I4);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldc_I4_M1); previewIl.Emit(OpCodes.Stfld, origin);
previewIl.Emit(OpCodes.Ldarg_0); previewIl.Emit(OpCodes.Ldc_I4_M1); previewIl.Emit(OpCodes.Stfld, leader);
previewIl.Append(previewChoose);
previewIl.Emit(OpCodes.Ldarg_1); previewIl.Emit(OpCodes.Call, chooseHero); previewIl.Emit(OpCodes.Ret);
previewIl.Append(previewSame); previewIl.Emit(OpCodes.Ret);
previewIl.Append(previewFail); previewIl.Emit(OpCodes.Ret);

var onOriginChoice = new MethodDefinition("HSOnOriginChoice",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
onOriginChoice.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
onOriginChoice.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
party.Methods.Add(onOriginChoice);
var choiceIl = onOriginChoice.Body.GetILProcessor();
var choiceDone = Instruction.Create(OpCodes.Ret);
choiceIl.Emit(OpCodes.Ldarg_1); choiceIl.Emit(OpCodes.Ldstr, "HS_OriginChoice");
choiceIl.Emit(OpCodes.Call, equals); choiceIl.Emit(OpCodes.Brfalse, choiceDone);
choiceIl.Emit(OpCodes.Ldarg_2); choiceIl.Emit(OpCodes.Ldc_I4_1); choiceIl.Emit(OpCodes.Blt, choiceDone);
choiceIl.Emit(OpCodes.Ldarg_2); choiceIl.Emit(OpCodes.Ldc_I4, 24); choiceIl.Emit(OpCodes.Bgt, choiceDone);
choiceIl.Emit(OpCodes.Ldarg_0); choiceIl.Emit(OpCodes.Ldarg_2);
choiceIl.Emit(OpCodes.Ldc_I4_1); choiceIl.Emit(OpCodes.Sub);
choiceIl.Emit(OpCodes.Call, previewHero); choiceIl.Emit(OpCodes.Pop);
choiceIl.Append(choiceDone);
var setGlobalNumber = variableType.Methods.Single(m => m.Name == "SetGlobalNumber");
var numberReturn = setGlobalNumber.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
var originalNumberBranches = setGlobalNumber.Body.Instructions.Where(i => i.Operand == numberReturn).ToArray();
var numberIl = setGlobalNumber.Body.GetILProcessor();
var numberStart = Instruction.Create(OpCodes.Ldsfld, servicesParty);
numberIl.InsertBefore(numberReturn, numberStart);
numberIl.InsertBefore(numberReturn, Instruction.Create(OpCodes.Brfalse, numberReturn));
numberIl.InsertBefore(numberReturn, Instruction.Create(OpCodes.Ldsfld, servicesParty));
numberIl.InsertBefore(numberReturn, Instruction.Create(OpCodes.Ldarg_1));
numberIl.InsertBefore(numberReturn, Instruction.Create(OpCodes.Ldarg_2));
numberIl.InsertBefore(numberReturn, Instruction.Create(OpCodes.Callvirt, onOriginChoice));
foreach (var branch in originalNumberBranches)
    branch.Operand = numberStart;

// Save loading deserializes the four combat members and the roster bank as
// separate JSON objects. Reconnect each occupied slot to its bank record.
var rebindActive = new MethodDefinition("HSRebindActive",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
rebindActive.Body.InitLocals = true;
rebindActive.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
rebindActive.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
party.Methods.Add(rebindActive);
var rebindIl = rebindActive.Body.GetILProcessor();
var rebindDone = Instruction.Create(OpCodes.Ret);
var rebindCheck = Instruction.Create(OpCodes.Ldloc_0);
var rebindNext = Instruction.Create(OpCodes.Ldloc_0);
var rebindHasMember = Instruction.Create(OpCodes.Nop);
var rebindEmpty = Instruction.Create(OpCodes.Ldarg_0);
var rebindEmptyDone = Instruction.Create(OpCodes.Nop);
foreach (var (field, count) in new[] { (bank, 24), (active, 4), (members, 4) })
{
    rebindIl.Emit(OpCodes.Ldarg_0); rebindIl.Emit(OpCodes.Ldfld, field);
    rebindIl.Emit(OpCodes.Brfalse, rebindDone);
    rebindIl.Emit(OpCodes.Ldarg_0); rebindIl.Emit(OpCodes.Ldfld, field);
    rebindIl.Emit(OpCodes.Ldlen); rebindIl.Emit(OpCodes.Conv_I4);
    rebindIl.Emit(OpCodes.Ldc_I4, count);
    rebindIl.Emit(field == bank ? OpCodes.Blt_Un : OpCodes.Bne_Un, rebindDone);
}
rebindIl.Emit(OpCodes.Ldc_I4_0); rebindIl.Emit(OpCodes.Stloc_0);
rebindIl.Emit(OpCodes.Br, rebindCheck);
var rebindLoop = Instruction.Create(OpCodes.Ldarg_0);
rebindIl.Append(rebindLoop); rebindIl.Emit(OpCodes.Ldfld, active);
rebindIl.Emit(OpCodes.Ldloc_0); rebindIl.Emit(OpCodes.Ldelem_I4); rebindIl.Emit(OpCodes.Stloc_1);
rebindIl.Emit(OpCodes.Ldloc_1); rebindIl.Emit(OpCodes.Ldc_I4_0);
rebindIl.Emit(OpCodes.Blt, rebindEmpty);
rebindIl.Emit(OpCodes.Ldloc_1); rebindIl.Emit(OpCodes.Ldarg_0); rebindIl.Emit(OpCodes.Ldfld, bank);
rebindIl.Emit(OpCodes.Ldlen); rebindIl.Emit(OpCodes.Conv_I4); rebindIl.Emit(OpCodes.Bge_Un, rebindEmpty);
rebindIl.Emit(OpCodes.Ldarg_0); rebindIl.Emit(OpCodes.Ldfld, bank);
rebindIl.Emit(OpCodes.Ldloc_1); rebindIl.Emit(OpCodes.Ldelem_Ref);
rebindIl.Emit(OpCodes.Brtrue, rebindHasMember);
rebindIl.Emit(OpCodes.Br, rebindEmpty);
rebindIl.Append(rebindHasMember);
rebindIl.Emit(OpCodes.Ldarg_0); rebindIl.Emit(OpCodes.Ldfld, members);
rebindIl.Emit(OpCodes.Ldloc_0); rebindIl.Emit(OpCodes.Ldarg_0);
rebindIl.Emit(OpCodes.Ldfld, bank); rebindIl.Emit(OpCodes.Ldloc_1);
rebindIl.Emit(OpCodes.Ldelem_Ref); rebindIl.Emit(OpCodes.Stelem_Ref);
rebindIl.Emit(OpCodes.Ldarg_0); rebindIl.Emit(OpCodes.Ldfld, members);
rebindIl.Emit(OpCodes.Ldloc_0); rebindIl.Emit(OpCodes.Ldelem_Ref);
rebindIl.Emit(OpCodes.Ldc_I4_1); rebindIl.Emit(OpCodes.Stfld, isPresent);
rebindIl.Emit(OpCodes.Ldarg_0); rebindIl.Emit(OpCodes.Ldfld, members);
rebindIl.Emit(OpCodes.Ldloc_0); rebindIl.Emit(OpCodes.Ldelem_Ref);
rebindIl.Emit(OpCodes.Ldloc_0); rebindIl.Emit(OpCodes.Stfld, memberId);
rebindIl.Emit(OpCodes.Br, rebindNext);
// Old saves may retain the game's default three members with IsPresent=true.
// The serialized active IDs are authoritative for visible combat panels.
rebindIl.Append(rebindEmpty); rebindIl.Emit(OpCodes.Ldfld, members);
rebindIl.Emit(OpCodes.Ldloc_0); rebindIl.Emit(OpCodes.Ldelem_Ref);
rebindIl.Emit(OpCodes.Dup); rebindIl.Emit(OpCodes.Brfalse, rebindEmptyDone);
rebindIl.Emit(OpCodes.Ldc_I4_0); rebindIl.Emit(OpCodes.Stfld, isPresent);
rebindIl.Emit(OpCodes.Br, rebindNext);
rebindIl.Append(rebindEmptyDone); rebindIl.Emit(OpCodes.Pop);
rebindIl.Append(rebindNext); rebindIl.Emit(OpCodes.Ldc_I4_1);
rebindIl.Emit(OpCodes.Add); rebindIl.Emit(OpCodes.Stloc_0);
rebindIl.Append(rebindCheck); rebindIl.Emit(OpCodes.Ldc_I4_4);
rebindIl.Emit(OpCodes.Blt, rebindLoop);
rebindIl.Append(rebindDone);
var postLoad = party.Methods.Single(m => m.Name == "PostLoad" && m.Parameters.Count == 3);
// The native loader populates an existing Party. A save without roster
// fields must not inherit the roster from the previous load.
var resetLoadedRoster = new MethodDefinition("HSResetLoadedRoster",
    MethodAttributes.Assembly | MethodAttributes.HideBySig, module.TypeSystem.Void);
party.Methods.Add(resetLoadedRoster);
var resetLoadIl = resetLoadedRoster.Body.GetILProcessor();
foreach (var field in new[] { bank, active, recruited })
{
    resetLoadIl.Emit(OpCodes.Ldarg_0); resetLoadIl.Emit(OpCodes.Ldnull); resetLoadIl.Emit(OpCodes.Stfld, field);
}
foreach (var field in new[] { origin, leader })
{
    resetLoadIl.Emit(OpCodes.Ldarg_0); resetLoadIl.Emit(OpCodes.Ldc_I4_M1); resetLoadIl.Emit(OpCodes.Stfld, field);
}
resetLoadIl.Emit(OpCodes.Ret);
var loadSave = module.GetType("Sang.PartyData.SaveDataManager").Methods.Single(m => m.Name == "Load");
var nativePartySetup = party.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 0);
var loadSetup = loadSave.Body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt && i.Operand == nativePartySetup);
var loadSaveIl = loadSave.Body.GetILProcessor();
var loadTarget = Instruction.Create(OpCodes.Ldarg_2);
loadSaveIl.InsertAfter(loadSetup, loadTarget);
loadSaveIl.InsertAfter(loadTarget, Instruction.Create(OpCodes.Call, resetLoadedRoster));

var sanitizeParty = party.Methods.Single(m => m.Name == "Sanitize");
var sanitizeMember = member.Methods.Single(m => m.Name == "Sanitize");
var refreshStats = battlerBase.Methods.Single(m => m.Name == "RecalcStats");
var memberStats = battlerBase.Fields.Single(f => f.Name == "Stats");

// Loaded roster records are the authoritative members. Bind them before
// native sanitization so active heroes use the game's normal load path.
// Reserve heroes also need native sanitization before they can be swapped in.
var repairRosterStats = new MethodDefinition("HSRepairRosterStats",
    MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
repairRosterStats.Body.InitLocals = true;
repairRosterStats.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
repairRosterStats.Body.Variables.Add(new VariableDefinition(member));
party.Methods.Add(repairRosterStats);
var repairIl = repairRosterStats.Body.GetILProcessor();
var repairDone = Instruction.Create(OpCodes.Ret);
var repairCheck = Instruction.Create(OpCodes.Ldloc_0);
var repairNext = Instruction.Create(OpCodes.Ldloc_0);
var repairLoop = Instruction.Create(OpCodes.Ldarg_0);
var repairVitals = Instruction.Create(OpCodes.Ldloc_1);
repairIl.Emit(OpCodes.Ldarg_0); repairIl.Emit(OpCodes.Ldfld, bank); repairIl.Emit(OpCodes.Brfalse, repairDone);
repairIl.Emit(OpCodes.Ldc_I4_0); repairIl.Emit(OpCodes.Stloc_0); repairIl.Emit(OpCodes.Br, repairCheck);
repairIl.Append(repairLoop); repairIl.Emit(OpCodes.Ldfld, bank);
repairIl.Emit(OpCodes.Ldloc_0); repairIl.Emit(OpCodes.Ldelem_Ref); repairIl.Emit(OpCodes.Stloc_1);
repairIl.Emit(OpCodes.Ldloc_1); repairIl.Emit(OpCodes.Brfalse, repairNext);
repairIl.Emit(OpCodes.Ldarg_0); repairIl.Emit(OpCodes.Ldfld, members); repairIl.Emit(OpCodes.Ldloc_1);
repairIl.Emit(OpCodes.Call, arrayIndexOf); repairIl.Emit(OpCodes.Ldc_I4_0);
repairIl.Emit(OpCodes.Bge, repairVitals);
repairIl.Emit(OpCodes.Ldloc_1); repairIl.Emit(OpCodes.Ldc_I4_0); repairIl.Emit(OpCodes.Stfld, isPresent);
repairIl.Emit(OpCodes.Ldloc_1); repairIl.Emit(OpCodes.Callvirt, sanitizeMember);
repairIl.Append(repairVitals); repairIl.Emit(OpCodes.Call, ensureStartingLevel);
repairIl.Emit(OpCodes.Ldloc_1); repairIl.Emit(OpCodes.Callvirt, refreshStats);
foreach (var (current, statName) in new[] { (hpCurrent, "HP"), (mpCurrent, "MP") })
{
    var maximum = memberStats.FieldType.Resolve().Fields.Single(f => f.Name == statName);
    repairIl.Emit(OpCodes.Ldloc_1); repairIl.Emit(OpCodes.Ldloc_1); repairIl.Emit(OpCodes.Ldfld, current);
    repairIl.Emit(OpCodes.Ldc_I4_0); repairIl.Emit(OpCodes.Call, maxInt);
    repairIl.Emit(OpCodes.Ldloc_1); repairIl.Emit(OpCodes.Ldfld, memberStats); repairIl.Emit(OpCodes.Ldfld, maximum);
    repairIl.Emit(OpCodes.Call, minInt); repairIl.Emit(OpCodes.Stfld, current);
}
repairIl.Append(repairNext); repairIl.Emit(OpCodes.Ldc_I4_1); repairIl.Emit(OpCodes.Add); repairIl.Emit(OpCodes.Stloc_0);
repairIl.Append(repairCheck); repairIl.Emit(OpCodes.Ldarg_0); repairIl.Emit(OpCodes.Ldfld, bank);
repairIl.Emit(OpCodes.Ldlen); repairIl.Emit(OpCodes.Conv_I4); repairIl.Emit(OpCodes.Blt, repairLoop);
repairIl.Append(repairDone);

var sanitizeLoadedParty = new MethodDefinition("HSSanitizeLoadedParty",
    MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
party.Methods.Add(sanitizeLoadedParty);
var sanitizeLoadIl = sanitizeLoadedParty.Body.GetILProcessor();
sanitizeLoadIl.Emit(OpCodes.Ldarg_0); sanitizeLoadIl.Emit(OpCodes.Call, rebindActive);
sanitizeLoadIl.Emit(OpCodes.Ldarg_0); sanitizeLoadIl.Emit(OpCodes.Call, sanitizeParty);
sanitizeLoadIl.Emit(OpCodes.Ldarg_0);
sanitizeLoadIl.Emit(OpCodes.Call, repairRosterStats);
sanitizeLoadIl.Emit(OpCodes.Ret);
postLoad.Body.Instructions.Single(i => i.OpCode == OpCodes.Call && i.Operand == sanitizeParty).Operand = sanitizeLoadedParty;
var postLoadRet = postLoad.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
var postLoadIl = postLoad.Body.GetILProcessor();
postLoadIl.InsertBefore(postLoadRet, Instruction.Create(OpCodes.Ldarg_0));
postLoadIl.InsertBefore(postLoadRet, Instruction.Create(OpCodes.Call, rebindActive));
// The game reapplies its four-member limit after loading mods or changing
// options. That routine can mark empty native slots present again.
var applyGameplayFlags = party.Methods.Single(m => m.Name == "ApplyGameplayFlags" && m.Parameters.Count == 0);
var applyFlagsRet = applyGameplayFlags.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
var applyFlagsIl = applyGameplayFlags.Body.GetILProcessor();
var applyFlagsRebind = Instruction.Create(OpCodes.Ldarg_0);
applyFlagsIl.InsertBefore(applyFlagsRet, applyFlagsRebind);
applyFlagsIl.InsertBefore(applyFlagsRet, Instruction.Create(OpCodes.Call, rebindActive));
foreach (var branch in applyGameplayFlags.Body.Instructions.Where(i => i.Operand == applyFlagsRet))
    branch.Operand = applyFlagsRebind;

// Party in the safe-field menu reuses the game's native member-selector
// window, menu cursor, scrolling and controller input. Its ordinary four-slot
// mode is restored whenever the Party screen closes.
var fieldMenuType = module.GetType("Sang.Window.Field.Menu.WindowFieldMenu")!;
var memberSelectType = module.GetType("Sang.Window.Field.Menu.WindowMemberSelect")!;
var menuType = module.GetType("Sang.Window.Menu")!;
var itemBaseType = module.GetType("Sang.Window.MenuItemBase")!;
var headerType = module.GetType("Sang.Window.Shared.MenuItemHeader")!;
var inputType = module.GetType("Sang.Input.InputState")!;
var menuField = baseWindow.Fields.Single(f => f.Name == "Menu");
var menuItemsField = menuType.Fields.Single(f => f.Name == "Items");
var itemListType = menuItemsField.FieldType;
var selectedIndexGetter = menuType.Methods.Single(m => m.Name == "get_SelectedIndex");
var selectedIndexSetter = menuType.Methods.Single(m => m.Name == "set_SelectedIndex");
var selectedItemGetter = menuType.Methods.Single(m => m.Name == "get_SelectedItem");
var menuSetup = menuType.Methods.Single(m => m.Name == "Setup");
var baseSetup = baseWindow.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 0);
var baseUpdateInput = baseWindow.Methods.Single(m => m.Name == "UpdateInput");
var headerCtor = headerType.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 1);
var listCtor = (MethodReference)fieldMenuType.Methods.Single(m => m.IsConstructor).Body.Instructions
    .Single(i => i.OpCode == OpCodes.Newobj && i.Operand is MethodReference mr &&
        mr.DeclaringType.FullName == itemListType.FullName).Operand;
var listAdd = (MethodReference)fieldMenuType.Methods.Single(m => m.IsConstructor).Body.Instructions
    .First(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference mr &&
        mr.Name == "Add" && mr.DeclaringType.FullName == itemListType.FullName).Operand;
var listRemove = (MethodReference)fieldMenuType.Methods.Single(m => m.Name == "RefreshContent").Body.Instructions
    .First(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference mr &&
        mr.Name == "Remove" && mr.DeclaringType.FullName == itemListType.FullName).Operand;
var stockItemGetter = (MethodReference)selectedItemGetter.Body.Instructions
    .Single(i => i.Operand is MethodReference mr && mr.Name == "get_Item" && mr.DeclaringType.FullName == itemListType.FullName).Operand;
var insertMenuItem = new MethodReference("Insert", module.TypeSystem.Void, itemListType) { HasThis = true };
insertMenuItem.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
insertMenuItem.Parameters.Add(new ParameterDefinition(listAdd.Parameters[0].ParameterType));
var selectableField = itemBaseType.Fields.Single(f => f.Name == "IsSelectable");
var inputArrayField = inputType.Fields.Single(f => f.Name == "Input");
var partyItem = new FieldDefinition("HSPartyItem", FieldAttributes.Public, headerType);
fieldMenuType.Fields.Add(partyItem);
var partyMode = new FieldDefinition("HSPartyMode", FieldAttributes.Public, module.TypeSystem.Boolean);
var partyStage = new FieldDefinition("HSPartyStage", FieldAttributes.Public, module.TypeSystem.Int32);
var partySlot = new FieldDefinition("HSPartySlot", FieldAttributes.Public, module.TypeSystem.Int32);
var originalItems = new FieldDefinition("HSOriginalItems", FieldAttributes.Public, itemListType);
memberSelectType.Fields.Add(partyMode);
memberSelectType.Fields.Add(partyStage);
memberSelectType.Fields.Add(partySlot);
memberSelectType.Fields.Add(originalItems);

// Place Party before Save and route both commands by the selected item.
const int stockSaveRow = 8;
var stockSaveItem = new FieldDefinition("HSStockSaveItem", FieldAttributes.Private, itemBaseType);
fieldMenuType.Fields.Add(stockSaveItem);
var fieldCtor = fieldMenuType.Methods.Single(m => m.IsConstructor && !m.IsStatic);
var dismountField = fieldMenuType.Fields.Single(f => f.Name == "_menuItemDismount");
var dismountLoad = fieldCtor.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldfld && i.Operand == dismountField);
var dismountAdd = dismountLoad.Next!;
if (dismountAdd.OpCode != OpCodes.Callvirt || ((MethodReference)dismountAdd.Operand).Name != "Add")
    throw new InvalidOperationException("Field menu layout changed");
var fieldCtorIl = fieldCtor.Body.GetILProcessor();
var afterDismount = dismountAdd.Next!;
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Ldarg_0));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Ldstr, "Party"));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Newobj, headerCtor));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Stfld, partyItem));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Ldarg_0));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Ldloc_0));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Ldc_I4, stockSaveRow));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Callvirt, stockItemGetter));
fieldCtorIl.InsertBefore(afterDismount, Instruction.Create(OpCodes.Stfld, stockSaveItem));

var refreshPartyItem = new MethodDefinition("HSRefreshPartyItem",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
fieldMenuType.Methods.Add(refreshPartyItem);
var refreshItemIl = refreshPartyItem.Body.GetILProcessor();
var layoutFieldMenu = Instruction.Create(OpCodes.Ldarg_0);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, menuField);
refreshItemIl.Emit(OpCodes.Ldfld, menuItemsField);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, partyItem);
refreshItemIl.Emit(OpCodes.Callvirt, listRemove); refreshItemIl.Emit(OpCodes.Pop);
refreshItemIl.Emit(OpCodes.Ldsfld, servicesParty); refreshItemIl.Emit(OpCodes.Brfalse, layoutFieldMenu);
// The bank belongs to the loaded save. The mod change list may be rebuilt during reload.
refreshItemIl.Emit(OpCodes.Ldsfld, servicesParty); refreshItemIl.Emit(OpCodes.Ldfld, bank);
refreshItemIl.Emit(OpCodes.Brfalse, layoutFieldMenu);
// Save inherits the stock menu's compact equipment-group spacing. Party
// needs the same offset so the next row does not draw over it.
var itemOffsetY = itemBaseType.Fields.Single(f => f.Name == "OffsetY");
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, partyItem);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, stockSaveItem);
refreshItemIl.Emit(OpCodes.Ldfld, itemOffsetY); refreshItemIl.Emit(OpCodes.Stfld, itemOffsetY);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, menuField);
refreshItemIl.Emit(OpCodes.Ldfld, menuItemsField);
refreshItemIl.Emit(OpCodes.Ldc_I4, stockSaveRow);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, partyItem);
refreshItemIl.Emit(OpCodes.Callvirt, insertMenuItem);
// Update the menu's draw/scroll range and cursor for the final list.
var menuLines = menuType.Fields.Single(f => f.Name == "LinesCount");
var menuCount = (MethodReference)menuSetup.Body.Instructions.First(i =>
    i.Operand is MethodReference m && m.Name == "get_Count" && m.DeclaringType.FullName == itemListType.FullName).Operand;
refreshItemIl.Append(layoutFieldMenu); refreshItemIl.Emit(OpCodes.Ldfld, menuField);
refreshItemIl.Emit(OpCodes.Ldfld, menuItemsField);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, dismountField);
refreshItemIl.Emit(OpCodes.Callvirt, listRemove); refreshItemIl.Emit(OpCodes.Pop);
var sizeRows = Instruction.Create(OpCodes.Ldarg_0);
refreshItemIl.Emit(OpCodes.Ldsfld, activeOwl); refreshItemIl.Emit(OpCodes.Brfalse, sizeRows);
refreshItemIl.Emit(OpCodes.Ldsfld, activeOwl); refreshItemIl.Emit(OpCodes.Ldfld, playerEntity);
refreshItemIl.Emit(OpCodes.Callvirt, canLandOwl); refreshItemIl.Emit(OpCodes.Brfalse, sizeRows);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, menuField);
refreshItemIl.Emit(OpCodes.Ldfld, menuItemsField);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, dismountField);
refreshItemIl.Emit(OpCodes.Callvirt, (MethodReference)dismountAdd.Operand);
refreshItemIl.Append(sizeRows); refreshItemIl.Emit(OpCodes.Ldfld, menuField);
refreshItemIl.Emit(OpCodes.Dup); refreshItemIl.Emit(OpCodes.Dup);
refreshItemIl.Emit(OpCodes.Ldfld, menuItemsField); refreshItemIl.Emit(OpCodes.Callvirt, menuCount);
refreshItemIl.Emit(OpCodes.Stfld, menuLines); refreshItemIl.Emit(OpCodes.Callvirt, menuSetup);
// The optional Land command changes the row count after construction.
var setFieldHeight = baseWindow.Methods.Single(m => m.Name == "SetHeight" && m.Parameters.Count == 1);
setFieldHeight.IsAssembly = true;
refreshItemIl.Emit(OpCodes.Ldarg_0);
refreshItemIl.Emit(OpCodes.Ldarg_0); refreshItemIl.Emit(OpCodes.Ldfld, menuField);
refreshItemIl.Emit(OpCodes.Ldfld, menuLines); refreshItemIl.Emit(OpCodes.Call, setFieldHeight);
refreshItemIl.Emit(OpCodes.Ret);

// Remove the stock row after its constructor styling pass and before the
// list is used by Menu. Populate Party as soon as the field menu is created.
var setMenu = fieldCtor.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
    i.Operand is MethodReference method && method.Name == "SetMenu" && method.DeclaringType.FullName == baseWindow.FullName);
fieldCtorIl.InsertBefore(setMenu, Instruction.Create(OpCodes.Dup));
fieldCtorIl.InsertBefore(setMenu, Instruction.Create(OpCodes.Ldarg_0));
fieldCtorIl.InsertBefore(setMenu, Instruction.Create(OpCodes.Ldfld, dismountField));
fieldCtorIl.InsertBefore(setMenu, Instruction.Create(OpCodes.Callvirt, listRemove));
fieldCtorIl.InsertBefore(setMenu, Instruction.Create(OpCodes.Pop));
var afterSetMenu = setMenu.Next!;
fieldCtorIl.InsertBefore(afterSetMenu, Instruction.Create(OpCodes.Ldarg_0));
fieldCtorIl.InsertBefore(afterSetMenu, Instruction.Create(OpCodes.Call, refreshPartyItem));

var fieldRefresh = fieldMenuType.Methods.Single(m => m.Name == "RefreshContent");
var readMount = fieldRefresh.Body.Instructions.Single(i =>
    i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference f && f.Name == "MountType");
var mountBranch = readMount.Next!;
if (mountBranch.OpCode != OpCodes.Brfalse_S || mountBranch.Operand is not Instruction refreshInsert ||
    refreshInsert.Previous?.Operand is not MethodReference addDismount || addDismount.Name != "Add")
    throw new InvalidOperationException("Field menu mount refresh changed");
var fieldRefreshIl = fieldRefresh.Body.GetILProcessor();
for (var instruction = readMount; instruction != refreshInsert;)
{
    var next = instruction.Next!;
    fieldRefreshIl.Remove(instruction);
    instruction = next;
}
fieldRefreshIl.InsertBefore(refreshInsert, Instruction.Create(OpCodes.Ldarg_0));
fieldRefreshIl.InsertBefore(refreshInsert, Instruction.Create(OpCodes.Call, refreshPartyItem));

// Use the game's selectable member card, which draws through the same
// WindowHelper renderer as the field menu's read-only summaries.
var memberCard = module.GetType("Sang.Window.Field.Shared.MenuItemMemberSelect")!;
var memberCardCtor = memberCard.Methods.Single(m => m.IsConstructor && !m.IsStatic);
var reserveHeroId = new FieldDefinition("HSReserveHeroId", FieldAttributes.Public, module.TypeSystem.Int32);
memberCard.Fields.Add(reserveHeroId);
var drawMemberCard = memberCard.Methods.Single(m => m.Name == "Draw");
var presenceBranch = drawMemberCard.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldfld && i.Operand == isPresent).Next!;
if (presenceBranch.OpCode != OpCodes.Brfalse_S || presenceBranch.Operand is not Instruction skipMemberCard)
    throw new InvalidOperationException("Member card presence check changed");
var drawCardIl = drawMemberCard.Body.GetILProcessor();
var paintMemberCard = presenceBranch.Next!;
presenceBranch.OpCode = OpCodes.Brtrue;
presenceBranch.Operand = paintMemberCard;
drawCardIl.InsertBefore(paintMemberCard, Instruction.Create(OpCodes.Ldarg_0));
drawCardIl.InsertBefore(paintMemberCard, Instruction.Create(OpCodes.Ldfld, reserveHeroId));
drawCardIl.InsertBefore(paintMemberCard, Instruction.Create(OpCodes.Brfalse, skipMemberCard));

var partyRefreshContent = new MethodDefinition("HSPartyRefreshContent",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
partyRefreshContent.Body.InitLocals = true;
partyRefreshContent.Body.Variables.Add(new VariableDefinition(itemListType));
partyRefreshContent.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
partyRefreshContent.Body.Variables.Add(new VariableDefinition(member));
memberSelectType.Methods.Add(partyRefreshContent);
var partyContentIl = partyRefreshContent.Body.GetILProcessor();
var rosterStage = Instruction.Create(OpCodes.Nop);
var menuReady = Instruction.Create(OpCodes.Nop);
partyContentIl.Emit(OpCodes.Newobj, listCtor); partyContentIl.Emit(OpCodes.Stloc_0);
partyContentIl.Emit(OpCodes.Ldarg_0); partyContentIl.Emit(OpCodes.Ldfld, partyStage);
partyContentIl.Emit(OpCodes.Brtrue, rosterStage);
for (var slotIndex = 0; slotIndex < 4; slotIndex++)
{
    var emptySlot = Instruction.Create(OpCodes.Ldstr, $"Add Member to Slot {slotIndex + 1}");
    var addSlot = Instruction.Create(OpCodes.Callvirt, listAdd);
    partyContentIl.Emit(OpCodes.Ldloc_0);
    partyContentIl.Emit(OpCodes.Ldsfld, servicesParty);
    partyContentIl.Emit(OpCodes.Ldfld, active);
    partyContentIl.Emit(OpCodes.Ldc_I4, slotIndex);
    partyContentIl.Emit(OpCodes.Ldelem_I4);
    partyContentIl.Emit(OpCodes.Ldc_I4_0);
    partyContentIl.Emit(OpCodes.Blt, emptySlot);
    partyContentIl.Emit(OpCodes.Ldsfld, servicesParty);
    partyContentIl.Emit(OpCodes.Ldfld, members);
    partyContentIl.Emit(OpCodes.Ldc_I4, slotIndex);
    partyContentIl.Emit(OpCodes.Ldelem_Ref);
    partyContentIl.Emit(OpCodes.Newobj, memberCardCtor);
    partyContentIl.Emit(OpCodes.Br, addSlot);
    partyContentIl.Append(emptySlot);
    partyContentIl.Emit(OpCodes.Newobj, headerCtor);
    partyContentIl.Append(addSlot);
}
partyContentIl.Emit(OpCodes.Br, menuReady);
partyContentIl.Append(rosterStage);
var reserveLoopInit = Instruction.Create(OpCodes.Ldc_I4_0);
var reserveLoopCheck = Instruction.Create(OpCodes.Ldloc_1);
var reserveLoop = Instruction.Create(OpCodes.Ldsfld, servicesParty);
var nextReserve = Instruction.Create(OpCodes.Ldloc_1);
partyContentIl.Emit(OpCodes.Ldsfld, servicesParty);
partyContentIl.Emit(OpCodes.Ldfld, active);
partyContentIl.Emit(OpCodes.Ldarg_0); partyContentIl.Emit(OpCodes.Ldfld, partySlot);
partyContentIl.Emit(OpCodes.Ldelem_I4); partyContentIl.Emit(OpCodes.Ldc_I4_0);
partyContentIl.Emit(OpCodes.Blt, reserveLoopInit);
// Keep the last active member in place. Every displayed removal action can succeed.
partyContentIl.Emit(OpCodes.Ldc_I4_0);
for (int slotIndex = 0; slotIndex < 4; slotIndex++)
{
    partyContentIl.Emit(OpCodes.Ldsfld, servicesParty); partyContentIl.Emit(OpCodes.Ldfld, active);
    partyContentIl.Emit(OpCodes.Ldc_I4, slotIndex); partyContentIl.Emit(OpCodes.Ldelem_I4);
    partyContentIl.Emit(OpCodes.Ldc_I4_0); partyContentIl.Emit(OpCodes.Clt);
    partyContentIl.Emit(OpCodes.Ldc_I4_0); partyContentIl.Emit(OpCodes.Ceq); partyContentIl.Emit(OpCodes.Add);
}
partyContentIl.Emit(OpCodes.Ldc_I4_1); partyContentIl.Emit(OpCodes.Ble, reserveLoopInit);
partyContentIl.Emit(OpCodes.Ldloc_0);
partyContentIl.Emit(OpCodes.Ldstr, "Remove from slot");
partyContentIl.Emit(OpCodes.Newobj, headerCtor);
partyContentIl.Emit(OpCodes.Callvirt, listAdd);
partyContentIl.Append(reserveLoopInit); partyContentIl.Emit(OpCodes.Stloc_1);
partyContentIl.Emit(OpCodes.Br, reserveLoopCheck);
partyContentIl.Append(reserveLoop); partyContentIl.Emit(OpCodes.Ldfld, recruited);
partyContentIl.Emit(OpCodes.Ldloc_1); partyContentIl.Emit(OpCodes.Ldelem_U1);
partyContentIl.Emit(OpCodes.Brfalse, nextReserve);
partyContentIl.Emit(OpCodes.Ldsfld, servicesParty); partyContentIl.Emit(OpCodes.Ldfld, active);
partyContentIl.Emit(OpCodes.Ldloc_1); partyContentIl.Emit(OpCodes.Box, module.TypeSystem.Int32);
partyContentIl.Emit(OpCodes.Call, arrayIndexOf); partyContentIl.Emit(OpCodes.Ldc_I4_0);
partyContentIl.Emit(OpCodes.Bge, nextReserve);
partyContentIl.Emit(OpCodes.Ldsfld, servicesParty); partyContentIl.Emit(OpCodes.Ldfld, bank);
partyContentIl.Emit(OpCodes.Ldloc_1); partyContentIl.Emit(OpCodes.Ldelem_Ref);
partyContentIl.Emit(OpCodes.Stloc_2); partyContentIl.Emit(OpCodes.Ldloc_2);
partyContentIl.Emit(OpCodes.Brfalse, nextReserve);
partyContentIl.Emit(OpCodes.Ldloc_0); partyContentIl.Emit(OpCodes.Ldloc_2);
partyContentIl.Emit(OpCodes.Newobj, memberCardCtor);
// Zero is reserved for stock cards. A reserve card carries its canonical
// hero ID plus one, independently of its visible row or scroll position.
partyContentIl.Emit(OpCodes.Dup); partyContentIl.Emit(OpCodes.Ldloc_1);
partyContentIl.Emit(OpCodes.Ldc_I4_1); partyContentIl.Emit(OpCodes.Add);
partyContentIl.Emit(OpCodes.Stfld, reserveHeroId);
partyContentIl.Emit(OpCodes.Callvirt, listAdd);
partyContentIl.Append(nextReserve); partyContentIl.Emit(OpCodes.Ldc_I4_1);
partyContentIl.Emit(OpCodes.Add); partyContentIl.Emit(OpCodes.Stloc_1);
partyContentIl.Append(reserveLoopCheck); partyContentIl.Emit(OpCodes.Ldsfld, servicesParty);
partyContentIl.Emit(OpCodes.Ldfld, recruited); partyContentIl.Emit(OpCodes.Ldlen); partyContentIl.Emit(OpCodes.Conv_I4);
partyContentIl.Emit(OpCodes.Blt, reserveLoop);
partyContentIl.Emit(OpCodes.Ldloc_0); partyContentIl.Emit(OpCodes.Callvirt, menuCount);
partyContentIl.Emit(OpCodes.Brtrue, menuReady);
partyContentIl.Emit(OpCodes.Ldloc_0);
partyContentIl.Emit(OpCodes.Ldstr, "No reserve members");
partyContentIl.Emit(OpCodes.Newobj, headerCtor);
partyContentIl.Emit(OpCodes.Dup); partyContentIl.Emit(OpCodes.Ldc_I4_0);
partyContentIl.Emit(OpCodes.Stfld, selectableField);
partyContentIl.Emit(OpCodes.Callvirt, listAdd);
partyContentIl.Append(menuReady);
partyContentIl.Emit(OpCodes.Ldarg_0); partyContentIl.Emit(OpCodes.Ldfld, menuField);
partyContentIl.Emit(OpCodes.Ldloc_0); partyContentIl.Emit(OpCodes.Stfld, menuItemsField);
var selectFirstReserve = Instruction.Create(OpCodes.Ldc_I4_0);
var setPartyCursor = Instruction.Create(OpCodes.Callvirt, selectedIndexSetter);
partyContentIl.Emit(OpCodes.Ldarg_0); partyContentIl.Emit(OpCodes.Ldfld, menuField);
partyContentIl.Emit(OpCodes.Ldarg_0); partyContentIl.Emit(OpCodes.Ldfld, partyStage);
partyContentIl.Emit(OpCodes.Brtrue, selectFirstReserve);
partyContentIl.Emit(OpCodes.Ldarg_0); partyContentIl.Emit(OpCodes.Ldfld, partySlot);
partyContentIl.Emit(OpCodes.Br, setPartyCursor);
partyContentIl.Append(selectFirstReserve);
// The native index setter also updates the scroll position and calls Setup.
partyContentIl.Append(setPartyCursor);
partyContentIl.Emit(OpCodes.Ret);

var partyRefreshView = new MethodDefinition("HSPartyRefreshView",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
memberSelectType.Methods.Add(partyRefreshView);
var memberBackground = memberSelectType.Fields.Single(f => f.Name == "_windowMenuBackground");
var memberSummary = memberSelectType.Fields.Single(f => f.Name == "_windowPartySummary");
var setupMinimal = memberBackground.FieldType.Resolve()!.Methods.Single(m => m.Name == "Setup_Minimal");
var windowState = baseWindow.Fields.Single(f => f.Name == "State");
var partyViewIl = partyRefreshView.Body.GetILProcessor();
partyViewIl.Emit(OpCodes.Ldarg_0); partyViewIl.Emit(OpCodes.Ldfld, memberBackground);
partyViewIl.Emit(OpCodes.Callvirt, setupMinimal);
partyViewIl.Emit(OpCodes.Ldarg_0); partyViewIl.Emit(OpCodes.Ldfld, memberSummary);
partyViewIl.Emit(OpCodes.Ldc_I4_3); partyViewIl.Emit(OpCodes.Stfld, windowState);
partyViewIl.Emit(OpCodes.Ret);

var memberRefresh = memberSelectType.Methods.Single(m => m.Name == "RefreshContent");
var memberRefreshIl = memberRefresh.Body.GetILProcessor();
var memberRefreshStart = memberRefresh.Body.Instructions[0];
memberRefreshIl.InsertBefore(memberRefreshStart, Instruction.Create(OpCodes.Ldarg_0));
memberRefreshIl.InsertBefore(memberRefreshStart, Instruction.Create(OpCodes.Ldfld, partyMode));
memberRefreshIl.InsertBefore(memberRefreshStart, Instruction.Create(OpCodes.Brfalse, memberRefreshStart));
memberRefreshIl.InsertBefore(memberRefreshStart, Instruction.Create(OpCodes.Ldarg_0));
memberRefreshIl.InsertBefore(memberRefreshStart, Instruction.Create(OpCodes.Call, partyRefreshContent));
memberRefreshIl.InsertBefore(memberRefreshStart, Instruction.Create(OpCodes.Ret));
var memberView = memberSelectType.Methods.Single(m => m.Name == "RefreshView");
var memberViewIl = memberView.Body.GetILProcessor();
var memberViewStart = memberView.Body.Instructions[0];
memberViewIl.InsertBefore(memberViewStart, Instruction.Create(OpCodes.Ldarg_0));
memberViewIl.InsertBefore(memberViewStart, Instruction.Create(OpCodes.Ldfld, partyMode));
memberViewIl.InsertBefore(memberViewStart, Instruction.Create(OpCodes.Brfalse, memberViewStart));
memberViewIl.InsertBefore(memberViewStart, Instruction.Create(OpCodes.Ldarg_0));
memberViewIl.InsertBefore(memberViewStart, Instruction.Create(OpCodes.Call, partyRefreshView));
memberViewIl.InsertBefore(memberViewStart, Instruction.Create(OpCodes.Ret));

var partySetup = new MethodDefinition("HSPartySetup",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
memberSelectType.Methods.Add(partySetup);
var partySetupIl = partySetup.Body.GetILProcessor();
partySetupIl.Emit(OpCodes.Ldarg_0); partySetupIl.Emit(OpCodes.Ldarg_0);
partySetupIl.Emit(OpCodes.Ldfld, menuField); partySetupIl.Emit(OpCodes.Ldfld, menuItemsField);
partySetupIl.Emit(OpCodes.Stfld, originalItems);
partySetupIl.Emit(OpCodes.Ldarg_0); partySetupIl.Emit(OpCodes.Ldc_I4_1);
partySetupIl.Emit(OpCodes.Stfld, partyMode);
partySetupIl.Emit(OpCodes.Ldarg_0); partySetupIl.Emit(OpCodes.Ldc_I4_0);
partySetupIl.Emit(OpCodes.Stfld, partyStage);
partySetupIl.Emit(OpCodes.Ldarg_0); partySetupIl.Emit(OpCodes.Ldc_I4_0);
partySetupIl.Emit(OpCodes.Stfld, partySlot);
partySetupIl.Emit(OpCodes.Ldarg_0); partySetupIl.Emit(OpCodes.Call, baseSetup);
partySetupIl.Emit(OpCodes.Ret);

var memberClose = memberSelectType.Methods.Single(m => m.Name == "Close");
var memberCloseIl = memberClose.Body.GetILProcessor();
var memberCloseStart = memberClose.Body.Instructions[0];
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldarg_0));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldfld, partyMode));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Brfalse, memberCloseStart));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldarg_0));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldfld, menuField));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldarg_0));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldfld, originalItems));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Stfld, menuItemsField));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldarg_0));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Ldc_I4_0));
memberCloseIl.InsertBefore(memberCloseStart, Instruction.Create(OpCodes.Stfld, partyMode));

var partyUpdateInput = new MethodDefinition("HSPartyUpdateInput",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
partyUpdateInput.Parameters.Add(new ParameterDefinition(inputType));
partyUpdateInput.Body.InitLocals = true;
partyUpdateInput.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
partyUpdateInput.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Boolean));
partyUpdateInput.Body.Variables.Add(new VariableDefinition(itemBaseType));
partyUpdateInput.Body.Variables.Add(new VariableDefinition(memberCard));
memberSelectType.Methods.Add(partyUpdateInput);
var partyInputIl = partyUpdateInput.Body.GetILProcessor();
var checkConfirm = Instruction.Create(OpCodes.Nop);
var ordinaryInput = Instruction.Create(OpCodes.Ldarg_0);
var closePartyScreen = Instruction.Create(OpCodes.Ldarg_0);
var rosterConfirm = Instruction.Create(OpCodes.Nop);
var tryHeroAction = Instruction.Create(OpCodes.Nop);
var afterAction = Instruction.Create(OpCodes.Stloc_1);
var failedAction = Instruction.Create(OpCodes.Nop);
partyInputIl.Emit(OpCodes.Ldarg_1); partyInputIl.Emit(OpCodes.Ldfld, inputArrayField);
partyInputIl.Emit(OpCodes.Ldc_I4_5); partyInputIl.Emit(OpCodes.Ldelem_U1);
partyInputIl.Emit(OpCodes.Brfalse, checkConfirm);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldfld, partyStage);
partyInputIl.Emit(OpCodes.Brfalse, closePartyScreen);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldc_I4_0);
partyInputIl.Emit(OpCodes.Stfld, partyStage);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Call, partyRefreshContent);
partyInputIl.Emit(OpCodes.Ret);
partyInputIl.Append(closePartyScreen);
partyInputIl.Emit(OpCodes.Call, navigateBack);
partyInputIl.Emit(OpCodes.Ret);
partyInputIl.Append(checkConfirm);
partyInputIl.Emit(OpCodes.Ldarg_1); partyInputIl.Emit(OpCodes.Ldfld, inputArrayField);
partyInputIl.Emit(OpCodes.Ldc_I4_4); partyInputIl.Emit(OpCodes.Ldelem_U1);
partyInputIl.Emit(OpCodes.Brfalse, ordinaryInput);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldfld, menuField);
partyInputIl.Emit(OpCodes.Callvirt, selectedIndexGetter); partyInputIl.Emit(OpCodes.Stloc_0);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldfld, partyStage);
partyInputIl.Emit(OpCodes.Brtrue, rosterConfirm);
partyInputIl.Emit(OpCodes.Ldloc_0); partyInputIl.Emit(OpCodes.Ldc_I4_0);
partyInputIl.Emit(OpCodes.Blt, failedAction);
partyInputIl.Emit(OpCodes.Ldloc_0); partyInputIl.Emit(OpCodes.Ldc_I4_4);
partyInputIl.Emit(OpCodes.Bge, failedAction);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldloc_0);
partyInputIl.Emit(OpCodes.Stfld, partySlot);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldc_I4_1);
partyInputIl.Emit(OpCodes.Stfld, partyStage);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Call, partyRefreshContent);
partyInputIl.Emit(OpCodes.Ret);
partyInputIl.Append(rosterConfirm);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldfld, menuField);
partyInputIl.Emit(OpCodes.Callvirt, selectedItemGetter);
partyInputIl.Emit(OpCodes.Stloc_2); partyInputIl.Emit(OpCodes.Ldloc_2);
partyInputIl.Emit(OpCodes.Brfalse, failedAction);
partyInputIl.Emit(OpCodes.Ldloc_2); partyInputIl.Emit(OpCodes.Ldfld, selectableField);
partyInputIl.Emit(OpCodes.Brfalse, failedAction);
partyInputIl.Emit(OpCodes.Ldloc_2); partyInputIl.Emit(OpCodes.Isinst, memberCard);
partyInputIl.Emit(OpCodes.Stloc_3); partyInputIl.Emit(OpCodes.Ldloc_3);
partyInputIl.Emit(OpCodes.Brtrue, tryHeroAction);
partyInputIl.Emit(OpCodes.Ldsfld, servicesParty);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldfld, partySlot);
partyInputIl.Emit(OpCodes.Callvirt, removeHero);
partyInputIl.Emit(OpCodes.Br, afterAction);
partyInputIl.Append(tryHeroAction);
partyInputIl.Emit(OpCodes.Ldsfld, servicesParty);
partyInputIl.Emit(OpCodes.Ldloc_3); partyInputIl.Emit(OpCodes.Ldfld, reserveHeroId);
partyInputIl.Emit(OpCodes.Ldc_I4_1);
partyInputIl.Emit(OpCodes.Sub);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldfld, partySlot);
partyInputIl.Emit(OpCodes.Callvirt, swap);
partyInputIl.Append(afterAction);
partyInputIl.Emit(OpCodes.Ldloc_1); partyInputIl.Emit(OpCodes.Brfalse, failedAction);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Ldc_I4_0);
partyInputIl.Emit(OpCodes.Stfld, partyStage);
partyInputIl.Append(failedAction);
partyInputIl.Emit(OpCodes.Ldarg_0); partyInputIl.Emit(OpCodes.Call, partyRefreshContent);
partyInputIl.Emit(OpCodes.Ret);
partyInputIl.Append(ordinaryInput);
partyInputIl.Emit(OpCodes.Ldarg_1); partyInputIl.Emit(OpCodes.Call, baseUpdateInput);
partyInputIl.Emit(OpCodes.Ret);

var memberInput = memberSelectType.Methods.Single(m => m.Name == "UpdateInput");
var memberInputIl = memberInput.Body.GetILProcessor();
var memberInputStart = memberInput.Body.Instructions[0];
memberInputIl.InsertBefore(memberInputStart, Instruction.Create(OpCodes.Ldarg_0));
memberInputIl.InsertBefore(memberInputStart, Instruction.Create(OpCodes.Ldfld, partyMode));
memberInputIl.InsertBefore(memberInputStart, Instruction.Create(OpCodes.Brfalse, memberInputStart));
memberInputIl.InsertBefore(memberInputStart, Instruction.Create(OpCodes.Ldarg_0));
memberInputIl.InsertBefore(memberInputStart, Instruction.Create(OpCodes.Ldarg_1));
memberInputIl.InsertBefore(memberInputStart, Instruction.Create(OpCodes.Call, partyUpdateInput));
memberInputIl.InsertBefore(memberInputStart, Instruction.Create(OpCodes.Ret));

var openParty = new MethodDefinition("HSOpenParty",
    MethodAttributes.Public | MethodAttributes.HideBySig, module.TypeSystem.Void);
fieldMenuType.Methods.Add(openParty);
var memberSelectField = fieldMenuType.Fields.Single(f => f.Name == "_windowMemberSelect");
var openIl = openParty.Body.GetILProcessor();
openIl.Emit(OpCodes.Ldarg_0); openIl.Emit(OpCodes.Callvirt, closeWindow);
openIl.Emit(OpCodes.Ldarg_0); openIl.Emit(OpCodes.Ldfld, memberSelectField);
openIl.Emit(OpCodes.Ldarg_0); openIl.Emit(OpCodes.Callvirt, setLink);
openIl.Emit(OpCodes.Ldarg_0); openIl.Emit(OpCodes.Ldfld, memberSelectField);
openIl.Emit(OpCodes.Callvirt, partySetup);
openIl.Emit(OpCodes.Ret);
var fieldInput = fieldMenuType.Methods.Single(m => m.Name == "UpdateInput");
var fieldInputIl = fieldInput.Body.GetILProcessor();
var dismountIndex = fieldInput.Body.Instructions.Single(i =>
    i.OpCode == OpCodes.Ldc_I4_S && Convert.ToInt32(i.Operand) == 9 &&
    i.Previous?.OpCode == OpCodes.Callvirt && i.Previous.Operand == selectedIndexGetter &&
    i.Next?.OpCode == OpCodes.Bne_Un_S);
var saveIndex = fieldInput.Body.Instructions.Single(i =>
    i.OpCode == OpCodes.Ldc_I4_8 && i.Previous?.Operand == selectedIndexGetter && i.Next?.OpCode == OpCodes.Bne_Un_S);
foreach (var (index, item) in new[] { (dismountIndex, dismountField), (saveIndex, stockSaveItem) })
{
    index.Previous!.Operand = selectedItemGetter;
    index.OpCode = OpCodes.Ldarg_0;
    index.Operand = null;
    fieldInputIl.InsertAfter(index, Instruction.Create(OpCodes.Ldfld, item));
}
var fieldInputStart = fieldInput.Body.Instructions[0];
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldarg_1));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldfld, inputArrayField));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldc_I4_4));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldelem_U1));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Brfalse, fieldInputStart));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldarg_0));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldfld, menuField));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Callvirt, selectedItemGetter));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldarg_0));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldfld, partyItem));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Bne_Un, fieldInputStart));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ldarg_0));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Call, openParty));
fieldInputIl.InsertBefore(fieldInputStart, Instruction.Create(OpCodes.Ret));

// The stored leader controls only the visible field sprite. Combat order is untouched.
var visibleMember = playerType.Fields.Single(f => f.Name == "_member");
var refreshVisible = playerType.Methods.Single(m => m.Name == "RefreshVisibleMember");
var leaderVisibleIl = refreshVisible.Body.GetILProcessor();
var vanillaVisibleStart = refreshVisible.Body.Instructions[0];
var visibleLoop = Instruction.Create(OpCodes.Nop);
var visibleNext = Instruction.Create(OpCodes.Ldloc_0);
refreshVisible.Body.InitLocals = true;
// Original method already owns V_0 and V_1, so reuse V_0 before its first assignment.
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldsfld, servicesParty));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Brfalse, vanillaVisibleStart));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldsfld, servicesParty));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldfld, active));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Brfalse, vanillaVisibleStart));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldc_I4_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Stloc_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, visibleLoop);
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldsfld, servicesParty));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldfld, active));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldloc_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldelem_I4));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldsfld, servicesParty));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldfld, leader));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Bne_Un, visibleNext));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldsfld, servicesParty));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldfld, members));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldloc_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldelem_Ref));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Brfalse, visibleNext));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldarg_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldsfld, servicesParty));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldfld, members));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldloc_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldelem_Ref));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Stfld, visibleMember));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ret));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, visibleNext);
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldc_I4_1));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Add));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Stloc_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldloc_0));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Ldc_I4_4));
leaderVisibleIl.InsertBefore(vanillaVisibleStart, Instruction.Create(OpCodes.Blt, visibleLoop));

var leftHeld = new FieldDefinition("_hsLeaderLeftTriggerHeld", FieldAttributes.Private, module.TypeSystem.Boolean);
var rightHeld = new FieldDefinition("_hsLeaderRightTriggerHeld", FieldAttributes.Private, module.TypeSystem.Boolean);
fieldScene.Fields.Add(leftHeld);
fieldScene.Fields.Add(rightHeld);
var xinputType = module.GetType("Sang.Input.InputDeviceXInput")!;
var inputDeviceField = inputType.Fields.Single(f => f.Name == "Device");
var gamePadStateField = xinputType.Fields.Single(f => f.Name == "_currentState");
gamePadStateField.IsAssembly = true;
var getTriggers = module.ImportReference(gamePadStateField.FieldType.Resolve()!.Methods.Single(m => m.Name == "get_Triggers"));
var gamePadTriggersType = getTriggers.ReturnType.Resolve()!;
var getLeftTrigger = module.ImportReference(gamePadTriggersType.Methods.Single(m => m.Name == "get_Left"));
var getRightTrigger = module.ImportReference(gamePadTriggersType.Methods.Single(m => m.Name == "get_Right"));
var leaderInput = new MethodDefinition("HSUpdateFieldLeaderInput", MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
leaderInput.Parameters.Add(new ParameterDefinition(inputType));
leaderInput.Body.InitLocals = true;
leaderInput.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Boolean));
leaderInput.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Boolean));
leaderInput.Body.Variables.Add(new VariableDefinition(xinputType));
leaderInput.Body.Variables.Add(new VariableDefinition(getTriggers.ReturnType));
fieldScene.Methods.Add(leaderInput);
var li = leaderInput.Body.GetILProcessor();
var checkRight = Instruction.Create(OpCodes.Ldarg_0);
var storeStates = Instruction.Create(OpCodes.Ldarg_0);
var leaderInputDone = Instruction.Create(OpCodes.Ret);
li.Emit(OpCodes.Ldarg_1); li.Emit(OpCodes.Ldfld, inputDeviceField);
li.Emit(OpCodes.Isinst, xinputType); li.Emit(OpCodes.Stloc_2);
li.Emit(OpCodes.Ldloc_2); li.Emit(OpCodes.Brfalse, storeStates);
li.Emit(OpCodes.Ldloc_2); li.Emit(OpCodes.Ldflda, gamePadStateField);
li.Emit(OpCodes.Call, getTriggers); li.Emit(OpCodes.Stloc_3);
li.Emit(OpCodes.Ldloca_S, leaderInput.Body.Variables[3]); li.Emit(OpCodes.Call, getLeftTrigger);
li.Emit(OpCodes.Ldc_R4, 0.5f); li.Emit(OpCodes.Cgt); li.Emit(OpCodes.Stloc_0);
li.Emit(OpCodes.Ldloca_S, leaderInput.Body.Variables[3]); li.Emit(OpCodes.Call, getRightTrigger);
li.Emit(OpCodes.Ldc_R4, 0.5f); li.Emit(OpCodes.Cgt); li.Emit(OpCodes.Stloc_1);
li.Emit(OpCodes.Ldsfld, servicesParty); li.Emit(OpCodes.Brfalse, storeStates);
li.Emit(OpCodes.Ldarg_0); li.Emit(OpCodes.Ldfld, leftHeld); li.Emit(OpCodes.Brtrue, checkRight);
li.Emit(OpCodes.Ldloc_0); li.Emit(OpCodes.Brfalse, checkRight);
li.Emit(OpCodes.Ldsfld, servicesParty); li.Emit(OpCodes.Ldc_I4_M1);
li.Emit(OpCodes.Call, cycleLeader); li.Emit(OpCodes.Brfalse, checkRight);
li.Emit(OpCodes.Ldarg_0); li.Emit(OpCodes.Ldfld, fieldScene.Fields.Single(f => f.Name == "_player"));
li.Emit(OpCodes.Callvirt, refreshVisible);
li.Append(checkRight); li.Emit(OpCodes.Ldfld, rightHeld); li.Emit(OpCodes.Brtrue, storeStates);
li.Emit(OpCodes.Ldloc_1); li.Emit(OpCodes.Brfalse, storeStates);
li.Emit(OpCodes.Ldsfld, servicesParty); li.Emit(OpCodes.Ldc_I4_1);
li.Emit(OpCodes.Call, cycleLeader); li.Emit(OpCodes.Brfalse, storeStates);
li.Emit(OpCodes.Ldarg_0); li.Emit(OpCodes.Ldfld, fieldScene.Fields.Single(f => f.Name == "_player"));
li.Emit(OpCodes.Callvirt, refreshVisible);
li.Append(storeStates); li.Emit(OpCodes.Ldloc_0); li.Emit(OpCodes.Stfld, leftHeld);
li.Emit(OpCodes.Ldarg_0); li.Emit(OpCodes.Ldloc_1); li.Emit(OpCodes.Stfld, rightHeld);
li.Append(leaderInputDone);
var voxelInput = fieldScene.Methods.Single(m => m.Name == "UpdateInput" && m.Parameters.Count == 1);
var voxelInputIl = voxelInput.Body.GetILProcessor();
var nonBusyInput = voxelInput.Body.Instructions.Single(i => i.Offset == 0x17b);
var leaderInputStart = Instruction.Create(OpCodes.Ldarg_0);
voxelInputIl.InsertBefore(nonBusyInput, leaderInputStart);
voxelInputIl.InsertBefore(nonBusyInput, Instruction.Create(OpCodes.Ldarg_1));
voxelInputIl.InsertBefore(nonBusyInput, Instruction.Create(OpCodes.Call, leaderInput));
var normalInputBranch = voxelInput.Body.Instructions.Single(i => i.OpCode == OpCodes.Brfalse_S && ReferenceEquals(i.Operand, nonBusyInput));
normalInputBranch.Operand = leaderInputStart;
// Hall NPCs represent heroes who are not currently walking around as the player.
// Use their stable keys so older saves and mod JSON work without migration.
var hallNpc = module.GetType("Sang.Field.Entity.EntityNpc")!;
var npcKey = hallNpc.Fields.Single(f => f.Name == "Key");
var hallHeroCode = new FieldDefinition("HSHallHeroCode", FieldAttributes.Private, module.TypeSystem.Int32);
hallNpc.Fields.Add(hallHeroCode);
var heroCodeForKey = new MethodDefinition("HSHallHeroCodeForKey",
    MethodAttributes.Private | MethodAttributes.Static, module.TypeSystem.Int32);
heroCodeForKey.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
hallNpc.Methods.Add(heroCodeForKey);
var codeIl = heroCodeForKey.Body.GetILProcessor();
const int gaiaActorOffset = 32;
foreach (var (key, id) in Enumerable.Range(0, heroNames.Length).Select(id => ($"HS_Hero_{id:00}", id))
    .Concat(Enumerable.Range(0, heroNames.Length).Select(id => ($"HS_GaiaCompanion_{id:00}", gaiaActorOffset + id)))
    .Concat(new[] { ("HS_SharedRecruit_00", 0), ("HS_SharedRecruit_01", 1) }))
{
    var nextKey = Instruction.Create(OpCodes.Nop);
    codeIl.Emit(OpCodes.Ldarg_0); codeIl.Emit(OpCodes.Ldstr, key);
    codeIl.Emit(OpCodes.Call, equals); codeIl.Emit(OpCodes.Brfalse, nextKey);
    codeIl.Emit(OpCodes.Ldc_I4, id + 1); codeIl.Emit(OpCodes.Ret);
    codeIl.Append(nextKey);
}
codeIl.Emit(OpCodes.Ldc_I4_0); codeIl.Emit(OpCodes.Ret);

// -1 delegates to the vanilla outfit condition. 0 and 1 explicitly select
// the native no-outfit and visible-outfit paths for Hollow Star hero NPCs.
var hallVisibility = new MethodDefinition("HSHallHeroVisibility",
    MethodAttributes.Assembly | MethodAttributes.HideBySig, module.TypeSystem.Int32);
hallNpc.Methods.Add(hallVisibility);
var visibilityIl = hallVisibility.Body.GetILProcessor();
var otherNpc = Instruction.Create(OpCodes.Ldc_I4_M1);
visibilityIl.Emit(OpCodes.Ldarg_0); visibilityIl.Emit(OpCodes.Ldfld, hallHeroCode);
visibilityIl.Emit(OpCodes.Brfalse, otherNpc);
visibilityIl.Emit(OpCodes.Ldsfld, servicesParty); visibilityIl.Emit(OpCodes.Brfalse, otherNpc);
visibilityIl.Emit(OpCodes.Ldsfld, servicesParty); visibilityIl.Emit(OpCodes.Ldfld, bank);
visibilityIl.Emit(OpCodes.Brfalse, otherNpc);
visibilityIl.Emit(OpCodes.Ldarg_0); visibilityIl.Emit(OpCodes.Ldfld, hallHeroCode);
visibilityIl.Emit(OpCodes.Ldc_I4, gaiaActorOffset - 1); visibilityIl.Emit(OpCodes.And);
visibilityIl.Emit(OpCodes.Ldsfld, servicesParty); visibilityIl.Emit(OpCodes.Ldfld, leader);
visibilityIl.Emit(OpCodes.Ldc_I4_1); visibilityIl.Emit(OpCodes.Add);
visibilityIl.Emit(OpCodes.Ceq); visibilityIl.Emit(OpCodes.Ldc_I4_0); visibilityIl.Emit(OpCodes.Ceq);
visibilityIl.Emit(OpCodes.Ret);
visibilityIl.Append(otherNpc); visibilityIl.Emit(OpCodes.Ret);

var refreshOutfit = hallNpc.Methods.Single(m => m.Name == "RefreshCurrentOutfit");
var outfitIl = refreshOutfit.Body.GetILProcessor();
var outfitStart = refreshOutfit.Body.Instructions[0];
outfitIl.InsertBefore(outfitStart, Instruction.Create(OpCodes.Ldarg_0));
outfitIl.InsertBefore(outfitStart, Instruction.Create(OpCodes.Ldarg_0));
outfitIl.InsertBefore(outfitStart, Instruction.Create(OpCodes.Ldfld, npcKey));
outfitIl.InsertBefore(outfitStart, Instruction.Create(OpCodes.Call, heroCodeForKey));
outfitIl.InsertBefore(outfitStart, Instruction.Create(OpCodes.Stfld, hallHeroCode));
var outfitConditionCall = refreshOutfit.Body.Instructions.Single(i =>
    i.Operand is MethodReference m && m.Name == "EvaluateCondition");
var evaluateNpcCondition = (MethodReference)outfitConditionCall.Operand;
var evaluateHallOutfit = new MethodDefinition("HSEvaluateHallOutfit",
    MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
evaluateHallOutfit.Parameters.Add(new ParameterDefinition(evaluateNpcCondition.Parameters[0].ParameterType));
hallNpc.Methods.Add(evaluateHallOutfit);
outfitConditionCall.Operand = evaluateHallOutfit;
var hallOutfitIl = evaluateHallOutfit.Body.GetILProcessor();
var stockOutfit = Instruction.Create(OpCodes.Ldarg_0);
var hideOutfit = Instruction.Create(OpCodes.Ldc_I4_0);
hallOutfitIl.Emit(OpCodes.Ldarg_0); hallOutfitIl.Emit(OpCodes.Call, hallVisibility);
hallOutfitIl.Emit(OpCodes.Dup); hallOutfitIl.Emit(OpCodes.Ldc_I4_0);
var discardVisibility = Instruction.Create(OpCodes.Pop);
hallOutfitIl.Emit(OpCodes.Blt, discardVisibility);
hallOutfitIl.Emit(OpCodes.Brfalse, hideOutfit);
// The legacy Hall uses special origin previews. The campaign depends on
// authored conditions so a companion can occupy exactly one of two sites.
hallOutfitIl.Emit(OpCodes.Ldarg_0); hallOutfitIl.Emit(OpCodes.Ldfld, hallHeroCode);
hallOutfitIl.Emit(OpCodes.Ldc_I4, gaiaActorOffset); hallOutfitIl.Emit(OpCodes.Bge, stockOutfit);
hallOutfitIl.Emit(OpCodes.Ldsfld, servicesParty); hallOutfitIl.Emit(OpCodes.Ldfld, origin);
hallOutfitIl.Emit(OpCodes.Ldc_I4, 24); hallOutfitIl.Emit(OpCodes.Beq, stockOutfit);
hallOutfitIl.Emit(OpCodes.Ldc_I4_1); hallOutfitIl.Emit(OpCodes.Ret);
hallOutfitIl.Append(hideOutfit); hallOutfitIl.Emit(OpCodes.Ret);
hallOutfitIl.Append(discardVisibility);
hallOutfitIl.Append(stockOutfit); hallOutfitIl.Emit(OpCodes.Ldarg_1);
hallOutfitIl.Emit(OpCodes.Call, evaluateNpcCondition); hallOutfitIl.Emit(OpCodes.Ret);

// Keep an ongoing dialogue's NPC reference valid, while hiding its sprite
// and shadow as soon as the player takes control of that hero.
foreach (var name in new[] { "RenderAsActor", "RenderShadow" })
{
    var render = hallNpc.Methods.Single(m => m.Name == name);
    var renderIl = render.Body.GetILProcessor();
    var renderStart = render.Body.Instructions[0];
    renderIl.InsertBefore(renderStart, Instruction.Create(OpCodes.Ldarg_0));
    renderIl.InsertBefore(renderStart, Instruction.Create(OpCodes.Call, hallVisibility));
    renderIl.InsertBefore(renderStart, Instruction.Create(OpCodes.Brtrue, renderStart));
    renderIl.InsertBefore(renderStart, Instruction.Create(OpCodes.Ret));
}

// Outfit validity is consulted during spawn. Live actors must be removed
// from the field and physics collections to stop presenting a talk target.
var hallEntityManager = module.GetType("Sang.Field.Entity.EntityManager")!;
var hallNpcList = hallEntityManager.Fields.Single(f => f.Name == "Npcs");
var nativeSpawnEntity = hallEntityManager.Methods.Single(m => m.Name == "SpawnEntity");
MethodReference NpcListMethod(string name) => (MethodReference)nativeSpawnEntity.Body.Instructions
    .First(i => i.Operand is MethodReference m && m.Name == name &&
        m.DeclaringType.FullName == hallNpcList.FieldType.FullName).Operand;
var hallNpcCount = NpcListMethod("get_Count");
var hallNpcAt = NpcListMethod("get_Item");
var despawnNpc = hallEntityManager.Methods.Single(m => m.Name == "DespawnNpc");
var removeControlledNpc = new MethodDefinition("HSDespawnControlledHallNpcs",
    MethodAttributes.Assembly | MethodAttributes.HideBySig, module.TypeSystem.Void);
hallEntityManager.Methods.Add(removeControlledNpc);
removeControlledNpc.Body.InitLocals = true;
removeControlledNpc.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
removeControlledNpc.Body.Variables.Add(new VariableDefinition(hallNpc));
var despawnIl = removeControlledNpc.Body.GetILProcessor();
var despawnCheck = Instruction.Create(OpCodes.Ldloc_0);
var despawnNext = Instruction.Create(OpCodes.Ldloc_0);
var despawnLoop = Instruction.Create(OpCodes.Ldarg_0);
despawnIl.Emit(OpCodes.Ldarg_0); despawnIl.Emit(OpCodes.Ldfld, hallNpcList);
despawnIl.Emit(OpCodes.Callvirt, hallNpcCount);
despawnIl.Emit(OpCodes.Ldc_I4_1); despawnIl.Emit(OpCodes.Sub); despawnIl.Emit(OpCodes.Stloc_0);
despawnIl.Emit(OpCodes.Br, despawnCheck);
despawnIl.Append(despawnLoop); despawnIl.Emit(OpCodes.Ldfld, hallNpcList);
despawnIl.Emit(OpCodes.Ldloc_0); despawnIl.Emit(OpCodes.Callvirt, hallNpcAt); despawnIl.Emit(OpCodes.Stloc_1);
despawnIl.Emit(OpCodes.Ldloc_1); despawnIl.Emit(OpCodes.Call, hallVisibility);
despawnIl.Emit(OpCodes.Brtrue, despawnNext);
despawnIl.Emit(OpCodes.Ldarg_0); despawnIl.Emit(OpCodes.Ldloc_1);
despawnIl.Emit(OpCodes.Call, despawnNpc);
despawnIl.Append(despawnNext); despawnIl.Emit(OpCodes.Ldc_I4_1);
despawnIl.Emit(OpCodes.Sub); despawnIl.Emit(OpCodes.Stloc_0);
despawnIl.Append(despawnCheck); despawnIl.Emit(OpCodes.Ldc_I4_0);
despawnIl.Emit(OpCodes.Bge, despawnLoop); despawnIl.Emit(OpCodes.Ret);

var lastHallHeroCode = new FieldDefinition("HSLastHallHeroCode", FieldAttributes.Private, module.TypeSystem.Int32);
fieldScene.Fields.Add(lastHallHeroCode);
var reconcileHall = new MethodDefinition("HSReconcileHallHeroes",
    MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
fieldScene.Methods.Add(reconcileHall);
reconcileHall.Body.InitLocals = true;
reconcileHall.Body.Variables.Add(new VariableDefinition(module.TypeSystem.Int32));
var actionProcessor = fieldScene.Fields.Single(f => f.Name == "_entityActionProcessor");
var isActionBusy = actionProcessor.FieldType.Resolve().Methods.Single(m => m.Name == "get_IsBusy");
var fieldEntities = fieldScene.Fields.Single(f => f.Name == "_entityManager");
var fieldWorld = fieldScene.Fields.Single(f => f.Name == "_world");
var spawnLocalNpcs = fieldWorld.FieldType.Resolve().Methods.Single(m => m.Name == "SpawnAllNpcs");
var reconcileIl = reconcileHall.Body.GetILProcessor();
var reconcileDone = Instruction.Create(OpCodes.Ret);
var rememberHero = Instruction.Create(OpCodes.Ldarg_0);
reconcileIl.Emit(OpCodes.Ldsfld, servicesParty); reconcileIl.Emit(OpCodes.Brfalse, reconcileDone);
reconcileIl.Emit(OpCodes.Ldsfld, servicesParty); reconcileIl.Emit(OpCodes.Ldfld, bank);
reconcileIl.Emit(OpCodes.Brfalse, reconcileDone);
reconcileIl.Emit(OpCodes.Ldsfld, servicesParty); reconcileIl.Emit(OpCodes.Ldfld, leader);
reconcileIl.Emit(OpCodes.Ldc_I4_1); reconcileIl.Emit(OpCodes.Add); reconcileIl.Emit(OpCodes.Stloc_0);
reconcileIl.Emit(OpCodes.Ldarg_0); reconcileIl.Emit(OpCodes.Ldfld, lastHallHeroCode);
reconcileIl.Emit(OpCodes.Ldloc_0); reconcileIl.Emit(OpCodes.Beq, reconcileDone);
reconcileIl.Emit(OpCodes.Ldarg_0); reconcileIl.Emit(OpCodes.Ldfld, actionProcessor);
reconcileIl.Emit(OpCodes.Callvirt, isActionBusy); reconcileIl.Emit(OpCodes.Brtrue, reconcileDone);
reconcileIl.Emit(OpCodes.Ldarg_0); reconcileIl.Emit(OpCodes.Ldfld, fieldEntities);
reconcileIl.Emit(OpCodes.Callvirt, removeControlledNpc);
// The normal local spawn pass puts the previously controlled hero back at
// their authored position and excludes the newly controlled hero.
reconcileIl.Emit(OpCodes.Ldarg_0); reconcileIl.Emit(OpCodes.Ldfld, lastHallHeroCode);
reconcileIl.Emit(OpCodes.Brfalse, rememberHero);
reconcileIl.Emit(OpCodes.Ldarg_0); reconcileIl.Emit(OpCodes.Ldfld, fieldWorld);
reconcileIl.Emit(OpCodes.Ldarg_0); reconcileIl.Emit(OpCodes.Ldfld, fieldEntities);
reconcileIl.Emit(OpCodes.Callvirt, spawnLocalNpcs);
reconcileIl.Append(rememberHero); reconcileIl.Emit(OpCodes.Ldloc_0);
reconcileIl.Emit(OpCodes.Stfld, lastHallHeroCode); reconcileIl.Append(reconcileDone);
var fieldUpdate = fieldScene.Methods.Single(m => m.Name == "Update" && m.Parameters.Count == 0);
var preNpcUpdate = fieldUpdate.Body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt && i.Operand == refreshVisible);
var fieldUpdateIl = fieldUpdate.Body.GetILProcessor();
var reconcileThis = Instruction.Create(OpCodes.Ldarg_0);
fieldUpdateIl.InsertAfter(preNpcUpdate, reconcileThis);
fieldUpdateIl.InsertAfter(reconcileThis, Instruction.Create(OpCodes.Call, reconcileHall));

var createPlayer = PlayerRosterPatch.Apply(module, isEnabled, memberSetup, ensureStartingLevel, recoverHero,
    bank, recruited, active, origin, leader, members, isPresent, servicesParty);
var finishTitleGame = TitleHeroSetupPatch.Apply(module, titleHeroMode, createPlayer, ghostStart, setupPartyWindow, advance);
startInstruction.Next.Operand = finishTitleGame;
var switchPlayerJob = PlayerJobPatch.Apply(module, isEnabled);
PlayerSetupEvents.Apply(module, isEnabled, createPlayer, switchPlayerJob);
PlayerAppearancePatch.Apply(module, isEnabled);
QuintarAppearancePatch.Apply(module, isEnabled);
SharedQuintarGlidePatch.Apply(module, isEnabled, Path.GetDirectoryName(canonPath)!);
JumpRecoveryPatch.Apply(module, isEnabled, Path.GetDirectoryName(canonPath)!);
ZoneTransitPatch.Apply(module, isEnabled, Path.GetDirectoryName(canonPath)!);
ExactDungeonBiomePatch.Apply(module, isEnabled, Path.GetDirectoryName(canonPath)!);
var pendingPlayerName = party.Fields.Single(field => field.Name == "HSPendingPlayerName");
InsertPrefix(resetLoadedRoster, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldnull),
    Instruction.Create(OpCodes.Stfld, pendingPlayerName));
InsertPrefix(ghostStart, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldnull),
    Instruction.Create(OpCodes.Stfld, pendingPlayerName));
PlayerJobProgress.Apply(module, isEnabled);
PlayerInheritedAbility.Apply(module, isEnabled, party.Methods.Single(m => m.Name == "HSIsPlayerMember"));
UnitePatch.Apply(module, isEnabled);
EncounterPatch.Apply(module, isEnabled, File.ReadAllText(args[3]));
AmbiencePatch.Apply(module, isEnabled, Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
ShopProgressionPatch.Apply(module, isEnabled);
AutomaticCampaignPatch.Apply(module);
DirectHeroStartupPatch.Apply(module);
FiniteMapBoundsPatch.Apply(module);
AutomaticMapsPatch.Apply(module, isEnabled);
StartingSuppliesPatch.Apply(module, isEnabled);
DungeonScalingPatch.Apply(module, isEnabled);
// The loading hang was traced to map bounds, independent of narration.
// Restore the user's approved cutscenes alongside the finite map-bounds fix.
ProloguePatch.Apply(module, Path.GetDirectoryName(Path.GetFullPath(args[2]))!);

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
assembly.Write(output);
Console.WriteLine($"PATCHED {output}");
Console.WriteLine($"SOURCE_SHA256 {hash}");
Console.WriteLine($"TARGET_SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(output))).ToLowerInvariant()}");
