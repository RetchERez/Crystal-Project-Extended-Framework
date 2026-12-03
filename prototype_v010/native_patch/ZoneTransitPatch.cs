using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// By RetchERezzed. Same-world section presentation; never moves the player.
internal static class ZoneTransitPatch
{
    internal static void Apply(ModuleDefinition module, MethodDefinition isEnabled, string canonDirectory)
    {
        using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(canonDirectory,"ZONE_SECTIONS.json")));
        var spec=document.RootElement;var zones=spec.GetProperty("zones").EnumerateArray().ToArray();
        var transition=spec.GetProperty("transition");
        int Setting(string name)=>transition.GetProperty(name).GetInt32();
        var fadeOut=Setting("fade_out_ticks");var black=Setting("black_ticks");var fadeIn=Setting("fade_in_ticks");
        var duration=fadeOut+black+fadeIn;var cooldown=Setting("cooldown_ticks");var grace=Setting("arrival_grace_ticks");
        if(spec.GetProperty("version").GetInt32()!=1||zones.Length!=15||fadeOut!=12||black!=1||fadeIn!=12||cooldown!=120||grace!=120)
            throw new InvalidDataException("Unsupported fifteen-section timing contract");
        var worldName=spec.GetProperty("world_name").GetString()!;
        var marker=transition.GetProperty("arrival_grace_marker").GetString()!;
        var portalKeys=spec.GetProperty("links").EnumerateArray().Select(x=>x.GetProperty("npc_key").GetString()!).Distinct().ToArray();
        TypeDefinition T(string name)=>module.GetType("Sang."+name)??throw new InvalidDataException(name);
        FieldDefinition F(TypeDefinition owner,string name)=>owner.Fields.Single(f=>f.Name==name);
        var field=T("Field.VoxelField");var player=T("Field.Player");var entity=T("Field.PhysicsEntity");
        var state=T("Field.FieldState");var services=T("SangServices");var scene=T("Scene.SceneField");var sceneBase=T("Scene.SceneBase");
        var processor=T("Field.EntityAction.EntityActionProcessor");var action=T("Field.EntityAction.EntityAction");
        var spark=T("Field.Entity.EntitySpark");var entityBase=T("Field.Entity.EntityBase");
        var nativePlayer=F(field,"_player");var nativeBody=F(player,"Entity");var nativeProcessor=F(field,"_entityActionProcessor");
        var position=F(entity,"Pos");var radius=F(entity,"Radius");var vector=position.FieldType.Resolve();
        var vx=module.ImportReference(F(vector,"X"));var vy=module.ImportReference(F(vector,"Y"));var vz=module.ImportReference(F(vector,"Z"));
        FieldDefinition StateField(string name,TypeReference type,bool shared=false)
        {var f=new FieldDefinition(name,FieldAttributes.Assembly|(shared?FieldAttributes.Static:0),type);field.Fields.Add(f);return f;}
        var seeded=StateField("HSZoneSeeded",module.TypeSystem.Boolean);var last=StateField("HSZoneLast",module.TypeSystem.Int32);
        var candidate=StateField("HSZoneCandidate",module.TypeSystem.Int32);var stable=StateField("HSZoneStableTicks",module.TypeSystem.Int32);
        var phase=StateField("HSZoneFadeTick",module.TypeSystem.Int32);var cooling=StateField("HSZoneCooldown",module.TypeSystem.Int32);
        var remaining=StateField("HSZoneGrace",module.TypeSystem.Int32);var tracked=StateField("HSZoneTrackedPlayer",entity);
        var active=StateField("HSZoneActiveField",field,true);
        MethodDefinition Make(TypeDefinition owner,string name,TypeReference result,params TypeReference[] args)
        {
            var m=new MethodDefinition(name,MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig,result);
            foreach(var arg in args)m.Parameters.Add(new ParameterDefinition(arg));owner.Methods.Add(m);m.Body.InitLocals=true;return m;
        }
        var equals=new MethodReference("op_Equality",module.TypeSystem.Boolean,module.TypeSystem.String);
        equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));equals.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        var at=Make(field,"HSZoneAt",module.TypeSystem.Int32,module.TypeSystem.Single,module.TypeSystem.Single,module.TypeSystem.Single);
        var zi=at.Body.GetILProcessor();
        void Rectangle(JsonElement rect,Instruction fail)
        {
            var b=rect.EnumerateArray().Select(x=>x.GetDouble()).ToArray();
            foreach(var row in new[]{(Arg:0,Bound:b[0],Lower:true),(Arg:0,Bound:b[2]+1,Lower:false),
                                     (Arg:2,Bound:b[1],Lower:true),(Arg:2,Bound:b[3]+1,Lower:false)})
            {zi.Emit(Ldarg,row.Arg);zi.Emit(Conv_R8);zi.Emit(Ldc_R8,row.Bound);zi.Emit(row.Lower?Blt_Un:Bge_Un,fail);}
        }
        foreach(var row in spec.GetProperty("height_overrides").EnumerateArray())
        {
            var next=Instruction.Create(Nop);Rectangle(row.GetProperty("bounds_xz"),next);
            zi.Emit(Ldarg_1);zi.Emit(Conv_R8);zi.Emit(Ldc_R8,row.GetProperty("min_foot_y").GetDouble());zi.Emit(Blt_Un,next);
            zi.Emit(Ldarg_1);zi.Emit(Conv_R8);zi.Emit(Ldc_R8,row.GetProperty("max_foot_y").GetDouble());zi.Emit(Bgt_Un,next);
            zi.Emit(Ldc_I4,row.GetProperty("zone_id").GetInt32());zi.Emit(Ret);zi.Append(next);
        }
        foreach(var zone in zones)
        {
            var id=zone.GetProperty("id").GetInt32();
            foreach(var rect in zone.GetProperty("rectangles_xz").EnumerateArray())
            {var next=Instruction.Create(Nop);Rectangle(rect,next);zi.Emit(Ldc_I4,id);zi.Emit(Ret);zi.Append(next);}
            foreach(var hull in zone.GetProperty("convex_hulls_xz").EnumerateArray())
            {
                var points=hull.EnumerateArray().Select(p=>p.EnumerateArray().Select(x=>x.GetDouble()).ToArray()).ToArray();
                if(points.Length<3)throw new InvalidDataException("Section hull needs three vertices");
                double area=0;for(int i=0;i<points.Length;i++){var a=points[i];var b=points[(i+1)%points.Length];area+=a[0]*b[1]-b[0]*a[1];}
                var sign=area>=0?1d:-1d;var next=Instruction.Create(Nop);
                for(int i=0;i<points.Length;i++)
                {
                    var a=points[i];var b=points[(i+1)%points.Length];
                    zi.Emit(Ldarg_2);zi.Emit(Conv_R8);zi.Emit(Ldc_R8,a[1]);zi.Emit(Sub);zi.Emit(Ldc_R8,b[0]-a[0]);zi.Emit(Mul);
                    zi.Emit(Ldarg_0);zi.Emit(Conv_R8);zi.Emit(Ldc_R8,a[0]);zi.Emit(Sub);zi.Emit(Ldc_R8,b[1]-a[1]);zi.Emit(Mul);zi.Emit(Sub);
                    zi.Emit(Ldc_R8,sign);zi.Emit(Mul);zi.Emit(Ldc_R8,-.000001d);zi.Emit(Blt_Un,next);
                }
                zi.Emit(Ldc_I4,id);zi.Emit(Ret);zi.Append(next);
            }
        }
        zi.Emit(Ldc_I4_M1);zi.Emit(Ret);

        var reset=Make(field,"HSZoneReset",module.TypeSystem.Void,field);var r=reset.Body.GetILProcessor();var resetDone=Instruction.Create(Ret);
        r.Emit(Ldarg_0);r.Emit(Brfalse,resetDone);
        foreach(var f in new[]{seeded,last,candidate,stable,phase,cooling,remaining}){r.Emit(Ldarg_0);r.Emit(Ldc_I4_0);r.Emit(Stfld,f);}
        r.Emit(Ldarg_0);r.Emit(Ldnull);r.Emit(Stfld,tracked);r.Emit(Ldsfld,active);r.Emit(Ldarg_0);r.Emit(Bne_Un,resetDone);
        r.Emit(Ldnull);r.Emit(Stsfld,active);r.Append(resetDone);

        var cinematic=Make(processor,"HSZoneHasCinematic",module.TypeSystem.Boolean,processor);
        var cg=cinematic.Body.GetILProcessor();var notCinematic=Instruction.Create(Ldc_I4_0);
        var pauseGetter=processor.Methods.Single(m=>m.Name=="get_IsEverythingPaused");
        var queueCount=(MethodReference)pauseGetter.Body.Instructions.Single(i=>i.Operand is MethodReference m&&m.Name=="get_Count").Operand;
        var queuePeek=(MethodReference)pauseGetter.Body.Instructions.Single(i=>i.Operand is MethodReference m&&m.Name=="Peek").Operand;
        cg.Emit(Ldarg_0);cg.Emit(Brfalse,notCinematic);cg.Emit(Ldarg_0);cg.Emit(Ldfld,F(processor,"_queuedActions"));cg.Emit(Callvirt,queueCount);cg.Emit(Brfalse,notCinematic);
        cg.Emit(Ldarg_0);cg.Emit(Ldfld,F(processor,"_queuedActions"));cg.Emit(Callvirt,queuePeek);cg.Emit(Ldfld,F(action,"Context"));cg.Emit(Ldc_I4_2);cg.Emit(Ceq);cg.Emit(Ret);cg.Append(notCinematic);cg.Emit(Ret);

        var usable=Make(field,"HSZoneUsable",module.TypeSystem.Boolean,field);var u=usable.Body.GetILProcessor();var no=Instruction.Create(Ldc_I4_0);
        var cacheType=T("Voxel.ZCache");var caches=F(cacheType,"Inst");var cache=new VariableDefinition(cacheType);
        var fieldScene=new VariableDefinition(scene);usable.Body.Variables.Add(cache);usable.Body.Variables.Add(fieldScene);
        u.Emit(Ldarg_0);u.Emit(Brfalse,no);u.Emit(Ldsfld,F(services,"Party"));u.Emit(Brfalse,no);
        u.Emit(Ldsfld,F(services,"Party"));u.Emit(Call,isEnabled);u.Emit(Brfalse,no);
        u.Emit(Ldsfld,F(services,"FieldState"));u.Emit(Brfalse,no);
        foreach(var check in new[]{("IsSetup",false),("IsPaused",true)})
        {u.Emit(Ldsfld,F(services,"FieldState"));u.Emit(Ldfld,F(state,check.Item1));u.Emit(check.Item2?Brtrue:Brfalse,no);}
        u.Emit(Ldarg_0);u.Emit(Ldfld,nativePlayer);u.Emit(Brfalse,no);u.Emit(Ldarg_0);u.Emit(Ldfld,nativePlayer);u.Emit(Ldfld,nativeBody);u.Emit(Brfalse,no);
        u.Emit(Ldarg_0);u.Emit(Ldfld,nativeProcessor);u.Emit(Brfalse,no);
        u.Emit(Ldarg_0);u.Emit(Ldfld,nativeProcessor);u.Emit(Callvirt,processor.Methods.Single(m=>m.Name=="get_IsEverythingPaused"));u.Emit(Brtrue,no);
        u.Emit(Ldarg_0);u.Emit(Ldfld,nativeProcessor);u.Emit(Call,cinematic);u.Emit(Brtrue,no);
        u.Emit(Ldsfld,F(services,"SceneManager"));u.Emit(Brfalse,no);u.Emit(Ldsfld,F(services,"SceneManager"));u.Emit(Ldstr,"SceneField");
        u.Emit(Callvirt,T("Scene.SceneManager").Methods.Single(m=>m.Name=="GetScene"));u.Emit(Isinst,scene);u.Emit(Stloc,fieldScene);
        u.Emit(Ldloc,fieldScene);u.Emit(Brfalse,no);u.Emit(Ldloc,fieldScene);u.Emit(Ldfld,F(sceneBase,"State"));u.Emit(Ldc_I4_4);u.Emit(Bne_Un,no);
        u.Emit(Ldloc,fieldScene);u.Emit(Callvirt,scene.Methods.Single(m=>m.Name=="GetVoxelField"));u.Emit(Ldarg_0);u.Emit(Bne_Un,no);
        u.Emit(Ldsfld,caches);u.Emit(Brfalse,no);
        u.Emit(Ldsfld,F(services,"FieldState"));u.Emit(Ldfld,F(state,"ZCacheIndex"));u.Emit(Ldc_I4_0);u.Emit(Blt,no);
        u.Emit(Ldsfld,F(services,"FieldState"));u.Emit(Ldfld,F(state,"ZCacheIndex"));u.Emit(Ldsfld,caches);u.Emit(Ldlen);u.Emit(Conv_I4);u.Emit(Bge,no);
        u.Emit(Ldsfld,caches);u.Emit(Ldsfld,F(services,"FieldState"));u.Emit(Ldfld,F(state,"ZCacheIndex"));u.Emit(Ldelem_Ref);u.Emit(Stloc,cache);
        u.Emit(Ldloc,cache);u.Emit(Brfalse,no);u.Emit(Ldloc,cache);u.Emit(Callvirt,cacheType.Methods.Single(m=>m.Name=="GetWorldName"));u.Emit(Ldstr,worldName);u.Emit(Call,equals);u.Emit(Ret);u.Append(no);u.Emit(Ret);

        void Body(ILProcessor il){il.Emit(Ldarg_0);il.Emit(Ldfld,nativePlayer);il.Emit(Ldfld,nativeBody);}
        void CurrentZone(ILProcessor il)
        {
            Body(il);il.Emit(Ldflda,position);il.Emit(Ldfld,vx);
            Body(il);il.Emit(Ldflda,position);il.Emit(Ldfld,vy);Body(il);il.Emit(Ldflda,radius);il.Emit(Ldfld,vy);il.Emit(Sub);
            Body(il);il.Emit(Ldflda,position);il.Emit(Ldfld,vz);il.Emit(Call,at);
        }
        void Set(ILProcessor il,FieldDefinition f,int value){il.Emit(Ldarg_0);il.Emit(Ldc_I4,value);il.Emit(Stfld,f);}
        var tick=Make(field,"HSZoneTick",module.TypeSystem.Void,field);var t=tick.Body.GetILProcessor();var done=Instruction.Create(Ret);
        var valid=Instruction.Create(Nop);var same=Instruction.Create(Nop);var zoneVar=new VariableDefinition(module.TypeSystem.Int32);tick.Body.Variables.Add(zoneVar);
        t.Emit(Ldarg_0);t.Emit(Call,usable);t.Emit(Brtrue,valid);t.Emit(Ldarg_0);t.Emit(Call,reset);t.Emit(Ret);t.Append(valid);
        t.Emit(Ldarg_0);t.Emit(Ldfld,tracked);Body(t);t.Emit(Beq,same);t.Emit(Ldarg_0);t.Emit(Call,reset);
        t.Emit(Ldarg_0);Body(t);t.Emit(Stfld,tracked);t.Append(same);t.Emit(Ldarg_0);t.Emit(Stsfld,active);
        t.Emit(Ldarg_0);t.Emit(Ldfld,nativeProcessor);t.Emit(Callvirt,processor.Methods.Single(m=>m.Name=="get_IsBusy"));t.Emit(Brtrue,done);
        foreach(var f in new[]{cooling,remaining})
        {var skip=Instruction.Create(Nop);t.Emit(Ldarg_0);t.Emit(Ldfld,f);t.Emit(Ldc_I4_0);t.Emit(Ble,skip);t.Emit(Ldarg_0);t.Emit(Ldarg_0);t.Emit(Ldfld,f);t.Emit(Ldc_I4_1);t.Emit(Sub);t.Emit(Stfld,f);t.Append(skip);}
        var phaseDone=Instruction.Create(Nop);t.Emit(Ldarg_0);t.Emit(Ldfld,phase);t.Emit(Ldc_I4_0);t.Emit(Ble,phaseDone);
        t.Emit(Ldarg_0);t.Emit(Ldarg_0);t.Emit(Ldfld,phase);t.Emit(Ldc_I4_1);t.Emit(Add);t.Emit(Stfld,phase);
        t.Emit(Ldarg_0);t.Emit(Ldfld,phase);t.Emit(Ldc_I4,duration);t.Emit(Ble,phaseDone);Set(t,phase,0);t.Append(phaseDone);
        CurrentZone(t);t.Emit(Stloc,zoneVar);t.Emit(Ldloc,zoneVar);t.Emit(Ldc_I4_0);var known=Instruction.Create(Nop);t.Emit(Bge,known);Set(t,stable,0);t.Emit(Ret);t.Append(known);
        var seededAlready=Instruction.Create(Nop);t.Emit(Ldarg_0);t.Emit(Ldfld,seeded);t.Emit(Brtrue,seededAlready);
        Set(t,seeded,1);t.Emit(Ldarg_0);t.Emit(Ldloc,zoneVar);t.Emit(Stfld,last);t.Emit(Ret);t.Append(seededAlready);
        var changed=Instruction.Create(Nop);t.Emit(Ldarg_0);t.Emit(Ldfld,last);t.Emit(Ldloc,zoneVar);t.Emit(Bne_Un,changed);Set(t,stable,0);t.Emit(Ret);t.Append(changed);
        var notCooling=Instruction.Create(Nop);t.Emit(Ldarg_0);t.Emit(Ldfld,cooling);t.Emit(Ldc_I4_0);t.Emit(Ble,notCooling);
        t.Emit(Ldarg_0);t.Emit(Ldloc,zoneVar);t.Emit(Stfld,last);Set(t,stable,0);t.Emit(Ret);t.Append(notCooling);
        var repeat=Instruction.Create(Nop);t.Emit(Ldarg_0);t.Emit(Ldfld,stable);t.Emit(Brfalse,repeat);
        t.Emit(Ldarg_0);t.Emit(Ldfld,candidate);t.Emit(Ldloc,zoneVar);var start=Instruction.Create(Nop);t.Emit(Beq,start);t.Append(repeat);
        t.Emit(Ldarg_0);t.Emit(Ldloc,zoneVar);t.Emit(Stfld,candidate);Set(t,stable,1);t.Emit(Ret);t.Append(start);
        t.Emit(Ldarg_0);t.Emit(Ldloc,zoneVar);t.Emit(Stfld,last);Set(t,stable,0);Set(t,phase,1);Set(t,cooling,cooldown);Set(t,remaining,grace);t.Append(done);

        var arrival=Make(field,"HSZoneArrive",module.TypeSystem.Void,field);var ar=arrival.Body.GetILProcessor();var arrivalDone=Instruction.Create(Ret);
        ar.Emit(Ldarg_0);ar.Emit(Call,usable);ar.Emit(Brfalse,arrivalDone);ar.Emit(Ldarg_0);ar.Emit(Stsfld,active);
        ar.Emit(Ldarg_0);Body(ar);ar.Emit(Stfld,tracked);ar.Emit(Ldarg_0);CurrentZone(ar);ar.Emit(Stfld,last);
        ar.Emit(Ldarg_0);ar.Emit(Ldarg_0);ar.Emit(Ldfld,last);ar.Emit(Ldc_I4_0);ar.Emit(Clt);ar.Emit(Ldc_I4_0);ar.Emit(Ceq);ar.Emit(Stfld,seeded);
        Set(ar,stable,0);Set(ar,phase,0);Set(ar,cooling,cooldown);Set(ar,remaining,grace);ar.Append(arrivalDone);

        var alpha=Make(field,"HSZoneOverlayAlpha",module.TypeSystem.Single,field);var al=alpha.Body.GetILProcessor();var zero=Instruction.Create(Ldc_R4,0f);var fadeBack=Instruction.Create(Nop);var plateau=Instruction.Create(Nop);
        al.Emit(Ldarg_0);al.Emit(Brfalse,zero);al.Emit(Ldarg_0);al.Emit(Ldfld,phase);al.Emit(Ldc_I4_0);al.Emit(Ble,zero);
        al.Emit(Ldarg_0);al.Emit(Ldfld,phase);al.Emit(Ldc_I4,duration);al.Emit(Bgt,zero);
        al.Emit(Ldarg_0);al.Emit(Ldfld,phase);al.Emit(Ldc_I4,fadeOut);al.Emit(Bgt,plateau);
        al.Emit(Ldarg_0);al.Emit(Ldfld,phase);al.Emit(Conv_R4);al.Emit(Ldc_R4,(float)fadeOut);al.Emit(Div);al.Emit(Ret);al.Append(plateau);
        al.Emit(Ldarg_0);al.Emit(Ldfld,phase);al.Emit(Ldc_I4,fadeOut+black);al.Emit(Bgt,fadeBack);al.Emit(Ldc_R4,1f);al.Emit(Ret);al.Append(fadeBack);
        al.Emit(Ldc_I4,duration);al.Emit(Ldarg_0);al.Emit(Ldfld,phase);al.Emit(Sub);al.Emit(Conv_R4);al.Emit(Ldc_R4,(float)fadeIn);al.Emit(Div);al.Emit(Ret);al.Append(zero);al.Emit(Ret);
        var mask=Make(field,"HSZoneMaskOpacity",module.TypeSystem.Single,module.TypeSystem.Single,field);var mi=mask.Body.GetILProcessor();var use=Instruction.Create(Nop);var native=Instruction.Create(Ldarg_0);
        mi.Emit(Ldarg_1);mi.Emit(Call,usable);mi.Emit(Brtrue,use);mi.Emit(Ldarg_1);mi.Emit(Call,reset);mi.Emit(Ldarg_0);mi.Emit(Ret);mi.Append(use);
        mi.Emit(Ldarg_1);mi.Emit(Ldfld,nativeProcessor);mi.Emit(Callvirt,processor.Methods.Single(m=>m.Name=="get_IsBusy"));mi.Emit(Brtrue,native);
        var max=new MethodReference("Max",module.TypeSystem.Single,new TypeReference("System","Math",module,module.TypeSystem.Object.Scope));max.Parameters.Add(new ParameterDefinition(module.TypeSystem.Single));max.Parameters.Add(new ParameterDefinition(module.TypeSystem.Single));
        mi.Emit(Ldarg_0);mi.Emit(Ldarg_1);mi.Emit(Call,alpha);mi.Emit(Call,max);mi.Emit(Ret);mi.Append(native);mi.Emit(Ret);

        var allow=Make(field,"HSZoneAllowSparkContact",module.TypeSystem.Boolean,processor,spark);var c=allow.Body.GetILProcessor();var yes=Instruction.Create(Ldc_I4_1);var allowedField=new VariableDefinition(field);allow.Body.Variables.Add(allowedField);
        c.Emit(Ldsfld,active);c.Emit(Stloc,allowedField);c.Emit(Ldloc,allowedField);c.Emit(Brfalse,yes);c.Emit(Ldloc,allowedField);c.Emit(Call,usable);
        var contactValid=Instruction.Create(Nop);c.Emit(Brtrue,contactValid);c.Emit(Ldloc,allowedField);c.Emit(Call,reset);c.Emit(Br,yes);c.Append(contactValid);
        c.Emit(Ldloc,allowedField);c.Emit(Ldfld,nativeProcessor);c.Emit(Ldarg_0);c.Emit(Bne_Un,yes);
        c.Emit(Ldloc,allowedField);c.Emit(Ldfld,remaining);c.Emit(Ldc_I4_0);c.Emit(Ble,yes);c.Emit(Ldarg_1);c.Emit(Brfalse,yes);
        c.Emit(Ldarg_1);c.Emit(Ldfld,F(spark,"IsUnique"));c.Emit(Brtrue,yes);c.Emit(Ldarg_1);c.Emit(Ldfld,F(entityBase,"Entity"));c.Emit(Brfalse,yes);
        foreach(var biome in new[]{"BiomeID","BaseBiomeID"}){c.Emit(Ldarg_1);c.Emit(Ldfld,F(entityBase,"Entity"));c.Emit(Ldfld,F(entity,biome));c.Emit(Ldc_I4,186);c.Emit(Beq,yes);}
        c.Emit(Ldc_I4_0);c.Emit(Ret);c.Append(yes);c.Emit(Ret);

        var stepType=T("SangEntity.SangEntityNpcAction");var dataType=T("SangEntity.NpcActionData.NpcActionDataSetVariable");var npc=T("Field.Entity.EntityNpc");
        var handle=Make(action,"HSZoneHandleMarker",module.TypeSystem.Boolean,action,stepType);var hm=handle.Body.GetILProcessor();var unhandled=Instruction.Create(Ldc_I4_0);var hit=Instruction.Create(Nop);
        var data=new VariableDefinition(dataType);handle.Body.Variables.Add(data);
        hm.Emit(Ldarg_1);hm.Emit(Brfalse,unhandled);hm.Emit(Ldarg_1);hm.Emit(Callvirt,stepType.Methods.Single(m=>m.Name=="get_ActionType"));hm.Emit(Ldc_I4_6);hm.Emit(Bne_Un,unhandled);
        hm.Emit(Ldarg_1);hm.Emit(Ldfld,F(stepType,"Data"));hm.Emit(Isinst,dataType);hm.Emit(Stloc,data);hm.Emit(Ldloc,data);hm.Emit(Brfalse,unhandled);
        hm.Emit(Ldloc,data);hm.Emit(Ldfld,F(dataType,"Scope"));hm.Emit(Ldc_I4_2);hm.Emit(Bne_Un,unhandled);
        hm.Emit(Ldloc,data);hm.Emit(Ldfld,F(dataType,"VariableType"));hm.Emit(Brtrue,unhandled);
        hm.Emit(Ldloc,data);hm.Emit(Ldfld,F(dataType,"VariableKey"));hm.Emit(Ldstr,marker);hm.Emit(Call,equals);hm.Emit(Brfalse,unhandled);
        hm.Emit(Ldloc,data);hm.Emit(Ldfld,F(dataType,"Flag"));hm.Emit(Brfalse,unhandled);
        hm.Emit(Ldarg_0);hm.Emit(Ldfld,F(action,"_npc"));hm.Emit(Brfalse,unhandled);
        foreach(var key in portalKeys){hm.Emit(Ldarg_0);hm.Emit(Ldfld,F(action,"_npc"));hm.Emit(Ldfld,F(npc,"Key"));hm.Emit(Ldstr,key);hm.Emit(Call,equals);hm.Emit(Brtrue,hit);}
        hm.Emit(Br,unhandled);hm.Append(hit);hm.Emit(Ldsfld,F(action,"_voxelField"));hm.Emit(Call,usable);hm.Emit(Brfalse,unhandled);
        hm.Emit(Ldsfld,F(action,"_voxelField"));hm.Emit(Call,arrival);hm.Emit(Ldc_I4_1);hm.Emit(Ret);hm.Append(unhandled);hm.Emit(Ret);

        // All original return branches now pass through the post-update guard.
        var update=field.Methods.Single(m=>m.Name=="Update"&&m.Parameters.Count==0);var ui=update.Body.GetILProcessor();
        foreach(var ret in update.Body.Instructions.Where(i=>i.OpCode==Ret).ToArray())
        {ret.OpCode=Nop;var load=Instruction.Create(Ldarg_0);var call=Instruction.Create(Call,tick);ui.InsertAfter(ret,load);ui.InsertAfter(load,call);ui.InsertAfter(call,Instruction.Create(Ret));}
        var setup=field.Methods.Single(m=>m.Name=="SetupAsync");var si=setup.Body.GetILProcessor();var head=setup.Body.Instructions[0];si.InsertBefore(head,Instruction.Create(Ldarg_0));si.InsertBefore(head,Instruction.Create(Call,reset));
        var render=scene.Methods.Single(m=>m.Name=="RenderMask");var ri=render.Body.GetILProcessor();var opacity=render.Body.Instructions.Single(i=>i.Operand==F(scene,"_maskOpacity"));
        var loadScene=Instruction.Create(Ldarg_0);var loadField=Instruction.Create(Ldfld,F(scene,"_voxelField"));ri.InsertAfter(opacity,loadScene);ri.InsertAfter(loadScene,loadField);ri.InsertAfter(loadField,Instruction.Create(Call,mask));
        var interpret=action.Methods.Single(m=>m.Name=="InterpretNpcActionStep");var ii=interpret.Body.GetILProcessor();head=interpret.Body.Instructions[0];
        foreach(var instruction in new[]{Instruction.Create(Ldarg_0),Instruction.Create(Ldarg_1),Instruction.Create(Call,handle),Instruction.Create(Brfalse,head),Instruction.Create(Ret)})ii.InsertBefore(head,instruction);
        var checks=processor.Methods.Single(m=>m.Name=="CheckForActions");var ci=checks.Body.GetILProcessor();
        var sparkSetup=checks.Body.Instructions.Single(i=>i.Operand is MethodReference m&&m.DeclaringType.FullName==action.FullName&&m.Name=="Setup"&&m.Parameters.Count==1&&m.Parameters[0].ParameterType.FullName==spark.FullName);
        var item=sparkSetup.Previous;var index=item.Previous;var list=index.Previous;var manager=list.Previous;
        var pool=sparkSetup;while(!(pool.Operand is MethodReference method&&method.Name=="GetPooledAction"))pool=pool.Previous;
        var contact=pool.Previous;var contactSkip=contact.Previous.Operand as Instruction??throw new InvalidDataException("Spark contact branch changed");
        if(contact.OpCode!=Ldarg_0||index.Operand is not VariableDefinition slot)throw new InvalidDataException("Spark contact load changed");
        foreach(var instruction in new[]{Instruction.Create(Ldarg_0),Instruction.Create(Ldarg_0),Instruction.Create(Ldfld,(FieldReference)manager.Operand),Instruction.Create(Ldfld,(FieldReference)list.Operand),Instruction.Create(Ldloc,slot),Instruction.Create(Callvirt,(MethodReference)item.Operand),Instruction.Create(Call,allow),Instruction.Create(Brfalse,contactSkip)})ci.InsertBefore(contact,instruction);
        // Cecil preserves short branch encodings; inserted guards can move an
        // existing target beyond their signed-byte range.
        foreach(var method in new[]{checks,update,interpret})
            foreach(var instruction in method.Body.Instructions)
                instruction.OpCode=instruction.OpCode.Code switch
                {
                    Code.Br_S=>Br,Code.Brfalse_S=>Brfalse,Code.Brtrue_S=>Brtrue,Code.Beq_S=>Beq,
                    Code.Bge_S=>Bge,Code.Bgt_S=>Bgt,Code.Ble_S=>Ble,Code.Blt_S=>Blt,
                    Code.Bge_Un_S=>Bge_Un,Code.Bgt_Un_S=>Bgt_Un,Code.Ble_Un_S=>Ble_Un,Code.Blt_Un_S=>Blt_Un,
                    Code.Bne_Un_S=>Bne_Un,Code.Leave_S=>Leave,_=>instruction.OpCode
                };
    }
}
