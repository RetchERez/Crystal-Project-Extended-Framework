using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
var data=@"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project";
AppDomain.CurrentDomain.AssemblyResolve+=(_,e)=>{var p=Path.Combine(data,new AssemblyName(e.Name).Name+".dll");return File.Exists(p)?Assembly.LoadFrom(p):null;};
Assembly.LoadFrom(@"C:\Program Files\dotnet\sdk\6.0.428\System.Security.Permissions.dll");
var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));const BindingFlags B=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
Type T(string n)=>game.GetType("Sang."+n,true)!;FieldInfo F(Type t,string n)=>t.GetField(n,B)!;object R(object o,string n)=>F(o.GetType(),n).GetValue(o)!;void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);void Check(bool b,string s){if(!b)throw new Exception(s);}
Directory.SetCurrentDirectory(data);T("Voxel.CVoxel").GetMethod("InitializePrimitiveBuilders",B)!.Invoke(null,null);T("Voxel.CVoxel").GetMethod("InitializeVoxelTypes",B)!.Invoke(null,null);
var voxels=(Array)F(T("Voxel.CVoxel"),"TYPES").GetValue(null)!;var builders=(Array)F(T("Voxel.CVoxel"),"PRIMITIVE_BUILDERS").GetValue(null)!;
string Finger(object o){if(o==null)return "null";var t=o.GetType();if(t.IsPrimitive||t.IsEnum||o is string)return Convert.ToString(o,System.Globalization.CultureInfo.InvariantCulture)!;if(o is Array a)return "["+string.Join(";",a.Cast<object>().Select(Finger))+"]";return "{"+string.Join(",",t.GetFields(B).Where(f=>!f.IsStatic).Select(f=>f.Name+":"+Finger(f.GetValue(o)!)))+"}";}
string Mesh(int id,int facing,int variant,bool uv){var p=Activator.CreateInstance(T("Voxel.VoxelInstance"))!;W(p,"TypeID",(byte)id);W(p,"Params",(byte)((facing<<4)|(variant<<6)));W(p,"Lighting",(ushort)15);var region=Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3);region.SetValue(p,1,1,1);var mat=voxels.GetValue(id)!;var builder=builders.GetValue(Convert.ToInt32(R(mat,"PrimitiveBuilder")))!;var meth=builder.GetType().GetMethod("Build")!;var verts=Array.CreateInstance(T("Gfx.VoxelVertex"),512);var a=new object[]{verts,0,Activator.CreateInstance(meth.GetParameters()[2].ParameterType)!,region};var tris=Convert.ToInt32(meth.Invoke(builder,a));Check(tris>0,"empty mesh");int count=Convert.ToInt32(a[1]);var fields=T("Gfx.VoxelVertex").GetFields(B).Where(f=>!f.IsStatic&&(uv||!f.Name.Contains("Tex",StringComparison.OrdinalIgnoreCase))).ToArray();var result=string.Join("\n",Enumerable.Range(0,count).Select(i=>string.Join(";",fields.Select(f=>f.Name+":"+Finger(f.GetValue(verts.GetValue(i))!)))));return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(result)));}
var snap=new Dictionary<string,string>();
if(args[1]=="before"){
 foreach(var id in new[]{112,217})for(int f=0;f<4;f++)snap[$"shape:{id}:{f}"]=Mesh(id,f,0,false);
 foreach(var id in Enumerable.Range(0,256)){var v=voxels.GetValue(id)!;if(Convert.ToInt32(R(v,"PrimitiveBuilder"))!=56||id==216||id==217||id==250)continue;for(int f=0;f<4;f++)for(int vindex=0;vindex<4;vindex++)snap[$"control:{id}:{f}:{vindex}"]=Mesh(id,f,vindex,true);}
 snap["quarter_boxes"]=Finger(R(voxels.GetValue(217)!,"BoundingBoxes"));snap["half_boxes"]=Finger(R(voxels.GetValue(112)!,"BoundingBoxes"));File.WriteAllText(args[2],JsonSerializer.Serialize(snap));Console.WriteLine("PASS baseline native CPU shape/control snapshot "+snap.Count);return;
}
var baseline=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(args[2]))!;var quarter=new[]{216,250,217};var half=new[]{251,252,170};int cases=0;
foreach(var id in quarter.Concat(half)){
 var mat=voxels.GetValue(id)!;bool q=quarter.Contains(id);Check(Convert.ToInt32(R(mat,"PrimitiveBuilder"))==(q?56:40),"builder");Check(Finger(R(mat,"BoundingBoxes"))==baseline[q?"quarter_boxes":"half_boxes"],"collision boxes changed");Check((bool)R(mat,"HasFacing")&&(bool)R(mat,"CollidesSubUnit"),"collision/facing flags");Check(Convert.ToInt32(R(mat,"MaxVariant"))==3,"variants");
 for(int f=0;f<4;f++)for(int v=0;v<4;v++){Check(Mesh(id,f,v,false)==baseline[$"shape:{(q?217:112)}:{f}"],"CPU geometry differs:"+id+"/"+f+"/"+v);if(v>0)Check(Mesh(id,f,v,true)!=Mesh(id,f,v-1,true),"variant UV unchanged:"+id);cases++;}
}
int controls=0;foreach(var p in baseline.Where(p=>p.Key.StartsWith("control:"))){var parts=p.Key.Split(':');Check(Mesh(int.Parse(parts[1]),int.Parse(parts[2]),int.Parse(parts[3]),true)==p.Value,"stock slide rendering changed:"+p.Key);controls++;}
Console.WriteLine($"PASS native {cases} CPU mesh orientation/variant cases; exact baseline vertex geometry; exact collision boxes; distinct variant UVs; {controls} stock slide full-vertex controls unchanged; no window created.");
File.WriteAllText(args[3],JsonSerializer.Serialize(new{native_mesh_cases=cases,baseline_geometry_identical=true,collision_boxes_identical=true,variant_UVs_distinct=true,stock_slide_controls_unchanged=controls,window_created=false},new JsonSerializerOptions{WriteIndented=true}));
