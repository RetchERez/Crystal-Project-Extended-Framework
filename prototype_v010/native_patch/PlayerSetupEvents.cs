using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class PlayerSetupEvents
{
    private const string RequestName = "HS_PlayerRequestName";
    private const string PlayerNamed = "HS_PlayerNamed";
    private const string OriginCommitted = "HS_OriginCommitted";
    private const string ClassPrefix = "HS_PlayerClass_";
    private const int MaxNameChars = 16;

    public static void Apply(ModuleDefinition module, MethodDefinition isEnabled,
        MethodDefinition createPlayer, MethodDefinition switchPlayerJob)
    {
        var party = isEnabled.DeclaringType;
        var service = module.GetType("Sang.SangServices");
        var entityAction = module.GetType("Sang.Field.EntityAction.EntityAction");
        var textWindow = module.GetType("Sang.Window.Shared.WindowTextInput");
        var windowBase = textWindow.BaseType.Resolve();
        var sceneField = module.GetType("Sang.Scene.SceneField");
        var sceneBase = sceneField.BaseType.Resolve();
        var sceneManager = Field(service, "SceneManager");
        var windowManager = Field(sceneBase, "WindowManager");
        var getScene = Method(sceneManager.FieldType.Resolve(), "GetScene", 1);
        var getWindow = Method(windowManager.FieldType.Resolve(), "GetWindow", 1);
        var state = Field(windowBase, "State");
        var hidden = Convert.ToInt32(Field(state.FieldType.Resolve(), "Hidden").Constant);
        var setupWindow = Method(textWindow, "Setup", 4);
        var closeWindow = Method(windowBase, "Close", 0);
        var setLink = Method(windowBase, "SetLink", 1);
        var activeParty = Field(service, "Party");
        var entityVariables = Field(party, "EntityVariables");
        var variablesType = entityVariables.FieldType.Resolve();
        var getFlag = Method(variablesType, "GetGlobalFlag", 1);
        var setFlag = Method(variablesType, "SetGlobalFlag", 2);
        var isWaiting = Field(entityAction, "_isWaiting");
        var waitType = Field(entityAction, "_waitType");
        var waitAction = Convert.ToInt32(Field(waitType.FieldType.Resolve(), "WaitAction").Constant);
        var str = module.TypeSystem.String;
        var integer = module.TypeSystem.Int32;
        var boolean = module.TypeSystem.Boolean;
        var voidType = module.TypeSystem.Void;
        var stringComparison = new TypeReference("System", "StringComparison", module, module.TypeSystem.CoreLibrary, true);
        var stringEquals = new MethodReference("Equals", boolean, str);
        stringEquals.Parameters.Add(new ParameterDefinition(str));
        stringEquals.Parameters.Add(new ParameterDefinition(str));
        var startsWith = new MethodReference("StartsWith", boolean, str) { HasThis = true };
        startsWith.Parameters.Add(new ParameterDefinition(str));
        startsWith.Parameters.Add(new ParameterDefinition(stringComparison));
        var stringLength = new MethodReference("get_Length", integer, str) { HasThis = true };
        var stringChar = new MethodReference("get_Chars", module.TypeSystem.Char, str) { HasThis = true };
        stringChar.Parameters.Add(new ParameterDefinition(integer));
        var trim = new MethodReference("Trim", str, str) { HasThis = true };

        var pending = new FieldDefinition("HSPendingPlayerName", FieldAttributes.Public, str);
        var json = Field(party, "History").CustomAttributes.Single(a => a.AttributeType.Name == "JsonPropertyAttribute");
        pending.CustomAttributes.Add(new CustomAttribute(module.ImportReference(json.Constructor)));
        party.Fields.Add(pending);
        var owner = new FieldDefinition("HSPlayerNameOwner", FieldAttributes.Assembly, party);
        textWindow.Fields.Add(owner);
        var namingWindow = new FieldDefinition("HSPlayerNameWindow", FieldAttributes.Private, textWindow);
        entityAction.Fields.Add(namingWindow);

        // Use the stock keyboard/controller window without a return menu. In this
        // mode NavigateBack closes the window without reopening a parent menu.
        var open = AddMethod(textWindow, "HSOpenPlayerName", voidType, false, party);
        var noGender = Local(open, setupWindow.Parameters[3].ParameterType);
        var il = open.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldnull); il.Emit(Call, setLink);
        il.Emit(Ldloca, noGender); il.Emit(Initobj, noGender.VariableType);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldfld, pending);
        il.Emit(Ldc_I4, 200); il.Emit(Ldc_I4_1); il.Emit(Ldloc, noGender); il.Emit(Call, setupWindow);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, MaxNameChars); il.Emit(Stfld, Field(textWindow, "_maxChars"));
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Stfld, owner); il.Emit(Ret);
        InsertBefore(setupWindow, setupWindow.Body.Instructions[0],
            Instruction.Create(Ldarg_0), Instruction.Create(Ldnull), Instruction.Create(Stfld, owner));

        // The stock popup converges here after either input method confirms a
        // nonblank name. Ordinary rename and text dialogs use the stock callback.
        var capture = AddMethod(textWindow, "HSCapturePlayerName", boolean, false, str);
        var capturedOwner = Local(capture, party);
        var capturedVariables = Local(capture, variablesType);
        il = capture.Body.GetILProcessor();
        var notOurs = Instruction.Create(Ldc_I4_0);
        var handled = Instruction.Create(Ldc_I4_1);
        il.Emit(Ldarg_0); il.Emit(Ldfld, owner); il.Emit(Stloc, capturedOwner);
        il.Emit(Ldloc, capturedOwner); il.Emit(Brfalse, notOurs);
        il.Emit(Ldarg_0); il.Emit(Ldnull); il.Emit(Stfld, owner);
        il.Emit(Ldloc, capturedOwner); il.Emit(Ldsfld, activeParty); il.Emit(Bne_Un, handled);
        il.Emit(Ldloc, capturedOwner); il.Emit(Call, isEnabled); il.Emit(Brfalse, handled);
        il.Emit(Ldloc, capturedOwner); il.Emit(Ldfld, entityVariables); il.Emit(Stloc, capturedVariables);
        il.Emit(Ldloc, capturedVariables); il.Emit(Brfalse, handled);
        il.Emit(Ldloc, capturedVariables); il.Emit(Ldstr, OriginCommitted); il.Emit(Callvirt, getFlag); il.Emit(Brtrue, handled);
        il.Emit(Ldarg_1); il.Emit(Brfalse, handled);
        il.Emit(Ldarg_1); il.Emit(Callvirt, trim); il.Emit(Starg, capture.Parameters[0]);
        il.Emit(Ldarg_1); il.Emit(Callvirt, stringLength); il.Emit(Brfalse, handled);
        il.Emit(Ldarg_1); il.Emit(Callvirt, stringLength); il.Emit(Ldc_I4, MaxNameChars); il.Emit(Bgt, handled);
        il.Emit(Ldloc, capturedOwner); il.Emit(Ldarg_1); il.Emit(Stfld, pending);
        il.Emit(Ldloc, capturedVariables); il.Emit(Ldstr, PlayerNamed); il.Emit(Ldc_I4_1); il.Emit(Callvirt, setFlag);
        il.Append(handled); il.Emit(Ret);
        il.Append(notOurs); il.Emit(Ret);

        var update = Method(textWindow, "UpdateInput", 1);
        var stockCapture = update.Body.Instructions.Single(i => i.Operand is MethodReference m &&
            m.DeclaringType.FullName == "Sang.Window.ITextInputCapturer" && m.Name == "CaptureTextInput");
        var stockLink = stockCapture.Previous.Previous.Previous;
        var close = stockCapture.Next;
        if (stockLink.Operand is not MethodReference link || link.Name != "GetLinkBack" ||
            stockLink.Previous.OpCode != Ldarg_0 || stockCapture.Previous.OpCode != Ldloc_1 ||
            close.OpCode != Ldarg_0 || close.Next.Operand is not MethodReference navigate || navigate.Name != "NavigateBack")
            throw new InvalidOperationException("Stock text-entry confirmation path differs");
        InsertBefore(update, stockLink.Previous, Instruction.Create(Ldarg_0), Instruction.Create(Ldloc_1),
            Instruction.Create(Call, capture), Instruction.Create(Brtrue, close));
        WidenBranches(update);

        var cancel = AddMethod(textWindow, "HSCancelPlayerName", voidType, false);
        il = cancel.Body.GetILProcessor();
        var finishClose = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldnull); il.Emit(Stfld, owner);
        il.Emit(Ldarg_0); il.Emit(Ldfld, Field(textWindow, "_isTextInputMode")); il.Emit(Brfalse, finishClose);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_1); il.Emit(Stfld, Field(textWindow, "_flagStopTextInputMode"));
        il.Append(finishClose); il.Emit(Callvirt, closeWindow); il.Emit(Ret);

        var poll = AddMethod(entityAction, "HSWaitForPlayerName", boolean, false);
        var pollWindow = Local(poll, textWindow);
        il = poll.Body.GetILProcessor();
        var foreignWait = Instruction.Create(Ldc_I4_0);
        var stillOurs = Instruction.Create(Ldc_I4_1);
        il.Emit(Ldarg_0); il.Emit(Ldfld, namingWindow); il.Emit(Stloc, pollWindow);
        il.Emit(Ldloc, pollWindow); il.Emit(Brfalse, foreignWait);
        il.Emit(Ldloc, pollWindow); il.Emit(Ldfld, state); il.Emit(Ldc_I4, hidden); il.Emit(Bgt, stillOurs);
        il.Emit(Ldloc, pollWindow); il.Emit(Ldnull); il.Emit(Stfld, owner);
        il.Emit(Ldarg_0); il.Emit(Ldnull); il.Emit(Stfld, namingWindow);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, isWaiting);
        il.Append(stillOurs); il.Emit(Ret);
        il.Append(foreignWait); il.Emit(Ret);
        var processWait = Method(entityAction, "ProcessWait", 0);
        var stockWait = processWait.Body.Instructions[0];
        InsertBefore(processWait, stockWait, Instruction.Create(Ldarg_0), Instruction.Create(Call, poll),
            Instruction.Create(Brfalse, stockWait), Instruction.Create(Ret));

        // Entity actions are pooled. A canceled page releases its window and
        // does not leave a reference to the just-interrupted player on reuse.
        var dispose = Method(entityAction, "Dispose", 0);
        var stockDispose = dispose.Body.Instructions[0];
        InsertBefore(dispose, stockDispose,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, namingWindow), Instruction.Create(Brfalse, stockDispose),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, namingWindow), Instruction.Create(Call, cancel),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldnull), Instruction.Create(Stfld, namingWindow));

        var decode = AddMethod(entityAction, "HSClassFromFlag", integer, true, str);
        var tens = Local(decode, integer);
        var ones = Local(decode, integer);
        il = decode.Body.GetILProcessor();
        var invalid = Instruction.Create(Ldc_I4_M1);
        il.Emit(Ldarg_0); il.Emit(Brfalse, invalid);
        il.Emit(Ldarg_0); il.Emit(Callvirt, stringLength); il.Emit(Ldc_I4, ClassPrefix.Length + 2); il.Emit(Bne_Un, invalid);
        il.Emit(Ldarg_0); il.Emit(Ldstr, ClassPrefix); il.Emit(Ldc_I4_4); il.Emit(Callvirt, startsWith); il.Emit(Brfalse, invalid);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, ClassPrefix.Length); il.Emit(Callvirt, stringChar);
        il.Emit(Ldc_I4, (int)'0'); il.Emit(Sub); il.Emit(Stloc, tens);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, ClassPrefix.Length + 1); il.Emit(Callvirt, stringChar);
        il.Emit(Ldc_I4, (int)'0'); il.Emit(Sub); il.Emit(Stloc, ones);
        il.Emit(Ldloc, tens); il.Emit(Ldc_I4_2); il.Emit(Bgt_Un, invalid);
        il.Emit(Ldloc, ones); il.Emit(Ldc_I4, 9); il.Emit(Bgt_Un, invalid);
        il.Emit(Ldloc, tens); il.Emit(Ldc_I4, 10); il.Emit(Mul); il.Emit(Ldloc, ones); il.Emit(Add); il.Emit(Stloc, ones);
        il.Emit(Ldloc, ones); il.Emit(Ldc_I4, 24); il.Emit(Bge, invalid);
        il.Emit(Ldloc, ones); il.Emit(Ret);
        il.Append(invalid); il.Emit(Ret);

        var marker = AddMethod(entityAction, "HSHandlePlayerSetupFlag", voidType, true,
            variablesType, str, boolean, entityAction);
        var current = Local(marker, party);
        var job = Local(marker, integer);
        var fieldScene = Local(marker, sceneField);
        var window = Local(marker, textWindow);
        il = marker.Body.GetILProcessor();
        var unhandled = Instruction.Create(Ldarg_0);
        var classMarker = Instruction.Create(Ldarg_1);
        var selectJob = Instruction.Create(Ldloc, current);
        var done = Instruction.Create(Ret);
        il.Emit(Ldarg_2); il.Emit(Brfalse, unhandled);
        il.Emit(Ldsfld, activeParty); il.Emit(Stloc, current);
        il.Emit(Ldloc, current); il.Emit(Brfalse, unhandled);
        il.Emit(Ldloc, current); il.Emit(Call, isEnabled); il.Emit(Brfalse, unhandled);
        il.Emit(Ldloc, current); il.Emit(Ldfld, entityVariables); il.Emit(Ldarg_0); il.Emit(Bne_Un, unhandled);
        il.Emit(Ldarg_1); il.Emit(Ldstr, RequestName); il.Emit(Call, stringEquals); il.Emit(Brfalse, classMarker);
        il.Emit(Ldarg_0); il.Emit(Ldstr, OriginCommitted); il.Emit(Callvirt, getFlag); il.Emit(Brtrue, done);
        il.Emit(Ldsfld, sceneManager); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, sceneManager); il.Emit(Ldstr, "SceneField"); il.Emit(Callvirt, getScene);
        il.Emit(Isinst, sceneField); il.Emit(Stloc, fieldScene);
        il.Emit(Ldloc, fieldScene); il.Emit(Brfalse, done);
        il.Emit(Ldloc, fieldScene); il.Emit(Ldfld, windowManager); il.Emit(Brfalse, done);
        il.Emit(Ldloc, fieldScene); il.Emit(Ldfld, windowManager); il.Emit(Ldstr, "WindowTextInput");
        il.Emit(Callvirt, getWindow); il.Emit(Isinst, textWindow); il.Emit(Stloc, window);
        il.Emit(Ldloc, window); il.Emit(Brfalse, done);
        il.Emit(Ldloc, window); il.Emit(Ldfld, state); il.Emit(Ldc_I4, hidden); il.Emit(Bgt, done);
        il.Emit(Ldloc, window); il.Emit(Ldloc, current); il.Emit(Call, open);
        il.Emit(Ldarg_3); il.Emit(Ldloc, window); il.Emit(Stfld, namingWindow);
        il.Emit(Ldarg_3); il.Emit(Ldc_I4, waitAction); il.Emit(Stfld, waitType);
        il.Emit(Ldarg_3); il.Emit(Ldc_I4_1); il.Emit(Stfld, isWaiting); il.Emit(Ret);

        il.Append(classMarker); il.Emit(Call, decode); il.Emit(Stloc, job);
        il.Emit(Ldloc, job); il.Emit(Ldc_I4_0); il.Emit(Blt, unhandled);
        il.Emit(Ldarg_0); il.Emit(Ldstr, OriginCommitted); il.Emit(Callvirt, getFlag); il.Emit(Brtrue, selectJob);
        il.Emit(Ldarg_0); il.Emit(Ldstr, PlayerNamed); il.Emit(Callvirt, getFlag); il.Emit(Brfalse, done);
        il.Emit(Ldloc, current); il.Emit(Ldfld, pending); il.Emit(Brfalse, done);
        il.Emit(Ldloc, current); il.Emit(Ldloc, job); il.Emit(Ldloc, current); il.Emit(Ldfld, pending);
        il.Emit(Call, createPlayer); il.Emit(Brfalse, done);
        il.Emit(Ldloc, current); il.Emit(Ldnull); il.Emit(Stfld, pending); il.Emit(Ret);
        il.Append(selectJob); il.Emit(Ldloc, job); il.Emit(Call, switchPlayerJob); il.Emit(Pop); il.Emit(Ret);
        il.Append(unhandled); il.Emit(Ldarg_1); il.Emit(Ldarg_2); il.Emit(Callvirt, setFlag);
        il.Append(done);

        // Reuse the interpreter's resolved value and actual variable scope.
        // The extra argument preserves the executing entity page across the popup.
        var interpret = Method(entityAction, "InterpretNpcActionStep", 1);
        var assignment = interpret.Body.Instructions.Single(i => i.Operand is MethodReference m &&
            m.DeclaringType.FullName == variablesType.FullName && m.Name == setFlag.Name);
        InsertBefore(interpret, assignment, Instruction.Create(Ldarg_0));
        assignment.OpCode = Call;
        assignment.Operand = marker;
        WidenBranches(interpret);
    }

    private static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);

    private static MethodDefinition Method(TypeDefinition type, string name, int parameters) =>
        type.Methods.Single(m => m.Name == name && m.Parameters.Count == parameters);

    private static MethodDefinition AddMethod(TypeDefinition type, string name, TypeReference result,
        bool isStatic, params TypeReference[] arguments)
    {
        var attributes = MethodAttributes.Assembly | MethodAttributes.HideBySig;
        if (isStatic) attributes |= MethodAttributes.Static;
        var method = new MethodDefinition(name, attributes, result);
        foreach (var argument in arguments) method.Parameters.Add(new ParameterDefinition(argument));
        method.Body.InitLocals = true;
        type.Methods.Add(method);
        return method;
    }

    private static VariableDefinition Local(MethodDefinition method, TypeReference type)
    {
        var local = new VariableDefinition(type);
        method.Body.Variables.Add(local);
        return local;
    }

    private static void InsertBefore(MethodDefinition method, Instruction anchor, params Instruction[] inserted)
    {
        foreach (var original in method.Body.Instructions)
        {
            if (ReferenceEquals(original.Operand, anchor)) original.Operand = inserted[0];
            else if (original.Operand is Instruction[] targets)
                for (int i = 0; i < targets.Length; i++)
                    if (ReferenceEquals(targets[i], anchor)) targets[i] = inserted[0];
        }
        var il = method.Body.GetILProcessor();
        foreach (var instruction in inserted) il.InsertBefore(anchor, instruction);
    }

    private static void WidenBranches(MethodDefinition method)
    {
        foreach (var instruction in method.Body.Instructions)
            instruction.OpCode = instruction.OpCode.Code switch
            {
                Code.Br_S => Br, Code.Brfalse_S => Brfalse, Code.Brtrue_S => Brtrue,
                Code.Beq_S => Beq, Code.Bne_Un_S => Bne_Un,
                Code.Bge_S => Bge, Code.Bge_Un_S => Bge_Un, Code.Bgt_S => Bgt, Code.Bgt_Un_S => Bgt_Un,
                Code.Ble_S => Ble, Code.Ble_Un_S => Ble_Un, Code.Blt_S => Blt, Code.Blt_Un_S => Blt_Un,
                Code.Leave_S => Leave, _ => instruction.OpCode,
            };
    }
}
