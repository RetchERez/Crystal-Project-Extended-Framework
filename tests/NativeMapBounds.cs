// By RetchERezzed. Native map regression; never runs the game entry point.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
class NativeMapBounds {
 const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static void Main(string[] args) {
  string dir=Path.GetDirectoryName(Path.GetFullPath(args[0]));
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>Assembly.LoadFrom(Path.Combine(dir,new AssemblyName(e.Name).Name+".dll"));
  var game=Assembly.LoadFrom(args[0]);
  var worldType=game.GetType("Sang.Voxel.VoxelWorld");
  var helper=worldType.GetMethod("HSFiniteMapBounds",All);
  var world=FormatterServices.GetUninitializedObject(worldType);
  var settingsType=game.GetType("Sang.Voxel.VoxelWorldSettings");
  var settings=FormatterServices.GetUninitializedObject(settingsType);
  var boundsField=settingsType.GetField("Bounds",All); var rectType=boundsField.FieldType;
  var bounds=Activator.CreateInstance(rectType);
  foreach(var name in new[]{"Right","Bottom"})rectType.GetField(name).SetValue(bounds,63);
  boundsField.SetValue(settings,bounds);
  worldType.GetField("_worldSettings",All).SetValue(world,settings);
  var cacheType=game.GetType("Sang.Voxel.ZCache");var caches=Array.CreateInstance(cacheType,1);
  var cache=FormatterServices.GetUninitializedObject(cacheType); cacheType.GetField("_worldName",All).SetValue(cache,"hollowstar");
  caches.SetValue(cache,0);cacheType.GetField("Inst",All).SetValue(null,caches);
  var invalid=Activator.CreateInstance(rectType);
  rectType.GetField("Right").SetValue(invalid,-1); rectType.GetField("Bottom").SetValue(invalid,-1);
  var finite=helper==null?invalid:helper.Invoke(world,new[]{invalid,(object)0});
  var revealerType=game.GetType("Sang.Map.VoxelMapRevealer");
  var revealer=FormatterServices.GetUninitializedObject(revealerType);
  var mapRectField=revealerType.GetField("_mapBounds",All);
  var mapRect=Activator.CreateInstance(mapRectField.FieldType);
  foreach(var axis in new[]{new[]{"Left","Right","Width"},new[]{"Top","Bottom","Height"}}) {
   int size=(int)rectType.GetField(axis[1]).GetValue(finite)-(int)rectType.GetField(axis[0]).GetValue(finite)+1;
   mapRectField.FieldType.GetField(axis[2]).SetValue(mapRect,size);
  }
  mapRectField.SetValue(revealer,mapRect);
  game.GetType("Sang.Map.CMap").GetMethod("Initialize",All).Invoke(null,null);
  var mapType=game.GetType("Sang.Map.VoxelMapData");var map=FormatterServices.GetUninitializedObject(mapType);
  mapType.GetField("LengthX").SetValue(map,1024);mapType.GetField("LengthY").SetValue(map,1024);
  mapType.GetField("Data").SetValue(map,Array.CreateInstance(game.GetType("Sang.Map.VoxelMapCoord"),1024,1024));
  var data=Activator.CreateInstance(game.GetType("Sang.PartyData.MapRevealData"),new object[]{0,0,0,1024,1024});
  var reveal=revealerType.GetMethod("Reveal",All,null,new[]{mapType,data.GetType(),typeof(int),typeof(int),typeof(int)},null);
  Exception error=null;
  var worker=new Thread(()=>{try {foreach(var xy in new[]{new[]{300,564},new[]{0,0},new[]{1023,1023}})reveal.Invoke(revealer,new[]{map,data,(object)xy[0],xy[1],117});}catch(Exception e){error=e;}});
  worker.IsBackground=true; worker.Start();
  if(!worker.Join(2000))throw new Exception("FAIL: real native map Reveal did not finish; zero-sized bounds cause an infinite wrap loop.");
  if(error!=null)throw error;
  if(helper==null)throw new Exception("FAIL: finite map bounds missing");
  foreach(var name in new[]{"Left","Top","Right","Bottom"}) {
   int actual=(int)rectType.GetField(name).GetValue(finite), expected=(name=="Right"||name=="Bottom")?1023:0;
   if(actual!=expected)throw new Exception("FAIL: map "+name+"="+actual);
  }
  cacheType.GetField("_worldName",All).SetValue(cache,"field");
  var stock=helper.Invoke(world,new[]{invalid,(object)0});
  if((int)rectType.GetField("Right").GetValue(stock)!=-1)throw new Exception("FAIL: stock world bounds changed");
  Console.WriteLine("PASS: real native Reveal completes at cave spawn and both world corners; finite bounds 0..1023; stock world unchanged.");
 }
}
