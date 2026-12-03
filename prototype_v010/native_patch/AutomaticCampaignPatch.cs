using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Keep the native background loading, locale synchronization and error popups.
// Only the private Hollow Star executable selects the campaign automatically.
internal static class AutomaticCampaignPatch
{
    public static void Apply(ModuleDefinition module)
    {
        var partyWindow = module.GetType("Sang.Window.Title.WindowPartySetup");
        var modWindow = module.GetType("Sang.Window.Title.WindowModSelect");
        var header = module.GetType("Sang.SangData.SangModHeader");
        var selected = modWindow.Fields.Single(f => f.Name == "_selectedMods");
        var list = selected.FieldType;
        MethodReference ListMethod(string name, TypeReference result, params TypeReference[] args)
        {
            var method = new MethodReference(name, result, list) { HasThis = true };
            foreach (var arg in args) method.Parameters.Add(new ParameterDefinition(arg));
            return method;
        }
        var genericItem = list.Resolve().GenericParameters[0];
        var ctor = ListMethod(".ctor", module.TypeSystem.Void);
        var add = ListMethod("Add", module.TypeSystem.Void, genericItem);
        var get = ListMethod("get_Item", genericItem, module.TypeSystem.Int32);
        var count = ListMethod("get_Count", module.TypeSystem.Int32);
        var equals = new MethodReference("Equals", module.TypeSystem.Boolean, module.TypeSystem.String);
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        var exception = new TypeReference("System", "InvalidOperationException", module, module.TypeSystem.CoreLibrary);
        var exceptionCtor = new MethodReference(".ctor", module.TypeSystem.Void, exception) { HasThis = true };
        exceptionCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));

        var choose = new MethodDefinition("HSSelectAutomaticCampaign", MethodAttributes.Assembly | MethodAttributes.Static,
            list);
        choose.Parameters.Add(new ParameterDefinition(list));
        modWindow.Methods.Add(choose);
        choose.Body.InitLocals = true;
        var index = new VariableDefinition(module.TypeSystem.Int32);
        var row = new VariableDefinition(header);
        var result = new VariableDefinition(list);
        choose.Body.Variables.Add(index); choose.Body.Variables.Add(row); choose.Body.Variables.Add(result);
        var il = choose.Body.GetILProcessor();
        var loop = Instruction.Create(Ldarg_0);
        var test = Instruction.Create(Ldloc, index);
        var next = Instruction.Create(Ldloc, index);
        il.Emit(Newobj, ctor); il.Emit(Stloc, result);
        il.Emit(Ldc_I4_0); il.Emit(Stloc, index); il.Emit(Br, test);
        il.Append(loop); il.Emit(Ldloc, index); il.Emit(Callvirt, get); il.Emit(Stloc, row);
        il.Emit(Ldloc, row); il.Emit(Brfalse, next);
        il.Emit(Ldloc, row); il.Emit(Ldfld, header.Fields.Single(f => f.Name == "ID"));
        il.Emit(Ldstr, "c9ae41e4-b58e-4979-a186-5e6bf667e4ac"); il.Emit(Call, equals); il.Emit(Brfalse, next);
        il.Emit(Ldloc, result); il.Emit(Ldloc, row); il.Emit(Callvirt, add); il.Emit(Ldloc, result); il.Emit(Ret);
        il.Append(next); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, index);
        il.Append(test); il.Emit(Ldarg_0); il.Emit(Callvirt, count); il.Emit(Blt, loop);
        il.Emit(Ldstr, "Hollow Star campaign data is missing. Please repair your Hollow Star installation.");
        il.Emit(Newobj, exceptionCtor); il.Emit(Throw);

        var automatic = new FieldDefinition("HSAutomaticCampaign", FieldAttributes.Private, module.TypeSystem.Boolean);
        modWindow.Fields.Add(automatic);
        // The header callback is shared by New Game and the manual Mods key.
        // Only the initial New Game request may bypass the checkbox menu.
        var requested = new FieldDefinition("HSAutomaticCampaignRequested", FieldAttributes.Assembly, module.TypeSystem.Boolean);
        modWindow.Fields.Add(requested);
        var refresh = modWindow.Methods.Single(m => m.Name == "RefreshSelectedMods");
        il = refresh.Body.GetILProcessor();
        var original = refresh.Body.Instructions[0];
        foreach (var instruction in new[] { Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, automatic),
            Instruction.Create(Brfalse, original), Instruction.Create(Ret) }) il.InsertBefore(original, instruction);

        var setup = modWindow.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 1);
        var savedSetup = modWindow.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 2);
        il = savedSetup.Body.GetILProcessor();
        original = savedSetup.Body.Instructions[0];
        foreach (var instruction in new[] { Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_0),
            Instruction.Create(Stfld, automatic), Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_0),
            Instruction.Create(Stfld, requested) }) il.InsertBefore(original, instruction);
        var autoSetup = new MethodDefinition("HSSetupAutomaticCampaign", MethodAttributes.Assembly, module.TypeSystem.Void);
        autoSetup.Parameters.Add(new ParameterDefinition(list));
        modWindow.Methods.Add(autoSetup);
        il = autoSetup.Body.GetILProcessor();
        // Prepare native Apply rows without activating the checkbox window or
        // its separately drawn details child. Full Setup remains manual-only.
        il.Emit(Ldarg_0); il.Emit(Call, modWindow.Methods.Single(m => m.Name == "RefreshWidth"));
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, modWindow.Fields.Single(f => f.Name == "_isDirty"));
        il.Emit(Ldarg_0); il.Emit(Ldnull); il.Emit(Stfld, modWindow.Fields.Single(f => f.Name == "_saveDataHeader"));
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Call, modWindow.Methods.Single(m => m.Name == "RefreshContent" && m.Parameters.Count == 1));
        il.Emit(Ldarg_0); il.Emit(Ldfld, modWindow.Fields.Single(f => f.Name == "_windowModDetails"));
        il.Emit(Callvirt, module.GetType("Sang.Window.WindowBase").Methods.Single(m => m.Name == "Close" && m.Parameters.Count == 0));
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Call, choose); il.Emit(Stfld, selected);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_1); il.Emit(Stfld, automatic);
        // Exact native Apply action, including its progress popup and worker.
        var input = modWindow.Methods.Single(m => m.Name == "UpdateInput");
        CopyStraight(input, autoSetup, 0x617, 0x664);
        il.Emit(Ret);
        var complete = modWindow.Methods.Single(m => m.Name == "OnPopupProgressComplete");
        il = complete.Body.GetILProcessor(); original = complete.Body.Instructions[0];
        foreach (var instruction in new[] { Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_0),
            Instruction.Create(Stfld, automatic) }) il.InsertBefore(original, instruction);

        var begin = new MethodDefinition("HSBeginAutomaticCampaign", MethodAttributes.Assembly, module.TypeSystem.Void);
        partyWindow.Methods.Add(begin);
        var modWindowField = partyWindow.Fields.Single(f => f.Name == "_windowModSelect");
        il = begin.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldfld, modWindowField); il.Emit(Ldc_I4_1); il.Emit(Stfld, requested);
        // Exact native Mods header-loading action, bypassing the checkbox menu.
        var partyInput = partyWindow.Methods.Single(m => m.Name == "UpdateInput");
        CopyStraight(partyInput, begin, 0x94, 0xd4);
        begin.Body.GetILProcessor().Emit(Ret);
        // A manual request also cancels a stale request left by a failed load.
        var manualLoad = partyInput.Body.Instructions.Single(i => i.Offset == 0x94);
        il = partyInput.Body.GetILProcessor();
        foreach (var instruction in new[] { Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, modWindowField),
            Instruction.Create(Ldc_I4_0), Instruction.Create(Stfld, requested) }) il.InsertBefore(manualLoad, instruction);

        var dispatch = new MethodDefinition("HSSetupLoadedCampaignHeaders", MethodAttributes.Assembly, module.TypeSystem.Void);
        dispatch.Parameters.Add(new ParameterDefinition(list));
        modWindow.Methods.Add(dispatch);
        il = dispatch.Body.GetILProcessor();
        var manual = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldfld, requested); il.Emit(Brfalse, manual);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, requested);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Call, autoSetup); il.Emit(Ret);
        il.Append(manual); il.Emit(Ldarg_1); il.Emit(Call, setup); il.Emit(Ret);
        var titleSetup = partyWindow.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 0);
        titleSetup.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "HSAdvanceFromMod").Operand = begin;
        var headersComplete = partyWindow.Methods.Single(m => m.Name == "OnPopupProgressComplete");
        headersComplete.Body.Instructions.Single(i => i.Operand is MethodReference m && m.FullName == setup.FullName).Operand = dispatch;
    }

    private static void CopyStraight(MethodDefinition source, MethodDefinition destination, int from, int until)
    {
        var il = destination.Body.GetILProcessor();
        foreach (var item in source.Body.Instructions.Where(i => i.Offset >= from && i.Offset < until))
        {
            var copy = Instruction.Create(Nop);
            copy.OpCode = item.OpCode; copy.Operand = item.Operand;
            if (copy.Operand is Instruction || copy.Operand is VariableDefinition)
                throw new InvalidOperationException($"Automatic startup native action changed shape: {source.FullName} {item}");
            il.Append(copy);
        }
    }
}
