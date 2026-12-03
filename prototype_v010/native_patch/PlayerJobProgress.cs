using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class PlayerJobProgress
{
    public static void Apply(ModuleDefinition module, MethodDefinition isEnabled)
    {
        TypeDefinition Type(string name) => module.GetType("Sang." + name)
            ?? throw new InvalidOperationException($"Missing native type {name}");
        static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        static MethodDefinition Method(TypeDefinition type, string name) => type.Methods.Single(m => m.Name == name);
        static Instruction At(MethodDefinition method, int offset) => method.Body.Instructions.Single(i => i.Offset == offset);
        static void Insert(MethodDefinition method, Instruction target, params Instruction[] instructions)
        {
            foreach (var instruction in method.Body.Instructions)
                if (ReferenceEquals(instruction.Operand, target))
                    instruction.Operand = instructions[0];
            var il = method.Body.GetILProcessor();
            foreach (var instruction in instructions)
                il.InsertBefore(target, instruction);
        }
        static VariableDefinition Local(MethodDefinition method, TypeReference type)
        {
            var value = new VariableDefinition(type);
            method.Body.Variables.Add(value);
            return value;
        }
        var services = Type("SangServices");
        var party = Field(services, "Party");
        var bank = Field(party.FieldType.Resolve(), "HSRosterMembers");
        var manager = Field(services, "SangDataManager");
        var randomizer = Field(services, "Randomizer");
        var battleState = Field(services, "BattleState");
        var member = Type("Battle.BattlerMember");
        var reward = Type("Window.Battle.End.MemberRewardInfo");
        var battleReward = Type("Window.Battle.End.WindowReward");
        var job = Type("SangData.SangJob");
        var jp = Field(member, "JP");
        var memberJob = Field(member, "Job");
        var jobId = Field(job, "ID");
        var tree = Field(job, "LearnTree");
        var columns = (ArrayType)tree.FieldType;
        var column = (ArrayType)columns.ElementType;
        var node = (TypeDefinition)column.ElementType.Resolve();
        var nodeType = Field(node, "NodeType");
        var nodeId = Field(node, "DataID");
        var integer = module.TypeSystem.Int32;
        var boolean = module.TypeSystem.Boolean;
        var text = module.TypeSystem.String;
        var voidType = module.TypeSystem.Void;
        var array = new ArrayType(integer);

        MethodDefinition Define(string name, TypeReference result, bool isStatic, params TypeReference[] parameters)
        {
            var flags = MethodAttributes.Assembly | MethodAttributes.HideBySig;
            if (isStatic) flags |= MethodAttributes.Static;
            var method = new MethodDefinition(name, flags, result);
            foreach (var parameter in parameters)
                method.Parameters.Add(new ParameterDefinition(parameter));
            member.Methods.Add(method);
            method.Body.InitLocals = true;
            return method;
        }
        MethodReference Framework(TypeReference type, string name, TypeReference result, bool instance, params TypeReference[] args)
        {
            var method = new MethodReference(name, result, type) { HasThis = instance };
            foreach (var argument in args)
                method.Parameters.Add(new ParameterDefinition(argument));
            return method;
        }
        var comparison = new TypeReference("System", "StringComparison", module, module.TypeSystem.CoreLibrary, true);
        var startsWith = Framework(text, "StartsWith", boolean, true, text, comparison);
        var math = new TypeReference("System", "Math", module, module.TypeSystem.CoreLibrary);
        var min = Framework(math, "Min", integer, false, integer, integer);
        var concat = Framework(text, "Concat", text, false, text, text, text);
        var toString = Framework(integer, "ToString", text, true);
        var field = new FieldDefinition("HSJobEarnedJP", FieldAttributes.Public, array);
        var serialized = jp.CustomAttributes.Single(a => a.AttributeType.Name == "JsonPropertyAttribute");
        field.CustomAttributes.Add(new CustomAttribute(module.ImportReference(serialized.Constructor)));
        member.Fields.Add(field);

        var hasProgress = Define("HSHasJobProgress", boolean, true, member);
        var roster = Local(hasProgress, bank.FieldType);
        var bankIndex = Local(hasProgress, integer);
        var il = hasProgress.Body.GetILProcessor();
        var none = Instruction.Create(Ldc_I4_0);
        var found = Instruction.Create(Ldc_I4_1);
        var checkRoster = Instruction.Create(Ldloc, bankIndex);
        var checkIdentity = Instruction.Create(Ldloc, roster);
        il.Emit(Ldarg_0); il.Emit(Brfalse, none);
        il.Emit(Ldsfld, party); il.Emit(Brfalse, none);
        il.Emit(Ldsfld, party); il.Emit(Callvirt, isEnabled); il.Emit(Brfalse, none);
        il.Emit(Ldsfld, party); il.Emit(Ldfld, bank); il.Emit(Stloc, roster);
        il.Emit(Ldloc, roster); il.Emit(Brfalse, none);
        il.Emit(Br, checkRoster);
        il.Append(checkIdentity); il.Emit(Ldloc, bankIndex); il.Emit(Ldelem_Ref);
        il.Emit(Ldarg_0); il.Emit(Beq, found);
        il.Emit(Ldloc, bankIndex); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, bankIndex);
        il.Append(checkRoster); il.Emit(Ldloc, roster); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, checkIdentity);
        il.Append(none); il.Emit(Ret);
        il.Append(found); il.Emit(Ret);

        // BattlerMember.Setup clears learning flags even when it selects a job. Initialize only
        // the selected canonical job through the stock unlock rule, which leaves discoveries gated.
        var initialize = Define("HSInitializeCurrentJobLearning", voidType, false);
        var selectedJob = Local(initialize, job);
        var selectedId = Local(initialize, integer);
        var jobStatesField = Field(member, "LearnedJobs");
        var jobStates = Local(initialize, jobStatesField.FieldType);
        il = initialize.Body.GetILProcessor();
        var initialized = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Call, hasProgress); il.Emit(Brfalse, initialized);
        il.Emit(Ldarg_0); il.Emit(Ldfld, memberJob); il.Emit(Stloc, selectedJob);
        il.Emit(Ldloc, selectedJob); il.Emit(Brfalse, initialized);
        il.Emit(Ldloc, selectedJob); il.Emit(Ldfld, jobId); il.Emit(Stloc, selectedId);
        il.Emit(Ldloc, selectedId); il.Emit(Ldc_I4, 24); il.Emit(Bge_Un, initialized);
        il.Emit(Ldarg_0); il.Emit(Ldfld, jobStatesField); il.Emit(Stloc, jobStates);
        il.Emit(Ldloc, jobStates); il.Emit(Brfalse, initialized);
        il.Emit(Ldloc, selectedId); il.Emit(Ldloc, jobStates); il.Emit(Ldlen); il.Emit(Conv_I4);
        il.Emit(Bge_Un, initialized);
        il.Emit(Ldloc, jobStates); il.Emit(Ldloc, selectedId); il.Emit(Ldelem_I4); il.Emit(Brtrue, initialized);
        il.Emit(Ldarg_0); il.Emit(Ldloc, selectedId); il.Emit(Call, Method(member, "UnlockJob"));
        il.Append(initialized);

        foreach (var entry in new[] { "HSCreatePlayer", "HSRegisterHero", "HSChooseHero", "HSSwitchPlayerJob" })
        {
            var workflow = Method(party.FieldType.Resolve(), entry);
            var rosterMember = workflow.Body.Variables.Single(v => v.VariableType.FullName == member.FullName);
            var success = workflow.Body.Instructions.Single(i => i.OpCode == Ldc_I4_1 && i.Next?.OpCode == Ret);
            Insert(workflow, success, Instruction.Create(Ldloc, rosterMember), Instruction.Create(Call, initialize));
        }

        var earned = Define("HSGetJobEarnedJP", integer, false, job);
        il = earned.Body.GetILProcessor();
        none = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldarg_1); il.Emit(Brfalse, none);
        il.Emit(Ldarg_1); il.Emit(Ldfld, jobId); il.Emit(Ldc_I4, 24); il.Emit(Bge_Un, none);
        il.Emit(Ldarg_0); il.Emit(Call, hasProgress); il.Emit(Brfalse, none);
        il.Emit(Ldarg_0); il.Emit(Ldfld, field); il.Emit(Brfalse, none);
        il.Emit(Ldarg_0); il.Emit(Ldfld, field); il.Emit(Ldlen); il.Emit(Conv_I4);
        il.Emit(Ldc_I4, 24); il.Emit(Bne_Un, none);
        il.Emit(Ldarg_0); il.Emit(Ldfld, field); il.Emit(Ldarg_1); il.Emit(Ldfld, jobId);
        il.Emit(Ldelem_I4); il.Emit(Ret);
        il.Append(none); il.Emit(Ret);

        // Resolve stock job-tree IDs using the same redirect as the native lesson window.
        // Marker-based Unites stay outside job ranks. Native discovery locks still apply when learning.
        var nodeCost = Define("HSGetJobNodeCost", integer, true, node,
            new ByReferenceType(integer), new ByReferenceType(boolean));
        il = nodeCost.Body.GetILProcessor();
        none = Instruction.Create(Ldc_I4_0);
        var passiveNode = Instruction.Create(Ldarg_0);
        var abilityNode = Instruction.Create(Ldsfld, randomizer);
        il.Emit(Ldarg_0); il.Emit(Ldfld, nodeType); il.Emit(Ldc_I4_2); il.Emit(Beq, abilityNode);
        il.Append(passiveNode); il.Emit(Ldfld, nodeType); il.Emit(Ldc_I4_3); il.Emit(Bne_Un, none);
        void EmitNodeCost(string redirect, string table, bool isAbility)
        {
            var records = Field(manager.FieldType.Resolve(), table);
            var rowType = ((ArrayType)records.FieldType).ElementType.Resolve();
            var record = Local(nodeCost, rowType);
            var id = Local(nodeCost, integer);
            il.Emit(Ldarg_0); il.Emit(Ldfld, nodeId);
            il.Emit(Callvirt, Method(randomizer.FieldType.Resolve(), redirect)); il.Emit(Stloc, id);
            il.Emit(Ldsfld, manager); il.Emit(Ldfld, records); il.Emit(Ldloc, id);
            il.Emit(Ldelem_Ref); il.Emit(Stloc, record);
            il.Emit(Ldloc, record); il.Emit(Brfalse, none);
            if (isAbility)
            {
                var comments = Field(rowType, "Comments");
                var ordinary = Instruction.Create(Ldarg_1);
                il.Emit(Ldloc, record); il.Emit(Ldfld, comments); il.Emit(Brfalse, ordinary);
                il.Emit(Ldloc, record); il.Emit(Ldfld, comments); il.Emit(Ldstr, "THS_UNITE|");
                il.Emit(Ldc_I4_4); il.Emit(Callvirt, startsWith); il.Emit(Brtrue, none);
                il.Append(ordinary);
            }
            else il.Emit(Ldarg_1);
            il.Emit(Ldloc, id); il.Emit(Stind_I4);
            il.Emit(Ldarg_2); il.Emit(Ldloc, record); il.Emit(Ldfld, Field(rowType, "IsDefaultLocked"));
            il.Emit(Stind_I1); il.Emit(Ldloc, record); il.Emit(Ldfld, Field(rowType, "JP")); il.Emit(Ret);
        }
        il.Emit(Ldsfld, randomizer);
        EmitNodeCost("GetPassiveRedirect", "Passives", false);
        il.Append(abilityNode);
        EmitNodeCost("GetAbilityJobRedirect", "Abilities", true);
        il.Append(none); il.Emit(Ret);

        // Traverse stock columns in row-major order so earlier prerequisites precede later nodes.
        var progress = Define("HSAdvanceJobRanks", integer, false, job, boolean);
        var earnedJp = Local(progress, integer);
        var rank = Local(progress, integer);
        var threshold = Local(progress, integer);
        var grid = Local(progress, columns);
        var currentColumn = Local(progress, column);
        var x = Local(progress, integer);
        var y = Local(progress, integer);
        var rowExists = Local(progress, boolean);
        var current = Local(progress, node);
        var cost = Local(progress, integer);
        var id = Local(progress, integer);
        var discoveryLocked = Local(progress, boolean);
        var learnedState = Local(progress, integer);
        il = progress.Body.GetILProcessor();
        var startRow = Instruction.Create(Ldc_I4_0);
        var startColumn = Instruction.Create(Ldloc, grid);
        var checkColumn = Instruction.Create(Ldloc, x);
        var nextColumn = Instruction.Create(Ldloc, x);
        var finish = Instruction.Create(Ldloc, rank);
        var passive = Instruction.Create(Ldarg_0);
        il.Emit(Ldc_I4_1); il.Emit(Stloc, rank);
        il.Emit(Ldarg_1); il.Emit(Brfalse, finish);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Call, earned); il.Emit(Stloc, earnedJp);
        il.Emit(Ldloc, earnedJp); il.Emit(Ldc_I4_0); il.Emit(Ble, finish);
        il.Emit(Ldarg_1); il.Emit(Ldfld, tree); il.Emit(Stloc, grid);
        il.Emit(Ldloc, grid); il.Emit(Brfalse, finish);
        il.Append(startRow); il.Emit(Stloc, rowExists);
        il.Emit(Ldc_I4_0); il.Emit(Stloc, x); il.Emit(Br, checkColumn);
        il.Append(startColumn); il.Emit(Ldloc, x); il.Emit(Ldelem_Ref); il.Emit(Stloc, currentColumn);
        il.Emit(Ldloc, currentColumn); il.Emit(Brfalse, nextColumn);
        il.Emit(Ldloc, y); il.Emit(Ldloc, currentColumn); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Bge, nextColumn);
        il.Emit(Ldc_I4_1); il.Emit(Stloc, rowExists);
        il.Emit(Ldloc, currentColumn); il.Emit(Ldloc, y); il.Emit(Ldelem_Any, node); il.Emit(Stloc, current);
        il.Emit(Ldloc, current); il.Emit(Ldloca, id); il.Emit(Ldloca, discoveryLocked);
        il.Emit(Call, nodeCost); il.Emit(Stloc, cost);
        il.Emit(Ldloc, cost); il.Emit(Ldc_I4_0); il.Emit(Ble, nextColumn);
        il.Emit(Ldloc, threshold); il.Emit(Ldloc, cost); il.Emit(Add); il.Emit(Stloc, threshold);
        il.Emit(Ldloc, earnedJp); il.Emit(Ldloc, threshold); il.Emit(Blt, finish);
        il.Emit(Ldloc, rank); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, rank);
        il.Emit(Ldarg_2); il.Emit(Brfalse, nextColumn);
        il.Emit(Ldarg_0); il.Emit(Ldloc, grid); il.Emit(Ldloc, x); il.Emit(Ldloc, y);
        il.Emit(Call, Method(Type("Field.JobHelper"), "IsNodeLearnable")); il.Emit(Brfalse, nextColumn);
        il.Emit(Ldloc, current); il.Emit(Ldfld, nodeType); il.Emit(Ldc_I4_3); il.Emit(Beq, passive);
        void Learn(string flags, string learn, bool branchTarget)
        {
            if (branchTarget) il.Append(passive);
            else il.Emit(Ldarg_0);
            var canLearn = Instruction.Create(Ldarg_0);
            il.Emit(Ldfld, Field(member, flags)); il.Emit(Ldloc, id); il.Emit(Ldelem_I4); il.Emit(Stloc, learnedState);
            il.Emit(Ldloc, learnedState); il.Emit(Ldc_I4_2); il.Emit(Bge, nextColumn);
            il.Emit(Ldloc, discoveryLocked); il.Emit(Brfalse, canLearn);
            il.Emit(Ldloc, learnedState); il.Emit(Brfalse, nextColumn);
            il.Append(canLearn); il.Emit(Ldloc, id); il.Emit(Call, Method(member, learn));
            il.Emit(Br, nextColumn);
        }
        Learn("LearnedAbilities", "LearnAbility", false);
        Learn("LearnedPassives", "LearnPassive", true);
        il.Append(nextColumn); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, x);
        il.Append(checkColumn); il.Emit(Ldloc, grid); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, startColumn);
        il.Emit(Ldloc, y); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, y);
        il.Emit(Ldloc, rowExists); il.Emit(Brtrue, startRow);
        il.Append(finish); il.Emit(Ret);

        var getRank = Define("HSGetJobRank", integer, false, job);
        il = getRank.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldc_I4_0); il.Emit(Call, progress); il.Emit(Ret);

        var activeMember = Define("HSIsActiveJobMember", boolean, true, member);
        var activeMembers = Field(party.FieldType.Resolve(), "Members");
        var activeSlots = Local(activeMember, activeMembers.FieldType);
        var slot = Local(activeMember, integer);
        il = activeMember.Body.GetILProcessor();
        none = Instruction.Create(Ldc_I4_0);
        found = Instruction.Create(Ldc_I4_1);
        var checkSlots = Instruction.Create(Ldloc, slot);
        var checkSlot = Instruction.Create(Ldloc, activeSlots);
        il.Emit(Ldarg_0); il.Emit(Call, hasProgress); il.Emit(Brfalse, none);
        il.Emit(Ldarg_0); il.Emit(Ldfld, Field(member.BaseType.Resolve(), "IsPresent")); il.Emit(Brfalse, none);
        il.Emit(Ldsfld, party); il.Emit(Ldfld, activeMembers); il.Emit(Stloc, activeSlots);
        il.Emit(Ldloc, activeSlots); il.Emit(Brfalse, none);
        il.Emit(Br, checkSlots);
        il.Append(checkSlot); il.Emit(Ldloc, slot); il.Emit(Ldelem_Ref); il.Emit(Ldarg_0); il.Emit(Beq, found);
        il.Emit(Ldloc, slot); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, slot);
        il.Append(checkSlots); il.Emit(Ldloc, activeSlots); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, checkSlot);
        il.Append(none); il.Emit(Ret);
        il.Append(found); il.Emit(Ret);

        // A native discovery can satisfy a previously earned active-job threshold immediately.
        var refreshDiscovery = Define("HSRefreshDiscoveredJobNodes", voidType, false);
        il = refreshDiscovery.Body.GetILProcessor();
        var noDiscovery = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Ldfld, field); il.Emit(Brfalse, noDiscovery);
        il.Emit(Ldarg_0); il.Emit(Ldarg_0); il.Emit(Ldfld, memberJob); il.Emit(Ldc_I4_1);
        il.Emit(Call, progress); il.Emit(Pop);
        il.Append(noDiscovery);
        foreach (var unlockName in new[] { "UnlockAbility", "UnlockPassive" })
        {
            var unlock = Method(member, unlockName);
            Insert(unlock, unlock.Body.Instructions.Single(i => i.OpCode == Ret),
                Instruction.Create(Ldarg_0), Instruction.Create(Call, refreshDiscovery));
        }

        var collect = Method(jp.FieldType.Resolve(), "CollectJP");
        var catchUp = Define("HSInitializeRecruitProgress", voidType, false);
        var partyType = party.FieldType.Resolve();
        var levels = Field(member, "Levels");
        var level = Field(levels.FieldType.Resolve(), "Level");
        var xpTable = Field(Type("PartyData.CParty"), "EXP_REQ");
        var protagonist = Local(catchUp, member);
        var targetLevel = Local(catchUp, integer);
        var nextLevel = Local(catchUp, integer);
        var missingXp = Local(catchUp, integer);
        var startingJp = Local(catchUp, integer);
        var recruitJob = Local(catchUp, job);
        il = catchUp.Body.GetILProcessor();
        var finishRecruit = Instruction.Create(Ret);
        var countXp = Instruction.Create(Ldloc, missingXp);
        var checkLevel = Instruction.Create(Ldloc, nextLevel);
        var applyXp = Instruction.Create(Ldarg_0);

        // New campaign companions join at the protagonist's level. Stock EXP collection
        // records each growth level under the recruit's own class.
        il.Emit(Ldsfld, party); il.Emit(Ldfld, Field(partyType, "HSOriginHeroId"));
        il.Emit(Ldc_I4, PlayerRosterPatch.PlayerId); il.Emit(Bne_Un, finishRecruit);
        il.Emit(Ldsfld, party); il.Emit(Ldfld, bank);
        il.Emit(Ldc_I4, PlayerRosterPatch.PlayerId); il.Emit(Ldelem_Ref); il.Emit(Stloc, protagonist);
        il.Emit(Ldloc, protagonist); il.Emit(Brfalse, finishRecruit);
        il.Emit(Ldloc, protagonist); il.Emit(Ldfld, levels); il.Emit(Ldfld, level); il.Emit(Stloc, targetLevel);
        il.Emit(Ldarg_0); il.Emit(Ldfld, levels); il.Emit(Ldfld, level); il.Emit(Stloc, nextLevel);
        il.Emit(Br, checkLevel);
        il.Append(countXp); il.Emit(Ldsfld, xpTable); il.Emit(Ldloc, nextLevel); il.Emit(Ldelem_I4);
        il.Emit(Add); il.Emit(Stloc, missingXp);
        il.Emit(Ldloc, nextLevel); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, nextLevel);
        il.Append(checkLevel); il.Emit(Ldloc, targetLevel); il.Emit(Blt, countXp);
        il.Emit(Ldloc, missingXp); il.Emit(Brtrue, applyXp); il.Emit(Ret);
        il.Append(applyXp); il.Emit(Ldfld, levels); il.Emit(Ldloc, missingXp); il.Emit(Ldarg_0);
        il.Emit(Callvirt, Method(levels.FieldType.Resolve(), "CollectExp")); il.Emit(Pop);
        il.Emit(Ldarg_0); il.Emit(Callvirt, Method(member.BaseType.Resolve(), "RecoverAll"));

        // The two guardian tiers grant about 9 JP per 100 EXP. Seed that amount
        // for the recruit's fixed job, then apply the usual learning thresholds.
        il.Emit(Ldloc, missingXp); il.Emit(Ldc_I4, 9); il.Emit(Mul);
        il.Emit(Ldc_I4, 100); il.Emit(Div);
        il.Emit(Ldc_I4, 10000); il.Emit(Call, min); il.Emit(Stloc, startingJp);
        il.Emit(Ldarg_0); il.Emit(Call, initialize);
        il.Emit(Ldarg_0); il.Emit(Ldfld, memberJob); il.Emit(Stloc, recruitJob);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, PlayerRosterPatch.PlayerId); il.Emit(Newarr, integer);
        il.Emit(Stfld, field);
        il.Emit(Ldarg_0); il.Emit(Ldfld, field); il.Emit(Ldloc, recruitJob); il.Emit(Ldfld, jobId);
        il.Emit(Ldloc, startingJp); il.Emit(Stelem_I4);
        il.Emit(Ldarg_0); il.Emit(Ldfld, jp); il.Emit(Ldloc, recruitJob); il.Emit(Ldloc, startingJp);
        il.Emit(Callvirt, collect);
        il.Emit(Ldarg_0); il.Emit(Ldloc, recruitJob); il.Emit(Ldc_I4_1); il.Emit(Call, progress); il.Emit(Pop);
        il.Append(finishRecruit);

        var register = Method(partyType, "HSRegisterHero");
        var storeRecruit = register.Body.Instructions.Single(instruction => instruction.OpCode == Stelem_Ref);
        var newRecruit = register.Body.Variables.Single(variable => variable.VariableType.FullName == member.FullName);
        var registerIl = register.Body.GetILProcessor();
        var loadRecruit = Instruction.Create(Ldloc, newRecruit);
        registerIl.InsertAfter(storeRecruit, loadRecruit);
        registerIl.InsertAfter(loadRecruit, Instruction.Create(Call, catchUp));

        var award = Define("HSAwardOwnJobJP", voidType, true, jp.FieldType, job, integer, member);
        il = award.Body.GetILProcessor();
        var done = Instruction.Create(Ret);
        var store = Instruction.Create(Ldarg_3);
        var show = Instruction.Create(Ldarg_3);
        var readyToCount = Instruction.Create(Ldarg_3);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldarg_2); il.Emit(Callvirt, collect);
        il.Emit(Ldarg_2); il.Emit(Ldc_I4_0); il.Emit(Ble, done);
        il.Emit(Ldarg_3); il.Emit(Call, activeMember); il.Emit(Brfalse, done);
        il.Emit(Ldarg_3); il.Emit(Ldfld, memberJob); il.Emit(Ldarg_1); il.Emit(Bne_Un, done);
        il.Emit(Ldarg_1); il.Emit(Ldfld, jobId); il.Emit(Ldc_I4, 24); il.Emit(Bge_Un, done);
        il.Emit(Ldsfld, battleState); il.Emit(Brfalse, readyToCount);
        il.Emit(Ldsfld, battleState); il.Emit(Ldfld, Field(battleState.FieldType.Resolve(), "IsTraining"));
        il.Emit(Brtrue, done);
        // Previously created RC10 roster records can acquire the missing initialization on their first new reward.
        il.Append(readyToCount); il.Emit(Call, initialize);
        il.Emit(Ldarg_3); il.Emit(Ldfld, field); il.Emit(Brfalse, store);
        il.Emit(Ldarg_3); il.Emit(Ldfld, field); il.Emit(Ldlen); il.Emit(Conv_I4);
        il.Emit(Ldc_I4, 24); il.Emit(Beq, show);
        il.Append(store); il.Emit(Ldc_I4, 24); il.Emit(Newarr, integer); il.Emit(Stfld, field);
        il.Append(show); il.Emit(Ldfld, field); il.Emit(Ldarg_1); il.Emit(Ldfld, jobId);
        il.Emit(Ldelema, integer); il.Emit(Dup); il.Emit(Ldind_I4);
        il.Emit(Ldarg_2); il.Emit(Ldc_I4, 10000); il.Emit(Call, min); il.Emit(Add);
        il.Emit(Ldc_I4, 10000); il.Emit(Call, min); il.Emit(Stind_I4);
        il.Emit(Ldarg_3); il.Emit(Ldarg_1); il.Emit(Ldc_I4_1); il.Emit(Call, progress); il.Emit(Pop);
        il.Append(done);

        var rewardMember = Field(reward, "Member");
        foreach (string name in new[] { "CheckForMasteredJob", "FinishJP", "Update" })
        {
            var phase = Method(reward, name);
            var nativeAward = phase.Body.Instructions.Single(i => i.Operand is MethodReference m && m.FullName == collect.FullName);
            Insert(phase, nativeAward, Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, rewardMember));
            nativeAward.OpCode = Call;
            nativeAward.Operand = award;
        }

        // Omit ally-derived JP for Hollow Star members, even when an ally shares the active job.
        var refreshReward = Method(battleReward, "RefreshContent");
        var peerShare = At(refreshReward, 0x017f);
        var nextPeer = At(refreshReward, 0x01ce);
        foreach (var branch in refreshReward.Body.Instructions.Where(i => ReferenceEquals(i.Operand, nextPeer)))
        {
            if (branch.OpCode == Beq_S) branch.OpCode = Beq;
            if (branch.OpCode == Brfalse_S) branch.OpCode = Brfalse;
        }
        Insert(refreshReward, peerShare,
            Instruction.Create(Ldloc, refreshReward.Body.Variables[12]), Instruction.Create(Call, hasProgress),
            Instruction.Create(Brtrue, nextPeer));

        // Retain the native skill tree for inspection and prevent purchases by Hollow Star members.
        var spend = Method(jp.FieldType.Resolve(), "SpendJP");
        var spendManually = Define("HSSpendManualJobJP", boolean, true, jp.FieldType, job, integer, member);
        il = spendManually.Body.GetILProcessor();
        var allowed = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_3); il.Emit(Call, hasProgress); il.Emit(Brfalse, allowed);
        il.Emit(Ldc_I4_0); il.Emit(Ret);
        il.Append(allowed); il.Emit(Ldarg_1); il.Emit(Ldarg_2); il.Emit(Callvirt, spend); il.Emit(Ret);
        var learnWindow = Type("Window.Field.Learn.WindowLearnAbilitySelect");
        var confirm = Method(learnWindow, "OnPopupConfirmationOK");
        foreach (int offset in new[] { 0x00c4, 0x0170 })
        {
            var call = At(confirm, offset);
            Insert(confirm, call,
                Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(learnWindow, "_member")));
            call.OpCode = Call;
            call.Operand = spendManually;
        }

        // Draw the rank in standard job labels for Hollow Star members.
        var label = Define("HSGetJobRankLabel", text, true, text, member, job);
        var shownRank = Local(label, integer);
        il = label.Body.GetILProcessor();
        var original = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_1); il.Emit(Call, hasProgress); il.Emit(Brfalse, original);
        il.Emit(Ldarg_1); il.Emit(Ldarg_2); il.Emit(Call, getRank); il.Emit(Stloc, shownRank);
        il.Emit(Ldarg_0); il.Emit(Ldstr, "  Rank "); il.Emit(Ldloca, shownRank); il.Emit(Call, toString);
        il.Emit(Call, concat); il.Emit(Ret);
        il.Append(original); il.Emit(Ret);
        var menuJob = Type("Window.Shared.MenuItemJob");
        var draw = Method(menuJob, "Draw");
        foreach (var instruction in draw.Body.Instructions.Where(i => i.OpCode == Brfalse_S))
            instruction.OpCode = Brfalse;
        Insert(draw, At(draw, 0x0059),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(menuJob, "_member")),
            Instruction.Create(Ldarg_0), Instruction.Create(Ldfld, Field(menuJob, "_job")),
            Instruction.Create(Call, label));
    }
}
