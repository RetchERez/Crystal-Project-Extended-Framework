using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text.Json;
string Sha(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
if(Path.GetFullPath(args[0])==Path.GetFullPath(args[1])||Sha(args[0])!=args[4])throw new Exception("Separate pinned engine input required");
using var input=AssemblyDefinition.ReadAssembly(args[0]);using var helper=AssemblyDefinition.ReadAssembly(args[2]);
var module=input.MainModule;
IEnumerable<TypeDefinition> Walk(TypeDefinition t)=>new[]{t}.Concat(t.NestedTypes.SelectMany(Walk));
string Code(MethodDefinition m,HashSet<int> omit){if(!m.HasBody)return "";var list=m.Body.Instructions.Where((i,n)=>!omit.Contains(n)).ToList();return string.Join("\n",list.Select(i=>i.OpCode+" "+(i.Operand is Instruction j?"@"+list.IndexOf(j):i.Operand is Instruction[] js?string.Join(",",js.Select(j=>list.IndexOf(j))):i.Operand?.ToString())));}
var originals=module.Types.SelectMany(Walk).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName,m=>Code(m,new HashSet<int>()));
var added=new Dictionary<string,List<Instruction>>();
MethodReference Ref(string name)=>module.ImportReference(helper.MainModule.GetType("HollowStar.VictoryRuntime").Methods.Single(m=>m.Name==name));
void Track(MethodDefinition m,params Instruction[] ins){if(!added.ContainsKey(m.FullName))added[m.FullName]=new List<Instruction>();added[m.FullName].AddRange(ins);}
void Prefix(string type,string name,string bridge,bool guard=false){var m=module.GetType(type).Methods.Single(x=>x.Name==name);var first=m.Body.Instructions[0];var il=m.Body.GetILProcessor();var loadThis=Instruction.Create(OpCodes.Ldarg_0);var call=Instruction.Create(OpCodes.Call,Ref(bridge));il.InsertBefore(first,loadThis);il.InsertBefore(first,call);Track(m,loadThis,call);if(guard){var branch=Instruction.Create(OpCodes.Brfalse,first);var ret=Instruction.Create(OpCodes.Ret);il.InsertBefore(first,branch);il.InsertBefore(first,ret);Track(m,branch,ret);}}
var target=module.GetType("Sang.Window.Credits.WindowCredits").Methods.Single(m=>m.Name=="BuildCredits");
var load=target.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld&&i.Operand is FieldReference f&&f.DeclaringType.FullName=="Sang.SangData.SangSystem"&&f.Name=="Credits");
if(target.Body.Instructions.Any(i=>i.Operand is MethodReference m&&m.Name=="AppendCampaignCredits"))throw new Exception("Credits already bridged");
var method=helper.MainModule.GetType("HollowStar.VictoryRuntime").Methods.Single(m=>m.Name=="AppendCampaignCredits");
var appendCall=Instruction.Create(OpCodes.Call,module.ImportReference(method));target.Body.GetILProcessor().InsertAfter(load,appendCall);Track(target,appendCall);
Prefix("Sang.Scene.SceneField","Update","AfterEndingFieldUpdate");
Prefix("Sang.Window.Credits.WindowTheEnd","Update","UpdateCampaignClosing");
Prefix("Sang.Window.Credits.WindowTheEnd","UpdateInput","IgnoreCampaignClosingInput",true);
Prefix("Sang.Scene.SceneCredits","Close","TryCloseCampaignCredits",true);
var setup=module.GetType("Sang.Scene.SceneCredits").Methods.Single(x=>x.Name=="Setup");foreach(var ret in setup.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()){var th=Instruction.Create(OpCodes.Ldarg_0);var call=Instruction.Create(OpCodes.Call,Ref("AfterCampaignCreditsSetup"));setup.Body.GetILProcessor().InsertBefore(ret,th);setup.Body.GetILProcessor().InsertBefore(ret,call);Track(setup,th,call);}
var draw=module.GetType("Sang.Window.Credits.WindowTheEnd").Methods.Single(x=>x.Name=="Draw");var text=draw.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld&&i.Operand is FieldReference f&&f.Name=="TheEnd");var message=Instruction.Create(OpCodes.Call,Ref("CampaignClosingMessage"));draw.Body.GetILProcessor().InsertAfter(text,message);Track(draw,message);
var monsterTexture=module.GetType("Sang.Battle.BattlerMonster").Methods.Single(x=>x.Name=="SetMonsterTexture");var textureReturn=monsterTexture.Body.Instructions.Last(i=>i.OpCode==OpCodes.Ret);var self=Instruction.Create(OpCodes.Ldarg_0);var record=Instruction.Create(OpCodes.Ldarg_1);var fit=Instruction.Create(OpCodes.Call,Ref("FitVardrekBattleTexture"));monsterTexture.Body.GetILProcessor().InsertBefore(textureReturn,self);monsterTexture.Body.GetILProcessor().InsertBefore(textureReturn,record);monsterTexture.Body.GetILProcessor().InsertBefore(textureReturn,fit);Track(monsterTexture,self,record,fit);
var indices=added.ToDictionary(x=>x.Key,x=>x.Value.Select(i=>module.Types.SelectMany(Walk).SelectMany(t=>t.Methods).Single(m=>m.FullName==x.Key).Body.Instructions.IndexOf(i)).ToHashSet());input.Write(args[1]);
using var before=AssemblyDefinition.ReadAssembly(args[0]);using var after=AssemblyDefinition.ReadAssembly(args[1]);
var now=after.MainModule.Types.SelectMany(Walk).SelectMany(t=>t.Methods).ToArray();
var changed=now.Where(m=>Code(m,new HashSet<int>())!=originals[m.FullName]).ToArray();
if(!changed.Select(m=>m.FullName).OrderBy(x=>x).SequenceEqual(added.Keys.OrderBy(x=>x)))throw new Exception("Unexpected changed methods");
foreach(var m in now){var omit=indices.TryGetValue(m.FullName,out var ix)?ix:new HashSet<int>();if(Code(m,omit)!=originals[m.FullName])throw new Exception("Original instructions or branches changed: "+m.FullName);}
var proof=new{passed=true,input_sha256=Sha(args[0]),output_sha256=Sha(args[1]),helper_sha256=Sha(args[2]),changed_methods=changed.Select(m=>m.FullName).ToArray(),methods_compared=originals.Count,inserted_calls=added.Values.Sum(v=>v.Count(i=>i.OpCode==OpCodes.Call)),original_instructions_and_branches_preserved=true};File.WriteAllText(args[3],JsonSerializer.Serialize(proof,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(proof));
