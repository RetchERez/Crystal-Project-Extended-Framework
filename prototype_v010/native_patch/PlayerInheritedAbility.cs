using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class PlayerInheritedAbility
{
    public static void Apply(ModuleDefinition module, MethodDefinition isEnabled, MethodDefinition isPlayerMember)
    {
        TypeDefinition Type(string name) => module.GetType("Sang." + name)
            ?? throw new InvalidOperationException($"Missing native type {name}");
        var party = isEnabled.DeclaringType;
        var member = Type("Battle.BattlerMember");
        var ability = Type("SangData.SangAbility");
        var node = Type("SangData.SangJobLearnNode");
        var job = Type("SangData.SangJob");
        var services = Type("SangServices");
        var partyService = Field(services, "Party");
        var managerService = Field(services, "SangDataManager");
        var jobs = Field(managerService.FieldType.Resolve(), "Jobs");
        var abilities = Field(managerService.FieldType.Resolve(), "Abilities");
        var learned = Field(member, "LearnedAbilities");
        var currentJob = Field(member, "Job");
        var jobId = Field(job, "ID");
        var abilityId = Field(ability, "ID");
        var tree = Field(job, "LearnTree");
        var nodeType = Field(node, "NodeType");
        var nodeId = Field(node, "DataID");
        var treeAbility = Convert.ToInt32(Field(nodeType.FieldType.Resolve(), "Ability").Constant);
        var treePassive = Convert.ToInt32(Field(nodeType.FieldType.Resolve(), "Passive").Constant);
        var learnedValue = Convert.ToInt32(Field(((ArrayType)learned.FieldType).ElementType.Resolve(), "Learned").Constant);
        var abilityHelpers = Type("SangData.HAbility");
        var containsTag = Method(abilityHelpers, "ContainsTag", 2);
        var tagType = containsTag.Parameters[1].ParameterType.Resolve();
        var loadout = Method(member.BaseType.Resolve(), "CanUseAbility_Loadout", 1);
        var randomizer = Field(services, "Randomizer");
        var redirect = Method(randomizer.FieldType.Resolve(), "GetAbilityJobRedirect", 1);
        var boolean = module.TypeSystem.Boolean;
        var integer = module.TypeSystem.Int32;
        var text = module.TypeSystem.String;
        var voidType = module.TypeSystem.Void;
        var comparison = new TypeReference("System", "StringComparison", module, module.TypeSystem.CoreLibrary, true);
        var startsWith = Framework(text, "StartsWith", boolean, true, text, comparison);
        var concat = Framework(text, "Concat", text, false, text, text, text);

        // ID 0 is the basic attack, which can never occupy the inherited slot.
        // Using it for an empty slot also gives old saves the correct default.
        var slotAbility = AddSavedField("HSInheritedAbilityId");
        var slotJob = AddSavedField("HSInheritedAbilityJobId");
        FieldDefinition AddSavedField(string name)
        {
            var field = new FieldDefinition(name, FieldAttributes.Public, integer);
            var attribute = learned.CustomAttributes.Single(a => a.AttributeType.Name == "JsonPropertyAttribute");
            field.CustomAttributes.Add(new CustomAttribute(module.ImportReference(attribute.Constructor)));
            member.Fields.Add(field);
            return field;
        }

        var campaign = AddMethod(member, "HSUsesInheritedAbilityRules", boolean, true);
        var il = campaign.Body.GetILProcessor();
        var no = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld, partyService); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, partyService); il.Emit(Callvirt, isEnabled); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var isPlayer = AddMethod(member, "HSCanEditInheritedAbility", boolean, false);
        il = isPlayer.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        il.Emit(Call, campaign); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, partyService); il.Emit(Ldarg_0); il.Emit(Callvirt, isPlayerMember); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var redirectId = AddMethod(member, "HSResolveTreeAbilityId", integer, true, integer);
        il = redirectId.Body.GetILProcessor();
        var nativeId = Instruction.Create(Ldarg_0);
        il.Emit(Ldsfld, randomizer); il.Emit(Brfalse, nativeId);
        il.Emit(Ldsfld, randomizer); il.Emit(Ldarg_0); il.Emit(Callvirt, redirect); il.Emit(Ret);
        il.Append(nativeId); il.Emit(Ret);

        var teaches = AddMethod(member, "HSJobTeachesAbility", boolean, true, job, integer);
        var columns = Local(teaches, tree.FieldType);
        var column = Local(teaches, ((ArrayType)tree.FieldType).ElementType);
        var x = Local(teaches, integer);
        var y = Local(teaches, integer);
        var entry = Local(teaches, node);
        il = teaches.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        var outerBody = Instruction.Create(Ldloc, columns);
        var outerTest = Instruction.Create(Ldloc, x);
        var outerNext = Instruction.Create(Ldloc, x);
        var innerBody = Instruction.Create(Ldloc, column);
        var innerTest = Instruction.Create(Ldloc, y);
        var innerNext = Instruction.Create(Ldloc, y);
        il.Emit(Ldarg_0); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, tree); il.Emit(Stloc, columns);
        il.Emit(Ldloc, columns); il.Emit(Brfalse, no); il.Emit(Br, outerTest);
        il.Append(outerBody); il.Emit(Ldloc, x); il.Emit(Ldelem_Ref); il.Emit(Stloc, column);
        il.Emit(Ldloc, column); il.Emit(Brfalse, outerNext);
        il.Emit(Ldc_I4_0); il.Emit(Stloc, y); il.Emit(Br, innerTest);
        il.Append(innerBody); il.Emit(Ldloc, y); il.Emit(Ldelem_Any, node); il.Emit(Stloc, entry);
        il.Emit(Ldloca, entry); il.Emit(Ldfld, nodeType); il.Emit(Ldc_I4, treeAbility); il.Emit(Bne_Un, innerNext);
        il.Emit(Ldloca, entry); il.Emit(Ldfld, nodeId); il.Emit(Call, redirectId);
        il.Emit(Ldarg_1); il.Emit(Bne_Un, innerNext); il.Emit(Ldc_I4_1); il.Emit(Ret);
        il.Append(innerNext); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, y);
        il.Append(innerTest); il.Emit(Ldloc, column); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, innerBody);
        il.Append(outerNext); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, x);
        il.Append(outerTest); il.Emit(Ldloc, columns); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, outerBody);
        il.Append(no); il.Emit(Ret);

        var supportedJob = AddMethod(member, "HSGetInheritedSourceJob", job, true, integer);
        var jobTable = Local(supportedJob, jobs.FieldType);
        il = supportedJob.Body.GetILProcessor();
        var none = Instruction.Create(Ldnull);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, 24); il.Emit(Bge_Un, none);
        il.Emit(Ldsfld, managerService); il.Emit(Brfalse, none);
        il.Emit(Ldsfld, managerService); il.Emit(Ldfld, jobs); il.Emit(Stloc, jobTable);
        il.Emit(Ldloc, jobTable); il.Emit(Brfalse, none);
        il.Emit(Ldarg_0); il.Emit(Ldloc, jobTable); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Bge_Un, none);
        il.Emit(Ldloc, jobTable); il.Emit(Ldarg_0); il.Emit(Ldelem_Ref); il.Emit(Ret);
        il.Append(none); il.Emit(Ret);

        var candidate = AddMethod(member, "HSGetBorrowableAbility", ability, false, job, integer);
        var primary = Local(candidate, job);
        var states = Local(candidate, learned.FieldType);
        var abilityTable = Local(candidate, abilities.FieldType);
        var row = Local(candidate, ability);
        il = candidate.Body.GetILProcessor();
        none = Instruction.Create(Ldnull);
        var checkTags = Instruction.Create(Nop);
        il.Emit(Ldarg_0); il.Emit(Call, isPlayer); il.Emit(Brfalse, none);
        il.Emit(Ldarg_1); il.Emit(Brfalse, none);
        il.Emit(Ldarg_1); il.Emit(Ldfld, jobId); il.Emit(Call, supportedJob); il.Emit(Ldarg_1); il.Emit(Bne_Un, none);
        il.Emit(Ldarg_2); il.Emit(Ldc_I4_0); il.Emit(Ble, none);
        il.Emit(Ldarg_0); il.Emit(Ldfld, currentJob); il.Emit(Stloc, primary);
        il.Emit(Ldloc, primary); il.Emit(Brfalse, none);
        il.Emit(Ldloc, primary); il.Emit(Ldarg_1); il.Emit(Beq, none);
        il.Emit(Ldarg_0); il.Emit(Ldfld, learned); il.Emit(Stloc, states);
        il.Emit(Ldloc, states); il.Emit(Brfalse, none);
        il.Emit(Ldarg_2); il.Emit(Ldloc, states); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Bge_Un, none);
        il.Emit(Ldloc, states); il.Emit(Ldarg_2); il.Emit(Ldelem_I4); il.Emit(Ldc_I4, learnedValue); il.Emit(Bne_Un, none);
        il.Emit(Ldarg_1); il.Emit(Ldarg_2); il.Emit(Call, teaches); il.Emit(Brfalse, none);
        il.Emit(Ldloc, primary); il.Emit(Ldarg_2); il.Emit(Call, teaches); il.Emit(Brtrue, none);
        il.Emit(Ldsfld, managerService); il.Emit(Ldfld, abilities); il.Emit(Stloc, abilityTable);
        il.Emit(Ldloc, abilityTable); il.Emit(Brfalse, none);
        il.Emit(Ldarg_2); il.Emit(Ldloc, abilityTable); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Bge_Un, none);
        il.Emit(Ldloc, abilityTable); il.Emit(Ldarg_2); il.Emit(Ldelem_Ref); il.Emit(Stloc, row);
        il.Emit(Ldloc, row); il.Emit(Brfalse, none);
        il.Emit(Ldloc, row); il.Emit(Ldfld, abilityId); il.Emit(Ldarg_2); il.Emit(Bne_Un, none);
        foreach (var restricted in new[] { "BattleDisabled", "IsBasic" })
        {
            il.Emit(Ldloc, row); il.Emit(Ldfld, Field(ability, restricted)); il.Emit(Brtrue, none);
        }
        var comments = Field(ability, "Comments");
        il.Emit(Ldloc, row); il.Emit(Ldfld, comments); il.Emit(Brfalse, checkTags);
        il.Emit(Ldloc, row); il.Emit(Ldfld, comments); il.Emit(Ldstr, "THS_UNITE|");
        il.Emit(Ldc_I4, (int)StringComparison.Ordinal); il.Emit(Callvirt, startsWith); il.Emit(Brtrue, none);
        il.Append(checkTags);
        il.Emit(Ldloc, row); il.Emit(Ldfld, Field(ability, "AbilityMods")); il.Emit(Brfalse, none);
        il.Emit(Ldloc, row); il.Emit(Ldfld, Field(ability, "EnabledWeaponTypes")); il.Emit(Brfalse, none);
        foreach (var restriction in new[] { "JobRequired", "SubJobRequired", "ResetSubJob", "SetSubJob",
                                            "MimicLastSeenAbility", "MimicLastTargetedByAbility" })
        {
            il.Emit(Ldloc, row); il.Emit(Ldc_I4, Convert.ToInt32(Field(tagType, restriction).Constant));
            il.Emit(Call, containsTag); il.Emit(Brtrue, none);
        }
        il.Emit(Ldarg_0); il.Emit(Ldloc, row); il.Emit(Call, loadout); il.Emit(Brfalse, none);
        il.Emit(Ldloc, row); il.Emit(Ret);
        il.Append(none); il.Emit(Ret);

        var equip = AddMethod(member, "HSEquipInheritedAbility", integer, false, job, integer);
        il = equip.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        var replacement = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Call, isPlayer); il.Emit(Brfalse, no);
        il.Emit(Ldarg_1); il.Emit(Brfalse, no);
        il.Emit(Ldarg_2); il.Emit(Ldc_I4_0); il.Emit(Ble, no);
        il.Emit(Ldarg_2); il.Emit(Ldarg_0); il.Emit(Ldfld, slotAbility); il.Emit(Bne_Un, replacement);
        il.Emit(Ldarg_1); il.Emit(Ldfld, jobId); il.Emit(Ldarg_0); il.Emit(Ldfld, slotJob); il.Emit(Bne_Un, replacement);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, slotAbility);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, slotJob);
        il.Emit(Ldc_I4_2); il.Emit(Ret);
        il.Append(replacement); il.Emit(Ldarg_1); il.Emit(Ldarg_2); il.Emit(Call, candidate); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldfld, jobId); il.Emit(Stfld, slotJob);
        il.Emit(Ldarg_0); il.Emit(Ldarg_2); il.Emit(Stfld, slotAbility);
        il.Emit(Ldc_I4_1); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        const int DervishId = 11;
        const int QuakesandId = 132;
        var originalQuakesand = new FieldDefinition("HSOriginalQuakesand", FieldAttributes.Assembly, ability);
        var inheritedQuakesand = new FieldDefinition("HSInheritedQuakesandRecord", FieldAttributes.Private, ability);
        ability.Fields.Add(originalQuakesand);
        member.Fields.Add(inheritedQuakesand);

        // Keep the real ability and source IDs on the saved member. Only the returned battle
        // record uses the reduced powers, and all other fields retain the native donor data.
        var makeQuakesand = AddMethod(ability, "HSCloneInheritedQuakesand", ability, false);
        var clone = Local(makeQuakesand, ability);
        var memberwiseClone = Framework(module.TypeSystem.Object, "MemberwiseClone", module.TypeSystem.Object, true);
        var basePower = Field(ability, "BasePower");
        var scalingPower = Field(ability, "ScalingPower");
        var nullablePower = (GenericInstanceType)scalingPower.FieldType;
        var scalingCtor = Framework(nullablePower, ".ctor", voidType, true, nullablePower.ElementType.GenericParameters[0]);
        il = makeQuakesand.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Call, memberwiseClone); il.Emit(Castclass, ability); il.Emit(Stloc, clone);
        il.Emit(Ldloc, clone); il.Emit(Ldarg_0); il.Emit(Stfld, originalQuakesand);
        il.Emit(Ldloc, clone); il.Emit(Ldc_I4, 205); il.Emit(Stfld, basePower);
        il.Emit(Ldloc, clone); il.Emit(Ldc_I4, 148); il.Emit(Newobj, scalingCtor); il.Emit(Stfld, scalingPower);
        il.Emit(Ldloc, clone); il.Emit(Ret);

        var equipped = AddMethod(member, "HSGetInheritedAbility", ability, false);
        var ordinary = Local(equipped, ability);
        var cached = Local(equipped, ability);
        il = equipped.Body.GetILProcessor();
        none = Instruction.Create(Ldnull);
        var normal = Instruction.Create(Ldloc, ordinary);
        var replace = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldfld, slotAbility); il.Emit(Brfalse, none);
        il.Emit(Ldarg_0); il.Emit(Ldarg_0); il.Emit(Ldfld, slotJob); il.Emit(Call, supportedJob);
        il.Emit(Ldarg_0); il.Emit(Ldfld, slotAbility); il.Emit(Call, candidate); il.Emit(Stloc, ordinary);
        il.Emit(Ldloc, ordinary); il.Emit(Brfalse, none);
        il.Emit(Ldarg_0); il.Emit(Ldfld, slotJob); il.Emit(Ldc_I4, DervishId); il.Emit(Bne_Un, normal);
        il.Emit(Ldloc, ordinary); il.Emit(Ldfld, abilityId); il.Emit(Ldc_I4, QuakesandId); il.Emit(Bne_Un, normal);
        il.Emit(Ldarg_0); il.Emit(Ldfld, inheritedQuakesand); il.Emit(Stloc, cached);
        il.Emit(Ldloc, cached); il.Emit(Brfalse, replace);
        il.Emit(Ldloc, cached); il.Emit(Ldfld, originalQuakesand); il.Emit(Ldloc, ordinary);
        il.Emit(Bne_Un, replace);
        il.Emit(Ldloc, cached); il.Emit(Ret);
        il.Append(replace); il.Emit(Ldloc, ordinary); il.Emit(Call, makeQuakesand); il.Emit(Stfld, inheritedQuakesand);
        il.Emit(Ldarg_0); il.Emit(Ldfld, inheritedQuakesand); il.Emit(Ret);
        il.Append(normal); il.Emit(Ret);
        il.Append(none); il.Emit(Ret);

        // Native Mimic can replay another character's ability object. Keep that native replay
        // behavior while limiting the borrowed power to the eligible caster who equipped it.
        var normalize = AddMethod(member, "HSResolveInheritedCastRecord", ability, true, member.BaseType, ability);
        var caster = Local(normalize, member);
        il = normalize.Body.GetILProcessor();
        normal = Instruction.Create(Ldarg_1);
        var canonical = Instruction.Create(Ldarg_1);
        il.Emit(Ldarg_1); il.Emit(Brfalse, normal);
        il.Emit(Ldarg_1); il.Emit(Ldfld, originalQuakesand); il.Emit(Brfalse, normal);
        il.Emit(Ldarg_0); il.Emit(Isinst, member); il.Emit(Stloc, caster);
        il.Emit(Ldloc, caster); il.Emit(Brfalse, canonical);
        il.Emit(Ldloc, caster); il.Emit(Call, isPlayer); il.Emit(Brfalse, canonical);
        il.Emit(Ldloc, caster); il.Emit(Call, equipped); il.Emit(Ldarg_1); il.Emit(Beq, normal);
        il.Append(canonical); il.Emit(Ldfld, originalQuakesand); il.Emit(Ret);
        il.Append(normal); il.Emit(Ret);
        var resolveUsage = Method(Type("Battle.AbilityProcessor"), "ResolveAbilityUsage", 4);
        Insert(resolveUsage, resolveUsage.Body.Instructions[0],
            Instruction.Create(Ldarg_0), Instruction.Create(Ldarg_1), Instruction.Create(Call, normalize),
            Instruction.Create(Starg, resolveUsage.Parameters[1]));

        // Retain the stock field job tree navigation. Confirmation in a
        // campaign browses or equips, and never opens a manual purchase.
        var grid = Type("Window.Field.Learn.WindowLearnAbilitySelect");
        var windowBase = grid.BaseType.Resolve();
        var gridMember = Field(grid, "_member");
        var gridJob = Field(grid, "_job");
        var popup = Field(grid, "_windowPopup");
        var state = Field(windowBase, "State");
        var visible = Convert.ToInt32(Field(state.FieldType.Resolve(), "Visible").Constant);
        var showPopup = popup.FieldType.Resolve().Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 1 &&
            m.Parameters[0].ParameterType.MetadataType == MetadataType.String);
        var setLink = Method(windowBase, "SetLink", 1);
        var selected = AddMethod(grid, "HSConfirmSkillTile", boolean, false, node);
        var player = Local(selected, member);
        var message = Local(selected, text);
        il = selected.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        var stockHint = Instruction.Create(Ldstr, "Skills and passives unlock automatically as a class advances.");
        var choose = Instruction.Create(Ldloc, player);
        var justBrowse = Instruction.Create(Ldc_I4_1);
        var remove = Instruction.Create(Ldstr, "Inherited ability removed.");
        var success = Instruction.Create(Ldstr, "Inherited ability equipped: ");
        var show = Instruction.Create(Stloc, message);
        il.Emit(Call, campaign); il.Emit(Brfalse, no);
        il.Emit(Ldarga, selected.Parameters[0]); il.Emit(Ldfld, nodeType); il.Emit(Ldc_I4, treePassive); il.Emit(Beq, stockHint);
        il.Emit(Ldarga, selected.Parameters[0]); il.Emit(Ldfld, nodeType); il.Emit(Ldc_I4, treeAbility); il.Emit(Bne_Un, justBrowse);
        il.Emit(Ldarg_0); il.Emit(Ldfld, gridMember); il.Emit(Stloc, player);
        il.Emit(Ldloc, player); il.Emit(Brfalse, stockHint);
        il.Emit(Ldloc, player); il.Emit(Call, isPlayer); il.Emit(Brtrue, choose);
        il.Append(stockHint); il.Emit(Br, show);
        il.Append(choose); il.Emit(Ldarg_0); il.Emit(Ldfld, gridJob);
        il.Emit(Ldarga, selected.Parameters[0]); il.Emit(Ldfld, nodeId); il.Emit(Call, redirectId);
        il.Emit(Call, equip);
        var equipResult = Local(selected, integer);
        il.Emit(Stloc, equipResult);
        il.Emit(Ldloc, equipResult); il.Emit(Ldc_I4_2); il.Emit(Beq, remove);
        il.Emit(Ldloc, equipResult); il.Emit(Ldc_I4_1); il.Emit(Beq, success);
        il.Emit(Ldstr, "Choose a learned battle ability from another class that works with your equipment."); il.Emit(Br, show);
        il.Append(remove); il.Emit(Br, show);
        il.Append(success); il.Emit(Ldloc, player); il.Emit(Call, equipped); il.Emit(Ldfld, Field(ability, "Name"));
        il.Emit(Ldstr, ". Select it again to put it away."); il.Emit(Call, concat);
        il.Append(show);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, visible); il.Emit(Stfld, state);
        il.Emit(Ldarg_0); il.Emit(Ldfld, popup); il.Emit(Ldarg_0); il.Emit(Callvirt, setLink);
        il.Emit(Ldarg_0); il.Emit(Ldfld, popup); il.Emit(Ldloc, message); il.Emit(Callvirt, showPopup);
        il.Append(justBrowse); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var confirm = Method(grid, "UpdateInput", 1);
        var selectedNode = confirm.Body.Instructions.Single(i => i.Offset == 0x0085);
        if (selectedNode.OpCode != Stloc_0 || confirm.Body.Variables[0].VariableType.FullName != node.FullName)
            throw new InvalidOperationException("Stock skill grid selected-node path differs");
        var stock = selectedNode.Next;
        Insert(confirm, stock, Instruction.Create(Ldarg_0), Instruction.Create(Ldloc_0),
            Instruction.Create(Call, selected), Instruction.Create(Brfalse, stock), Instruction.Create(Ret));

        // The effective record keeps the native cost, targeting, cast, and turn rules.
        var battle = Type("Window.Battle.Command.WindowBattleAbilitySelect");
        var refresh = Method(battle, "RefreshContent", 0);
        var sorted = Field(battle, "_sortedAbilities");
        var add = refresh.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
            .First(m => m.DeclaringType.FullName == sorted.FieldType.FullName && m.Name == "Add");
        var contains = Framework(sorted.FieldType, "Contains", boolean, true, add.Parameters[0].ParameterType);
        var append = AddMethod(member, "HSAppendInheritedAbility", voidType, false, job, sorted.FieldType);
        var inherited = Local(append, ability);
        il = append.Body.GetILProcessor();
        var done = Instruction.Create(Ret);
        il.Emit(Ldarg_1); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, currentJob); il.Emit(Ldarg_1); il.Emit(Bne_Un, done);
        il.Emit(Ldarg_0); il.Emit(Call, equipped); il.Emit(Stloc, inherited);
        il.Emit(Ldloc, inherited); il.Emit(Brfalse, done);
        il.Emit(Ldarg_2); il.Emit(Ldloc, inherited); il.Emit(Callvirt, contains); il.Emit(Brtrue, done);
        il.Emit(Ldarg_2); il.Emit(Ldloc, inherited); il.Emit(Callvirt, add);
        il.Append(done);
        var nativeAbilities = refresh.Body.Instructions.Single(i => i.Offset == 0x0125);
        Insert(refresh, nativeAbilities, Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(battle, "_member")),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(battle, "_job")),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, sorted), Instruction.Create(Callvirt, append));
    }

    private static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);

    private static MethodDefinition Method(TypeDefinition type, string name, int count) =>
        type.Methods.Single(m => m.Name == name && m.Parameters.Count == count);

    private static MethodDefinition AddMethod(TypeDefinition type, string name, TypeReference result,
        bool isStatic, params TypeReference[] parameters)
    {
        var attributes = MethodAttributes.Assembly | MethodAttributes.HideBySig;
        if (isStatic) attributes |= MethodAttributes.Static;
        var method = new MethodDefinition(name, attributes, result);
        foreach (var parameter in parameters) method.Parameters.Add(new ParameterDefinition(parameter));
        method.Body.InitLocals = true;
        type.Methods.Add(method);
        return method;
    }

    private static MethodReference Framework(TypeReference type, string name, TypeReference result,
        bool instance, params TypeReference[] args)
    {
        var method = new MethodReference(name, result, type) { HasThis = instance };
        foreach (var parameter in args) method.Parameters.Add(new ParameterDefinition(parameter));
        return method;
    }

    private static VariableDefinition Local(MethodDefinition method, TypeReference type)
    {
        var local = new VariableDefinition(type);
        method.Body.Variables.Add(local);
        return local;
    }

    private static void Insert(MethodDefinition method, Instruction anchor, params Instruction[] inserted)
    {
        foreach (var instruction in method.Body.Instructions)
        {
            if (ReferenceEquals(instruction.Operand, anchor)) instruction.Operand = inserted[0];
            else if (instruction.Operand is Instruction[] targets)
                for (int i = 0; i < targets.Length; i++)
                    if (ReferenceEquals(targets[i], anchor)) targets[i] = inserted[0];
        }
        var il = method.Body.GetILProcessor();
        foreach (var instruction in inserted) il.InsertBefore(anchor, instruction);
    }
}
