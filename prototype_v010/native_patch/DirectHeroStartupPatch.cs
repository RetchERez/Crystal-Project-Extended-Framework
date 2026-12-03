using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Navigation only. Native workers, saved-mod selection and error handling remain native.
internal static class DirectHeroStartupPatch
{
    public static void Apply(ModuleDefinition module)
    {
        TypeDefinition T(string name) => module.GetType("Sang." + name);
        FieldDefinition F(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        MethodDefinition M(TypeDefinition type, string name, int count = 0) =>
            type.Methods.Single(m => m.Name == name && m.Parameters.Count == count);
        var party = T("Window.Title.WindowPartySetup");
        var editor = T("Window.Title.WindowMemberSetup");
        var mods = T("Window.Title.WindowModSelect");
        var window = T("Window.WindowBase");
        var mode = M(T("PartyData.Party"), "HSUsesTitleHeroSetup");
        var menu = F(window, "Menu");
        var setSelected = M(menu.FieldType.Resolve(), "set_SelectedIndex", 1);
        var editorField = F(party, "_windowMemberSetup");
        var modsField = F(party, "_windowModSelect");
        var automatic = F(mods, "HSAutomaticCampaign");
        automatic.IsAssembly = true;
        var pending = new FieldDefinition("HSLoadingCampaignHeaders", FieldAttributes.Assembly, module.TypeSystem.Boolean);
        party.Fields.Add(pending);

        var open = new MethodDefinition("HSOpenHeroEditor", MethodAttributes.Assembly, module.TypeSystem.Void);
        party.Methods.Add(open);
        var il = open.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Call, M(party, "RefreshContent"));
        il.Emit(Ldarg_0); il.Emit(Ldfld, menu); il.Emit(Ldc_I4_0); il.Emit(Callvirt, setSelected);
        il.Emit(Ldarg_0); il.Emit(Call, M(party, "Close"));
        il.Emit(Ldarg_0); il.Emit(Ldfld, editorField);
        il.Emit(Ldarg_0); il.Emit(Call, M(window, "HSGetBack"));
        il.Emit(Callvirt, M(window, "SetLink", 1));
        il.Emit(Ldarg_0); il.Emit(Ldfld, editorField); il.Emit(Callvirt, M(window, "Setup")); il.Emit(Ret);

        // Successful Apply used to refresh the Traveler overview and stop there.
        var advance = M(party, "HSAdvanceFromMod");
        advance.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "RefreshContent").Operand = open;
        var back = M(party, "GoBackTo");
        var nativeBack = back.Body.Instructions[0];
        Prefix(back, nativeBack,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, pending), Instruction.Create(Brtrue, nativeBack),
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, nativeBack),
            Instruction.Create(Ldarg_0), Instruction.Create(Call, open), Instruction.Create(Ret));

        var begin = M(party, "HSBeginAutomaticCampaign");
        Prefix(begin, begin.Body.Instructions[0], Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_1), Instruction.Create(Stfld, pending));
        var headersDone = M(party, "OnPopupProgressComplete");
        Prefix(headersDone, headersDone.Body.Instructions[0], Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_0), Instruction.Create(Stfld, pending));
        var partyInput = M(party, "UpdateInput", 1);
        Prefix(partyInput, partyInput.Body.Instructions.Single(i => i.Offset == 0x94),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_1), Instruction.Create(Stfld, pending));

        // Native loading still runs, but neither automatic owner draws a menu.
        var drawParty = M(party, "Draw");
        var nativeDraw = drawParty.Body.Instructions[0];
        var hidden = Instruction.Create(Ret);
        Prefix(drawParty, nativeDraw,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, pending), Instruction.Create(Brtrue, hidden),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, modsField), Instruction.Create(Ldfld, automatic), Instruction.Create(Brtrue, hidden),
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, nativeDraw), hidden);
        var drawMods = M(mods, "Draw");
        nativeDraw = drawMods.Body.Instructions[0];
        Prefix(drawMods, nativeDraw, Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, automatic),
            Instruction.Create(Brfalse, nativeDraw), Instruction.Create(Ret));
        foreach (var helper in new[] { begin, M(mods, "HSSetupAutomaticCampaign", 1) })
        {
            var text = helper.Body.Instructions.Single(i => i.Operand is FieldReference f &&
                (f.Name == "POPUP_MOD_LOAD" || f.Name == "POPUP_MOD_APPLY"));
            // Replace the two-instruction vocabulary read with a plain loading label.
            text.Previous.OpCode = Nop; text.Previous.Operand = null;
            text.OpCode = Ldstr; text.Operand = "Preparing Your Adventure...";
        }

        // Keep explicit Mods available, without adding a fifth hero editor row.
        var manual = new MethodDefinition("HSBeginManualMods", MethodAttributes.Assembly, module.TypeSystem.Void);
        party.Methods.Add(manual); il = manual.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldfld, modsField); il.Emit(Ldc_I4_0); il.Emit(Stfld, F(mods, "HSAutomaticCampaignRequested"));
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_1); il.Emit(Stfld, pending);
        foreach (var instruction in partyInput.Body.Instructions.Where(i => i.Offset >= 0x94 && i.Offset < 0xd4))
        {
            if (instruction.Operand is Instruction || instruction.Operand is VariableDefinition)
                throw new InvalidOperationException("Native manual Mods action changed shape.");
            var copy = Instruction.Create(Nop); copy.OpCode = instruction.OpCode; copy.Operand = instruction.Operand; il.Append(copy);
        }
        il.Emit(Ret);
        var constructor = M(editor, ".ctor");
        Prefix(constructor, constructor.Body.Instructions.Last(), Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_7),
            Instruction.Create(Ldstr, "Mods"), Instruction.Create(Call, M(window, "AddKeyTip", 2)));
        var view = M(editor, "RefreshView");
        Prefix(view, view.Body.Instructions.Last(), Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_7),
            Instruction.Create(Call, mode), Instruction.Create(Call, M(window, "SetKeyTipIsEnabled", 2)));
        var input = M(editor, "UpdateInput", 1);
        var nativeInput = input.Body.Instructions[0];
        var inputs = F(T("Input.InputState"), "Input");
        Prefix(input, nativeInput,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, nativeInput),
            Instruction.Create(Ldarg_1), Instruction.Create(Ldfld, inputs), Instruction.Create(Ldc_I4_7),
            Instruction.Create(Ldelem_U1), Instruction.Create(Brfalse, nativeInput),
            Instruction.Create(Ldarg_0), Instruction.Create(Call, M(editor, "Close")),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, F(editor, "_windowPartySetup")),
            Instruction.Create(Call, manual), Instruction.Create(Ret));
    }

    internal static void Prefix(MethodDefinition method, Instruction anchor, params Instruction[] instructions)
    {
        foreach (var current in method.Body.Instructions.ToArray())
        {
            if (ReferenceEquals(current.Operand, anchor)) current.Operand = instructions[0];
            if (current.Operand is Instruction[] targets)
                for (int i = 0; i < targets.Length; i++) if (ReferenceEquals(targets[i], anchor)) targets[i] = instructions[0];
            current.OpCode = current.OpCode.Code switch
            {
                Code.Br_S => Br, Code.Brtrue_S => Brtrue, Code.Brfalse_S => Brfalse,
                Code.Beq_S => Beq, Code.Bne_Un_S => Bne_Un, Code.Bgt_S => Bgt, Code.Bgt_Un_S => Bgt_Un,
                Code.Bge_S => Bge, Code.Bge_Un_S => Bge_Un, Code.Blt_S => Blt, Code.Blt_Un_S => Blt_Un,
                Code.Ble_S => Ble, Code.Ble_Un_S => Ble_Un, Code.Leave_S => Leave, _ => current.OpCode
            };
        }
        var il = method.Body.GetILProcessor();
        foreach (var instruction in instructions) il.InsertBefore(anchor, instruction);
    }
}
