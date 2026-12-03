using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Gates the native falling glide, independently of Golden running/jumping/swimming.
internal static class SharedQuintarGlidePatch
{
    internal static void Apply(ModuleDefinition module, MethodDefinition isEnabled, string canonDirectory)
    {
        using var canon=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(canonDirectory,"CAMPAIGN_V29.json")));
        var flags=canon.RootElement.GetProperty("realms").EnumerateObject()
            .Select(r=>"THS_SEAL_"+r.Name.ToUpperInvariant()).ToArray();
        if(flags.Length!=8||flags.Distinct().Count()!=8)
            throw new InvalidDataException("Shared glide requires eight actual regional victory flags");
        var player=module.GetType("Sang.Field.Player");
        var body=module.GetType("Sang.Field.PhysicsEntity");
        FieldDefinition F(TypeDefinition t,string n)=>t.Fields.Single(f=>f.Name==n);
        var party=F(module.GetType("Sang.SangServices"),"Party");
        var variables=F(party.FieldType.Resolve(),"EntityVariables");
        var getFlag=variables.FieldType.Resolve().Methods.Single(m=>m.Name=="GetGlobalFlag");
        var entity=F(player,"Entity");var mount=F(player,"_mountType");
        var current=new FieldDefinition("HSSharedGlideCurrentPlayer",FieldAttributes.Assembly|FieldAttributes.Static,player);
        player.Fields.Add(current);
        // Capture the actual player at input dispatch; no field-wide mount or
        // preset writes, and no persistent/cached unlock state to survive reload.
        var input=player.Methods.Single(m=>m.Name=="UpdateInput");
        var ii=input.Body.GetILProcessor();var head=input.Body.Instructions[0];
        ii.InsertBefore(head,Instruction.Create(Ldarg_0));ii.InsertBefore(head,Instruction.Create(Stsfld,current));
        var helper=new MethodDefinition("HSSharedQuintarGlideForce",MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.Single);
        helper.Parameters.Add(new ParameterDefinition(module.TypeSystem.Single));
        helper.Parameters.Add(new ParameterDefinition(body));player.Methods.Add(helper);
        var il=helper.Body.GetILProcessor();var original=Instruction.Create(Ldarg_0);
        var checkFlags=Instruction.Create(Nop);var deny=Instruction.Create(Ldc_R4,-1f);
        il.Emit(Ldsfld,party);il.Emit(Brfalse,original);
        il.Emit(Ldsfld,party);il.Emit(Call,isEnabled);il.Emit(Brfalse,original);
        il.Emit(Ldsfld,current);il.Emit(Brfalse,original);
        il.Emit(Ldsfld,current);il.Emit(Ldfld,entity);il.Emit(Ldarg_1);il.Emit(Bne_Un,original);
        foreach(int style in new[]{1,8,10,11,12,13,14})
        {il.Emit(Ldsfld,current);il.Emit(Ldfld,mount);il.Emit(Ldc_I4,style);il.Emit(Beq,checkFlags);}
        il.Emit(Br,original);il.Append(checkFlags);
        il.Emit(Ldsfld,party);il.Emit(Ldfld,variables);il.Emit(Brfalse,deny);
        foreach(string flag in flags)
        {il.Emit(Ldsfld,party);il.Emit(Ldfld,variables);il.Emit(Ldstr,flag);il.Emit(Call,getFlag);il.Emit(Brtrue,original);}
        il.Append(deny);il.Emit(Ret);il.Append(original);il.Emit(Ret);
        var apply=body.Methods.Single(m=>m.Name=="ApplyForce");
        var reads=apply.Body.Instructions.Where(i=>i.OpCode==Ldfld&&i.Operand is FieldReference f&&f.FullName==F(body,"GlideForce").FullName).ToArray();
        if(reads.Length!=2)throw new InvalidDataException("Native falling glide force reads changed");
        var ai=apply.Body.GetILProcessor();
        foreach(var read in reads)
        {
            var load=Instruction.Create(Ldarg_0);ai.InsertAfter(read,load);
            ai.InsertAfter(load,Instruction.Create(Call,helper));
        }
        // Reads in rendering and the serialized PHYS table remain untouched.
        // Native jump impulse, jump duration, water behavior and other actors
        // consume precisely their existing fields and code paths.
    }
}
