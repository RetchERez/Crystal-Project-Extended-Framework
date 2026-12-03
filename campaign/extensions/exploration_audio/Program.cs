using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static Mono.Cecil.Cil.OpCodes;
static class AudioPatch {
 static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
 static IEnumerable<TypeDefinition> Walk(TypeDefinition t){yield return t;foreach(var n in t.NestedTypes.SelectMany(Walk))yield return n;}
 static string Sem(MethodDefinition m){if(!m.HasBody)return "none";var ins=m.Body.Instructions;var ix=ins.Select((x,i)=>(x,i)).ToDictionary(t=>t.x,t=>t.i);string O(object? o)=>o switch{null=>"",Instruction t=>"@"+ix[t],Instruction[] ts=>string.Join(",",ts.Select(t=>ix[t])),VariableDefinition v=>"V"+v.Index,ParameterDefinition p=>"P"+p.Index,MemberReference r=>r.FullName,_=>Convert.ToString(o,System.Globalization.CultureInfo.InvariantCulture)!};return Hash(Encoding.UTF8.GetBytes(string.Join("\n",ins.Select(i=>i.OpCode.Name+" "+O(i.Operand)))+"|"+string.Join(",",m.Body.Variables.Select(v=>v.VariableType.FullName))+"|"+string.Join(";",m.Body.ExceptionHandlers.Select(h=>$"{h.HandlerType}:{O(h.TryStart)}:{O(h.TryEnd)}:{O(h.HandlerStart)}:{O(h.HandlerEnd)}:{h.CatchType}"))));}
 static void Check(bool b,string why){if(!b)throw new Exception(why);}
 static void Main(string[] args){
  Check(args.Length==3,"input output receipt required");Check(Path.GetFullPath(args[0])!=Path.GetFullPath(args[1]),"input overwrite");
  using var a=AssemblyDefinition.ReadAssembly(args[0]);var mod=a.MainModule;
  var methods=mod.Types.SelectMany(Walk).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName,Sem);
  var resources=mod.Resources.OfType<EmbeddedResource>().ToDictionary(r=>r.Name,r=>Hash(r.GetResourceData()));
  var state=mod.GetType("Sang.Field.FieldState");var method=state.Methods.Single(m=>m.Name=="HSGetAmbienceCue");var body=method.Body.Instructions;
  Check(!body.Any(i=>i.OpCode==Ldc_I4&&Equals(i.Operand,186)),"cavern branch already exists");
  var fallback=body[^2];Check(fallback.OpCode==Ldc_I4_M1&&body[^1].OpCode==Ret,"unexpected ambience fallback");
  var il=method.Body.GetILProcessor();var added=new[]{Instruction.Create(Ldarg_0),Instruction.Create(Ldfld,state.Fields.Single(f=>f.Name=="BiomeID")),Instruction.Create(Ldc_I4,186),Instruction.Create(Bne_Un,fallback),Instruction.Create(Ldc_I4,120),Instruction.Create(Ret)};
  foreach(var ins in added)il.InsertBefore(fallback,ins);
  Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);a.Write(args[1]);
  using var b=AssemblyDefinition.ReadAssembly(args[1]);var final=b.MainModule.Types.SelectMany(Walk).SelectMany(t=>t.Methods).ToDictionary(m=>m.FullName,Sem);
  var changed=methods.Keys.Intersect(final.Keys).Where(k=>methods[k]!=final[k]).ToArray();
  Check(changed.Length==1&&changed[0]==method.FullName,"unexpected method scope");Check(methods.Keys.ToHashSet().SetEquals(final.Keys),"method set changed");
  Check(resources.Count==b.MainModule.Resources.OfType<EmbeddedResource>().Count()&&b.MainModule.Resources.OfType<EmbeddedResource>().All(r=>resources[r.Name]==Hash(r.GetResourceData())),"resources changed");
  var oldbody=body.Where(i=>!added.Contains(i)).Select(i=>i.OpCode.Name+" "+(i.Operand is Instruction t?t.Offset.ToString():i.Operand?.ToString())).ToArray();
  // All previous instruction objects, branch operands and route constants remain;
  // only default fallthrough reaches the new186->120 branch. Existing early
  // guards still jump directly to -1, preserving rain/sandstorm/native controls.
  Check(added.Length==6&&added[3].Operand==fallback,"wrong cavern guard");
  var reread=b.MainModule.GetType("Sang.Field.FieldState").Methods.Single(m=>m.Name=="HSGetAmbienceCue");
  var injected=reread.Body.Instructions.Skip(reread.Body.Instructions.Count-8).Take(6).ToArray();
  Check(injected[2].OpCode==Ldc_I4&&Equals(injected[2].Operand,186)&&injected[4].OpCode==Ldc_I4&&Equals(injected[4].Operand,120),"serialized cave branch differs");
  foreach(var ins in injected)reread.Body.GetILProcessor().Remove(ins);
  Check(Sem(reread)==methods[method.FullName],"previous ambience instructions or route targets changed");
  var result=new{passed=true,input_sha256=Hash(File.ReadAllBytes(args[0])),output_sha256=Hash(File.ReadAllBytes(args[1])),changed_methods=changed,unchanged_methods=methods.Count-1,total_methods=methods.Count,resources_unchanged=resources.Count,added_biome=186,added_ambience_cue=120,previous_instructions_and_route_targets_preserved=true,weather_guard_preserved=true,field_music_method_unchanged=methods.Single(p=>p.Key.Contains("::GetFieldCue() ")||p.Key.EndsWith("::GetFieldCue()")).Value==final.Single(p=>p.Key.EndsWith("::GetFieldCue()")).Value,game_or_audio_invoked=false};
  File.WriteAllText(args[2],JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(result));
 }
}
