using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Localized course/natural-hop recovery. By RetchERezzed. No global fall changes.
internal static class JumpRecoveryPatch
{
    internal static void Apply(ModuleDefinition module, MethodDefinition isEnabled, string canonDirectory)
    {
        using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(canonDirectory,"JUMP_SECTIONS.json")));
        var spec=document.RootElement;var courses=spec.GetProperty("courses").EnumerateArray().ToArray();
        if(courses.Length!=3||spec.GetProperty("void_voxel_id").GetInt32()!=249)
            throw new InvalidDataException("Optional jump contract must contain exactly three courses and void voxel249");
        using var naturalDocument=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(canonDirectory,"NATURAL_HOPS.json")));
        var hops=naturalDocument.RootElement.GetProperty("hops").EnumerateArray().ToArray();
        if(hops.Length!=4||hops.Any(h=>h.GetProperty("platform_rectangles").GetArrayLength()!=2))
            throw new InvalidDataException("Natural jump contract must contain exactly four two-bank hops");
        var areas=courses.Concat(hops).ToArray();
        TypeDefinition T(string name)=>module.GetType("Sang."+name)??throw new InvalidDataException(name);
        FieldDefinition F(TypeDefinition type,string name)=>type.Fields.SingleOrDefault(f=>f.Name==name)??throw new MissingFieldException(type.FullName,name);
        var player=T("Field.Player");var entity=T("Field.PhysicsEntity");var tick=T("Field.PhysicsEntityNextTick");
        var services=T("SangServices");var party=F(services,"Party");var field=F(services,"FieldState");
        var currentPlayer=new FieldDefinition("HSOptionalJumpActivePlayer",FieldAttributes.Assembly|FieldAttributes.Static,player);
        player.Fields.Add(currentPlayer);
        foreach(var method in player.Methods.Where(m=>(m.Name=="UpdateInput"||m.IsConstructor)&&m.HasBody).ToArray())
        {
            var capture=method.Body.GetILProcessor();
            if(method.IsConstructor)
            {
                // Never publish an uninitialized this reference before the base constructor.
                var initialized=method.Body.Instructions.First(i=>i.OpCode==Call&&i.Operand is MethodReference m&&m.Name==".ctor"&&m.DeclaringType.FullName==player.BaseType.FullName);
                var load=Instruction.Create(Ldarg_0);capture.InsertAfter(initialized,load);capture.InsertAfter(load,Instruction.Create(Stsfld,currentPlayer));
            }
            else
            {
                var head=method.Body.Instructions[0];capture.InsertBefore(head,Instruction.Create(Ldarg_0));capture.InsertBefore(head,Instruction.Create(Stsfld,currentPlayer));
            }
        }
        var playerEntity=F(player,"Entity");var member=F(player,"_member");
        var battler=T("Battle.BattlerBase");var hp=F(battler,"HPCurrent");var stats=F(battler,"Stats");var maximum=F(stats.FieldType.Resolve(),"HP");
        var pos=F(entity,"Pos");var newPos=F(tick,"NewPos");var vector=pos.FieldType.Resolve();
        var vx=module.ImportReference(F(vector,"X"));var vy=module.ImportReference(F(vector,"Y"));var vz=module.ImportReference(F(vector,"Z"));var radius=F(entity,"Radius");
        var safe=F(entity,"LastSafePos");var facing=F(entity,"Facing");var safeFacing=F(entity,"LastSafeFacing");
        var reset=F(tick,"ResetToLastSafePos");var isSafe=F(tick,"IsSafeCoord");
        MethodDefinition AddMethod(string name,TypeReference result,params TypeReference[] args)
        {
            var m=new MethodDefinition(name,MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig,result);
            foreach(var a in args)m.Parameters.Add(new ParameterDefinition(a));player.Methods.Add(m);return m;
        }
        MethodDefinition Match(string name,(int[] Bounds,int Value)[] rectangles,TypeReference result,int missing)
        {
            var method=AddMethod(name,result,module.TypeSystem.Single,module.TypeSystem.Single);var il=method.Body.GetILProcessor();
            foreach(var row in rectangles)
            {
                var next=Instruction.Create(Nop);
                foreach(var check in new[]{(Arg:0,Bound:row.Bounds[0],Lower:true),(Arg:0,Bound:row.Bounds[2]+1,Lower:false),
                                           (Arg:1,Bound:row.Bounds[1],Lower:true),(Arg:1,Bound:row.Bounds[3]+1,Lower:false)})
                {il.Emit(Ldarg,check.Arg);il.Emit(Ldc_R4,(float)check.Bound);il.Emit(check.Lower?Blt_Un:Bge_Un,next);}
                il.Emit(Ldc_I4,row.Value);il.Emit(Ret);il.Append(next);
            }
            il.Emit(Ldc_I4,missing);il.Emit(Ret);return method;
        }
        int[] Bounds(JsonElement row)=>row.EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        int Level(JsonElement area,string name)=>area.TryGetProperty(name,out var value)?value.GetInt32():spec.GetProperty(name).GetInt32();
        IEnumerable<JsonElement> Platforms(JsonElement area)
        {
            foreach(var rectangle in area.GetProperty("platform_rectangles").EnumerateArray())yield return rectangle;
            if(area.TryGetProperty("walking_bypass_rectangles",out var bypass))
                foreach(var rectangle in bypass.EnumerateArray())yield return rectangle;
        }
        var courseAt=Match("HSOptionalJumpCourseAt",areas.Select((c,i)=>(Bounds(c.GetProperty("bounds_xz")),i)).ToArray(),module.TypeSystem.Int32,-1);
        var platformAt=Match("HSOptionalJumpPlatformAt",areas.SelectMany(Platforms).Select(c=>(Bounds(c),1)).ToArray(),module.TypeSystem.Boolean,0);
        var footAt=Match("HSOptionalJumpFootYAt",areas.Select(c=>(Bounds(c.GetProperty("bounds_xz")),Level(c,"floor_y")+1)).ToArray(),module.TypeSystem.Int32,-10000);
        var recoveryAt=Match("HSOptionalJumpRecoveryYAt",areas.Select(c=>(Bounds(c.GetProperty("bounds_xz")),Level(c,"recovery_y"))).ToArray(),module.TypeSystem.Int32,-10000);
        var helper=AddMethod("HSApplyOptionalJumpRecovery",module.TypeSystem.Void,tick,entity);helper.Body.InitLocals=true;
        var p=new VariableDefinition(player);var currentCourse=new VariableDefinition(module.TypeSystem.Int32);
        var nextCourse=new VariableDefinition(module.TypeSystem.Int32);var actor=new VariableDefinition(member.FieldType);
        var damage=new VariableDefinition(module.TypeSystem.Int32);
        foreach(var local in new[]{p,currentCourse,nextCourse,actor,damage})helper.Body.Variables.Add(local);
        var h=helper.Body.GetILProcessor();var done=Instruction.Create(Ret);var fall=Instruction.Create(Nop);var applyDamage=Instruction.Create(Nop);
        h.Emit(Ldsfld,party);h.Emit(Brfalse,done);h.Emit(Ldsfld,party);h.Emit(Call,isEnabled);h.Emit(Brfalse,done);
        h.Emit(Ldsfld,field);h.Emit(Brfalse,done);h.Emit(Ldsfld,currentPlayer);h.Emit(Stloc,p);
        h.Emit(Ldloc,p);h.Emit(Brfalse,done);h.Emit(Ldarg_0);h.Emit(Brfalse,done);h.Emit(Ldarg_1);h.Emit(Brfalse,done);
        h.Emit(Ldloc,p);h.Emit(Ldfld,playerEntity);h.Emit(Ldarg_1);h.Emit(Ceq);h.Emit(Brfalse,done);
        void ReadVector(OpCode arg,FieldReference fieldValue,FieldReference component)
        {h.Emit(arg);h.Emit(Ldflda,fieldValue);h.Emit(Ldfld,component);}
        void GetCourse(OpCode arg,FieldDefinition fieldValue,VariableDefinition local)
        {ReadVector(arg,fieldValue,vx);ReadVector(arg,fieldValue,vz);h.Emit(Call,courseAt);h.Emit(Stloc,local);}
        GetCourse(Ldarg_1,pos,currentCourse);GetCourse(Ldarg_0,newPos,nextCourse);
        var inside=Instruction.Create(Nop);
        h.Emit(Ldloc,currentCourse);h.Emit(Ldc_I4_0);h.Emit(Bge,inside);h.Emit(Ldloc,nextCourse);h.Emit(Ldc_I4_0);h.Emit(Blt,done);h.Append(inside);
        // Native IsSafeCoord may see the visible noncolliding plane. Only a real
        // platform checkpoint is allowed to replace LastSafePos in these bounds.
        h.Emit(Ldarg_0);h.Emit(Ldc_I4_0);h.Emit(Stfld,isSafe);
        h.Emit(Ldloc,currentCourse);h.Emit(Ldc_I4_0);h.Emit(Blt,fall);
        h.Emit(Ldarg_1);h.Emit(Ldfld,F(entity,"IsGrounded"));h.Emit(Brfalse,fall);
        ReadVector(Ldarg_1,pos,vx);ReadVector(Ldarg_1,pos,vz);h.Emit(Call,platformAt);h.Emit(Brfalse,fall);
        foreach(var lower in new[]{true,false})
        {
            ReadVector(Ldarg_1,pos,vy);ReadVector(Ldarg_1,radius,vy);h.Emit(Sub);
            ReadVector(Ldarg_1,pos,vx);ReadVector(Ldarg_1,pos,vz);h.Emit(Call,footAt);h.Emit(Conv_R4);
            h.Emit(Ldc_R4,lower?-.1f:.1f);h.Emit(Add);h.Emit(lower?Blt_Un:Bgt_Un,fall);
        }
        h.Emit(Ldarg_1);h.Emit(Ldarg_1);h.Emit(Ldfld,pos);h.Emit(Stfld,safe);
        foreach(var component in new[]{vx,vz})
        {
            h.Emit(Ldarg_1);h.Emit(Ldflda,safe);ReadVector(Ldarg_1,pos,component);
            h.Emit(Conv_I4);h.Emit(Conv_R4);h.Emit(Ldc_R4,.5f);h.Emit(Add);h.Emit(Stfld,component);
        }
        h.Emit(Ldarg_1);h.Emit(Ldarg_1);h.Emit(Ldfld,facing);h.Emit(Stfld,safeFacing);
        h.Append(fall);h.Emit(Ldloc,nextCourse);h.Emit(Ldc_I4_0);h.Emit(Blt,done);
        ReadVector(Ldarg_0,newPos,vy);ReadVector(Ldarg_0,newPos,vx);ReadVector(Ldarg_0,newPos,vz);
        h.Emit(Call,recoveryAt);h.Emit(Conv_R4);h.Emit(Bge_Un,done);
        h.Emit(Ldarg_0);h.Emit(Ldfld,reset);h.Emit(Brtrue,done);
        h.Emit(Ldarg_0);h.Emit(Ldc_I4_1);h.Emit(Stfld,reset);
        h.Emit(Ldarg_0);h.Emit(Ldc_I4_1);h.Emit(Stfld,F(tick,"NewIsGrounded"));
        h.Emit(Ldloc,p);h.Emit(Ldfld,member);h.Emit(Stloc,actor);h.Emit(Ldloc,actor);h.Emit(Brfalse,done);
        h.Emit(Ldloc,actor);h.Emit(Ldfld,hp);h.Emit(Ldc_I4_1);h.Emit(Ble,done);
        h.Emit(Ldloc,actor);h.Emit(Ldfld,stats);h.Emit(Brfalse,done);
        h.Emit(Ldloc,actor);h.Emit(Ldfld,stats);h.Emit(Ldfld,maximum);h.Emit(Ldc_I4_0);h.Emit(Ble,done);
        h.Emit(Ldloc,actor);h.Emit(Ldfld,stats);h.Emit(Ldfld,maximum);h.Emit(Conv_I8);
        h.Emit(Ldc_I8,(long)spec.GetProperty("damage_percent").GetInt32());h.Emit(Mul);h.Emit(Ldc_I8,99L);h.Emit(Add);h.Emit(Ldc_I8,100L);h.Emit(Div);h.Emit(Conv_I4);h.Emit(Stloc,damage);
        h.Emit(Ldloc,damage);h.Emit(Ldloc,actor);h.Emit(Ldfld,hp);h.Emit(Ldc_I4_1);h.Emit(Sub);h.Emit(Ble,applyDamage);
        h.Emit(Ldloc,actor);h.Emit(Ldfld,hp);h.Emit(Ldc_I4_1);h.Emit(Sub);h.Emit(Stloc,damage);
        h.Append(applyDamage);h.Emit(Ldloc,actor);h.Emit(Ldloc,actor);h.Emit(Ldfld,hp);h.Emit(Ldloc,damage);h.Emit(Sub);h.Emit(Stfld,hp);h.Append(done);
        var apply=tick.Methods.Single(m=>m.Name=="Apply"&&m.Parameters.Count==1);var ai=apply.Body.GetILProcessor();var first=apply.Body.Instructions[0];
        foreach(var instruction in new[]{Instruction.Create(Ldarg_0),Instruction.Create(Ldarg_1),Instruction.Create(Call,helper)})ai.InsertBefore(first,instruction);
        InstallVoid(module);
    }

    static void InstallVoid(ModuleDefinition module)
    {
        var owner=module.GetType("Sang.Voxel.CVoxel");var voxel=module.GetType("Sang.Voxel.VoxelType");
        var types=owner.Fields.Single(f=>f.Name=="TYPES");var install=new MethodDefinition("HSInstallBlackVoid",MethodAttributes.Assembly|MethodAttributes.Static,module.TypeSystem.Void);owner.Methods.Add(install);
        var il=install.Body.GetILProcessor();const int id=249;
        il.Emit(Ldsfld,types);il.Emit(Ldc_I4,id);il.Emit(Ldsfld,types);il.Emit(Ldc_I4,17);il.Emit(Ldelem_Any,voxel);il.Emit(Stelem_Any,voxel);
        void Set(string name,Instruction value)
        {il.Emit(Ldsfld,types);il.Emit(Ldc_I4,id);il.Emit(Ldelema,voxel);il.Append(value);il.Emit(Stfld,voxel.Fields.Single(f=>f.Name==name));}
        Set("ID",Instruction.Create(Ldc_I4,id));Set("Name",Instruction.Create(Ldstr,"Black void"));Set("MaxVariant",Instruction.Create(Ldc_I4_0));
        foreach(var face in new[]{"Top","Side","Bot"})
        {Set("Tex"+face+"U",Instruction.Create(Ldc_R4,23f/24+1f/432));Set("Tex"+face+"V",Instruction.Create(Ldc_R4,6f/24+1f/432));}
        foreach(var name in new[]{"Visible","OccludesGeometry","OccludesLight"})Set(name,Instruction.Create(Ldc_I4_1));
        foreach(var name in new[]{"Collides","CollidesSubUnit","HasAlphaPixels","TriggersIndoor","NpcFloor","IsInvalid","IsLiquid","IsWater","IsBurning","IsSpikes","IsPrickly","IsBouncy","IsSlide","LightSource","HasFacing"})Set(name,Instruction.Create(Ldc_I4_0));
        il.Emit(Ldsfld,types);il.Emit(Ldc_I4,id);il.Emit(Ldelema,voxel);il.Emit(Ldc_I4_0);
        var boxes=voxel.Fields.Single(f=>f.Name=="BoundingBoxes");il.Emit(Newarr,((ArrayType)boxes.FieldType).ElementType);il.Emit(Stfld,boxes);il.Emit(Ret);
        var initialize=owner.Methods.Single(m=>m.Name=="InitializeVoxelTypes");var ii=initialize.Body.GetILProcessor();
        foreach(var ret in initialize.Body.Instructions.Where(i=>i.OpCode==Ret).ToArray())ii.InsertBefore(ret,Instruction.Create(Call,install));
    }
}
