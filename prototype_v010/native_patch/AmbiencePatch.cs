using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Text.Json;
using static Mono.Cecil.Cil.OpCodes;

internal static class AmbiencePatch
{
    internal static void Apply(ModuleDefinition module, MethodDefinition isEnabled, string canonDirectory)
    {
        TypeDefinition Type(string name) => module.GetType("Sang." + name);
        FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        MethodDefinition Method(TypeDefinition type, string name, int count) =>
            type.Methods.Single(m => m.Name == name && m.Parameters.Count == count);
        using var clips = JsonDocument.Parse(File.ReadAllText(Path.Combine(canonDirectory, "AMBIENCE_LOOPS.json")));
        using var routes = JsonDocument.Parse(File.ReadAllText(Path.Combine(canonDirectory, "AUDIO_ROUTING.json")));
        var track = Type("Audio.TrackCue");
        foreach (var clip in clips.RootElement.EnumerateArray())
        {
            var id = clip.GetProperty("cue").GetInt32();
            if (track.Fields.Any(f => f.HasConstant && Convert.ToInt32(f.Constant) == id))
                throw new InvalidDataException("Ambience TrackCue slot is occupied: " + id);
            track.Fields.Add(new FieldDefinition(clip.GetProperty("enum").GetString(),
                FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault,
                track) { Constant = id });
        }
        var state = Type("Field.FieldState");
        var services = Type("SangServices");
        var party = Field(services, "Party");
        var variables = Field(party.FieldType.Resolve(), "EntityVariables");
        var getFlag = Method(variables.FieldType.Resolve(), "GetGlobalFlag", 1);
        var weather = Field(state, "_weatherCue");
        var getWeather = Method(state, "GetWeatherCue", 0);
        var hasValue = (MethodReference)getWeather.Body.Instructions.Select(i => i.Operand)
            .Single(o => o is MethodReference m && m.Name == "get_HasValue");
        var getValue = (MethodReference)getWeather.Body.Instructions.Select(i => i.Operand)
            .Single(o => o is MethodReference m && m.Name == "get_Value");
        var nullableCtor = (MethodReference)getWeather.Body.Instructions.Select(i => i.Operand)
            .Single(o => o is MethodReference m && m.Name == ".ctor");
        var resolve = new MethodDefinition("HSGetAmbienceCue", MethodAttributes.Assembly | MethodAttributes.HideBySig,
            module.TypeSystem.Int32);
        state.Methods.Add(resolve);
        var il = resolve.Body.GetILProcessor();
        var fallback = Instruction.Create(Ldc_I4_M1);
        var dispatch = Instruction.Create(Nop);
        il.Emit(Ldsfld, party); il.Emit(Brfalse, fallback);
        il.Emit(Ldsfld, party); il.Emit(Call, isEnabled); il.Emit(Brfalse, fallback);
        // Genuine rain and sandstorms retain their native intensity-driven audio.
        il.Emit(Ldarg_0); il.Emit(Ldflda, weather); il.Emit(Call, hasValue); il.Emit(Brfalse, dispatch);
        foreach (var native in new[] { 98, 99 })
        {
            il.Emit(Ldarg_0); il.Emit(Ldflda, weather); il.Emit(Call, getValue);
            il.Emit(Ldc_I4, native); il.Emit(Beq, fallback);
        }
        il.Append(dispatch);
        var biome = Field(state, "BiomeID");
        foreach (var route in routes.RootElement.EnumerateObject())
        {
            var id = int.Parse(route.Name);
            var cue = route.Value.GetProperty("ambience").GetInt32();
            var next = Instruction.Create(Nop);
            il.Emit(Ldarg_0); il.Emit(Ldfld, biome); il.Emit(Ldc_I4, id); il.Emit(Bne_Un, next);
            EmitCue(cue);
            il.Append(next);
        }
        il.Append(fallback); il.Emit(Ret);

        void EmitCue(int cue)
        {
            if (cue == 119)
            {
                var restored = Instruction.Create(Nop);
                il.Emit(Ldsfld, party); il.Emit(Ldfld, variables);
                il.Emit(Ldstr, "THS_Activity_Bellsunder_Done"); il.Emit(Callvirt, getFlag); il.Emit(Brtrue, restored);
                il.Emit(Ldc_I4, 96); il.Emit(Ret);
                il.Append(restored);
            }
            il.Emit(Ldc_I4, cue); il.Emit(Ret);
        }

        // Return authored ambience directly. Native Randomizer music arrays from older
        // campaigns can be shorter than the custom enum, so never index them with 112+.
        var selected = new VariableDefinition(module.TypeSystem.Int32);
        getWeather.Body.Variables.Add(selected); getWeather.Body.InitLocals = true;
        var start = getWeather.Body.Instructions[0];
        var writer = getWeather.Body.GetILProcessor();
        foreach (var instruction in new[] {
            Instruction.Create(Ldarg_0), Instruction.Create(Call, resolve), Instruction.Create(Stloc, selected),
            Instruction.Create(Ldloc, selected), Instruction.Create(Ldc_I4_0), Instruction.Create(Blt, start),
            Instruction.Create(Ldloc, selected), Instruction.Create(Newobj, nullableCtor), Instruction.Create(Ret),
        }) writer.InsertBefore(start, instruction);

        InstallFieldMusicGuard(module, isEnabled, state, party, variables, getFlag);
    }

    private static void InstallFieldMusicGuard(ModuleDefinition module, MethodDefinition isEnabled,
        TypeDefinition state, FieldDefinition party, FieldDefinition variables, MethodDefinition getFlag)
    {
        var services = module.GetType("Sang.SangServices");
        var fieldState = services.Fields.Single(f => f.Name == "FieldState");
        var field = module.GetType("Sang.Field.VoxelField");
        var play = module.GetType("Sang.Audio.AudioManager").Methods.Single(m => m.Name == "PlayTrack" && m.Parameters.Count == 4);
        var sites = field.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Where(i => i.Operand is MethodReference called && called.FullName == play.FullName).ToArray();
        if (sites.Length != 4) throw new InvalidDataException("Unexpected native field music application sites: " + sites.Length);
        var deferred = new FieldDefinition("HSFieldMusicDeferred", FieldAttributes.Assembly, module.TypeSystem.Boolean);
        state.Fields.Add(deferred);
        var muted = new MethodDefinition("HSShouldDeferFieldMusic", MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            module.TypeSystem.Boolean);
        field.Methods.Add(muted);
        var il = muted.Body.GetILProcessor();
        var no = Instruction.Create(Ldc_I4_0); var yes = Instruction.Create(Ldc_I4_1);
        il.Emit(Ldsfld, party); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, party); il.Emit(Call, isEnabled); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, party); il.Emit(Ldfld, variables); il.Emit(Brfalse, no);
        foreach (var key in new[] { "HS_CutscenePlaying", "HS_NanWelcomePlaying" })
        {
            il.Emit(Ldsfld, party); il.Emit(Ldfld, variables); il.Emit(Ldstr, key); il.Emit(Callvirt, getFlag); il.Emit(Brtrue, yes);
        }
        il.Append(no); il.Emit(Ret); il.Append(yes); il.Emit(Ret);

        // Guard field-origin application, not GetFieldCue or AudioManager.
        // Passing null to native PlayTrack would STOP Nan's current stream.
        // Narration and battle call sites retain their original implementation.
        var guarded = new MethodDefinition("HSPlayFieldTrack", MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            module.TypeSystem.Void);
        foreach (var parameter in play.Parameters) guarded.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
        field.Methods.Add(guarded); il = guarded.Body.GetILProcessor();
        var stock = Instruction.Create(Ldarg_0); var done = Instruction.Create(Ret);
        il.Emit(Call, muted); il.Emit(Brfalse, stock);
        il.Emit(Ldsfld, fieldState); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, fieldState); il.Emit(Ldc_I4_1); il.Emit(Stfld, deferred);
        il.Append(done); il.Append(stock);
        for (int index = 1; index < guarded.Parameters.Count; index++) il.Emit(Ldarg, guarded.Parameters[index]);
        il.Emit(Call, play); il.Emit(Ret);
        foreach (var site in sites) site.Operand = guarded;

        // A scene can finish without changing biome. Remember a suppressed
        // field handoff and ask native UpdateBiome to refresh once it is safe.
        var resume = new MethodDefinition("HSResumeDeferredFieldMusic", MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            module.TypeSystem.Void);
        field.Methods.Add(resume); il = resume.Body.GetILProcessor(); done = Instruction.Create(Ret);
        il.Emit(Ldsfld, fieldState); il.Emit(Brfalse, done);
        il.Emit(Call, muted); il.Emit(Brtrue, done);
        il.Emit(Ldsfld, fieldState); il.Emit(Ldfld, deferred); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, fieldState); il.Emit(Ldc_I4_0); il.Emit(Stfld, deferred);
        il.Emit(Ldsfld, fieldState); il.Emit(Ldc_I4_1); il.Emit(Stfld, state.Fields.Single(f => f.Name == "ForceSetBiomeFlag"));
        il.Append(done);
        var update = field.Methods.Single(m => m.Name == "UpdateBiome" && m.Parameters.Count == 0);
        update.Body.GetILProcessor().InsertBefore(update.Body.Instructions[0], Instruction.Create(Call, resume));

        // SceneNarration can pause the field for its entire duration, so there
        // may be no attempted field playback to mark as deferred. Queue the
        // same refresh when an authored cinematic flag is cleared, without
        // playing or stopping anything inside the narration's close sequence.
        var queue = new MethodDefinition("HSQueueFieldMusicAfterCinematic", MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            module.TypeSystem.Void);
        queue.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        queue.Parameters.Add(new ParameterDefinition(module.TypeSystem.Boolean));
        field.Methods.Add(queue); il = queue.Body.GetILProcessor();
        done = Instruction.Create(Ret); var relevant = Instruction.Create(Nop);
        var equals = new MethodReference("op_Equality", module.TypeSystem.Boolean, module.TypeSystem.String);
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        il.Emit(Ldarg_1); il.Emit(Brtrue, done);
        foreach (var key in new[] { "HS_CutscenePlaying", "HS_NanWelcomePlaying" })
        {
            il.Emit(Ldarg_0); il.Emit(Ldstr, key); il.Emit(Call, equals); il.Emit(Brtrue, relevant);
        }
        il.Emit(Br, done); il.Append(relevant);
        il.Emit(Ldsfld, party); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, party); il.Emit(Call, isEnabled); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, fieldState); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, fieldState); il.Emit(Ldc_I4_1); il.Emit(Stfld, deferred); il.Append(done);
        var setter = variables.FieldType.Resolve().Methods.Single(m => m.Name == "SetGlobalFlag" && m.Parameters.Count == 2);
        var first = setter.Body.Instructions[0]; var setterIl = setter.Body.GetILProcessor();
        foreach (var instruction in new[] { Instruction.Create(Ldarg_1), Instruction.Create(Ldarg_2), Instruction.Create(Call, queue) })
            setterIl.InsertBefore(first, instruction);
    }
}
