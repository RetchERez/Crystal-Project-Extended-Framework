using System;using System.Reflection;using System.IO;
class NativeCutsceneArtFit {
 static int V(object x,string n){return (int)x.GetType().GetField(n).GetValue(x);}
 static void Main(string[] a){
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string p=Path.Combine(Path.GetDirectoryName(a[0]),new AssemblyName(e.Name).Name+".dll");if(!File.Exists(p))p=Path.Combine(@"C:\Program Files (x86)\Steam\steamapps\common\Crystal Project",new AssemblyName(e.Name).Name+".dll");return File.Exists(p)?Assembly.LoadFrom(p):null;};
  var t=Assembly.LoadFrom(a[0]).GetType("HollowStar.VictoryRuntime",true);var fit=t.GetMethod("FitArt");if(fit==null)throw new Exception("Missing aspect-safe cutscene art fitting");int count=0;
  foreach(var src in new[]{new[]{1672,941},new[]{1671,941},new[]{1024,1024},new[]{640,960}})
  foreach(var canvas in new[]{new[]{1920,1080},new[]{1280,720},new[]{640,360}})
  foreach(var physical in new[]{new[]{640,360},new[]{800,600},new[]{1024,768},new[]{1280,720},new[]{1280,800},new[]{1920,1080},new[]{2560,1080}})
  foreach(bool preserve in new[]{false,true})foreach(var box in new[]{new[]{.10f,.69f},new[]{.015f,.715f}}){
   int w=canvas[0],h=canvas[1];float sx=physical[0]/(float)w,sy=physical[1]/(float)h;if(preserve)sx=sy=Math.Min(sx,sy);
   var r=fit.Invoke(null,new object[]{src[0],src[1],w,h,sx,sy,box[0],box[1]});int x=V(r,"X"),y=V(r,"Y"),rw=V(r,"Width"),rh=V(r,"Height");
   if(rw<1||rh<1||x<0||x+rw>w||y<box[0]*h-1||y+rh>box[1]*h+1)throw new Exception("Art cropped outside safe box");
   double ratio=rw*sx/(rh*sy),expected=src[0]/(double)src[1];if(Math.Abs(ratio/expected-1)>.012)throw new Exception("Physical aspect distortion "+ratio+" expected "+expected);
   if(Math.Abs(x+rw*.5-w*.5)>1||Math.Abs(y+rh*.5-(box[0]+box[1])*h*.5)>1)throw new Exception("Art not centered");count++;
  }
  Console.WriteLine("PASS "+count+" actual helper fit cases: small16:9,4:3,16:10,ultrawide, portrait art, stretch/preserve, safe margins and physical aspect.");
 }
}
