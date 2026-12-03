// By RetchERezzed. Executes actual native helpers/physics; never starts the game.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeJumpRecovery
{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 public class Contract {public Course[] courses;public int void_voxel_id,plane_y,floor_y,foot_y,recovery_y,damage_percent;}
 public class Course {public string region,name;public int[] bounds_xz,entry,exit,reward_point;public int[][] platform_rectangles,walking_bypass_rectangles;}
 static int Main(string[] args){try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args)
 {
  string data=Path.GetFullPath(args[1]);
  AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(Path.GetFullPath(args[0]));
  Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo F(Type t,string n)=>t.GetField(n,All)??throw new MissingFieldException(t.FullName,n);
  object R(object o,string n)=>F(o.GetType(),n).GetValue(o);
  void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
  void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
  object New(Type t)=>Activator.CreateInstance(t,true);
  object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
  object Call(Type t,object o,string n,params object[] v)
  {try{return t.GetMethods(All).Single(m=>m.Name==n&&m.GetParameters().Length==v.Length).Invoke(o,v);}catch(TargetInvocationException e){throw new InvalidOperationException(t.FullName+"."+n+": "+e.InnerException,e);}}
  void Check(bool b,string m){if(!b)throw new InvalidOperationException(m);}
  float V(object o,string n)=>Convert.ToSingle(R(o,n));
  int N(object o,string n)=>Convert.ToInt32(R(o,n));
  var playerType=T("Field.Player");var bodyType=T("Field.PhysicsEntity");var nextType=T("Field.PhysicsEntityNextTick");
  Check(playerType.GetMethod("HSApplyOptionalJumpRecovery",All)!=null,"Missing early optional-jump recovery helper");
  var vecType=F(bodyType,"Pos").FieldType;
  object Vec(float x,float y,float z){var v=New(vecType);W(v,"X",x);W(v,"Y",y);W(v,"Z",z);return v;}
  object Box(float x0,float y0,float z0,float x1,float y1,float z1)=>Activator.CreateInstance(T("Common.Boxf"),new object[]{x0,y0,z0,x1,y1,z1});
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  object Parse(string s,Type t)=>json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});
  var spec=(Contract)Parse(File.ReadAllText(args[2]),typeof(Contract));
  var party=Blank(T("PartyData.Party"));var mods=Blank(T("PartyData.ModsCollection"));
  var headers=(IList)New(F(mods.GetType(),"_mods").FieldType);
  headers.Add(Parse("{\"ID\":\"c9ae41e4-b58e-4979-a186-5e6bf667e4ac\"}",T("SangData.SangModHeader")));
  W(mods,"_mods",headers);W(party,"Mods",mods);S("SangServices","Party",party);
  var field=Blank(T("Field.FieldState"));S("SangServices","FieldState",field);
  var p=Blank(playerType);var body=Blank(bodyType);var next=New(nextType);
  var member=Blank(F(playerType,"_member").FieldType);var stats=New(F(T("Battle.BattlerBase"),"Stats").FieldType);
  W(member,"Stats",stats);W(stats,"HP",101);W(member,"HPCurrent",100);W(p,"_member",member);W(p,"Entity",body);
  S("Field.Player","HSOptionalJumpActivePlayer",p);W(body,"NextTick",next);W(body,"Radius",Vec(.35f,.375f,.35f));
  W(body,"Size",Box(-.35f,-.375f,-.35f,.35f,.375f,.35f));W(body,"Facing",Enum.ToObject(F(bodyType,"Facing").FieldType,2));
  void SetBody(float x,float y,float z,bool grounded)
  {
   W(body,"Pos",Vec(x,y,z));W(body,"Vel",Vec(.1f,0,0));W(body,"Box",Box(x-.35f,y-.375f,z-.35f,x+.35f,y+.375f,z+.35f));W(body,"IsGrounded",grounded);
   Call(nextType,next,"Reset",body);
  }
  foreach(var c in spec.courses)
  {
   float x=c.entry[0]+.17f,z=c.entry[2]+.73f;
   SetBody(x,133.376f,z,true);W(next,"IsSafeCoord",true);W(next,"NewPos",Vec(x+.1f,133.376f,z));
   Call(nextType,next,"Apply",body);
   var safe=R(body,"LastSafePos");Check(Math.Abs(V(safe,"X")-((int)x+.5f))<.001f&&Math.Abs(V(safe,"Z")-((int)z+.5f))<.001f,"Takeoff tile was not snapped");
   Check(Math.Abs(V(safe,"Y")-133.376f)<.001f,"Takeoff Y changed");Check(!(bool)R(next,"IsSafeCoord"),"Stock pit-safe overwrite remained enabled");
   W(member,"HPCurrent",100);SetBody(c.bounds_xz[0]+8.5f,130.1f,c.entry[2]+.5f,false);W(next,"NewPos",Vec(c.bounds_xz[0]+8.5f,129.99f,c.entry[2]+.5f));
   Call(nextType,next,"Apply",body);
   Check(N(member,"HPCurrent")==91,"Expected ceil8percent of101=9damage");Check(Equals(R(body,"Pos"),safe),"Fall did not return to last takeoff tile");
   Check(V(R(body,"Vel"),"X")==0&&V(R(body,"Vel"),"Y")==0&&V(R(body,"Vel"),"Z")==0,"Fall retained velocity");
   Call(nextType,next,"Apply",body);Check(N(member,"HPCurrent")==91,"Apply twice caused duplicate damage");
   foreach(int hp in new[]{0,1,2,7,100})
   {
    W(member,"HPCurrent",hp);SetBody(c.bounds_xz[0]+8.5f,130.1f,c.entry[2]+.5f,false);W(next,"NewPos",Vec(c.bounds_xz[0]+8.5f,129.9f,c.entry[2]+.5f));
    Call(nextType,next,"Apply",body);Check(N(member,"HPCurrent")==Math.Max(hp==0?0:1,hp-9),"Nonlethal/KOcap failure HP="+hp);
   }
   // Landing on the middle island replaces the checkpoint, never the entrance.
   float mx=c.platform_rectangles[1][0]+4.2f;
   SetBody(mx,133.376f,c.entry[2]+.1f,true);W(next,"NewPos",R(body,"Pos"));Call(nextType,next,"Apply",body);safe=R(body,"LastSafePos");
   Check(Math.Abs(V(safe,"X")-((int)mx+.5f))<.001f,"Middle island did not become checkpoint");
   W(member,"HPCurrent",100);SetBody(c.bounds_xz[0]+19.5f,130.1f,c.entry[2]+.5f,false);W(next,"NewPos",Vec(c.bounds_xz[0]+19.5f,129.9f,c.entry[2]+.5f));Call(nextType,next,"Apply",body);
   Check(Equals(R(body,"Pos"),safe),"Second gap reset to entrance instead of island");
   // Grounded over a pit cannot update a checkpoint, even with a stale grounded flag.
   SetBody(c.bounds_xz[0]+8.5f,133.376f,c.entry[2]+.5f,true);W(next,"IsSafeCoord",true);W(next,"NewPos",R(body,"Pos"));Call(nextType,next,"Apply",body);
   Check(Equals(R(body,"LastSafePos"),safe),"Pit became safe checkpoint");
  }
  void Unaffected(string label,Action setup)
  {
   S("SangServices","Party",party);S("SangServices","FieldState",field);S("Field.Player","HSOptionalJumpActivePlayer",p);W(mods,"_mods",headers);W(member,"HPCurrent",100);
   SetBody(695.5f,130.1f,168.5f,false);W(next,"NewPos",Vec(695.5f,129.9f,168.5f));setup();
   Call(nextType,next,"Apply",body);Check(N(member,"HPCurrent")==100&&!(bool)R(next,"ResetToLastSafePos"),"Guard failed: "+label);
  }
  Unaffected("mod off",()=>W(mods,"_mods",New(headers.GetType())));
  Unaffected("party null",()=>S("SangServices","Party",null));
  Unaffected("field null",()=>S("SangServices","FieldState",null));
  Unaffected("player null",()=>S("Field.Player","HSOptionalJumpActivePlayer",null));
  Unaffected("NPC",()=>W(p,"Entity",Blank(bodyType)));W(p,"Entity",body);
  Unaffected("outside bounds",()=>W(next,"NewPos",Vec(100,129.9f,100)));
  S("SangServices","Party",party);S("SangServices","FieldState",field);W(mods,"_mods",headers);S("Field.Player","HSOptionalJumpActivePlayer",p);
  string old=Environment.CurrentDirectory;
  try{Environment.CurrentDirectory=data;Call(T("Voxel.CVoxel"),null,"InitializePrimitiveBuilders");Call(T("Voxel.CVoxel"),null,"InitializeVoxelTypes");}finally{Environment.CurrentDirectory=old;}
  var types=(Array)F(T("Voxel.CVoxel"),"TYPES").GetValue(null);var black=types.GetValue(249);
  Check((string)R(black,"Name")=="Black void"&&!(bool)R(black,"Collides")&&((Array)R(black,"BoundingBoxes")).Length==0,"Black plane is not a noncolliding material");
  Check((bool)R(black,"Visible")&&(bool)R(black,"OccludesGeometry")&&(bool)R(black,"OccludesLight"),"Black plane visibility/occlusion mismatch");
  foreach(string flag in new[]{"IsLiquid","IsWater","IsBurning","IsSpikes","TriggersIndoor"})Check(!(bool)R(black,flag),"Void acquired hazard/indoor behavior: "+flag);
  foreach(string face in new[]{"Top","Side","Bot"})Check(Math.Abs(V(black,"Tex"+face+"U")-(23f/24+1f/432))<.00001&&Math.Abs(V(black,"Tex"+face+"V")-(6f/24+1f/432))<.00001,"Black atlas UV mismatch");
  // Actual input/jump/force/Reset/box-collision/Apply trajectories, using every
  // solid rectangle from the same canonical geometry. No supplied save or scene.
  var textureType=F(T("Field.PhysicsPreset"),"Texture").FieldType;
  var textures=(IDictionary)New(F(T("Gfx.Cache"),"_textures").FieldType);
  foreach(string name in new[]{"Actor/Animal_GoatB","Actor/Animal_OwlA","Actor/Animal_OwlA_Fly","Actor/Animal_QuintarA","Actor/Animal_QuintarB","Actor/Animal_QuintarC","Actor/Animal_QuintarD","Actor/Animal_QuintarE","Actor/Animal_QuintarF","Actor/Animal_QuintarG","Actor/Animal_QuintarGolden","Actor/Animal_SalmonA_Mount","Actor/Animal_SalmonC_Mount","Actor/Animal_SalmonD_Mount","Actor/Animal_SalmonF_Mount"})textures.Add(name,Blank(textureType));
  S("Gfx.Cache","_textures",textures);S("SangServices","DebugFlags",Blank(T("Dev.DebugFlags")));S("SangServices","UserData",Blank(T("PartyData.UserData")));
  W(party,"EntityVariables",New(T("PartyData.EntityVariableCollection")));Call(T("Field.CField"),null,"InitializePhysics");
  var inputType=T("Input.InputState");var update=playerType.GetMethod("UpdateInput",All);
  var movementType=F(inputType,"InputMovement").FieldType;var matrix=New(update.GetParameters()[2].ParameterType.GetElementType());
  object Movement(){var m=New(movementType);W(m,"X",1f);W(m,"Y",0f);return m;}
  var trajectoryRows=new List<object>();
  bool Attempt(Course course,int gap,int gender,int style,int hold,float distance,out bool recovered,out int frames)
  {
   var pl=Blank(playerType);var b=Blank(bodyType);var nt=New(nextType);W(pl,"Entity",b);W(pl,"_mountType",Enum.ToObject(T("Field.Enums.MountType"),-1));
   Call(playerType,pl,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,true);
   var leader=Blank(F(playerType,"_member").FieldType);var appearance=Blank(F(leader.GetType(),"Gender").FieldType);W(appearance,"ID",gender);W(leader,"Gender",appearance);
   var st=New(F(T("Battle.BattlerBase"),"Stats").FieldType);W(st,"HP",100);W(leader,"Stats",st);W(leader,"HPCurrent",100);W(pl,"_member",leader);
   W(b,"Radius",Vec(.35f,.375f,.35f));W(b,"Size",Box(-.35f,-.375f,-.35f,.35f,.375f,.35f));W(b,"NextTick",nt);W(b,"_friction",1f);
   W(b,"Region",Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3));W(b,"IsGrounded",true);
   var engine=New(T("Field.PhysicsEngine"));var input=Blank(inputType);W(input,"InputMovement",Movement());
   var solids=course.platform_rectangles.Concat(course.walking_bypass_rectangles).Select(r=>Box(r[0],96,r[1],r[2]+1,133,r[3]+1)).ToArray();
   int gapStart=course.platform_rectangles[gap][2]+1;float x=gapStart-2.5f,z=course.entry[2]+.5f,y=133.376f;
   W(b,"Pos",Vec(x,y,z));W(b,"Box",Box(x-.35f,y-.375f,z-.35f,x+.35f,y+.375f,z+.35f));W(b,"Vel",Vec(V(b,"Speed"),0,0));
   W(b,"LastSafePos",Vec((int)x+.5f,y,z));int trigger=-1;recovered=false;frames=0;
   for(int frame=0;frame<120;frame++)
   {
    x=V(R(b,"Pos"),"X");if(trigger<0&&x>=gapStart-distance)trigger=frame;
    bool held=trigger>=0&&frame-trigger<hold;var buttons=new bool[32];buttons[11]=buttons[12]=held;W(input,"Input",buttons);
    update.Invoke(pl,new[]{input,(object)0f,matrix});
    Check(ReferenceEquals(F(playerType,"HSOptionalJumpActivePlayer").GetValue(null),pl),"Native UpdateInput did not track the current player");
    Call(playerType,pl,"UpdateJump");W(b,"Force",R(pl,"_targetVel"));Call(bodyType,b,"ApplyForce");Call(nextType,nt,"Reset",b);
    foreach(var box in solids)Call(engine.GetType(),engine,"ApplyBoxCollision",b,box,null,false);
    Call(nextType,nt,"Apply",b);frames=frame+1;
    if((bool)R(nt,"ResetToLastSafePos"))
    {
     recovered=true;Check(N(leader,"HPCurrent")==92,"Failed native trajectory did not apply exactly one8percent penalty");
     Check(Equals(R(b,"Pos"),R(b,"LastSafePos")),"Failed native trajectory did not return to its takeoff tile");
     Call(nextType,nt,"Apply",b);Check(N(leader,"HPCurrent")==92,"Repeated native trajectory Apply double-damaged recovery");
     for(int retry=0;retry<3;retry++)
     {
      var stillHeld=new bool[32];stillHeld[11]=stillHeld[12]=true;W(input,"Input",stillHeld);
      update.Invoke(pl,new[]{input,(object)0f,matrix});Call(playerType,pl,"UpdateJump");W(b,"Force",R(pl,"_targetVel"));Call(bodyType,b,"ApplyForce");Call(nextType,nt,"Reset",b);
      foreach(var box in solids)Call(engine.GetType(),engine,"ApplyBoxCollision",b,box,null,false);
      Call(nextType,nt,"Apply",b);Check(N(leader,"HPCurrent")==92,"Held input immediately double-damaged a recovered fall");
     }
     return false;
    }
    float px=V(R(b,"Pos"),"X");
    if(trigger>=0&&frame>trigger+2&&(bool)R(b,"IsGrounded")&&px>=course.platform_rectangles[gap+1][0]+.35f)return true;
    if(px>course.bounds_xz[2]+2)return false;
   }
   return false;
  }
  int footCases=0,footWins=0;var allWindows=new List<object>();
  foreach(var course in spec.courses)foreach(int gap in new[]{0,1})foreach(int gender in new[]{0,1})foreach(int hold in Enumerable.Range(2,6))
  {
   var successes=new List<float>();
   foreach(int tenth in Enumerable.Range(2,15))
   {
    bool recovered;int frames;bool success=Attempt(course,gap,gender,0,hold,tenth/10f,out recovered,out frames);footCases++;if(success){footWins++;successes.Add(tenth/10f);}
   }
   Check(successes.Count>=3,"No forgiving native foot timing window: "+course.region+" gap="+gap+" gender="+gender+" hold="+hold+" successes="+string.Join(",",successes));
   allWindows.Add(new{course=course.region,gap,gender,hold,minTakeoffDistance=successes.Min(),maxTakeoffDistance=successes.Max(),successfulOffsets=successes.Count});
  }
  int mountedCases=0,mountedWins=0;
  foreach(var course in spec.courses)foreach(int gap in new[]{0,1})foreach(int gender in new[]{0,1})foreach(int style in new[]{1,8,10,11,12,13,14})
  {
   bool success=false;
   foreach(int hold in new[]{4,6,10,16})
   {
    bool recovered;int frames;mountedCases++;if(Attempt(course,gap,gender,style,hold,.8f,out recovered,out frames)){success=true;mountedWins++;break;}
   }
   Check(success,"No optional mounted crossing found: "+course.region+" gap="+gap+" gender="+gender+" style="+style);
  }
  if(args.Length>3)
  {
   var serialize=json.GetMethod("SerializeObject",new[]{typeof(object)});
   File.WriteAllText(args[3],(string)serialize.Invoke(null,new object[]{new{footCases,footWins,mountedCases,mountedWins,timingWindows=allWindows,
    scope="Actual native UpdateInput,UpdateJump,ApplyForce,NextTick.Reset,ApplyBoxCollision andNextTick.Apply over canonical platform boxes. No live scene, renderer, terrain scheduler or controller device."}}));
  }
  Console.WriteLine("PASS actual native trajectories: "+footWins+"/"+footCases+" foot cases; all3courses/both2tile gaps/both genders/held2..7frames have at least3successful takeoff offsets; "+mountedWins+" mounted crossings across7Quintars");
  Console.WriteLine("PASS actual native Reset/Apply:3courses, takeoff+middle checkpoints, early return,8percent ceiling/cap, KO/1HP, no duplicate ticks, stale pit grounding and6scopeguards");
  Console.WriteLine("PASS actual native VoxelType249: black full-cube primitive, visible, noncolliding/no boxes, no liquid/hazard/indoor behavior");
 }
}
