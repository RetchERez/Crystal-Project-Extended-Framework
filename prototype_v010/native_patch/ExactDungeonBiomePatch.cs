using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Exact successful point queries only. Eight-tile headers and ocean remain native.
internal static class ExactDungeonBiomePatch
{
    internal static void Apply(ModuleDefinition module, MethodDefinition enabled, string canonDirectory)
    {
        using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(canonDirectory,"ZONE_SECTIONS.json")));
        var spec=document.RootElement;
        var rows=spec.GetProperty("height_overrides").EnumerateArray().Where(r=>r.TryGetProperty("reason",out var reason)&&
            reason.ValueKind==JsonValueKind.String&&reason.GetString()!.StartsWith("Regional deep expedition:",StringComparison.Ordinal)).ToArray();
        if(spec.GetProperty("world_name").GetString()!="hollowstar"||rows.Length!=8||
           rows.Any(r=>r.GetProperty("min_foot_y").GetDouble()!=103||r.GetProperty("max_foot_y").GetDouble()!=115.75))
            throw new InvalidDataException("Exact dungeon lookup requires the frozen eight deep volumes");
        TypeDefinition T(string n)=>module.GetType("Sang."+n)??throw new InvalidDataException(n);
        FieldDefinition F(TypeDefinition t,string n)=>t.Fields.Single(f=>f.Name==n);
        var world=T("Voxel.VoxelWorld");var point=T("Common.Point3");var party=F(T("SangServices"),"Party");
        var caches=F(T("Voxel.ZCache"),"Inst");var index=F(world,"_zCacheIndex");
        var mods=F(party.FieldType.Resolve(),"Mods");var mapsGetter=mods.FieldType.Resolve().Methods.Single(m=>m.Name=="GetIDMapsList");
        var mapping=T("PartyData.ModIDMap");var biomeMap=F(mapping,"Biomes");
        var mapGetter=T("PartyData.HMods").Methods.Single(m=>m.Name=="GetIDMap"&&m.Parameters.Count==2);
        var mapByte=T("PartyData.HMods").Methods.Single(m=>m.Name=="Map"&&m.Parameters.Count==2&&
            m.Parameters[1].ParameterType is ByReferenceType b&&b.ElementType.MetadataType==MetadataType.Byte);
        var helper=new MethodDefinition("HSExactDungeonBiome",MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.Byte);
        foreach(var type in new TypeReference[]{module.TypeSystem.Byte,world,point})helper.Parameters.Add(new ParameterDefinition(type));
        helper.Body.InitLocals=true;world.Methods.Add(helper);
        var result=new VariableDefinition(module.TypeSystem.Byte);var maps=new VariableDefinition(mapsGetter.ReturnType);var map=new VariableDefinition(mapping);
        helper.Body.Variables.Add(result);helper.Body.Variables.Add(maps);helper.Body.Variables.Add(map);
        var il=helper.Body.GetILProcessor();var original=Instruction.Create(Ldarg_0);var resolve=Instruction.Create(Nop);var mapped=Instruction.Create(Ldloc,result);
        il.Emit(Ldarg_0);il.Emit(Ldsfld,F(T("Voxel.CBiome"),"BIOME_ID_NONE"));il.Emit(Beq,original);
        il.Emit(Ldsfld,party);il.Emit(Brfalse,original);il.Emit(Ldsfld,party);il.Emit(Call,enabled);il.Emit(Brfalse,original);
        il.Emit(Ldsfld,caches);il.Emit(Brfalse,original);
        il.Emit(Ldarg_1);il.Emit(Ldfld,index);il.Emit(Ldc_I4_0);il.Emit(Blt,original);
        il.Emit(Ldarg_1);il.Emit(Ldfld,index);il.Emit(Ldsfld,caches);il.Emit(Ldlen);il.Emit(Conv_I4);il.Emit(Bge,original);
        il.Emit(Ldsfld,caches);il.Emit(Ldarg_1);il.Emit(Ldfld,index);il.Emit(Ldelem_Ref);il.Emit(Brfalse,original);
        var equals=new MethodReference("op_Equality",module.TypeSystem.Boolean,module.TypeSystem.String);
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        il.Emit(Ldarg_1);il.Emit(Call,world.Methods.Single(m=>m.Name=="GetWorldName"));il.Emit(Ldstr,"hollowstar");il.Emit(Call,equals);il.Emit(Brfalse,original);
        void Coordinate(string name){il.Emit(Ldarga,helper.Parameters[2]);il.Emit(Ldfld,F(point,name));}
        Coordinate("Y");il.Emit(Ldc_I4,103);il.Emit(Blt,original);Coordinate("Y");il.Emit(Ldc_I4,115);il.Emit(Bgt,original);
        foreach(var row in rows)
        {
            var b=row.GetProperty("bounds_xz").EnumerateArray().Select(v=>v.GetInt32()).ToArray();var next=Instruction.Create(Nop);
            foreach(var c in new[]{(Axis:"X",Bound:b[0],Lower:true),(Axis:"X",Bound:b[2],Lower:false),
                                  (Axis:"Z",Bound:b[1],Lower:true),(Axis:"Z",Bound:b[3],Lower:false)})
            {Coordinate(c.Axis);il.Emit(Ldc_I4,c.Bound);il.Emit(c.Lower?Blt:Bgt,next);}
            int id=row.GetProperty("biome_id").GetInt32();if(id<0||id>255)throw new InvalidDataException("Deep biome is not native byte");
            il.Emit(Ldc_I4,id);il.Emit(Conv_U1);il.Emit(Stloc,result);il.Emit(Br,resolve);il.Append(next);
        }
        il.Emit(Br,original);il.Append(resolve);
        il.Emit(Ldsfld,party);il.Emit(Ldfld,mods);il.Emit(Brfalse,mapped);
        il.Emit(Ldsfld,party);il.Emit(Ldfld,mods);il.Emit(Callvirt,mapsGetter);il.Emit(Stloc,maps);il.Emit(Ldloc,maps);il.Emit(Brfalse,mapped);
        il.Emit(Ldloc,maps);il.Emit(Ldstr,"c9ae41e4-b58e-4979-a186-5e6bf667e4ac");il.Emit(Call,mapGetter);il.Emit(Stloc,map);il.Emit(Ldloc,map);il.Emit(Brfalse,mapped);
        il.Emit(Ldloc,map);il.Emit(Ldfld,biomeMap);il.Emit(Brfalse,mapped);
        il.Emit(Ldloc,map);il.Emit(Ldfld,biomeMap);il.Emit(Ldloca,result);il.Emit(Call,mapByte);
        il.Append(mapped);il.Emit(Ret);il.Append(original);il.Emit(Ret);
        var get=world.Methods.Single(m=>m.Name=="GetBiome"&&m.Parameters.Count==1&&m.Parameters[0].ParameterType.FullName==point.FullName);
        var read=get.Body.Instructions.Single(i=>i.OpCode==Callvirt&&i.Operand is MethodReference m&&m.DeclaringType.FullName=="Sang.Voxel.VoxelChunk"&&m.Name=="GetBiome");
        if(read.Next.OpCode!=Ret)throw new InvalidDataException("Native successful biome return changed");
        var gi=get.Body.GetILProcessor();var w=Instruction.Create(Ldarg_0);var p=Instruction.Create(Ldarg_1);
        gi.InsertAfter(read,w);gi.InsertAfter(w,p);gi.InsertAfter(p,Instruction.Create(Call,helper));
    }
}
