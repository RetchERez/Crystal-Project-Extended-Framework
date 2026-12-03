// Actual VoxelWorld.GetBiome/GetIndices/GetBiome chunk path; no entrypoint/window/save.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
class NativeExactDungeonBiome {
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static int Main(string[] a){try{Run(a);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args){
  if(args.Length!=6)throw new Exception("Usage: exe dataDirectory world.dat geometry.json ZONE_SECTIONS.json output.json");
  string data=Path.GetFullPath(args[1]);AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo F(Type t,string n)=>t.GetField(n,All)??throw new MissingFieldException(t.FullName,n);
  object R(object o,string n)=>F(o.GetType(),n).GetValue(o);void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
  object New(Type t,params object[] p)=>Activator.CreateInstance(t,All,null,p,null);object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
  object Call(Type t,object o,string n,params object[] p){try{return t.GetMethods(All).Single(m=>m.Name==n&&m.GetParameters().Length==p.Length&&m.GetParameters().Select((v,i)=>v.ParameterType.IsByRef||p[i]==null||v.ParameterType.IsInstanceOfType(p[i])).All(v=>v)).Invoke(o,p);}catch(TargetInvocationException e){throw new Exception(t.FullName+"."+n+": "+e.InnerException,e);}}
  int checks=0;void Check(bool b,string m){checks++;if(!b)throw new Exception(m);}
  var jc=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  object Parse(string s,Type t)=>jc.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});
  string Json(object o)=>(string)jc.GetMethod("SerializeObject",new[]{typeof(object)}).Invoke(null,new[]{o});
  var jo=jc.Assembly.GetType("Newtonsoft.Json.Linq.JObject");object Doc(string path)=>jo.GetMethod("Parse",new[]{typeof(string)}).Invoke(null,new[]{File.ReadAllText(path)});
  object Get(object o,string k)=>o.GetType().GetProperty("Item",new[]{typeof(object)}).GetValue(o,new object[]{k});
  object[] Rows(object o)=>((IEnumerable)o).Cast<object>().ToArray();int[] P(object o)=>Rows(o).Select(x=>Convert.ToInt32(x.ToString())).ToArray();
  var geometry=Doc(args[3]);var expeditions=Rows(Get(Get(geometry,"dungeon_expeditions"),"expeditions"));
  var canon=Doc(args[4]);var deep=Rows(Get(canon,"height_overrides")).Where(x=>(Get(x,"reason")?.ToString()??"").StartsWith("Regional deep expedition:")).ToArray();Check(deep.Length==8,"Need eight native-bound deep overrides");
  var party=Blank(T("PartyData.Party"));var mods=New(T("PartyData.ModsCollection"));W(party,"Mods",mods);S("SangServices","Party",party);
  var headers=(IList)Call(mods.GetType(),mods,"GetModsList");headers.Add(Parse("{\"ID\":\"c9ae41e4-b58e-4979-a186-5e6bf667e4ac\"}",T("SangData.SangModHeader")));
  var ownMap=New(T("PartyData.ModIDMap"),"c9ae41e4-b58e-4979-a186-5e6bf667e4ac");Call(mods.GetType(),mods,"AddIDMap",ownMap);
  var cache=Blank(T("Voxel.ZCache"));W(cache,"_worldName","hollowstar");var otherCache=Blank(T("Voxel.ZCache"));W(otherCache,"_worldName","field");
  var caches=Array.CreateInstance(T("Voxel.ZCache"),2);caches.SetValue(cache,0);caches.SetValue(otherCache,1);S("Voxel.ZCache","Inst",caches);
  var worldType=T("Voxel.VoxelWorld");var chunkType=T("Voxel.VoxelChunk");var pointType=T("Common.Point3");object Point(int x,int y,int z)=>New(pointType,x,y,z);
  var lookup=New(T("Voxel.ZLookup"));byte[] binary=File.ReadAllBytes(args[2]);Check(binary[0]==5&&binary[1]==0,"Unexpected world binary version");
  using(var zip=new ZipArchive(new MemoryStream(binary,2,binary.Length-2),ZipArchiveMode.Read)){
   var e=zip.Entries.Single(x=>x.FullName.EndsWith(".dat")&&!x.FullName.Contains("/"));using(var input=e.Open())using(var b=new MemoryStream()){input.CopyTo(b);var reader=new BinaryReader(new MemoryStream(b.ToArray()));Call(lookup.GetType(),lookup,"LoadBinary",reader);}
  }
  var sliceHeaders=new Dictionary<string,Dictionary<int,byte[]>>();var waterSlices=new Dictionary<string,byte[]>();var chunks=new Dictionary<string,object>();var worlds=new Dictionary<string,object>();
  Dictionary<int,byte[]> Headers(int cx,int cz){
   string key=cx+","+cz;Dictionary<int,byte[]> h;if(sliceHeaders.TryGetValue(key,out h))return h;h=new Dictionary<int,byte[]>();
   var xyType=lookup.GetType().GetMethod("Read",All).GetParameters()[0].ParameterType;
   var raw=(MemoryStream)Call(lookup.GetType(),lookup,"Read",New(xyType,cx,cz));Check(raw!=null,"Missing native horizontal chunk "+key);
   using(var zip=new ZipArchive(new MemoryStream(raw.ToArray()),ZipArchiveMode.Read))foreach(var e in zip.Entries){
    int y;if(!e.FullName.StartsWith("y")||!e.FullName.EndsWith(".dat")||!int.TryParse(e.FullName.Substring(1,e.FullName.Length-5),out y))continue;
    using(var input=e.Open())using(var reader=new BinaryReader(input)){
     var head=reader.ReadBytes(13);Check(head.Length==13&&head[0]==7,"Invalid native slice header");h.Add(y,head);
     if(y==7){using(var b=new MemoryStream()){b.Write(head,0,head.Length);input.CopyTo(b);waterSlices[key]=b.ToArray();}}
    }
   }
   sliceHeaders.Add(key,h);return h;
  }
  object Chunk(int x,int y,int z){
   string key=x+","+y+","+z;object c;if(chunks.TryGetValue(key,out c))return c;c=Blank(chunkType);W(c,"WorldCoord",Point(x*16,y*16,z*16));var a=Array.CreateInstance(typeof(byte),2,2,2);W(c,"_biomeData",a);
   byte[] h;if(Headers(x,z).TryGetValue(y,out h)){W(c,"IsInitialized",true);for(int dx=0;dx<2;dx++)for(int dy=0;dy<2;dy++)for(int dz=0;dz<2;dz++)a.SetValue(h[5+dx*4+dy*2+dz],dx,dy,dz);}
   chunks.Add(key,c);return c;
  }
  object World(int x,int z){
   int sx=Math.Min(56,x/128*8),sz=Math.Min(56,z/128*8);string key=sx+","+sz;object w;if(worlds.TryGetValue(key,out w))return w;
   var a=Array.CreateInstance(chunkType,8,16,8);for(int dx=0;dx<8;dx++)for(int y=0;y<16;y++)for(int dz=0;dz<8;dz++)a.SetValue(Chunk(sx+dx,y,sz+dz),dx,y,dz);
   w=Blank(worldType);W(w,"_chunks",a);W(w,"_zCacheIndex",0);worlds.Add(key,w);return w;
  }
  int Raw(int x,int y,int z)=>Convert.ToInt32(Call(chunkType,Chunk(x/16,y/16,z/16),"GetBiome",Point(x%16/8,y%16/8,z%16/8)));
  int Biome(int x,int y,int z)=>Convert.ToInt32(Call(worldType,World(x,z),"GetBiome",Point(x,y,z)));
  int Water(int x,int y,int z){Headers(x/16,z/16);byte[] bytes;if(!waterSlices.TryGetValue(x/16+","+z/16,out bytes))return -1;int i=13+4*((x%16)*256+(y%16)*16+z%16);return bytes[i];}
  var failures=new List<object>();var all=new List<int[]>();int originalMismatches=0;
  foreach(var expedition in expeditions){int expected=Convert.ToInt32(Get(expedition,"biome_id").ToString());foreach(var item in Rows(Get(expedition,"walkable_floor"))){var p=P(item);all.Add(p);int native=Raw(p[0],p[1],p[2]);if(native!=expected)originalMismatches++;int actual=Biome(p[0],p[1],p[2]);if(actual!=expected)failures.Add(new{point=p,expected,actual,native});}}
  Console.WriteLine("Actual native floor lookup: "+all.Count+" points, raw-header mismatches="+originalMismatches+", remaining="+failures.Count);
  Check(failures.Count==0,"Actual VoxelWorld.GetBiome still mislabels "+failures.Count+" authored floors; first="+Json(failures.Take(3)));
  int negatives=0,waterNegatives=0;
  foreach(var p in all)foreach(int y in new[]{102,116,118,119,133}){Check(Biome(p[0],y,p[2])==Raw(p[0],y,p[2]),"Exact dungeon override leaked outside authorized Y at "+p[0]+","+y+","+p[2]);negatives++;if((y==118||y==119)&&(Water(p[0],118,p[2])==246||Water(p[0],119,p[2])==246))waterNegatives++;}
  foreach(var row in deep){int[] b=P(Get(row,"bounds_xz"));int expected=Convert.ToInt32(Get(row,"biome_id").ToString());foreach(int x in new[]{b[0],b[2]})foreach(int z in new[]{b[1],b[3]})foreach(int y in new[]{103,115})Check(Biome(x,y,z)==expected,"Exact rectangle/Y boundary failed");}
  headers.Clear();foreach(var p in all)Check(Biome(p[0],p[1],p[2])==Raw(p[0],p[1],p[2]),"Mod-off floor changed");
  headers.Add(Parse("{\"ID\":\"c9ae41e4-b58e-4979-a186-5e6bf667e4ac\"}",T("SangData.SangModHeader")));
  foreach(var w in worlds.Values)W(w,"_zCacheIndex",1);foreach(var p in all)Check(Biome(p[0],p[1],p[2])==Raw(p[0],p[1],p[2]),"Stock world changed");foreach(var w in worlds.Values)W(w,"_zCacheIndex",0);
  S("SangServices","Party",null);foreach(var p in all.Take(20))Check(Biome(p[0],p[1],p[2])==Raw(p[0],p[1],p[2]),"Null party changed header");S("SangServices","Party",party);
  S("Voxel.ZCache","Inst",null);foreach(var p in all.Take(20))Check(Biome(p[0],p[1],p[2])==Raw(p[0],p[1],p[2]),"Absent cache changed header");S("Voxel.ZCache","Inst",caches);
  var first=expeditions[0];int[] fp=P(Get(first,"boss_point"));int authored=Convert.ToInt32(Get(first,"biome_id").ToString());Call(R(ownMap,"Biomes").GetType(),R(ownMap,"Biomes"),"Add",authored,210);Check(Biome(fp[0],fp[1],fp[2])==210,"Authored biome did not use native owned ID map");
  var world=World(fp[0],fp[2]);int none=Convert.ToInt32(F(T("Voxel.CBiome"),"BIOME_ID_NONE").GetValue(null));Check(Convert.ToInt32(Call(worldType,world,"GetBiome",Point(-1,105,-1)))==none,"Invalid native lookup fallback changed");
  var ch=Chunk(fp[0]/16,fp[1]/16,fp[2]/16);W(ch,"IsInitialized",false);Check(Biome(fp[0],fp[1],fp[2])==none,"Uninitialized chunk fallback changed");W(ch,"IsInitialized",true);
  File.WriteAllText(args[5],Json(new{passed=true,floor_points=all.Count,raw_header_mismatches=originalMismatches,remaining=failures.Count,outside_y_negatives=negatives,actual_water_negatives=waterNegatives,assertions=checks,scope="Actual native GetIndices/VoxelWorld.GetBiome/VoxelChunk.GetBiome with final binary headers, scoped ID mapping and actual authored floor metadata. Header arrays only; renderer, voxel collision and FieldState UI/audio/save not invoked."}));
  Console.WriteLine("PASS exact dungeon biome lookup: "+checks+" assertions; "+waterNegatives+" actual coastal water cases, stock/mod-off/null/uninitialized and mapped-ID guards; no game/window/save calls.");
 }
}
