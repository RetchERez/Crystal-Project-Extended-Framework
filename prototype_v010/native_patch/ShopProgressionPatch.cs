using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class ShopProgressionPatch
{
    internal static void Apply(ModuleDefinition module, MethodDefinition isEnabled)
    {
        TypeDefinition T(string name) => module.GetType("Sang." + name);
        FieldDefinition F(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        MethodDefinition M(TypeDefinition type, string name, int count) =>
            type.Methods.Single(m => m.Name == name && m.Parameters.Count == count);
        MethodDefinition Add(TypeDefinition type, string name, TypeReference result, bool isStatic, params TypeReference[] args)
        {
            var method = new MethodDefinition(name, MethodAttributes.Assembly | MethodAttributes.HideBySig |
                (isStatic ? MethodAttributes.Static : 0), result);
            foreach (var arg in args) method.Parameters.Add(new ParameterDefinition(arg));
            type.Methods.Add(method);
            method.Body.InitLocals = true;
            return method;
        }
        VariableDefinition Local(MethodDefinition method, TypeReference type)
        {
            var local = new VariableDefinition(type); method.Body.Variables.Add(local); return local;
        }
        void Prefix(MethodDefinition method, params Instruction[] instructions)
        {
            var writer = method.Body.GetILProcessor(); var start = method.Body.Instructions[0];
            foreach (var instruction in instructions) writer.InsertBefore(start, instruction);
        }

        var party = isEnabled.DeclaringType;
        var services = T("SangServices");
        var current = F(services, "Party");
        var bank = F(party, "HSRosterMembers");
        var recruited = F(party, "HSRecruited");
        var member = ((ArrayType)bank.FieldType).ElementType.Resolve();
        var memberLevel = M(member.BaseType.Resolve(), "get_Level", 0);
        var level = Add(party, "HSGetShopLevel", module.TypeSystem.Int32, false);
        var index = Local(level, module.TypeSystem.Int32);
        var maximum = Local(level, module.TypeSystem.Int32);
        var selected = Local(level, member);
        var il = level.Body.GetILProcessor();
        var done = Instruction.Create(Ldloc, maximum);
        var loop = Instruction.Create(Nop);
        var advance = Instruction.Create(Nop);
        il.Emit(Ldc_I4_1); il.Emit(Stloc, maximum);
        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Brfalse, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, recruited); il.Emit(Brfalse, done);
        il.Emit(Ldc_I4_0); il.Emit(Stloc, index);
        il.Append(loop);
        il.Emit(Ldloc, index); il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Bge, done);
        il.Emit(Ldloc, index); il.Emit(Ldarg_0); il.Emit(Ldfld, recruited); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Bge, done);
        il.Emit(Ldarg_0); il.Emit(Ldfld, recruited); il.Emit(Ldloc, index); il.Emit(Ldelem_U1); il.Emit(Brfalse, advance);
        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Ldloc, index); il.Emit(Ldelem_Ref); il.Emit(Stloc, selected);
        il.Emit(Ldloc, selected); il.Emit(Brfalse, advance);
        il.Emit(Ldloc, selected); il.Emit(Callvirt, memberLevel); il.Emit(Ldloc, maximum); il.Emit(Ble, advance);
        il.Emit(Ldloc, selected); il.Emit(Callvirt, memberLevel); il.Emit(Stloc, maximum);
        il.Append(advance); il.Emit(Ldloc, index); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, index); il.Emit(Br, loop);
        il.Append(done); il.Emit(Ret);

        var evaluator = T("Field.ConditionEvaluator");
        var condition = T("SangEntity.SangEntityCondition");
        var inventory = T("SangEntity.ConditionData.ConditionDataInventory");
        var conditionType = M(condition, "get_ConditionType", 0);
        var check = Add(evaluator, "HSCheckShopLevel", module.TypeSystem.Int32, true, condition);
        il = check.Body.GetILProcessor();
        var ordinary = Instruction.Create(Ldc_I4_M1);
        il.Emit(Ldsfld, current); il.Emit(Brfalse, ordinary);
        il.Emit(Ldsfld, current); il.Emit(Call, isEnabled); il.Emit(Brfalse, ordinary);
        il.Emit(Ldarg_0); il.Emit(Brfalse, ordinary);
        il.Emit(Ldarg_0); il.Emit(Callvirt, conditionType); il.Emit(Ldc_I4, 12); il.Emit(Bne_Un, ordinary);
        il.Emit(Ldsfld, current); il.Emit(Call, level);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(condition, "Data")); il.Emit(Castclass, inventory); il.Emit(Ldfld, F(inventory, "Count"));
        il.Emit(Clt); il.Emit(Ldarg_0); il.Emit(Ldfld, F(condition, "IsNegation")); il.Emit(Ceq); il.Emit(Ret);
        il.Append(ordinary); il.Emit(Ret);
        var evaluate = M(evaluator, "EvaluateCondition", 2);
        var result = Local(evaluate, module.TypeSystem.Int32);
        var original = evaluate.Body.Instructions[0];
        Prefix(evaluate, Instruction.Create(Ldarg_0), Instruction.Create(Call, check), Instruction.Create(Stloc, result),
            Instruction.Create(Ldloc, result), Instruction.Create(Ldc_I4_0), Instruction.Create(Blt, original),
            Instruction.Create(Ldloc, result), Instruction.Create(Ret));

        var stock = T("SangEntity.NpcActionData.NpcActionDataShopItem");
        var helper = T("Common.ListHelper");
        // Regional availability is an AND around the existing level gate.
        // Preserve the stock's grade without interpreting a flag as a tier.
        var operation = T("SangEntity.ConditionData.ConditionDataOperation");
        var conditionLevel = Add(helper, "HSShopConditionLevel", module.TypeSystem.Int32, true, condition);
        var leftLevel = Local(conditionLevel, module.TypeSystem.Int32);
        var rightLevel = Local(conditionLevel, module.TypeSystem.Int32);
        il = conditionLevel.Body.GetILProcessor();
        var noLevel = Instruction.Create(Ldc_I4_0);
        var checkOperation = Instruction.Create(Nop);
        il.Emit(Ldarg_0); il.Emit(Brfalse, noLevel);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(condition, "IsNegation")); il.Emit(Brtrue, noLevel);
        il.Emit(Ldarg_0); il.Emit(Callvirt, conditionType); il.Emit(Ldc_I4, 12); il.Emit(Bne_Un, checkOperation);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(condition, "Data")); il.Emit(Castclass, inventory);
        il.Emit(Ldfld, F(inventory, "Count")); il.Emit(Ret);
        il.Append(checkOperation);
        il.Emit(Ldarg_0); il.Emit(Callvirt, conditionType); il.Emit(Ldc_I4_2); il.Emit(Bne_Un, noLevel);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(condition, "Data")); il.Emit(Castclass, operation);
        il.Emit(Ldfld, F(operation, "Op")); il.Emit(Brtrue, noLevel);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(condition, "Data")); il.Emit(Castclass, operation);
        il.Emit(Ldfld, F(operation, "LHS")); il.Emit(Call, conditionLevel); il.Emit(Stloc, leftLevel);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(condition, "Data")); il.Emit(Castclass, operation);
        il.Emit(Ldfld, F(operation, "RHS")); il.Emit(Call, conditionLevel); il.Emit(Stloc, rightLevel);
        var returnLeft = Instruction.Create(Ldloc, leftLevel);
        il.Emit(Ldloc, leftLevel); il.Emit(Ldloc, rightLevel); il.Emit(Bge, returnLeft);
        il.Emit(Ldloc, rightLevel); il.Emit(Ret); il.Append(returnLeft); il.Emit(Ret);
        il.Append(noLevel); il.Emit(Ret);

        var rank = Add(helper, "HSShopStockRank", module.TypeSystem.Int32, true, stock);
        var grade = Local(rank, module.TypeSystem.Int32);
        var cost = Local(rank, module.TypeSystem.Int32);
        var requiredLevel = Local(rank, module.TypeSystem.Int32);
        il = rank.Body.GetILProcessor();
        var items = Instruction.Create(Nop);
        var ranked = Instruction.Create(Nop);
        var rankDone = Instruction.Create(Ldloc, grade);
        var manager = F(services, "SangDataManager");
        var stockId = F(stock, "LootValue");
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(stock, "LootType")); il.Emit(Ldc_I4_2); il.Emit(Bne_Un, items);
        var equipment = F(manager.FieldType.Resolve(), "Equipment");
        var equipmentType = ((ArrayType)equipment.FieldType).ElementType.Resolve();
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, equipment); il.Emit(Ldarg_0); il.Emit(Ldfld, stockId); il.Emit(Ldelem_Ref);
        il.Emit(Ldfld, F(equipmentType, "Level")); il.Emit(Stloc, grade);
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, equipment); il.Emit(Ldarg_0); il.Emit(Ldfld, stockId); il.Emit(Ldelem_Ref);
        il.Emit(Ldfld, F(equipmentType, "Cost")); il.Emit(Stloc, cost); il.Emit(Br, ranked);
        il.Append(items);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(stock, "LootType")); il.Emit(Ldc_I4_1); il.Emit(Bne_Un, ranked);
        var itemArray = F(manager.FieldType.Resolve(), "Items");
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, itemArray); il.Emit(Ldarg_0); il.Emit(Ldfld, stockId); il.Emit(Ldelem_Ref);
        il.Emit(Ldfld, F(((ArrayType)itemArray.FieldType).ElementType.Resolve(), "Cost")); il.Emit(Stloc, cost);
        il.Append(ranked);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(stock, "Condition")); il.Emit(Call, conditionLevel); il.Emit(Stloc, requiredLevel);
        il.Emit(Ldloc, requiredLevel); il.Emit(Ldc_I4_0); il.Emit(Ble, rankDone);
        il.Emit(Ldloc, requiredLevel); il.Emit(Stloc, grade);
        il.Append(rankDone); il.Emit(Ldc_I4, 100000); il.Emit(Mul); il.Emit(Ldloc, cost); il.Emit(OpCodes.Add); il.Emit(Ret);

        var compare = helper.NestedTypes.Single(t => t.Name == "ShopStockTypeLevelComparer").Methods.Single(m => m.Name == "Compare");
        original = compare.Body.Instructions[0];
        result = Local(compare, module.TypeSystem.Int32);
        Prefix(compare,
            Instruction.Create(Ldsfld, current), Instruction.Create(Brfalse, original),
            Instruction.Create(Ldsfld, current), Instruction.Create(Call, isEnabled), Instruction.Create(Brfalse, original),
            Instruction.Create(Ldarg_2), Instruction.Create(Call, rank), Instruction.Create(Ldarg_1), Instruction.Create(Call, rank),
            Instruction.Create(Sub), Instruction.Create(Stloc, result), Instruction.Create(Ldloc, result),
            Instruction.Create(Brfalse, original), Instruction.Create(Ldloc, result), Instruction.Create(Ret));
    }
}
