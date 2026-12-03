// By RetchERezzed. Actual native atlas state and layer logic, without a game window.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeAutomaticMaps {
    const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static Assembly game;
    static Type T(string name)=>game.GetType("Sang."+name,true);
    static FieldInfo F(Type type,string name)=>type.GetField(name,All);
    static object R(object owner,string name)=>F(owner.GetType(),name).GetValue(owner);
    static void W(object owner,string name,object value)=>F(owner.GetType(),name).SetValue(owner,value);
    static void S(string type,string name,object value)=>F(T(type),name).SetValue(null,value);
    static object New(Type type)=>Activator.CreateInstance(type,true);
    static object Blank(Type type)=>FormatterServices.GetUninitializedObject(type);
    static object Call(Type type,object owner,string name,params object[] args)=>type.GetMethods(All).Single(m=>m.Name==name && m.GetParameters().Length==args.Length).Invoke(owner,args);
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Main(string[] args) {
        var exe=Path.GetFullPath(args[0]);var data=Path.GetFullPath(args[1]);
        Directory.SetCurrentDirectory(data);
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(e.Name).Name+".dll"));
        game=Assembly.LoadFrom(exe);
        var prepare=T("Map.CMap").GetMethod("HSPrepareAutomaticMaps",All);
        Check(prepare!=null,"Automatic native atlas initialization is missing; maps still require chart acquisition");
        var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
        var deserialize=json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)});
        var modJson=File.ReadAllText(Path.GetFullPath(args[2]));
        var authored=deserialize.Invoke(null,new object[]{modJson,T("SangData.SangMod")});
        var header=deserialize.Invoke(null,new object[]{modJson,T("SangData.SangModHeader")});
        var scratch=Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"maps-mod.json");File.WriteAllText(scratch,modJson);
        var manager=T("SangData.SangDataManager").GetConstructor(All,null,new[]{typeof(string)},null).Invoke(new object[]{Path.Combine(data,"Content","Database")+Path.DirectorySeparatorChar});
        S("SangServices","SangDataManager",manager);S("SangServices","StartupFlags",T("Dev.StartupFlags").GetConstructor(All,null,new[]{typeof(bool)},null).Invoke(new object[]{false}));
        S("GameSystem","Random",new Random(1701));Call(manager.GetType(),manager,"Load");
        var load=T("Utility.JsonIO").GetMethods(All).Single(m=>m.Name=="LoadJsonFile" && m.IsGenericMethodDefinition && m.GetParameters().Length==1);
        var stock=(Array)load.MakeGenericMethod(T("Voxel.BiomeType").MakeArrayType()).Invoke(null,new object[]{Path.Combine(data,"Content","Database","biome")});
        var biomes=(Array)F(T("Voxel.CBiome"),"BIOMES").GetValue(null);Array.Copy(stock,biomes,stock.Length);
        var maps=New(typeof(List<>).MakeGenericType(T("PartyData.ModIDMap")));
        Call(T("PartyData.HMods"),null,"RefreshOrigIDCache",manager,biomes);
        S("SangData.ModManager","_modPaths",new Dictionary<string,string>{{(string)R(authored,"ID"),scratch}});
        Call(manager.GetType(),manager,"ApplyMod",header,maps,false,true,false);
        Call(T("Voxel.CBiome"),null,"Sanitize");Call(T("Voxel.CBiome"),null,"RefreshHasMap");Call(T("Map.CMap"),null,"Initialize");
        var party=Blank(T("PartyData.Party"));
        foreach(var field in new[]{"Atlas","Items","EntityVariables","MapRevealData"})W(party,field,New(F(party.GetType(),field).FieldType));
        var mods=Blank(T("PartyData.ModsCollection"));var modList=New(F(mods.GetType(),"_mods").FieldType);
        Call(modList.GetType(),modList,"Add",header);W(mods,"_mods",modList);W(mods,"_idMaps",maps);W(party,"Mods",mods);S("SangServices","Party",party);
        var atlas=R(R(party,"Atlas"),"Biomes");
        var idMap=Call(T("PartyData.HMods"),null,"GetIDMap",maps,R(authored,"ID"));var biomeMap=R(idMap,"Biomes");
        Console.WriteLine("Native biome remap entries: "+Call(biomeMap.GetType(),biomeMap,"get_Count"));
        var entries=(IEnumerable)R(atlas,"_entries");Check(!entries.Cast<object>().Any(),"Fixture does not start with an empty atlas");
        prepare.Invoke(null,null);
        var state=T("Field.FieldState");var fieldState=Blank(state);S("SangServices","FieldState",fieldState);
        int count=0;var expectedLayers=new HashSet<int>();
        foreach(var row in ((IEnumerable)R(authored,"Biomes")).Cast<object>()) {
            var original=Convert.ToInt32(R(row,"ID"));var identifier=original;
            for(int i=0;i<Convert.ToInt32(Call(biomeMap.GetType(),biomeMap,"get_Count"));i++) {
                var item=Call(biomeMap.GetType(),biomeMap,"get_Item",i);
                if(Convert.ToInt32(R(item,"OriginalID"))==original)identifier=Convert.ToInt32(R(item,"NewID"));
            }
            Check(Convert.ToInt32(Call(atlas.GetType(),atlas,"GetState",identifier))==4,"Authored biome is not acquired from New Game: "+original);
            Check((bool)Call(T("Map.CMap"),null,"IsMapUnlocked",identifier),"Native map access is locked: "+original);
            W(fieldState,"BiomeID",(byte)identifier);
            Check((bool)Call(state,fieldState,"HasCurrentBiomeMap"),"Native field minimap cannot access biome "+original);
            expectedLayers.Add(Convert.ToInt32(R(row,"MapLayer")));count++;
        }
        var viewer=Blank(T("Window.Field.Atlas.WindowAtlasMapViewer"));
        W(viewer,"_availableMapLayers",New(F(viewer.GetType(),"_availableMapLayers").FieldType));
        Call(viewer.GetType(),viewer,"RefreshAvailableMapLayers");
        var actualLayers=((IEnumerable)R(viewer,"_availableMapLayers")).Cast<object>().Select(Convert.ToInt32).ToHashSet();
        Check(actualLayers.SetEquals(expectedLayers),"Native atlas layer picker differs from the authored terrain layers");
        Check((bool)Call(T("Map.CMap"),null,"HSAutomaticMinimapEnabled",false),"Campaign minimap is disabled by the prior global preference");
        Check(!((IEnumerable)R(R(party,"Items"),"_items")).Cast<object>().Any(),"Automatic atlas access inserted chart inventory items");
        var serialize=json.GetMethod("SerializeObject",new[]{typeof(object)});
        var restored=deserialize.Invoke(null,new object[]{(string)serialize.Invoke(null,new[]{R(party,"Atlas")}),R(party,"Atlas").GetType()});
        Check(Convert.ToInt32(Call(R(restored,"Biomes").GetType(),R(restored,"Biomes"),"GetState",186))==4,
            "Automatic native map acquisition does not survive the actual atlas JSON round trip");
        var cache=Blank(T("Voxel.ZCache"));W(cache,"_worldName","hollowstar");var caches=Array.CreateInstance(cache.GetType(),1);caches.SetValue(cache,0);S("Voxel.ZCache","Inst",caches);
        var reveal=R(party,"MapRevealData");int exterior=0,interior=0;
        foreach(var row in ((IEnumerable)R(authored,"Biomes")).Cast<object>()) {
            int id=(int)Call(T("Map.CMap"),null,"HSAutomaticBiomeID",biomeMap,Convert.ToInt32(R(row,"ID")));
            var map=Blank(T("Map.VoxelMapData"));W(map,"ID",id);W(map,"LengthX",8);W(map,"LengthY",8);
            var fog=Call(reveal.GetType(),reveal,"GetMapRevealData",0,map);
            if(Convert.ToInt32(R(row,"MapLayer"))<=1){Check(fog==null,"Exterior still starts fogged: "+id);exterior++;}
            else {
                Check(fog!=null,"Interior/dungeon revealed without exploration: "+id);var bits=(BitArray)R(fog,"Data");
                Check(!bits.Cast<bool>().Any(b=>b),"Dungeon contains unearned revealed cells");bits[3]=true;
                Check(Object.ReferenceEquals(fog,Call(reveal.GetType(),reveal,"GetMapRevealData",0,map))&&bits.Cast<bool>().Count(b=>b)==1,"Dungeon reveal progress was lost or inflated");interior++;
            }
        }
        Check(exterior==19&&interior==18,"Unexpected exterior/dungeon map partition: "+exterior+"/"+interior);
        W(cache,"_worldName","field");var outdoorMap=Blank(T("Map.VoxelMapData"));W(outdoorMap,"ID",158);W(outdoorMap,"LengthX",8);W(outdoorMap,"LengthY",8);
        Check(Call(reveal.GetType(),reveal,"GetMapRevealData",0,outdoorMap)!=null,"Stock field fog was changed by enabled campaign");W(cache,"_worldName","hollowstar");
        Console.WriteLine("PASS fully visible"+exterior+"surface/town maps with"+interior+"interior maps explored normally; no dungeon reveal inflation; other world unaffected");
        var flags=R(party,"EntityVariables");Call(flags.GetType(),flags,"SetGlobalFlag","HS_CutscenePlaying",true);
        Check(!(bool)Call(T("Map.CMap"),null,"HSCanRenderAutomaticMap"),"Minimap can overlay campaign narration");
        Call(flags.GetType(),flags,"SetGlobalFlag","HS_CutscenePlaying",false);
        Check((bool)Call(T("Map.CMap"),null,"HSCanRenderAutomaticMap"),"Minimap did not return after narration");
        var scenes=Blank(T("Scene.SceneManager"));var sceneList=New(F(scenes.GetType(),"_sceneList").FieldType);
        var battle=Blank(T("Scene.SceneBattle"));var sceneState=F(T("Scene.SceneBase"),"State");sceneState.SetValue(battle,Enum.ToObject(sceneState.FieldType,4));
        Call(sceneList.GetType(),sceneList,"Add",battle);W(scenes,"_sceneList",sceneList);S("SangServices","SceneManager",scenes);
        Check(!(bool)Call(T("Map.CMap"),null,"HSCanRenderAutomaticMap"),"Minimap can overlay an active native battle");
        sceneState.SetValue(battle,Enum.ToObject(sceneState.FieldType,0));
        Check((bool)Call(T("Map.CMap"),null,"HSCanRenderAutomaticMap"),"Minimap did not return after the battle scene became inactive");
        W(mods,"_mods",New(modList.GetType()));W(party,"Atlas",New(F(party.GetType(),"Atlas").FieldType));
        Check(Call(reveal.GetType(),reveal,"GetMapRevealData",0,outdoorMap)!=null,"Mod-off map fog changed");
        Check(!(bool)Call(T("Map.CMap"),null,"HSAutomaticMinimapEnabled",false) && (bool)Call(T("Map.CMap"),null,"HSAutomaticMinimapEnabled",true),"Stock minimap preference changed");
        prepare.Invoke(null,null);atlas=R(R(party,"Atlas"),"Biomes");
        Check(!((IEnumerable)R(atlas,"_entries")).Cast<object>().Any(),"Stock atlas was auto-acquired");
        Check(!(bool)Call(T("Map.CMap"),null,"IsMapUnlocked",186),"Stock chart access bypasses native acquisition");
        Call(atlas.GetType(),atlas,"Acquire",186);
        Check((bool)Call(T("Map.CMap"),null,"IsMapUnlocked",186),"Stock atlas acquisition no longer unlocks a map");
        var remapped=New(T("PartyData.ModIDMapList"));Call(remapped.GetType(),remapped,"Add",150,201);
        Check((int)Call(T("Map.CMap"),null,"HSAutomaticBiomeID",remapped,150)==201 &&
            (int)Call(T("Map.CMap"),null,"HSAutomaticBiomeID",remapped,1)==1,"Automatic atlas ignores native biome remapping or identity fallback");
        foreach(var name in new[]{"HSPrepareAutomaticMaps","HSAutomaticMinimapEnabled","HSCanRenderAutomaticMap"})System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(T("Map.CMap").GetMethod(name,All).MethodHandle);
        System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(T("Field.VoxelField").GetMethod("RenderMap",All).MethodHandle);
        Console.WriteLine("PASS native automatic atlas for all "+count+" authored biomes; correct indoor/dungeon layers, default minimap, no inventory charts, narration suppression and stock fallback");
    }
}
