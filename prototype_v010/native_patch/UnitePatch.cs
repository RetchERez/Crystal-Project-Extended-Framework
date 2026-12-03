using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class UnitePatch
{
    public static void Apply(ModuleDefinition module, MethodDefinition campaignEnabled)
    {
        TypeDefinition Type(string name) => module.GetType("Sang." + name)
            ?? throw new InvalidOperationException("Missing native type " + name);
        static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        static MethodDefinition Method(TypeDefinition type, string name) => type.Methods.Single(m => m.Name == name);
        var ability = Type("SangData.SangAbility");
        var battler = Type("Battle.BattlerBase");
        var member = Type("Battle.BattlerMember");
        var turn = Type("Battle.Turn");
        var state = Type("Battle.BattleState");
        var services = Type("SangServices");
        var party = campaignEnabled.DeclaringType;
        var partyService = Field(services, "Party");
        var battleService = Field(services, "BattleState");
        var managerService = Field(services, "SangDataManager");
        var abilities = Field(managerService.FieldType.Resolve(), "Abilities");
        var members = Field(party, "Members");
        var entityVariables = Field(party, "EntityVariables");
        var getFlag = Method(entityVariables.FieldType.Resolve(), "GetGlobalFlag");
        var job = Field(member, "Job");
        var jobId = Field(job.FieldType.Resolve(), "ID");
        var comments = Field(ability, "Comments");
        var mpCost = Field(ability, "MPCost");
        var mp = Field(battler, "MPCurrent");
        var memberTurn = Field(battler, "Turn");
        var turnAbility = Field(turn, "Ability");
        var turnTargets = Field(turn, "Targets");
        var turnState = Field(turn, "State");
        var canUse = Method(battler, "CanUseAbility");
        var canUseNoCost = Method(battler, "CanUseAbility_NoCost");
        var hAbility = Type("SangData.HAbility");
        var containsTag = hAbility.Methods.Single(m => m.Name == "ContainsTag" && m.Parameters.Count == 2);
        var hTurn = Type("Battle.HTurn");
        var process = Method(Type("Battle.TurnProcessor"), "ProcessTurn");
        var stats = Field(battler, "Stats");
        var tags = Field(stats.FieldType.Resolve(), "Tags");
        var containsStatTag = process.Body.Instructions.Select(x => x.Operand).OfType<MethodReference>()
            .First(m => m.DeclaringType.FullName == tags.FieldType.FullName && m.Name == "Contains");
        var statTag = Type("SangData.SangDataEnums.SangStatModTag");
        var targetCount = process.Body.Instructions.Select(x => x.Operand).OfType<MethodReference>()
            .First(m => m.DeclaringType.FullName == turnTargets.FieldType.FullName && m.Name == "get_Count");
        int TurnState(string name) => Convert.ToInt32(Field(turnState.FieldType.Resolve(), name).Constant);
        var ready = TurnState("ReadyForInput");
        var input = TurnState("InputIsInProgress");
        var prepareInput = TurnState("PrepareInput");
        var resolve = TurnState("ResolveAbility");
        var skip = TurnState("SkipTurn");
        var resolveTurn = TurnState("ResolveTurn");
        var boolean = module.TypeSystem.Boolean;
        var integer = module.TypeSystem.Int32;
        var str = module.TypeSystem.String;
        var voidType = module.TypeSystem.Void;
        var memberArray = new ArrayType(member);
        var rules = new TypeDefinition("Sang.Battle", "HSUniteRules",
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            module.TypeSystem.Object);
        module.Types.Add(rules);
        var spent = new FieldDefinition("HSUniteSpent", FieldAttributes.Assembly, boolean);
        var paid = new FieldDefinition("HSUnitePaid", FieldAttributes.Assembly, boolean);
        turn.Fields.Add(spent);
        turn.Fields.Add(paid);

        MethodDefinition Rule(string name, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodDefinition(name, MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, result);
            foreach (var parameter in parameters)
                method.Parameters.Add(new ParameterDefinition(parameter));
            rules.Methods.Add(method);
            method.Body.InitLocals = true;
            return method;
        }
        static VariableDefinition Local(MethodDefinition method, TypeReference type)
        {
            var local = new VariableDefinition(type);
            method.Body.Variables.Add(local);
            return local;
        }
        static Instruction At(MethodDefinition method, int originalOffset) =>
            method.Body.Instructions.Single(i => i.Offset == originalOffset);
        static void Insert(MethodDefinition method, Instruction anchor, params Instruction[] instructions)
        {
            var il = method.Body.GetILProcessor();
            var existing = method.Body.Instructions.ToArray();
            foreach (var instruction in instructions)
                il.InsertBefore(anchor, instruction);
            foreach (var instruction in existing)
            {
                if (ReferenceEquals(instruction.Operand, anchor))
                    instruction.Operand = instructions[0];
                else if (instruction.Operand is Instruction[] targets)
                    for (int i = 0; i < targets.Length; i++)
                        if (ReferenceEquals(targets[i], anchor))
                            targets[i] = instructions[0];
            }
        }

        var stringComparison = new TypeReference("System", "StringComparison", module, module.TypeSystem.CoreLibrary, true);
        MethodReference Framework(TypeReference owner, string name, bool instance, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodReference(name, result, owner) { HasThis = instance };
            foreach (var parameter in parameters)
                method.Parameters.Add(new ParameterDefinition(parameter));
            return method;
        }
        var startsWith = Framework(str, "StartsWith", true, boolean, str, stringComparison);
        var splitString = Framework(str, "Split", true, new ArrayType(str), new ArrayType(module.TypeSystem.Char));
        var tryParse = Framework(integer, "TryParse", false, boolean, str, new ByReferenceType(integer));
        var equals = Framework(str, "op_Equality", false, boolean, str, str);

        var marked = Rule("IsMarked", boolean, ability);
        var il = marked.Body.GetILProcessor();
        var no = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldarg_0); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, comments); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, comments); il.Emit(Ldstr, "THS_UNITE|");
        il.Emit(Ldc_I4_4); // StringComparison.Ordinal
        il.Emit(Callvirt, startsWith); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var split = Rule("Split", new ArrayType(str), str, integer);
        il = split.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_1); il.Emit(Newarr, module.TypeSystem.Char);
        il.Emit(Dup); il.Emit(Ldc_I4_0); il.Emit(Ldarg_1); il.Emit(Stelem_I2);
        il.Emit(Callvirt, splitString); il.Emit(Ret);

        // A campaign flag and real, still-active native battle are prerequisites.
        var availableBattle = Rule("HasCampaignBattle", boolean);
        il = availableBattle.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld, partyService); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, partyService); il.Emit(Callvirt, campaignEnabled); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, battleService); il.Emit(Brfalse, no);
        foreach (var name in new[] { "EscapeFlag", "GiveUpFlag", "ExitTrainingFlag" })
        {
            il.Emit(Ldsfld, battleService); il.Emit(Ldfld, Field(state, name)); il.Emit(Brtrue, no);
        }
        il.Emit(Ldc_I4_1); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        // Any forced action, countdown or bonus/reaction turn is already committed.
        var canPledge = Rule("CanPledge", boolean, member, ability, battler);
        var next = Local(canPledge, turn);
        il = canPledge.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        var partner = Instruction.Create(Ldloc, next);
        il.Emit(Ldarg_0); il.Emit(Callvirt, Method(battler, "get_IsAbleToAct")); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, stats); il.Emit(Ldfld, tags);
        il.Emit(Ldc_I4, Convert.ToInt32(Field(statTag, "NoInput").Constant));
        il.Emit(Callvirt, containsStatTag); il.Emit(Brtrue, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, Field(battler, "IsEscaped")); il.Emit(Brtrue, no);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Callvirt, canUseNoCost);
        il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, mp); il.Emit(Ldarg_1); il.Emit(Ldfld, mpCost); il.Emit(Blt, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, memberTurn); il.Emit(Stloc, next);
        il.Emit(Ldloc, next); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Callvirt, Method(battler, "GetCurrentTurn"));
        il.Emit(Ldloc, next); il.Emit(Bne_Un, no);
        foreach (var f in new[] { Field(turn, "Type"), Field(turn, "IsFreeTurn"), Field(turn, "IsRepeatCheese"), spent, paid })
        {
            il.Emit(Ldloc, next); il.Emit(Ldfld, f); il.Emit(Brtrue, no);
        }
        il.Emit(Ldarg_0); il.Emit(Ldarg_2); il.Emit(Bne_Un, partner);
        il.Emit(Ldloc, next); il.Emit(Ldfld, turnState); il.Emit(Ldc_I4, input); il.Emit(Blt, no);
        il.Emit(Ldloc, next); il.Emit(Ldfld, turnState); il.Emit(Ldc_I4, resolve); il.Emit(Cgt);
        il.Emit(Ldc_I4_0); il.Emit(Ceq); il.Emit(Ret);
        il.Append(partner); il.Emit(Ldfld, turnState); il.Emit(Ldc_I4, ready); il.Emit(Bne_Un, no);
        il.Emit(Ldloc, next); il.Emit(Ldfld, turnAbility); il.Emit(Ldnull); il.Emit(Ceq); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var find = Rule("FindParticipants", memberArray, battler, ability, boolean);
        var markerParts = Local(find, new ArrayType(str));
        var jobParts = Local(find, new ArrayType(str));
        var active = Local(find, memberArray);
        var result = Local(find, memberArray);
        var i = Local(find, integer);
        var j = Local(find, integer);
        var requiredJob = Local(find, integer);
        var candidate = Local(find, member);
        var found = Local(find, member);
        var mask = Local(find, integer);
        var bit = Local(find, integer);
        var hasActor = Local(find, boolean);
        var allowUnavailable = Local(find, boolean);
        il = find.Body.GetILProcessor();
        var missing = Instruction.Create(Ldnull);
        var jobsCheck = Instruction.Create(Ldloc, i);
        var jobsBody = Instruction.Create(Ldloc, jobParts);
        var scanCheck = Instruction.Create(Ldloc, j);
        var scanBody = Instruction.Create(Ldloc, active);
        var scanNext = Instruction.Create(Ldloc, j);
        var keepGoing = Instruction.Create(Ldloc, result);
        var rememberCandidate = Instruction.Create(Ldloc, candidate);
        var legacy = Instruction.Create(Ldsfld, partyService);
        var parseJobs = Instruction.Create(Ldloc, markerParts);
        il.Emit(Ldarg_1); il.Emit(Call, marked); il.Emit(Brfalse, missing);
        il.Emit(Call, availableBattle); il.Emit(Brfalse, missing);
        foreach (var name in new[] { "IsBasic", "BattleDisabled", "HPCost", "APCost", "CTCost", "CDCost" })
        {
            il.Emit(Ldarg_1); il.Emit(Ldfld, Field(ability, name)); il.Emit(Brtrue, missing);
        }
        il.Emit(Ldarg_1); il.Emit(Ldfld, mpCost); il.Emit(Ldc_I4_0); il.Emit(Ble, missing);
        foreach (var name in new[] { "ConsumeItem", "ForceRepeatAction" })
        {
            il.Emit(Ldarg_1);
            il.Emit(Ldc_I4, Convert.ToInt32(Field(containsTag.Parameters[1].ParameterType.Resolve(), name).Constant));
            il.Emit(Call, containsTag); il.Emit(Brtrue, missing);
        }
        il.Emit(Ldarg_1); il.Emit(Ldfld, comments); il.Emit(Ldc_I4, '|'); il.Emit(Call, split); il.Emit(Stloc, markerParts);
        il.Emit(Ldloc, markerParts); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4_3); il.Emit(Blt, missing);
        il.Emit(Ldloc, markerParts); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4_4); il.Emit(Bgt, missing);
        il.Emit(Ldloc, markerParts); il.Emit(Ldc_I4_1); il.Emit(Ldelem_Ref);
        il.Emit(Ldstr, "THS_UNITE_"); il.Emit(Ldc_I4_4); il.Emit(Callvirt, startsWith); il.Emit(Brfalse, missing);
        il.Emit(Ldloc, markerParts); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4_3); il.Emit(Beq, legacy);
        il.Emit(Ldloc, markerParts); il.Emit(Ldc_I4_3); il.Emit(Ldelem_Ref);
        il.Emit(Ldstr, "PARTY"); il.Emit(Call, equals); il.Emit(Brfalse, missing);
        // PARTY menu visibility uses current slots. Confirmation and execution additionally require readiness.
        il.Emit(Ldarg_2); il.Emit(Ldc_I4_0); il.Emit(Ceq); il.Emit(Stloc, allowUnavailable);
        il.Emit(Br, parseJobs);
        il.Append(legacy); il.Emit(Ldfld, entityVariables);
        il.Emit(Ldloc, markerParts); il.Emit(Ldc_I4_1); il.Emit(Ldelem_Ref);
        il.Emit(Callvirt, getFlag); il.Emit(Brfalse, missing);
        il.Append(parseJobs); il.Emit(Ldc_I4_2); il.Emit(Ldelem_Ref);
        il.Emit(Ldc_I4, ','); il.Emit(Call, split); il.Emit(Stloc, jobParts);
        il.Emit(Ldloc, jobParts); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4_2); il.Emit(Blt, missing);
        il.Emit(Ldloc, jobParts); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4_3); il.Emit(Bgt, missing);
        il.Emit(Ldloc, jobParts); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Newarr, member); il.Emit(Stloc, result);
        il.Emit(Ldsfld, partyService); il.Emit(Ldfld, members); il.Emit(Stloc, active);
        il.Emit(Br, jobsCheck);
        il.Append(jobsBody); il.Emit(Ldloc, i); il.Emit(Ldelem_Ref); il.Emit(Ldloca, requiredJob);
        il.Emit(Call, tryParse); il.Emit(Brfalse, missing);
        il.Emit(Ldloc, requiredJob); il.Emit(Ldc_I4, 24); il.Emit(Bge_Un, missing);
        il.Emit(Ldc_I4_1); il.Emit(Ldloc, requiredJob); il.Emit(Shl); il.Emit(Stloc, bit);
        il.Emit(Ldloc, mask); il.Emit(Ldloc, bit); il.Emit(And); il.Emit(Brtrue, missing);
        il.Emit(Ldloc, mask); il.Emit(Ldloc, bit); il.Emit(Or); il.Emit(Stloc, mask);
        il.Emit(Ldnull); il.Emit(Stloc, found); il.Emit(Ldc_I4_0); il.Emit(Stloc, j);
        il.Emit(Br, scanCheck);
        il.Append(scanBody); il.Emit(Ldloc, j); il.Emit(Ldelem_Ref); il.Emit(Stloc, candidate);
        il.Emit(Ldloc, candidate); il.Emit(Brfalse, scanNext);
        // The player can match a companion's class. Unites still belong to named companions.
        il.Emit(Ldsfld, partyService); il.Emit(Ldloc, candidate); il.Emit(Callvirt, Method(party, "HSIsPlayerMember"));
        il.Emit(Brtrue, scanNext);
        il.Emit(Ldloc, candidate); il.Emit(Ldfld, job); il.Emit(Brfalse, scanNext);
        il.Emit(Ldloc, candidate); il.Emit(Ldfld, job); il.Emit(Ldfld, jobId);
        il.Emit(Ldloc, requiredJob); il.Emit(Bne_Un, scanNext);
        il.Emit(Ldloc, candidate); il.Emit(Ldfld, Field(battler, "IsPresent")); il.Emit(Brfalse, scanNext);
        il.Emit(Ldloc, found); il.Emit(Brtrue, missing);
        il.Emit(Ldloc, allowUnavailable); il.Emit(Brtrue, rememberCandidate);
        il.Emit(Ldloc, candidate); il.Emit(Ldarg_1); il.Emit(Ldarg_0); il.Emit(Call, canPledge);
        il.Emit(Brfalse, missing);
        il.Append(rememberCandidate); il.Emit(Stloc, found);
        il.Append(scanNext); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, j);
        il.Append(scanCheck); il.Emit(Ldloc, active); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, scanBody);
        il.Emit(Ldloc, found); il.Emit(Brfalse, missing);
        il.Emit(Ldloc, found); il.Emit(Ldarg_0); il.Emit(Bne_Un, keepGoing);
        il.Emit(Ldc_I4_1); il.Emit(Stloc, hasActor);
        il.Append(keepGoing); il.Emit(Ldloc, i); il.Emit(Ldloc, found); il.Emit(Stelem_Ref);
        il.Emit(Ldloc, i); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, i);
        il.Append(jobsCheck); il.Emit(Ldloc, jobParts); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, jobsBody);
        il.Emit(Ldloc, hasActor); il.Emit(Brfalse, missing); il.Emit(Ldloc, result); il.Emit(Ret);
        il.Append(missing); il.Emit(Ret);

        var confirm = Rule("CanConfirm", boolean, battler, ability);
        il = confirm.Body.GetILProcessor();
        var yes = Instruction.Create(Ldc_I4_1);
        il.Emit(Ldarg_1); il.Emit(Call, marked); il.Emit(Brfalse, yes);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldc_I4_1); il.Emit(Call, find);
        il.Emit(Ldnull); il.Emit(Cgt_Un); il.Emit(Ret);
        il.Append(yes); il.Emit(Ret);

        // Commit only once at native ResolveAbility, after target preview and all pre-effect native phases.
        var commit = Rule("TryCommit", boolean, battler, turn);
        var users = Local(commit, memberArray);
        var userIndex = Local(commit, integer);
        var current = Local(commit, member);
        var cost = Local(commit, integer);
        il = commit.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        var charge = Instruction.Create(Ldloc, users);
        var chargeCheck = Instruction.Create(Ldloc, userIndex);
        var chargeNext = Instruction.Create(Ldloc, userIndex);
        il.Emit(Ldarg_0); il.Emit(Ldfld, memberTurn); il.Emit(Ldarg_1); il.Emit(Bne_Un, no);
        il.Emit(Ldarg_1); il.Emit(Ldfld, turnState); il.Emit(Ldc_I4, resolve); il.Emit(Bne_Un, no);
        il.Emit(Ldarg_1); il.Emit(Ldfld, paid); il.Emit(Brtrue, no);
        il.Emit(Ldarg_1); il.Emit(Ldfld, turnTargets); il.Emit(Callvirt, targetCount); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldfld, turnAbility); il.Emit(Ldc_I4_1);
        il.Emit(Call, find); il.Emit(Stloc, users);
        il.Emit(Ldloc, users); il.Emit(Brfalse, no);
        il.Emit(Ldarg_1); il.Emit(Ldfld, turnAbility); il.Emit(Ldfld, mpCost); il.Emit(Stloc, cost);
        il.Emit(Br, chargeCheck);
        il.Append(charge); il.Emit(Ldloc, userIndex); il.Emit(Ldelem_Ref); il.Emit(Stloc, current);
        il.Emit(Ldloc, current); il.Emit(Dup); il.Emit(Ldfld, mp); il.Emit(Ldloc, cost); il.Emit(Sub); il.Emit(Stfld, mp);
        il.Emit(Ldloc, current); il.Emit(Ldarg_0); il.Emit(Beq, chargeNext);
        il.Emit(Ldloc, current); il.Emit(Ldfld, memberTurn); il.Emit(Ldc_I4_1); il.Emit(Stfld, spent);
        il.Append(chargeNext); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, userIndex);
        il.Append(chargeCheck); il.Emit(Ldloc, users); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, charge);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4_1); il.Emit(Stfld, paid);
        il.Emit(Ldc_I4_1); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var guard = Rule("GuardTurn", voidType, battler, turn);
        il = guard.Body.GetILProcessor();
        var checkResolve = Instruction.Create(Ldarg_1);
        var initial = Instruction.Create(Ldarg_0);
        var skipTurn = Instruction.Create(Ldarg_1);
        var done = Instruction.Create(Ret);
        il.Emit(Ldarg_1); il.Emit(Ldfld, turnState); il.Emit(Ldc_I4, prepareInput); il.Emit(Bne_Un, checkResolve);
        il.Emit(Ldarg_1); il.Emit(Ldfld, spent); il.Emit(Brfalse, done);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4_0); il.Emit(Stfld, spent); il.Emit(Br, skipTurn);
        il.Append(checkResolve); il.Emit(Ldfld, turnState); il.Emit(Ldc_I4, resolve); il.Emit(Bne_Un, done);
        il.Emit(Ldarg_1); il.Emit(Ldfld, turnAbility); il.Emit(Call, marked); il.Emit(Brfalse, done);
        il.Emit(Ldarg_1); il.Emit(Ldfld, paid); il.Emit(Brfalse, initial);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4, resolveTurn); il.Emit(Stfld, turnState); il.Emit(Ret);
        il.Append(initial); il.Emit(Ldarg_1); il.Emit(Call, commit); il.Emit(Brtrue, done);
        il.Append(skipTurn); il.Emit(Ldc_I4, skip); il.Emit(Stfld, turnState);
        il.Append(done);

        var menu = Type("Window.Battle.Command.WindowBattleAbilitySelect");
        var refresh = Method(menu, "RefreshContent");
        var sorted = Field(menu, "_sortedAbilities");
        var add = refresh.Body.Instructions.Select(x => x.Operand).OfType<MethodReference>()
            .First(m => m.DeclaringType.FullName == sorted.FieldType.FullName && m.Name == "Add");
        var contains = Framework(sorted.FieldType, "Contains", true, boolean, add.Parameters[0].ParameterType);
        var append = Rule("Append", voidType, member, job.FieldType, sorted.FieldType);
        var rows = Local(append, abilities.FieldType);
        var row = Local(append, ability);
        var rowIndex = Local(append, integer);
        il = append.Body.GetILProcessor();
        var rowCheck = Instruction.Create(Ldloc, rowIndex);
        var rowBody = Instruction.Create(Ldloc, rows);
        var rowNext = Instruction.Create(Ldloc, rowIndex);
        done = Instruction.Create(Ret);
        il.Emit(Ldarg_1); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, job); il.Emit(Ldarg_1); il.Emit(Bne_Un, done);
        il.Emit(Call, availableBattle); il.Emit(Brfalse, done);
        il.Emit(Ldsfld, managerService); il.Emit(Ldfld, abilities); il.Emit(Stloc, rows); il.Emit(Br, rowCheck);
        il.Append(rowBody); il.Emit(Ldloc, rowIndex); il.Emit(Ldelem_Ref); il.Emit(Stloc, row);
        il.Emit(Ldarg_0); il.Emit(Ldloc, row); il.Emit(Ldc_I4_0); il.Emit(Call, find); il.Emit(Brfalse, rowNext);
        il.Emit(Ldarg_2); il.Emit(Ldloc, row); il.Emit(Callvirt, contains); il.Emit(Brtrue, rowNext);
        il.Emit(Ldarg_2); il.Emit(Ldloc, row); il.Emit(Callvirt, add);
        il.Append(rowNext); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, rowIndex);
        il.Append(rowCheck); il.Emit(Ldloc, rows); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, rowBody);
        il.Append(done);

        var menuAnchor = At(refresh, 0x0125); // End of the native learned-job ability scan.
        Insert(refresh, menuAnchor, Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(menu, "_member")),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(menu, "_job")),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, sorted), Instruction.Create(Call, append));

        var target = Type("Window.Battle.Command.WindowBattleTarget");
        var targetInput = Method(target, "UpdateInput");
        var targetAnchor = At(targetInput, 0x0035); // Existing valid-target branch, before HTurn.Charge.
        Insert(targetInput, targetAnchor,
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(target, "_battler")),
            Instruction.Create(Ldloc_0), Instruction.Create(Ldfld, turnAbility), Instruction.Create(Call, confirm),
            Instruction.Create(Brfalse, At(targetInput, 0x004f)));

        Insert(process, process.Body.Instructions[0], Instruction.Create(Ldarg_1), Instruction.Create(Ldarg_2), Instruction.Create(Call, guard));
        var clear = Method(turn, "Clear");
        Insert(clear, clear.Body.Instructions[0],
            Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_0), Instruction.Create(Stfld, spent),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldc_I4_0), Instruction.Create(Stfld, paid));
        var finish = Method(hTurn, "End");
        Insert(finish, finish.Body.Instructions[0],
            Instruction.Create(Ldarg_1), Instruction.Create(Ldc_I4_0), Instruction.Create(Stfld, spent),
            Instruction.Create(Ldarg_1), Instruction.Create(Ldc_I4_0), Instruction.Create(Stfld, paid));
        var originalCanUse = canUse.Body.Instructions[0];
        Insert(canUse, originalCanUse,
            Instruction.Create(Ldarg_1), Instruction.Create(Call, marked), Instruction.Create(Brfalse, originalCanUse),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldarg_1), Instruction.Create(Call, confirm), Instruction.Create(Ret));
        var calculateMp = Method(hAbility, "CalculateAbilityMPCost");
        var originalCalculate = calculateMp.Body.Instructions[0];
        Insert(calculateMp, originalCalculate,
            Instruction.Create(Ldarg_0), Instruction.Create(Call, marked), Instruction.Create(Brfalse, originalCalculate),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, mpCost), Instruction.Create(Ret));

        // The marked ability already paid at ResolveAbility. Ordinary costs retain the native path.
        var resolveCosts = Method(Type("Battle.AbilityProcessor"), "ResolveAbilityCosts");
        var originalCosts = resolveCosts.Body.Instructions[0];
        Insert(resolveCosts, originalCosts, Instruction.Create(Ldarg_1), Instruction.Create(Call, marked),
            Instruction.Create(Brfalse, originalCosts), Instruction.Create(Ret));
        foreach (var methodName in new[] { "GetIsFreeTurn", "GetIsFreeTurnAbility", "GetIsRepeatCheese" })
        {
            var end = Method(hTurn, methodName);
            var original = end.Body.Instructions[0];
            if (methodName == "GetIsFreeTurnAbility")
                Insert(end, original, Instruction.Create(Ldarg_1), Instruction.Create(Call, marked),
                    Instruction.Create(Brfalse, original), Instruction.Create(Ldc_I4_0), Instruction.Create(Ret));
            else
                Insert(end, original, Instruction.Create(Ldarg_1), Instruction.Create(Ldfld, turnAbility),
                    Instruction.Create(Call, marked), Instruction.Create(Brfalse, original),
                    Instruction.Create(Ldc_I4_0), Instruction.Create(Ret));
        }
    }
}
