// By RetchERezzed. Actual native calls; no game, renderer or save is opened.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeZoneTransitions
{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 public class ZoneSpec {public int version;public string world_name;public Timing transition;public Zone[] zones;public HeightOverride[] height_overrides;public Link[] links;}
 public class Timing {public int fade_out_ticks,black_ticks,fade_in_ticks,cooldown_ticks,arrival_grace_ticks;public string arrival_grace_marker,road_mode;}
 public class Zone {public int id;public string name;public double[][] rectangles_xz;public double[][][] convex_hulls_xz;}
 public class HeightOverride {public int zone_id;public double[] bounds_xz;public double min_foot_y,max_foot_y;}
 public class TriggerBounds {public float XNeg,YNeg,ZNeg,XPos,YPos,ZPos;}
 public class Link {public string npc_key,reverse_npc_key;public int from_zone_id,to_zone_id,facing;public int[] source,arrival;public TriggerBounds trigger_bounds;}
 static int Main(string[] args){try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args)
 {
  string data=Path.GetFullPath(args[1]);
  AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));
  Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo Find(Type t,string n){for(;t!=null;t=t.BaseType){var f=t.GetField(n,All);if(f!=null)return f;}return null;}
  FieldInfo F(Type t,string n)=>Find(t,n)??throw new MissingFieldException(t.FullName,n);
  object R(object o,string n){var f=Find(o.GetType(),n);return f!=null?f.GetValue(o):o.GetType().GetProperty(n,All).GetValue(o,null);}
  void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
  void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
  object New(Type t)=>Activator.CreateInstance(t,true);
  object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
  object Call(Type t,object o,string n,params object[] v)
  {try{return t.GetMethods(All).Where(m=>m.Name==n&&m.GetParameters().Length==v.Length).Single(m=>m.GetParameters().Select((p,i)=>v[i]==null||p.ParameterType.IsByRef||p.ParameterType.IsInstanceOfType(v[i])).All(b=>b)).Invoke(o,v);}catch(TargetInvocationException e){throw new InvalidOperationException(t.FullName+"."+n+": "+e.InnerException,e);}}
  void Check(bool b,string m){if(!b)throw new InvalidOperationException(m);}
  float V(object o,string n)=>Convert.ToSingle(R(o,n));
  int N(object o,string n)=>Convert.ToInt32(R(o,n));
  var playerType=T("Field.Player");var bodyType=T("Field.PhysicsEntity");var nextType=T("Field.PhysicsEntityNextTick");
  Check(T("Field.VoxelField").GetMethod("HSZoneAt",All)!=null,"Missing native zoned-world membership helper");
  var vecType=F(bodyType,"Pos").FieldType;
  object Vec(float x,float y,float z){var v=New(vecType);W(v,"X",x);W(v,"Y",y);W(v,"Z",z);return v;}
  object Box(float x0,float y0,float z0,float x1,float y1,float z1)=>Activator.CreateInstance(T("Common.Boxf"),new object[]{x0,y0,z0,x1,y1,z1});
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  object Parse(string s,Type t)=>json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});

  var party=Blank(T("PartyData.Party"));var mods=Blank(T("PartyData.ModsCollection"));var headers=(IList)New(F(mods.GetType(),"_mods").FieldType);headers.Add(Parse("{\"ID\":\"c9ae41e4-b58e-4979-a186-5e6bf667e4ac\"}",T("SangData.SangModHeader")));W(mods,"_mods",headers);W(party,"Mods",mods);W(party,"EntityVariables",New(T("PartyData.EntityVariableCollection")));S("SangServices","Party",party);
  var spec=(ZoneSpec)Parse(File.ReadAllText(args[2]),typeof(ZoneSpec));
  S("SangServices","DebugFlags",Blank(T("Dev.DebugFlags")));S("SangServices","FieldState",Blank(T("Field.FieldState")));
  W(F(T("SangServices"),"FieldState").GetValue(null),"IsSetup",true);
  var textureType=F(T("Field.PhysicsPreset"),"Texture").FieldType;var textures=(IDictionary)New(F(T("Gfx.Cache"),"_textures").FieldType);
  foreach(string name in new[]{"Actor/Animal_GoatB","Actor/Animal_OwlA","Actor/Animal_OwlA_Fly","Actor/Animal_QuintarA","Actor/Animal_QuintarB","Actor/Animal_QuintarC","Actor/Animal_QuintarD","Actor/Animal_QuintarE","Actor/Animal_QuintarF","Actor/Animal_QuintarG","Actor/Animal_QuintarGolden","Actor/Animal_SalmonA_Mount","Actor/Animal_SalmonC_Mount","Actor/Animal_SalmonD_Mount","Actor/Animal_SalmonF_Mount"})textures.Add(name,Blank(textureType));
  S("Gfx.Cache","_textures",textures);Call(T("Field.CField"),null,"InitializePhysics");
  string previous=Environment.CurrentDirectory;try{Environment.CurrentDirectory=data;Call(T("Voxel.CVoxel"),null,"InitializePrimitiveBuilders");Call(T("Voxel.CVoxel"),null,"InitializeVoxelTypes");}finally{Environment.CurrentDirectory=previous;}
  var load=T("Utility.JsonIO").GetMethods(All).Single(m=>m.Name=="LoadJsonFile"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==1);var biomeType=T("Voxel.BiomeType");var stock=(Array)load.MakeGenericMethod(biomeType.MakeArrayType()).Invoke(null,new object[]{Path.Combine(data,"Content","Database","biome")});var biomes=(Array)F(T("Voxel.CBiome"),"BIOMES").GetValue(null);Array.Copy(stock,biomes,stock.Length);
  S("GameSystem","Random",new Random(1701));
  var world=Blank(T("Voxel.VoxelWorld"));var grid=Array.CreateInstance(T("Voxel.VoxelChunk"),8,16,8);
  object Point(int x,int y,int z)=>Activator.CreateInstance(T("Common.Point3"),new object[]{x,y,z});
  for(int x=0;x<8;x++)for(int y=0;y<16;y++)for(int z=0;z<8;z++)
  {
   var c=Blank(T("Voxel.VoxelChunk"));W(c,"WorldCoord",Point(x*16,y*16,z*16));W(c,"IsInitialized",true);W(c,"_biomeData",Array.CreateInstance(typeof(byte),2,2,2));var cells=Array.CreateInstance(T("Voxel.VoxelInstance"),16,16,16);W(c,"_data",cells);
   if(y==8)for(int xx=0;xx<16;xx++)for(int zz=0;zz<16;zz++){var cell=New(T("Voxel.VoxelInstance"));W(cell,"TypeID",(byte)17);cells.SetValue(cell,xx,4,zz);}
   grid.SetValue(c,x,y,z);
  }
  W(world,"_chunks",grid);var body=Activator.CreateInstance(bodyType,All,null,new object[]{world,null},null);Call(bodyType,body,"SetRadius",F(T("Field.CField"),"PLAYER_RADIUS").GetValue(null));
  var player=Blank(playerType);W(player,"Entity",body);W(player,"_mountType",Enum.ToObject(T("Field.Enums.MountType"),-1));
  var manager=New(T("Field.Entity.EntityManager"));foreach(var f in manager.GetType().GetFields(All).Where(f=>typeof(IList).IsAssignableFrom(f.FieldType)))f.SetValue(manager,New(f.FieldType));
  var npc=Blank(T("Field.Entity.EntityNpc"));var npcBody=Blank(bodyType);W(npcBody,"Pos",Vec(32.5f,133.5f,32.5f));W(npcBody,"Facing",Enum.ToObject(F(bodyType,"Facing").FieldType,5));W(npc,"Entity",npcBody);W(npc,"SpawnPoint",R(npcBody,"Pos"));W(npc,"Key","HS_ZoneProbe");
  var pages=Array.CreateInstance(T("Field.Entity.EntityNpcPage"),5);var page=New(T("Field.Entity.EntityNpcPage"));
  W(page,"IsValid",true);W(page,"Context",Enum.ToObject(F(page.GetType(),"Context").FieldType,0));W(page,"TriggerProximityRadius",0f);W(page,"TriggerProximityBox",Box(-2,-1,-1,2,2,1));
  var wait=Parse("{\"ActionType\":4,\"Data\":{\"FrameCount\":10}}",T("SangEntity.SangEntityNpcAction"));var actions=Array.CreateInstance(wait.GetType(),1);actions.SetValue(wait,0);W(page,"Actions",actions);pages.SetValue(page,1);W(npc,"Pages",pages);((IList)R(manager,"Npcs")).Add(npc);
  var field=Blank(T("Field.VoxelField"));var proc=Activator.CreateInstance(T("Field.EntityAction.EntityActionProcessor"),All,null,new object[]{player,field,world,manager},null);var queue=R(proc,"_queuedActions");
  void Position(float x,float y,float z){W(body,"Pos",Vec(x,y,z));Call(bodyType,body,"RefreshBox");}
  void Probe(float x){Position(x,133.375f,32.5f);Call(proc.GetType(),proc,"CheckForActions");}
  Probe(29.9f);Check(N(queue,"Count")==0,"Outside body fired rectangular exit");
  Probe(30.25f);Check(N(queue,"Count")==1,"Partial body overlap did not trigger automatic exit");
  var current=Call(queue.GetType(),queue,"Peek");Call(queue.GetType(),queue,"Clear");Call(current.GetType(),current,"Dispose");
  Probe(30.25f);Check(N(queue,"Count")==0,"Stationary body repeated latched proximity");
  Probe(29.9f);Probe(30.25f);Check(N(queue,"Count")==1,"Leaving/re-entering did not rearm exit");
  current=Call(queue.GetType(),queue,"Peek");Call(queue.GetType(),queue,"Clear");
  var sceneManager=Blank(T("Scene.SceneManager"));var dictionary=(IDictionary)New(F(sceneManager.GetType(),"_sceneDictionary").FieldType);var scene=Blank(T("Scene.SceneField"));dictionary.Add("SceneField",scene);W(sceneManager,"_sceneDictionary",dictionary);S("SangServices","SceneManager",sceneManager);
  var teleport=Parse("{\"ActionType\":51,\"Data\":{\"Offset\":{\"X\":80,\"Y\":0,\"Z\":16},\"PostMoveFacing\":2,\"IsRelative\":false,\"TargetMarkerKey\":null,\"Speed\":0.1,\"WaitType\":1,\"CollisionFree\":true,\"JumpType\":null,\"TeleportPoint\":0}}",wait.GetType());
  var rows=new List<object>();
  foreach(int style in new[]{0,1,8,10,11,12,13,14})
  {
   Call(playerType,player,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,false);
   W(scene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,4));W(scene,"_visibility",1f);
   Call(current.GetType(),current,"InterpretNpcActionStep",teleport);
   Check(N(scene,"State")==1&&N(scene,"_transitionType")==0&&N(scene,"_transitionSpeed")==2&&N(scene,"_nextSceneTransitionSpeed")==2,"Action51 did not schedule normal native fade");
   Check((bool)R(current,"_isWaiting")&&N(current,"_waitType")==16&&N(current,"_resumeType")==9,"Action51 resume contract mismatch");
   Check(N(current,"_anonymousParam1")==112&&N(current,"_anonymousParam2")==133&&N(current,"_anonymousParam3")==48&&N(current,"_anonymousParam4")==2,"SpawnPoint-relative teleport destination mismatch");
   Call(current.GetType(),current,"ProcessWait");Check((bool)R(current,"_isWaiting"),"Teleport resumed before transition completed");
   int frames=0;while(V(scene,"_visibility")>0){Call(T("Scene.SceneBase"),scene,"UpdateTransition");Check(++frames<200,"Native fade failed to reach black");}
   var grounded=Call(world.GetType(),world,"GetGroundedPosition",Vec(112.5f,133.375f,48.5f),N(body,"SwimType")>0);
   Check(Math.Abs(V(grounded,"Y")-133.375f)<.001f,"Native destination grounding changed dry arrival");W(body,"Vel",Vec(1,-2,3));Call(bodyType,body,"MoveTo",grounded,Enum.ToObject(F(bodyType,"Facing").FieldType,2));
   Check(V(R(body,"Vel"),"X")==0&&V(R(body,"Vel"),"Y")==0&&V(R(body,"Vel"),"Z")==0,"Native arrival did not stop velocity");Check(Equals(R(body,"LastSafePos"),grounded),"Native dry arrival did not become last-safe position style="+style+" safe="+R(body,"LastSafePos")+" target="+grounded+" disabled="+R(body,"IsSafeCoordDisabled")+" floor="+R(((Array)R(body,"Region")).GetValue(1,0,1),"TypeID"));
   Check(Convert.ToInt32(Call(playerType,player,"GetMountType"))==style,"Action51/grounding/MoveTo changed mount");rows.Add(new{style,normalFadeOutFrames=frames});
  }

  var fieldType=T("Field.VoxelField");var fieldState=F(T("SangServices"),"FieldState").GetValue(null);
  W(field,"_player",player);W(field,"_world",world);W(field,"_entityActionProcessor",proc);W(scene,"_voxelField",field);W(scene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,4));
  var cacheType=T("Voxel.ZCache");var caches=Array.CreateInstance(cacheType,1);var cache=Blank(cacheType);W(cache,"_worldName",spec.world_name);caches.SetValue(cache,0);S("Voxel.ZCache","Inst",caches);
  object Z(string name,params object[] values)=>Call(fieldType,null,name,values);
  int I(string name)=>N(field,name);float Mask(float native)=>(float)Z("HSZoneMaskOpacity",native,field);
  void Reset()=>Z("HSZoneReset",field);
  bool Rect(double[] b,float x,float z)=>Math.Floor(x)>=b[0]&&Math.Floor(x)<=b[2]&&Math.Floor(z)>=b[1]&&Math.Floor(z)<=b[3];
  bool Hull(double[][] poly,float x,float z)
  {
   double area=0;for(int i=0;i<poly.Length;i++)area+=poly[i][0]*poly[(i+1)%poly.Length][1]-poly[(i+1)%poly.Length][0]*poly[i][1];
   for(int i=0;i<poly.Length;i++){var a=poly[i];var b=poly[(i+1)%poly.Length];if(((b[0]-a[0])*(z-a[1])-(b[1]-a[1])*(x-a[0]))*(area>=0?1:-1)<-.000001)return false;}return true;
  }
  int Expected(float x,float y,float z)
  {
   foreach(var h in spec.height_overrides)if(y>=h.min_foot_y&&y<=h.max_foot_y&&Rect(h.bounds_xz,x,z))return h.zone_id;
   foreach(var area in spec.zones)if(area.rectangles_xz.Any(b=>Rect(b,x,z))||area.convex_hulls_xz.Any(h=>Hull(h,x,z)))return area.id;return -1;
  }
  int membershipChecks=0;
  int At(float x,float y,float z)=>(int)Z("HSZoneAt",x,y,z);
  var samples=new Dictionary<int,float[]>();
  foreach(float y in new[]{118f,132.75f,133f,196f})for(float x=.5f;x<1024;x+=16)for(float z=.5f;z<1024;z+=16)
  {
   int expected=Expected(x,y,z);Check(At(x,y,z)==expected,"Native membership disagrees at "+x+","+y+","+z);membershipChecks++;
   if(y==133&&expected>=0&&!samples.ContainsKey(expected))samples.Add(expected,new[]{x,y,z});
  }
  foreach(var area in spec.zones)foreach(var poly in area.convex_hulls_xz)foreach(var vertex in poly)
   foreach(float offset in new[]{-.001f,0,.001f}){float x=(float)vertex[0]+offset,z=(float)vertex[1]+offset;Check(At(x,133,z)==Expected(x,133,z),"Hull edge ownership mismatch");membershipChecks++;}

  foreach(var h in spec.height_overrides)
  {
   float x=(float)(h.bounds_xz[0]+h.bounds_xz[2]+1)/2,z=(float)(h.bounds_xz[1]+h.bounds_xz[3]+1)/2;
   foreach(float foot in new[]{(float)h.min_foot_y-.001f,(float)h.min_foot_y,(float)((h.min_foot_y+h.max_foot_y)/2),(float)h.max_foot_y,(float)h.max_foot_y+.001f})
   {Check(At(x,foot,z)==Expected(x,foot,z),"Exact height-override boundary mismatch");membershipChecks++;}
  }
  Check(samples.Count==15,"Not all fifteen sections have a substantial ground sample");
  Check(At(490.5f,196,575.5f)==0&&At(300.5f,132.75f,570.5f)==1&&At(300.5f,133,570.5f)!=1,"Tree/cave height priority failed");
  Check(At(-50,133,-50)==-1,"Unknown coordinates invented a section");
  var bodyFields=bodyType.GetFields(All).Where(f=>!f.IsStatic).ToArray();var playerFields=playerType.GetFields(All).Where(f=>!f.IsStatic).ToArray();int preservedTicks=0;
  void Tick()
  {
   var beforeBody=bodyFields.Select(f=>f.GetValue(body)).ToArray();var beforePlayer=playerFields.Select(f=>f.GetValue(player)).ToArray();Z("HSZoneTick",field);
   Check(bodyFields.Select((f,i)=>Equals(f.GetValue(body),beforeBody[i])).All(v=>v),"Zone tick mutated native body physics/state");
   Check(playerFields.Select((f,i)=>Equals(f.GetValue(player),beforePlayer[i])).All(v=>v),"Zone tick mutated player/mount/input state");preservedTicks++;
  }
  void In(int id){var q=samples[id];W(body,"Pos",Vec(q[0],q[1]+V(R(body,"Radius"),"Y"),q[2]));}
  var alphaTrace=new List<float>();
  foreach(int style in new[]{0,1,8,10,11,12,13,14})
  {
   Call(playerType,player,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,false);
   W(body,"Vel",Vec(.12f,-.04f,.08f));W(body,"IsGrounded",false);W(body,"IsWet",true);W(body,"IsSubmerged",true);W(player,"_holdJump",true);
   Reset();In(0);Tick();Check(I("HSZoneLast")==0&&I("HSZoneFadeTick")==0,"First membership must seed silently");
   In(2);Tick();Check(I("HSZoneFadeTick")==0,"One boundary sample bypassed hysteresis");Tick();Check(I("HSZoneFadeTick")==1&&I("HSZoneGrace")==120&&I("HSZoneCooldown")==120,"Stable crossing did not arm fade/grace/cooldown");
   for(int frame=1;frame<=25;frame++)
   {
    if(frame>1)Tick();float expected=frame<=12?frame/12f:frame==13?1:(25-frame)/12f;
    Check(Math.Abs(Mask(0)-expected)<.00001,"Overlay phase mismatch at "+frame);Check(Mask(.7f)>=.7f,"Zone overlay weakened an existing native mask");if(style==0)alphaTrace.Add(Mask(0));
   }
   Tick();Check(I("HSZoneFadeTick")==0&&Mask(0)==0,"Overlay did not end after25ticks");
   In(0);Tick();Check(I("HSZoneLast")==0&&I("HSZoneFadeTick")==0,"Cooldown caused a border bounce");
   while(I("HSZoneCooldown")>0)Tick();In(2);Tick();Tick();Check(I("HSZoneFadeTick")==1,"Crossing failed to rearm after cooldown");
  }
  Reset();In(0);Tick();In(2);Tick();In(0);Tick();In(2);Tick();Check(I("HSZoneFadeTick")==0,"Border wiggle caused flicker");
  Reset();In(0);Tick();In(2);Tick();W(body,"Pos",Vec(-50,133.375f,-50));Tick();In(2);Tick();Check(I("HSZoneFadeTick")==0,"Unknown ownership bridged nonconsecutive boundary samples");
  Reset();In(0);Tick();In(2);Tick();Tick();
  void Guard(string label,Action change,Action restore)
  {
   W(field,"HSZoneFadeTick",7);W(field,"HSZoneGrace",120);change();Tick();Check(I("HSZoneFadeTick")==0&&I("HSZoneGrace")==0,label+" retained transient state");restore();
  }
  Guard("pause",()=>W(fieldState,"IsPaused",true),()=>W(fieldState,"IsPaused",false));
  Guard("unrelated scene",()=>W(scene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,3)),()=>W(scene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,4)));
  Guard("stock world",()=>W(cache,"_worldName","field"),()=>W(cache,"_worldName",spec.world_name));
  Guard("mod off",()=>W(mods,"_mods",New(headers.GetType())),()=>W(mods,"_mods",headers));
  Guard("loading",()=>W(fieldState,"IsSetup",false),()=>W(fieldState,"IsSetup",true));
  Guard("party null",()=>S("SangServices","Party",null),()=>S("SangServices","Party",party));
  Guard("player null",()=>W(field,"_player",null),()=>W(field,"_player",player));
  W(field,"HSZoneFadeTick",8);W(fieldState,"IsPaused",true);Check(Mask(.4f)==.4f&&I("HSZoneFadeTick")==0,"Paused render did not reset hidden overlay");W(fieldState,"IsPaused",false);

  Reset();In(0);Tick();W(current,"_isWaiting",true);W(current,"_waitType",Enum.ToObject(F(current.GetType(),"_waitType").FieldType,0));W(current,"Context",Enum.ToObject(F(current.GetType(),"Context").FieldType,0));Call(queue.GetType(),queue,"Enqueue",current);
  W(field,"HSZoneFadeTick",7);W(field,"HSZoneGrace",120);Tick();Check(I("HSZoneFadeTick")==7&&I("HSZoneGrace")==120&&Mask(.4f)==.4f,"Synchronous queue advanced or displayed a boundary overlay");
  W(current,"Context",Enum.ToObject(F(current.GetType(),"Context").FieldType,2));Tick();Check(I("HSZoneFadeTick")==0&&I("HSZoneGrace")==0,"Cinematic retained transient zone state");
  W(current,"Context",Enum.ToObject(F(current.GetType(),"Context").FieldType,0));W(current,"_waitType",Enum.ToObject(F(current.GetType(),"_waitType").FieldType,17));W(field,"HSZoneGrace",120);Tick();Check(I("HSZoneGrace")==0,"Battle return queue retained grace");
  Call(queue.GetType(),queue,"Clear");W(current,"_isWaiting",false);

  Reset();In(0);Tick();In(2);Tick();Tick();var replacement=Blank(bodyType);W(replacement,"Pos",R(body,"Pos"));W(replacement,"Radius",R(body,"Radius"));W(player,"Entity",replacement);Tick();Check(I("HSZoneFadeTick")==0&&I("HSZoneGrace")==0&&I("HSZoneLast")==2,"Replacement current-player entity inherited previous transient state");W(player,"Entity",body);Reset();
  // Only exact authored road signals arm grace; the marker is consumed rather
  // than becoming a saved quest flag. A false marker remains a native clear.
  Check(spec.links.Length>0,"No authored native portal keys");W(npc,"Key",spec.links[0].npc_key);Reset();In(2);
  string signal="{\"ActionType\":6,\"Data\":{\"Scope\":2,\"VariableKey\":\""+spec.transition.arrival_grace_marker+"\",\"VariableType\":0,\"Flag\":true}}";
  var mark=Parse(signal,wait.GetType());Call(current.GetType(),current,"InterpretNpcActionStep",mark);
  Check(I("HSZoneGrace")==120&&I("HSZoneCooldown")==120&&I("HSZoneLast")==2&&I("HSZoneFadeTick")==0,"Post51 marker did not reseed exact arrival");
  Check(!(bool)Call(R(party,"EntityVariables").GetType(),R(party,"EntityVariables"),"GetGlobalFlag",spec.transition.arrival_grace_marker),"Transient marker was persisted");
  Call(current.GetType(),current,"InterpretNpcActionStep",Parse(signal.Replace("true","false"),wait.GetType()));Tick();Check(I("HSZoneGrace")==119&&I("HSZoneFadeTick")==0,"Road arrival caused a second overlay");
  Reset();W(npc,"Key","UnrelatedNpc");Call(current.GetType(),current,"InterpretNpcActionStep",mark);Check(I("HSZoneGrace")==0,"Unrelated NPC armed zone grace");
  Call(current.GetType(),current,"InterpretNpcActionStep",Parse(signal.Replace("true","false"),wait.GetType()));W(npc,"Key",spec.links[0].npc_key);


  var suppliedMod=Parse(File.ReadAllText(args[3]),T("SangData.SangMod"));
  var portalKeySet=new HashSet<string>(spec.links.Select(l=>l.npc_key));
  var suppliedPortals=((IEnumerable)R(suppliedMod,"Entities")).Cast<object>().Where(e=>R(e,"NpcData")!=null&&portalKeySet.Contains((string)R(R(e,"NpcData"),"Key"))).ToDictionary(e=>(string)R(R(e,"NpcData"),"Key"));
  bool allowCanonical=args.Length>5&&bool.Parse(args[5]);
  bool continuous=spec.transition.road_mode=="continuous_mask";
  if(continuous)
   Check(suppliedPortals.Count==0&&!((IEnumerable)R(suppliedMod,"Entities")).Cast<object>().Any(e=>R(e,"NpcData")!=null&&((string)R(R(e,"NpcData"),"Key")??"").StartsWith("HS_Zone_")),"Continuous-mask production mod still contains teleport road controllers");
  else Check(suppliedPortals.Count==spec.links.Length||allowCanonical&&suppliedPortals.Count==0,"Supplied mod is missing authored zone portals; canon-only fixture must be explicitly enabled");

  // Native chunk eviction increments NPC generation and invalidates its active
  // action. Portals must retain their controller until the post51 queue ends.
  var retentionEngine=New(T("Field.PhysicsEngine"));W(retentionEngine,"_npcs",New(F(retentionEngine.GetType(),"_npcs").FieldType));W(manager,"_physicsEngine",retentionEngine);W(manager,"_npcPool",New(F(manager.GetType(),"_npcPool").FieldType));
  var eviction=New(T("Common.Box"));foreach(var axis in new[]{"X","Y","Z"}){W(eviction,axis+"Neg",0);W(eviction,axis+"Pos",axis=="Y"?255:1);}
  var actionType=T("Field.EntityAction.EntityAction");var triggerType=T("SangEntity.SangEntityEnums.SangEntityNpcTriggerType");
  var lifetimeAction=New(actionType);W(npc,"KeepSpawned",false);Call(actionType,lifetimeAction,"Setup",npc,Enum.ToObject(triggerType,1));int generation=N(npc,"GenerationIndex");
  Call(manager.GetType(),manager,"DespawnEntitiesOutsideArea",eviction);Check(N(npc,"GenerationIndex")==generation+1&&!(bool)Call(actionType,lifetimeAction,"get_IsValid"),"Native eviction negative control failed to invalidate an unpinned portal queue");
  ((IList)R(manager,"Npcs")).Add(npc);W(npc,"KeepSpawned",true);lifetimeAction=New(actionType);Call(actionType,lifetimeAction,"Setup",npc,Enum.ToObject(triggerType,1));
  Call(manager.GetType(),manager,"DespawnEntitiesOutsideArea",eviction);Check(((IList)R(manager,"Npcs")).Count==1&&(bool)Call(actionType,lifetimeAction,"get_IsValid"),"Pinned portal queue did not survive native chunk eviction");Call(actionType,lifetimeAction,"Dispose");
  int portalQueues=0,heldArrivalChecks=0,productionMembershipCrossings=0;
  if(continuous)
  {
   ((IList)R(manager,"Npcs")).Clear();Call(queue.GetType(),queue,"Clear");
   var movementEngine=New(T("Field.PhysicsEngine"));
   // Find adjacent native-owned ground positions for each of the15 sections.
   // Both directions, foot/all7Quintars and full/low held force cross with real
   // ApplyForce/NextTick/collision/Apply; the mask may not mutate those results.
   foreach(var sample in samples)
   {
    float[] a=null,b=null;
    for(int distance=1;distance<1024&&a==null;distance++)foreach(var axis in new[]{new[]{1,0},new[]{-1,0},new[]{0,1},new[]{0,-1}})
    {
     float x=sample.Value[0]+axis[0]*distance,z=sample.Value[2]+axis[1]*distance;
     float px=x-axis[0],pz=z-axis[1];int left=At(px,133,pz),right=At(x,133,z);
     if(left==sample.Key&&right>=0&&right!=left){a=new[]{px,133f,pz};b=new[]{x,133f,z};break;}
    }
    Check(a!=null,"No physical membership boundary for section"+sample.Key);
    foreach(bool reverseDirection in new[]{false,true})foreach(int style in new[]{0,1,8,10,11,12,13,14})foreach(float speed in new[]{.1f,.02f})
    {
     var from=reverseDirection?b:a;var to=reverseDirection?a:b;float dx=to[0]-from[0],dz=to[2]-from[2];
     Call(playerType,player,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,false);Reset();
     Position(from[0],133+V(R(body,"Radius"),"Y"),from[2]);W(body,"Vel",Vec(0,0,0));W(body,"_friction",1f);W(body,"IsGrounded",true);W(body,"IsWet",false);W(body,"IsSubmerged",false);Tick();
     int initial=At(from[0],133,from[2]),destination=At(to[0],133,to[2]);bool faded=false;
     for(int frame=0;frame<Math.Ceiling(3/speed);frame++)
     {
      W(body,"Force",Vec(dx*speed/.1f,0,dz*speed/.1f));Call(bodyType,body,"ApplyForce");var movementNext=R(body,"NextTick");Call(movementNext.GetType(),movementNext,"Reset",body);
      Call(movementEngine.GetType(),movementEngine,"ApplyBoxCollision",body,Box(-2048,132,-2048,3072,133,3072),null,false);Call(movementNext.GetType(),movementNext,"Apply",body);
      Tick();faded|=I("HSZoneFadeTick")>0;Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==0,"Continuous road movement queued a transition");
      Check(Convert.ToInt32(Call(playerType,player,"GetMountType"))==style,"Membership crossing changed mount");
     }
     Check(faded&&I("HSZoneLast")!=initial,"Continuous grounded motion did not invoke membership fade section="+sample.Key+" reverse="+reverseDirection+" style="+style+" speed="+speed+" faded="+faded+" last="+I("HSZoneLast")+" initial="+initial+" from="+string.Join(",",from)+" to="+string.Join(",",to)+" pos="+R(body,"Pos")+" vel="+R(body,"Vel"));productionMembershipCrossings++;
    }
   }
   Check(productionMembershipCrossings==480,"Lost production membership crossing cases");
  }


  foreach(var link in continuous?new Link[0]:spec.links)
  {
   var reverse=spec.links.Single(l=>l.npc_key==link.reverse_npc_key);var bounds=link.trigger_bounds;
   int dx=link.facing==0?-1:link.facing==3?1:0,dz=link.facing==2?-1:link.facing==5?1:0;
   Check(Math.Abs(dx)+Math.Abs(dz)==1,"Portal used a vertical or unknown native facing");
   float rx=(reverse.trigger_bounds.XNeg+reverse.trigger_bounds.XPos)/2,rz=(reverse.trigger_bounds.ZNeg+reverse.trigger_bounds.ZPos)/2;
   Check(dx*(link.arrival[0]+.5f-rx)+dz*(link.arrival[2]+.5f-rz)>0,"Portal facing points back toward reverse trigger: "+link.npc_key);
   foreach(int style in new[]{0,1,8,10,11,12,13,14})
   {
    Call(playerType,player,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,false);Reset();Call(queue.GetType(),queue,"Clear");
    W(npc,"Key",link.npc_key);var spawn=Vec(link.source[0]+.5f,link.source[1]+.5f,link.source[2]+.5f);W(npc,"SpawnPoint",spawn);W(npcBody,"Pos",spawn);
    string warp="{\"ActionType\":51,\"Data\":{\"Offset\":{\"X\":"+(link.arrival[0]-link.source[0])+",\"Y\":"+(link.arrival[1]-link.source[1])+",\"Z\":"+(link.arrival[2]-link.source[2])+"},\"PostMoveFacing\":"+link.facing+",\"IsRelative\":false}}";
    var script=Parse("[{\"ActionType\":0},"+warp+","+signal+","+signal.Replace("true","false")+",{\"ActionType\":2}]",wait.GetType().MakeArrayType());

    if(suppliedPortals.Count>0)
    {
     var record=suppliedPortals[link.npc_key];var coord=R(record,"Coord");Check(new[]{N(coord,"X"),N(coord,"Y"),N(coord,"Z")}.SequenceEqual(link.source),"Authored NPC source moved after offset calculation");
     Check(((IEnumerable)R(R(record,"NpcData"),"Outfits")).Cast<object>().All(o=>(bool)R(o,"KeepSpawned")),"Authored portal can despawn before its trailing marker");
     var dataPage=((IEnumerable)R(R(record,"NpcData"),"Pages")).Cast<object>().Single(p=>N(p,"TriggerType")==1);
     Check(N(dataPage,"Context")==0&&N(R(dataPage,"Condition"),"ConditionType")==0&&!(bool)R(dataPage,"TriggerOnExitProximity")&&V(dataPage,"TriggerProximityRadius")==0,"Portal is gated or not an inbound synchronous rectangle");
     var box=R(dataPage,"TriggerProximityBox");
     foreach(var axis in new[]{"X","Y","Z"})foreach(var side in new[]{"Neg","Pos"})
      Check(Math.Abs(V(box,axis+side)+V(spawn,axis)-Convert.ToSingle(link.trigger_bounds.GetType().GetField(axis+side).GetValue(link.trigger_bounds)))<.0001f,"Final absolute trigger disagrees with native NPC-relative volume");
     script=R(dataPage,"Actions");var steps=((IEnumerable)script).Cast<object>().ToArray();
     Check(steps.Select(a=>N(a,"ActionType")).SequenceEqual(new[]{0,51,6,6,2}),"Authored portal queue is not0/51/markertrue/markerfalse/2");
     Check((string)R(R(steps[2],"Data"),"VariableKey")==spec.transition.arrival_grace_marker&&(bool)R(R(steps[2],"Data"),"Flag")&&!(bool)R(R(steps[3],"Data"),"Flag"),"Authored portal marker pair changed");
    }
    page=New(T("Field.Entity.EntityNpcPage"));W(page,"IsValid",true);W(page,"Context",Enum.ToObject(F(page.GetType(),"Context").FieldType,0));W(page,"Actions",script);

    W(page,"TriggerProximityBox",Box(bounds.XNeg-V(spawn,"X"),bounds.YNeg-V(spawn,"Y"),bounds.ZNeg-V(spawn,"Z"),bounds.XPos-V(spawn,"X"),bounds.YPos-V(spawn,"Y"),bounds.ZPos-V(spawn,"Z")));pages.SetValue(page,1);
    Position((bounds.XNeg+bounds.XPos)/2,link.source[1]+V(R(body,"Radius"),"Y"),(bounds.ZNeg+bounds.ZPos)/2);
    W(scene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,4));Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==1,"Authored proximity did not queue: "+link.npc_key);
    current=Call(queue.GetType(),queue,"Peek");Call(current.GetType(),current,"InterpretNpcAction");
    Check((bool)R(current,"_isWaiting")&&N(current,"_waitType")==16&&N(current,"_npcActionIndex")==2,"0/51 queue did not stop at native transition wait");
    Check(N(current,"_anonymousParam1")==link.arrival[0]&&N(current,"_anonymousParam2")==link.arrival[1]&&N(current,"_anonymousParam3")==link.arrival[2],"Final NPC-relative offset disagrees with arrival");
    // Execute the actual arrival physics primitives while deliberately omitting
    // Scene.ExecuteTransition's chunk-save/async scheduling side effects.
    var dest=Call(world.GetType(),world,"GetGroundedPosition",Vec(link.arrival[0]+.5f,link.arrival[1]+V(R(body,"Radius"),"Y"),link.arrival[2]+.5f),N(body,"SwimType")>0);
    Call(bodyType,body,"MoveTo",dest,Enum.ToObject(F(bodyType,"Facing").FieldType,link.facing));Check(Equals(R(body,"LastSafePos"),dest),"Road arrival lost native safe floor");
    W(current,"_resumeType",Enum.ToObject(F(current.GetType(),"_resumeType").FieldType,0));W(scene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,4));Call(current.GetType(),current,"ProcessWait");Call(current.GetType(),current,"InterpretNpcAction");
    Check(I("HSZoneGrace")==120&&I("HSZoneFadeTick")==0&&I("HSZoneLast")==link.to_zone_id,"Post51 true/false marker queue failed to reseed destination");
    Call(proc.GetType(),proc,"ProcessQueuedActions");Check(N(queue,"Count")==0,"Native portal queue failed to release");Check(Convert.ToInt32(Call(playerType,player,"GetMountType"))==style,"Portal queue changed Quintar appearance");
    // A freshly loaded reverse trigger is unlatched. Holding the same inward
    // movement for ten frames must still not queue the reverse transition.
    W(npc,"Key",reverse.npc_key);spawn=Vec(reverse.source[0]+.5f,reverse.source[1]+.5f,reverse.source[2]+.5f);W(npc,"SpawnPoint",spawn);W(npcBody,"Pos",spawn);var rb=reverse.trigger_bounds;
    page=New(T("Field.Entity.EntityNpcPage"));W(page,"IsValid",true);W(page,"Actions",script);W(page,"Context",Enum.ToObject(F(page.GetType(),"Context").FieldType,0));
    W(page,"TriggerProximityBox",Box(rb.XNeg-V(spawn,"X"),rb.YNeg-V(spawn,"Y"),rb.ZNeg-V(spawn,"Z"),rb.XPos-V(spawn,"X"),rb.YPos-V(spawn,"Y"),rb.ZPos-V(spawn,"Z")));pages.SetValue(page,1);
    for(int frame=0;frame<=10;frame++)
    {Position(link.arrival[0]+.5f+dx*.1f*frame,link.arrival[1]+V(R(body,"Radius"),"Y"),link.arrival[2]+.5f+dz*.1f*frame);Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==0,"Held arrival immediately bounced: "+link.npc_key);heldArrivalChecks++;}
    portalQueues++;
   }
  }
  // The actual stock contact queue, including idle sparks, remains blocked
  // for120ticks; pursuit is tested separately with unchanged native Update.
  var sparkData=((IEnumerable)R(suppliedMod,"Sparks")).Cast<object>().Single(x=>N(x,"ID")==1801);
  var st=T("Field.Entity.EntitySpark");var enemySpark=Activator.CreateInstance(st,All,null,new object[]{world},null);var enemy=R(enemySpark,"Entity");
  W(enemySpark,"_data",sparkData);W(enemySpark,"IsUnique",false);W(enemy,"BiomeID",(byte)175);W(enemy,"BaseBiomeID",(byte)175);W(enemy,"Pos",Vec(40.5f,133.375f,40.5f));W(body,"Pos",R(enemy,"Pos"));W(body,"IsGrounded",true);Call(bodyType,body,"RefreshBox");
  ((IList)R(manager,"Npcs")).Clear();((IList)R(manager,"Sparks")).Add(enemySpark);W(current,"_isWaiting",false);W(current,"_isActive",false);Call(queue.GetType(),queue,"Clear");
  var flags=F(T("SangServices"),"DebugFlags").GetValue(null);var movement=R(flags,"Movement");W(movement,"EnableSparks",true);W(flags,"Movement",movement);
  Z("HSZoneArrive",field);
  for(int i=0;i<120;i++){Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==0,"Idle ordinary contact escaped grace at tick"+i);Tick();}
  Check(I("HSZoneGrace")==0,"Grace duration drifted from120fieldticks");Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==1,"Ordinary battle remained blocked after grace");Call(queue.GetType(),queue,"Clear");W(enemySpark,"IsTriggered",false);
  Z("HSZoneArrive",field);W(enemySpark,"IsUnique",true);Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==1,"Unique battle was suppressed");Call(queue.GetType(),queue,"Clear");W(enemySpark,"IsTriggered",false);W(enemySpark,"IsUnique",false);
  W(enemy,"BiomeID",(byte)186);Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==1,"Tutorial battle was suppressed");Call(queue.GetType(),queue,"Clear");W(enemySpark,"IsTriggered",false);W(enemy,"BiomeID",(byte)175);


  W(enemy,"BaseBiomeID",(byte)186);Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==1,"Tutorial base-biome battle was suppressed");Call(queue.GetType(),queue,"Clear");W(enemySpark,"IsTriggered",false);W(enemy,"BaseBiomeID",(byte)175);
  Z("HSZoneArrive",field);W(mods,"_mods",New(headers.GetType()));Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==1&&I("HSZoneGrace")==0,"Mod-off contact retained zone immunity");Call(queue.GetType(),queue,"Clear");W(enemySpark,"IsTriggered",false);W(mods,"_mods",headers);
  // Native ordinary pursuit keeps running during arrival grace. In particular
  // neither CheckCond nor Update/UpdateMovement is modified by this patch.
  W(body,"Pos",Vec(40.5f,133.375f,40.5f));W(body,"BiomeID",(byte)175);W(body,"BaseBiomeID",(byte)175);W(body,"IsWet",false);W(body,"IsSubmerged",false);W(body,"IsGrounded",true);
  Call(bodyType,enemy,"SetRadius",F(T("Field.CField"),"SPARK_RADIUS").GetValue(null));W(enemy,"Pos",Vec(39f,133.375f,40.5f));W(enemy,"Vel",Vec(0,0,0));W(enemy,"IsGrounded",true);W(enemy,"Region",Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3));Call(bodyType,enemy,"RefreshBox");W(enemy,"_friction",1f);W(enemy,"Gravity_Air",.02f);
  W(enemySpark,"_initialBaseBiomeID",(byte)175);W(enemySpark,"SpawnPoint",R(enemy,"Pos"));W(enemySpark,"_alertDist",V(sparkData,"AlertDist"));W(enemySpark,"_aggroDist",V(sparkData,"AggroDist"));W(enemySpark,"_aggroSpeed",V(sparkData,"AggroSpeed"));W(enemySpark,"_wanderType",R(sparkData,"WanderType"));W(enemySpark,"_alertToAggroTimer",N(sparkData,"AlertToAggroTime"));Call(st,enemySpark,"SetState",Enum.ToObject(F(st,"_state").FieldType,0));S("Voxel.VoxelRaycast","_world",world);
  Z("HSZoneArrive",field);float pursuitStart=V(R(enemy,"Pos"),"X");int aggroFrame=-1;var engine=New(T("Field.PhysicsEngine"));
  for(int frame=0;frame<30;frame++)
  {
   Call(st,enemySpark,"Update",body,false);if(N(enemySpark,"_state")==2&&aggroFrame<0)aggroFrame=frame;
   Call(bodyType,enemy,"ApplyForce");var nt=R(enemy,"NextTick");Call(nt.GetType(),nt,"Reset",enemy);Call(engine.GetType(),engine,"ApplyBoxCollision",enemy,Box(0,132,0,128,133,128),null,false);Call(nt.GetType(),nt,"Apply",enemy);
   Call(proc.GetType(),proc,"CheckForActions");Check(N(queue,"Count")==0,"Pursuit bypassed contact grace");Tick();
  }
  Check(aggroFrame>=0&&V(R(enemy,"Pos"),"X")>pursuitStart&&!((bool)R(enemySpark,"IsEscaped")),"Arrival grace disabled actual native pursuit");
  // Confirm exact injected call sites without invoking the GPU renderer,
  // asynchronous field loader or native chunk-save transition callback.
  bool HasCall(Type owner,string methodName,MethodInfo helper)
  {
   var bytes=owner.GetMethods(All).Single(m=>m.Name==methodName).GetMethodBody().GetILAsByteArray();var token=BitConverter.GetBytes(helper.MetadataToken);
   for(int i=0;i+4<bytes.Length;i++)if(bytes[i]==0x28&&Enumerable.Range(0,4).All(j=>bytes[i+j+1]==token[j]))return true;return false;
  }
  Check(HasCall(T("Scene.SceneField"),"RenderMask",fieldType.GetMethod("HSZoneMaskOpacity",All)),"Real RenderMask does not call opacity wrapper");
  Check(HasCall(fieldType,"Update",fieldType.GetMethod("HSZoneTick",All)),"Real post-Update hook missing");
  Check(HasCall(fieldType,"SetupAsync",fieldType.GetMethod("HSZoneReset",All)),"Real load reset hook missing");
  Check(HasCall(proc.GetType(),"CheckForActions",fieldType.GetMethod("HSZoneAllowSparkContact",All)),"Real contact gate missing");
  File.WriteAllText(args[4],(string)json.GetMethod("SerializeObject",new[]{typeof(object)}).Invoke(null,new object[]{new{productionRoadMode=spec.transition.road_mode??"teleport",productionMembershipCrossings,membershipChecks,preservedTicks,alphaTrace,portalQueues,heldArrivalChecks,portalKeys=spec.links.Length,actualAuthoredModPortals=suppliedPortals.Count,canonicalPortalFixture=!continuous&&allowCanonical&&suppliedPortals.Count==0,nativeProximityAnd51=rows,ordinaryGraceTicks=120,queuedNpcLifetimePreserved=true,pursuitAggroFrame=aggroFrame,pursuitDistance=V(R(enemy,"Pos"),"X")-pursuitStart,
   scope="Actual generated native helpers and hooks, stock proximity/contact queues,51scheduling/waits/fade math, dry grounding/MoveTo. Render call verified by actual IL; no GPU, asyncScene execution or chunk saving."}}));
  Console.WriteLine("PASS native sections ("+(continuous?"continuous mask/0 road controllers/"+productionMembershipCrossings+" real-physics crossings":"legacy teleport")+"): "+membershipChecks+" membership points;25-tick mask/120-tick cooldown; "+preservedTicks+" unchanged body/player state ticks; "+portalQueues+" native road queues; "+heldArrivalChecks+" held-arrival negatives;120-tick idle contact grace; pursuit still aggros at frame"+aggroFrame+"; unique/tutorial unchanged; foot and all7Quintars");
 }
}
