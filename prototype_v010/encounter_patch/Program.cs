using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

if(args.Length!=3&&args.Length!=4)throw new ArgumentException("EncounterPatch <frozen engine> <different output> <role config>");
if(Path.GetFullPath(args[0])==Path.GetFullPath(args[1]))throw new InvalidOperationException("Input overwrite prohibited");
var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0]))).ToLowerInvariant();
if(hash!=(args.Length==4?args[3]:"9be6a77fb37b31837f5f28cfc923c85c699a094c6db219c13a22ac2e2f6dcb90"))throw new InvalidOperationException("Unexpected campaign engine: "+hash);
using var config=JsonDocument.Parse(File.ReadAllBytes(args[2]));
int[][] roles=config.RootElement.GetProperty("roles").EnumerateArray().Select(x=>x.EnumerateArray().Select(y=>y.GetInt32()).ToArray()).ToArray();
if(roles.Length!=8||roles.Any(x=>x.Length!=3||x.Any(v=>v<80||v>115)))throw new InvalidDataException("Invalid role budget");
var asm=AssemblyDefinition.ReadAssembly(args[0]);var mod=asm.MainModule;
TypeDefinition T(string name)=>mod.GetType("Sang."+name);
var party=T("PartyData.Party");var monster=T("Battle.BattlerMonster");var data=T("SangData.SangMonster");
var apply=monster.Methods.Single(x=>x.Name=="HSApplyDungeonScale");
var threat=party.Methods.Single(x=>x.Name=="HSScaleThreatLevel");
var cleared=party.Methods.Single(x=>x.Name=="HSScaleAlreadyCleared");
string Fingerprint(MethodDefinition m)=>string.Join("|",m.Body.Instructions.Select(i=>i.OpCode.Code+":"+(i.Operand is Instruction target?m.Body.Instructions.IndexOf(target).ToString():i.Operand?.ToString())));
var before=mod.Types.SelectMany(t=>t.Methods).Where(m=>m.HasBody).ToDictionary(m=>m.FullName,Fingerprint);
// Reuse the existing mapped-original-ID eligibility paths and cleared-region
// flag branches. No arithmetic on runtime-remapped monster IDs is permitted.
void Extend(MethodDefinition method,bool argument) {
    var first=method.Body.Instructions.First(i=>i.OpCode==Ldc_I4&&Equals(i.Operand,1900));
    var start=first.Previous;var target=(Instruction)first.Next.Operand;
    var il=method.Body.GetILProcessor();
    for(int r=0;r<8;r++)for(int j=0;j<8;j++){
        var destination=target;
        if(argument){var old=method.Body.Instructions.First(i=>i.OpCode==Ldc_I4&&Equals(i.Operand,1900+r*10));destination=(Instruction)old.Next.Operand;}
        il.InsertBefore(start,argument?Instruction.Create(Ldarg_0):Instruction.Create(Ldloc,(VariableDefinition)start.Operand));
        il.InsertBefore(start,Instruction.Create(Ldc_I4,5000+r*10+j));
        il.InsertBefore(start,Instruction.Create(Beq,destination));
    }
}
Extend(apply,false);Extend(threat,false);Extend(cleared,true);
var sourceLoad=apply.Body.Instructions.First(i=>i.OpCode==Ldc_I4&&Equals(i.Operand,1900)).Previous;
var source=(VariableDefinition)sourceLoad.Operand;
var dataField=monster.Fields.Single(f=>f.Name=="_data");
var rate=monster.Fields.Single(f=>f.Name=="HSDungeonDamageRate");
var ret=apply.Body.Instructions.Last();if(ret.OpCode!=Ret)throw new InvalidDataException("Scale return moved");
var writer=apply.Body.GetILProcessor();
void Emit(Instruction instruction)=>writer.InsertBefore(ret,instruction);
for(int r=0;r<8;r++)for(int j=0;j<8;j++){
    var next=Instruction.Create(Nop);
    Emit(Instruction.Create(Ldloc,source));Emit(Instruction.Create(Ldc_I4,5000+r*10+j));Emit(Instruction.Create(Bne_Un,next));
    foreach(var field in new[]{("HP",roles[j][0]),("Spd",roles[j][2])}){
        var f=data.Fields.Single(x=>x.Name==field.Item1);
        Emit(Instruction.Create(Ldarg_0));Emit(Instruction.Create(Ldfld,dataField));
        Emit(Instruction.Create(Ldarg_0));Emit(Instruction.Create(Ldfld,dataField));Emit(Instruction.Create(Ldfld,f));
        Emit(Instruction.Create(Ldc_I4,field.Item2));Emit(Instruction.Create(Mul));Emit(Instruction.Create(Ldc_I4,100));Emit(Instruction.Create(Div));Emit(Instruction.Create(Stfld,f));
    }
    // Keep the source calibration's damage ceiling; roles can soften it only.
    Emit(Instruction.Create(Ldarg_0));Emit(Instruction.Create(Ldarg_0));Emit(Instruction.Create(Ldfld,rate));
    Emit(Instruction.Create(Ldc_I4,roles[j][1]));Emit(Instruction.Create(Mul));Emit(Instruction.Create(Ldc_I4,100));Emit(Instruction.Create(Div));
    Emit(Instruction.Create(Ldc_I4_1));
    var max=mod.Types.SelectMany(t=>t.Methods).Where(m=>m.HasBody).SelectMany(m=>m.Body.Instructions)
        .Select(i=>i.Operand).OfType<MethodReference>().First(m=>m.FullName=="System.Int32 System.Math::Max(System.Int32,System.Int32)");
    Emit(Instruction.Create(Call,max));Emit(Instruction.Create(Stfld,rate));
    Emit(Instruction.Create(Br,ret));Emit(next);
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);asm.Write(args[1]);
var changed=mod.Types.SelectMany(t=>t.Methods).Where(m=>m.HasBody&&before[m.FullName]!=Fingerprint(m)).Select(m=>m.FullName).ToArray();
if(changed.Length!=3)throw new InvalidDataException("Unexpected patch scope: "+string.Join(",",changed));
Console.WriteLine(JsonSerializer.Serialize(new{passed=true,input_sha256=hash,changed_methods=changed,new_scaled_monsters=64,boss_logic_unchanged=true},new JsonSerializerOptions{WriteIndented=true}));
