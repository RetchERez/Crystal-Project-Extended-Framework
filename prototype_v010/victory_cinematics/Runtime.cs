using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace HollowStar {
public static partial class VictoryRuntime {
 const BindingFlags B=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 public sealed class SceneDef {public int id,frames,music_cue,entity_id;public string region,boss,title,memory,boss_texture,victory_flag;public int[] color;public EndingPanel[] panels;public string[] images;}
 public sealed class Configuration {public SceneDef[] scenes;public int music_cue;}
 sealed class Playback {public object Window;public SceneDef Scene;public long Began;public int Frame;public bool Armed,Complete,Started;public string Caption;public Texture2D[] Art;}
 static Playback current;static Configuration config;static Assembly game;
 public static int ErrorCount,CurrentFrame,ActiveRegion=-1;public static string LastError="";
 static FieldInfo F(Type t,string n){while(t!=null){var f=t.GetField(n,B);if(f!=null)return f;t=t.BaseType;}throw new MissingFieldException(n);}
 static object R(object o,string n){return F(o.GetType(),n).GetValue(o);}
 static void W(object o,string n,object v){F(o.GetType(),n).SetValue(o,v);}
 static Type T(string n){return game.GetType("Sang."+n,true);}
 static object S(string t,string n){return F(T(t),n).GetValue(null);}
 static object Invoke(Type t,object o,string n,params object[] args){
  while(t!=null){var methods=t.GetMethods(B|BindingFlags.DeclaredOnly).Where(m=>m.Name==n&&m.GetParameters().Length==args.Length).ToArray();
   foreach(var m in methods){var ps=m.GetParameters();bool ok=true;for(int i=0;i<args.Length;i++)if(args[i]!=null&&!ps[i].ParameterType.IsInstanceOfType(args[i])&&Nullable.GetUnderlyingType(ps[i].ParameterType)!=args[i].GetType())ok=false;if(ok)return m.Invoke(o,args);}t=t.BaseType;
  }throw new MissingMethodException(n);
 }
 static object Call(object o,string n,params object[] args){return Invoke(o.GetType(),o,n,args);}
 static void Flag(string key,bool value){var v=R(S("SangServices","Party"),"EntityVariables");Call(v,"SetGlobalFlag",key,value);}
 static bool Mode(){return (bool)Invoke(T("PartyData.Party"),null,"HSUsesTitleHeroSetup");}
 public static int ResolveNarration(object w,int id){
  if(id!=0)return id;
  try{game=w.GetType().Assembly;if(!Mode())return id;var v=R(S("SangServices","Party"),"EntityVariables");if((bool)Call(v,"GetGlobalFlag","HS_EndingCinematicPlaying"))return 308;if(!(bool)Call(v,"GetGlobalFlag","HS_VictoryCinematicPlaying"))return id;int region=(int)Call(v,"GetGlobalNumber","HS_VictoryCinematicRegion");return region>=0&&region<8?300+region:id;}catch{return id;}
 }
 static Configuration Config(){
  if(config!=null)return config;
  var path=Path.Combine(Path.GetDirectoryName(typeof(VictoryRuntime).Assembly.Location),"Content","HollowStar","Victory","scenes.json");
  var c=new JavaScriptSerializer().Deserialize<Configuration>(File.ReadAllText(path));
  if(c==null||c.scenes==null||(c.scenes.Length!=8&&c.scenes.Length!=9)||c.scenes.Select(s=>s.id).Distinct().Count()!=c.scenes.Length||c.scenes.Any(s=>s.id<300||s.id>308||(s.id<308?s.frames!=720:!ValidEnding(s))||string.IsNullOrWhiteSpace(s.memory)||s.color==null||s.color.Length!=3)||Enumerable.Range(300,8).Any(id=>!c.scenes.Any(s=>s.id==id)))throw new InvalidDataException("Invalid victory scene configuration");
  config=c;return c;
 }
 public static bool IsForWindow(object w){return current!=null&&Object.ReferenceEquals(current.Window,w);}
 public static bool IsActive(object w){return IsForWindow(w)&&!current.Complete;}
 static void Fault(object w,Exception e){ErrorCount++;LastError=e.ToString();try{W(w,"_isComplete",true);W(w,"State",Enum.ToObject(F(w.GetType(),"State").FieldType,3));}catch{}try{Release();}catch{} }
 public static void Configure(object w,int id){
  if(id<300||id>308)return;
  try{
   game=w.GetType().Assembly;if(!Mode())return;
   if(current!=null)Release();
   // Establish ownership before loading: missing content must fail open, never wait forever.
   current=new Playback{Window=w,Began=Stopwatch.GetTimestamp()};current.Scene=Config().scenes.Single(s=>s.id==id);ActiveRegion=id-300;CurrentFrame=0;
   Flag("HS_CutscenePlaying",true);W(w,"HSCutsceneActive",false);W(w,"HSCutsceneFrame",0);W(w,"_isComplete",false);
   W(w,"State",Enum.ToObject(F(w.GetType(),"State").FieldType,5));W(w,"_visibility",1f);
   Call(w,"SetKeyTipIsEnabled",Enum.ToObject(T("Input.InputType"),4),false);Call(w,"SetKeyTipIsEnabled",Enum.ToObject(T("Input.InputType"),5),true);SetCaption(w,CaptionAt(id,0));
  }catch(Exception e){Fault(w,e);}
 }
 public static void Setup(object w){
  if(!IsActive(w))return;
  try{
   current.Began=Stopwatch.GetTimestamp();W(w,"State",Enum.ToObject(F(w.GetType(),"State").FieldType,5));W(w,"_visibility",1f);
   Invoke(T("Audio.AudioManager"),null,"StopTrack",0.2);
   var cue=Enum.ToObject(T("Audio.TrackCue"),current.Scene.music_cue);
   if(current.Scene.id==308)EnsureEndingArt();
   current.Began=Stopwatch.GetTimestamp();
   Invoke(T("Audio.AudioManager"),null,"PlayTrack",cue,null,0.0,0.25);current.Started=true;
  }catch(Exception e){Fault(w,e);}
 }
 public static string DisplayText(string text){return text.Replace('\u2018','\'').Replace('\u2019','\'').Replace('\u201c','"').Replace('\u201d','"').Replace("\u2026","...").Replace('\u2013','-').Replace('\u2014','-');}
 static string Wrap(string text){
  text=DisplayText(text);
  var b=new StringBuilder();int line=0;foreach(var word in text.Split(' ')){if(line>0&&line+1+word.Length>66){b.Append('\n');line=0;}if(line>0){b.Append(' ');line++;}b.Append(word);line+=word.Length;}return b.ToString();
 }
 public static string CaptionAt(int id,int frame){
  var s=Config().scenes.Single(x=>x.id==id);if(id==308){int panel=EndingPanelAt(frame);return panel<0||panel==5?"":Wrap(s.panels[panel].text);}if(frame<0||frame>=672)return "";
  if(frame<160)return s.boss+", "+s.title;
  if(frame<240)return s.region+"'s Star-Seal breaks.";
  return s.region+" remembers.\n"+Wrap(s.memory);
 }
 static void SetCaption(object w,string text){
  if(current.Caption==text)return;
  foreach(var line in (Array)R(w,"_narLines"))Call(line,"Clear");
  var indent=(bool[])R(w,"_narLinesIndent");var visible=(float[])R(w,"_narLinesVisibility");Array.Clear(indent,0,indent.Length);for(int i=0;i<visible.Length;i++)visible[i]=1f;
  Call(w,"ApplyNarrationLines",text);current.Caption=text;
 }
 static void Finish(object w){
  if(!IsActive(w))return;
  SetCaption(w,"");current.Complete=true;W(w,"_isComplete",true);W(w,"State",Enum.ToObject(F(w.GetType(),"State").FieldType,3));
  Invoke(T("Audio.AudioManager"),null,"StopTrack",0.1);
 }
 public static bool Update(object w){
  if(!IsActive(w))return false;
  try{
   current.Frame=Math.Min(current.Scene.frames,(int)((Stopwatch.GetTimestamp()-current.Began)*60.0/Stopwatch.Frequency));CurrentFrame=current.Frame;W(w,"HSCutsceneFrame",current.Frame);
   SetCaption(w,CaptionAt(current.Scene.id,current.Frame));if(current.Frame>=current.Scene.frames)Finish(w);return true;
  }catch(Exception e){Fault(w,e);return true;}
 }
 public static bool Input(object w,object input){
  if(!IsActive(w))return false;
  try{var flags=(bool[])R(input,"Input");bool held=flags.Length>5&&flags[5];if(!held)current.Armed=true;if(held&&current.Armed&&current.Frame>=21)Finish(w);return true;}catch(Exception e){Fault(w,e);return true;}
 }
 public static int SubtitleX(){return Convert.ToInt32(S("Gfx.Graphics","INTERNAL_RES_WIDTH"))/16;}
 public static int SubtitleY(){return Convert.ToInt32(S("Gfx.Graphics","INTERNAL_RES_HEIGHT"))*79/100;}
 public static float FadeAt(int frame){return Math.Max(0f,Math.Min(1f,Math.Min(frame/24f,(720-frame)/48f)));}
 static float Clamp(float n){return Math.Max(0,Math.Min(1,n));}
 static void Rect(SpriteBatch b,Texture2D p,float x,float y,float w,float h,Color c){b.Draw(p,new Rectangle((int)x,(int)y,Math.Max(1,(int)w),Math.Max(1,(int)h)),c);}
 static void Line(SpriteBatch b,Texture2D p,Vector2 a,Vector2 z,float width,Color c){Vector2 d=z-a;b.Draw(p,a,null,c,(float)Math.Atan2(d.Y,d.X),new Vector2(0,.5f),new Vector2(d.Length(),width),SpriteEffects.None,0);}
 public static void Draw(object w){
  if(!IsForWindow(w))return;
  try{
   var b=(SpriteBatch)S("Gfx.Graphics","SpriteBatch");var pixel=(Texture2D)S("Gfx.Graphics","Pixel");int width=Convert.ToInt32(S("Gfx.Graphics","INTERNAL_RES_WIDTH")),height=Convert.ToInt32(S("Gfx.Graphics","INTERNAL_RES_HEIGHT"));
   int f=current.Frame;var s=current.Scene;if(s.id==308&&f>=480){DrawEnding(b,pixel,width,height,f);return;}if(s.id==308)f=f*720/480;float opacity=FadeAt(f);var accent=new Color(s.color[0],s.color[1],s.color[2]);var center=new Vector2(width*.5f,height*.41f);
   Rect(b,pixel,0,0,width,height,Color.Black);
   for(int i=0;i<48;i++){float glow=(float)Math.Sin(Math.PI*i/48f)*(.045f+.035f*Clamp((f-180)/120f));Rect(b,pixel,0,height*.1f+i*height*.0135f,width,height*.014f,new Color(s.color[0]/255f*glow,s.color[1]/255f*glow,s.color[2]/255f*glow)*opacity);}
   // Sixteen independent segments separate and fade as the binding breaks.
   float broken=Clamp((f-145)/95f),radius=height*.135f;
   for(int i=0;i<16;i++){
    float a=(float)(i*Math.PI*2/16),z=(float)((i+.94)*Math.PI*2/16);var shift=new Vector2((float)Math.Cos(a+.15f),(float)Math.Sin(a+.15f))*broken*broken*height*.18f;
    Vector2 p1=center+new Vector2((float)Math.Cos(a),(float)Math.Sin(a))*radius+shift,p2=center+new Vector2((float)Math.Cos(z),(float)Math.Sin(z))*radius+shift;
    Line(b,pixel,p1,p2,Math.Max(2,height*.004f),accent*(opacity*(1-broken)*.8f));
    if(i%2==0)Rect(b,pixel,p1.X-height*.008f,p1.Y-height*.008f,height*.016f,height*.016f,accent*(opacity*(1-broken)));
   }
   // Sample the actual owned monster texture, preserving its aspect ratio.
   if(f<180){
    var texture=(Texture2D)Invoke(T("Gfx.Cache"),null,"Texture",s.boss_texture);float scale=Math.Min(height*.43f/texture.Height,width*.58f/texture.Width);float tw=texture.Width*scale,th=texture.Height*scale;
    for(int i=0;i<24;i++){int y1=texture.Height*i/24,y2=texture.Height*(i+1)/24;if(y2<=y1)continue;float t=Clamp((f-(38+(i*37)%82))/60f);var src=new Rectangle(0,y1,texture.Width,y2-y1);var dest=new Rectangle((int)(center.X-tw/2+(float)Math.Sin(i*2.3)*t*height*.045f),(int)(center.Y-th/2+y1*scale-t*height*.06f),Math.Max(1,(int)tw),Math.Max(1,(int)((y2-y1)*scale)+1));b.Draw(texture,dest,src,Color.White*(opacity*(1-t)));}
   }
   // An unbound four-point star settles into a small, warm memory light.
   float starAlpha=Clamp((f-125)/100f)*opacity,starR=height*(f<250?.047f:.036f);
   for(int i=0;i<8;i++){float a=(float)(i*Math.PI/4),z=(float)((i+1)*Math.PI/4);float r1=i%2==0?starR:starR*.3f,r2=i%2==0?starR*.3f:starR;Line(b,pixel,center+new Vector2((float)Math.Cos(a),(float)Math.Sin(a))*r1,center+new Vector2((float)Math.Cos(z),(float)Math.Sin(z))*r2,Math.Max(2,height*.004f),Color.Lerp(accent,Color.White,.65f)*starAlpha);}
   if(f>=150)for(int i=0;i<28;i++){float t=((f-150)/300f+i/28f)%1;float x=center.X+(float)Math.Sin(i*4.3+t*3)*height*(.06f+.10f*t),y=center.Y-height*(t*.3f-.07f);Rect(b,pixel,x,y,Math.Max(1,height*.003f),Math.Max(1,height*.003f),Color.Lerp(accent,Color.White,.4f)*(starAlpha*(1-t)*.7f));}
   float flash=Clamp(1-Math.Abs(f-169)/9f)*.16f;Rect(b,pixel,0,height*.1f,width,height*.67f,Color.White*flash*opacity);
   Rect(b,pixel,0,0,width,height*.1f,Color.Black);Rect(b,pixel,0,height*.73f,width,height*.27f,Color.Black);
  }catch(Exception e){Fault(w,e);}
 }
 static void Release(){
  if(current==null)return;
  try{Invoke(T("Audio.AudioManager"),null,"StopTrack",0.0);}catch{}
  try{Flag("HS_CutscenePlaying",false);Flag("HS_VictoryCinematicPlaying",false);Flag("HS_EndingCinematicPlaying",false);Invoke(T("Field.VoxelField"),null,"HSResumeDeferredFieldMusic");}catch{}
  if(current.Art!=null)foreach(var texture in current.Art)if(texture!=null)try{texture.Dispose();}catch{}
  current=null;ActiveRegion=-1;
 }
 public static void Close(object scene){
  if(current==null)return;
  try{var manager=R(scene,"WindowManager");var windows=(System.Collections.IDictionary)R(manager,"_windowDictionary");if(windows.Contains("WindowNarration")&&Object.ReferenceEquals(windows["WindowNarration"],current.Window)){ArmEndingCredits(current.Scene.id);Release();}}catch(Exception e){ErrorCount++;LastError=e.ToString();Release();}
 }
}
}
