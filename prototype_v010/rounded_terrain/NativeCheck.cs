using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections;
using System.Runtime.Serialization;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using System.Text;
class NativeCheck {
 const BindingFlags B=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static Assembly Game;static Array Types,Builders;static object Party;
 static Type T(string n){return Game.GetType("Sang."+n,true);}
 static object New(string n){return FormatterServices.GetUninitializedObject(T(n));}
 static FieldInfo F(Type t,string n){return t.GetField(n,B);}
 static object R(object o,string n){return F(o.GetType(),n).GetValue(o);}
 static void W(object o,string n,object v){F(o.GetType(),n).SetValue(o,v);}
 static void Check(bool b,string s){if(!b)throw new Exception(s);}
 static object Voxel(int id){var v=Activator.CreateInstance(T("Voxel.VoxelInstance"));W(v,"TypeID",(byte)id);W(v,"Lighting",(ushort)15);return v;}
 static string Finger(object o){if(o==null)return "null";var t=o.GetType();if(t.IsPrimitive||t.IsEnum||o is string)return Convert.ToString(o,System.Globalization.CultureInfo.InvariantCulture);return "{"+string.Join(",",t.GetFields(B).Where(f=>!f.IsStatic).OrderBy(f=>f.Name,StringComparer.Ordinal).Select(f=>f.Name+":"+Finger(f.GetValue(o))))+"}";}
 static Array Region(int own,int east=-1,int south=-1,int diag=-1,int above=0){var r=Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3);for(int z=0;z<3;z++)for(int x=0;x<3;x++)r.SetValue(Voxel(own),x,1,z);if(east>=0)r.SetValue(Voxel(east),2,1,1);if(south>=0)r.SetValue(Voxel(south),1,1,2);if(diag>=0)r.SetValue(Voxel(diag),2,1,2);r.SetValue(Voxel(above),1,2,1);return r;}
 sealed class Mesh {public Array vertices;public int count,triangles;}
 static Mesh Build(Array r,bool campaign,int capacity=512,int px=0,int pz=0){F(T("SangServices"),"Party").SetValue(null,campaign?Party:null);var own=Convert.ToInt32(R(r.GetValue(1,1,1),"TypeID"));var material=Types.GetValue(own);var builder=Builders.GetValue(Convert.ToInt32(R(material,"PrimitiveBuilder")));var m=builder.GetType().GetMethod("Build");var vs=Array.CreateInstance(T("Gfx.VoxelVertex"),capacity);var position=Activator.CreateInstance(m.GetParameters()[2].ParameterType);W(position,"X",(float)px);W(position,"Z",(float)pz);object[] args={vs,0,position,r};var tris=Convert.ToInt32(m.Invoke(builder,args));return new Mesh{vertices=vs,count=Convert.ToInt32(args[1]),triangles=tris};}
 static void Main(string[] args){
  string data=@"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project";string engine=Path.GetFullPath(args[0]),dir=Path.GetDirectoryName(engine);
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{if(Game!=null && new AssemblyName(e.Name).Name==Game.GetName().Name)return Game;var name=new AssemblyName(e.Name).Name+".dll";var p=Path.Combine(dir,name);if(!File.Exists(p))p=Path.Combine(data,name);return File.Exists(p)?Assembly.LoadFrom(p):null;};
  Game=Assembly.LoadFrom(engine);Directory.SetCurrentDirectory(data);
  T("Voxel.CVoxel").GetMethod("InitializePrimitiveBuilders",B).Invoke(null,null);T("Voxel.CVoxel").GetMethod("InitializeVoxelTypes",B).Invoke(null,null);
  Types=(Array)F(T("Voxel.CVoxel"),"TYPES").GetValue(null);Builders=(Array)F(T("Voxel.CVoxel"),"PRIMITIVE_BUILDERS").GetValue(null);
  F(T("SangServices"),"GraphicsData").SetValue(null,New("PartyData.GraphicsData"));
  if(args.Length>2&&args[2]=="capacity-baseline"){
   var baselineSystem=New("PartyData.SystemData");W(baselineSystem,"SetBufferVertQueueLimit",256);F(T("SangServices"),"SystemData").SetValue(null,baselineSystem);Check(F(T("SangServices"),"Party").GetValue(null)==null,"baseline party unexpectedly active");var baselineQueue=Activator.CreateInstance(T("Voxel.VArray"),true);int length=((Array)R(baselineQueue,"Vertices")).Length;Check(length==256+49152,"pristine upstream constructor changed");File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(new{passed=true,upstream_unpatched_reserve=49152,startup_party_null=true,queue_length=length}));Console.WriteLine("PASS upstream unpatched reserve49152 withParty=null");return;
  }
  Party=New("PartyData.Party");var mods=New("PartyData.ModsCollection");var list=(IList)Activator.CreateInstance(F(mods.GetType(),"_mods").FieldType);var header=New("SangData.SangModHeader");W(header,"ID","c9ae41e4-b58e-4979-a186-5e6bf667e4ac");list.Add(header);W(mods,"_mods",list);W(Party,"Mods",mods);
  var manager=New("SangData.SangDataManager");var system=New("SangData.SangSystem");var tp=New("SangData.SangSystemTeleportPoint");W(tp,"Name","Lantern Court");var points=Array.CreateInstance(tp.GetType(),1);points.SetValue(tp,0);W(system,"TeleportPoints",points);W(manager,"System",system);F(T("SangServices"),"SangDataManager").SetValue(null,manager);
  if(args.Length>2&&args[2]=="fallback"){
   foreach(int id in new[]{1,17,20,21,2,19,24,34,68,119,122,28}){var r=Region(id,1,20,21);var before=Build(r,false);var after=Build(r,true);Check(before.count==after.count&&before.triangles==after.triangles,"missing/invalid config did not fail open");for(int i=0;i<before.count;i++)Check(Finger(before.vertices.GetValue(i))==Finger(after.vertices.GetValue(i)),"fallback mesh changed");}File.WriteAllText(args[1],"{\"passed\":true,\"native_config_fail_open\":true,\"full_style_fallbacks\":12,\"window_created\":false,\"audio_initialized\":false}");Console.WriteLine("PASS missing/invalid config retains exact native mesh for all12 styles");return;
  }
  var cfg=new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(dir,"HollowStar.RoundedTerrain.json"))) as System.Collections.Generic.Dictionary<string,object>;var cells=(object[])cfg["cells"];var lookup=(object[])cfg["lookup"];
  int cases=0,controls=0;int[] ids={1,17,20,21};
  for(int quadrant=0;quadrant<4;quadrant++)for(int a=0;a<4;a++)for(int b=0;b<4;b++)for(int c=0;c<4;c++)for(int d=0;d<4;d++){
   var r=Region(ids[a]);int qx=quadrant%2,qz=quadrant/2,rx=qx==0?0:2,rz=qz==0?0:2;r.SetValue(Voxel(ids[b]),rx,1,1);r.SetValue(Voxel(ids[c]),1,1,rz);r.SetValue(Voxel(ids[d]),rx,1,rz);var before=Build(r,false);var after=Build(r,true);int code=a+4*b+16*c+64*d;
   bool changes=a!=b||a!=c||a!=d;Check(after.count==before.count+(changes?12:0),"unexpected count:"+code);Check(after.triangles==before.triangles+(changes?6:0),"unexpected triangles");
   if(changes){
    for(int i=0;i<before.count-4;i++)Check(Finger(before.vertices.GetValue(i))==Finger(after.vertices.GetValue(i)),"native side changed");
    int slot=Convert.ToInt32(lookup[quadrant*256+code]);var cell=(object[])cells[slot/4];var uv=R(after.vertices.GetValue(before.count-4+quadrant*4),"TextureCoordinate");float u=Convert.ToSingle(R(uv,"X")),v=Convert.ToSingle(R(uv,"Y"));float eu=(Convert.ToInt32(cell[0])*18+1+(slot%4%2)*8+.001f+(qx==0?7.998f:0))/432f,ev=(Convert.ToInt32(cell[1])*18+1+(slot%4/2)*8+.001f+(qz==0?7.998f:0))/432f;Check(Math.Abs(u-eu)<.00001f&&Math.Abs(v-ev)<.00001f,"wrong quarter UV:"+quadrant+"/"+code);
    for(int i=before.count-4;i<after.count;i++){var pos=R(after.vertices.GetValue(i),"Position");Check(Convert.ToSingle(R(pos,"Y"))==1,"height changed");Check(Convert.ToSingle(R(pos,"X"))>=0&&Convert.ToSingle(R(pos,"X"))<=1&&Convert.ToSingle(R(pos,"Z"))>=0&&Convert.ToSingle(R(pos,"Z"))<=1,"coverage outside tile");}
   }else {
    var full=(object[])((object[])cfg["full_cells"])[a*4];var uv=R(after.vertices.GetValue(after.count-4),"TextureCoordinate");Check(Math.Abs(Convert.ToSingle(R(uv,"X"))-(Convert.ToInt32(full[0])*18+1)/432f)<.00001f&&Math.Abs(Convert.ToSingle(R(uv,"Y"))-(Convert.ToInt32(full[1])*18+1)/432f)<.00001f,"uniform authored UV wrong");
    for(int i=0;i<before.count;i++){var bv=before.vertices.GetValue(i);var av=after.vertices.GetValue(i);foreach(string field in new[]{"Position","Color","Flags"})Check(Finger(R(bv,field))==Finger(R(av,field)),"uniform authored art changed geometry/lighting");}
   }
   cases++;
  }
  foreach(int id in new[]{9,166,199,200,219,36,112,170,216,217,250,251,252}){
   var r=Region(id,17,20,1);var before=Build(r,false);var after=Build(r,true);Check(before.count==after.count&&before.triangles==after.triangles,"control shape changed:"+id);for(int i=0;i<before.count;i++)Check(Finger(before.vertices.GetValue(i))==Finger(after.vertices.GetValue(i)),"control changed:"+id);controls++;
  }
  var runtimeType=AppDomain.CurrentDomain.GetAssemblies().Single(x=>x.GetName().Name=="HollowStar.RoundedTerrain").GetType("HollowStar.RoundedTerrain");int skinCases=0;
  foreach(int id in new[]{1,17,20,21,2,19,24,34,68,119,122,28}){
   var seen=new System.Collections.Generic.HashSet<int>();
   for(int n=0;n<32;n++){
    int px=n*13,pz=n*7,slot=Convert.ToInt32(runtimeType.GetMethod("SkinSlot").Invoke(null,new object[]{id,px,pz}));seen.Add(slot);var r=Region(id);var before=Build(r,false,512,px,pz);var after=Build(r,true,512,px,pz);Check(before.count==after.count&&before.triangles==after.triangles,"full skin grew geometry:"+id);
    var cell=(object[])((object[])cfg["full_cells"])[slot];var uv=R(after.vertices.GetValue(after.count-4),"TextureCoordinate");Check(Math.Abs(Convert.ToSingle(R(uv,"X"))-(Convert.ToInt32(cell[0])*18+1)/432f)<.00001f&&Math.Abs(Convert.ToSingle(R(uv,"Y"))-(Convert.ToInt32(cell[1])*18+1)/432f)<.00001f,"full skin UV wrong:"+id);
    for(int i=0;i<before.count;i++){var bv=before.vertices.GetValue(i);var av=after.vertices.GetValue(i);foreach(string field in new[]{"Position","Color","Flags"})Check(Finger(R(bv,field))==Finger(R(av,field)),"skin changed geometry/lighting:"+id);if(i<before.count-4)Check(Finger(bv)==Finger(av),"skin changed native side:"+id);}skinCases++;
   }
   Check(seen.Count==(ids.Contains(id)?4:2),"spatial variation did not cover all styles:"+id);
  }
  var hidden=Region(17,1,20,21,9);var hb=Build(hidden,false);var ha=Build(hidden,true);Check(hb.count==ha.count,"occluded top expanded");
  var constrained=Region(17,1,20,21);var cb=Build(constrained,false);var ca=Build(constrained,true,cb.count);Check(ca.count==cb.count,"capacity fallback failed");
  var cliff=Region(17);cliff.SetValue(Voxel(1),2,1,1);cliff.SetValue(Voxel(9),2,2,1);Check(Build(cliff,true).count==Build(cliff,false).count,"raised neighbor bled");
  // Full admitted-chunk bound: the original stock 49152 vertex budget PLUS
  // every one of 4096 potential tops gaining twelve vertices. Later native
  // stock faces must still fit after earlier rounded tops consumed their extra.
  int queueLimit=256;var sd=New("PartyData.SystemData");W(sd,"SetBufferVertQueueLimit",queueLimit);F(T("SangServices"),"SystemData").SetValue(null,sd);
  F(T("SangServices"),"Party").SetValue(null,null);T("Voxel.VArray").GetMethod("Initialize",B).Invoke(null,null);var queues=(Array)F(T("Voxel.VArray"),"VArrayCache").GetValue(null);var queue=queues.GetValue(0);var expanded=(Array)R(queue,"Vertices");Check(expanded.Length==queueLimit+98304,"startup Party=null lost private full-chunk reserve");
  // Activate the party after allocation, exactly as native startup does. Keep
  // the same array object: resizing worker-owned queue references is unsafe.
  F(T("SangServices"),"Party").SetValue(null,Party);Check(Object.ReferenceEquals(expanded,R(queue,"Vertices")),"late party replaced queue");W(queue,"Index",queueLimit);Check((bool)T("Voxel.VArray").GetMethod("CanBuildMesh",B).Invoke(null,null),"limit-index chunk not admitted");W(queue,"Index",queueLimit+1);Check(!(bool)T("Voxel.VArray").GetMethod("CanBuildMesh",B).Invoke(null,null),"stock admission threshold changed");W(queue,"Index",queueLimit);
  var solid=Builders.GetValue(1);var solidBuild=solid.GetType().GetMethod("Build");var probePosition=Activator.CreateInstance(solidBuild.GetParameters()[2].ParameterType);
  var roundedTop=Region(17,1);roundedTop.SetValue(Voxel(17),1,0,1);object[] append={expanded,queueLimit,probePosition,roundedTop};
  for(int i=0;i<4096;i++){int old=Convert.ToInt32(append[1]);int triangles=Convert.ToInt32(solidBuild.Invoke(solid,append));Check(Convert.ToInt32(append[1])-old==16&&triangles==8,"rounded append did not emit four quads");}
  Check(Convert.ToInt32(append[1])==queueLimit+65536,"rounded cumulative count");
  var stockTop=Region(9);stockTop.SetValue(Voxel(9),1,0,1);append[3]=stockTop;
  for(int i=0;i<8192;i++){int old=Convert.ToInt32(append[1]);int triangles=Convert.ToInt32(solidBuild.Invoke(solid,append));Check(Convert.ToInt32(append[1])-old==4&&triangles==2,"later native face append changed");}
  Check(Convert.ToInt32(append[1])==expanded.Length,"full stock-plus-extra bound did not fit exactly");
  var rt=AppDomain.CurrentDomain.GetAssemblies().Single(x=>x.GetName().Name=="HollowStar.RoundedTerrain").GetType("HollowStar.RoundedTerrain");var batchMethod=rt.GetMethod("BatchVertices");int batchCases=0;
  foreach(int vertices in new[]{0,4,65532,65536,65540,98304})foreach(int indices in new[]{6,12,98304,147456}){
   int consumed=0;while(consumed<vertices){int batch=Convert.ToInt32(batchMethod.Invoke(null,new object[]{vertices-consumed,indices}));Check(batch>0&&batch%4==0&&batch<=65536&&batch/4*6<=indices,"GPU index batch exceeds UInt16/index capacity");consumed+=batch;}Check(consumed==vertices,"GPU batch omitted or duplicated vertices");batchCases++;
  }
  var report=new{passed=true,native_quadrant_cases=cases,constructed_and_slope_controls=controls,full_skin_cases=skinCases,full_skin_variants=32,side_vertices_identical=true,heights_preserved=true,occluded_capacity_raised_neighbor_fallback=true,startup_party_null_allocation=true,late_party_activation_same_queue=true,private_campaign_queue_capacity=expanded.Length,successive_rounded_tops=4096,subsequent_native_faces=8192,full_bound_vertices_appended=98304,draw_batch_coverage_cases=batchCases,gpu_batch_uint16_and_index_capacity_preserved=true,window_created=false,audio_initialized=false,engine_sha256=BitConverter.ToString(SHA256.Create().ComputeHash(File.ReadAllBytes(engine))).Replace("-","").ToLowerInvariant()};File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(report));Console.WriteLine("PASS actual native CPU: "+cases+" junctions; "+controls+" controls; "+skinCases+" full skin cases/all32 variants; Party=null startup+lateactivation; full98304 appendbound; "+batchCases+" GPU-batch coverage cases; no window/audio");
 }
}
