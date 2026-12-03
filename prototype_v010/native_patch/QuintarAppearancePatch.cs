using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Select shared movement without replacing the native style ID or sprite table.
internal static class QuintarAppearancePatch
{
    internal static void Apply(ModuleDefinition module, MethodDefinition enabled)
    {
        var player=module.GetType("Sang.Field.Player");
        var mount=player.Fields.Single(f=>f.Name=="_mountType");
        var party=module.GetType("Sang.SangServices").Fields.Single(f=>f.Name=="Party");
        var set=player.Methods.Single(m=>m.Name=="SetMountType");
        var reads=set.Body.Instructions.Where(i=>i.OpCode==Ldfld && i.Operand is FieldReference f &&
            f.FullName==mount.FullName && i.Next.OpCode==Ldelema &&
            i.Next.Operand is TypeReference t && t.FullName=="Sang.Field.PhysicsPreset").ToArray();
        if(reads.Length!=1)throw new InvalidDataException("Native player mount physics selection changed");
        var helper=new MethodDefinition("HSQuintarPhysicsIndex",MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.Int32);
        helper.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));player.Methods.Add(helper);
        var il=helper.Body.GetILProcessor();var original=Instruction.Create(Ldarg_0);var golden=Instruction.Create(Ldc_I4,14);
        il.Emit(Ldsfld,party);il.Emit(Brfalse,original);
        il.Emit(Ldsfld,party);il.Emit(Call,enabled);il.Emit(Brfalse,original);
        foreach(var kind in new[]{1,8,10,11,12,13,14})
        {il.Emit(Ldarg_0);il.Emit(Ldc_I4,kind);il.Emit(Beq,golden);}
        il.Append(original);il.Emit(Ret);il.Append(golden);il.Emit(Ret);
        set.Body.GetILProcessor().InsertAfter(reads[0],Instruction.Create(Call,helper));
        // PHYS and GetMountTexture remain stock, so selected ground/glide
        // textures, rendering, NPCs, owls and vanilla movement keep their IDs.
    }
}
