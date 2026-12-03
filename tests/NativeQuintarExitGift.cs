// Actual native arrival orders/waits/queue and collision resolver against an immutable world snapshot.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
class NativeQuintarExitGift
{
 public class Bounds {public float XNeg{get;set;}public float XPos{get;set;}public float YNeg{get;set;}public float YPos{get;set;}public float ZNeg{get;set;}public float ZPos{get;set;}}
 public class Arrival {public Bounds trigger_bounds{get;set;}public int[] inside_start{get;set;}public int[] outside_end{get;set;}public int[][] enter_waypoints{get;set;}public int[][] exit_waypoints{get;set;}}
 public class Contract {public int[] door{get;set;}public Arrival first_arrival_walk{get;set;}public Dictionary<string,int[]> actor_sites{get;set;}}
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static int Main(string[] a){try{Run(a);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args)
 {
  if(args.Length!=5&&args.Length!=6)throw new ArgumentException("Usage: probe candidate.exe ownedGameDirectory mod.json placement_contract.json snapshot-world.dat [homecoming]");
  bool homecoming=args.Length==6;
  string data=Path.GetFullPath(args[1]);
  AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));
  Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo F(Type t,string n)=>t.GetField(n,All)??throw new MissingFieldException(t.FullName,n);
  object R(object o,string n){var f=o.GetType().GetField(n,All);if(f!=null)return f.GetValue(o);var p=o.GetType().GetProperty(n,All);if(p!=null)return p.GetValue(o,null);throw new MissingFieldException(o.GetType().FullName,n);}
  void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
  void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
  object New(Type t,params object[] v){if(v.Length==0&&t.IsValueType)return Activator.CreateInstance(t);return t.GetConstructors(All&~BindingFlags.Static).Single(c=>c.GetParameters().Length==v.Length&&c.GetParameters().Select((p,i)=>v[i]==null||p.ParameterType.IsInstanceOfType(v[i])).All(b=>b)).Invoke(v);}
  object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
  object Call(Type t,object o,string n,params object[] v){var mm=t.GetMethods(All).Where(m=>m.Name==n&&m.GetParameters().Length==v.Length).ToArray();var m=mm.Length==1?mm[0]:mm.Single(x=>x.GetParameters().Select((p,i)=>v[i]==null||p.ParameterType.IsByRef||p.ParameterType.IsInstanceOfType(v[i])).All(b=>b));try{return m.Invoke(o,v);}catch(TargetInvocationException e){throw new InvalidOperationException(t.FullName+"."+n+": "+e.InnerException,e);}}
  IEnumerable<object> Rows(object o,string n)=>((IEnumerable)R(o,n)).Cast<object>();
  int N(object o,string n)=>Convert.ToInt32(R(o,n));float V(object o,string n)=>Convert.ToSingle(R(o,n));
  void Check(bool b,string m){if(!b)throw new InvalidOperationException(m);}
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  object Parse(string s,Type t)=>json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});
  string source=File.ReadAllText(args[2]);var mod=Parse(source,T("SangData.SangMod"));var plan=(Contract)Parse(File.ReadAllText(args[3]),typeof(Contract));
  var entities=Rows(mod,"Entities").ToArray();
  object SourceNpc(string key)=>entities.Single(r=>R(r,"NpcData")!=null&&(string)R(R(r,"NpcData"),"Key")==key);
  var keeperData=SourceNpc("THS_QuintarStable_0");var animalData=SourceNpc("THS_QuintarGiftMount");
  var ownerData=homecoming?SourceNpc("THS_NanWelcome"):keeperData;
  var scenePage=Rows(R(ownerData,"NpcData"),"Pages").Single(p=>N(p,"TriggerType")==1);
  Check(N(scenePage,"Context")==2&&!(bool)R(scenePage,"TriggerOnExitProximity"),"Arrival must be one inbound cinematic");
  Check(!entities.Any(e=>N(e,"ID")==108150),"Balcony lock remains");
  var party=Blank(T("PartyData.Party"));var variables=New(T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",variables);
  var mods=Blank(T("PartyData.ModsCollection"));var ml=(IList)New(F(mods.GetType(),"_mods").FieldType);ml.Add(Parse(source,T("SangData.SangModHeader")));W(mods,"_mods",ml);W(party,"Mods",mods);
  var items=New(T("PartyData.ItemCollection"));var money=New(T("PartyData.Currency"));W(party,"Items",items);W(party,"Currency",money);
  S("SangServices","Party",party);S("SangServices","FieldState",Blank(T("Field.FieldState")));S("SangServices","DebugFlags",Blank(T("Dev.DebugFlags")));S("SangServices","MenuState",Blank(T("Field.MenuState")));
  S("Audio.AudioManager","_effectManager",New(T("Audio.Disabled.DisabledEffectManager")));
  S("GameSystem","Random",new Random(1701));
  if(homecoming)Call(variables.GetType(),variables,"SetGlobalFlag","HS_TutorialExitReady",true);
  var textures=(IDictionary)New(F(T("Gfx.Cache"),"_textures").FieldType);textures.Add("System/NullTexture",null);S("Gfx.Cache","_textures",textures);
  Call(T("Field.CField"),null,"InitializePhysics");
  var load=T("Utility.JsonIO").GetMethods(All).Single(m=>m.Name=="LoadJsonFile"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==1);
  var biomeType=T("Voxel.BiomeType");var stockBiomes=(Array)load.MakeGenericMethod(biomeType.MakeArrayType()).Invoke(null,new object[]{Path.Combine(data,"Content","Database","biome")});
  var biomes=(Array)F(T("Voxel.CBiome"),"BIOMES").GetValue(null);Array.Copy(stockBiomes,biomes,stockBiomes.Length);foreach(var b in Rows(mod,"Biomes"))biomes.SetValue(b,N(b,"ID"));
  string previous=Environment.CurrentDirectory;
  try{Environment.CurrentDirectory=data;Call(T("Voxel.CVoxel"),null,"InitializePrimitiveBuilders");Call(T("Voxel.CVoxel"),null,"InitializeVoxelTypes");}finally{Environment.CurrentDirectory=previous;}
  var types=(Array)F(T("Voxel.CVoxel"),"TYPES").GetValue(null);
  var lookup=New(T("Voxel.ZLookup"));byte[] worldBytes=File.ReadAllBytes(args[4]);
  using(var zip=new ZipArchive(new MemoryStream(worldBytes,2,worldBytes.Length-2),ZipArchiveMode.Read))
  using(var input=zip.Entries.Single(e=>e.FullName.EndsWith(".dat")&&!e.FullName.Contains("/")).Open())
  using(var buffer=new MemoryStream()){input.CopyTo(buffer);Call(lookup.GetType(),lookup,"LoadBinary",new BinaryReader(new MemoryStream(buffer.ToArray())));}
  var chunks=new Dictionary<string,object>();var horizontal=new Dictionary<string,Dictionary<int,byte[]>>();
  object Point(int x,int y,int z)=>New(T("Common.Point3"),x,y,z);
  object Chunk(int cx,int cy,int cz)
  {
   string key=cx+","+cy+","+cz;if(chunks.ContainsKey(key))return chunks[key];string h=cx+","+cz;
   if(!horizontal.ContainsKey(h))
   {
    var pt=lookup.GetType().GetMethod("Read",All).GetParameters()[0].ParameterType;var bytes=(MemoryStream)Call(lookup.GetType(),lookup,"Read",New(pt,cx,cz));
    var layers=new Dictionary<int,byte[]>();using(var zz=new ZipArchive(new MemoryStream(bytes.ToArray()),ZipArchiveMode.Read))foreach(var e in zz.Entries)
    {int y;if(!e.FullName.StartsWith("y")||!int.TryParse(e.FullName.Substring(1,e.FullName.Length-5),out y))continue;using(var a=e.Open())using(var b=new MemoryStream()){a.CopyTo(b);layers[y]=b.ToArray();}}
    horizontal[h]=layers;
   }
   var c=Blank(T("Voxel.VoxelChunk"));W(c,"IsInitialized",true);W(c,"WorldCoord",Point(cx*16,cy*16,cz*16));W(c,"_data",Array.CreateInstance(T("Voxel.VoxelInstance"),16,16,16));W(c,"_biomeData",Array.CreateInstance(typeof(byte),2,2,2));
   if(horizontal[h].ContainsKey(cy)){var s=new MemoryStream(horizontal[h][cy]);S("Voxel.VoxelChunk","_readerMemoryStream",s);S("Voxel.VoxelChunk","_binaryReader",new BinaryReader(s));Call(c.GetType(),c,"IO_ReadStreamVoxelData",0);}
   chunks[key]=c;return c;
  }
  object Voxel(int x,int y,int z)=>((Array)R(Chunk(x/16,y/16,z/16),"_data")).GetValue(x%16,y%16,z%16);
  bool Solid(int x,int y,int z){var t=types.GetValue(N(Voxel(x,y,z),"TypeID"));return (bool)R(t,"Collides")||(bool)R(t,"CollidesSubUnit");}
  int sx=homecoming?19:plan.door[0]/16-3,sz=plan.door[2]/16-3,nx=homecoming?16:8;var grid=Array.CreateInstance(T("Voxel.VoxelChunk"),nx,16,8);
  var ownerCoord=R(ownerData,"Coord");
  for(int x=0;x<nx;x++)for(int y=0;y<16;y++)for(int z=0;z<8;z++){var c=Blank(T("Voxel.VoxelChunk"));W(c,"WorldCoord",Point((sx+x)*16,y*16,(sz+z)*16));if((Math.Abs(sx+x-plan.door[0]/16)<=1&&Math.Abs(sz+z-plan.door[2]/16)<=1)||(homecoming&&Math.Abs(sx+x-N(ownerCoord,"X")/16)<=1&&Math.Abs(sz+z-N(ownerCoord,"Z")/16)<=1))c=Chunk(sx+x,y,sz+z);grid.SetValue(c,x,y,z);}
  var world=Blank(T("Voxel.VoxelWorld"));W(world,"_chunks",grid);
  var bodyType=T("Field.PhysicsEntity");var playerType=T("Field.Player");var npcType=T("Field.Entity.EntityNpc");var vector=F(bodyType,"Pos").FieldType;
  object Vec(float x,float y,float z)=>New(vector,x,y,z);
  object Box(float x0,float y0,float z0,float x1,float y1,float z1)=>New(T("Common.Boxf"),x0,y0,z0,x1,y1,z1);
  var radius=F(T("Field.CField"),"PLAYER_RADIUS").GetValue(null);float rx=V(radius,"X"),ry=V(radius,"Y"),rz=V(radius,"Z");
  var body=New(bodyType,world,null);Call(bodyType,body,"SetRadius",radius);W(body,"IsGrounded",true);W(body,"NpcCollision",Enum.ToObject(F(bodyType,"NpcCollision").FieldType,3));
  var player=Blank(playerType);W(player,"Entity",body);W(player,"_moveOrder",New(T("Field.PhysicsEntityMoveOrder"),body));W(player,"_mountType",Enum.ToObject(T("Field.Enums.MountType"),-1));Call(playerType,player,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),0),false,true);
  var engine=New(T("Field.PhysicsEngine"));
  object Npc(object src)
  {
   var n=Blank(npcType);var d=R(src,"NpcData");W(n,"Key",R(d,"Key"));W(n,"_dataPages",R(d,"Pages"));W(n,"_dataOutfits",R(d,"Outfits"));W(n,"_hasValidOutfit",true);W(n,"Pages",Array.CreateInstance(T("Field.Entity.EntityNpcPage"),5));
   W(n,"_tempFlags",New(F(npcType,"_tempFlags").FieldType));W(n,"_tempNumbers",New(F(npcType,"_tempNumbers").FieldType));var b=New(bodyType,world,null);var p=R(src,"Coord");var pos=Vec(N(p,"X")+.5f,N(p,"Y")+.5f,N(p,"Z")+.5f);W(b,"Pos",pos);W(n,"SpawnPoint",pos);W(n,"Entity",b);Call(npcType,n,"RefreshCurrentPage");return n;
  }
  var keeper=Npc(ownerData);var animal=Npc(animalData);var manager=New(T("Field.Entity.EntityManager"));foreach(var f in manager.GetType().GetFields(All).Where(f=>typeof(IList).IsAssignableFrom(f.FieldType)))f.SetValue(manager,New(f.FieldType));
  W(engine,"_npcs",New(F(engine.GetType(),"_npcs").FieldType));W(manager,"_physicsEngine",engine);W(manager,"_npcPool",New(F(manager.GetType(),"_npcPool").FieldType));((IList)R(manager,"Npcs")).Add(keeper);((IList)R(manager,"Npcs")).Add(animal);
  if(homecoming){((IList)R(manager,"Npcs")).Add(Npc(keeperData));((IList)R(manager,"Npcs")).Add(Npc(SourceNpc("HS_HeadquartersSteward")));}
  var processor=New(T("Field.EntityAction.EntityActionProcessor"),player,Blank(T("Field.VoxelField")),world,manager);var bars=Blank(T("Window.Field.Entity.WindowCinematicLetterbox"));W(processor,"_windowCinematicLetterbox",bars);var queue=R(processor,"_queuedActions");
  bool Flag(string k)=>(bool)Call(variables.GetType(),variables,"GetGlobalFlag",k);
  int QueueCount()=>N(queue,"Count");
  void Position(float x,float y,float z){W(body,"Pos",Vec(x,y,z));Call(bodyType,body,"RefreshBox");Call(bodyType,body,"RefreshRegion");}
  object Probe(float x,float y,float z){Position(x,y,z);Call(processor.GetType(),processor,"CheckForActions");return QueueCount()==0?null:Call(queue.GetType(),queue,"Peek");}
  float floor=plan.door[1],cx=plan.door[0]+.5f;
  Check(Probe(cx,floor+ry,plan.door[2]+3)==null,"Initial outside spawn fired arrival");
  var initial=homecoming?new[]{N(ownerCoord,"X"),N(ownerCoord,"Y"),N(ownerCoord,"Z")}:plan.first_arrival_walk.inside_start;
  var current=Probe(initial[0]+.5f,initial[1]+ry,initial[2]+.5f);Check(current!=null&&N(current,"Context")==2,"Inbound entry did not lock cinematic queue");
  W(current,"_isWaiting",true);W(current,"_waitType",Enum.ToObject(F(current.GetType(),"_waitType").FieldType,0));W(current,"_waitFrames",300);Call(processor.GetType(),processor,"Update");Check(N(bars,"State")==3&&QueueCount()==1,"Native bars/control did not stay active");W(current,"_isWaiting",false);
  var order=R(player,"_moveOrder");var spoken=new List<string>();var destinations=new List<int[]>();int walkedFrames=0,narrations=0,teleports=0;
  var actorBoxes=plan.actor_sites.Values.Where(p=>p[1]==floor).Select(p=>Box(p[0]+.5f-rx,p[1],p[2]+.5f-rz,p[0]+.5f+rx,p[1]+1,p[2]+.5f+rz)).ToArray();
  void Walk(object step)
  {
   var d=R(step,"Data");Check(N(d,"WaitType")==1&&!(bool)R(d,"CollisionFree")&&V(d,"Speed")==.08f,"Move is not visible waited collision-aware walking");
   var off=R(d,"Offset");var anchor=ownerCoord;int[] target={N(anchor,"X")+N(off,"X"),N(anchor,"Y")+N(off,"Y"),N(anchor,"Z")+N(off,"Z")};destinations.Add(target);
   var saved=R(current,"_npcActions");var array=Array.CreateInstance(step.GetType(),2);array.SetValue(step,0);array.SetValue(Parse("{\"ActionType\":4,\"Data\":{\"FrameCount\":0}}",step.GetType()),1);W(current,"_npcActions",array);W(current,"_npcActionIndex",0);
   Call(current.GetType(),current,"InterpretNpcActionStep",step);int frames=0;
   while((bool)Call(playerType,player,"GetIsMoveActionActive"))
   {
    Check(QueueCount()==1&&N(current,"Context")==2,"Control released during walking");
    float bx=V(R(body,"Pos"),"X"),bz=V(R(body,"Pos"),"Z");Call(order.GetType(),order,"Update");
    if(!(bool)R(order,"IsMoving")){Call(playerType,player,"CancelMoveAction");break;}
    W(body,"Force",R(order,"Vel"));Call(bodyType,body,"ApplyForce");var next=R(body,"NextTick");var pos=R(next,"NewPos");
    int px=(int)Math.Floor(V(pos,"X")),pz=(int)Math.Floor(V(pos,"Z"));
    for(int x=px-1;x<=px+1;x++)for(int y=(int)floor-1;y<=(int)floor+2;y++)for(int z=pz-1;z<=pz+1;z++)if(Solid(x,y,z))Call(engine.GetType(),engine,"ApplyBoxCollision",body,Box(x,y,z,x+1,y+1,z+1),null,true);
    foreach(var b in actorBoxes)Call(engine.GetType(),engine,"ApplyBoxCollision",body,b,null,true);
    var np=R(next,"NewPos");W(body,"Vel",Vec(V(np,"X")-bx,0,V(np,"Z")-bz));Position(V(np,"X"),floor+ry,V(np,"Z"));W(body,"IsGrounded",true);
    Call(current.GetType(),current,"ProcessWait");Check(++frames<240,"Move stalled or timed out before target");walkedFrames++;
   }
   Check(Math.Abs(V(R(body,"Pos"),"X")-(target[0]+.5f))<.002&&Math.Abs(V(R(body,"Pos"),"Z")-(target[2]+.5f))<.002,"Move wait ended before exact target");
   Call(current.GetType(),current,"ProcessWait");Check(!(bool)R(current,"_isWaiting"),"Native movement wait failed to finish");W(current,"_npcActions",saved);
  }
  var nativeItems=Rows(mod,"Items").ToDictionary(i=>N(i,"ID"));
  void Execute(IEnumerable<object> steps)
  {
   foreach(var step in steps)
   {
    Check(QueueCount()==1&&N(current,"Context")==2,"Control released before final action");int kind=N(step,"ActionType");var d=R(step,"Data");
    if(kind==3){bool yes=(bool)Call(npcType,keeper,"EvaluateCondition",R(d,"Condition"));Execute(Rows(d,yes?"ConditionActionsTrue":"ConditionActionsFalse"));}
    else if(kind==34)Walk(step);
    else if(kind==6||kind==48||kind==0||kind==60)Call(current.GetType(),current,"InterpretNpcActionStep",step);
    else if(kind==8){if(N(d,"LootType")==3)Call(money.GetType(),money,"Collect",N(d,"LootValue")*N(d,"Count"));else{Check(N(d,"LootType")==1,"Unexpected provision kind");Call(items.GetType(),items,"Add",nativeItems[N(d,"LootValue")],N(d,"Count"));}}
    else if(kind==26){Check(Flag("THS_Quintar_Basic"),"Mount preceded ownership");Check(V(R(body,"Pos"),"Z")>=plan.door[2]+1,"Mount granted before outside");Call(playerType,player,"SetMountType",R(d,"MountType"),false,true);}
    else if(kind==51&&homecoming){
     var scenes=Blank(T("Scene.SceneManager"));var dictionary=(IDictionary)New(F(scenes.GetType(),"_sceneDictionary").FieldType);var fieldScene=Blank(T("Scene.SceneField"));dictionary.Add("SceneField",fieldScene);W(scenes,"_sceneDictionary",dictionary);S("SangServices","SceneManager",scenes);
     W(fieldScene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,4));W(fieldScene,"_visibility",1f);
     Call(current.GetType(),current,"InterpretNpcActionStep",step);
     Check(N(fieldScene,"State")==1&&N(current,"_waitType")==16&&N(current,"_resumeType")==9,"Cave transfer lost native fade/wait contract");
     Check(N(current,"_anonymousParam1")==487&&N(current,"_anonymousParam2")==133&&N(current,"_anonymousParam3")==534,"Cave transfer targets Lantern Court instead of the real tree");
     var landed=Call(world.GetType(),world,"GetGroundedPosition",Vec(487.5f,133+ry,534.5f),false);Call(bodyType,body,"MoveTo",landed,Enum.ToObject(F(bodyType,"Facing").FieldType,5));W(current,"_isWaiting",false);teleports++;
    }
    else if(kind==23&&homecoming){Check(teleports==1&&Flag("HS_NanWelcomed")&&Flag("HS_NanWelcomePlaying")&&Flag("HS_CutscenePlaying"),"Welcome preceded HQ transfer or Nan enable");Check(V(R(body,"Pos"),"X")==487.5f&&V(R(body,"Pos"),"Z")==534.5f,"Welcome is in the wrong room");narrations++;}
    else if(kind==1||kind==65){if(kind==65)Check((string)R(d,"NpcKey")=="HS_HeadquartersSteward"||(homecoming&&(string)R(d,"NpcKey")=="THS_QuintarStable_0"),"Wrong named speaker");else Check(Flag("THS_Quintar_Basic")&&Convert.ToInt32(Call(playerType,player,"GetMountType"))==1,"Keeper speech preceded guaranteed mount");if(homecoming)Check(narrations==1,"Typed dialogue preceded short welcome");spoken.Add((string)R(d,"Message"));}
    else Check(kind==2||kind==4,"Unexpected question/narration/teleport "+kind);
   }
  }
  Execute(((IEnumerable)R(current,"_npcActions")).Cast<object>());
  Check(Flag("THS_CONCORD_BEGUN")&&Flag("THS_Quintar_Basic")&&N(money,"Amount")==175,"Completion lost quest/basic/gold");
  foreach(var pair in new[]{new[]{1800,4},new[]{1801,2},new[]{1802,1},new[]{1810,4}})Check(Convert.ToInt32(Call(items.GetType(),items,"Quantity",nativeItems[pair[0]]))==pair[1],"Wrong native provision "+pair[0]);
  if(homecoming){Check(spoken.Count==8&&spoken[0].StartsWith("I was that little girl")&&!spoken.Any(s=>s.Contains("I'm Nan"))&&narrations==1,"Identity must be typed once after I'm Nan");Check(!Flag("HS_NanWelcomePlaying")&&!Flag("HS_CutscenePlaying"),"Voice state leaked into gameplay");}
  else Check(spoken.Count==5&&spoken[0]=="Nan: You are not alone, dear heart. Others are waiting along the roads and in the towns. Gather three companions before facing an Archdemon."&&spoken[1]=="Nan: Bring the eight Star-Seals home. The keeper outside has your Quintar."&&spoken[2]=="Whoever owned this Quintar took care of her."&&spoken[3]=="That is my name on her tack. Oh... it was me?"&&spoken[4]=="Please take good care of her. She is yours to ride.","Arrival panels changed");
  Check(destinations.Count==(homecoming?0:plan.first_arrival_walk.enter_waypoints.Length)+plan.first_arrival_walk.exit_waypoints.Length&&walkedFrames>100,"Missing visible walking");
  Check(!(bool)Call(npcType,animal,"HasValidOutfit"),"Animal remains after transfer");
  Call(current.GetType(),current,"Dispose");Call(queue.GetType(),queue,"Dequeue");Call(processor.GetType(),processor,"Update");Check(N(bars,"State")==1&&QueueCount()==0,"Control/bars did not release after handoff");
  Call(playerType,player,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),0),false,true);
  Check(Probe(initial[0]+.5f,initial[1]+ry,initial[2]+.5f)==null&&Convert.ToInt32(Call(playerType,player,"GetMountType"))==0&&N(money,"Amount")==175,"Reentry repeated walk/rewards/mount");
  if(homecoming){Console.WriteLine("PASS native cave-to-tree transfer scheduling/grounding; short welcome then3typed identity panels, Nan/keeper speaker keys, Context2 held through"+destinations.Count+" collision-tested outward moves/"+walkedFrames+" frames and guaranteed Quintar; silent reentry/no duplicate rewards. Transition destination applied without async scene/GPU, narration UI suppressed; no game/save writes.");return;}
  W(party,"UnlockedDoors",New(F(party.GetType(),"UnlockedDoors").FieldType));
  object WorldNear(int x,int z)
  {
   int ax=x/16-3,az=z/16-3;var cells=Array.CreateInstance(T("Voxel.VoxelChunk"),8,16,8);
   for(int i=0;i<8;i++)for(int y=0;y<16;y++)for(int j=0;j<8;j++){var c=Blank(T("Voxel.VoxelChunk"));W(c,"WorldCoord",Point((ax+i)*16,y*16,(az+j)*16));if(Math.Abs(ax+i-x/16)<=1&&Math.Abs(az+j-z/16)<=1)c=Chunk(ax+i,y,az+j);cells.SetValue(c,i,y,j);}
   var w=Blank(T("Voxel.VoxelWorld"));W(w,"_chunks",cells);return w;
  }
  float SweepGate(object[] doors,float x,float y,float z)
  {
   var b=Blank(bodyType);W(b,"NextTick",New(T("Field.PhysicsEntityNextTick")));Call(bodyType,b,"SetRadius",radius);W(b,"Gravity_Air",.02f);
   float progress=x-1.5f;
   for(int frame=0;frame<125;frame++)
   {
    W(b,"Pos",Vec(progress,y+ry,z));W(b,"Vel",Vec(.04f,0,0));Call(R(b,"NextTick").GetType(),R(b,"NextTick"),"Reset",b);
    foreach(var door in doors)if(N(R(door,"Entity"),"PlayerCollision")==3)Call(engine.GetType(),engine,"ApplyBoxCollision",b,R(R(door,"Entity"),"Box"),null,true);
    progress=V(R(R(b,"NextTick"),"NewPos"),"X");
   }
   return progress;
  }
  int gateLanes=0;
  foreach(string flag in new[]{"THS_TREE_HEART_OPEN","HS_TutorialExitReady"})
  {
   var records=entities.Where(e=>R(e,"DoorData")!=null&&(string)R(R(e,"DoorData"),"RequiredGlobalFlag")==flag).OrderBy(e=>N(R(e,"Coord"),"Z")).ToArray();
   Check(records.Length==3,"Three-wide lock needs3 native parts: "+flag);
   var center=R(records[1],"Coord");int gx=N(center,"X"),gy=N(center,"Y"),gz=N(center,"Z");
   Call(variables.GetType(),variables,"SetGlobalFlag",flag,false);
   var doors=records.Select(r=>{var d=New(T("Field.Entity.EntityDoor"),WorldNear(gx,gz));Call(d.GetType(),d,"Setup",r);return d;}).ToArray();
   foreach(var d in doors)((IList)R(manager,"Doors")).Add(d);
   var doorRadius=F(T("Field.CField"),"DOOR_RADIUS").GetValue(null);
   Check(V(doorRadius,"X")==.375f&&V(doorRadius,"Z")==.375f,"Native collider width changed");
   Check(2*ry>2-2*V(doorRadius,"Y"),"Player could fit above closed doors below the2-high story-gate lintel");
   Call(variables.GetType(),variables,"SetGlobalFlag","THS_BOSS_VEYRA",true);Call(processor.GetType(),processor,"CheckForActions");
   Check(doors.All(d=>(bool)R(d,"IsLocked")&&N(R(d,"Entity"),"PlayerCollision")==3),"Unrelated victory unlocked a gate part");
   foreach(float lane in new[]{gz-.5f,(float)gz,gz+.5f,gz+1f,gz+1.5f})Check(SweepGate(doors,gx,gy,lane)<gx+.5f,"Closed center/gap/side lane bypassed "+flag);
   foreach(float lift in new[]{.25f,.5f,1f,2-2*ry-.01f})
    foreach(float lane in new[]{gz-.5f,(float)gz,gz+.5f,gz+1f,gz+1.5f})Check(SweepGate(doors,gx,gy+lift,lane)<gx+.5f,"Raised/jump-height lane bypassed below2-high lintel "+flag);
   Call(variables.GetType(),variables,"SetGlobalFlag",flag,true);Call(processor.GetType(),processor,"CheckForActions");
   Check(doors.All(d=>!(bool)R(d,"IsLocked")&&N(R(d,"Entity"),"PlayerCollision")==0),"Native field update did not unlock all3 parts");
   foreach(float lane in new[]{gz-.5f,(float)gz,gz+.5f,gz+1f,gz+1.5f}){Check(SweepGate(doors,gx,gy,lane)>gx+2,"Unlocked lane remained blocked "+flag);gateLanes++;}
  }
  Console.WriteLine("PASS native3-wide castle/tutorial:6 actual DoorType3 Setup colliders,0.75tile width; native CheckForActions synchronizes all3 on each original flag; "+gateLanes+" center/side/inter-part lanes blocked before and traversable after,40raised/jump-height lane negatives, unrelated-boss negative,0.75-high player cannot fit0.0625 overhead below2-high lintel. Actor-collider sweeps use snapshot world for Setup; final geometry clearance remains NativeSeamlessWorld's responsibility.");
  Console.WriteLine("PASS native mandatory Gaia arrival: outside negative; inbound Context2 queue/letterbox; "+destinations.Count+" MovePlayerTo34 segments/"+walkedFrames+" walking frames with actual native orders/End waits and world/actor box collisions, exact targets;2Nan NPC-key +3keeper panels; original175gold/4tonics/2mana/1revive/4scrolls once; outside BASIC/mount before release; open balcony; silent reentry. UI/particles suppressed; no game/save writes");
 }
}
