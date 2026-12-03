using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Entry-stable, save-persistent campaign encounter budgets. All combat changes
// use private monster copies; stock data and the two tutorial fights are untouched.
// Normal is tuned for four members, with three supported. Boss budgets retain
// a three-member floor for optional solo attempts; authored AI stays unchanged.
// Basic-to-advanced gear HP sensitivity is verified <=25% on the native matrix.
// A separate downward unarmed safety ceiling can differ more sharply from basic
// gear; it is not the ordinary upgrade benchmark. Strong weapons and armor keep
// their actual native combat advantages. Cleared-region trash rewards are25%.
internal static class DungeonScalingPatch
{
    public static void Apply(ModuleDefinition module, MethodDefinition enabled)
    {
        TypeDefinition T(string n) => module.GetType("Sang." + n);
        FieldDefinition F(TypeDefinition t, string n)
        {
            for (var current = t; current != null; current = current.BaseType?.Resolve())
                if (current.Fields.FirstOrDefault(f => f.Name == n) is { } field) return field;
            throw new InvalidDataException(t.FullName + "." + n);
        }
        MethodDefinition M(TypeDefinition t, string n, int count = 0) => t.Methods.Single(m => m.Name == n && m.Parameters.Count == count);
        MethodDefinition Add(TypeDefinition owner, string name, TypeReference result, bool stat, params TypeReference[] args)
        {
            var method = new MethodDefinition(name, MethodAttributes.Assembly | MethodAttributes.HideBySig |
                (stat ? MethodAttributes.Static : 0), result);
            foreach (var arg in args) method.Parameters.Add(new ParameterDefinition(arg));
            owner.Methods.Add(method); method.Body.InitLocals = true; return method;
        }
        VariableDefinition Local(MethodDefinition m, TypeReference t) { var v = new VariableDefinition(t); m.Body.Variables.Add(v); return v; }
        var integer = module.TypeSystem.Int32; var array = new ArrayType(integer);
        var party = enabled.DeclaringType; var services = T("SangServices"); var currentParty = F(services, "Party");
        var manager = F(services, "SangDataManager"); var monster = T("Battle.BattlerMonster"); var member = T("Battle.BattlerMember");
        var battler = T("Battle.BattlerBase"); var statsType = T("Battle.BattlerStats"); var dataType = T("SangData.SangMonster");
        var data = F(monster, "_data"); var members = F(party, "Members"); var stats = F(battler, "Stats");
        var mods = F(party, "Mods"); var mappingType = T("PartyData.ModIDMap"); var mapList = T("PartyData.ModIDMapList");
        var originalMonsterIDs = Enumerable.Range(0, 8).SelectMany(i => new[] { 1900 + i * 10, 1901 + i * 10, 1902 + i * 10 })
            .Concat(Enumerable.Range(2120, 18)).Append(1990).ToArray();
        var snapshot = new FieldDefinition("HSDungeonSnapshot", FieldAttributes.Public, array);
        var json = F(party, "History").CustomAttributes.Single(a => a.AttributeType.Name == "JsonPropertyAttribute");
        snapshot.CustomAttributes.Add(new CustomAttribute(module.ImportReference(json.Constructor))); party.Fields.Add(snapshot);
        var damageRate = new FieldDefinition("HSDungeonDamageRate", FieldAttributes.Assembly, integer); monster.Fields.Add(damageRate);
        var originalData = new FieldDefinition("HSDungeonSourceData", FieldAttributes.Assembly, dataType); monster.Fields.Add(originalData);

        var clamp = Add(party, "HSScaleClamp", integer, true, integer, integer, integer);
        var il = clamp.Body.GetILProcessor(); var upper = Instruction.Create(Ldarg_0); var value = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Bge, upper); il.Emit(Ldarg_1); il.Emit(Ret); il.Append(upper);
        il.Emit(Ldarg_2); il.Emit(Ble, value); il.Emit(Ldarg_2); il.Emit(Ret); il.Append(value); il.Emit(Ret);
        void Clamp(ILProcessor writer, int min, int max) { writer.Emit(Ldc_I4, min); writer.Emit(Ldc_I4, max); writer.Emit(Call, clamp); }

        var getMap = Add(party, "HSScaleMap", mappingType, false);
        il = getMap.Body.GetILProcessor(); var noMap = Instruction.Create(Ldnull);
        il.Emit(Ldarg_0); il.Emit(Ldfld, mods); il.Emit(Brfalse, noMap);
        il.Emit(Ldarg_0); il.Emit(Ldfld, mods); il.Emit(Callvirt, M(mods.FieldType.Resolve(), "GetIDMapsList"));
        il.Emit(Ldstr, "c9ae41e4-b58e-4979-a186-5e6bf667e4ac"); il.Emit(Call, M(T("PartyData.HMods"), "GetIDMap", 2)); il.Emit(Ret);
        il.Append(noMap); il.Emit(Ret);
        var original = Add(party, "HSScaleOriginalID", integer, true, mapList, integer);
        var cursor = Local(original, integer); var displaced = Local(original, integer); il = original.Body.GetILProcessor();
        // Native maps omit unchanged IDs, including all overwritten biome slots.
        // Callers first require the enabled campaign and its actual map object.
        var originalCheck = Instruction.Create(Ldloc, cursor); var originalNext = Instruction.Create(Ldloc, cursor); var notMapped = Instruction.Create(Ldloc, displaced);
        var inspectOriginal = Instruction.Create(Ldarg_0); var identity = Instruction.Create(Ldarg_1);
        il.Emit(Ldarg_0); il.Emit(Brfalse, notMapped); il.Emit(Ldc_I4_0); il.Emit(Stloc, cursor); il.Emit(Br, originalCheck);
        var originalLoop = Instruction.Create(Ldarg_0); il.Append(originalLoop);
        il.Emit(Ldloc, cursor); il.Emit(Callvirt, M(mapList, "get_Item", 1)); il.Emit(Ldfld, F(T("PartyData.ModIDMapListItem"), "NewID"));
        il.Emit(Ldarg_1); il.Emit(Bne_Un, inspectOriginal);
        il.Emit(Ldarg_0); il.Emit(Ldloc, cursor); il.Emit(Callvirt, M(mapList, "get_Item", 1));
        il.Emit(Ldfld, F(T("PartyData.ModIDMapListItem"), "OriginalID")); il.Emit(Ret);
        il.Append(inspectOriginal); il.Emit(Ldloc, cursor); il.Emit(Callvirt, M(mapList, "get_Item", 1));
        il.Emit(Ldfld, F(T("PartyData.ModIDMapListItem"), "OriginalID")); il.Emit(Ldarg_1); il.Emit(Bne_Un, originalNext);
        il.Emit(Ldc_I4_1); il.Emit(Stloc, displaced);
        il.Append(originalNext); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, cursor);
        il.Append(originalCheck); il.Emit(Ldarg_0); il.Emit(Callvirt, M(mapList, "get_Count")); il.Emit(Blt, originalLoop);
        il.Append(notMapped); il.Emit(Brfalse, identity); il.Emit(Ldc_I4_M1); il.Emit(Ret); il.Append(identity); il.Emit(Ret);

        var region = Add(party, "HSScaleDungeonRegion", integer, false, integer);
        var regionMap = Local(region, mappingType); var biome = Local(region, integer); il = region.Body.GetILProcessor();
        var outside = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldarg_0); il.Emit(Call, getMap); il.Emit(Stloc, regionMap); il.Emit(Ldloc, regionMap); il.Emit(Brfalse, outside);
        il.Emit(Ldloc, regionMap); il.Emit(Ldfld, F(mappingType, "Biomes")); il.Emit(Ldarg_1); il.Emit(Call, original); il.Emit(Stloc, biome);
        var dungeonPairs = new[] { new[] { 157, 166 }, new[] { 154, 163 }, new[] { 152, 161 }, new[] { 153, 162 },
                                  new[] { 150, 159 }, new[] { 155, 164 }, new[] { 156, 165 }, new[] { 151, 160 }, new[] { 184 } };
        for (int index = 0; index < dungeonPairs.Length; index++)
            foreach (int identifier in dungeonPairs[index])
            {
                var next = Instruction.Create(Nop); il.Emit(Ldloc, biome); il.Emit(Ldc_I4, identifier); il.Emit(Bne_Un, next);
                il.Emit(Ldc_I4, index + 1); il.Emit(Ret); il.Append(next);
            }
        il.Append(outside); il.Emit(Ret);

        // [region, mean level, active count], then four compact immutable member
        // snapshots: level,13 stats,basic ability,job,roster identity,equipment hash.
        string[] statNames = { "HP", "MP", "PAtk", "PDef", "MDef", "Str", "Vit", "Dex", "Agi", "Mnd", "Spi", "Spd", "Lck" };
        const int stride = 18, length = 3 + 4 * stride;
        var equipmentHash = Add(party, "HSScaleEquipmentHash", integer, true, member);
        var hash = Local(equipmentHash, integer); var equipmentIndex = Local(equipmentHash, integer);
        il = equipmentHash.Body.GetILProcessor(); var hashCheck = Instruction.Create(Ldloc, equipmentIndex); var hashNext = Instruction.Create(Ldloc, equipmentIndex);
        il.Emit(Ldc_I4, 17); il.Emit(Stloc, hash); il.Emit(Ldc_I4_0); il.Emit(Stloc, equipmentIndex); il.Emit(Br, hashCheck);
        var hashLoop = Instruction.Create(Ldarg_0); il.Append(hashLoop);
        il.Emit(Ldfld, F(member, "Equipment")); il.Emit(Ldloc, equipmentIndex); il.Emit(Ldelem_Ref); il.Emit(Brfalse, hashNext);
        il.Emit(Ldloc, hash); il.Emit(Ldc_I4, 31); il.Emit(Mul);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(member, "Equipment")); il.Emit(Ldloc, equipmentIndex); il.Emit(Ldelem_Ref);
        il.Emit(Ldfld, F(T("SangData.SangEquipment"), "ID")); il.Emit(OpCodes.Add); il.Emit(Stloc, hash);
        il.Append(hashNext); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, equipmentIndex);
        il.Append(hashCheck); il.Emit(Ldarg_0); il.Emit(Ldfld, F(member, "Equipment")); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, hashLoop);
        il.Emit(Ldloc, hash); il.Emit(Ret);

        var capture = Add(party, "HSCaptureDungeonStrength", array, false, integer);
        var captured = Local(capture, array); var count = Local(capture, integer); var slot = Local(capture, integer); var who = Local(capture, member);
        var start = Local(capture, integer); il = capture.Body.GetILProcessor();
        void Store(int offset, Action<ILProcessor> expression)
        {
            il.Emit(Ldloc, captured); il.Emit(Ldloc, start); il.Emit(Ldc_I4, offset); il.Emit(OpCodes.Add);
            expression(il); il.Emit(Stelem_I4);
        }
        il.Emit(Ldc_I4, length); il.Emit(Newarr, integer); il.Emit(Stloc, captured);
        il.Emit(Ldloc, captured); il.Emit(Ldc_I4_0); il.Emit(Ldarg_1); il.Emit(Stelem_I4);
        il.Emit(Ldc_I4_0); il.Emit(Stloc, slot); il.Emit(Ldc_I4_0); il.Emit(Stloc, count);
        var captureCheck = Instruction.Create(Ldloc, slot); var captureNext = Instruction.Create(Ldloc, slot); il.Emit(Br, captureCheck);
        var captureLoop = Instruction.Create(Ldarg_0); il.Append(captureLoop);
        il.Emit(Ldfld, members); il.Emit(Ldloc, slot); il.Emit(Ldelem_Ref); il.Emit(Stloc, who);
        il.Emit(Ldloc, who); il.Emit(Brfalse, captureNext); il.Emit(Ldloc, who); il.Emit(Ldfld, F(battler, "IsPresent")); il.Emit(Brfalse, captureNext);
        il.Emit(Ldloc, count); il.Emit(Ldc_I4, stride); il.Emit(Mul); il.Emit(Ldc_I4_3); il.Emit(OpCodes.Add); il.Emit(Stloc, start);
        Store(0, w => { w.Emit(Ldloc, who); w.Emit(Callvirt, M(member, "get_Level")); Clamp(w, 1, 60); });
        for (int index = 0; index < statNames.Length; index++)
        {
            string name = statNames[index];
            Store(index + 1, w => { w.Emit(Ldloc, who); w.Emit(Ldfld, stats); w.Emit(Ldfld, F(statsType, name)); Clamp(w, 0, name == "HP" ? 99999 : 9999); });
        }
        Store(14, w => { w.Emit(Ldloc, who); w.Emit(Callvirt, M(member, "get_BasicAttack")); w.Emit(Ldfld, F(T("SangData.SangAbility"), "ID")); });
        Store(15, w => { w.Emit(Ldloc, who); w.Emit(Ldfld, F(member, "Job")); w.Emit(Ldfld, F(T("SangData.SangJob"), "ID")); });
        Store(16, w => { w.Emit(Ldarg_0); w.Emit(Ldfld, F(party, "HSActiveHeroIds")); w.Emit(Ldloc, slot); w.Emit(Ldelem_I4); });
        Store(17, w => { w.Emit(Ldloc, who); w.Emit(Call, equipmentHash); });
        il.Emit(Ldloc, captured); il.Emit(Ldc_I4_1); il.Emit(Ldloc, captured); il.Emit(Ldc_I4_1); il.Emit(Ldelem_I4);
        il.Emit(Ldloc, captured); il.Emit(Ldloc, start); il.Emit(Ldelem_I4); il.Emit(OpCodes.Add); il.Emit(Stelem_I4);
        il.Emit(Ldloc, count); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, count);
        il.Append(captureNext); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, slot);
        il.Append(captureCheck); il.Emit(Ldc_I4_4); il.Emit(Blt, captureLoop);
        il.Emit(Ldloc, captured); il.Emit(Ldc_I4_2); il.Emit(Ldloc, count); Clamp(il, 1, 4); il.Emit(Stelem_I4);
        il.Emit(Ldloc, captured); il.Emit(Ldc_I4_1); il.Emit(Ldloc, captured); il.Emit(Ldc_I4_1); il.Emit(Ldelem_I4);
        il.Emit(Ldloc, captured); il.Emit(Ldc_I4_2); il.Emit(Ldelem_I4); il.Emit(Div); Clamp(il, 1, 60); il.Emit(Stelem_I4);
        il.Emit(Ldloc, captured); il.Emit(Ret);

        var strength = Add(party, "HSGetDungeonStrength", array, false, integer);
        var fresh = Local(strength, array); var previous = Local(strength, array); var indexLocal = Local(strength, integer);
        il = strength.Body.GetILProcessor(); var keep = Instruction.Create(Ldloc, previous); var replace = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Call, capture); il.Emit(Stloc, fresh);
        il.Emit(Ldarg_1); il.Emit(Brfalse, replace);
        il.Emit(Ldarg_0); il.Emit(Ldfld, snapshot); il.Emit(Stloc, previous); il.Emit(Ldloc, previous); il.Emit(Brfalse, replace);
        il.Emit(Ldloc, previous); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4, length); il.Emit(Bne_Un, replace);
        foreach (int index in new[] { 0, 2 })
        {
            il.Emit(Ldloc, previous); il.Emit(Ldc_I4, index); il.Emit(Ldelem_I4);
            il.Emit(Ldloc, fresh); il.Emit(Ldc_I4, index); il.Emit(Ldelem_I4); il.Emit(Bne_Un, replace);
        }
        // Identity, job and equipment changes are checked before every battle.
        // Replacing in both directions prevents a weak-party/gear snapshot exploit.
        il.Emit(Ldc_I4_0); il.Emit(Stloc, indexLocal);
        var compareCheck = Instruction.Create(Ldloc, indexLocal); il.Emit(Br, compareCheck);
        var compareLoop = Instruction.Create(Nop); il.Append(compareLoop);
        foreach (int offset in new[] { 15, 16, 17 })
        {
            foreach (var which in new[] { previous, fresh })
            {
                il.Emit(Ldloc, which); il.Emit(Ldloc, indexLocal); il.Emit(Ldc_I4, stride); il.Emit(Mul); il.Emit(Ldc_I4, 3 + offset); il.Emit(OpCodes.Add); il.Emit(Ldelem_I4);
            }
            il.Emit(Bne_Un, replace);
        }
        il.Emit(Ldloc, indexLocal); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, indexLocal);
        il.Append(compareCheck); il.Emit(Ldloc, fresh); il.Emit(Ldc_I4_2); il.Emit(Ldelem_I4); il.Emit(Blt, compareLoop); il.Append(keep); il.Emit(Ret);
        il.Append(replace); il.Emit(Ldloc, fresh); il.Emit(Stfld, snapshot); il.Emit(Ldloc, fresh); il.Emit(Ret);

        var entry = Add(party, "HSOnDungeonBiome", module.TypeSystem.Void, false, integer);
        il = entry.Body.GetILProcessor(); var entryDone = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Call, enabled); il.Emit(Brfalse, entryDone);
        il.Emit(Ldarg_0); il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Call, region); il.Emit(Call, strength); il.Emit(Pop); il.Append(entryDone);
        var setBiome = M(T("Field.FieldState"), "SetBiome", 2);
        var afterBiome = setBiome.Body.Instructions.Single(i => i.Operand is FieldReference f && f.Name == "BaseBiomeID" && i.OpCode == Stfld).Next;
        DirectHeroStartupPatch.Prefix(setBiome, afterBiome,
            Instruction.Create(Ldsfld, currentParty), Instruction.Create(Brfalse, afterBiome),
            Instruction.Create(Ldsfld, currentParty), Instruction.Create(Ldarg_1), Instruction.Create(Call, entry));

        var proxy = Add(party, "HSDungeonProxy", member, true, array, integer);
        var proxyMember = Local(proxy, member); var proxyStart = Local(proxy, integer); il = proxy.Body.GetILProcessor();
        il.Emit(Newobj, M(member, ".ctor")); il.Emit(Stloc, proxyMember);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4, stride); il.Emit(Mul); il.Emit(Ldc_I4_3); il.Emit(OpCodes.Add); il.Emit(Stloc, proxyStart);
        void LoadSnapshot(int offset)
        { il.Emit(Ldarg_0); il.Emit(Ldloc, proxyStart); il.Emit(Ldc_I4, offset); il.Emit(OpCodes.Add); il.Emit(Ldelem_I4); }
        il.Emit(Ldloc, proxyMember); il.Emit(Ldfld, F(member, "Levels")); LoadSnapshot(0); il.Emit(Stfld, F(T("PartyData.LevelsCollection"), "Level"));
        il.Emit(Ldloc, proxyMember); il.Emit(Ldsfld, manager); il.Emit(Ldfld, F(manager.FieldType.Resolve(), "Jobs")); LoadSnapshot(15); il.Emit(Ldelem_Ref); il.Emit(Stfld, F(member, "Job"));
        il.Emit(Ldloc, proxyMember); il.Emit(Ldfld, stats); il.Emit(Callvirt, M(statsType, "Clear"));
        for (int index = 0; index < statNames.Length; index++)
        { il.Emit(Ldloc, proxyMember); il.Emit(Ldfld, stats); LoadSnapshot(index + 1); il.Emit(Stfld, F(statsType, statNames[index])); }
        il.Emit(Ldloc, proxyMember); LoadSnapshot(1); il.Emit(Stfld, F(battler, "HPCurrent"));
        il.Emit(Ldloc, proxyMember); il.Emit(Ldc_I4_1); il.Emit(Stfld, F(battler, "IsPresent")); il.Emit(Ldloc, proxyMember); il.Emit(Ret);

        var damage = Add(party, "HSDungeonNativeDamage", integer, true, battler, battler, T("SangData.SangAbility"));
        var calculated = Local(damage, T("Battle.Structs.CalculatedDamage")); il = damage.Body.GetILProcessor();
        foreach (string stage in new[] { "CalculateBaseAttack", "CalculateDefenseReduction", "CalculateDamageNonCrit" })
        {
            var nativeStage = M(T("Battle.Calculator"), stage, 4); nativeStage.IsAssembly = true;
            il.Emit(Ldloca, calculated); il.Emit(Ldarg_0); il.Emit(Ldarg_1); il.Emit(Ldarg_2); il.Emit(Call, nativeStage);
        }
        il.Emit(Ldloca, calculated); il.Emit(Ldfld, F(calculated.VariableType.Resolve(), "Damage")); Clamp(il, 1, 99999); il.Emit(Ret);

        var copy = Add(dataType, "HSDungeonCopy", dataType, false);
        il = copy.Body.GetILProcessor();
        il.Emit(Ldarg_0); il.Emit(Call, new MethodReference("MemberwiseClone", module.TypeSystem.Object, module.TypeSystem.Object) { HasThis = true });
        il.Emit(Castclass, dataType); il.Emit(Ret);

        var cleared = Add(party, "HSScaleAlreadyCleared", module.TypeSystem.Boolean, true, integer);
        il = cleared.Body.GetILProcessor();
        string[] bossNames = { "VEYRA", "KORVANE", "MOURNWAKE", "AZRAKAR", "SEREPHOS", "EIDRA", "NAMARIS", "THRENODY" };
        for (int realmIndex = 0; realmIndex < 8; realmIndex++)
        {
            var found = Instruction.Create(Nop); var next = Instruction.Create(Nop);
            foreach (int id in new[] { 1900 + realmIndex * 10, 1901 + realmIndex * 10, 2120 + realmIndex * 2, 2121 + realmIndex * 2 })
            { il.Emit(Ldarg_0); il.Emit(Ldc_I4, id); il.Emit(Beq, found); }
            il.Emit(Br, next); il.Append(found); il.Emit(Ldsfld, currentParty); il.Emit(Ldfld, F(party, "EntityVariables"));
            il.Emit(Ldstr, "THS_BOSS_" + bossNames[realmIndex]); il.Emit(Callvirt, M(T("PartyData.EntityVariableCollection"), "GetGlobalFlag", 1)); il.Emit(Ret); il.Append(next);
        }
        il.Emit(Ldc_I4_0); il.Emit(Ret);

        var apply = Add(monster, "HSApplyDungeonScale", module.TypeSystem.Void, false);
        var mapLocal = Local(apply, mappingType); var sourceId = Local(apply, integer); var scale = Local(apply, array);
        var cloned = Local(apply, dataType); var level = Local(apply, integer); var activeCount = Local(apply, integer);
        var boss = Local(apply, integer); var finale = Local(apply, integer); var heroIndex = Local(apply, integer);
        var ally = Local(apply, member); var dealt = Local(apply, integer); var totalDamage = Local(apply, integer);
        var minimumHp = Local(apply, integer); var worst = Local(apply, integer); var moveIndex = Local(apply, integer);
        var totalHp = Local(apply, integer);
        var hit = Local(apply, integer); var budget = Local(apply, integer); var cap = Local(apply, integer);
        var gap = Local(apply, integer); var repeat = Local(apply, integer);
        var actualDifficulty = Local(apply, T("SangData.SangDifficulty"));
        var budgetCount = Local(apply, integer);
        il = apply.Body.GetILProcessor(); var applyDone = Instruction.Create(Ret);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4_0); il.Emit(Stfld, damageRate);
        il.Emit(Ldsfld, currentParty); il.Emit(Brfalse, applyDone); il.Emit(Ldsfld, currentParty); il.Emit(Call, enabled); il.Emit(Brfalse, applyDone);
        il.Emit(Ldsfld, currentParty); il.Emit(Call, getMap); il.Emit(Stloc, mapLocal); il.Emit(Ldloc, mapLocal); il.Emit(Brfalse, applyDone);
        il.Emit(Ldloc, mapLocal); il.Emit(Ldfld, F(mappingType, "Monsters")); il.Emit(Ldarg_0); il.Emit(Ldfld, data); il.Emit(Ldfld, F(dataType, "ID"));
        il.Emit(Call, original); il.Emit(Stloc, sourceId);
        var eligible = Instruction.Create(Nop);
        foreach (int id in originalMonsterIDs)
        { il.Emit(Ldloc, sourceId); il.Emit(Ldc_I4, id); il.Emit(Beq, eligible); }
        il.Emit(Br, applyDone); il.Append(eligible);
        // The database's pristine record is always the source, including pooled
        // battlers and explicit repeated calls. Never scale an existing copy.
        il.Emit(Ldarg_0); il.Emit(Ldsfld, manager); il.Emit(Ldfld, F(manager.FieldType.Resolve(), "Monsters"));
        il.Emit(Ldarg_0); il.Emit(Ldfld, data); il.Emit(Ldfld, F(dataType, "ID")); il.Emit(Ldelem_Ref); il.Emit(Stfld, originalData);
        il.Emit(Ldsfld, currentParty); il.Emit(Ldsfld, currentParty);
        il.Emit(Ldsfld, F(services, "FieldState")); il.Emit(Ldfld, F(T("Field.FieldState"), "BiomeID")); il.Emit(Call, region); il.Emit(Call, strength); il.Emit(Stloc, scale);
        il.Emit(Ldloc, scale); il.Emit(Ldc_I4_1); il.Emit(Ldelem_I4); il.Emit(Stloc, level);
        il.Emit(Ldloc, scale); il.Emit(Ldc_I4_2); il.Emit(Ldelem_I4); il.Emit(Stloc, activeCount);
        il.Emit(Ldarg_0); il.Emit(Ldfld, originalData); il.Emit(Call, copy); il.Emit(Stloc, cloned);
        il.Emit(Ldloc, cloned); il.Emit(Ldfld, F(dataType, "IsBoss")); il.Emit(Stloc, boss);
        il.Emit(Ldloc, sourceId); il.Emit(Ldc_I4, 1990); il.Emit(Ceq); il.Emit(Stloc, finale);
        il.Emit(Ldloc, activeCount); il.Emit(Stloc, budgetCount);
        var ordinaryCount = Instruction.Create(Nop); il.Emit(Ldloc, boss); il.Emit(Brfalse, ordinaryCount);
        il.Emit(Ldloc, activeCount); Clamp(il, 3, 4); il.Emit(Stloc, budgetCount); il.Append(ordinaryCount);
        void SetData(string name, Action<ILProcessor> expression)
        { il.Emit(Ldloc, cloned); expression(il); il.Emit(Stfld, F(dataType, name)); }
        SetData("Level", w => w.Emit(Ldloc, level));
        foreach (string name in new[] { "Str", "Vit", "Dex", "Agi", "Mnd", "Spi", "Lck" })
            SetData(name, w => { w.Emit(Ldc_I4_6); w.Emit(Ldloc, level); w.Emit(Ldc_I4_2); w.Emit(Mul); w.Emit(OpCodes.Add); });
        SetData("PAtk", w => { w.Emit(Ldc_I4_5); w.Emit(Ldloc, level); w.Emit(Ldc_I4_3); w.Emit(Mul); w.Emit(OpCodes.Add); });
        foreach (string name in new[] { "PDef", "MDef" })
            SetData(name, w => { w.Emit(Ldloc, level); w.Emit(Ldc_I4_1); w.Emit(Sub); w.Emit(Ldc_I4_2); w.Emit(Mul); Clamp(w, 0, 60); });
        SetData("Spd", w => { w.Emit(Ldc_I4_8); w.Emit(Ldloc, level); w.Emit(OpCodes.Add); Clamp(w, 8, 35); });
        SetData("MP", w => { w.Emit(Ldc_I4, 50); w.Emit(Ldloc, level); w.Emit(Ldc_I4_3); w.Emit(Mul); w.Emit(OpCodes.Add); });
        il.Emit(Ldarg_0); il.Emit(Ldloc, cloned); il.Emit(Stfld, data);
        il.Emit(Ldarg_0); il.Emit(Ldc_I4, 100); il.Emit(Stfld, damageRate);
        // Calibrate against Normal, then restore the chosen difficulty before
        // native Setup continues. Easy/Hard retain their combat multipliers.
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(monster, "Difficulty")); il.Emit(Stloc, actualDifficulty);
        il.Emit(Ldarg_0); il.Emit(Ldsfld, manager); il.Emit(Ldfld, F(manager.FieldType.Resolve(), "Difficulties")); il.Emit(Ldc_I4_0); il.Emit(Ldelem_Ref);
        il.Emit(Stfld, F(monster, "Difficulty"));
        il.Emit(Ldarg_0); il.Emit(Call, M(battler, "RecalcStats"));
        il.Emit(Ldc_I4_0); il.Emit(Stloc, totalDamage); il.Emit(Ldc_I4, 99999); il.Emit(Stloc, minimumHp); il.Emit(Ldc_I4_1); il.Emit(Stloc, worst);
        il.Emit(Ldc_I4_0); il.Emit(Stloc, heroIndex);
        var heroCheck = Instruction.Create(Ldloc, heroIndex); il.Emit(Br, heroCheck); var heroLoop = Instruction.Create(Ldloc, scale); il.Append(heroLoop);
        il.Emit(Ldloc, heroIndex); il.Emit(Call, proxy); il.Emit(Stloc, ally);
        // Only bounded weapon strength enters the weak-build safety ceiling.
        // High-tier weapons retain their real damage advantage over this proxy.
        il.Emit(Ldloc, ally); il.Emit(Ldfld, stats); il.Emit(Ldloc, ally); il.Emit(Ldfld, stats); il.Emit(Ldfld, F(statsType, "PAtk"));
        il.Emit(Ldc_I4_0); il.Emit(Ldc_I4, 20); il.Emit(Ldloc, level); il.Emit(OpCodes.Add); il.Emit(Call, clamp); il.Emit(Stfld, F(statsType, "PAtk"));
        il.Emit(Ldloc, totalDamage); il.Emit(Ldloc, ally); il.Emit(Ldarg_0);
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, F(manager.FieldType.Resolve(), "Abilities"));
        il.Emit(Ldloc, scale); il.Emit(Ldloc, heroIndex); il.Emit(Ldc_I4, stride); il.Emit(Mul); il.Emit(Ldc_I4, 17); il.Emit(OpCodes.Add); il.Emit(Ldelem_I4);
        il.Emit(Ldelem_Ref); il.Emit(Call, damage); il.Emit(OpCodes.Add); il.Emit(Stloc, totalDamage);
        // Safety calibration uses no equipment defense. Real armor therefore
        // still reduces actual incoming damage instead of being scaled away.
        foreach (string name in new[] { "PDef", "MDef" })
        { il.Emit(Ldloc, ally); il.Emit(Ldfld, stats); il.Emit(Ldc_I4_0); il.Emit(Stfld, F(statsType, name)); }
        il.Emit(Ldloc, ally); il.Emit(Ldfld, stats); il.Emit(Ldfld, F(statsType, "HP")); il.Emit(Stloc, hit);
        il.Emit(Ldloc, totalHp); il.Emit(Ldloc, hit); il.Emit(OpCodes.Add); il.Emit(Stloc, totalHp);
        var hpOkay = Instruction.Create(Nop); il.Emit(Ldloc, hit); il.Emit(Ldloc, minimumHp); il.Emit(Bge, hpOkay); il.Emit(Ldloc, hit); il.Emit(Stloc, minimumHp); il.Append(hpOkay);
        il.Emit(Ldc_I4_0); il.Emit(Stloc, moveIndex); var moveCheck = Instruction.Create(Ldloc, moveIndex); il.Emit(Br, moveCheck);
        var moveLoop = Instruction.Create(Ldarg_0); il.Append(moveLoop); il.Emit(Ldloc, ally);
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, F(manager.FieldType.Resolve(), "Abilities"));
        il.Emit(Ldloc, cloned); il.Emit(Ldfld, F(dataType, "Actions")); il.Emit(Ldloc, moveIndex); il.Emit(Ldelema, T("SangData.SangMonsterAction"));
        il.Emit(Ldfld, F(T("SangData.SangMonsterAction"), "AbilityID")); il.Emit(Ldelem_Ref); il.Emit(Call, damage); il.Emit(Stloc, hit);
        var notWorst = Instruction.Create(Nop); il.Emit(Ldloc, hit); il.Emit(Ldloc, worst); il.Emit(Ble, notWorst); il.Emit(Ldloc, hit); il.Emit(Stloc, worst); il.Append(notWorst);
        il.Emit(Ldloc, moveIndex); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, moveIndex);
        il.Append(moveCheck); il.Emit(Ldloc, cloned); il.Emit(Ldfld, F(dataType, "Actions")); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Blt, moveLoop);
        il.Emit(Ldloc, heroIndex); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Stloc, heroIndex);
        il.Append(heroCheck); il.Emit(Ldloc, activeCount); il.Emit(Blt, heroLoop);
        // One deliberately underleveled recruit must not reduce every enemy's
        // damage to the lowest member's tiny HP pool.
        il.Emit(Ldloc, minimumHp); il.Emit(Ldloc, totalHp); il.Emit(Ldloc, activeCount); il.Emit(Div); il.Emit(Ldc_I4_2); il.Emit(Div);
        il.Emit(Ldc_I4, 99999); il.Emit(Call, clamp); il.Emit(Stloc, minimumHp);
        // Main budget grows with level and count. Actual damage is a DOWNWARD
        // safety ceiling; stronger gear cannot inflate it without bound.
        il.Emit(Ldc_I4, 12); il.Emit(Ldloc, level); il.Emit(Ldc_I4_7); il.Emit(Mul); il.Emit(OpCodes.Add);
        il.Emit(Ldc_I4_5); il.Emit(Ldloc, budgetCount); il.Emit(Ldc_I4_3); il.Emit(Mul); il.Emit(OpCodes.Add); il.Emit(Mul); il.Emit(Stloc, budget);
        var regularBudget = Instruction.Create(Nop); il.Emit(Ldloc, boss); il.Emit(Brfalse, regularBudget);
        il.Emit(Ldloc, budget); il.Emit(Ldloc, cloned); il.Emit(Ldfld, F(dataType, "HP")); il.Emit(Mul);
        il.Emit(Ldloc, finale); il.Emit(Ldc_I4, 3024); il.Emit(Mul); il.Emit(Ldc_I4, 396); il.Emit(OpCodes.Add); il.Emit(Div); il.Emit(Stloc, budget);
        il.Append(regularBudget);
        var budgetReady = Instruction.Create(Nop); il.Emit(Ldloc, boss); il.Emit(Brtrue, budgetReady);
        il.Emit(Ldloc, budget); il.Emit(Ldc_I4_3); il.Emit(Div); il.Emit(Stloc, budget); il.Append(budgetReady);
        il.Emit(Ldloc, totalDamage); il.Emit(Ldloc, activeCount); il.Emit(Div);
        il.Emit(Ldc_I4_4); il.Emit(Ldloc, budgetCount); il.Emit(Ldc_I4_4); il.Emit(Mul); il.Emit(OpCodes.Add);
        il.Emit(Ldloc, boss); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(Mul); il.Emit(Ldc_I4_2); il.Emit(Div);
        il.Emit(Mul); il.Emit(Stloc, cap);
        var regionalBudget = Instruction.Create(Nop); il.Emit(Ldloc, finale); il.Emit(Brfalse, regionalBudget);
        foreach (var amount in new[] { budget, cap })
        { il.Emit(Ldloc, amount); il.Emit(Ldc_I4_5); il.Emit(Mul); il.Emit(Ldc_I4_4); il.Emit(Div); il.Emit(Stloc, amount); }
        il.Append(regionalBudget);
        il.Emit(Ldloc, budget); il.Emit(Ldc_I4, 16); il.Emit(Ldloc, cap); il.Emit(Call, clamp); il.Emit(Stloc, budget);
        SetData("HP", w => { w.Emit(Ldloc, budget); Clamp(w, 12, 20000); });
        // The strongest signature remains proportionally stronger than Attack;
        // bounded post-formula damage also covers fixed-base-power spells.
        il.Emit(Ldc_I4_8); il.Emit(Ldloc, budgetCount); il.Emit(Ldc_I4_4); il.Emit(Mul); il.Emit(OpCodes.Add); il.Emit(Stloc, dealt);
        il.Emit(Ldloc, minimumHp); il.Emit(Ldloc, dealt); il.Emit(Ldloc, finale); il.Emit(Ldc_I4_2); il.Emit(Mul); il.Emit(OpCodes.Add); il.Emit(Mul);
        il.Emit(Ldloc, worst); il.Emit(Div); Clamp(il, 1, 100); il.Emit(Stloc, dealt);
        il.Emit(Ldarg_0); il.Emit(Ldloc, dealt); il.Emit(Stfld, damageRate);
        var experienceTable = F(T("PartyData.CParty"), "EXP_REQ"); experienceTable.IsAssembly = true;
        il.Emit(Ldsfld, experienceTable); il.Emit(Ldloc, level); il.Emit(Ldelem_I4); Clamp(il, 150, 100000); il.Emit(Stloc, gap);
        il.Emit(Ldloc, sourceId); il.Emit(Call, cleared); il.Emit(Stloc, repeat);
        var ordinaryExp = Instruction.Create(Nop); var expReady = Instruction.Create(Nop);
        il.Emit(Ldloc, boss); il.Emit(Brfalse, ordinaryExp); il.Emit(Ldloc, gap); il.Emit(Br, expReady);
        il.Append(ordinaryExp); il.Emit(Ldloc, gap); il.Emit(Ldc_I4, 15); il.Emit(Mul); il.Emit(Ldc_I4, 100); il.Emit(Div);
        il.Append(expReady); il.Emit(Stloc, cap);
        var freshReward = Instruction.Create(Nop); il.Emit(Ldloc, repeat); il.Emit(Brfalse, freshReward);
        il.Emit(Ldloc, cap); il.Emit(Ldc_I4_4); il.Emit(Div); il.Emit(Stloc, cap); il.Append(freshReward);
        SetData("Exp", w => w.Emit(Ldloc, cap));
        SetData("JP", w => { w.Emit(Ldloc, cap); w.Emit(Ldc_I4, 10); w.Emit(Div); Clamp(w, 1, 10000); });
        var ordinaryGold = Instruction.Create(Nop); var goldReady = Instruction.Create(Nop);
        il.Emit(Ldloc, boss); il.Emit(Brfalse, ordinaryGold);
        il.Emit(Ldc_I4, 30); il.Emit(Ldloc, gap); il.Emit(Ldc_I4_5); il.Emit(Div); il.Emit(OpCodes.Add); Clamp(il, 30, 220); il.Emit(Br, goldReady);
        il.Append(ordinaryGold); il.Emit(Ldc_I4_3); il.Emit(Ldloc, level); il.Emit(OpCodes.Add);
        il.Emit(Ldc_I4_0); il.Emit(Ldarg_0); il.Emit(Ldfld, originalData); il.Emit(Ldfld, F(dataType, "Money")); il.Emit(Call, clamp);
        il.Append(goldReady); il.Emit(Stloc, cap);
        var freshGold = Instruction.Create(Nop); il.Emit(Ldloc, repeat); il.Emit(Brfalse, freshGold);
        il.Emit(Ldloc, cap); il.Emit(Ldc_I4_4); il.Emit(Div); il.Emit(Stloc, cap); il.Append(freshGold);
        SetData("Money", w => w.Emit(Ldloc, cap));
        il.Emit(Ldarg_0); il.Emit(Ldloc, actualDifficulty); il.Emit(Stfld, F(monster, "Difficulty"));
        il.Append(applyDone);
        var setup = M(monster, "Setup", 2); var firstRecalc = setup.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "RecalcStats");
        DirectHeroStartupPatch.Prefix(setup, firstRecalc.Previous, Instruction.Create(Ldarg_0), Instruction.Create(Call, apply));

        var scaleDamage = Add(monster, "HSScaleOutgoingDamage", integer, true, battler, battler, integer);
        var attacker = Local(scaleDamage, monster); il = scaleDamage.Body.GetILProcessor(); var ordinaryDamage = Instruction.Create(Ldarg_2);
        il.Emit(Ldsfld, currentParty); il.Emit(Brfalse, ordinaryDamage);
        il.Emit(Ldsfld, currentParty); il.Emit(Call, enabled); il.Emit(Brfalse, ordinaryDamage);
        il.Emit(Ldarg_0); il.Emit(Isinst, monster); il.Emit(Stloc, attacker); il.Emit(Ldloc, attacker); il.Emit(Brfalse, ordinaryDamage);
        il.Emit(Ldarg_1); il.Emit(Ldfld, F(battler, "IsMember")); il.Emit(Brfalse, ordinaryDamage);
        il.Emit(Ldloc, attacker); il.Emit(Ldfld, damageRate); il.Emit(Brfalse, ordinaryDamage);
        il.Emit(Ldarg_2); il.Emit(Ldc_I4_0); il.Emit(Ble, ordinaryDamage);
        il.Emit(Ldarg_2); il.Emit(Ldloc, attacker); il.Emit(Ldfld, damageRate); il.Emit(Mul); il.Emit(Ldc_I4, 100); il.Emit(Div); Clamp(il, 1, 99999); il.Emit(Ret);
        il.Append(ordinaryDamage); il.Emit(Ret);
        var fullDamage = M(T("Battle.Calculator"), "CalculateDamage", 4); var returned = Local(fullDamage, fullDamage.ReturnType);
        foreach (var ret in fullDamage.Body.Instructions.Where(i => i.OpCode == Ret).ToArray())
            DirectHeroStartupPatch.Prefix(fullDamage, ret, Instruction.Create(Stloc, returned), Instruction.Create(Ldloca, returned),
                Instruction.Create(Ldarg_0), Instruction.Create(Ldarg_1), Instruction.Create(Ldloca, returned),
                Instruction.Create(Ldfld, F(T("Battle.Structs.CalculatedDamage"), "Damage")), Instruction.Create(Call, scaleDamage),
                Instruction.Create(Stfld, F(T("Battle.Structs.CalculatedDamage"), "Damage")), Instruction.Create(Ldloc, returned));

        // Native threat colors also control whether wildlife pursues the party.
        // Feed that assessment the same effective level used for actual battle.
        var threat = Add(party, "HSScaleThreatLevel", integer, true, dataType);
        var threatMap = Local(threat, mappingType); var threatId = Local(threat, integer);
        il = threat.Body.GetILProcessor(); var nativeThreat = Instruction.Create(Ldarg_0); var scaledThreat = Instruction.Create(Nop);
        il.Emit(Ldsfld, currentParty); il.Emit(Brfalse, nativeThreat); il.Emit(Ldsfld, currentParty); il.Emit(Call, enabled); il.Emit(Brfalse, nativeThreat);
        il.Emit(Ldsfld, currentParty); il.Emit(Call, getMap); il.Emit(Stloc, threatMap); il.Emit(Ldloc, threatMap); il.Emit(Brfalse, nativeThreat);
        il.Emit(Ldloc, threatMap); il.Emit(Ldfld, F(mappingType, "Monsters")); il.Emit(Ldarg_0); il.Emit(Ldfld, F(dataType, "ID")); il.Emit(Call, original); il.Emit(Stloc, threatId);
        foreach (int id in originalMonsterIDs) { il.Emit(Ldloc, threatId); il.Emit(Ldc_I4, id); il.Emit(Beq, scaledThreat); }
        il.Emit(Br, nativeThreat); il.Append(scaledThreat);
        il.Emit(Ldsfld, currentParty); il.Emit(Ldsfld, currentParty); il.Emit(Ldsfld, F(services, "FieldState"));
        il.Emit(Ldfld, F(T("Field.FieldState"), "BiomeID")); il.Emit(Call, region); il.Emit(Call, strength); il.Emit(Ldc_I4_1); il.Emit(Ldelem_I4); il.Emit(Ret);
        il.Append(nativeThreat); il.Emit(Ldfld, F(dataType, "Level")); il.Emit(Ret);
        foreach (var instruction in M(T("Field.Entity.EntitySpark"), "RefreshDifficultyRating").Body.Instructions
            .Where(i => i.OpCode == Ldfld && i.Operand is FieldReference f && f.DeclaringType.FullName == dataType.FullName && f.Name == "Level"))
        { instruction.OpCode = Call; instruction.Operand = threat; }
    }
}
