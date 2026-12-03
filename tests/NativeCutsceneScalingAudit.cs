// CPU-only cutscene evidence. Loads FNA metadata and executes its LZX/font math.
// Never loads the game assembly, initializes audio, creates a GraphicsDevice,
// opens a window, or writes game/Profile/settings files.
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

static class NativeCutsceneScalingAudit {
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
 static int Seven(BinaryReader b){int x=0,s=0;byte c;do{c=b.ReadByte();x|=(c&127)<<s;s+=7;}while(c>127);return x;}
 static MemoryStream Decode(string path){
  using(var input=File.OpenRead(path))using(var b=new BinaryReader(input)){
   if(Encoding.ASCII.GetString(b.ReadBytes(3))!="XNB")throw new Exception("not XNB");
   b.ReadByte();b.ReadByte();int flags=b.ReadByte();int length=b.ReadInt32();
   if((flags&128)==0)return new MemoryStream(b.ReadBytes(length-10));
   int expected=b.ReadInt32();var output=new MemoryStream(expected);
   var type=typeof(Vector2).Assembly.GetType("Microsoft.Xna.Framework.Content.LzxDecoder",true);
   var decoder=Activator.CreateInstance(type,All,null,new object[]{16},null);
   var decompress=type.GetMethod("Decompress",All);
   while(input.Position<length){
    int first=b.ReadByte(),second=b.ReadByte(),frame=32768,block=(first<<8)|second;
    if(first==255){frame=(second<<8)|b.ReadByte();block=(b.ReadByte()<<8)|b.ReadByte();}
    if(block==0||frame==0)break;long end=input.Position+block;
    var result=decompress.Invoke(decoder,new object[]{input,block,output,frame});
    if(Convert.ToInt32(result)!=0)throw new Exception("LZX failed");input.Position=end;
   }
   if(output.Length!=expected)throw new Exception("decoded size mismatch");output.Position=0;return output;
  }
 }
 static List<Rectangle> Rectangles(BinaryReader b){Seven(b);int count=b.ReadInt32();var a=new List<Rectangle>();for(int i=0;i<count;i++)a.Add(new Rectangle(b.ReadInt32(),b.ReadInt32(),b.ReadInt32(),b.ReadInt32()));return a;}
 static SpriteFont Font(string path,float spacing){
  using(var stream=Decode(path))using(var b=new BinaryReader(stream)){
   int readers=Seven(b);for(int i=0;i<readers;i++){b.ReadString();b.ReadInt32();}
   if(Seven(b)!=0)throw new Exception("shared resources unsupported");
   Seven(b); // SpriteFont reader
   Seven(b); // embedded Texture2D reader
   int format=b.ReadInt32(),width=b.ReadInt32(),height=b.ReadInt32(),mips=b.ReadInt32();
   for(int i=0;i<mips;i++){int bytes=b.ReadInt32();stream.Position+=bytes;}
   var glyph=Rectangles(b);var cropping=Rectangles(b);
   Seven(b);int charCount=b.ReadInt32();var chars=new List<char>();for(int i=0;i<charCount;i++)chars.Add(b.ReadChar());
   int line=b.ReadInt32();b.ReadSingle();Seven(b);int kernCount=b.ReadInt32();var kern=new List<Vector3>();for(int i=0;i<kernCount;i++)kern.Add(new Vector3(b.ReadSingle(),b.ReadSingle(),b.ReadSingle()));
   char? fallback=b.ReadBoolean()?(char?)b.ReadChar():null;
   if(stream.Position!=stream.Length)throw new Exception("unexpected trailing font bytes");
   var ctor=typeof(SpriteFont).GetConstructors(All)[0];
   var font=(SpriteFont)ctor.Invoke(new object[]{null,glyph,cropping,chars,line,spacing,kern,fallback});
   font.DefaultCharacter='*';return font;
  }
 }
 static string Wrap(string text){var b=new StringBuilder();int line=0;foreach(var word in text.Split(' ')){if(line>0&&line+1+word.Length>66){b.Append('\n');line=0;}if(line>0){b.Append(' ');line++;}b.Append(word);line+=word.Length;}return b.ToString();}
 static void FitMatrix(string path){
  var target=Assembly.LoadFrom(Path.GetFullPath(path)).GetType("HollowStar.VictoryRuntime",true).GetMethod("FitArt",BindingFlags.Public|BindingFlags.Static);
  if(target==null)throw new Exception("Missing production FitArt");
  Console.WriteLine("source_w,source_h,physical_w,physical_h,preserve,viewport_x,viewport_y,viewport_w,viewport_h,top,bottom,x,y,w,h");
  foreach(var source in new[]{new[]{1672,941},new[]{1671,941},new[]{1664,936},new[]{1664,941},new[]{1024,1024},new[]{640,960},new[]{4096,256}})
  foreach(var physical in new[]{new[]{640,360},new[]{960,540},new[]{800,600},new[]{1024,768},new[]{1280,800},new[]{1280,1024},new[]{1366,768},new[]{1280,720},new[]{1920,1080},new[]{2560,1080},new[]{3440,1440},new[]{1080,1920},new[]{3840,2160}})
  foreach(bool preserve in new[]{false,true})foreach(var box in new[]{new[]{.10f,.69f},new[]{.015f,.715f}}){
   int vw=physical[0],vh=physical[1];if(preserve){vh=(int)(vw/(1920f/1080f)+.5f);if(vh>physical[1]){vh=physical[1];vw=(int)(vh*(1920f/1080f)+.5f);}}
   var rect=(Rectangle)target.Invoke(null,new object[]{source[0],source[1],1920,1080,vw/1920f,vh/1080f,box[0],box[1]});
   Console.WriteLine(string.Join(",",new object[]{source[0],source[1],physical[0],physical[1],preserve?1:0,physical[0]/2-vw/2,physical[1]/2-vh/2,vw,vh,box[0].ToString("R",System.Globalization.CultureInfo.InvariantCulture),box[1].ToString("R",System.Globalization.CultureInfo.InvariantCulture),rect.X,rect.Y,rect.Width,rect.Height}));
  }
 }
 static void Main(string[] args){
  if(args.Length<2||args.Length>3)throw new ArgumentException("stockGameDirectory activeRuntimeDirectory [prologueTimingJson], or fit helperDll");
  if(args[0]=="fit"){FitMatrix(args[1]);return;}
  var json=new JavaScriptSerializer();var config=json.DeserializeObject(File.ReadAllText(Path.Combine(args[1],"Content/HollowStar/Victory/scenes.json"))) as Dictionary<string,object>;
  string helperPath=Path.Combine(args[1],"HollowStar.Victory.dll");var helper=Assembly.LoadFrom(Path.GetFullPath(helperPath)).GetType("HollowStar.VictoryRuntime",true);
  var captionAt=helper.GetMethod("CaptionAt",BindingFlags.Public|BindingFlags.Static);int captionCount=0;
  var display=helper.GetMethod("DisplayText",BindingFlags.Public|BindingFlags.Static);
  if(display!=null){string actual=(string)display.Invoke(null,new object[]{"\u2018\u2019\u201c\u201d\u2026\u2013\u2014"});if(actual!="''\"\"...--")throw new Exception("DisplayText ASCII normalization mismatch");Console.WriteLine("PASS actual DisplayText normalizes seven unsupported punctuation characters");}
  foreach(string face in new[]{"PixelA","SmoothA"}){
   var font=Font(Path.Combine(args[0],"Content/Fonts",face,"FontStandardBold.xnb"),face=="PixelA"?3f:0f);
   Console.WriteLine("FONT "+face+" lineSpacing="+font.LineSpacing+" height(Mg)="+font.MeasureString("Mg").Y);
   foreach(char character in "'\"...\u2018\u2019\u201c\u201d\u2026\u2013\u2014")Console.WriteLine("GLYPH "+face+" U+"+((int)character).ToString("X4")+" supported="+font.Characters.Contains(character));
   foreach(Dictionary<string,object> scene in (object[])config["scenes"]){
    int id=Convert.ToInt32(scene["id"]);var texts=new List<string>();
    if(id==308){foreach(int start in new[]{0,480,1260,2040,2940})texts.Add((string)captionAt.Invoke(null,new object[]{id,start}));}
    else texts.Add((string)captionAt.Invoke(null,new object[]{id,360}));
    for(int panel=0;panel<texts.Count;panel++){
     string[] lines=texts[panel].Split('\n');float minScale=1.6f,maxWidth=0;
     foreach(string line in lines){foreach(char ch in line)if(!font.Characters.Contains(ch))throw new Exception("Missing caption glyph "+face+" U+"+((int)ch).ToString("X4"));float width=font.MeasureString(line).X;float scale=width<=0?1.6f:Math.Min(1.6f,1920*.84f/(int)width);minScale=Math.Min(minScale,scale);maxWidth=Math.Max(maxWidth,width*scale);}
     if(lines.Length>3||maxWidth>1615)throw new Exception("Caption exceeds authored line/safe-width budget");captionCount++;
     Console.WriteLine("CAPTION "+face+" id="+id+" panel="+panel+" lines="+lines.Length+" minScale="+minScale.ToString("F4")+" maxInternalWidth="+maxWidth.ToString("F2")+" glyphLineHeightAt360="+(font.MeasureString("Mg").Y*minScale/3f).ToString("F2")+" lastTop="+(1080*(.73+.055*(lines.Length-1))).ToString("F1"));
    }
   }
   if(args.Length==3){
    var opening=json.DeserializeObject(File.ReadAllText(args[2])) as Dictionary<string,object>;
    int cues=0;float widest=0;foreach(Dictionary<string,object> scene in (object[])opening["scenes"])foreach(Dictionary<string,object> cue in (object[])scene["cues"]){string text=(string)cue["text"];string[] lines=text.Split('\n');if(lines.Length>3)throw new Exception("Intro caption exceeds three lines");foreach(string line in lines){foreach(char ch in line)if(!font.Characters.Contains(ch))throw new Exception("Missing intro glyph "+face+" U+"+((int)ch).ToString("X4"));float width=font.MeasureString(line).X;widest=Math.Max(widest,width*Math.Min(1.6f,1920*.84f/(int)Math.Max(1,width)));}cues++;}
    Console.WriteLine("PASS INTRO "+face+" "+cues+" cues supported; maxInternalWidth="+widest.ToString("F2"));
   }
  }
  Console.WriteLine("PASS actual production CaptionAt: "+captionCount+" built-in font/caption cases, supported glyphs and <=3 lines with safe width");
 }
}
