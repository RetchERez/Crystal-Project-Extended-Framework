// Read-only capability research. No game entrypoint, renderer or save calls.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeSharedQuintarGlide
{
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static int Main(string[] args){try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 static void Run(string[] args)
 {
  string exe=Path.GetFullPath(args[0]),data=Path.GetFullPath(args[1]);
  AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
  var game=Assembly.LoadFrom(exe);Type T(string n)=>game.GetType("Sang."+n,true);
  FieldInfo Find(Type t,string n){for(;t!=null;t=t.BaseType){var f=t.GetField(n,All);if(f!=null)return f;}throw new MissingFieldException(n);}
  object R(object o,string n)=>Find(o.GetType(),n).GetValue(o);
  void W(object o,string n,object v)=>Find(o.GetType(),n).SetValue(o,v);
  void S(string t,string n,object v)=>Find(T(t),n).SetValue(null,v);
  object New(Type t)=>Activator.CreateInstance(t,true);
  object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
  object Call(Type t,object o,string n,params object[] v){try{return t.GetMethods(All).Single(m=>m.Name==n&&m.GetParameters().Length==v.Length).Invoke(o,v);}catch(TargetInvocationException e){throw new InvalidOperationException(t.FullName+"."+n+": "+e.InnerException,e);}}
  float V(object o,string n)=>Convert.ToSingle(R(o,n));
  int checks=0; void Check(bool b,string m){checks++;if(!b)throw new InvalidOperationException(m);}
  var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
  object Parse(string s,Type t)=>json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)}).Invoke(null,new object[]{s,t});
  string Json(object value)=>(string)json.GetMethod("SerializeObject",new[]{typeof(object)}).Invoke(null,new[]{value});
  var playerType=T("Field.Player");var bodyType=T("Field.PhysicsEntity");var tickType=T("Field.PhysicsEntityNextTick");
  var vector=Find(bodyType,"Pos").FieldType;
  object Vec(float x,float y,float z){var v=New(vector);W(v,"X",x);W(v,"Y",y);W(v,"Z",z);return v;}
  object Box(float x0,float y0,float z0,float x1,float y1,float z1)=>Activator.CreateInstance(T("Common.Boxf"),new object[]{x0,y0,z0,x1,y1,z1});
  var party=Blank(T("PartyData.Party"));var mods=Blank(T("PartyData.ModsCollection"));var headers=(IList)New(Find(mods.GetType(),"_mods").FieldType);
  headers.Add(Parse("{\"ID\":\"c9ae41e4-b58e-4979-a186-5e6bf667e4ac\"}",T("SangData.SangModHeader")));
  W(mods,"_mods",headers);W(party,"Mods",mods);W(party,"EntityVariables",New(T("PartyData.EntityVariableCollection")));S("SangServices","Party",party);
  S("SangServices","FieldState",Blank(T("Field.FieldState")));S("SangServices","DebugFlags",Blank(T("Dev.DebugFlags")));S("SangServices","UserData",Blank(T("PartyData.UserData")));
  var textureType=Find(T("Field.PhysicsPreset"),"Texture").FieldType;var textures=(IDictionary)New(Find(T("Gfx.Cache"),"_textures").FieldType);
  foreach(string n in new[]{"Actor/Animal_GoatB","Actor/Animal_OwlA","Actor/Animal_OwlA_Fly","Actor/Animal_QuintarA","Actor/Animal_QuintarB","Actor/Animal_QuintarC","Actor/Animal_QuintarD","Actor/Animal_QuintarE","Actor/Animal_QuintarF","Actor/Animal_QuintarG","Actor/Animal_QuintarGolden","Actor/Animal_SalmonA_Mount","Actor/Animal_SalmonC_Mount","Actor/Animal_SalmonD_Mount","Actor/Animal_SalmonF_Mount"})textures.Add(n,Blank(textureType));
  S("Gfx.Cache","_textures",textures);Call(T("Field.CField"),null,"InitializePhysics");
  string cwd=Environment.CurrentDirectory;try{Environment.CurrentDirectory=data;Call(T("Voxel.CVoxel"),null,"InitializePrimitiveBuilders");Call(T("Voxel.CVoxel"),null,"InitializeVoxelTypes");}finally{Environment.CurrentDirectory=cwd;}
  var update=playerType.GetMethod("UpdateInput",All);var matrix=New(update.GetParameters()[2].ParameterType.GetElementType());var inputType=T("Input.InputState");
  object Player(int style,int gender,out object body,out object tick)
  {
   var p=Blank(playerType);body=Blank(bodyType);tick=New(tickType);W(p,"Entity",body);W(p,"_mountType",Enum.ToObject(T("Field.Enums.MountType"),-1));
   Call(playerType,p,"SetMountType",Enum.ToObject(T("Field.Enums.MountType"),style),true,true);
   var leader=Blank(Find(playerType,"_member").FieldType);var appearance=Blank(Find(leader.GetType(),"Gender").FieldType);W(appearance,"ID",gender);W(leader,"Gender",appearance);W(p,"_member",leader);
   W(body,"Radius",Vec(.35f,.375f,.35f));W(body,"Size",Box(-.35f,-.375f,-.35f,.35f,.375f,.35f));W(body,"NextTick",tick);W(body,"_friction",1f);W(body,"Region",Array.CreateInstance(T("Voxel.VoxelInstance"),3,3,3));
   return p;
  }
  object Input(float movement){var i=Blank(inputType);var m=New(Find(inputType,"InputMovement").FieldType);W(m,"X",movement);W(m,"Y",0f);W(i,"InputMovement",m);return i;}
  void Step(object p,object b,object nt,object input,bool pressed,bool held,object[] boxes)
  {
   var buttons=new bool[32];buttons[11]=pressed;buttons[12]=held;W(input,"Input",buttons);
   update.Invoke(p,new[]{input,(object)0f,matrix});Call(playerType,p,"UpdateJump");W(b,"Force",R(p,"_targetVel"));Call(bodyType,b,"ApplyForce");Call(tickType,nt,"Reset",b);
   var engine=New(T("Field.PhysicsEngine"));foreach(var box in boxes)Call(engine.GetType(),engine,"ApplyBoxCollision",b,box,null,false);
   Call(tickType,nt,"Apply",b);
  }
  string[] flags={"THS_SEAL_THORNWAKE","THS_SEAL_GLASSWIND","THS_SEAL_DUSKWATER","THS_SEAL_EMBERFALL","THS_SEAL_ASTRAVALE","THS_SEAL_GLOAMFEN","THS_SEAL_SUNCHASM","THS_SEAL_BELLSUNDER"};
  void Seals(int mask){var v=New(T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",v);for(int i=0;i<8;i++)Call(v.GetType(),v,"SetGlobalFlag",flags[i],(mask&(1<<i))!=0);}
  object Falling(int style,int gender,out object body,out object nt){var p=Player(style,gender,out body,out nt);W(body,"Pos",Vec(400.5f,150.376f,400.5f));W(body,"Box",Box(400.15f,150.001f,400.15f,400.85f,150.751f,400.85f));W(body,"Vel",Vec(0,-.2f,0));W(body,"IsGrounded",false);return p;}
  var ordinaryFields=new[]{"Speed","Speed_Air","Speed_Glide","Speed_Liquid","Gravity_Air","Gravity_Liquid","JumpForce","JumpFramesMin","JumpFramesMax","SwimType"};
  var gold=((Array)Find(T("Field.CField"),"PHYS").GetValue(null)).GetValue(14);
  bool Attempt(int style,int gender,int gap,int drop,int length,int width,int hold,float distance,bool releaseOnFarBank,bool disableGlide,float movement=1f)
  {
   object b,nt;var p=Player(style,gender,out b,out nt);if(disableGlide)W(b,"GlideForce",-1f);
   float x=44.5f,y=133.376f,z=40.5f;W(b,"Pos",Vec(x,y,z));W(b,"Box",Box(x-.35f,y-.375f,z-.35f,x+.35f,y+.375f,z+.35f));W(b,"Vel",Vec(V(b,"Speed")*movement,0,0));W(b,"IsGrounded",true);W(b,"LastSafePos",R(b,"Pos"));
   var boxes=new[]{Box(25,96,40-width/2,50,133,41+width/2),Box(50+gap,96,40-width/2,50+gap+length,133-drop,41+width/2)};
   var input=Input(movement);int trigger=-1,glideFrames=0,airFrames=0;float peakFoot=133,maxX=x;bool win=false;
   for(int frame=0;frame<360;frame++)
   {
    x=V(R(b,"Pos"),"X");if(trigger<0&&x>=50-distance)trigger=frame;
    bool held=trigger>=0&&frame-trigger<hold&&(!releaseOnFarBank||x<50+gap+.5f);
    Step(p,b,nt,input,frame==trigger,held,boxes);
    x=V(R(b,"Pos"),"X");float foot=V(R(b,"Pos"),"Y")-.375f;peakFoot=Math.Max(peakFoot,foot);maxX=Math.Max(maxX,x);
    bool grounded=(bool)R(b,"IsGrounded");if(!grounded){airFrames++;if(!(bool)R(b,"_isJumping")&&V(R(b,"Vel"),"Y")<0&&held&&V(b,"GlideForce")>-1)glideFrames++;}
    if(trigger>=0&&frame>trigger+2&&grounded&&x>=50+gap+.35f){win=true;break;}
    if(foot<123-drop||x>50+gap+length+3)break;
   }
   return win;
  }
  int trajectories=0;
  foreach(int mask in Enumerable.Range(0,256))foreach(int style in new[]{1,8,10,11,12,13,14})foreach(int gender in new[]{0,1}){
   Seals(mask);object b,nt;var p=Falling(style,gender,out b,out nt);var input=Input(1);
   foreach(string f in ordinaryFields)Check(Equals(R(b,f),R(gold,f)),"Running/jump/swim changed: "+f);
   for(int frame=0;frame<60;frame++)Step(p,b,nt,input,frame==0,true,new object[0]);
   float want=mask==0?-.4f:-.045f;Check(Math.Abs(V(R(b,"Vel"),"Y")-want)<.0001f,"Actual airborne glide gate wrong mask="+mask+" style="+style+" gender="+gender+" vy="+V(R(b,"Vel"),"Y"));
   Check(!(bool)R(b,"_isJumping"),"Airborne probe incorrectly jumped");trajectories++;
  }
  int crossings=0;
  foreach(int mask in new[]{0,1})foreach(int style in new[]{1,8,10,11,12,13,14})foreach(int gender in new[]{0,1})foreach(float distance in new[]{.2f,.5f,.8f,1.1f,1.4f}){
   Seals(mask);Check(Attempt(style,gender,10,-1,9,7,300,distance,true,false)==(mask!=0),"Actual ten-tile upper-ledge glide gate failed mask="+mask+" style="+style);crossings++;
  }
  foreach(float distance in new[]{.2f,.5f,.8f,1.1f,1.4f})Check(!Attempt(0,0,10,-1,9,7,300,distance,true,false),"Foot can reach glide ledge");
  int generousCrossings=0;
  foreach(int mask in new[]{0,1})foreach(int style in new[]{1,8,10,11,12,13,14})foreach(int gender in new[]{0,1})foreach(float movement in new[]{.6f,.8f,1f})foreach(float distance in new[]{.2f,.6f,1f,1.4f,1.8f,2.2f,2.6f,3f,3.4f}){
   Seals(mask);Check(Attempt(style,gender,14,4,13,7,300,distance,true,false,movement)==(mask!=0),"Generous actual glide crossing failed mask="+mask+" style="+style+" movement="+movement+" takeoff="+distance);generousCrossings++;
  }
  foreach(float movement in new[]{.6f,.8f,1f})foreach(float distance in new[]{.2f,.6f,1f,1.4f,1.8f,2.2f,2.6f,3f,3.4f})Check(!Attempt(0,0,14,4,13,7,300,distance,true,false,movement),"Foot can reach generous glide branch");
  var swimResults=new List<float[]>();
  foreach(int mask in new[]{0,1})foreach(int style in new[]{1,8,10,11,12,13,14}){
   Seals(mask);object b,nt;var p=Player(style,0,out b,out nt);var region=(Array)R(b,"Region");var liquid=New(T("Voxel.VoxelInstance"));W(liquid,"TypeID",(byte)246);
   for(int x=0;x<3;x++)for(int y=0;y<3;y++)for(int z=0;z<3;z++)region.SetValue(liquid,x,y,z);
   W(b,"IsWet",true);W(b,"IsSubmerged",true);W(b,"Pos",Vec(400.5f,132.5f,400.5f));Call(bodyType,b,"ApplyVoxelInteractions");Check(!(bool)R(b,"IsDrowning"),"Glide lock disabled swimming");
   var input=Input(1);for(int f=0;f<60;f++){W(input,"Input",new bool[32]);update.Invoke(p,new[]{input,(object)0f,matrix});Call(playerType,p,"UpdateJump");W(b,"Force",R(p,"_targetVel"));Call(bodyType,b,"ApplyForce");var pos=R(b,"Pos");W(b,"Pos",Vec(V(pos,"X")+V(R(b,"Vel"),"X"),V(pos,"Y")+V(R(b,"Vel"),"Y"),V(pos,"Z")));}
   var result=new[]{V(R(b,"Pos"),"X"),V(R(b,"Pos"),"Y"),V(R(b,"Vel"),"X"),V(R(b,"Vel"),"Y")};if(mask==0)swimResults.Add(result);else Check(result.SequenceEqual(swimResults[Array.IndexOf(new[]{1,8,10,11,12,13,14},style)]),"Glide unlock changed native swimming");
  }
  Seals(0);var spoof=R(party,"EntityVariables");Call(spoof.GetType(),spoof,"SetGlobalNumber","THS_SEALS_RESTORED",8);Call(spoof.GetType(),spoof,"SetGlobalFlag","THS_SKY_OWL_UNLOCKED",true);
  object spoofBody,spoofTick;var spoofPlayer=Falling(1,0,out spoofBody,out spoofTick);Step(spoofPlayer,spoofBody,spoofTick,Input(1),true,true,new object[0]);Check(V(R(spoofBody,"Vel"),"Y")<-.2f,"Count or unrelated unlock substitutes for an actual region victory");
  // Fresh variable collections and restored serialized collections must change
  // eligibility immediately, without dismounting or cached unlock state.
  Seals(0);object reloadBody,reloadTick;var reload=Falling(1,0,out reloadBody,out reloadTick);var reloadInput=Input(1);
  Step(reload,reloadBody,reloadTick,reloadInput,true,true,new object[0]);Check(V(R(reloadBody,"Vel"),"Y")<-.2f,"Zero-seal first falling frame glides");
  var vars=R(party,"EntityVariables");Call(vars.GetType(),vars,"SetGlobalFlag",flags[5],true);
  Step(reload,reloadBody,reloadTick,reloadInput,false,true,new object[0]);Check(Math.Abs(V(R(reloadBody,"Vel"),"Y")+.045f)<.0001f,"First live victory requires dismount");
  var restored=Parse(Json(vars),vars.GetType());W(party,"EntityVariables",restored);Step(reload,reloadBody,reloadTick,reloadInput,false,true,new object[0]);Check(Math.Abs(V(R(reloadBody,"Vel"),"Y")+.045f)<.0001f,"Restored flags lose glide");
  Seals(0);Step(reload,reloadBody,reloadTick,reloadInput,false,true,new object[0]);Check(V(R(reloadBody,"Vel"),"Y")<-.0451f,"Fresh profile retains stale glide");
  // Held/released input is real UpdateInput; releasing Ascend ends the cap.
  Seals(1);object releaseBody,releaseTick;var release=Falling(14,1,out releaseBody,out releaseTick);var releaseInput=Input(1);
  for(int f=0;f<60;f++)Step(release,releaseBody,releaseTick,releaseInput,f==0,f<30,new object[0]);Check(V(R(releaseBody,"Vel"),"Y")<-.39f,"Release Ascend failed to stop gliding");
  // The helper must neither gate other entities nor mutate shared presets.
  Seals(0);object otherBody,otherTick;var other=Falling(14,0,out otherBody,out otherTick);W(otherBody,"Force",Vec(1,1,0));Call(bodyType,otherBody,"ApplyForce");Check(Math.Abs(V(R(otherBody,"Vel"),"Y")+.045f)<.0001f,"Noncurrent entity affected");
  var modHeader=headers[0];
  foreach(int style in new[]{0,2,3,4,5,6,7,9}){
   float[] prior=null;foreach(bool enabled in new[]{false,true}){
    headers.Clear();if(enabled)headers.Add(modHeader);object b,nt;var p=Falling(style,0,out b,out nt);Step(p,b,nt,Input(1),true,true,new object[0]);
    var outcome=new[]{V(R(b,"Vel"),"X"),V(R(b,"Vel"),"Y"),V(R(b,"Vel"),"Z")};if(!enabled)prior=outcome;else Check(outcome.SequenceEqual(prior),"Other mount falling behavior changed style="+style);
   }
  }
  headers.Clear();object stockBody,stockTick;var stock=Falling(14,0,out stockBody,out stockTick);Step(stock,stockBody,stockTick,Input(1),true,true,new object[0]);Check(Math.Abs(V(R(stockBody,"Vel"),"Y")+.045f)<.0001f,"Mod-off Golden changed");
  foreach(int style in new[]{0,2,3,4,5,6,7,9}){
   object b,nt;var p=Player(style,0,out b,out nt);var native=((Array)Find(T("Field.CField"),"PHYS").GetValue(null)).GetValue(style);foreach(string f in ordinaryFields.Concat(new[]{"GlideForce"}))Check(Equals(R(b,f),R(native,f)),"Stock mount changed style="+style+" field="+f);
  }
  Check(Math.Abs(V(gold,"GlideForce")+.045f)<.0001f,"Shared Golden preset mutated");
  Console.WriteLine("PASS actual native shared glide: "+trajectories+" airborne60-frame trajectories /256 seal subsets /7 styles /2 genders; "+crossings+" ten-tile +1ledge crossings and "+generousCrossings+" generous14tile/drop4 crossings; live first victory, fresh/reloaded flags, release controls, current-entity and mod-off guards; "+checks+" assertions. No game/window/save calls.");
 }
}
