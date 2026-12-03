using System;using System.IO;using System.Reflection;
class NativeEndingFontBinding {
 static void Main(string[] a){
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string p=Path.Combine(Path.GetDirectoryName(a[0]),new AssemblyName(e.Name).Name+".dll");return File.Exists(p)?Assembly.LoadFrom(p):null;};
  var game=Assembly.LoadFrom(a[0]);var h=Assembly.LoadFrom(a[1]).GetType("HollowStar.VictoryRuntime",true);var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
  h.GetField("game",flags).SetValue(null,game);
  var select=h.GetMethod("EndingTitleFontMethod",flags);if(select==null)throw new Exception("Ending title has no exact native-font binding");
  var method=(MethodInfo)select.Invoke(null,null);var ps=method.GetParameters();
  if(ps.Length!=7||ps[1].ParameterType!=typeof(System.Text.StringBuilder)||ps[4].ParameterType!=typeof(float)||ps[5].ParameterType.Name!="FontRender"||ps[6].ParameterType.Name!="Justify")throw new Exception("Wrong native text drawing overload");
  Console.WriteLine("PASS exact scalar-scale StringBuilder ending-title font overload; vector-scale overload excluded.");
 }
}
