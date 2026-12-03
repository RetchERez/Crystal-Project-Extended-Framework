using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class PlayerAppearancePatch
{
    public static void Apply(ModuleDefinition module, MethodDefinition isEnabled)
    {
        TypeDefinition Type(string name) => module.GetType("Sang." + name);
        FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(field => field.Name == name);
        MethodDefinition Method(TypeDefinition type, string name, int count) =>
            type.Methods.Single(method => method.Name == name && method.Parameters.Count == count);
        var party = isEnabled.DeclaringType;
        var services = Type("SangServices");
        var currentParty = Field(services, "Party");
        var manager = Field(services, "SangDataManager");
        var genders = Field(manager.FieldType.Resolve(), "Genders");
        var genderType = ((ArrayType)genders.FieldType).ElementType.Resolve();
        var roster = Field(party, "HSRosterMembers");
        var member = ((ArrayType)roster.FieldType).ElementType.Resolve();
        var variables = Field(party, "EntityVariables");
        var setNumber = Method(variables.FieldType.Resolve(), "SetGlobalNumber", 2);

        // The protagonist keeps Warrior's red/white Hero/Heroine art. Determine identity
        // by roster reference, never the native combat slot ID shared by companions.
        var fixedHero = Add(party, "HSHasFixedPlayerAppearance", module.TypeSystem.Boolean, true, member);
        var fixedIl = fixedHero.Body.GetILProcessor();
        var ordinaryHero = Instruction.Create(Ldc_I4_0);
        var playerHero = Instruction.Create(Ldc_I4_1);
        fixedIl.Emit(Ldarg_0); fixedIl.Emit(Brfalse, ordinaryHero);
        fixedIl.Emit(Ldsfld, currentParty); fixedIl.Emit(Brfalse, ordinaryHero);
        fixedIl.Emit(Ldsfld, currentParty); fixedIl.Emit(Call, isEnabled); fixedIl.Emit(Brfalse, ordinaryHero);
        fixedIl.Emit(Ldsfld, currentParty); fixedIl.Emit(Ldarg_0);
        fixedIl.Emit(Call, Method(party, "HSIsPlayerMember", 1)); fixedIl.Emit(Brtrue, playerHero);
        // Before final creation there is no roster bank; only its first draft is the player.
        fixedIl.Emit(Ldsfld, currentParty); fixedIl.Emit(Ldfld, roster); fixedIl.Emit(Brtrue, ordinaryHero);
        fixedIl.Emit(Call, Method(party, "HSUsesTitleHeroSetup", 0)); fixedIl.Emit(Brfalse, ordinaryHero);
        fixedIl.Emit(Ldsfld, currentParty); fixedIl.Emit(Ldfld, Field(party, "Members"));
        fixedIl.Emit(Ldc_I4_0); fixedIl.Emit(Ldelem_Ref); fixedIl.Emit(Ldarg_0); fixedIl.Emit(Ceq); fixedIl.Emit(Ret);
        fixedIl.Append(playerHero); fixedIl.Emit(Ret);
        fixedIl.Append(ordinaryHero); fixedIl.Emit(Ret);

        var appearanceId = Method(member, "get_AppearanceJobID", 0);
        DirectHeroStartupPatch.Prefix(appearanceId, appearanceId.Body.Instructions[0],
            Instruction.Create(Ldarg_0), Instruction.Create(Call, fixedHero),
            Instruction.Create(Brfalse, appearanceId.Body.Instructions[0]),
            Instruction.Create(Ldc_I4_0), Instruction.Create(Ret));

        // Title previews read the selected job directly, so route just their visual ID.
        var previewJob = Add(party, "HSPlayerPreviewJob", module.TypeSystem.Int32, true, module.TypeSystem.Int32, member);
        var previewIl = previewJob.Body.GetILProcessor();
        var stockPreview = Instruction.Create(Ldarg_0);
        previewIl.Emit(Ldarg_1); previewIl.Emit(Call, fixedHero); previewIl.Emit(Brfalse, stockPreview);
        previewIl.Emit(Ldc_I4_0); previewIl.Emit(Ret); previewIl.Append(stockPreview); previewIl.Emit(Ret);
        foreach (var owner in new[] { "Window.Title.WindowTitleMemberSummary", "Window.Title.WindowTitleGenderDetails",
            "Window.Title.WindowTitleJobDetails", "Window.Title.MenuItemTitlePartyMember", "Window.Shared.MenuItemJob" })
        {
            var drawOwner = Type(owner);
            var drawMethod = drawOwner.Methods.Single(method => method.Name == "Draw");
            var visualId = drawMethod.Body.Instructions.Single(instruction => instruction.Operand is FieldReference field &&
                field.DeclaringType.FullName == "Sang.SangData.SangJob" && field.Name == "ID");
            DirectHeroStartupPatch.Prefix(drawMethod, visualId.Next,
                Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(drawOwner, "_member")),
                Instruction.Create(Call, previewJob));
        }

        // The field player has its own native texture path, independent of AppearanceJobID.
        var fieldPlayer = Type("Field.Player");
        var actorTexture = Method(fieldPlayer, "GetActorTexture", 0);
        var fieldMember = Field(fieldPlayer, "_member");
        var nativeTexture = actorTexture.Body.Instructions[0];
        DirectHeroStartupPatch.Prefix(actorTexture, nativeTexture,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, fieldMember), Instruction.Create(Call, fixedHero),
            Instruction.Create(Brfalse, nativeTexture),
            Instruction.Create(Ldsfld, manager), Instruction.Create(Ldfld, Field(manager.FieldType.Resolve(), "Jobs")),
            Instruction.Create(Ldc_I4_0), Instruction.Create(Ldelem_Ref),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, fieldMember), Instruction.Create(Ldfld, Field(member, "Gender")),
            Instruction.Create(Call, Method(Type("Field.CField"), "GetActorTexture", 2)), Instruction.Create(Ret));

        var change = Add(party, "HSChangePlayerAppearance", module.TypeSystem.Boolean, false, module.TypeSystem.Int32);
        var hero = new VariableDefinition(member);
        var appearance = new VariableDefinition(genderType);
        change.Body.Variables.Add(hero);
        change.Body.Variables.Add(appearance);
        change.Body.InitLocals = true;
        var il = change.Body.GetILProcessor();
        var reject = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldarg_0); il.Emit(Ldsfld, currentParty); il.Emit(Bne_Un, reject);
        il.Emit(Ldarg_0); il.Emit(Call, isEnabled); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4_2); il.Emit(Bge_Un, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, roster); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, roster); il.Emit(Ldlen); il.Emit(Conv_I4);
        il.Emit(Ldc_I4, 25); il.Emit(Bne_Un, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, roster); il.Emit(Ldc_I4, 24); il.Emit(Ldelem_Ref); il.Emit(Stloc, hero);
        il.Emit(Ldarg_0); il.Emit(Ldloc, hero);
        il.Emit(Call, Method(party, "HSIsPlayerMember", 1)); il.Emit(Brfalse, reject);
        il.Emit(Ldsfld, manager); il.Emit(Brfalse, reject);
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, genders); il.Emit(Ldarg_1); il.Emit(Ldelem_Ref);
        il.Emit(Stloc, appearance);
        il.Emit(Ldloc, appearance); il.Emit(Brfalse, reject);
        il.Emit(Ldloc, hero); il.Emit(Ldloc, appearance); il.Emit(Callvirt, Method(member, "SetGender", 1));
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_PlayerGender");
        il.Emit(Ldarg_1); il.Emit(Callvirt, setNumber);
        il.Emit(Ldc_I4_1); il.Emit(Ret);
        il.Append(reject); il.Emit(Ret);

        var entityAction = Type("Field.EntityAction.EntityAction");
        var handler = Method(entityAction, "HSHandlePlayerSetupFlag", 4);
        var equals = new MethodReference("Equals", module.TypeSystem.Boolean, module.TypeSystem.String);
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        var process = Add(entityAction, "HSHandleAppearanceFlag", module.TypeSystem.Boolean, true,
            variables.FieldType, module.TypeSystem.String, module.TypeSystem.Boolean);
        il = process.Body.GetILProcessor();
        var unhandled = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld, currentParty); il.Emit(Brfalse, unhandled);
        il.Emit(Ldsfld, currentParty); il.Emit(Ldfld, variables); il.Emit(Ldarg_0); il.Emit(Bne_Un, unhandled);
        il.Emit(Ldsfld, currentParty); il.Emit(Call, isEnabled); il.Emit(Brfalse, unhandled);
        foreach (var index in new[] { 0, 1 })
        {
            var next = Instruction.Create(Nop);
            var handled = Instruction.Create(Ldc_I4_1);
            il.Emit(Ldarg_1); il.Emit(Ldstr, $"HS_Appearance_{index}"); il.Emit(Call, equals); il.Emit(Brfalse, next);
            il.Emit(Ldarg_2); il.Emit(Brfalse, handled);
            il.Emit(Ldsfld, currentParty); il.Emit(Ldc_I4, index); il.Emit(Call, change); il.Emit(Pop);
            il.Append(handled); il.Emit(Ret);
            il.Append(next);
        }
        il.Append(unhandled); il.Emit(Ret);
        var first = handler.Body.Instructions[0];
        var writer = handler.Body.GetILProcessor();
        foreach (var instruction in new[] {
            Instruction.Create(Ldarg_0), Instruction.Create(Ldarg_1), Instruction.Create(Ldarg_2),
            Instruction.Create(Call, process), Instruction.Create(Brfalse, first), Instruction.Create(Ret),
        }) writer.InsertBefore(first, instruction);

        var description = Add(party, "HSAppearanceDetailText", module.TypeSystem.String, true, module.TypeSystem.String);
        il = description.Body.GetILProcessor();
        var ordinary = Instruction.Create(Ldarg_0);
        il.Emit(Ldsfld, currentParty); il.Emit(Brfalse, ordinary);
        il.Emit(Ldsfld, currentParty); il.Emit(Call, isEnabled); il.Emit(Brfalse, ordinary);
        il.Emit(Ldstr, "Appearance Only"); il.Emit(Ret);
        il.Append(ordinary); il.Emit(Ret);
        var draw = Method(Type("Window.Title.WindowTitleGenderDetails"), "Draw", 0);
        var boostLabel = draw.Body.Instructions.Single(instruction => instruction.Operand is FieldReference field &&
            field.Name == "SlightBoostTo_");
        draw.Body.GetILProcessor().InsertAfter(boostLabel, Instruction.Create(Call, description));
    }

    private static MethodDefinition Add(TypeDefinition owner, string name, TypeReference result, bool isStatic,
        params TypeReference[] parameters)
    {
        var method = new MethodDefinition(name, MethodAttributes.Assembly | MethodAttributes.HideBySig |
            (isStatic ? MethodAttributes.Static : 0), result);
        foreach (var parameter in parameters) method.Parameters.Add(new ParameterDefinition(parameter));
        owner.Methods.Add(method);
        return method;
    }
}
