using System;
using System.Collections;
using System.Reflection;

namespace HollowStar {
// Native entities supply all rendering, positioning, persistent variables and inventory.
public static class LiftablePotsRuntime {
 const BindingFlags B=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 public static object ActivePot;
 public static int State,ErrorCount,LastDropKind,LastDropAmount;
 public static string LastError="";
 static Assembly Game;
 static object Player,Party,World,OriginalPos,ThrowStart,ThrowEnd;
 static float LastX,LastY,LastZ;
 static int FlightFrame,Generation;
 static string Key;
 static FieldInfo Field(Type t,string name){while(t!=null){var f=t.GetField(name,B);if(f!=null)return f;t=t.BaseType;}throw new MissingFieldException(name);}
 static object R(object o,string name){return Field(o.GetType(),name).GetValue(o);}
 static void W(object o,string name,object value){Field(o.GetType(),name).SetValue(o,value);}
 static object S(string type,string name){return Field(Game.GetType("Sang."+type,true),name).GetValue(null);}
 static object Call(object o,string name,params object[] args){foreach(var m in o.GetType().GetMethods(B)){if(m.Name!=name||m.GetParameters().Length!=args.Length)continue;bool good=true;var p=m.GetParameters();for(int i=0;i<p.Length;i++)if(args[i]!=null&&!p[i].ParameterType.IsInstanceOfType(args[i])&&!p[i].ParameterType.IsByRef){good=false;break;}if(good)return m.Invoke(o,args);}throw new MissingMethodException(o.GetType().FullName,name);}
 static float C(object v,string n){return Convert.ToSingle(R(v,n));}
 static object V(object model,float x,float y,float z){return Activator.CreateInstance(model.GetType(),new object[]{x,y,z});}
 static object Body(object npc){return R(npc,"Entity");}
 static void Position(object body,object value){Call(body,"SetPos",value);Call(body,"UpdatePosPrev");Call(body,"RefreshBox");}
 static object Vars(){return R(S("SangServices","Party"),"EntityVariables");}
 static bool Flag(string k){return(bool)Call(Vars(),"GetGlobalFlag",k);}
 static int Number(string k){return(int)Call(Vars(),"GetGlobalNumber",k);}
 static void FlagSet(string k,bool v){Call(Vars(),"SetGlobalFlag",k,v);}
 static void NumberSet(string k,int v){Call(Vars(),"SetGlobalNumber",k,v);}
 static bool PotKey(object npc){var k=R(npc,"Key")as string;return k!=null&&k.StartsWith("HS_LiftPot_",StringComparison.Ordinal);}
 static void Fault(Exception e){ErrorCount++;LastError=e.ToString();try{Reset();}catch{} }
 static bool MenuOpen(){var menu=S("SangServices","MenuState");return menu!=null&&(bool)R(menu,"IsActive");}
 public static bool TryAction(object action,object step){
  try{
   Game=action.GetType().Assembly;
   var prop=step.GetType().GetProperty("ActionType",B);if(Convert.ToInt32(prop.GetValue(step,null))!=78)return false;
   var data=R(step,"Data");if(data==null||!"HS_LiftPot".Equals(R(data,"Value")))return false;
   var npc=R(action,"_npc");if(npc==null||!PotKey(npc))return false;
   if(ActivePot!=null||Flag((string)R(npc,"Key")+"_Broken"))return true;
   Player=Field(action.GetType(),"_player").GetValue(null);if(Player==null)return true;
   var pb=Body(Player);if(MenuOpen()||(bool)R(pb,"IsPaused"))return true;
   var pos=R(pb,"Pos");var np=R(Body(npc),"Pos");var dx=C(np,"X")-C(pos,"X");var dz=C(np,"Z")-C(pos,"Z");if(dx*dx+dz*dz>9f)return true;
   ActivePot=npc;Party=S("SangServices","Party");World=R(pb,"_world");OriginalPos=np;Key=(string)R(npc,"Key");Generation=(int)R(npc,"GenerationIndex");State=1;FlightFrame=0;
   Call(npc,"CancelWander");W(Body(npc),"IsPaused",true);LastX=C(pos,"X");LastY=C(pos,"Y");LastZ=C(pos,"Z");SyncHeld();return true;
  }catch(Exception e){Fault(e);return true;}
 }
 static void SyncHeld(){var pb=Body(Player);var p=R(pb,"Pos");var body=Body(ActivePot);Position(body,V(p,C(p,"X"),C(p,"Y")+1.65f,C(p,"Z")));W(body,"IsPaused",true);}
 static bool SolidAt(int x,int y,int z){var t=Game.GetType("Sang.Common.Point3",true);var p=Activator.CreateInstance(t,new object[]{x,y,z});var v=Call(World,"GetVoxel",p);var id=Convert.ToInt32(R(v,"TypeID"));var registry=(Array)S("Voxel.CVoxel","TYPES");var mat=registry.GetValue(id);return(bool)R(mat,"Collides")||(bool)R(mat,"CollidesSubUnit")||(bool)R(mat,"IsLiquid");}
 static bool ClearLanding(float x,float y,float z){int tx=(int)Math.Floor(x),ty=(int)Math.Floor(y),tz=(int)Math.Floor(z);return SolidAt(tx,ty-1,tz)&&!SolidAt(tx,ty,tz)&&!SolidAt(tx,ty+1,tz)&&!SolidAt(tx,ty+2,tz);}
 public static bool TryThrow(object processor){
  try{
   if(ActivePot==null||State!=1)return false;
   Game=processor.GetType().Assembly;var pl=R(processor,"_player");if(!Object.ReferenceEquals(pl,Player))return false;
   if(!(bool)R(pl,"IsAttemptingAction")||MenuOpen()||(bool)R(Body(pl),"IsPaused"))return false;
   W(pl,"IsAttemptingAction",false);SyncHeld();var p=R(Body(pl),"Pos");var radius=R(Body(pl),"Radius");float feet=C(p,"Y")-C(radius,"Y")+.02f;
   int face=Convert.ToInt32(R(Body(pl),"Facing"));float dx=face==0?-1:face==3?1:0,dz=face==2?-1:face==5?1:0;if(dx==0&&dz==0)dz=1;
   float ex=C(p,"X"),ez=C(p,"Z");for(int n=1;n<=3;n++){float x=C(p,"X")+dx*n,z=C(p,"Z")+dz*n;if(!ClearLanding(x,feet,z))break;ex=x;ez=z;}
   ThrowStart=R(Body(ActivePot),"Pos");ThrowEnd=V(p,ex,C(p,"Y"),ez);State=2;FlightFrame=0;return true;
  }catch(Exception e){Fault(e);return false;}
 }
 public static void Update(object player){
  try{
   Game=player.GetType().Assembly;if(ActivePot==null){Player=player;return;}
   var pb=Body(player);var pos=R(pb,"Pos");float dx=C(pos,"X")-LastX,dy=C(pos,"Y")-LastY,dz=C(pos,"Z")-LastZ;
   if(!Object.ReferenceEquals(Player,player)||!Object.ReferenceEquals(Party,S("SangServices","Party"))||!Object.ReferenceEquals(World,R(pb,"_world"))||(int)R(ActivePot,"GenerationIndex")!=Generation||dx*dx+dy*dy+dz*dz>64f){Reset();Player=player;return;}
   if(MenuOpen()||(bool)R(pb,"IsPaused"))return;
   LastX=C(pos,"X");LastY=C(pos,"Y");LastZ=C(pos,"Z");
   if(State==1){SyncHeld();return;}
   if(State==2){FlightFrame++;float t=Math.Min(1f,FlightFrame/30f);float x=C(ThrowStart,"X")+(C(ThrowEnd,"X")-C(ThrowStart,"X"))*t;float z=C(ThrowStart,"Z")+(C(ThrowEnd,"Z")-C(ThrowStart,"Z"))*t;float y=C(ThrowStart,"Y")+(C(ThrowEnd,"Y")-C(ThrowStart,"Y"))*t+3f*t*(1f-t);Position(Body(ActivePot),V(pos,x,y,z));W(Body(ActivePot),"IsPaused",true);if(FlightFrame>=30)Break();}
  }catch(Exception e){Fault(e);}
 }
 public static bool UpdateNpc(object npc){
  try{
   Game=npc.GetType().Assembly;if(!PotKey(npc))return false;
   if(Object.ReferenceEquals(npc,ActivePot)){W(Body(npc),"IsPaused",true);return true;}
   string key=(string)R(npc,"Key");if(Player==null||!Flag(key+"_Broken")||Flag(key+"_Collected"))return false;
   int kind=Number(key+"_Drop");if(kind==0)return false;
   int age=(int)Call(npc,"GetTempNumber","HS_PotDropAge");Call(npc,"SetTempNumber","HS_PotDropAge",age+1);if(age<12||MenuOpen())return false;
   var p=R(Body(Player),"Pos");var q=R(Body(npc),"Pos");float dx=C(p,"X")-C(q,"X"),dy=C(p,"Y")-C(q,"Y"),dz=C(p,"Z")-C(q,"Z");
   if(dx*dx+dz*dz>.75f*.75f||Math.Abs(dy)>1.25f)return false;
   FlagSet(key+"_Collected",true); // persistent claim precedes awarding, preventing repeated pickup
   Award(kind,Number(key+"_Amount"));Call(npc,"RefreshCurrentOutfit");Call(npc,"RefreshCurrentPage");return false;
  }catch(Exception e){Fault(e);return false;}
 }
 static void Award(int kind,int amount){var party=S("SangServices","Party");if(kind==1){Call(R(party,"Currency"),"Collect",Math.Max(1,Math.Min(3,amount)));return;}
  if(kind==2){var members=(Array)R(party,"Members");foreach(var member in members){if(member==null)continue;int hp=(int)R(member,"HPCurrent");if(hp<=0)continue;int max=(int)R(R(member,"Stats"),"HP");if(max<=0)continue;W(member,"HPCurrent",Math.Min(max,hp+Math.Max(1,max*3/100)));}}
 }
 static void Break(){var npc=ActivePot;var dropPos=ThrowEnd;var random=(Random)S("GameSystem","Random");int roll=random.Next(100);int kind=roll<40?0:roll<75?1:2;int amount=kind==1?random.Next(1,4):kind==2?3:0;
  NumberSet(Key+"_Drop",kind);NumberSet(Key+"_Amount",amount);FlagSet(Key+"_Broken",true);LastDropKind=kind;LastDropAmount=amount;
  EmitShards(R(Body(npc),"Pos"));
  State=0;ActivePot=null;Call(npc,"RefreshCurrentOutfit");Call(npc,"RefreshCurrentPage");Call(npc,"SetTempNumber","HS_PotDropAge",0);W(Body(npc),"IsPaused",false);if(kind!=0)Position(Body(npc),dropPos);
 }
 // The sentinel lives only in transient particles; no shard state is saved.
 static void EmitShards(object position){try{object engine=R(World,"ParticleEngine");if(engine==null)return;var particleType=Game.GetType("Sang.Voxel.Particle.ParticleType",true);var vector4=position.GetType().Assembly.GetType("Microsoft.Xna.Framework.Vector4",true);for(int i=0;i<6;i++)Call(engine,"Add",Enum.ToObject(particleType,2),position,Activator.CreateInstance(vector4,new object[]{.9f,.7f,.45f,-8100f-i}));}catch{/* Cosmetic emission cannot interrupt the persistent break/drop transition. */}}
 public static object SetupShard(object particle,object position,object color){try{float encoded=C(color,"W");if(encoded> -8100f||encoded< -8105f||encoded!=(float)Math.Floor(encoded)||Convert.ToInt32(R(particle,"Type"))!=2)return particle;Game=particle.GetType().Assembly;int index=-(int)encoded-8100;
  W(particle,"Color",Activator.CreateInstance(color.GetType(),new object[]{.85f+.025f*index,.60f+.02f*index,.39f+.015f*index,1f}));W(particle,"Variation",-8100-index);W(particle,"IsAlive",true);W(particle,"Frame",0);W(particle,"InitialPosition",position);W(particle,"Position",position);W(particle,"InitialOpacity",1f);W(particle,"Opacity",1f);W(particle,"InitialSizeX",.12f+.02f*(index%3));W(particle,"InitialSizeY",.15f+.02f*((index+1)%3));W(particle,"SizeX",R(particle,"InitialSizeX"));W(particle,"SizeY",R(particle,"InitialSizeY"));var rotation=V(position,.2f*index,.13f*index,(float)(index*Math.PI/3+.18));W(particle,"InitialRotation",rotation);W(particle,"Rotation",rotation);W(particle,"DistFade",0f);return particle;
 }catch{try{W(particle,"IsAlive",false);}catch{}return particle;}}
 public static object UpdateShard(object particle){int marker;try{marker=(int)R(particle,"Variation");}catch{return null;}if(marker> -8100||marker< -8105)return null;
  try{int index=-marker-8100,frame=(int)R(particle,"Frame");if(frame>=40){W(particle,"Opacity",0f);W(particle,"IsAlive",false);return particle;}float t=frame/60f;float angle=(float)(index*Math.PI/3+.18),speed=.9f+.06f*index;var origin=R(particle,"InitialPosition");float y=Math.Max(C(origin,"Y")-.30f,C(origin,"Y")+(.95f+.045f*index)*t-4f*t*t);W(particle,"Position",V(origin,C(origin,"X")+(float)Math.Cos(angle)*speed*t,y,C(origin,"Z")+(float)Math.Sin(angle)*speed*t));var rotation=R(particle,"InitialRotation");W(particle,"Rotation",V(rotation,C(rotation,"X")+.15f*frame,C(rotation,"Y")+.09f*frame,C(rotation,"Z")+((index%2==0)?1:-1)*.17f*frame));W(particle,"Opacity",frame<=24?1f:(40-frame)/16f);return particle;
  }catch{try{W(particle,"IsAlive",false);}catch{}return particle;}}
 public static int BeginRender(object npc){try{Game=npc.GetType().Assembly;if(!PotKey(npc)||!(bool)R(npc,"IsVoxel"))return -1;return(int)R(S("Field.CField","VOXEL_MESH"),"_vertexCount");}catch(Exception e){Fault(e);return -1;}}
 public static void EndRender(object npc,int start){if(start<0)return;try{var mesh=S("Field.CField","VOXEL_MESH");var vertices=(Array)R(mesh,"_voxelVertices");int end=(int)R(mesh,"_vertexCount");if(end<=start)return;
  float minX=float.MaxValue,minY=float.MaxValue,minZ=float.MaxValue,maxX=float.MinValue,maxZ=float.MinValue;
  for(int i=start;i<end;i++){var p=R(vertices.GetValue(i),"Position");minX=Math.Min(minX,C(p,"X"));maxX=Math.Max(maxX,C(p,"X"));minY=Math.Min(minY,C(p,"Y"));minZ=Math.Min(minZ,C(p,"Z"));maxZ=Math.Max(maxZ,C(p,"Z"));}
  float cx=(minX+maxX)/2,cz=(minZ+maxZ)/2;
  for(int i=start;i<end;i++){var vertex=vertices.GetValue(i);var p=R(vertex,"Position");W(vertex,"Position",V(p,cx+(C(p,"X")-cx)*.55f,minY+(C(p,"Y")-minY)*.55f,cz+(C(p,"Z")-cz)*.55f));vertices.SetValue(vertex,i);}
 }catch(Exception e){Fault(e);}}
 public static void SyncRender(object npc){if(State==1&&Object.ReferenceEquals(npc,ActivePot)){try{SyncHeld();}catch(Exception e){Fault(e);}}}
 public static void Reset(){var npc=ActivePot;ActivePot=null;State=0;FlightFrame=0;if(npc!=null){try{var body=Body(npc);W(body,"IsPaused",false);if(OriginalPos!=null&&R(body,"_world")!=null&&R(R(body,"_world"),"_chunks")!=null)Position(body,OriginalPos);}catch{/* A despawned world needs no physical restoration; the untouched source pot respawns. */}}OriginalPos=null;ThrowStart=null;ThrowEnd=null;}
}
}
