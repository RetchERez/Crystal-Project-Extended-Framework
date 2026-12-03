// By RetchERezzed. Actual native visible-spark eligibility, pursuit and contact.
// Synthetic flat air/ground fixture; never invokes the game entry point.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
class NativeMountedEncounters
{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
 static int Main(string[] a){try{Run(a);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args)
 {
  string data=Path.GetFullPath(args[1]);AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo F(Type t,string n)=>t.GetField(n,All)??throw new MissingFieldException(t.FullName,n);
  object R(object o,string n)=>F(o.GetType(),n).GetValue(o);void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
  void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
  object New(Type t,params object[] v)
  {
   if(v.Length==0&&t.IsValueType)return Activator.CreateInstance(t);
   var constructors=t.GetConstructors(All&~BindingFlags.Static).Where(c=>c.GetParameters().Length==v.Length&&c.GetParameters().Select((p,i)=>v[i]==null||p.ParameterType.IsInstanceOfType(v[i])).All(b=>b)).ToArray();
   if(constructors.Length!=1)throw new InvalidOperationException("Constructor ambiguity "+t.FullName+" count="+constructors.Length);
   return constructors[0].Invoke(v);
  }
  object Call(Type t,object o,string n,params object[] v)
  {var ms=t.GetMethods(All).Where(m=>m.Name==n&&m.GetParameters().Length==v.Length).ToArray();var m=ms.Length==1?ms[0]:ms.Single(x=>x.GetParameters().Select((p,i)=>v[i]==null||p.ParameterType.IsByRef||p.ParameterType.IsInstanceOfType(v[i])).All(b=>b));try{return m.Invoke(o,v);}catch(TargetInvocationException e){throw new InvalidOperationException(t.FullName+"."+n+": "+e.InnerException,e);}}
  void Check(bool b,string s){if(!b)throw new InvalidOperationException(s);}int N(object o,string n)=>Convert.ToInt32(R(o,n));float V(object o,string n)=>Convert.ToSingle(R(o,n));
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");object Parse(string s,Type t)=>json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});
  var mod=Parse(File.ReadAllText(args[2]),T("SangData.SangMod"));var sparkData=((IEnumerable)R(mod,"Sparks")).Cast<object>().Single(x=>N(x,"ID")==1801);
  Check((bool)R(sparkData,"RequiresLos"),"Fixture must use actual roadside line-of-sight requirement");
  var party=Blank(T("PartyData.Party"));W(party,"EntityVariables",New(T("PartyData.EntityVariableCollection")));var mods=Blank(T("PartyData.ModsCollection"));var headers=(IList)New(F(mods.GetType(),"_mods").FieldType);headers.Add(Parse("{\"ID\":\"c9ae41e4-b58e-4979-a186-5e6bf667e4ac\"}",T("SangData.SangModHeader")));W(mods,"_mods",headers);W(party,"Mods",mods);S("SangServices","Party",party);
  var field=Blank(T("Field.FieldState"));W(field,"BaseBiomeID",(byte)175);S("SangServices","FieldState",field);S("SangServices","UserData",Blank(T("PartyData.UserData")));S("GameSystem","Random",new Random(734));S("Gfx.Graphics","IsFixed60Fps",true);
  var debug=Blank(T("Dev.DebugFlags"));var movement=R(debug,"Movement");W(movement,"EnableSparks",true);W(debug,"Movement",movement);S("SangServices","DebugFlags",debug);
  var textureType=F(T("Field.PhysicsPreset"),"Texture").FieldType;var textures=(IDictionary)New(F(T("Gfx.Cache"),"_textures").FieldType);
  foreach(string n in new[]{"Actor/Animal_GoatB","Actor/Animal_OwlA","Actor/Animal_OwlA_Fly","Actor/Animal_QuintarA","Actor/Animal_QuintarB","Actor/Animal_QuintarC","Actor/Animal_QuintarD","Actor/Animal_QuintarE","Actor/Animal_QuintarF","Actor/Animal_QuintarG","Actor/Animal_QuintarGolden","Actor/Animal_SalmonA_Mount","Actor/Animal_SalmonC_Mount","Actor/Animal_SalmonD_Mount","Actor/Animal_SalmonF_Mount"})textures.Add(n,Blank(textureType));S("Gfx.Cache","_textures",textures);Call(T("Field.CField"),null,"InitializePhysics");
  string previous=Environment.CurrentDirectory;try{Environment.CurrentDirectory=data;Call(T("Voxel.CVoxel"),null,"InitializePrimitiveBuilders");Call(T("Voxel.CVoxel"),null,"InitializeVoxelTypes");}finally{Environment.CurrentDirectory=previous;}
  var bt=T("Field.PhysicsEntity");var pt=T("Field.Player");var st=T("Field.Entity.EntitySpark");var vt=F(bt,"Pos").FieldType;
  object Vec(float x,float y,float z)=>New(vt,x,y,z);object Point(int x,int y,int z)=>New(T("Common.Point3"),x,y,z);
  object Box(float x0,float y0,float z0,float x1,float y1,float z1)=>New(T("Common.Boxf"),x0,y0,z0,x1,y1,z1);
  var world=Blank(T("Voxel.VoxelWorld"));var grid=Array.CreateInstance(T("Voxel.VoxelChunk"),8,16,8);
  for(int x=0;x<8;x++)for(int y=0;y<16;y++)for(int z=0;z<8;z++){var c=Blank(T("Voxel.VoxelChunk"));W(c,"WorldCoord",Point(x*16,y*16,z*16));W(c,"IsInitialized",true);W(c,"_data",Array.CreateInstance(T("Voxel.VoxelInstance"),16,16,16));grid.SetValue(c,x,y,z);}
  W(world,"_chunks",grid);S("Voxel.VoxelRaycast","_world",world);
  var sceneManager=Blank(T("Scene.SceneManager"));var sceneDictionary=(IDictionary)New(F(sceneManager.GetType(),"_sceneDictionary").FieldType);
  var fieldScene=Blank(T("Scene.SceneField"));W(fieldScene,"State",Enum.ToObject(F(T("Scene.SceneBase"),"State").FieldType,4));sceneDictionary.Add("SceneField",fieldScene);W(sceneManager,"_sceneDictionary",sceneDictionary);S("SangServices","SceneManager",sceneManager);
  var rows=new List<object>();int[] styles={0,1,8,10,11,12,13,14};
  foreach(bool enabled in new[]{true,false})foreach(int style in styles)
  {
   W(mods,"_mods",enabled?headers:New(headers.GetType()));
   var body=New(bt,world,null);Call(bt,body,"SetRadius",F(T("Field.CField"),"PLAYER_RADIUS").GetValue(null));
   var player=Blank(pt);W(player,"Entity",body);W(player,"_mountType",Enum.ToObject(T("Field.Enums.MountType"),-1));Call(pt,player,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,true);
   W(body,"BiomeID",(byte)175);W(body,"Pos",Vec(40.5f,133.375f,40.5f));W(body,"Vel",Vec(0,0,0));W(body,"IsGrounded",true);Call(bt,body,"RefreshBox");
   var spark=New(st,world);var enemy=R(spark,"Entity");Call(bt,enemy,"SetRadius",F(T("Field.CField"),"SPARK_RADIUS").GetValue(null));
   W(enemy,"BiomeID",(byte)175);W(enemy,"Pos",Vec(39f,133.375f,40.5f));W(enemy,"Vel",Vec(0,0,0));W(enemy,"IsGrounded",true);W(enemy,"Region",Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3));Call(bt,enemy,"RefreshBox");W(enemy,"_friction",1f);W(enemy,"Gravity_Air",.02f);
   W(spark,"_data",sparkData);W(spark,"_initialBaseBiomeID",(byte)175);W(spark,"SpawnPoint",R(enemy,"Pos"));W(spark,"_alertDist",V(sparkData,"AlertDist"));W(spark,"_aggroDist",V(sparkData,"AggroDist"));W(spark,"_aggroSpeed",V(sparkData,"AggroSpeed"));
   W(spark,"_wanderType",R(sparkData,"WanderType"));W(spark,"_alertToAggroTimer",N(sparkData,"AlertToAggroTime"));Call(st,spark,"SetState",Enum.ToObject(F(st,"_state").FieldType,0));
   var manager=New(T("Field.Entity.EntityManager"));foreach(var f in manager.GetType().GetFields(All).Where(f=>typeof(IList).IsAssignableFrom(f.FieldType)))f.SetValue(manager,New(f.FieldType));((IList)R(manager,"Sparks")).Add(spark);
   var processor=New(T("Field.EntityAction.EntityActionProcessor"),player,Blank(T("Field.VoxelField")),world,manager);var queue=R(processor,"_queuedActions");
   void ClearQueue()=>Call(queue.GetType(),queue,"Clear");int Count()=>Convert.ToInt32(queue.GetType().GetProperty("Count").GetValue(queue,null));
   var engine=New(T("Field.PhysicsEngine"));int aggroFrame=-1,contactFrame=-1;
   for(int frame=0;frame<100;frame++)
   {
    Call(st,spark,"Update",body,false);
    if(N(spark,"_state")==2&&aggroFrame<0)aggroFrame=frame;
    Call(bt,enemy,"ApplyForce");var next=R(enemy,"NextTick");Call(next.GetType(),next,"Reset",enemy);
    Call(engine.GetType(),engine,"ApplyBoxCollision",enemy,Box(0,132,0,128,133,128),null,false);Call(next.GetType(),next,"Apply",enemy);
    Call(processor.GetType(),processor,"CheckForActions");
    if(Count()>0){contactFrame=frame;break;}
   }
   Check(aggroFrame>=0,"Mounted pursuit never entered Aggro style="+style+" campaign="+enabled);
   Check(contactFrame>=0,"Pursuit never queued an ordinary contact battle style="+style+" campaign="+enabled);
   var queued=Call(queue.GetType(),queue,"Peek");Check(ReferenceEquals(R(queued,"_spark"),spark),"Contact did not queue original spark");
   Check(Convert.ToInt32(Call(pt,player,"GetMountType"))==style,"Contact changed mount appearance");
   W(queued,"_isWaiting",true);W(queued,"_waitType",Enum.ToObject(F(queued.GetType(),"_waitType").FieldType,17));Call(queued.GetType(),queued,"ProcessWait");
   Check(!(bool)R(queued,"_isWaiting")&&Convert.ToInt32(Call(pt,player,"GetMountType"))==style,"Native field-return completion lost the selected mount");
   ClearQueue();Call(st,spark,"Reprieve");Check((bool)R(spark,"IsEscaped")&&N(spark,"_escapeTimer")==120,"Native post-battle reprieve changed");
   Call(processor.GetType(),processor,"CheckForActions");Check(Count()==0,"Post-battle grace did not suppress contact");
   Call(st,spark,"Escape");Check((bool)R(spark,"IsEscaped")&&N(spark,"_escapeTimer")==240,"Native escape grace changed");
   Call(processor.GetType(),processor,"CheckForActions");Check(Count()==0,"Post-escape grace did not suppress contact");W(spark,"IsEscaped",false);
   W(spark,"IsTriggered",true);Call(processor.GetType(),processor,"CheckForActions");Check(Count()==0,"Already-triggered spark queued twice");W(spark,"IsTriggered",false);
   W(body,"Pos",Vec(40.5f,133.375f,40.5f));W(enemy,"Pos",Vec(42f,133.375f,40.5f));W(spark,"_playerPos",R(body,"Pos"));W(spark,"_playerDist",1.5f);W(spark,"_maxPlayerDist",8f);
   Check((bool)Call(st,spark,"CheckCond",body),"Clear native LoS rejected mounted player");
   var wallChunk=grid.GetValue(2,8,2);var wallData=(Array)R(wallChunk,"_data");var voxel=New(T("Voxel.VoxelInstance"));W(voxel,"TypeID",(byte)9);wallData.SetValue(voxel,9,5,8);
   Check(!(bool)Call(st,spark,"CheckCond",body),"Native sight wall was bypassed");wallData.SetValue(New(T("Voxel.VoxelInstance")),9,5,8);
   W(body,"BiomeID",(byte)172);Check((bool)Call(st,spark,"CheckCond",body)==!enabled,"Safe town condition changed");
   if(enabled)
   {
    W(enemy,"Pos",Vec(40.6f,133.375f,40.5f));ClearQueue();Call(processor.GetType(),processor,"CheckForActions");Check(Count()==1,"Town negative fixture did not reach the actual spark-action gate");
    var townAction=Call(queue.GetType(),queue,"Peek");Call(townAction.GetType(),townAction,"InterpretSparkAction");Check(!(bool)R(spark,"IsTriggered")&&!(bool)R(townAction,"_isActive"),"Town contact bypassed the native campaign action guard");ClearQueue();
   }
   W(body,"BiomeID",(byte)175);
   Call(queue.GetType(),queue,"Enqueue",queued);var oldTarget=R(spark,"_playerPosTarget");Call(st,spark,"Update",body,true);Check(Equals(R(spark,"_playerPosTarget"),oldTarget),"Busy/cutscene spark advanced targeting");ClearQueue();
   rows.Add(new{enabled,style,aggroFrame,contactFrame,mountPreserved=true,nativeFieldReturnPreserved=true,clearLos=true,blockedLos=true,escapeGraceFrames=240,reprieveFrames=120,townGuard=true,busyGuard=true});
  }
  var serialize=json.GetMethod("SerializeObject",new[]{typeof(object)});if(args.Length>3)File.WriteAllText(args[3],(string)serialize.Invoke(null,new object[]{new{rows,patchRequired=false,scope="Actual native SetMountType,CheckCond/voxel LoS,Update/UpdateState/UpdateMovement,ApplyForce,Reset/box collision/Apply andCheckForActions ordinary spark queue. Flat synthetic world; no scene transition/battle controller or game entrypoint."}}));
  Console.WriteLine("PASS native visible-spark pursuit and ordinary contact queue for foot+7Quintars, campaign enabled/disabled; actual clear/blocked voxel LoS, town contact guard, busy/cutscene pause,120/240frame grace, duplicate contact and native field-return mount preservation");
 }
}
