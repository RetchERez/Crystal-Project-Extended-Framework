using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Grant the former cave-box provisions during successful direct New Game only.
// No field actions, pickup popup, appearance hooks, or load-time replenishment.
internal static class StartingSuppliesPatch
{
    public static void Apply(ModuleDefinition module, MethodDefinition isEnabled)
    {
        TypeDefinition T(string name) => module.GetType("Sang." + name);
        FieldDefinition F(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        MethodDefinition M(TypeDefinition type, string name, int count) =>
            type.Methods.Single(m => m.Name == name && m.Parameters.Count == count);
        var party = isEnabled.DeclaringType;
        var services = T("SangServices");
        var variables = F(party, "EntityVariables");
        var mods = F(party, "Mods");
        var inventory = F(party, "Items");
        var manager = F(services, "SangDataManager");
        var itemRows = F(manager.FieldType.Resolve(), "Items");
        var mappingType = T("PartyData.ModIDMap");
        var itemMap = F(mappingType, "Items");
        var map = T("PartyData.HMods").Methods.Single(m => m.Name == "Map" && m.Parameters.Count == 2 &&
            m.Parameters[1].ParameterType.FullName == "System.Int32&");
        var grant = new MethodDefinition("HSGrantStartingSupplies", MethodAttributes.Assembly | MethodAttributes.HideBySig,
                                         module.TypeSystem.Void);
        party.Methods.Add(grant); grant.Body.InitLocals = true;
        var mapping = new VariableDefinition(mappingType);
        var ids = new[] { new VariableDefinition(module.TypeSystem.Int32), new VariableDefinition(module.TypeSystem.Int32) };
        grant.Body.Variables.Add(mapping);
        foreach (var id in ids) grant.Body.Variables.Add(id);
        var il = grant.Body.GetILProcessor();
        var done = Instruction.Create(Ret);
        var invalid = Instruction.Create(Ldstr, "Hollow Star starting supplies could not resolve their applied item records.");
        il.Emit(Ldarg_0); il.Emit(Call, isEnabled); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_TitleArrival");
        il.Emit(Callvirt, M(variables.FieldType.Resolve(), "GetGlobalFlag", 1)); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_TutorialSuppliesTaken");
        il.Emit(Callvirt, M(variables.FieldType.Resolve(), "GetGlobalFlag", 1)); il.Emit(Brtrue, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, inventory); il.Emit(Brfalse, invalid);
        il.Emit(Ldarg_0); il.Emit(Ldfld, mods); il.Emit(Callvirt, M(mods.FieldType.Resolve(), "GetIDMapsList", 0));
        il.Emit(Ldstr, "c9ae41e4-b58e-4979-a186-5e6bf667e4ac"); il.Emit(Call, M(T("PartyData.HMods"), "GetIDMap", 2));
        il.Emit(Stloc, mapping); il.Emit(Ldloc, mapping); il.Emit(Brfalse, invalid);
        // Resolve and validate both records before either inventory mutation.
        for (var index = 0; index < ids.Length; index++)
        {
            il.Emit(Ldc_I4, 1800 + index); il.Emit(Stloc, ids[index]);
            il.Emit(Ldloc, mapping); il.Emit(Ldfld, itemMap); il.Emit(Ldloc, ids[index]);
            il.Emit(Callvirt, M(itemMap.FieldType.Resolve(), "ContainsOriginalID", 1)); il.Emit(Brfalse, invalid);
            il.Emit(Ldloc, mapping); il.Emit(Ldfld, itemMap); il.Emit(Ldloca, ids[index]); il.Emit(Call, map);
            il.Emit(Ldloc, ids[index]); il.Emit(Ldsfld, manager); il.Emit(Ldfld, itemRows); il.Emit(Ldlen); il.Emit(Conv_I4);
            il.Emit(Bge_Un, invalid);
            il.Emit(Ldsfld, manager); il.Emit(Ldfld, itemRows); il.Emit(Ldloc, ids[index]); il.Emit(Ldelem_Ref);
            il.Emit(Brfalse, invalid);
        }
        foreach (var id in ids)
        {
            il.Emit(Ldarg_0); il.Emit(Ldfld, inventory);
            il.Emit(Ldsfld, manager); il.Emit(Ldfld, itemRows); il.Emit(Ldloc, id); il.Emit(Ldelem_Ref);
            il.Emit(Ldc_I4_2); il.Emit(Callvirt, M(inventory.FieldType.Resolve(), "Add", 2)); il.Emit(Brtrue, invalid);
        }
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_TutorialSuppliesTaken"); il.Emit(Ldc_I4_1);
        il.Emit(Callvirt, M(variables.FieldType.Resolve(), "SetGlobalFlag", 2));
        il.Append(done); il.Append(invalid);
        var exception = new TypeReference("System", "InvalidOperationException", module, module.TypeSystem.CoreLibrary);
        var constructor = new MethodReference(".ctor", module.TypeSystem.Void, exception) { HasThis = true };
        constructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        il.Emit(Newobj, constructor); il.Emit(Throw);

        var finish = M(party, "HSFinishTitleNewGame", 0);
        var success = finish.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "HSResetTitleHeroChoices");
        DirectHeroStartupPatch.Prefix(finish, success, Instruction.Create(Ldarg_0), Instruction.Create(Call, grant));
    }
}
