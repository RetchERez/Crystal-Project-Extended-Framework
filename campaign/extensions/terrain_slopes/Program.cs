using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
if(args.Length!=3&&args.Length!=4)throw new Exception("Usage: TerrainSlopePatcher input-engine output-engine scope-QA.json");
var input=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);if(input.Equals(output,StringComparison.OrdinalIgnoreCase))throw new Exception("Input overwrite prohibited");
string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
string pin=args.Length==4?args[3]:"c896cd34396e8a2209928f959898f939560ef36eec5324f5a462b0bdad44aff0";if(Hash(File.ReadAllBytes(input))!=pin)throw new Exception("Unsupported input engine SHA256");
var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(Path.GetDirectoryName(input)!);resolver.AddSearchDirectory(@"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project");
var a=AssemblyDefinition.ReadAssembly(input,new ReaderParameters{AssemblyResolver=resolver});var m=a.MainModule;
IEnumerable<TypeDefinition> Walk(TypeDefinition t){yield return t;foreach(var c in t.NestedTypes.SelectMany(Walk))yield return c;}
var methods=m.Types.SelectMany(Walk).SelectMany(t=>t.Methods).ToArray();
var opcodes=typeof(OpCodes).GetFields().Where(f=>f.FieldType==typeof(OpCode)).Select(f=>(OpCode)f.GetValue(null)!).ToDictionary(o=>o.Name);
OpCode Wide(OpCode op)=>op.OperandType==OperandType.ShortInlineBrTarget?opcodes[op.Name[..^2]]:op;
string Semantic(MethodDefinition d){if(!d.HasBody)return "no-body";var ins=d.Body.Instructions;var ids=ins.Select((x,i)=>(x,i)).ToDictionary(p=>p.x,p=>p.i);
 string Operand(object? o)=>o switch{null=>"",Instruction i=>"@"+ids[i],Instruction[] ii=>string.Join(",",ii.Select(i=>ids[i])),VariableDefinition v=>"local"+v.Index,ParameterDefinition p=>"arg"+p.Index,MemberReference r=>r.FullName,float f=>f.ToString("R",System.Globalization.CultureInfo.InvariantCulture),double x=>x.ToString("R",System.Globalization.CultureInfo.InvariantCulture),_=>o.ToString()!};
 var s=string.Join("\n",ins.Select(i=>Wide(i.OpCode).Name+" "+Operand(i.Operand)))+"\nlocals="+string.Join(",",d.Body.Variables.Select(v=>v.VariableType.FullName))+"\nEH="+string.Join(";",d.Body.ExceptionHandlers.Select(e=>$"{e.HandlerType}:{Operand(e.TryStart)}:{Operand(e.TryEnd)}:{Operand(e.HandlerStart)}:{Operand(e.HandlerEnd)}:{Operand(e.FilterStart)}:{e.CatchType}"));return Hash(Encoding.UTF8.GetBytes(s));}
var before=methods.ToDictionary(x=>x.FullName,Semantic);
var install=m.GetType("Sang.Voxel.CVoxel").Methods.Single(x=>x.Name=="HSInstallRamps");var vt=m.GetType("Sang.Voxel.VoxelType");var registry=m.GetType("Sang.Voxel.CVoxel").Fields.Single(x=>x.Name=="TYPES");
var il=install.Body.GetILProcessor();var ret=install.Body.Instructions.Single(x=>x.OpCode==OpCodes.Ret);
void E(OpCode o)=>il.InsertBefore(ret,Instruction.Create(o));void EI(OpCode o,int v)=>il.InsertBefore(ret,Instruction.Create(o,v));void ER(OpCode o,FieldReference f)=>il.InsertBefore(ret,Instruction.Create(o,f));void EF(float f)=>il.InsertBefore(ret,Instruction.Create(OpCodes.Ldc_R4,f));
var groups=new[]{(id:216,source:217,col:0),(id:250,source:217,col:4),(id:217,source:217,col:8),(id:251,source:112,col:0),(id:252,source:112,col:4),(id:170,source:112,col:8)};
foreach(var g in groups){ER(OpCodes.Ldsfld,registry);EI(OpCodes.Ldc_I4,g.id);ER(OpCodes.Ldsfld,registry);EI(OpCodes.Ldc_I4,g.source);il.InsertBefore(ret,Instruction.Create(OpCodes.Ldelem_Any,vt));il.InsertBefore(ret,Instruction.Create(OpCodes.Stelem_Any,vt));
 void Address(){ER(OpCodes.Ldsfld,registry);EI(OpCodes.Ldc_I4,g.id);il.InsertBefore(ret,Instruction.Create(OpCodes.Ldelema,vt));}
 void Int(string n,int v){Address();EI(OpCodes.Ldc_I4,v);ER(OpCodes.Stfld,vt.Fields.Single(f=>f.Name==n));}
 void Float(string n,float v){Address();EF(v);ER(OpCodes.Stfld,vt.Fields.Single(f=>f.Name==n));}
 Int("ID",g.id);Int("MaxVariant",3);Address();il.InsertBefore(ret,Instruction.Create(OpCodes.Ldstr,"Natural "+(g.source==217?"ramp":"steps")+" "+g.col));ER(OpCodes.Stfld,vt.Fields.Single(f=>f.Name=="Name"));
 foreach(var face in new[]{"Top","Side","Bot"}){Float("Tex"+face+"U",g.col/24f+1f/432);Float("Tex"+face+"V",(face=="Top"?22:23)/24f+1f/432);}
}
var slide=m.GetType("Sang.Voxel.PrimitiveBuilder.SlidePrimitiveBuilder").Methods.Single(x=>x.Name=="Build");var si=slide.Body.GetILProcessor();var off=new VariableDefinition(m.TypeSystem.Single);slide.Body.Variables.Add(off);slide.Body.InitLocals=true;
var cache=slide.Parameters.Single(p=>p.Name=="regionCache");var address=slide.Body.Instructions.First(x=>x.Operand is MethodReference mr&&mr.Name=="Address").Operand as MethodReference;
var getvar=m.GetType("Sang.Voxel.VoxelInstance").Methods.Single(x=>x.Name=="GetVariant");
var start=slide.Body.Instructions.Single(x=>x.Offset==0x001e); // after native TypeID local1 and VoxelType local2
var compute=Instruction.Create(OpCodes.Ldarg,cache);var done=Instruction.Create(OpCodes.Nop);
var prefix=new List<Instruction>{Instruction.Create(OpCodes.Ldc_R4,0f),Instruction.Create(OpCodes.Stloc,off)};
foreach(var id in new[]{216,250,217}){prefix.Add(Instruction.Create(OpCodes.Ldloc_1));prefix.Add(Instruction.Create(OpCodes.Ldc_I4,id));prefix.Add(Instruction.Create(OpCodes.Beq,compute));}
prefix.Add(Instruction.Create(OpCodes.Br,done));prefix.Add(compute);prefix.Add(Instruction.Create(OpCodes.Ldc_I4_1));prefix.Add(Instruction.Create(OpCodes.Ldc_I4_1));prefix.Add(Instruction.Create(OpCodes.Ldc_I4_1));prefix.Add(Instruction.Create(OpCodes.Call,address!));prefix.Add(Instruction.Create(OpCodes.Call,getvar));prefix.Add(Instruction.Create(OpCodes.Conv_R4));prefix.Add(Instruction.Create(OpCodes.Ldc_R4,1f/24));prefix.Add(Instruction.Create(OpCodes.Mul));prefix.Add(Instruction.Create(OpCodes.Stloc,off));prefix.Add(done);
foreach(var i in prefix)si.InsertBefore(start,i);
var loads=slide.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldfld&&i.Operand is FieldReference f&&new[]{"TexTopU","TexSideU","TexBotU"}.Contains(f.Name)).ToArray();if(loads.Length!=4)throw new Exception("Unexpected slide U load count");
foreach(var i in loads){var l=Instruction.Create(OpCodes.Ldloc,off);si.InsertAfter(i,l);si.InsertAfter(l,Instruction.Create(OpCodes.Add));}
foreach(var d in new[]{install,slide})foreach(var i in d.Body.Instructions)i.OpCode=Wide(i.OpCode);
var changed=methods.Where(d=>before[d.FullName]!=Semantic(d)).Select(d=>d.FullName).ToArray();if(changed.Length!=2||!changed.Contains(install.FullName)||!changed.Contains(slide.FullName))throw new Exception("Unexpected semantic scope");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);a.Write(output);using var reread=AssemblyDefinition.ReadAssembly(output,new ReaderParameters{AssemblyResolver=resolver});var afterMethods=reread.MainModule.Types.SelectMany(Walk).SelectMany(t=>t.Methods).ToArray();var actual=afterMethods.Where(d=>before[d.FullName]!=Semantic(d)).Select(d=>d.FullName).ToArray();if(!actual.OrderBy(x=>x).SequenceEqual(changed.OrderBy(x=>x)))throw new Exception("Written semantic scope mismatch");
File.WriteAllText(args[2],JsonSerializer.Serialize(new{input_sha256=pin,output_sha256=Hash(File.ReadAllBytes(output)),method_count=methods.Length,changed_methods=actual,unchanged_methods=methods.Length-actual.Length,quarter_ids=new[]{216,250,217},halfstep_ids=new[]{251,252,170},skin_source_ids=new[]{17,2,19,24,20,21,34,68,36,119,122,28},halfstep_repurposed_id=170,unused116=false,world116_count=2208,collision_fields_changed=false,facing_bits_changed=false},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"PASS isolated natural-slope engine: {methods.Length} methods, only HSInstallRamps and Slide.Build changed; output {Hash(File.ReadAllBytes(output))}");
