using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Text.Json;
using static Mono.Cecil.Cil.OpCodes;

// Offline illustrated narration. Native scene transitions and field action waiting are retained.
internal static class ProloguePatch
{
    public static void Apply(ModuleDefinition module, string canonDirectory)
    {
        using var timing = JsonDocument.Parse(File.ReadAllText(Path.Combine(canonDirectory, "PROLOGUE_TIMING.json")));
        var scenes = timing.RootElement.GetProperty("scenes").EnumerateArray().Select(x => x.Clone()).ToArray();
        var welcomeIndex = scenes.Length - 1;
        var lastIntroIndex = welcomeIndex - 1;
        var landing = timing.RootElement.GetProperty("landing");
        var landingIndex = landing.GetProperty("scene_index").GetInt32();
        var landingCrashFrame = landing.GetProperty("crash_frame").GetInt32();
        var landingWakeFrame = landing.GetProperty("wake_frame").GetInt32();
        var landingFadeFrames = landing.GetProperty("fade_frames").GetInt32();
        var narratedWake = landing.TryGetProperty("narrated_wake", out var narrated) && narrated.GetBoolean();
        var handoffFrame = narratedWake ? scenes[landingIndex].GetProperty("frames").GetInt32() : landingWakeFrame;
        if (landingIndex != lastIntroIndex || landingFadeFrames != 60 || landingCrashFrame != 120 || landingWakeFrame != 180 ||
            (!narratedWake && scenes[landingIndex].GetProperty("cues").GetArrayLength() != 0) ||
            handoffFrame < scenes[landingIndex].GetProperty("voice_end_frame").GetInt32())
            throw new InvalidDataException("Landing must fade, hold, impact, then reveal the cavern; narrated waking must finish before field control.");

        var totalFrames = scenes.Sum(x => x.GetProperty("frames").GetInt32());
        var maximumSeconds = timing.RootElement.TryGetProperty("duration_policy", out var policy) ? policy.GetProperty("max_total_seconds").GetInt32() : 90;
        if (maximumSeconds < 1 || maximumSeconds > 210 || scenes.Length < 2 || scenes.Any(x => x.GetProperty("frames").GetInt32() <= 0) || totalFrames > maximumSeconds * 60)
            throw new InvalidDataException("Cinematic duration exceeds its explicitly authored user-approved budget.");
        if (scenes[0].GetProperty("cues").EnumerateArray().Any(cue =>
            cue.GetProperty("start_frame").GetInt32() < timing.RootElement.GetProperty("opening").GetProperty("voice_start_frame").GetInt32()))
            throw new InvalidDataException("Opening subtitles cannot precede the authored voice start.");
        TypeDefinition T(string name) => module.GetType("Sang." + name);
        FieldDefinition F(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        MethodDefinition M(TypeDefinition type, string name, int count = 0) => type.Methods.Single(m => m.Name == name && m.Parameters.Count == count);
        MethodDefinition Add(TypeDefinition owner, string name, TypeReference result, bool isStatic, params TypeReference[] args)
        {
            var method = new MethodDefinition(name, MethodAttributes.Assembly | MethodAttributes.HideBySig |
                (isStatic ? MethodAttributes.Static : 0), result);
            foreach (var arg in args) method.Parameters.Add(new ParameterDefinition(arg));
            owner.Methods.Add(method); return method;
        }
        void Prefix(MethodDefinition method, Instruction anchor, params Instruction[] code) => DirectHeroStartupPatch.Prefix(method, anchor, code);
        var integer = module.TypeSystem.Int32;
        var boolean = module.TypeSystem.Boolean;
        var str = module.TypeSystem.String;
        var window = T("Window.Narration.WindowNarration");
        var baseWindow = T("Window.WindowBase");
        var party = T("PartyData.Party");
        var servicesParty = F(T("SangServices"), "Party");
        var variables = F(party, "EntityVariables");
        var getFlag = M(variables.FieldType.Resolve(), "GetGlobalFlag", 1);
        var state = F(baseWindow, "State");
        var mode = M(party, "HSUsesTitleHeroSetup");
        var active = new FieldDefinition("HSCutsceneActive", FieldAttributes.Assembly, boolean);
        var page = new FieldDefinition("HSCutscenePage", FieldAttributes.Assembly, integer);
        var frame = new FieldDefinition("HSCutsceneFrame", FieldAttributes.Assembly, integer);
        var currentSubtitle = new FieldDefinition("HSCutsceneSubtitle", FieldAttributes.Private, str);
        var assetsReady = new FieldDefinition("HSCutsceneAssetsReady", FieldAttributes.Private, boolean);
        foreach (var field in new[] { active, page, frame, currentSubtitle, assetsReady }) window.Fields.Add(field);
        foreach (var (type, start, prefix) in new[] { (T("SangData.SangDataEnums.NarrationType"), 100, "HSOpening"), (T("Audio.TrackCue"), 200, "HSPrologue") })
            for (int i = 0; i < scenes.Length; i++)
            {
                if (type.Fields.Any(f => f.HasConstant && Convert.ToInt32(f.Constant) == start + i))
                    throw new InvalidDataException("Cinematic enum slot occupied: " + (start + i));
                type.Fields.Add(new FieldDefinition(prefix + i, FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault, type) { Constant = start + i });
            }
        foreach (var (name, value) in new[] { ("HSLandingCrashFrame", landingCrashFrame), ("HSLandingWakeFrame", landingWakeFrame),
            ("HSLandingHandoffFrame", handoffFrame),
            ("HSLandingSceneIndex", landingIndex), ("HSNativeFallingSceneIndex", landingIndex - 1),
            ("HSEffectiveIntroFrames", scenes.Take(landingIndex).Sum(x => x.GetProperty("frames").GetInt32()) + handoffFrame) })
        {
            var constant = Add(window, name, integer, true);
            var constantIl = constant.Body.GetILProcessor(); constantIl.Emit(Ldc_I4, value); constantIl.Emit(Ret);
        }
        var duration = Add(window, "HSCutsceneDuration", integer, true, integer);
        var il = duration.Body.GetILProcessor();
        for (int i = 0; i < scenes.Length; i++)
        {
            var next = Instruction.Create(Nop);
            il.Emit(Ldarg_0); il.Emit(Ldc_I4, i); il.Emit(Bne_Un, next);
            il.Emit(Ldc_I4, i == landingIndex ? handoffFrame : scenes[i].GetProperty("frames").GetInt32()); il.Emit(Ret); il.Append(next);
        }
        il.Emit(Ldc_I4_0); il.Emit(Ret);
        var voiceEnd = Add(window, "HSCutsceneVoiceEnd", integer, true, integer);
        il = voiceEnd.Body.GetILProcessor();
        for (int i = 0; i < scenes.Length; i++)
        {
            var next = Instruction.Create(Nop);
            il.Emit(Ldarg_0); il.Emit(Ldc_I4, i); il.Emit(Bne_Un, next);
            il.Emit(Ldc_I4, scenes[i].GetProperty("voice_end_frame").GetInt32()); il.Emit(Ret); il.Append(next);
        }
        il.Emit(Ldc_I4_0); il.Emit(Ret);
        var audioFrame = NarrationPlaybackClockPatch.Apply(module);
        var audioOffset = Add(window, "HSCutsceneAudioOffset", integer, true, integer);
        il = audioOffset.Body.GetILProcessor();
        for (int i = 0, offset = 0; i < scenes.Length; i++)
        {
            var next = Instruction.Create(Nop);
            il.Emit(Ldarg_0); il.Emit(Ldc_I4, i); il.Emit(Bne_Un, next);
            il.Emit(Ldc_I4, i == welcomeIndex ? 0 : offset); il.Emit(Ret); il.Append(next);
            if (i < welcomeIndex) offset += scenes[i].GetProperty("frames").GetInt32();
        }
        il.Emit(Ldc_I4_0); il.Emit(Ret);
        var audioCue = Add(window, "HSCutsceneAudioCue", integer, true, integer);
        il = audioCue.Body.GetILProcessor(); var welcomeCue = Instruction.Create(Ldc_I4, scenes[welcomeIndex].GetProperty("cue").GetInt32());
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, welcomeIndex); il.Emit(Beq, welcomeCue);
        il.Emit(Ldc_I4, 200); il.Emit(Ret); il.Append(welcomeCue); il.Emit(Ret);
        var imageIndex = Add(window, "HSCutsceneImageIndex", integer, true, integer);
        il = imageIndex.Body.GetILProcessor();
        for (int i = 0; i < scenes.Length; i++)
        {
            var next = Instruction.Create(Nop);
            il.Emit(Ldarg_0); il.Emit(Ldc_I4, i); il.Emit(Bne_Un, next);
            il.Emit(Ldc_I4, scenes[i].GetProperty("image_index").GetInt32()); il.Emit(Ret); il.Append(next);
        }
        il.Emit(Ldc_I4_0); il.Emit(Ret);
        var subtitle = Add(window, "HSSubtitleAtFrame", str, true, integer, integer);
        il = subtitle.Body.GetILProcessor();
        for (int i = 0; i < scenes.Length; i++)
        {
            var nextScene = Instruction.Create(Nop);
            il.Emit(Ldarg_0); il.Emit(Ldc_I4, i); il.Emit(Bne_Un, nextScene);
            foreach (var cue in scenes[i].GetProperty("cues").EnumerateArray())
            {
                var nextCue = Instruction.Create(Nop);
                il.Emit(Ldarg_1); il.Emit(Ldc_I4, cue.GetProperty("start_frame").GetInt32()); il.Emit(Blt, nextCue);
                il.Emit(Ldarg_1); il.Emit(Ldc_I4, cue.GetProperty("end_frame").GetInt32()); il.Emit(Bge, nextCue);
                il.Emit(Ldstr, cue.GetProperty("text").GetString()); il.Emit(Ret); il.Append(nextCue);
            }
            il.Emit(Ldstr, ""); il.Emit(Ret);
            il.Append(nextScene);
        }
        il.Emit(Ldstr, ""); il.Emit(Ret);

        var stringsEqual = new MethodReference("Equals", boolean, str) { HasThis = false };
        stringsEqual.Parameters.Add(new ParameterDefinition(str)); stringsEqual.Parameters.Add(new ParameterDefinition(str));
        var refreshSubtitle = Add(window, "HSRefreshCutsceneSubtitle", module.TypeSystem.Void, false);
        var text = new VariableDefinition(str); refreshSubtitle.Body.Variables.Add(text); refreshSubtitle.Body.InitLocals = true;
        il = refreshSubtitle.Body.GetILProcessor();
        var done = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Ldfld, active); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Ldarg_0); il.Emit(Ldfld, frame); il.Emit(Call, subtitle); il.Emit(Stloc, text);
        il.Emit(Ldarg_0); il.Emit(Ldfld, currentSubtitle); il.Emit(Ldloc, text); il.Emit(Call, stringsEqual); il.Emit(Brtrue, done);
        var lines = F(window, "_narLines"); var visibility = F(window, "_narLinesVisibility");
        var clear = M(((ArrayType)lines.FieldType).ElementType.Resolve(), "Clear");
        for (int i = 0; i < 10; i++)
        {
            il.Emit(Ldarg_0); il.Emit(Ldfld, lines); il.Emit(Ldc_I4, i); il.Emit(Ldelem_Ref); il.Emit(Callvirt, clear);
            il.Emit(Ldarg_0); il.Emit(Ldfld, F(window, "_narLinesIndent")); il.Emit(Ldc_I4, i); il.Emit(Ldc_I4_0); il.Emit(Stelem_I1);
            il.Emit(Ldarg_0); il.Emit(Ldfld, visibility); il.Emit(Ldc_I4, i); il.Emit(Ldc_R4, 1f); il.Emit(Stelem_R4);
        }
        il.Emit(Ldarg_0); il.Emit(Ldloc, text); il.Emit(Stfld, currentSubtitle);
        il.Emit(Ldarg_0); il.Emit(Ldloc, text); il.Emit(Call, M(window, "ApplyNarrationLines", 1)); il.Append(done);

        var setNarration = M(window, "SetNarration", 1);
        var configure = Add(window, "HSConfigureCutscene", module.TypeSystem.Void, false, integer);
        il = configure.Body.GetILProcessor();
        var no = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, active);
        il.Emit(Call, mode); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_CutscenePlaying"); il.Emit(Callvirt, getFlag); il.Emit(Brfalse, no);
        // Field events enter the native opening narration (0). The illustrated
        // page IDs are internal to this window and never replace scene entry.
        var customPage = Instruction.Create(Ldarg_1);
        var welcomePage = Instruction.Create(Ldc_I4, 100 + welcomeIndex);
        il.Emit(Ldarg_1); il.Emit(Brtrue, customPage);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, assetsReady);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_NanWelcomePlaying"); il.Emit(Callvirt, getFlag); il.Emit(Brtrue, welcomePage);
        il.Emit(Ldc_I4, 100); il.Emit(Starg, configure.Parameters[0]); il.Emit(Br, customPage);
        il.Append(welcomePage); il.Emit(Starg, configure.Parameters[0]);
        il.Append(customPage);
        il.Emit(Ldc_I4, 100); il.Emit(Blt, no);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4, 100 + welcomeIndex); il.Emit(Bgt, no);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_1); il.Emit(Stfld, active);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldc_I4, 100); il.Emit(Sub); il.Emit(Stfld, page);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, frame);
        il.Emit(Ldarg_0); il.Emit(Ldnull); il.Emit(Stfld, currentSubtitle);
        il.Emit(Ldarg_0); il.Emit(Call, refreshSubtitle);
        il.Append(no); il.Emit(Ldc_I4_5); il.Emit(Ldarg_0); il.Emit(Ldfld, active); il.Emit(Call, M(baseWindow, "SetKeyTipIsEnabled", 2));
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_4); il.Emit(Ldarg_0); il.Emit(Ldfld, active); il.Emit(Ldc_I4_0); il.Emit(Ceq);
        il.Emit(Call, M(baseWindow, "SetKeyTipIsEnabled", 2));
        il.Emit(Ret);
        Prefix(setNarration, setNarration.Body.Instructions.Last(), Instruction.Create(Ldarg_0), Instruction.Create(Ldarg_1), Instruction.Create(Call, configure));
        // Custom narration does not award the stock game's narration achievements.
        var notifyInstruction = setNarration.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "NotifyNarration");
        var notifyNative = (MethodReference)notifyInstruction.Operand;
        var notify = Add(window, "HSNotifyStockNarration", module.TypeSystem.Void, true, notifyNative.DeclaringType, notifyNative.Parameters[0].ParameterType);
        il = notify.Body.GetILProcessor(); var stock = Instruction.Create(Ldarg_0);
        var checkCustomPage = Instruction.Create(Ldarg_1);
        il.Emit(Ldarg_1); il.Emit(Brtrue, checkCustomPage);
        il.Emit(Call, mode); il.Emit(Brfalse, stock);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_CutscenePlaying"); il.Emit(Callvirt, getFlag); il.Emit(Brfalse, stock); il.Emit(Ret);
        il.Append(checkCustomPage);
        il.Emit(Ldc_I4, 100); il.Emit(Blt, stock);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4, 100 + welcomeIndex); il.Emit(Bgt, stock); il.Emit(Ret);
        il.Append(stock); il.Emit(Ldarg_1); il.Emit(Callvirt, notifyNative); il.Emit(Ret);
        notifyInstruction.OpCode = Call; notifyInstruction.Operand = notify;
        var ctor = M(window, ".ctor");
        Prefix(ctor, ctor.Body.Instructions.Last(), Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_5),
            Instruction.Create(Ldstr, "Skip Cutscene"), Instruction.Create(Call, M(baseWindow, "AddKeyTip", 2)));
        var setup = M(window, "Setup"); var setupDone = setup.Body.Instructions.Last();
        Prefix(setup, setupDone, Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, active), Instruction.Create(Brfalse, setupDone),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_5), Instruction.Create(Stfld, state));

        var nativeScene = T("Scene.SceneNarration");
        var playTrack = (MethodReference)M(nativeScene, "Setup").Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "PlayTrack").Operand;
        var cueCtor = (MethodReference)M(nativeScene, "Setup").Body.Instructions.First(i => i.OpCode == Newobj && i.Operand is MethodReference m && m.DeclaringType.FullName.StartsWith("System.Nullable")).Operand;
        var play = Add(window, "HSPlayCutsceneTrack", module.TypeSystem.Void, false);
        var emptyCue = new VariableDefinition(playTrack.Parameters[1].ParameterType); play.Body.Variables.Add(emptyCue); play.Body.InitLocals = true;
        il = play.Body.GetILProcessor();
        // Voiceover belongs only to this scene. Clear the field score and
        // ambience before starting it, including Nan's voice-only wake-up.
        il.Emit(Ldc_R8, 0.0); il.Emit(Call, M(T("Audio.AudioManager"), "StopTrack", 1));
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Call, audioCue); il.Emit(Newobj, cueCtor);
        il.Emit(Ldloca, emptyCue); il.Emit(Initobj, emptyCue.VariableType); il.Emit(Ldloc, emptyCue);
        il.Emit(Ldc_R8, 0.0); il.Emit(Ldc_R8, 0.0); il.Emit(Call, playTrack); il.Emit(Ret);
        Prefix(setup, setupDone, Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, active), Instruction.Create(Brfalse, setupDone),
            Instruction.Create(Ldarg_0), Instruction.Create(Call, play));
        var advance = Add(window, "HSAdvanceCutscene", module.TypeSystem.Void, false);
        il = advance.Body.GetILProcessor(); done = Instruction.Create(Ret);
        var end = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldfld, active); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Ldc_I4, lastIntroIndex); il.Emit(Bge, end);
        il.Emit(Ldarg_0); il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Ldc_I4, 101); il.Emit(OpCodes.Add); il.Emit(Call, setNarration);
        il.Emit(Ret); // Panel changes leave the continuous cue200 untouched.
        il.Append(end); il.Emit(Ldc_I4_1); il.Emit(Stfld, F(window, "_isComplete"));
        il.Emit(Ldc_R8, 0.0); il.Emit(Call, M(T("Audio.AudioManager"), "StopTrack", 1));
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_3); il.Emit(Stfld, state); il.Append(done);
        var input = M(window, "UpdateInput", 1); var nativeInput = input.Body.Instructions[0];
        var inputFlags = F(T("Input.InputState"), "Input");
        var waitForVoice = Instruction.Create(Ret);
        var skip = Instruction.Create(Ldarg_0); var checkContinue = Instruction.Create(Ldarg_1);
        Prefix(input, nativeInput,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, active), Instruction.Create(Brfalse, nativeInput),
            Instruction.Create(Ldarg_1), Instruction.Create(Ldfld, inputFlags), Instruction.Create(Ldc_I4_5), Instruction.Create(Ldelem_U1), Instruction.Create(Brfalse, checkContinue),
            skip, Instruction.Create(Ldc_I4_1), Instruction.Create(Stfld, F(window, "_isComplete")),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_3), Instruction.Create(Stfld, state),
            Instruction.Create(Ldc_R8, 0.0), Instruction.Create(Call, M(T("Audio.AudioManager"), "StopTrack", 1)), Instruction.Create(Ret),
            checkContinue, Instruction.Create(Ldfld, inputFlags), Instruction.Create(Ldc_I4_4), Instruction.Create(Ldelem_U1), Instruction.Create(Brfalse, nativeInput),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, page), Instruction.Create(Ldc_I4, welcomeIndex), Instruction.Create(Bne_Un, waitForVoice),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, frame),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, page), Instruction.Create(Call, voiceEnd),
            Instruction.Create(Blt, waitForVoice),
            Instruction.Create(Ldarg_0), Instruction.Create(Call, advance), Instruction.Create(Ret), waitForVoice);
        var crashPlayed = new FieldDefinition("HSLandingCrashPlayed", FieldAttributes.Assembly, boolean);
        window.Fields.Add(crashPlayed);
        Prefix(configure, configure.Body.Instructions[0], Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_0), Instruction.Create(Stfld, crashPlayed));
        var impact = Add(window, "HSPlayLandingImpact", module.TypeSystem.Void, false);
        il = impact.Body.GetILProcessor(); done = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Ldc_I4, landingIndex); il.Emit(Bne_Un, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, frame); il.Emit(Ldc_I4, landingCrashFrame); il.Emit(Blt, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, crashPlayed); il.Emit(Brtrue, done);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_1); il.Emit(Stfld, crashPlayed);
        // Owned native heavy impact cue, at a lower playback pitch. No audio assets are copied.
        il.Emit(Ldc_I4, 59); il.Emit(Ldc_R4, 1f); il.Emit(Ldc_R4, 0f); il.Emit(Ldc_R4, .8f);
        il.Emit(Call, T("Audio.AudioManager").Methods.Single(m => m.Name == "PlayEffect" && m.Parameters.Count == 4 &&
            m.Parameters[0].ParameterType.FullName == "Sang.Audio.EffectCue"));
        il.Append(done);
        var tick = Add(window, "HSTickCutscene", module.TypeSystem.Void, false);
        il = tick.Body.GetILProcessor(); done = Instruction.Create(Ret); var refresh = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldfld, active); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, state); il.Emit(Ldc_I4_5); il.Emit(Bne_Un, done);
        il.Emit(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Call, audioCue);
        il.Emit(Ldarg_0); il.Emit(Ldfld, frame); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add);
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Call, audioOffset); il.Emit(OpCodes.Add);
        il.Emit(Call, audioFrame);
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Call, audioOffset); il.Emit(Sub);
        il.Emit(Stfld, frame);
        il.Emit(Ldarg_0); il.Emit(Call, impact);
        il.Emit(Ldarg_0); il.Emit(Ldfld, frame); il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Call, duration); il.Emit(Blt, refresh);
        il.Emit(Ldarg_0); il.Emit(Call, advance); il.Emit(Ret);
        il.Append(refresh); il.Emit(Call, refreshSubtitle);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_4);
        il.Emit(Ldarg_0); il.Emit(Ldfld, frame); il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Call, voiceEnd);
        il.Emit(Clt); il.Emit(Ldc_I4_0); il.Emit(Ceq);
        il.Emit(Ldarg_0); il.Emit(Ldfld, page); il.Emit(Ldc_I4, welcomeIndex); il.Emit(Ceq); il.Emit(And);
        il.Emit(Call, M(baseWindow, "SetKeyTipIsEnabled", 2));
        il.Append(done);
        var update = M(window, "Update");
        // Tick once per Update, not once per each early return in the native fade loop.
        Prefix(update, update.Body.Instructions[0], Instruction.Create(Ldarg_0), Instruction.Create(Call, tick));

        // Setup already starts the opening track. Clear its deferred replay so
        // an early Continue cannot be overwritten by the first Update.
        var sceneSetup = M(nativeScene, "Setup");
        var initialPlay = sceneSetup.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "PlayTrack");
        // WindowNarration.Setup has already started Nan's track. The enclosing
        // native Scene.Setup must not replace it with narration0's stock music.
        var protectedPlay = Add(window, "HSPlayStockNarrationMusic", module.TypeSystem.Void, true,
            playTrack.Parameters.Select(p => p.ParameterType).ToArray());
        il = protectedPlay.Body.GetILProcessor();
        var stockPlay = Instruction.Create(Ldarg_0);
        il.Emit(Call, mode); il.Emit(Brfalse, stockPlay);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, variables);
        il.Emit(Ldstr, "HS_CutscenePlaying"); il.Emit(Callvirt, getFlag); il.Emit(Brfalse, stockPlay);
        il.Emit(Ret); il.Append(stockPlay);
        for (int i = 1; i < protectedPlay.Parameters.Count; i++) il.Emit(Ldarg, protectedPlay.Parameters[i]);
        il.Emit(Call, playTrack); il.Emit(Ret);
        initialPlay.Operand = protectedPlay;
        var afterInitialPlay = initialPlay.Next;
        Prefix(sceneSetup, afterInitialPlay,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, afterInitialPlay),
            Instruction.Create(Ldsfld, servicesParty), Instruction.Create(Ldfld, variables),
            Instruction.Create(Ldstr, "HS_CutscenePlaying"), Instruction.Create(Callvirt, getFlag), Instruction.Create(Brfalse, afterInitialPlay),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldflda, F(nativeScene, "_narrationMusic")),
            Instruction.Create(Initobj, F(nativeScene, "_narrationMusic").FieldType));

        InstallDrawing(module, window, baseWindow, active, page, frame, assetsReady, timing.RootElement.GetProperty("opening"), timing.RootElement.GetProperty("landing"), scenes.Select(x=>x.GetProperty("image_index").GetInt32()).Distinct().ToArray(), M, F, Add);
        CinematicSubtitleLayoutPatch.Apply(module);
        // A skipped narration must not trail three seconds of speech into the cave.
        var fade = Add(window, "HSCutsceneExitFade", module.TypeSystem.Double, true, module.TypeSystem.Double);
        il = fade.Body.GetILProcessor(); var originalFade = Instruction.Create(Ldarg_0);
        il.Emit(Call, mode); il.Emit(Brfalse, originalFade);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_CutscenePlaying"); il.Emit(Callvirt, getFlag); il.Emit(Brfalse, originalFade);
        il.Emit(Ldc_R8, 0.0); il.Emit(Ret); il.Append(originalFade); il.Emit(Ret);
        var close = M(nativeScene, "Close");
        var stop = close.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "StopTrack");
        close.Body.GetILProcessor().InsertBefore(stop, Instruction.Create(Call, fade));
    }

    private static void InstallDrawing(ModuleDefinition module, TypeDefinition window, TypeDefinition baseWindow,
        FieldDefinition active, FieldDefinition page, FieldDefinition frame, FieldDefinition assetsReady,
        JsonElement opening, JsonElement landing, int[] imageIndices,
        Func<TypeDefinition,string,int,MethodDefinition> M, Func<TypeDefinition,string,FieldDefinition> F,
        Func<TypeDefinition,string,TypeReference,bool,TypeReference[],MethodDefinition> Add)
    {
        var draw = M(window,"Draw",0);
        var graphics = module.GetType("Sang.Gfx.Graphics");
        var cache = module.GetType("Sang.Gfx.Cache");
        M(cache,"LoadCustomContentTextures",1).IsAssembly = true;
        var spriteBatch = F(graphics,"SpriteBatch");
        var pixel = F(graphics,"Pixel");
        var width = F(graphics,"INTERNAL_RES_WIDTH"); var height = F(graphics,"INTERNAL_RES_HEIGHT");
        var rectangle = (MethodReference)draw.Body.Instructions.First(i => i.OpCode == Newobj && i.Operand is MethodReference m && m.DeclaringType.Name == "Rectangle").Operand;
        var drawSprite = (MethodReference)draw.Body.Instructions.First(i => i.Operand is MethodReference m && m.Name == "Draw" && m.DeclaringType.Name == "SpriteBatch").Operand;
        var black = (MethodReference)draw.Body.Instructions.First(i => i.Operand is MethodReference m && m.Name == "get_Black").Operand;
        var white = new MethodReference("get_White",black.ReturnType,black.DeclaringType) { HasThis = false };
        var multiply = (MethodReference)draw.Body.Instructions.First(i => i.Operand is MethodReference m && m.Name == "op_Multiply").Operand;
        var opacity = F(baseWindow,"_visibility");
        int Opening(string name) => opening.GetProperty(name).GetInt32();
        var titleStart = Opening("title_start_frame");
        var titleFadeIn = Opening("title_fade_in_frames");
        var titleHoldUntil = Opening("title_hold_until_frame");
        var titleEnd = Opening("title_end_frame");
        var imageStart = Opening("image_start_frame");
        var imageFade = Opening("image_fade_frames");
        if (titleStart < 0 || titleFadeIn <= 0 || titleStart + titleFadeIn > titleHoldUntil ||
            titleHoldUntil >= titleEnd || titleEnd >= Opening("music_start_frame") ||
            Opening("music_start_frame") >= imageStart || imageFade <= 0 ||
            imageStart + imageFade > Opening("voice_start_frame"))
            throw new InvalidDataException("Opening title, music, image and voice phases must be ordered.");
        var titleText = Add(window,"HSCutsceneTitleText",module.TypeSystem.String,true,Array.Empty<TypeReference>());
        var titleIl = titleText.Body.GetILProcessor();
        titleIl.Emit(Ldstr,opening.GetProperty("text").GetString());titleIl.Emit(Ret);
        var titleAlpha = Add(window,"HSCutsceneTitleAlpha",module.TypeSystem.Single,false,Array.Empty<TypeReference>());
        titleIl=titleAlpha.Body.GetILProcessor();var noTitle=Instruction.Create(Ldc_R4,0f);
        var holdTitle=Instruction.Create(Ldc_R4,1f);var fadeTitle=Instruction.Create(Ldc_I4,titleEnd);
        titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,active);titleIl.Emit(Brfalse,noTitle);
        titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,page);titleIl.Emit(Brtrue,noTitle);
        titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,frame);titleIl.Emit(Ldc_I4,titleStart);titleIl.Emit(Blt,noTitle);
        titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,frame);titleIl.Emit(Ldc_I4,titleEnd);titleIl.Emit(Bge,noTitle);
        titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,frame);titleIl.Emit(Ldc_I4,titleHoldUntil);titleIl.Emit(Bge,fadeTitle);
        titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,frame);titleIl.Emit(Ldc_I4,titleStart+titleFadeIn);titleIl.Emit(Bge,holdTitle);
        titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,frame);titleIl.Emit(Ldc_I4,titleStart);titleIl.Emit(Sub);titleIl.Emit(Conv_R4);titleIl.Emit(Ldc_R4,(float)titleFadeIn);titleIl.Emit(Div);titleIl.Emit(Ret);
        titleIl.Append(fadeTitle);titleIl.Emit(Ldarg_0);titleIl.Emit(Ldfld,frame);titleIl.Emit(Sub);titleIl.Emit(Conv_R4);titleIl.Emit(Ldc_R4,(float)(titleEnd-titleHoldUntil));titleIl.Emit(Div);titleIl.Emit(Ret);
        titleIl.Append(holdTitle);titleIl.Emit(Ret);titleIl.Append(noTitle);titleIl.Emit(Ret);
        var imageVisible = Add(window,"HSCutsceneImageVisible",module.TypeSystem.Boolean,false,Array.Empty<TypeReference>());
        var visibleIl=imageVisible.Body.GetILProcessor();var visible=Instruction.Create(Ldc_I4_1);
        visibleIl.Emit(Ldarg_0);visibleIl.Emit(Ldfld,page);visibleIl.Emit(Brtrue,visible);
        visibleIl.Emit(Ldarg_0);visibleIl.Emit(Ldfld,frame);visibleIl.Emit(Ldc_I4,imageStart);visibleIl.Emit(Clt);visibleIl.Emit(Ldc_I4_0);visibleIl.Emit(Ceq);visibleIl.Emit(Ret);
        visibleIl.Append(visible);visibleIl.Emit(Ret);
        var fallingDraw = NativeFallingStarPatch.Apply(module, window, frame, opacity);
        var landingPage = landing.GetProperty("scene_index").GetInt32();
        var landingFade = landing.GetProperty("fade_frames").GetInt32();
        var narratedWake = landing.TryGetProperty("narrated_wake", out var narrated) && narrated.GetBoolean();
        var visualWake = landing.GetProperty("wake_frame").GetInt32();
        var fade = Add(window,"HSCutsceneBlackAlpha",module.TypeSystem.Single,false,Array.Empty<TypeReference>());
        var fadeIl=fade.Body.GetILProcessor();var checkEnd=Instruction.Create(Ldarg_0);var middle=Instruction.Create(Ldc_R4,0f);
        var regularFade=Instruction.Create(Nop);var firstImageFade=Instruction.Create(Ldarg_0);
        var nonLandingFade = Instruction.Create(Ldarg_0); var landingBlack = Instruction.Create(Ldc_R4, 1f);
        fadeIl.Emit(Ldarg_0); fadeIl.Emit(Ldfld,page); fadeIl.Emit(Ldc_I4,landingPage); fadeIl.Emit(Bne_Un,nonLandingFade);
        fadeIl.Emit(Ldarg_0); fadeIl.Emit(Ldfld,frame); fadeIl.Emit(Ldc_I4,landingFade); fadeIl.Emit(Bge,landingBlack);
        fadeIl.Emit(Ldarg_0); fadeIl.Emit(Ldfld,frame); fadeIl.Emit(Conv_R4); fadeIl.Emit(Ldc_R4,(float)landingFade); fadeIl.Emit(Div); fadeIl.Emit(Ret);
        fadeIl.Append(landingBlack);
        if(narratedWake) {
            var fullyBlack=Instruction.Create(Ldc_R4,1f);var wakeClear=Instruction.Create(Ldc_R4,0f);
            fadeIl.Emit(Pop);fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldc_I4,visualWake);fadeIl.Emit(Blt,fullyBlack);
            fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldc_I4,visualWake+36);fadeIl.Emit(Bge,wakeClear);
            fadeIl.Emit(Ldc_R4,1f);fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldc_I4,visualWake);fadeIl.Emit(Sub);fadeIl.Emit(Conv_R4);fadeIl.Emit(Ldc_R4,36f);fadeIl.Emit(Div);fadeIl.Emit(Sub);fadeIl.Emit(Ret);
            fadeIl.Append(fullyBlack);fadeIl.Emit(Ret);fadeIl.Append(wakeClear);
        }
        fadeIl.Emit(Ret); fadeIl.Append(nonLandingFade); fadeIl.Emit(Pop);

        fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,page);fadeIl.Emit(Brtrue,regularFade);
        fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldc_I4,imageStart);fadeIl.Emit(Bge,firstImageFade);
        fadeIl.Emit(Ldc_R4,1f);fadeIl.Emit(Ret);
        fadeIl.Append(firstImageFade);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldc_I4,imageStart+imageFade);fadeIl.Emit(Bge,checkEnd);
        fadeIl.Emit(Ldc_R4,1f);fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldc_I4,imageStart);fadeIl.Emit(Sub);fadeIl.Emit(Conv_R4);fadeIl.Emit(Ldc_R4,(float)imageFade);fadeIl.Emit(Div);fadeIl.Emit(Sub);fadeIl.Emit(Ret);
        fadeIl.Append(regularFade);
        fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldc_I4,36);fadeIl.Emit(Bge,checkEnd);
        fadeIl.Emit(Ldc_R4,1f);fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Conv_R4);fadeIl.Emit(Ldc_R4,36f);fadeIl.Emit(Div);fadeIl.Emit(Sub);fadeIl.Emit(Ret);
        fadeIl.Append(checkEnd);fadeIl.Emit(Pop);
        var endFade = Instruction.Create(Ldarg_0);
        fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,page);fadeIl.Emit(Ldc_I4,landingPage-1);fadeIl.Emit(Bne_Un,endFade);
        fadeIl.Emit(Ldc_R4,0f);fadeIl.Emit(Ret);fadeIl.Append(endFade);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,page);fadeIl.Emit(Call,window.Methods.Single(m=>m.Name=="HSCutsceneDuration"));fadeIl.Emit(Ldc_I4,36);fadeIl.Emit(Sub);fadeIl.Emit(Blt,middle);
        fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,frame);fadeIl.Emit(Ldarg_0);fadeIl.Emit(Ldfld,page);fadeIl.Emit(Call,window.Methods.Single(m=>m.Name=="HSCutsceneDuration"));fadeIl.Emit(Sub);fadeIl.Emit(Ldc_I4,36);fadeIl.Emit(OpCodes.Add);fadeIl.Emit(Conv_R4);fadeIl.Emit(Ldc_R4,36f);fadeIl.Emit(Div);fadeIl.Emit(Ret);
        fadeIl.Append(middle);fadeIl.Emit(Ret);
        var ensure = Add(window,"HSEnsureCutsceneArt",module.TypeSystem.Void,false,Array.Empty<TypeReference>());
        var il = ensure.Body.GetILProcessor(); var done = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Ldfld,active); il.Emit(Brfalse,done);
        il.Emit(Ldarg_0); il.Emit(Ldfld,assetsReady); il.Emit(Brtrue,done);
        il.Emit(Ldstr,"Content/Textures"); il.Emit(Call,M(cache,"LoadCustomContentTextures",1));
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_1); il.Emit(Stfld,assetsReady); il.Append(done);
        DirectHeroStartupPatch.Prefix(draw,draw.Body.Instructions[0],Instruction.Create(Ldarg_0),Instruction.Create(Call,ensure));
        var drawArt = Add(window,"HSDrawCutsceneArt",module.TypeSystem.Void,false,Array.Empty<TypeReference>());
        il = drawArt.Body.GetILProcessor(); done = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Ldfld,active); il.Emit(Brfalse,done);
        var drawImage=Instruction.Create(Nop);
        il.Emit(Ldarg_0);il.Emit(Call,imageVisible);il.Emit(Brtrue,drawImage);
        il.Emit(Ldsfld,spriteBatch);il.Emit(Ldsfld,pixel);
        il.Emit(Ldc_I4_0);il.Emit(Ldc_I4_0);il.Emit(Ldsfld,width);il.Emit(Ldsfld,height);il.Emit(Newobj,rectangle);
        il.Emit(Call,black);il.Emit(Ldarg_0);il.Emit(Ldfld,opacity);il.Emit(Call,multiply);il.Emit(Callvirt,drawSprite);
        il.Emit(Br,done);il.Append(drawImage);
        var nativeFall = Instruction.Create(Ldarg_0); var imageArt = Instruction.Create(Nop); var artEnd = Instruction.Create(Nop);
        var checkFallingPage=Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0);il.Emit(Ldfld,page);il.Emit(Ldc_I4,landingPage);il.Emit(Bne_Un,checkFallingPage);
        if(narratedWake) {il.Emit(Ldarg_0);il.Emit(Ldfld,frame);il.Emit(Ldc_I4,visualWake);il.Emit(Bge,imageArt);}
        il.Emit(Br,nativeFall);il.Append(checkFallingPage);
        il.Emit(Ldfld,page);il.Emit(Ldc_I4,landingPage-1);il.Emit(Bne_Un,imageArt);
        il.Append(nativeFall);il.Emit(Call,fallingDraw);il.Emit(Br,artEnd);il.Append(imageArt);
        var key = new VariableDefinition(module.TypeSystem.String); drawArt.Body.Variables.Add(key); drawArt.Body.InitLocals = true;
        foreach(int index in imageIndices) {
            var next=Instruction.Create(Nop);
            il.Emit(Ldarg_0);il.Emit(Ldfld,page);il.Emit(Call,window.Methods.Single(m=>m.Name=="HSCutsceneImageIndex"));il.Emit(Ldc_I4,index);il.Emit(Bne_Un,next);
            il.Emit(Ldstr,"HSPrologue/scene_"+index);il.Emit(Stloc,key);il.Append(next);
        }
        il.Emit(Ldsfld,spriteBatch);il.Emit(Ldloc,key);il.Emit(Call,M(cache,"Texture",1));
        il.Emit(Ldc_I4_0);il.Emit(Ldc_I4_0);il.Emit(Ldsfld,width);il.Emit(Ldsfld,height);il.Emit(Newobj,rectangle);
        il.Emit(Call,white);il.Emit(Ldarg_0);il.Emit(Ldfld,opacity);il.Emit(Call,multiply);il.Emit(Callvirt,drawSprite);
        il.Append(artEnd);
        // Fade through black over 36 frames at each panel edge, inside its timing.
        il.Emit(Ldsfld,spriteBatch);il.Emit(Ldsfld,pixel);il.Emit(Ldc_I4_0);il.Emit(Ldc_I4_0);il.Emit(Ldsfld,width);il.Emit(Ldsfld,height);il.Emit(Newobj,rectangle);
        il.Emit(Call,black);il.Emit(Ldarg_0);il.Emit(Call,fade);il.Emit(Ldarg_0);il.Emit(Ldfld,opacity);il.Emit(Mul);il.Emit(Call,multiply);il.Emit(Callvirt,drawSprite);
        // Consistent ten-percent cinema bars. Art is authored with this safe crop.
        void Rect(Action xywh, float alpha) {
            il.Emit(Ldsfld,spriteBatch);il.Emit(Ldsfld,pixel);xywh();il.Emit(Newobj,rectangle);
            il.Emit(Call,black);il.Emit(Ldarg_0);il.Emit(Ldfld,opacity);il.Emit(Ldc_R4,alpha);il.Emit(Mul);il.Emit(Call,multiply);il.Emit(Callvirt,drawSprite);
        }
        Rect(()=>{il.Emit(Ldc_I4_0);il.Emit(Ldc_I4_0);il.Emit(Ldsfld,width);il.Emit(Ldsfld,height);il.Emit(Ldc_I4,10);il.Emit(Div);},1f);
        Rect(()=>{il.Emit(Ldc_I4_0);il.Emit(Ldsfld,height);il.Emit(Ldc_I4,9);il.Emit(Mul);il.Emit(Ldc_I4,10);il.Emit(Div);il.Emit(Ldsfld,width);il.Emit(Ldsfld,height);il.Emit(Ldc_I4,10);il.Emit(Div);},1f);
        Rect(()=>{il.Emit(Ldc_I4_0);il.Emit(Ldsfld,height);il.Emit(Ldc_I4,69);il.Emit(Mul);il.Emit(Ldc_I4,100);il.Emit(Div);il.Emit(Ldsfld,width);il.Emit(Ldsfld,height);il.Emit(Ldc_I4,17);il.Emit(Mul);il.Emit(Ldc_I4,100);il.Emit(Div);},.65f);
        il.Append(done);
        var backdropDraw=draw.Body.Instructions.First(i=>i.Operand is MethodReference m && m.Name=="Draw" && m.DeclaringType.Name=="SpriteBatch");
        il=draw.Body.GetILProcessor();var loadThis=Instruction.Create(Ldarg_0);il.InsertAfter(backdropDraw,loadThis);il.InsertAfter(loadThis,Instruction.Create(Call,drawArt));
        foreach(var (constant,field,numerator,denominator,name) in new[]{(280,width,1,16,"HSSubtitleX"),(168,height,79,100,"HSSubtitleY")}) {
            var adjust=Add(window,name,module.TypeSystem.Int32,false,new[]{module.TypeSystem.Int32});
            il=adjust.Body.GetILProcessor();var original=Instruction.Create(Ldarg_1);
            il.Emit(Ldarg_0);il.Emit(Ldfld,active);il.Emit(Brfalse,original);
            il.Emit(Ldsfld,field);il.Emit(Ldc_I4,numerator);il.Emit(Mul);il.Emit(Ldc_I4,denominator);il.Emit(Div);il.Emit(Ret);il.Append(original);il.Emit(Ret);
            var number=draw.Body.Instructions.Single(i=>i.OpCode==Ldc_I4 && (int)i.Operand==constant);
            DirectHeroStartupPatch.Prefix(draw,number,Instruction.Create(Ldarg_0));
            draw.Body.GetILProcessor().InsertAfter(number,Instruction.Create(Call,adjust));
        }
    }
}
