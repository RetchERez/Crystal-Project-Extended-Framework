using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace HollowStar {
public static partial class VictoryRuntime {
 public sealed class EndingPanel {public int frames;public string key,title,text,art;}
 static readonly int[] EndingStarts={0,480,1260,2040,2940,3660};
 static readonly int[] EndingLengths={480,780,780,900,720,240};
 // Fit in physical display pixels, then map back to the game's logical canvas.
 // This also preserves painting proportions when the player's world uses stretch.
 public static Rectangle FitArt(int sourceWidth,int sourceHeight,int width,int height,float scaleX,float scaleY,float top,float bottom){
  if(sourceWidth<=0||sourceHeight<=0||width<=0||height<=0||top<0||bottom>1||bottom<=top)throw new ArgumentOutOfRangeException("Invalid cutscene art bounds");
  if(float.IsNaN(scaleX)||float.IsInfinity(scaleX)||scaleX<=0)scaleX=1;
  if(float.IsNaN(scaleY)||float.IsInfinity(scaleY)||scaleY<=0)scaleY=1;
  double safeHeight=height*(bottom-top),scale=Math.Min(width*(double)scaleX/sourceWidth,safeHeight*scaleY/sourceHeight);
  int w=Math.Max(1,Math.Min(width,(int)Math.Floor(sourceWidth*scale/scaleX+0.00001))),h=Math.Max(1,Math.Min((int)Math.Floor(safeHeight),(int)Math.Floor(sourceHeight*scale/scaleY+0.00001)));
  return new Rectangle((width-w)/2,(int)Math.Floor(top*height+(safeHeight-h)*.5),w,h);
 }
 public static Rectangle CutsceneArtBounds(Texture2D texture,int width,int height,float scaleX,float scaleY){return FitArt(texture.Width,texture.Height,width,height,scaleX,scaleY,.10f,.69f);}
 static bool ValidEnding(SceneDef s){return s.frames==3900&&s.panels!=null&&s.panels.Length==6&&s.panels.Select(p=>p.frames).SequenceEqual(EndingLengths)&&s.panels.All(p=>!string.IsNullOrWhiteSpace(p.text))&&s.images!=null&&s.images.Length==4&&s.images.All(p=>!string.IsNullOrWhiteSpace(p)&&Path.GetFileName(p)==p&&p.EndsWith(".png",StringComparison.OrdinalIgnoreCase));}
 public static int EndingPanelAt(int frame){if(frame<0||frame>=3900)return -1;for(int i=5;i>=0;i--)if(frame>=EndingStarts[i])return i;return -1;}
 static void EnsureEndingArt(){
  if(current.Art!=null)return;
  var device=(GraphicsDevice)S("Gfx.Graphics","GraphicsDevice");
  // CPU-only native fixtures deliberately have no device; the actual draw always has one.
  if(device==null)return;
  current.Art=new Texture2D[4];
  string folder=Path.Combine(Path.GetDirectoryName(typeof(VictoryRuntime).Assembly.Location),"Content","HollowStar","Ending");
  for(int i=0;i<4;i++)using(var stream=File.OpenRead(Path.Combine(folder,current.Scene.images[i])))current.Art[i]=Texture2D.FromStream(device,stream);
 }
 static void DrawEnding(SpriteBatch b,Texture2D pixel,int width,int height,int frame){
  Rect(b,pixel,0,0,width,height,Color.Black);int panel=EndingPanelAt(frame);if(panel<0)return;
  int local=frame-EndingStarts[panel];float fade=Math.Min(Clamp(local/30f),Clamp((EndingLengths[panel]-local)/36f));
  if(panel==5){DrawEndingTitle(width,height,fade);return;}
  EnsureEndingArt();var texture=current.Art[panel-1];
  var transform=(Matrix)S("Gfx.Graphics","GlobalSpriteTransform");
  b.Draw(texture,FitArt(texture.Width,texture.Height,width,height,transform.M11,transform.M22,.015f,.715f),Color.White*fade);
 }
 static System.Reflection.MethodInfo EndingTitleFontMethod(){return T("Gfx.Fonts").GetMethod("Draw",B,null,new[]{T("Gfx.FontType"),typeof(StringBuilder),typeof(Vector2),typeof(Color),typeof(float),T("Gfx.FontRender"),T("Gfx.Justify")},null);}
 static void DrawEndingTitle(int width,int height,float fade){
  var method=EndingTitleFontMethod();var ps=method.GetParameters();
  method.Invoke(null,new object[]{Enum.ToObject(ps[0].ParameterType,1),new StringBuilder("THE END"),new Vector2(width*.5f,height*.43f),Color.White*fade,1.8f,Enum.ToObject(ps[5].ParameterType,2),Enum.ToObject(ps[6].ParameterType,1)});
  method.Invoke(null,new object[]{Enum.ToObject(ps[0].ParameterType,1),new StringBuilder("SPECIAL THANKS"),new Vector2(width*.5f,height*.59f),Color.White*fade,1.0f,Enum.ToObject(ps[5].ParameterType,2),Enum.ToObject(ps[6].ParameterType,1)});
  method.Invoke(null,new object[]{Enum.ToObject(ps[0].ParameterType,1),new StringBuilder("Dedicated to my mom, Patricia"),new Vector2(width*.5f,height*.66f),Color.White*fade,1.2f,Enum.ToObject(ps[5].ParameterType,2),Enum.ToObject(ps[6].ParameterType,1)});
 }
}
}
