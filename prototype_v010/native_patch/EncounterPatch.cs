using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class EncounterPatch
{
    private const int MapWidth = 256;
    private const int TravelBiome = 185;
    private const int SeaZone = 9;
    private const int FirstTroop = 2120;

    internal static void Apply(ModuleDefinition module, MethodDefinition isEnabled, string grid)
    {
        if (grid.Length != MapWidth * MapWidth || grid.Any(tile => tile is < 'a' or > 'j'))
            throw new InvalidDataException("Unsupported overworld encounter grid");

        TypeDefinition Type(string name) => module.GetType(name) ?? throw new InvalidDataException(name);
        var spark = Type("Sang.Field.Entity.EntitySpark");
        var physics = Type("Sang.Field.PhysicsEntity");
        var services = Type("Sang.SangServices");
        var party = Field(services, "Party");
        var processor = Type("Sang.Field.EntityAction.EntityActionProcessor");
        var action = Type("Sang.Field.EntityAction.EntityAction");
        var player = Type("Sang.Field.Player");
        var fieldState = Field(services, "FieldState");
        var pos = Field(physics, "Pos");
        var coord = Field(physics, "Coord");
        var playerEntity = Field(player, "Entity");
        var sparkEntity = Field(spark.BaseType.Resolve(), "Entity");
        var troopLookup = Method(spark, "GetTroopData");
        var gameRandom = Field(Type("Sang.GameSystem"), "Random");
        var next = (MethodReference)troopLookup.Body.Instructions.Select(i => i.Operand).Single(
            op => op is MethodReference m && m.Name == "Next" && m.Parameters.Count == 2);
        var stringChar = new MethodReference("get_Chars", module.TypeSystem.Char, module.TypeSystem.String) { HasThis = true };
        stringChar.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));

        var modeState = AddField(processor, "_hsTravelMode", module.TypeSystem.Int32);
        var lastX = AddField(processor, "_hsLastTravelX", module.TypeSystem.Int32);
        var lastZ = AddField(processor, "_hsLastTravelZ", module.TypeSystem.Int32);
        var remaining = AddField(processor, "_hsTravelSteps", module.TypeSystem.Int32);
        var troopOverride = new FieldDefinition("HSTravelTroop", FieldAttributes.Assembly, troopLookup.ReturnType);
        spark.Fields.Add(troopOverride);

        // A transient spark uses the regular field battle transition and lifecycle.
        var troopStart = troopLookup.Body.Instructions[0];
        InsertBefore(troopLookup, troopStart,
            I(OpCodes.Ldarg_0), I(OpCodes.Ldfld, troopOverride), I(OpCodes.Brfalse, troopStart),
            I(OpCodes.Ldarg_0), I(OpCodes.Ldfld, troopOverride), I(OpCodes.Ret));

        var zoneAt = AddMethod(processor, "HSGetTravelZone", module.TypeSystem.Int32, true,
            module.TypeSystem.Int32, module.TypeSystem.Int32);
        var zoneIL = zoneAt.Body.GetILProcessor();
        var noZone = I(OpCodes.Ldc_I4_0);
        foreach (var arg in new[] { OpCodes.Ldarg_0, OpCodes.Ldarg_1 })
        {
            zoneIL.Emit(arg); zoneIL.Emit(OpCodes.Ldc_I4, MapWidth); zoneIL.Emit(OpCodes.Bge_Un, noZone);
        }
        zoneIL.Emit(OpCodes.Ldstr, grid);
        zoneIL.Emit(OpCodes.Ldarg_1); zoneIL.Emit(OpCodes.Ldc_I4, MapWidth); zoneIL.Emit(OpCodes.Mul);
        zoneIL.Emit(OpCodes.Ldarg_0); zoneIL.Emit(OpCodes.Add); zoneIL.Emit(OpCodes.Call, stringChar);
        zoneIL.Emit(OpCodes.Ldc_I4, 'a'); zoneIL.Emit(OpCodes.Sub); zoneIL.Emit(OpCodes.Ret);
        zoneIL.Append(noZone); zoneIL.Emit(OpCodes.Ret);

        var reset = AddMethod(processor, "HSResetTravelEncounters", module.TypeSystem.Void, false);
        var resetIL = reset.Body.GetILProcessor();
        resetIL.Emit(OpCodes.Ldarg_0); resetIL.Emit(OpCodes.Ldc_I4_0); resetIL.Emit(OpCodes.Stfld, modeState);
        resetIL.Emit(OpCodes.Ret);
        var setup = Method(processor, "Setup");
        InsertBefore(setup, setup.Body.Instructions[0], I(OpCodes.Ldarg_0), I(OpCodes.Call, reset));

        var roll = AddMethod(processor, "HSRollTravelTroop", module.TypeSystem.Int32, false,
            module.TypeSystem.Int32, module.TypeSystem.Int32, module.TypeSystem.Int32);
        var rollIL = roll.Body.GetILProcessor();
        var zone = Local(roll, module.TypeSystem.Int32);
        var interval = Local(roll, module.TypeSystem.Int32);
        var ready = I(OpCodes.Nop);
        var advance = I(OpCodes.Nop);
        var sameMode = I(OpCodes.Nop);
        var land = I(OpCodes.Nop);
        var stopRoll = I(OpCodes.Ldc_I4_0);
        var clear = I(OpCodes.Ldarg_0);
        var sampleInterval = I(OpCodes.Ldsfld, gameRandom);
        var newBaseline = I(OpCodes.Ldarg_0);
        rollIL.Emit(OpCodes.Ldarg_1); rollIL.Emit(OpCodes.Ldarg_2); rollIL.Emit(OpCodes.Call, zoneAt); rollIL.Emit(OpCodes.Stloc, zone);
        rollIL.Emit(OpCodes.Ldarg_3); rollIL.Emit(OpCodes.Ldc_I4_5); rollIL.Emit(OpCodes.Bne_Un, land);
        rollIL.Emit(OpCodes.Ldloc, zone); rollIL.Emit(OpCodes.Ldc_I4, SeaZone); rollIL.Emit(OpCodes.Bne_Un, clear);
        rollIL.Emit(OpCodes.Ldc_I4, 46); rollIL.Emit(OpCodes.Stloc, interval); rollIL.Emit(OpCodes.Br, ready);
        rollIL.Append(land);
        rollIL.Emit(OpCodes.Ldarg_3); rollIL.Emit(OpCodes.Brtrue, clear);
        rollIL.Emit(OpCodes.Ldloc, zone); rollIL.Emit(OpCodes.Brfalse, clear);
        rollIL.Emit(OpCodes.Ldloc, zone); rollIL.Emit(OpCodes.Ldc_I4, SeaZone); rollIL.Emit(OpCodes.Beq, clear);
        rollIL.Emit(OpCodes.Ldc_I4, 30); rollIL.Emit(OpCodes.Stloc, interval);
        rollIL.Append(ready);
        rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Ldfld, modeState);
        rollIL.Emit(OpCodes.Ldarg_3); rollIL.Emit(OpCodes.Ldc_I4_1); rollIL.Emit(OpCodes.Add);
        rollIL.Emit(OpCodes.Beq, sameMode); rollIL.Emit(OpCodes.Br, newBaseline);
        rollIL.Append(sameMode);
        rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Ldfld, lastX); rollIL.Emit(OpCodes.Ldarg_1);
        rollIL.Emit(OpCodes.Bne_Un, advance);
        rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Ldfld, lastZ); rollIL.Emit(OpCodes.Ldarg_2);
        rollIL.Emit(OpCodes.Beq, stopRoll);
        rollIL.Append(advance);
        // The modular deltas count a seam crossing as walking and reject teleports.
        foreach (var (last, arg) in new[] { (lastX, OpCodes.Ldarg_1), (lastZ, OpCodes.Ldarg_2) })
        {
            rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Ldfld, last);
            rollIL.Emit(arg); rollIL.Emit(OpCodes.Sub); rollIL.Emit(OpCodes.Ldc_I4_1); rollIL.Emit(OpCodes.Add);
            rollIL.Emit(OpCodes.Ldc_I4, MapWidth - 1); rollIL.Emit(OpCodes.And); rollIL.Emit(OpCodes.Ldc_I4_2);
            rollIL.Emit(OpCodes.Bgt_Un, newBaseline);
            // The second delta must also be valid before updating either axis.
        }
        SavePosition(rollIL, lastX, lastZ);
        rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Ldfld, remaining);
        rollIL.Emit(OpCodes.Ldc_I4_1); rollIL.Emit(OpCodes.Sub); rollIL.Emit(OpCodes.Stfld, remaining);
        rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Ldfld, remaining); rollIL.Emit(OpCodes.Brtrue, stopRoll);
        rollIL.Emit(OpCodes.Ldarg_0); rollIL.Emit(OpCodes.Call, reset);
        rollIL.Emit(OpCodes.Ldc_I4, FirstTroop); rollIL.Emit(OpCodes.Ldloc, zone); rollIL.Emit(OpCodes.Ldc_I4_1);
        rollIL.Emit(OpCodes.Sub); rollIL.Emit(OpCodes.Ldc_I4_2); rollIL.Emit(OpCodes.Mul); rollIL.Emit(OpCodes.Add);
        rollIL.Emit(OpCodes.Ldsfld, gameRandom); rollIL.Emit(OpCodes.Ldc_I4_0); rollIL.Emit(OpCodes.Ldc_I4_4);
        rollIL.Emit(OpCodes.Callvirt, next); rollIL.Emit(OpCodes.Ldc_I4_3); rollIL.Emit(OpCodes.Ceq);
        rollIL.Emit(OpCodes.Add); rollIL.Emit(OpCodes.Ret);
        rollIL.Append(newBaseline); rollIL.Emit(OpCodes.Ldarg_3); rollIL.Emit(OpCodes.Ldc_I4_1);
        rollIL.Emit(OpCodes.Add); rollIL.Emit(OpCodes.Stfld, modeState);
        SavePosition(rollIL, lastX, lastZ);
        rollIL.Emit(OpCodes.Ldarg_0); rollIL.Append(sampleInterval); rollIL.Emit(OpCodes.Ldloc, interval);
        rollIL.Emit(OpCodes.Ldloc, interval); rollIL.Emit(OpCodes.Ldc_I4, 21); rollIL.Emit(OpCodes.Add);
        rollIL.Emit(OpCodes.Callvirt, next); rollIL.Emit(OpCodes.Stfld, remaining);
        rollIL.Emit(OpCodes.Br, stopRoll);
        rollIL.Append(clear); rollIL.Emit(OpCodes.Call, reset);
        rollIL.Append(stopRoll); rollIL.Emit(OpCodes.Ret);

        var queue = AddMethod(processor, "HSCheckTravelEncounter", module.TypeSystem.Void, false);
        var queueIL = queue.Body.GetILProcessor();
        var currentPlayer = Local(queue, player);
        var body = Local(queue, physics);
        var troopId = Local(queue, module.TypeSystem.Int32);
        var travelSpark = Local(queue, spark);
        var troopData = Local(queue, troopLookup.ReturnType);
        var modIdMap = Type("Sang.PartyData.ModIDMap");
        var troopMapField = Field(modIdMap, "Troops");
        var troopMap = Local(queue, troopMapField.FieldType);
        var mods = Field(party.FieldType.Resolve(), "Mods");
        var helpers = Type("Sang.PartyData.HMods");
        var mapTroop = helpers.Methods.Single(m => m.Name == "Map" && m.Parameters.Count == 2
                                                 && m.Parameters[1].ParameterType.FullName == "System.Int32&");
        var troops = Local(queue, new ArrayType(troopLookup.ReturnType));
        var done = I(OpCodes.Ret);
        var resetQueue = I(OpCodes.Ldarg_0);
        var hasFooting = I(OpCodes.Nop);
        queueIL.Emit(OpCodes.Ldsfld, party); queueIL.Emit(OpCodes.Brfalse, resetQueue);
        queueIL.Emit(OpCodes.Ldsfld, party); queueIL.Emit(OpCodes.Callvirt, isEnabled); queueIL.Emit(OpCodes.Brfalse, resetQueue);
        queueIL.Emit(OpCodes.Ldarg_0); queueIL.Emit(OpCodes.Call, Method(processor, "get_IsBusy")); queueIL.Emit(OpCodes.Brtrue, done);
        queueIL.Emit(OpCodes.Ldsfld, fieldState); queueIL.Emit(OpCodes.Ldfld, Field(fieldState.FieldType.Resolve(), "IsPaused"));
        queueIL.Emit(OpCodes.Brtrue, done);
        queueIL.Emit(OpCodes.Ldarg_0); queueIL.Emit(OpCodes.Ldfld, Field(processor, "_player")); queueIL.Emit(OpCodes.Stloc, currentPlayer);
        queueIL.Emit(OpCodes.Ldloc, currentPlayer); queueIL.Emit(OpCodes.Ldfld, playerEntity); queueIL.Emit(OpCodes.Stloc, body);
        queueIL.Emit(OpCodes.Ldloc, body); queueIL.Emit(OpCodes.Ldfld, Field(physics, "BiomeID"));
        queueIL.Emit(OpCodes.Ldc_I4, TravelBiome); queueIL.Emit(OpCodes.Bne_Un, resetQueue);
        foreach (var (height, branch) in new[] { (228f, OpCodes.Blt_Un), (232f, OpCodes.Bgt_Un) })
        {
            queueIL.Emit(OpCodes.Ldloc, body); queueIL.Emit(OpCodes.Ldflda, pos);
            queueIL.Emit(OpCodes.Ldfld, module.ImportReference(Field(pos.FieldType.Resolve(), "Y")));
            queueIL.Emit(OpCodes.Ldc_R4, height); queueIL.Emit(branch, resetQueue);
        }
        queueIL.Emit(OpCodes.Ldloc, body); queueIL.Emit(OpCodes.Ldfld, Field(physics, "IsDrowning")); queueIL.Emit(OpCodes.Brtrue, resetQueue);
        queueIL.Emit(OpCodes.Ldloc, currentPlayer); queueIL.Emit(OpCodes.Callvirt, Method(player, "GetMountType"));
        queueIL.Emit(OpCodes.Brtrue, hasFooting);
        queueIL.Emit(OpCodes.Ldloc, body); queueIL.Emit(OpCodes.Ldfld, Field(physics, "IsGrounded"));
        queueIL.Emit(OpCodes.Brfalse, done);
        queueIL.Append(hasFooting);
        queueIL.Emit(OpCodes.Ldarg_0);
        foreach (var axis in new[] { "X", "Z" })
        {
            queueIL.Emit(OpCodes.Ldloc, body); queueIL.Emit(OpCodes.Ldflda, coord);
            queueIL.Emit(OpCodes.Ldfld, Field(coord.FieldType.Resolve(), axis));
        }
        queueIL.Emit(OpCodes.Ldloc, currentPlayer); queueIL.Emit(OpCodes.Callvirt, Method(player, "GetMountType"));
        queueIL.Emit(OpCodes.Call, roll); queueIL.Emit(OpCodes.Stloc, troopId);
        queueIL.Emit(OpCodes.Ldloc, troopId); queueIL.Emit(OpCodes.Brfalse, done);
        queueIL.Emit(OpCodes.Ldsfld, party); queueIL.Emit(OpCodes.Ldfld, mods);
        queueIL.Emit(OpCodes.Callvirt, Method(mods.FieldType.Resolve(), "GetIDMapsList"));
        queueIL.Emit(OpCodes.Ldstr, "c9ae41e4-b58e-4979-a186-5e6bf667e4ac");
        queueIL.Emit(OpCodes.Call, Method(helpers, "GetIDMap"));
        var mapped = I(OpCodes.Ldfld, troopMapField);
        queueIL.Emit(OpCodes.Dup); queueIL.Emit(OpCodes.Brtrue, mapped); queueIL.Emit(OpCodes.Pop); queueIL.Emit(OpCodes.Ret);
        queueIL.Append(mapped); queueIL.Emit(OpCodes.Stloc, troopMap);
        queueIL.Emit(OpCodes.Ldloc, troopMap); queueIL.Emit(OpCodes.Ldloc, troopId);
        queueIL.Emit(OpCodes.Callvirt, Method(troopMapField.FieldType.Resolve(), "ContainsOriginalID"));
        queueIL.Emit(OpCodes.Brfalse, done);
        queueIL.Emit(OpCodes.Ldloc, troopMap); queueIL.Emit(OpCodes.Ldloca, troopId); queueIL.Emit(OpCodes.Call, mapTroop);
        var dataManager = Field(services, "SangDataManager");
        queueIL.Emit(OpCodes.Ldsfld, dataManager); queueIL.Emit(OpCodes.Ldfld, Field(dataManager.FieldType.Resolve(), "Troops"));
        queueIL.Emit(OpCodes.Stloc, troops);
        queueIL.Emit(OpCodes.Ldloc, troopId); queueIL.Emit(OpCodes.Ldloc, troops); queueIL.Emit(OpCodes.Ldlen);
        queueIL.Emit(OpCodes.Conv_I4); queueIL.Emit(OpCodes.Bge_Un, done);
        queueIL.Emit(OpCodes.Ldloc, troops); queueIL.Emit(OpCodes.Ldloc, troopId);
        queueIL.Emit(OpCodes.Ldelem_Ref); queueIL.Emit(OpCodes.Stloc, troopData);
        queueIL.Emit(OpCodes.Ldloc, troopData); queueIL.Emit(OpCodes.Brfalse, done);
        queueIL.Emit(OpCodes.Ldloc, body);
        var world = Field(physics, "_world");
        queueIL.Emit(OpCodes.Call, AddWorldGetter());
        queueIL.Emit(OpCodes.Newobj, Method(spark, ".ctor")); queueIL.Emit(OpCodes.Stloc, travelSpark);
        queueIL.Emit(OpCodes.Ldloc, travelSpark); queueIL.Emit(OpCodes.Ldloc, troopData); queueIL.Emit(OpCodes.Stfld, troopOverride);
        queueIL.Emit(OpCodes.Ldloc, travelSpark); queueIL.Emit(OpCodes.Ldfld, sparkEntity);
        queueIL.Emit(OpCodes.Ldloc, body); queueIL.Emit(OpCodes.Ldfld, pos); queueIL.Emit(OpCodes.Stfld, pos);
        queueIL.Emit(OpCodes.Ldarg_0); queueIL.Emit(OpCodes.Ldarg_0); queueIL.Emit(OpCodes.Call, Method(processor, "GetPooledAction"));
        queueIL.Emit(OpCodes.Dup); queueIL.Emit(OpCodes.Ldloc, travelSpark);
        queueIL.Emit(OpCodes.Callvirt, action.Methods.Single(m => m.Name == "Setup" && m.Parameters.Count == 1
                                                                && m.Parameters[0].ParameterType.FullName == spark.FullName));
        queueIL.Emit(OpCodes.Call, Method(processor, "QueueAction")); queueIL.Emit(OpCodes.Ret);
        queueIL.Append(resetQueue); queueIL.Emit(OpCodes.Call, reset); queueIL.Append(done);

        MethodDefinition AddWorldGetter()
        {
            var getter = AddMethod(physics, "HSGetTravelWorld", world.FieldType, false);
            getter.IsAssembly = true;
            var il = getter.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, world); il.Emit(OpCodes.Ret);
            return getter;
        }

        var update = Method(processor, "Update");
        var contextSwitch = update.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "CheckForContextSwitch");
        InsertBefore(update, contextSwitch.Next, I(OpCodes.Ldarg_0), I(OpCodes.Call, queue));

        ApplyPatrolTextures(module, spark, party, isEnabled);
    }

    private static void ApplyPatrolTextures(ModuleDefinition module, TypeDefinition spark, FieldDefinition party,
        MethodDefinition isEnabled)
    {
        var data = Field(spark, "_data");
        var profile = Field(data.FieldType.Resolve(), "Name");
        var pages = Field(spark, "_troopPages");
        var page = ((ArrayType)pages.FieldType).ElementType.Resolve();
        var texture = Field(spark, "_texture");
        var cache = Method(module.GetType("Sang.Gfx.Cache"), "Texture");
        var name = new MethodReference("Concat", module.TypeSystem.String, module.TypeSystem.String);
        name.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        name.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        var nameEquals = new MethodReference("op_Equality", module.TypeSystem.Boolean, module.TypeSystem.String);
        nameEquals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        nameEquals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        var services = module.GetType("Sang.SangServices");
        var manager = Field(services, "SangDataManager");
        var troops = Field(manager.FieldType.Resolve(), "Troops");
        var troop = ((ArrayType)troops.FieldType).ElementType.Resolve();
        var refresh = Method(spark, "RefreshDifficultyRating");
        var end = refresh.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
        var drawMonster = I(OpCodes.Ldarg_0);
        var key = Local(refresh, module.TypeSystem.String);
        var troopRecord = Local(refresh, troop);
        InsertBefore(refresh, end,
            I(OpCodes.Ldsfld, party), I(OpCodes.Brfalse, end),
            I(OpCodes.Ldsfld, party), I(OpCodes.Callvirt, isEnabled), I(OpCodes.Brfalse, end),
            I(OpCodes.Ldarg_0), I(OpCodes.Ldfld, data), I(OpCodes.Ldfld, profile), I(OpCodes.Stloc, key),
            I(OpCodes.Ldloc, key), I(OpCodes.Ldstr, "Dungeon patrol"), I(OpCodes.Call, nameEquals), I(OpCodes.Brtrue, drawMonster),
            I(OpCodes.Ldloc, key), I(OpCodes.Ldstr, "Roadside wildlife"), I(OpCodes.Call, nameEquals), I(OpCodes.Brfalse, end),
            drawMonster, I(OpCodes.Ldfld, pages), I(OpCodes.Ldlen), I(OpCodes.Brfalse, end),
            I(OpCodes.Ldsfld, manager), I(OpCodes.Ldfld, troops),
            I(OpCodes.Ldarg_0), I(OpCodes.Ldfld, pages), I(OpCodes.Ldc_I4_0), I(OpCodes.Ldelema, page),
            I(OpCodes.Ldfld, Field(page, "TroopID")), I(OpCodes.Ldelem_Ref), I(OpCodes.Stloc, troopRecord),
            I(OpCodes.Ldloc, troopRecord), I(OpCodes.Brfalse, end),
            I(OpCodes.Ldarg_0), I(OpCodes.Ldstr, "Actor/HS_Patrol_"),
            I(OpCodes.Ldloc, troopRecord), I(OpCodes.Ldfld, Field(troop, "SortOrder")), I(OpCodes.Box, module.TypeSystem.Int32),
            I(OpCodes.Call, name), I(OpCodes.Call, cache), I(OpCodes.Stfld, texture));
    }

    private static void SavePosition(ILProcessor il, FieldDefinition x, FieldDefinition z)
    {
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, x);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Stfld, z);
    }

    private static MethodDefinition AddMethod(TypeDefinition type, string name, TypeReference result, bool isStatic,
        params TypeReference[] parameters)
    {
        var attrs = MethodAttributes.Private | MethodAttributes.HideBySig;
        if (isStatic) attrs |= MethodAttributes.Static;
        var method = new MethodDefinition(name, attrs, result);
        foreach (var parameter in parameters) method.Parameters.Add(new ParameterDefinition(parameter));
        type.Methods.Add(method);
        return method;
    }

    private static FieldDefinition AddField(TypeDefinition type, string name, TypeReference fieldType)
    {
        var field = new FieldDefinition(name, FieldAttributes.Private, fieldType);
        type.Fields.Add(field);
        return field;
    }

    private static VariableDefinition Local(MethodDefinition method, TypeReference type)
    {
        method.Body.InitLocals = true;
        var variable = new VariableDefinition(type);
        method.Body.Variables.Add(variable);
        return variable;
    }

    private static MethodDefinition Method(TypeDefinition type, string name) => type.Methods.Single(m => m.Name == name);
    private static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
    private static Instruction I(OpCode op) => Instruction.Create(op);
    private static Instruction I(OpCode op, int value) => Instruction.Create(op, value);
    private static Instruction I(OpCode op, string value) => Instruction.Create(op, value);
    private static Instruction I(OpCode op, Instruction target) => Instruction.Create(op, target);
    private static Instruction I(OpCode op, MethodReference method) => Instruction.Create(op, method);
    private static Instruction I(OpCode op, FieldReference field) => Instruction.Create(op, field);
    private static Instruction I(OpCode op, TypeReference type) => Instruction.Create(op, type);
    private static Instruction I(OpCode op, VariableDefinition local) => Instruction.Create(op, local);

    private static void InsertBefore(MethodDefinition method, Instruction target, params Instruction[] instructions)
    {
        var il = method.Body.GetILProcessor();
        foreach (var instruction in instructions) il.InsertBefore(target, instruction);
    }
}
