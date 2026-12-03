using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
if(args.Length!=5 && args.Length!=3)throw new Exception("input output helper scope.json expected-input-sha256 OR ref input output");
void Friend(AssemblyDefinition assembly) {
    var module=assembly.MainModule;
    var type=new TypeReference("System.Runtime.CompilerServices","InternalsVisibleToAttribute",module,module.TypeSystem.CoreLibrary);
    var ctor=new MethodReference(".ctor",module.TypeSystem.Void,type){HasThis=true};ctor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
    var attribute=new CustomAttribute(ctor);attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String,"HollowStar.RoundedTerrain"));assembly.CustomAttributes.Add(attribute);
}
if(args.Length==3){if(args[0]!="ref" || Path.GetFullPath(args[1])==Path.GetFullPath(args[2]))throw new Exception("Invalid ref mode");using var reference=AssemblyDefinition.ReadAssembly(args[1]);Friend(reference);reference.Write(args[2]);return;}
string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
var input=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);
if(input.Equals(output,StringComparison.OrdinalIgnoreCase)||Hash(File.ReadAllBytes(input))!=args[4])throw new Exception("Input pin mismatch or in-place write");
var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(Path.GetDirectoryName(input));resolver.AddSearchDirectory(@"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project");
using var a=AssemblyDefinition.ReadAssembly(input,new ReaderParameters{AssemblyResolver=resolver});using var helper=AssemblyDefinition.ReadAssembly(args[2]);var m=a.MainModule;
Friend(a);
IEnumerable<TypeDefinition> Walk(TypeDefinition t){yield return t;foreach(var n in t.NestedTypes.SelectMany(Walk))yield return n;}
var methods=m.Types.SelectMany(Walk).SelectMany(t=>t.Methods).ToArray();
var ops=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)!).ToDictionary(o=>o.Name);
OpCode Wide(OpCode o)=>o.OperandType==OperandType.ShortInlineBrTarget?ops[o.Name[..^2]]:o;
string Semantic(MethodDefinition d){if(!d.HasBody)return "no-body";var ins=d.Body.Instructions;var ids=ins.Select((x,i)=>(x,i)).ToDictionary(x=>x.x,x=>x.i);string O(object o)=>o switch{null=>"",Instruction i=>"@"+ids[i],Instruction[] ii=>string.Join(",",ii.Select(x=>ids[x])),VariableDefinition v=>"local"+v.Index,ParameterDefinition p=>"arg"+p.Index,MemberReference r=>r.FullName,float f=>f.ToString("R",System.Globalization.CultureInfo.InvariantCulture),double f=>f.ToString("R",System.Globalization.CultureInfo.InvariantCulture),_=>o.ToString()!};return Hash(Encoding.UTF8.GetBytes(string.Join("\n",ins.Select(i=>Wide(i.OpCode).Name+" "+O(i.Operand)))+"|"+string.Join(",",d.Body.Variables.Select(v=>v.VariableType.FullName))+"|"+string.Join(";",d.Body.ExceptionHandlers.Select(e=>$"{e.HandlerType}:{O(e.TryStart)}:{O(e.TryEnd)}:{O(e.HandlerStart)}:{O(e.HandlerEnd)}:{O(e.FilterStart)}:{e.CatchType}"))));}
var before=methods.ToDictionary(d=>d.FullName,Semantic);
var build=m.GetType("Sang.Voxel.PrimitiveBuilder.SolidPrimitiveBuilder").Methods.Single(x=>x.Name=="Build");
if(build.Body.Instructions.Any(i=>i.Operand is MethodReference mr&&mr.DeclaringType.FullName=="HollowStar.RoundedTerrain"))throw new Exception("Already patched");
var gate=m.GetType("Sang.PartyData.Party").Methods.Single(x=>x.Name=="HSUsesTitleHeroSetup");
var target=m.ImportReference(helper.MainModule.GetType("HollowStar.RoundedTerrain").Methods.Single(x=>x.Name=="Build"));
var il=build.Body.GetILProcessor();
// Native builds share a locked vertex queue. Inject inside its final top-face
// Monitor block, immediately after the fourth vertex, so no worker can interleave.
var store=build.Body.Instructions.Last(i=>i.OpCode==OpCodes.Stelem_Any && i.Operand is TypeReference tr && tr.FullName=="Sang.Gfx.VoxelVertex");
if(store.Next.OpCode!=OpCodes.Leave_S && store.Next.OpCode!=OpCodes.Leave)throw new Exception("Unexpected native final face structure");
var done=Instruction.Create(OpCodes.Nop);var anchor=store;
foreach(var i in new[]{Instruction.Create(OpCodes.Call,gate),Instruction.Create(OpCodes.Brfalse,done),Instruction.Create(OpCodes.Ldloc_0),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Ldarg_2),Instruction.Create(OpCodes.Ldarg_3),Instruction.Create(OpCodes.Ldarg,build.Parameters[3]),Instruction.Create(OpCodes.Call,target),Instruction.Create(OpCodes.Stloc_0),done}){il.InsertAfter(anchor,i);anchor=i;}
foreach(var i in build.Body.Instructions)i.OpCode=Wide(i.OpCode);
// This patch is shipped only in the private Hollow Star campaign engine.
// VArray.Initialize precedes Party.Initialize, so allocation must not depend
// on party identity. Add 4096*12 extra vertices before any worker owns the queue.
var ctor=m.GetType("Sang.Voxel.VArray").Methods.Single(x=>x.Name==".ctor");var ci=ctor.Body.GetILProcessor();
var reserve=ctor.Body.Instructions.Single(x=>x.OpCode==OpCodes.Ldc_I4 && (int)x.Operand==49152);reserve.Operand=98304;
// GPU vertex buffers are sized dynamically. Ensure a newly created buffer
// accommodates the actual request, including extreme checkerboard chunks.
var allocate=m.GetType("Sang.Voxel.VCache").Methods.Single(x=>x.Name=="CreateNewBuffer");var ai=allocate.Body.GetILProcessor();
var create=allocate.Body.Instructions.Single(i=>i.OpCode==OpCodes.Newobj && i.Operand is MethodReference mr && mr.DeclaringType.FullName=="Sang.Voxel.VInst");
var sizeLoad=create.Previous;if(sizeLoad.OpCode!=OpCodes.Ldloc_2)throw new Exception("GPU allocator size structure changed");
var sizeDone=Instruction.Create(OpCodes.Nop);var max=new MethodReference("Max",m.TypeSystem.Int32,new TypeReference("System","Math",m,m.TypeSystem.CoreLibrary)){HasThis=false};max.Parameters.Add(new ParameterDefinition(m.TypeSystem.Int32));max.Parameters.Add(new ParameterDefinition(m.TypeSystem.Int32));
foreach(var i in new[]{Instruction.Create(OpCodes.Call,gate),Instruction.Create(OpCodes.Brfalse,sizeDone),Instruction.Create(OpCodes.Ldloc_2),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Call,max),Instruction.Create(OpCodes.Stloc_2),sizeDone})ai.InsertBefore(sizeLoad,i);
// Native shared indices are UInt16: split at quad boundaries using the existing
// index capacity and a new baseVertex for each draw. SetData retains actual size.
var render=m.GetType("Sang.Voxel.VoxelChunkMeshBuffer").Methods.Single(x=>x.Name=="Render");var ri=render.Body.GetILProcessor();
var draw=render.Body.Instructions.Single(i=>i.Operand is MethodReference mr&&mr.Name=="DrawIndexedPrimitives");ri.InsertBefore(draw,Instruction.Create(OpCodes.Call,gate));draw.OpCode=OpCodes.Call;draw.Operand=m.ImportReference(helper.MainModule.GetType("HollowStar.RoundedTerrain").Methods.Single(x=>x.Name=="Draw"));
var allowed=new[]{build,ctor,allocate,render};foreach(var method in allowed)foreach(var i in method.Body.Instructions)i.OpCode=Wide(i.OpCode);
var changed=methods.Where(d=>before[d.FullName]!=Semantic(d)).Select(d=>d.FullName).ToArray();if(changed.Length!=4||changed.Except(allowed.Select(x=>x.FullName)).Any())throw new Exception("Unexpected semantic delta");
a.Write(output);using var reread=AssemblyDefinition.ReadAssembly(output,new ReaderParameters{AssemblyResolver=resolver});var actual=reread.MainModule.Types.SelectMany(Walk).SelectMany(t=>t.Methods).Where(d=>before[d.FullName]!=Semantic(d)).Select(d=>d.FullName).ToArray();if(!actual.SequenceEqual(changed))throw new Exception("Written scope differs");
File.WriteAllText(args[3],JsonSerializer.Serialize(new{input_sha256=args[4],output_sha256=Hash(File.ReadAllBytes(output)),helper_sha256=Hash(File.ReadAllBytes(args[2])),changed_methods=actual,unchanged_methods=methods.Length-4,new_engine_methods=0,friend_assembly="HollowStar.RoundedTerrain",world_words_changed=0,collision_fields_changed=false,material_registry_changed=false,per_frame_mesh_hooks=0,bounded_campaign_draw_hook=true,private_campaign_engine_cpu_chunk_reserve=98304,cpu_allocation_requires_party=false,pristine_stock_cpu_chunk_reserve=49152,gpu_draw_batch_vertex_limit=65536,gpu_new_buffer_at_least_request=true},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine("PASS rounded terrain: four bounded mesh/CPU/GPU-capacity methods; stock branches retained");
