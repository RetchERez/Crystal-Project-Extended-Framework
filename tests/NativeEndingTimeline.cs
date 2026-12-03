using System;using System.Reflection;using System.IO;
class NativeEndingTimeline {
 static void Main(string[] a){
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string p=Path.Combine(Path.GetDirectoryName(a[0]),new AssemblyName(e.Name).Name+".dll");return File.Exists(p)?Assembly.LoadFrom(p):null;};
  var t=Assembly.LoadFrom(a[0]).GetType("HollowStar.VictoryRuntime",true);
  var panel=t.GetMethod("EndingPanelAt");if(panel==null)throw new Exception("Missing ending timeline; only eight short boss scenes supported");
  int[] starts={0,480,1260,2040,2940,3660},ends={479,1259,2039,2939,3659,3899};
  for(int i=0;i<6;i++){foreach(int f in new[]{starts[i],ends[i]})if((int)panel.Invoke(null,new object[]{f})!=i)throw new Exception("Wrong ending panel at"+f);}
  if((int)panel.Invoke(null,new object[]{3900})!=-1)throw new Exception("Ending runs beyond65seconds");
  var captions=t.GetMethod("CaptionAt");for(int i=0;i<5;i++){string text=(string)captions.Invoke(null,new object[]{308,starts[i]+40});if(text.Length<60||text.Split('\n').Length>4)throw new Exception("Unreadable or missing ending caption");}
  if((string)captions.Invoke(null,new object[]{308,3690})!="")throw new Exception("Final title duplicated as subtitle");
  if((string)captions.Invoke(null,new object[]{300,360})=="")throw new Exception("Archdemon memory regressed");
  Console.WriteLine("PASS12ending panel boundaries,65second stop, all5story captions, end-title separation and prior victory negative control.");
 }
}
