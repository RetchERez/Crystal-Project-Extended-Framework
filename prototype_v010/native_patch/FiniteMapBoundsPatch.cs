using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Non-wrapping terrain uses infinite chunk bounds. Native map wrapping needs
// the authored finite chart bounds instead, otherwise integer overflow gives
// a zero-width map and Reveal loops forever on the first field update.
internal static class FiniteMapBoundsPatch
{
    public static void Apply(ModuleDefinition module)
    {
        var world = module.GetType("Sang.Voxel.VoxelWorld");
        var settings = module.GetType("Sang.Voxel.VoxelWorldSettings");
        var rect = module.GetType("Sang.Common.Rect");
        var cache = module.GetType("Sang.Voxel.ZCache");
        var setup = world.Methods.Single(m => m.Name == "SetupAsync");
        var helper = new MethodDefinition("HSFiniteMapBounds", MethodAttributes.Assembly, rect);
        helper.Parameters.Add(new ParameterDefinition("nativeBounds", ParameterAttributes.None, rect));
        helper.Parameters.Add(new ParameterDefinition("cacheIndex", ParameterAttributes.None, module.TypeSystem.Int32));
        world.Methods.Add(helper);
        var result = new VariableDefinition(rect); helper.Body.Variables.Add(result); helper.Body.InitLocals = true;
        var il = helper.Body.GetILProcessor(); var native = Instruction.Create(Ldarg_1);
        il.Emit(Ldsfld, cache.Fields.Single(f => f.Name == "Inst")); il.Emit(Ldarg_2); il.Emit(Ldelem_Ref);
        il.Emit(Callvirt, cache.Methods.Single(m => m.Name == "GetWorldName")); il.Emit(Ldstr, "hollowstar");
        var equals = new MethodReference("op_Equality", module.TypeSystem.Boolean, module.TypeSystem.String);
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        il.Emit(Call, equals);
        il.Emit(Brfalse, native);
        foreach (var name in new[]{"Left", "Right", "Top", "Bottom"})
        {
            il.Emit(Ldloca, result); il.Emit(Ldarg_0); il.Emit(Ldfld, world.Fields.Single(f => f.Name == "_worldSettings"));
            il.Emit(Ldflda, settings.Fields.Single(f => f.Name == "Bounds")); il.Emit(Ldfld, rect.Fields.Single(f => f.Name == name));
            if(name == "Right" || name == "Bottom") { il.Emit(Ldc_I4_1); il.Emit(Add); }
            il.Emit(Ldc_I4, 16); il.Emit(Mul);
            if(name == "Right" || name == "Bottom") { il.Emit(Ldc_I4_1); il.Emit(Sub); }
            il.Emit(Stfld, rect.Fields.Single(f => f.Name == name));
        }
        il.Emit(Ldloc, result); il.Emit(Ret); il.Append(native); il.Emit(Ret);
        var mapCall = setup.Body.Instructions.Single(i => i.Operand is MethodReference m && m.DeclaringType.FullName == "Sang.Map.VoxelMapCollection" && m.Name == "SetupAsync");
        var anchor = mapCall.Previous.Previous.Previous.Previous;
        if(anchor.OpCode != Ldarg_0 || mapCall.Previous.OpCode != Ldloc_0)
            throw new InvalidOperationException("Native map bounds call shape changed.");
        il = setup.Body.GetILProcessor();
        foreach(var instruction in new[]{Instruction.Create(Ldarg_0),Instruction.Create(Ldloc_0),Instruction.Create(Ldarg_1),Instruction.Create(Call,helper),Instruction.Create(Stloc_0)})
            il.InsertBefore(anchor,instruction);
    }
}
