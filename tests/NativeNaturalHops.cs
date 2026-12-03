// By RetchERezzed. Actual native calls; no game, renderer or save is opened.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeNaturalHops
{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 public class Contract {public int version;public Hop[] hops;}
 public class Hop {public string id,region;public int floor_y,plane_y,recovery_y;public int[] bounds_xz,gap_rect,entry,takeoff,landing,exit;public int[][] platform_rectangles;}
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
  Check(playerType.GetMethod("HSApplyOptionalJumpRecovery",All)!=null,"Missing localized jump recovery helper");
  var vecType=F(bodyType,"Pos").FieldType;
  object Vec(float x,float y,float z){var v=New(vecType);W(v,"X",x);W(v,"Y",y);W(v,"Z",z);return v;}
  object Box(float x0,float y0,float z0,float x1,float y1,float z1)=>Activator.CreateInstance(T("Common.Boxf"),new object[]{x0,y0,z0,x1,y1,z1});
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  object Parse(string s,Type t)=>json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});
  var spec=(Contract)Parse(File.ReadAllText(args[2]),typeof(Contract));
  Check(spec.version==1&&spec.hops.Length==4,"Expected four natural single-hop areas");
  foreach(var area in spec.hops)
  {
   Check(area.platform_rectangles.Length==2,"Natural hop must have two banks, not a formal three-platform course");
   Check(Convert.ToInt32(Call(playerType,null,"HSOptionalJumpCourseAt",area.entry[0]+.5f,area.entry[2]+.5f))>=3,"Natural hop was not registered: "+area.region);
  }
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
  foreach(var c in spec.hops)
  {
   float foot=c.floor_y+1,y=foot+.376f,gx=(c.gap_rect[0]+c.gap_rect[2]+1)/2f,gz=(c.gap_rect[1]+c.gap_rect[3]+1)/2f;
   foreach(var bank in new[]{c.takeoff,c.landing})
   {
    float x=bank[0]+.17f,z=bank[2]+.73f;
    SetBody(x,y,z,true);W(next,"IsSafeCoord",true);W(next,"NewPos",R(body,"Pos"));Call(nextType,next,"Apply",body);
    var safe=R(body,"LastSafePos");
    Check(Math.Abs(V(safe,"X")-(bank[0]+.5f))<.001f&&Math.Abs(V(safe,"Z")-(bank[2]+.5f))<.001f,"Bank checkpoint was not tile-centered: "+c.region);
    Check(Math.Abs(V(safe,"Y")-y)<.001f,"Checkpoint Y changed");Check(!(bool)R(next,"IsSafeCoord"),"Stock pit-safe overwrite remained enabled");
    foreach(int hp in new[]{100,7,2,1,0})
    {
     W(member,"HPCurrent",hp);SetBody(gx,c.recovery_y+.1f,gz,false);W(next,"NewPos",Vec(gx,c.recovery_y-.01f,gz));Call(nextType,next,"Apply",body);
     Check(N(member,"HPCurrent")==Math.Max(hp==0?0:1,hp-9),"Nonlethal ceil8percent/KO cap failed: "+c.region+" HP="+hp);
     Check(Equals(R(body,"Pos"),safe),"Miss did not return to the latest bank checkpoint");
     Check(V(R(body,"Vel"),"X")==0&&V(R(body,"Vel"),"Y")==0&&V(R(body,"Vel"),"Z")==0,"Miss retained velocity");
     Call(nextType,next,"Apply",body);Check(N(member,"HPCurrent")==Math.Max(hp==0?0:1,hp-9),"Repeated Apply caused duplicate fall damage");
    }
    SetBody(gx,y,gz,true);W(next,"IsSafeCoord",true);W(next,"NewPos",R(body,"Pos"));Call(nextType,next,"Apply",body);
    Check(Equals(R(body,"LastSafePos"),safe),"Stale pit grounding replaced a safe bank checkpoint");
   }
   void Unaffected(string label,Action setup)
   {
    S("SangServices","Party",party);S("SangServices","FieldState",field);S("Field.Player","HSOptionalJumpActivePlayer",p);W(mods,"_mods",headers);W(p,"Entity",body);W(member,"HPCurrent",100);
    SetBody(gx,c.recovery_y+.1f,gz,false);W(next,"NewPos",Vec(gx,c.recovery_y-.1f,gz));setup();Call(nextType,next,"Apply",body);
    Check(N(member,"HPCurrent")==100&&!(bool)R(next,"ResetToLastSafePos"),"Scope guard failed: "+c.region+" "+label);
   }
   Unaffected("mod off",()=>W(mods,"_mods",New(headers.GetType())));
   Unaffected("other entity",()=>W(p,"Entity",Blank(bodyType)));
   Unaffected("party null",()=>S("SangServices","Party",null));
   Unaffected("field null",()=>S("SangServices","FieldState",null));
   Unaffected("player null",()=>S("Field.Player","HSOptionalJumpActivePlayer",null));
   Unaffected("outside bounds",()=>W(next,"NewPos",Vec(10,c.recovery_y-.1f,10)));
  }
  S("SangServices","Party",party);S("SangServices","FieldState",field);W(mods,"_mods",headers);W(p,"Entity",body);S("Field.Player","HSOptionalJumpActivePlayer",p);
  var textureType=F(T("Field.PhysicsPreset"),"Texture").FieldType;var textures=(IDictionary)New(F(T("Gfx.Cache"),"_textures").FieldType);
  foreach(string name in new[]{"Actor/Animal_GoatB","Actor/Animal_OwlA","Actor/Animal_OwlA_Fly","Actor/Animal_QuintarA","Actor/Animal_QuintarB","Actor/Animal_QuintarC","Actor/Animal_QuintarD","Actor/Animal_QuintarE","Actor/Animal_QuintarF","Actor/Animal_QuintarG","Actor/Animal_QuintarGolden","Actor/Animal_SalmonA_Mount","Actor/Animal_SalmonC_Mount","Actor/Animal_SalmonD_Mount","Actor/Animal_SalmonF_Mount"})textures.Add(name,Blank(textureType));
  S("Gfx.Cache","_textures",textures);S("SangServices","DebugFlags",Blank(T("Dev.DebugFlags")));S("SangServices","UserData",Blank(T("PartyData.UserData")));
  W(party,"EntityVariables",New(T("PartyData.EntityVariableCollection")));Call(T("Field.CField"),null,"InitializePhysics");
  var inputType=T("Input.InputState");var update=playerType.GetMethod("UpdateInput",All);var movementType=F(inputType,"InputMovement").FieldType;
  var matrix=New(update.GetParameters()[2].ParameterType.GetElementType());
  bool Attempt(Hop course,int gender,int style,int hold,float distance,out bool recovered)
  {
   int dx=Math.Sign(course.landing[0]-course.takeoff[0]),dz=Math.Sign(course.landing[2]-course.takeoff[2]);
   Check(Math.Abs(dx)+Math.Abs(dz)==1,"Natural hop is not cardinal");
   float gapStart=dx>0?course.gap_rect[0]:dx<0?-(course.gap_rect[2]+1):dz>0?course.gap_rect[1]:-(course.gap_rect[3]+1);
   var pl=Blank(playerType);var b=Blank(bodyType);var nt=New(nextType);W(pl,"Entity",b);W(pl,"_mountType",Enum.ToObject(T("Field.Enums.MountType"),-1));
   Call(playerType,pl,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,true);
   var leader=Blank(F(playerType,"_member").FieldType);var appearance=Blank(F(leader.GetType(),"Gender").FieldType);W(appearance,"ID",gender);W(leader,"Gender",appearance);
   var st=New(F(T("Battle.BattlerBase"),"Stats").FieldType);W(st,"HP",100);W(leader,"Stats",st);W(leader,"HPCurrent",100);W(pl,"_member",leader);
   W(b,"Radius",Vec(.35f,.375f,.35f));W(b,"Size",Box(-.35f,-.375f,-.35f,.35f,.375f,.35f));W(b,"NextTick",nt);W(b,"_friction",1f);
   W(b,"Region",Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3));W(b,"IsGrounded",true);
   var engine=New(T("Field.PhysicsEngine"));var input=Blank(inputType);var movement=New(movementType);W(movement,"X",(float)dx);W(movement,"Y",(float)dz);W(input,"InputMovement",movement);
   var solids=course.platform_rectangles.Select(r=>Box(r[0],96,r[1],r[2]+1,course.floor_y+1,r[3]+1)).ToArray();
   float scalar=gapStart-2.5f,x=dx!=0?dx*scalar:course.takeoff[0]+.5f,z=dz!=0?dz*scalar:course.takeoff[2]+.5f,y=course.floor_y+1.376f;
   W(b,"Pos",Vec(x,y,z));W(b,"Box",Box(x-.35f,y-.375f,z-.35f,x+.35f,y+.375f,z+.35f));W(b,"Vel",Vec(dx*V(b,"Speed"),0,dz*V(b,"Speed")));
   W(b,"LastSafePos",Vec((int)x+.5f,y,(int)z+.5f));int trigger=-1;recovered=false;
   for(int frame=0;frame<120;frame++)
   {
    scalar=dx*V(R(b,"Pos"),"X")+dz*V(R(b,"Pos"),"Z");if(trigger<0&&scalar>=gapStart-distance)trigger=frame;
    bool held=trigger>=0&&frame-trigger<hold;var buttons=new bool[32];buttons[11]=buttons[12]=held;W(input,"Input",buttons);
    update.Invoke(pl,new[]{input,(object)0f,matrix});Check(ReferenceEquals(F(playerType,"HSOptionalJumpActivePlayer").GetValue(null),pl),"UpdateInput did not track current player");
    Call(playerType,pl,"UpdateJump");W(b,"Force",R(pl,"_targetVel"));Call(bodyType,b,"ApplyForce");Call(nextType,nt,"Reset",b);
    foreach(var box in solids)Call(engine.GetType(),engine,"ApplyBoxCollision",b,box,null,false);
    Call(nextType,nt,"Apply",b);
    if((bool)R(nt,"ResetToLastSafePos"))
    {
     recovered=true;Check(N(leader,"HPCurrent")==92,"Miss did not apply exactly one8percent penalty");
     Check(Equals(R(b,"Pos"),R(b,"LastSafePos")),"Miss did not return to its takeoff tile");
     Call(nextType,nt,"Apply",b);Check(N(leader,"HPCurrent")==92,"Repeated Apply double-damaged recovery");
     for(int retry=0;retry<3;retry++)
     {
      var stillHeld=new bool[32];stillHeld[11]=stillHeld[12]=true;W(input,"Input",stillHeld);
      update.Invoke(pl,new[]{input,(object)0f,matrix});Call(playerType,pl,"UpdateJump");W(b,"Force",R(pl,"_targetVel"));Call(bodyType,b,"ApplyForce");Call(nextType,nt,"Reset",b);
      foreach(var box in solids)Call(engine.GetType(),engine,"ApplyBoxCollision",b,box,null,false);
      Call(nextType,nt,"Apply",b);Check(N(leader,"HPCurrent")==92,"Held input immediately double-damaged a recovered fall");
     }
     return false;
    }
    scalar=dx*V(R(b,"Pos"),"X")+dz*V(R(b,"Pos"),"Z");
    float farEdge=dx>0?course.gap_rect[2]+1:dx<0?-course.gap_rect[0]:dz>0?course.gap_rect[3]+1:-course.gap_rect[1];
    if(trigger>=0&&frame>trigger+2&&(bool)R(b,"IsGrounded")&&scalar>=farEdge+.35f)return true;
   }
   return false;
  }
  int footCases=0,footWins=0,recoveries=0,mountedCases=0,mountedWins=0;var windows=new List<object>();
  foreach(var area in spec.hops)foreach(int gender in new[]{0,1})foreach(int hold in Enumerable.Range(2,6))
  {
   var successes=new List<float>();
   foreach(int tenth in Enumerable.Range(2,15))
   {
    bool recovered;bool win=Attempt(area,gender,0,hold,tenth/10f,out recovered);footCases++;if(win){footWins++;successes.Add(tenth/10f);}if(recovered)recoveries++;
   }
   Check(successes.Count>=3,"No forgiving native on-foot timing window: "+area.region+" gender="+gender+" hold="+hold);
   windows.Add(new{area=area.region,gender,hold,minTakeoffDistance=successes.Min(),maxTakeoffDistance=successes.Max(),successfulOffsets=successes.Count});
  }
  foreach(var area in spec.hops)foreach(int gender in new[]{0,1})foreach(int style in new[]{1,8,10,11,12,13,14})
  {
   bool success=false;
   foreach(int hold in new[]{4,6,10,16}){bool recovered;mountedCases++;if(Attempt(area,gender,style,hold,.8f,out recovered)){success=true;mountedWins++;break;}}
   Check(success,"No mounted natural-hop crossing: "+area.region+" gender="+gender+" Quintar="+style);
  }
  if(args.Length>3)File.WriteAllText(args[3],(string)json.GetMethod("SerializeObject",new[]{typeof(object)}).Invoke(null,new object[]{new{areas=spec.hops.Length,footCases,footWins,mountedCases,mountedWins,recoveries,timingWindows=windows,
   scope="Actual native UpdateInput/UpdateJump/ApplyForce/Reset/ApplyBoxCollision/Apply over canonical two-bank natural hops. No game, renderer, scene scheduler or controller device."}}));
  Console.WriteLine("PASS four natural hops: both-bank checkpoints, actual Reset/Apply miss recovery, ceil8percent HP,0/1HP, repeated ticks, stale pit grounding, current-entity and five other scope guards");
  Console.WriteLine("PASS native natural-hop trajectories: "+footWins+"/"+footCases+" on-foot attempts; "+mountedWins+" mounted crossings across all7Quintars; "+recoveries+" failed attempts recovered without held-input double damage");
 }
}
