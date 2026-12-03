using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class PlayerRosterPatch
{
    internal const int PlayerId = 24;
    internal const int RosterSize = PlayerId + 1;
    internal const int MaxNameLength = 16;

    internal static MethodDefinition Apply(ModuleDefinition module, MethodDefinition isEnabled,
        MethodDefinition setup, MethodDefinition ensureStartingLevel, MethodDefinition recover,
        FieldDefinition bank, FieldDefinition recruited, FieldDefinition active, FieldDefinition origin,
        FieldDefinition leader, FieldDefinition members, FieldDefinition present, FieldDefinition partyService)
    {
        var party = isEnabled.DeclaringType;
        var member = ((ArrayType)bank.FieldType).ElementType.Resolve();
        var set = new MethodDefinition("HSCreatePlayer", MethodAttributes.Public | MethodAttributes.HideBySig,
            module.TypeSystem.Boolean);
        set.Parameters.Add(new ParameterDefinition("jobId", ParameterAttributes.None, module.TypeSystem.Int32));
        set.Parameters.Add(new ParameterDefinition("name", ParameterAttributes.None, module.TypeSystem.String));
        var hero = new VariableDefinition(member);
        var nullableJob = new VariableDefinition(setup.Parameters[4].ParameterType);
        set.Body.Variables.Add(hero);
        set.Body.Variables.Add(nullableJob);
        set.Body.InitLocals = true;
        party.Methods.Add(set);

        var trim = new MethodReference("Trim", module.TypeSystem.String, module.TypeSystem.String) { HasThis = true };
        var length = new MethodReference("get_Length", module.TypeSystem.Int32, module.TypeSystem.String) { HasThis = true };
        var variables = party.Fields.Single(f => f.Name == "EntityVariables");
        var setFlag = variables.FieldType.Resolve().Methods.Single(m => m.Name == "SetGlobalFlag");
        var getNumber = variables.FieldType.Resolve().Methods.Single(m => m.Name == "GetGlobalNumber");
        var il = set.Body.GetILProcessor();
        var reject = Instruction.Create(Ldc_I4_0);

        il.Emit(Ldsfld, partyService); il.Emit(Ldarg_0); il.Emit(Bne_Un, reject);
        il.Emit(Ldarg_0); il.Emit(Call, isEnabled); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, origin); il.Emit(Ldc_I4_M1); il.Emit(Bne_Un, reject);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4, PlayerId); il.Emit(Bge_Un, reject);
        il.Emit(Ldarg_2); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_2); il.Emit(Callvirt, trim); il.Emit(Starg, set.Parameters[1]);
        il.Emit(Ldarg_2); il.Emit(Callvirt, length); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_2); il.Emit(Callvirt, length); il.Emit(Ldc_I4, MaxNameLength); il.Emit(Bgt, reject);
        foreach (var (field, count) in new[] { (bank, RosterSize), (recruited, RosterSize), (active, 4), (members, 4) })
        {
            il.Emit(Ldarg_0); il.Emit(Ldfld, field); il.Emit(Brfalse, reject);
            il.Emit(Ldarg_0); il.Emit(Ldfld, field); il.Emit(Ldlen); il.Emit(Conv_I4);
            il.Emit(Ldc_I4, count); il.Emit(Bne_Un, reject);
        }
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Ldc_I4, PlayerId); il.Emit(Ldelem_Ref); il.Emit(Brtrue, reject);
        il.Emit(Newobj, member.Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0));
        il.Emit(Stloc, hero);
        il.Emit(Ldloca, nullableJob); il.Emit(Initobj, nullableJob.VariableType);
        il.Emit(Ldloc, hero); il.Emit(Ldc_I4_0);
        il.Emit(Ldarg_2);
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_PlayerGender");
        il.Emit(Callvirt, getNumber); il.Emit(Ldc_I4_1); il.Emit(Ceq);
        il.Emit(Ldarg_1); il.Emit(Ldloc, nullableJob); il.Emit(Callvirt, setup);
        il.Emit(Ldloc, hero); il.Emit(Call, ensureStartingLevel);
        il.Emit(Ldloc, hero); il.Emit(Callvirt, recover);
        il.Emit(Ldloc, hero); il.Emit(Ldc_I4_1); il.Emit(Stfld, present);

        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Ldc_I4, PlayerId); il.Emit(Ldloc, hero); il.Emit(Stelem_Ref);
        il.Emit(Ldarg_0); il.Emit(Ldfld, recruited); il.Emit(Ldc_I4, PlayerId); il.Emit(Ldc_I4_1); il.Emit(Stelem_I1);
        il.Emit(Ldarg_0); il.Emit(Ldfld, members); il.Emit(Ldc_I4_0); il.Emit(Ldloc, hero); il.Emit(Stelem_Ref);
        il.Emit(Ldarg_0); il.Emit(Ldfld, active); il.Emit(Ldc_I4_0); il.Emit(Ldc_I4, PlayerId); il.Emit(Stelem_I4);
        foreach (var field in new[] { origin, leader })
        {
            il.Emit(Ldarg_0); il.Emit(Ldc_I4, PlayerId); il.Emit(Stfld, field);
        }
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_OriginCommitted"); il.Emit(Ldc_I4_1);
        il.Emit(Callvirt, setFlag);
        il.Emit(Ldc_I4_1); il.Emit(Ret);
        il.Append(reject); il.Emit(Ret);

        var identify = new MethodDefinition("HSIsPlayerMember",
            MethodAttributes.Assembly | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
        identify.Parameters.Add(new ParameterDefinition("member", ParameterAttributes.None, member));
        party.Methods.Add(identify);
        il = identify.Body.GetILProcessor();
        reject = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldarg_1); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, origin); il.Emit(Ldc_I4, PlayerId); il.Emit(Bne_Un, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Brfalse, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4, RosterSize);
        il.Emit(Bne_Un, reject);
        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Ldc_I4, PlayerId); il.Emit(Ldelem_Ref); il.Emit(Ldarg_1);
        il.Emit(Ceq); il.Emit(Ret);
        il.Append(reject); il.Emit(Ret);

        return set;
    }
}
