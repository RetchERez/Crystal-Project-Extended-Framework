using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class TitleHeroSetupPatch
{
    private const int Appearance = 1;
    private const int Name = 2;
    private const int Job = 4;
    private const int Complete = Appearance | Name | Job;

    public static MethodDefinition InstallMode(ModuleDefinition module, MethodDefinition isEnabled)
    {
        var party = isEnabled.DeclaringType;
        var services = module.GetType("Sang.SangServices");
        var activeParty = Field(services, "Party");
        var dataManager = Field(services, "SangDataManager");
        var system = Field(dataManager.FieldType.Resolve(), "System");
        var points = Field(system.FieldType.Resolve(), "TeleportPoints");
        var point = ((ArrayType)points.FieldType).ElementType.Resolve();
        var stringEquals = new MethodReference("Equals", module.TypeSystem.Boolean, module.TypeSystem.String);
        stringEquals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        stringEquals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        var mode = Add(party, "HSUsesTitleHeroSetup", module.TypeSystem.Boolean);
        var il = mode.Body.GetILProcessor();
        var current = Local(mode, party);
        var teleportPoints = Local(mode, points.FieldType);
        var no = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld, activeParty); il.Emit(Stloc, current);
        il.Emit(Ldloc, current); il.Emit(Brfalse, no);
        il.Emit(Ldloc, current); il.Emit(Call, isEnabled); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, dataManager); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, dataManager); il.Emit(Ldfld, system); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, dataManager); il.Emit(Ldfld, system); il.Emit(Ldfld, points); il.Emit(Stloc, teleportPoints);
        il.Emit(Ldloc, teleportPoints); il.Emit(Brfalse, no);
        il.Emit(Ldloc, teleportPoints); il.Emit(Ldlen); il.Emit(Brfalse, no);
        il.Emit(Ldloc, teleportPoints); il.Emit(Ldc_I4_0); il.Emit(Ldelem_Ref); il.Emit(Brfalse, no);
        il.Emit(Ldloc, teleportPoints); il.Emit(Ldc_I4_0); il.Emit(Ldelem_Ref); il.Emit(Ldfld, Field(point, "Name"));
        il.Emit(Ldstr, "Lantern Court"); il.Emit(Call, stringEquals); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);
        return mode;
    }

    public static MethodDefinition Apply(ModuleDefinition module, MethodDefinition mode, MethodDefinition createPlayer,
        MethodDefinition ghostStart, MethodDefinition titleSetup, MethodDefinition advance)
    {
        TypeDefinition Type(string name) => module.GetType("Sang." + name);
        var party = mode.DeclaringType;
        var servicesParty = Field(Type("SangServices"), "Party");
        var members = Field(party, "Members");
        var member = ((ArrayType)members.FieldType).ElementType.Resolve();
        var memberName = Field(member.BaseType.Resolve(), "Name");
        var gender = Field(member, "Gender");
        var job = Field(member, "Job");
        var variables = Field(party, "EntityVariables");
        var setNumber = Method(variables.FieldType.Resolve(), "SetGlobalNumber", 2);
        var setFlag = Method(variables.FieldType.Resolve(), "SetGlobalFlag", 2);
        var integer = module.TypeSystem.Int32;
        var boolean = module.TypeSystem.Boolean;
        var str = module.TypeSystem.String;
        var voidType = module.TypeSystem.Void;
        var mask = new FieldDefinition("HSTitleHeroChoices", FieldAttributes.Assembly, integer);
        party.Fields.Add(mask);

        var partyWindow = titleSetup.DeclaringType;
        var memberWindow = Type("Window.Title.WindowMemberSetup");
        var genderWindow = Type("Window.Title.WindowGenderOptions");
        var classWindow = Type("Window.Title.WindowJobOptions");
        var baseWindow = Type("Window.WindowBase");
        var difficulty = Type("Window.Title.WindowTitleDifficultySelect");
        var itemText = Type("Window.Shared.MenuItemText");
        var itemLabel = Type("Window.Shared.MenuItemLabel");
        var menu = Field(baseWindow, "Menu");
        var menuType = menu.FieldType.Resolve();
        var items = Field(menuType, "Items");
        var getSelected = Method(menuType, "get_SelectedIndex", 0);
        var setSelected = Method(menuType, "set_SelectedIndex", 1);
        var navigateBack = Method(baseWindow, "NavigateBack", 0);
        var setText = Method(itemText, "SetText", 1);
        var trim = new MethodReference("Trim", str, str) { HasThis = true };
        var length = new MethodReference("get_Length", integer, str) { HasThis = true };

        var ready = Add(party, "HSTitleHeroReady", boolean);
        var il = ready.Body.GetILProcessor();
        var no = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld, servicesParty); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, mask); il.Emit(Ldc_I4, Complete); il.Emit(Ceq); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var record = Add(party, "HSConfirmTitleHeroChoice", voidType, member, integer);
        il = record.Body.GetILProcessor();
        var done = Instruction.Create(Ret);
        il.Emit(Call, mode); il.Emit(Brfalse, done);
        LoadLead(il, servicesParty, members);
        il.Emit(Ldarg_0); il.Emit(Bne_Un, done);
        il.Emit(Ldsfld, servicesParty); il.Emit(Dup); il.Emit(Ldfld, mask);
        il.Emit(Ldarg_1); il.Emit(Or); il.Emit(Stfld, mask);
        il.Append(done);

        var reset = Add(party, "HSResetTitleHeroChoices", voidType);
        il = reset.Body.GetILProcessor();
        done = Instruction.Create(Ret);
        il.Emit(Ldsfld, servicesParty); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldc_I4_0); il.Emit(Stfld, mask);
        il.Append(done);
        Insert(titleSetup, titleSetup.Body.Instructions[0], Instruction.Create(Call, reset));
        var stopAdvance = advance.Body.Instructions.Last();
        var legacyAdvance = advance.Body.Instructions[0];
        Insert(advance, legacyAdvance, Instruction.Create(Call, reset),
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, legacyAdvance),
            Instruction.Create(Ldarg_0),
            Instruction.Create(Call, Method(partyWindow, "RefreshContent", 0)),
            Instruction.Create(Br, stopAdvance));

        var capture = Method(memberWindow, "CaptureTextInput", 1);
        var stockCapture = capture.Body.Instructions[0];
        var confirmName = Add(party, "HSConfirmTitleHeroName", boolean, member, str);
        il = confirmName.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        il.Emit(Call, mode); il.Emit(Brfalse, no);
        LoadLead(il, servicesParty, members);
        il.Emit(Ldarg_0); il.Emit(Bne_Un, no);
        il.Emit(Ldarg_1); il.Emit(Brfalse, no);
        il.Emit(Ldarg_1); il.Emit(Callvirt, trim); il.Emit(Starg, confirmName.Parameters[1]);
        il.Emit(Ldarg_1); il.Emit(Callvirt, length); il.Emit(Brfalse, no);
        il.Emit(Ldarg_1); il.Emit(Callvirt, length); il.Emit(Ldc_I4, PlayerRosterPatch.MaxNameLength); il.Emit(Bgt, no);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Stfld, memberName);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, Name); il.Emit(Call, record);
        il.Emit(Ldc_I4_1); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var nameDone = Instruction.Create(Ret);
        var sound = (MethodReference)capture.Body.Instructions.First(i => i.Operand is MethodReference method && method.Name == "PlayEffect").Operand;
        Insert(capture, stockCapture,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, stockCapture),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(memberWindow, "_member")),
            Instruction.Create(Ldarg_1), Instruction.Create(Call, confirmName), Instruction.Create(Brfalse, nameDone),
            Instruction.Create(Ldc_I4_7), Instruction.Create(Call, sound), nameDone);

        void ConfirmOnSelection(TypeDefinition window, string setter, int choice)
        {
            var input = Method(window, "UpdateInput", 1);
            var after = input.Body.Instructions.Single(i => i.Operand is MethodReference method && method.Name == setter).Next;
            Insert(input, after, Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(window, "_member")),
                Instruction.Create(Ldc_I4, choice), Instruction.Create(Call, record));
        }
        ConfirmOnSelection(genderWindow, "SetGender", Appearance);
        ConfirmOnSelection(classWindow, "SetJob", Job);

        // The standard name-control layout stays intact and gets the roster's length limit.
        var memberInput = Method(memberWindow, "UpdateInput", 1);
        var textWindow = Type("Window.Shared.WindowTextInput");
        var maxChars = Field(textWindow, "_maxChars");
        maxChars.IsAssembly = true;
        var afterText = memberInput.Body.Instructions.Single(i => i.Operand is MethodReference method &&
            method.DeclaringType.FullName == textWindow.FullName && method.Name == "Setup").Next;
        Insert(memberInput, afterText,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, afterText),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(memberWindow, "_windowTextInput")),
            Instruction.Create(Ldc_I4, PlayerRosterPatch.MaxNameLength),
            Instruction.Create(Stfld, maxChars));
        var nameDefault = memberInput.Body.Instructions.Single(i => i.OpCode == Ldfld && i.Operand == memberName);
        var nameForEntry = Add(party, "HSTitleHeroNameForEntry", str, str);
        il = nameForEntry.Body.GetILProcessor();
        var stockName = Instruction.Create(Ldarg_0);
        il.Emit(Call, mode); il.Emit(Brfalse, stockName);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, mask); il.Emit(Ldc_I4, Name); il.Emit(And); il.Emit(Brtrue, stockName);
        il.Emit(Ldstr, ""); il.Emit(Ret);
        il.Append(stockName); il.Emit(Ret);
        Insert(memberInput, nameDefault.Next, Instruction.Create(Call, nameForEntry));
        var summaryDraw = Method(Type("Window.Title.WindowTitleMemberSummary"), "Draw", 0);
        var summaryName = summaryDraw.Body.Instructions.Single(i => i.OpCode == Ldfld && i.Operand == memberName);
        Insert(summaryDraw, summaryName.Next, Instruction.Create(Call, nameForEntry));


        // Both menus name the next required choice or offer a way into the game.
        var focus = Add(party, "HSTitleNextHeroField", integer);
        il = focus.Body.GetILProcessor();
        foreach (var (flag, index) in new[] { (Name, 0), (Job, 1), (Appearance, 2) })
        {
            var next = Instruction.Create(Nop);
            il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, mask); il.Emit(Ldc_I4, flag); il.Emit(And); il.Emit(Brtrue, next);
            il.Emit(Ldc_I4, index); il.Emit(Ret); il.Append(next);
        }
        il.Emit(Ldc_I4_3); il.Emit(Ret);

        var refreshParty = Method(partyWindow, "RefreshContent", 0);
        var okField = Field(partyWindow, "_okMenuItem");
        var okLoad = refreshParty.Body.Instructions.Single(i => i.OpCode == Ldfld && i.Operand == okField);
        var addOk = okLoad.Previous.Previous.Previous.Previous;
        // The original loop's condition has an empty evaluation stack.
        var loop = refreshParty.Body.Instructions.Single(i => i.Offset == 0x0094);
        var memberLabels = Field(partyWindow, "_memberMenuItems");
        var getLabel = (MethodReference)refreshParty.Body.Instructions.First(i => i.Operand is MethodReference method &&
            method.Name == "get_Item" && method.DeclaringType.FullName == memberLabels.FieldType.FullName).Operand;
        var addItem = (MethodReference)refreshParty.Body.Instructions.First(i => i.Operand is MethodReference method &&
            method.Name == "Add" && method.DeclaringType.FullName == items.FieldType.FullName).Operand;
        var continueLabel = Add(party, "HSTitleContinueLabel", str);
        il = continueLabel.Body.GetILProcessor();
        var createLabel = Instruction.Create(Ldstr, "Create Hero");
        il.Emit(Call, ready); il.Emit(Brfalse, createLabel);
        il.Emit(Ldstr, "Start Game"); il.Emit(Ret);
        il.Append(createLabel); il.Emit(Ret);
        var vocab = Type("SangData.CVocab");
        var general = Field(vocab, "G");
        var nativeOk = Field(general.FieldType.Resolve(), "OK");
        var nativeMemberZero = Field(general.FieldType.Resolve(), "Member0");
        // Retarget branch(s) entering the limit and header assignment, including the legacy skip.
        Insert(refreshParty, loop,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, loop),
            Instruction.Create(Ldloc_1), Instruction.Create(Ldc_I4_0), Instruction.Create(Bgt, addOk));
        var stockLabel = Instruction.Create(Ldsfld, general);
        var setLabel = Instruction.Create(Callvirt, setText);
        var vanillaMemberLabel = Instruction.Create(Ldsfld, general);
        var applyMemberLabel = Instruction.Create(Callvirt, Method(itemLabel, "SetLabel", 1));
        Insert(refreshParty, addOk,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, memberLabels), Instruction.Create(Ldc_I4_0),
            Instruction.Create(Callvirt, getLabel),
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, vanillaMemberLabel),
            Instruction.Create(Ldstr, "Traveler"), Instruction.Create(Br, applyMemberLabel),
            vanillaMemberLabel, Instruction.Create(Ldfld, nativeMemberZero), applyMemberLabel,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, okField), Instruction.Create(Castclass, itemText),
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, stockLabel),
            Instruction.Create(Call, continueLabel), Instruction.Create(Br, setLabel),
            stockLabel, Instruction.Create(Ldfld, nativeOk), setLabel);

        var partyInput = Method(partyWindow, "UpdateInput", 1);
        var openEditor = partyInput.Body.Instructions.Single(i => i.Offset == 0x005c);
        var openDifficulty = partyInput.Body.Instructions.Single(i => i.Offset == 0x001d);
        Insert(partyInput, openDifficulty,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, openDifficulty),
            Instruction.Create(Call, ready), Instruction.Create(Brtrue, openDifficulty),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, menu), Instruction.Create(Ldc_I4_0), Instruction.Create(Callvirt, setSelected),
            Instruction.Create(Br, openEditor));

        var heroLabel = Add(party, "HSTitleHeroHeading", str, str);
        il = heroLabel.Body.GetILProcessor();
        var other = Instruction.Create(Ldarg_0);
        il.Emit(Call, mode); il.Emit(Brfalse, other);
        il.Emit(Ldstr, "Create Your Hero"); il.Emit(Ret); il.Append(other); il.Emit(Ret);
        var titleDraw = Method(partyWindow, "Draw", 0);
        var heading = titleDraw.Body.Instructions.Single(i => i.Operand is FieldReference field && field.Name == "PartySetup");
        Insert(titleDraw, heading.Next, Instruction.Create(Call, heroLabel));

        var genderLabel = Add(party, "HSTitleAppearanceName", str, gender.FieldType);
        il = genderLabel.Body.GetILProcessor();
        var otherGender = Instruction.Create(Ldarg_0);
        var feminine = Instruction.Create(Ldstr, "Heroine");
        il.Emit(Call, mode); il.Emit(Brfalse, otherGender);
        il.Emit(Ldarg_0); il.Emit(Ldfld, Field(gender.FieldType.Resolve(), "ID")); il.Emit(Brtrue, feminine);
        il.Emit(Ldstr, "Hero"); il.Emit(Ret); il.Append(feminine); il.Emit(Ret);
        il.Append(otherGender); il.Emit(Ldfld, Field(gender.FieldType.Resolve(), "Name")); il.Emit(Ret);
        var memberRefresh = Method(memberWindow, "RefreshContent", 0);
        foreach (var display in new[] { memberRefresh, Method(Type("Window.Shared.MenuItemGender"), "Draw", 3) })
        {
            var loadName = display.Body.Instructions.Single(i => i.Operand is FieldReference field &&
                field.DeclaringType.FullName == gender.FieldType.FullName && field.Name == "Name");
            loadName.OpCode = Call;
            loadName.Operand = genderLabel;
        }

        var chosenText = Add(party, "HSTitleChosenText", str, str, integer);
        il = chosenText.Body.GetILProcessor();
        var showChosen = Instruction.Create(Ldarg_0);
        il.Emit(Call, mode); il.Emit(Brfalse, showChosen);
        il.Emit(Ldsfld, servicesParty); il.Emit(Ldfld, mask); il.Emit(Ldarg_1); il.Emit(And); il.Emit(Brtrue, showChosen);
        il.Emit(Ldstr, ""); il.Emit(Ret); il.Append(showChosen); il.Emit(Ret);
        var fieldTextSetters = memberRefresh.Body.Instructions.Where(i => i.Operand is MethodReference m &&
            m.DeclaringType.FullName == itemText.FullName && m.Name == "SetText").ToArray();
        if (fieldTextSetters.Length != 3) throw new InvalidOperationException("Hero editor field layout changed.");
        for (int index = 0; index < fieldTextSetters.Length; index++)
            Insert(memberRefresh, fieldTextSetters[index], Instruction.Create(Ldc_I4, new[]{Name,Job,Appearance}[index]),
                Instruction.Create(Call, chosenText));

        var memberItemsEnd = memberRefresh.Body.Instructions.Last();
        var getItem = (MethodReference)memberRefresh.Body.Instructions.First(i => i.Operand is MethodReference method && method.Name == "get_Item").Operand;
        var getLabelItem = (MethodReference)memberRefresh.Body.Instructions.First(i => i.Operand is GenericInstanceMethod method &&
            method.Name == "GetMenuItem" && method.GenericArguments[0].FullName == itemLabel.FullName).Operand;
        var flashable = Type("Window.Shared.MenuItemFlashable");
        var removeAt = new MethodReference("RemoveAt", voidType, items.FieldType) { HasThis = true };
        removeAt.Parameters.Add(new ParameterDefinition(integer));
        var count = new MethodReference("get_Count", integer, items.FieldType) { HasThis = true };
        var itemTextCtor = itemText.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 1 &&
            m.Parameters[0].ParameterType.FullName == str.FullName);
        var setupLabels = Add(memberWindow, "HSRefreshHeroEditor", voidType, false);
        il = setupLabels.Body.GetILProcessor();
        done = Instruction.Create(Ret);
        var remove = Instruction.Create(Ldarg_0);
        var vanilla = Instruction.Create(Ldarg_0);
        var appearanceText = Field(general.FieldType.Resolve(), "Gender");
        var jobText = Field(general.FieldType.Resolve(), "Job");
        var setHeight = Method(baseWindow, "SetHeight", 1);
        setHeight.IsAssembly = true;
        void Label(int index, FieldDefinition stock, string title, bool campaign)
        {
            il.Emit(Ldarg_0); il.Emit(Ldfld, menu); il.Emit(Ldfld, items); il.Emit(Ldc_I4, index);
            il.Emit(Callvirt, getItem); il.Emit(Castclass, flashable); il.Emit(Callvirt, getLabelItem);
            if (campaign) il.Emit(Ldstr, title);
            else { il.Emit(Ldsfld, general); il.Emit(Ldfld, stock); }
            il.Emit(Callvirt, Method(itemLabel, "SetLabel", 1));
        }
        il.Emit(Call, mode); il.Emit(Brfalse, vanilla);
        Label(2, appearanceText, "Appearance", true);
        Label(1, jobText, "Class", true);
        il.Emit(Ldarg_0); il.Emit(Ldfld, menu); il.Emit(Ldc_I4_4); il.Emit(Stfld, Field(menuType, "LinesCount"));
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_4); il.Emit(Call, setHeight);
        var updateAction = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldfld, menu); il.Emit(Ldfld, items); il.Emit(Callvirt, count); il.Emit(Ldc_I4_3);
        il.Emit(Bne_Un, updateAction);
        il.Emit(Ldarg_0); il.Emit(Ldfld, menu); il.Emit(Ldfld, items); il.Emit(Ldstr, "Start Game");
        il.Emit(Newobj, itemTextCtor); il.Emit(Callvirt, addItem);
        il.Append(updateAction); il.Emit(Ldfld, menu); il.Emit(Ldfld, items); il.Emit(Ldc_I4_3);
        il.Emit(Callvirt, getItem); il.Emit(Castclass, itemText); il.Emit(Ldstr, "Start Game"); il.Emit(Callvirt, setText);
        il.Emit(Ldarg_0); il.Emit(Ldfld, menu); il.Emit(Call, focus); il.Emit(Callvirt, setSelected); il.Emit(Ret);
        il.Append(vanilla); il.Emit(Ldfld, menu); il.Emit(Ldfld, items); il.Emit(Callvirt, count); il.Emit(Ldc_I4_3);
        il.Emit(Ble, done);
        il.Append(remove); il.Emit(Ldfld, menu); il.Emit(Ldfld, items); il.Emit(Ldc_I4_3); il.Emit(Callvirt, removeAt);
        Label(2, appearanceText, "", false);
        Label(1, jobText, "", false);
        il.Emit(Ldarg_0); il.Emit(Ldfld, menu); il.Emit(Ldc_I4_3); il.Emit(Stfld, Field(menuType, "LinesCount"));
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_3); il.Emit(Call, setHeight);
        il.Append(done);
        Insert(memberRefresh, memberItemsEnd, Instruction.Create(Ldarg_0), Instruction.Create(Call, setupLabels));

        var startFromEditor = Add(memberWindow, "HSStartFromHeroEditor", voidType, false);
        var partyWindowField = Field(memberWindow, "_windowPartySetup");
        var difficultyField = Field(partyWindow, "_windowTitleDifficultySelect");
        difficultyField.IsAssembly = true;
        var selectedDifficulty = Local(startFromEditor, difficulty);
        il = startFromEditor.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldfld, partyWindowField); il.Emit(Ldfld, difficultyField); il.Emit(Stloc, selectedDifficulty);
        il.Emit(Ldarg_0); il.Emit(Callvirt, Method(baseWindow, "Close", 0));
        il.Emit(Ldloc, selectedDifficulty); il.Emit(Ldarg_0); il.Emit(Callvirt, Method(baseWindow, "SetLink", 1));
        il.Emit(Ldloc, selectedDifficulty); il.Emit(Callvirt, Method(baseWindow, "Setup", 0));
        il.Emit(Ldc_I4_1); il.Emit(Call, sound); il.Emit(Ret);

        var selectedAction = memberInput.Body.Instructions.Single(i => i.Offset == 0x000d);
        var stockInput = memberInput.Body.Instructions.Single(i => i.Offset == 0x013f);
        var chooseMissing = Instruction.Create(Ldarg_0);
        Insert(memberInput, selectedAction,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, selectedAction),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, menu), Instruction.Create(Callvirt, getSelected),
            Instruction.Create(Ldc_I4_3), Instruction.Create(Bne_Un, selectedAction),
            Instruction.Create(Call, ready), Instruction.Create(Brfalse, chooseMissing),
            Instruction.Create(Ldarg_0), Instruction.Create(Call, startFromEditor), Instruction.Create(Ret),
            chooseMissing, Instruction.Create(Ldfld, menu), Instruction.Create(Call, focus), Instruction.Create(Callvirt, setSelected),
            Instruction.Create(Br, selectedAction));
        var prevInput = memberInput.Body.Instructions.Single(i => i.Offset == 0x00ef);
        Insert(memberInput, prevInput, Instruction.Create(Call, mode), Instruction.Create(Brtrue, stockInput));

        var memberView = Method(memberWindow, "RefreshView", 0);
        var keyTip = Method(baseWindow, "SetKeyTipIsEnabled", 2);
        foreach (int key in new[] { 2, 3 })
            Insert(memberView, memberView.Body.Instructions.Last(), Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4, key),
                Instruction.Create(Call, mode), Instruction.Create(Ldc_I4_0), Instruction.Create(Ceq), Instruction.Create(Call, keyTip));

        var difficultyInput = Method(difficulty, "UpdateInput", 1);
        var newGame = difficultyInput.Body.Instructions.Single(i => i.Operand is MethodReference method && method.Name == "SetupNewGame");
        var startGame = newGame.Previous;
        Insert(difficultyInput, startGame,
            Instruction.Create(Call, mode), Instruction.Create(Brfalse, startGame),
            Instruction.Create(Call, ready), Instruction.Create(Brtrue, startGame),
            Instruction.Create(Ldarg_0), Instruction.Create(Call, navigateBack), Instruction.Create(Ret));

        var finish = Add(party, "HSFinishTitleNewGame", voidType, false);
        var lead = Local(finish, member);
        var selectedName = Local(finish, str);
        var selectedGender = Local(finish, integer);
        var selectedJob = Local(finish, integer);
        il = finish.Body.GetILProcessor();
        var legacy = Instruction.Create(Ldarg_0);
        var failed = Instruction.Create(Ldstr, "Hollow Star could not start with the confirmed title character.");
        il.Emit(Call, mode); il.Emit(Brfalse, legacy);
        il.Emit(Call, ready); il.Emit(Brfalse, failed);
        il.Emit(Ldarg_0); il.Emit(Ldfld, members); il.Emit(Ldc_I4_0); il.Emit(Ldelem_Ref); il.Emit(Stloc, lead);
        il.Emit(Ldloc, lead); il.Emit(Ldfld, memberName); il.Emit(Stloc, selectedName);
        il.Emit(Ldloc, lead); il.Emit(Ldfld, gender); il.Emit(Ldfld, Field(gender.FieldType.Resolve(), "ID")); il.Emit(Stloc, selectedGender);
        il.Emit(Ldloc, lead); il.Emit(Ldfld, job); il.Emit(Ldfld, Field(job.FieldType.Resolve(), "ID")); il.Emit(Stloc, selectedJob);
        il.Emit(Ldarg_0); il.Emit(Call, ghostStart);
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_PlayerGender"); il.Emit(Ldloc, selectedGender); il.Emit(Callvirt, setNumber);
        il.Emit(Ldarg_0); il.Emit(Ldloc, selectedJob); il.Emit(Ldloc, selectedName); il.Emit(Call, createPlayer); il.Emit(Brfalse, failed);
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_PlayerNamed"); il.Emit(Ldc_I4_1); il.Emit(Callvirt, setFlag);
        il.Emit(Ldarg_0); il.Emit(Ldfld, variables); il.Emit(Ldstr, "HS_TitleArrival"); il.Emit(Ldc_I4_1); il.Emit(Callvirt, setFlag);
        il.Emit(Call, reset); il.Emit(Ret);
        il.Append(legacy); il.Emit(Call, ghostStart); il.Emit(Ret);
        il.Append(failed);
        var exceptionType = new TypeReference("System", "InvalidOperationException", module, module.TypeSystem.CoreLibrary);
        var exceptionCtor = new MethodReference(".ctor", voidType, exceptionType) { HasThis = true };
        exceptionCtor.Parameters.Add(new ParameterDefinition(str));
        il.Emit(Newobj, exceptionCtor);
        il.Emit(Throw);
        return finish;
    }

    private static void LoadLead(ILProcessor il, FieldDefinition party, FieldDefinition members)
    {
        il.Emit(Ldsfld, party); il.Emit(Ldfld, members); il.Emit(Ldc_I4_0); il.Emit(Ldelem_Ref);
    }

    private static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
    private static MethodDefinition Method(TypeDefinition type, string name, int count) =>
        type.Methods.Single(method => method.Name == name && method.Parameters.Count == count);

    private static MethodDefinition Add(TypeDefinition owner, string name, TypeReference result, params TypeReference[] arguments) =>
        Add(owner, name, result, true, arguments);

    private static MethodDefinition Add(TypeDefinition owner, string name, TypeReference result, bool isStatic, params TypeReference[] arguments)
    {
        var method = new MethodDefinition(name, MethodAttributes.Assembly | MethodAttributes.HideBySig |
            (isStatic ? MethodAttributes.Static : 0), result);
        foreach (var type in arguments) method.Parameters.Add(new ParameterDefinition(type));
        owner.Methods.Add(method);
        return method;
    }

    private static VariableDefinition Local(MethodDefinition method, TypeReference type)
    {
        var local = new VariableDefinition(type);
        method.Body.Variables.Add(local);
        method.Body.InitLocals = true;
        return local;
    }

    private static void Insert(MethodDefinition method, Instruction anchor, params Instruction[] instructions)
    {
        var original = method.Body.Instructions.ToArray();
        foreach (var instruction in original)
        {
            if (ReferenceEquals(instruction.Operand, anchor)) instruction.Operand = instructions[0];
            else if (instruction.Operand is Instruction[] targets)
                for (int index = 0; index < targets.Length; index++)
                    if (ReferenceEquals(targets[index], anchor)) targets[index] = instructions[0];
            instruction.OpCode = instruction.OpCode.Code switch
            {
                Code.Br_S => Br, Code.Brfalse_S => Brfalse, Code.Brtrue_S => Brtrue,
                Code.Beq_S => Beq, Code.Bne_Un_S => Bne_Un, Code.Bge_S => Bge, Code.Bge_Un_S => Bge_Un,
                Code.Bgt_S => Bgt, Code.Bgt_Un_S => Bgt_Un, Code.Ble_S => Ble, Code.Ble_Un_S => Ble_Un,
                Code.Blt_S => Blt, Code.Blt_Un_S => Blt_Un, Code.Leave_S => Leave, _ => instruction.OpCode,
            };
        }
        var il = method.Body.GetILProcessor();
        foreach (var instruction in instructions) il.InsertBefore(anchor, instruction);
    }
}
