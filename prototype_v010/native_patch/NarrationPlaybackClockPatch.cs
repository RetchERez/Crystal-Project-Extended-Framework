using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Track loading and render updates need not start together. For the native
// WaveOut backend, use bytes actually played by the device, not decoded ahead.
internal static class NarrationPlaybackClockPatch
{
    public static MethodDefinition Apply(ModuleDefinition module)
    {
        TypeDefinition T(string name) => module.GetType("Sang." + name);
        FieldDefinition F(TypeDefinition type,string name) { var f=type.Fields.Single(x=>x.Name==name);f.IsAssembly=true;return f; }
        var audio=T("Audio.AudioManager"); var music=T("Audio.NAudio.NAudioMusicManager"); var track=T("Audio.NAudio.NAudioTrack");
        var player=F(track,"_wavePlayer");
        var naudio=player.FieldType.Resolve().Module;
        var position=naudio.GetType("NAudio.Wave.IWavePosition");
        MethodReference Import(TypeDefinition type,string name)=>module.ImportReference(type.Methods.Single(m=>m.Name==name));
        var read=new MethodDefinition("HSReadCutsceneFrame",MethodAttributes.Assembly|MethodAttributes.Static,module.TypeSystem.Int32);
        read.Parameters.Add(new ParameterDefinition("cue",ParameterAttributes.None,module.TypeSystem.Int32));
        read.Parameters.Add(new ParameterDefinition("fallbackFrame",ParameterAttributes.None,module.TypeSystem.Int32));
        audio.Methods.Add(read);read.Body.InitLocals=true;
        var manager=new VariableDefinition(music); var active=new VariableDefinition(track);var device=new VariableDefinition(module.ImportReference(position));
        foreach(var v in new[]{manager,active,device})read.Body.Variables.Add(v);
        var il=read.Body.GetILProcessor(); var fallback=Instruction.Create(Ldarg_1);var waiting=Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld,F(audio,"_musicManager"));il.Emit(Isinst,music);il.Emit(Stloc,manager);
        il.Emit(Ldloc,manager);il.Emit(Brfalse,fallback);
        il.Emit(Ldloc,manager);il.Emit(Ldfld,F(music,"_isNextTrackQueued"));il.Emit(Brtrue,waiting);
        il.Emit(Ldloc,manager);il.Emit(Ldfld,F(music,"_trackActiveCue"));il.Emit(Ldarg_0);il.Emit(Bne_Un,waiting);
        il.Emit(Ldloc,manager);il.Emit(Ldfld,F(music,"_trackActive"));il.Emit(Stloc,active);
        // A null active track after playback means native audio has finished.
        il.Emit(Ldloc,active);il.Emit(Brfalse,fallback);
        il.Emit(Ldloc,active);il.Emit(Ldfld,F(track,"_isStarted"));il.Emit(Brfalse,waiting);
        il.Emit(Ldloc,active);il.Emit(Ldfld,player);il.Emit(Isinst,module.ImportReference(position));il.Emit(Stloc,device);
        il.Emit(Ldloc,device);il.Emit(Brfalse,fallback);
        il.Emit(Ldloc,device);il.Emit(Callvirt,Import(position,"GetPosition"));il.Emit(Ldc_I4,60);il.Emit(Conv_I8);il.Emit(Mul);
        il.Emit(Ldloc,device);il.Emit(Callvirt,Import(position,"get_OutputWaveFormat"));
        il.Emit(Callvirt,Import(naudio.GetType("NAudio.Wave.WaveFormat"),"get_AverageBytesPerSecond"));
        il.Emit(Conv_I8);il.Emit(Div);il.Emit(Conv_I4);il.Emit(Ret);
        il.Append(waiting);il.Emit(Ret);il.Append(fallback);il.Emit(Ret);
        return read;
    }
}
