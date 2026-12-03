// Actual native cue selection and field-only application guard, no game entrypoint.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeMeadowsMusic
{
    const BindingFlags All=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }
    static void Run(string[] args)
    {
        string exe=Path.GetFullPath(args[0]), data=Path.GetFullPath(args[2]);
        AppDomain.CurrentDomain.AssemblyResolve+=(_,r)=>Assembly.LoadFrom(Path.Combine(data,new AssemblyName(r.Name).Name+".dll"));
        var game=Assembly.LoadFrom(exe);
        Type T(string n)=>game.GetType("Sang."+n,true);
        FieldInfo F(Type t,string n)=>t.GetField(n,All)??throw new MissingFieldException(t.FullName,n);
        object R(object o,string n)=>F(o.GetType(),n).GetValue(o);
        void W(object o,string n,object v)=>F(o.GetType(),n).SetValue(o,v);
        void S(string t,string n,object v)=>F(T(t),n).SetValue(null,v);
        object New(Type t)=>Activator.CreateInstance(t,true);
        object Blank(Type t)=>FormatterServices.GetUninitializedObject(t);
        object Call(Type t,object o,string n,params object[] values)=>t.GetMethods(All).Single(m=>m.Name==n&&m.GetParameters().Length==values.Length).Invoke(o,values);
        void Check(bool b,string m){if(!b)throw new InvalidOperationException(m);}
        Check(T("Field.VoxelField").GetMethod("HSPlayFieldTrack",All)!=null,"Missing field-only cinematic audio guard");
        var json=Assembly.LoadFrom(Path.Combine(data,"Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
        var parse=json.GetMethod("DeserializeObject",new[]{typeof(string),typeof(Type)});
        string source=File.ReadAllText(args[1]);
        var mod=parse.Invoke(null,new object[]{source,T("SangData.SangMod")});
        var party=Blank(T("PartyData.Party")); var variables=New(T("PartyData.EntityVariableCollection"));W(party,"EntityVariables",variables);
        var mods=Blank(T("PartyData.ModsCollection"));var list=(IList)New(F(mods.GetType(),"_mods").FieldType);
        list.Add(parse.Invoke(null,new object[]{source,T("SangData.SangModHeader")}));W(mods,"_mods",list);W(party,"Mods",mods);
        var atlas=Blank(T("PartyData.AtlasCollection"));
        W(atlas,"Music",T("PartyData.AtlasEntryCollection").GetConstructor(All,null,new[]{typeof(int)},null).Invoke(new object[]{209}));
        W(party,"Atlas",atlas);
        var mapping=Blank(T("PartyData.RandomizerMapping"));W(mapping,"Music",Enumerable.Range(0,209).ToArray());W(party,"RandomizerMapping",mapping);
        S("SangServices","Party",party);S("SangServices","Randomizer",Blank(T("PartyData.Randomizer")));
        var state=Blank(T("Field.FieldState"));S("SangServices","FieldState",state);
        var biomes=((Array)R(mod,"Biomes")).Cast<object>().ToDictionary(b=>Convert.ToInt32(R(b,"ID")));
        Check(Enum.GetName(T("Audio.TrackCue"),32)=="Z1_SpawningMeadows","Cue32 is not the native Meadows track");
        foreach(int id in new[]{158,186})
        {
            Check(Convert.ToInt32(R(biomes[id],"MusicCue"))==32,"Wrong authored Meadows biome cue: "+id);
            W(state,"_biome",biomes[id]);W(state,"BiomeID",(byte)id);
            Check(Convert.ToInt32(Call(state.GetType(),state,"GetFieldCue"))==32,"Native selection lost Meadows cue: "+id);
            Call(state.GetType(),state,"SetMusicCueOverride",Enum.ToObject(T("Audio.TrackCue"),21),true,true);
            Check(Convert.ToInt32(Call(state.GetType(),state,"GetFieldCue"))==21,"Field guard replaced a battle/script override");
            Call(state.GetType(),state,"ClearMusicCueOverride");
        }
        Check(Convert.ToInt32(R(biomes[183],"MusicCue"))==40,"Lantern Court music changed");
        var tracks=Array.CreateInstance(F(T("Audio.CAudio"),"TRACKS").FieldType.GetElementType(),209);
        foreach(int id in new[]{21,32,40,112,200,208})
        {
            var row=Blank(tracks.GetType().GetElementType());W(row,"IsValid",true);W(row,"IsMusic",id!=112);W(row,"IsAmbience",id==112);tracks.SetValue(row,id);
        }
        S("Audio.CAudio","TRACKS",tracks);
        var calls=new List<string>();
        S("Audio.AudioManager","_musicManager",new MusicRecorder(T("Audio.IMusicManager"),"music",calls).GetTransparentProxy());
        S("Audio.AudioManager","_ambienceManager",new MusicRecorder(T("Audio.IAmbienceManager"),"ambience",calls).GetTransparentProxy());
        object Cue(int n)=>Enum.ToObject(T("Audio.TrackCue"),n);
        void Flag(string key,bool value)=>Call(variables.GetType(),variables,"SetGlobalFlag",key,value);
        object Field(string method,params object[] v)=>Call(T("Field.VoxelField"),null,method,v);
        foreach(int cinematic in new[]{200,208})
        {
            Flag("HS_CutscenePlaying",true);Flag("HS_NanWelcomePlaying",cinematic==208);
            calls.Clear();Call(T("Audio.AudioManager"),null,"PlayTrack",Cue(cinematic),null,0.0,0.0);
            Check(calls.Contains("music:Play:"+cinematic),"Custom intro/welcome playback was intercepted");calls.Clear();
            Field("HSPlayFieldTrack",Cue(32),Cue(112),0.0,0.0);
            Check(calls.Count==0,"Field request played OR stopped a cinematic stream");
            Field("HSResumeDeferredFieldMusic");Check(!(bool)R(state,"ForceSetBiomeFlag"),"Resume happened during the cinematic");
            Flag("HS_CutscenePlaying",false);Flag("HS_NanWelcomePlaying",false);
            Field("HSResumeDeferredFieldMusic");Check((bool)R(state,"ForceSetBiomeFlag")&&!(bool)R(state,"HSFieldMusicDeferred"),"Post-cinematic field refresh was not queued");
            W(state,"ForceSetBiomeFlag",false);calls.Clear();Field("HSPlayFieldTrack",Cue(32),null,0.0,0.0);
            Check(calls.Contains("music:Play:32"),"Meadows did not resume after cinematic");
        }
        W(state,"HSFieldMusicDeferred",false);W(state,"ForceSetBiomeFlag",false);
        Flag("HS_CutscenePlaying",true);Flag("HS_CutscenePlaying",false);Field("HSResumeDeferredFieldMusic");
        Check((bool)R(state,"ForceSetBiomeFlag"),"A paused field with no attempted handoff never resumes");
        W(party,"Mods",null);Flag("HS_CutscenePlaying",true);
        Check(!(bool)Field("HSShouldDeferFieldMusic"),"Vanilla audio was guarded");
        Console.WriteLine("PASS native Spawning Meadows cue32 for Gaia158/cave186; Lantern183 unchanged; overrides retained; field requests make zero audio calls during intro200/welcome208; post-scene refresh and cue32 resume; no game window/save writes");
    }
}
public sealed class MusicRecorder:System.Runtime.Remoting.Proxies.RealProxy
{
    readonly string channel;readonly List<string> calls;
    public MusicRecorder(Type type,string channel,List<string> calls):base(type){this.channel=channel;this.calls=calls;}
    public override System.Runtime.Remoting.Messaging.IMessage Invoke(System.Runtime.Remoting.Messaging.IMessage message)
    {
        var call=(System.Runtime.Remoting.Messaging.IMethodCallMessage)message;var method=(MethodInfo)call.MethodBase;
        if(method.Name=="Stop"||method.Name=="Play")calls.Add(channel+":"+method.Name+":"+(method.Name=="Play"?Convert.ToInt32(call.Args[0]).ToString():"stop"));
        object result=method.ReturnType==typeof(void)?null:method.ReturnType.IsValueType?Activator.CreateInstance(method.ReturnType):null;
        return new System.Runtime.Remoting.Messaging.ReturnMessage(result,null,0,call.LogicalCallContext,call);
    }
}
