using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class CinematicSubtitleLayoutPatch
{
    public static void Apply(ModuleDefinition module)
    {
        var window=module.GetType("Sang.Window.Narration.WindowNarration");
        var graphics=module.GetType("Sang.Gfx.Graphics");var fonts=module.GetType("Sang.Gfx.Fonts");
        var draw=window.Methods.Single(m=>m.Name=="Draw");
        var nativeCall=draw.Body.Instructions.Single(i=>i.Operand is MethodReference m && m.DeclaringType.FullName==fonts.FullName && m.Name=="Draw" && m.Parameters.Count==4);
        var nativeDraw=(MethodReference)nativeCall.Operand;
        var width=graphics.Fields.Single(f=>f.Name=="INTERNAL_RES_WIDTH");var height=graphics.Fields.Single(f=>f.Name=="INTERNAL_RES_HEIGHT");
        var vector=nativeDraw.Parameters[2].ParameterType;
        var ctor=(MethodReference)draw.Body.Instructions.First(i=>i.OpCode==Newobj && i.Operand is MethodReference m && m.DeclaringType.FullName==vector.FullName).Operand;
        var colorType=nativeDraw.Parameters[3].ParameterType;
        var white=new MethodReference("get_White",colorType,colorType){HasThis=false};
        MethodDefinition Add(string name,TypeReference result,params TypeReference[] args){
            var m=new MethodDefinition(name,MethodAttributes.Assembly|MethodAttributes.Static,result);window.Methods.Add(m);
            foreach(var t in args)m.Parameters.Add(new ParameterDefinition(t));return m;
        }
        var position=Add("HSSubtitlePosition",vector,module.TypeSystem.Int32);
        var il=position.Body.GetILProcessor();
        il.Emit(Ldsfld,width);il.Emit(Conv_R4);il.Emit(Ldc_R4,.5f);il.Emit(Mul);
        il.Emit(Ldsfld,height);il.Emit(Conv_R4);il.Emit(Ldc_R4,.73f);il.Emit(Mul);
        il.Emit(Ldarg_0);il.Emit(Conv_R4);il.Emit(Ldsfld,height);il.Emit(Conv_R4);il.Emit(Ldc_R4,.055f);il.Emit(Mul);il.Emit(Mul);il.Emit(OpCodes.Add);
        il.Emit(Newobj,ctor);il.Emit(Ret);
        var scale=Add("HSSubtitleScale",module.TypeSystem.Single,module.TypeSystem.Int32);
        scale.Body.InitLocals=true;var fit=new VariableDefinition(module.TypeSystem.Single);scale.Body.Variables.Add(fit);
        il=scale.Body.GetILProcessor();var standard=Instruction.Create(Ldc_R4,1.6f);
        il.Emit(Ldarg_0);il.Emit(Ldc_I4_0);il.Emit(Ble,standard);
        il.Emit(Ldsfld,width);il.Emit(Conv_R4);il.Emit(Ldc_R4,.84f);il.Emit(Mul);il.Emit(Ldarg_0);il.Emit(Conv_R4);il.Emit(Div);il.Emit(Stloc,fit);
        il.Emit(Ldloc,fit);il.Emit(Ldc_R4,1.6f);il.Emit(Bge,standard);il.Emit(Ldloc,fit);il.Emit(Ret);il.Append(standard);il.Emit(Ret);
        var color=Add("HSSubtitleColor",colorType);il=color.Body.GetILProcessor();il.Emit(Call,white);il.Emit(Ret);
        var wrapper=Add("HSDrawReadableSubtitle",module.TypeSystem.Void,
            nativeDraw.Parameters[0].ParameterType,nativeDraw.Parameters[1].ParameterType,vector,colorType,window,module.TypeSystem.Int32);
        il=wrapper.Body.GetILProcessor();var original=Instruction.Create(Ldarg_0);
        il.Emit(Ldarg,wrapper.Parameters[4]);il.Emit(Ldfld,window.Fields.Single(f=>f.Name=="HSCutsceneActive"));il.Emit(Brfalse,original);
        var fullDraw=fonts.Methods.Single(m=>m.Name=="Draw" && m.Parameters.Count==7 && m.Parameters[1].ParameterType.FullName=="System.Text.StringBuilder" && m.Parameters[4].ParameterType.MetadataType==MetadataType.Single);
        var measure=fonts.Methods.Single(m=>m.Name=="Measure" && m.Parameters.Count==2 && m.Parameters[1].ParameterType.FullName=="System.Text.StringBuilder");
        var multiply=(MethodReference)draw.Body.Instructions.First(i=>i.Operand is MethodReference m && m.Name=="op_Multiply").Operand;
        var visibility=module.GetType("Sang.Window.WindowBase").Fields.Single(f=>f.Name=="_visibility");
        il.Emit(Ldc_I4_1);il.Emit(Ldarg_1); // StandardBold
        il.Emit(Ldarg,wrapper.Parameters[5]);il.Emit(Call,position);il.Emit(Call,color);
        il.Emit(Ldarg,wrapper.Parameters[4]);il.Emit(Ldfld,visibility);il.Emit(Call,multiply);
        il.Emit(Ldc_I4_1);il.Emit(Ldarg_1);il.Emit(Call,measure);il.Emit(Call,scale);
        il.Emit(Ldc_I4_2);il.Emit(Ldc_I4_1); // Outlined, Center
        il.Emit(Call,fullDraw);il.Emit(Ret);
        il.Append(original);il.Emit(Ldarg_1);il.Emit(Ldarg_2);il.Emit(Ldarg_3);il.Emit(Call,nativeDraw);il.Emit(Ret);
        var processor=draw.Body.GetILProcessor();processor.InsertBefore(nativeCall,Instruction.Create(Ldarg_0));processor.InsertBefore(nativeCall,Instruction.Create(Ldloc_1));nativeCall.Operand=wrapper;

        var titlePosition=Add("HSOpeningTitlePosition",vector);
        il=titlePosition.Body.GetILProcessor();
        il.Emit(Ldsfld,width);il.Emit(Conv_R4);il.Emit(Ldc_R4,.5f);il.Emit(Mul);
        il.Emit(Ldsfld,height);il.Emit(Conv_R4);il.Emit(Ldc_R4,.5f);il.Emit(Mul);
        // Font draw positions are line tops; center the 1.6-scale 20px title vertically.
        il.Emit(Ldc_R4,16f);il.Emit(Sub);il.Emit(Newobj,ctor);il.Emit(Ret);
        var titleDraw=new MethodDefinition("HSDrawOpeningTitle",MethodAttributes.Assembly,module.TypeSystem.Void);
        window.Methods.Add(titleDraw);titleDraw.Body.InitLocals=true;
        var alpha=new VariableDefinition(module.TypeSystem.Single);titleDraw.Body.Variables.Add(alpha);
        il=titleDraw.Body.GetILProcessor();var done=Instruction.Create(Ret);
        il.Emit(Ldarg_0);il.Emit(Call,window.Methods.Single(m=>m.Name=="HSCutsceneTitleAlpha"));il.Emit(Stloc,alpha);
        il.Emit(Ldloc,alpha);il.Emit(Ldc_R4,0f);il.Emit(Ble,done);
        var builder=nativeDraw.Parameters[1].ParameterType;
        var builderCtor=new MethodReference(".ctor",module.TypeSystem.Void,builder){HasThis=true};
        builderCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        il.Emit(Ldc_I4_1);il.Emit(Call,window.Methods.Single(m=>m.Name=="HSCutsceneTitleText"));il.Emit(Newobj,builderCtor);
        il.Emit(Call,titlePosition);il.Emit(Call,white);
        il.Emit(Ldloc,alpha);il.Emit(Ldarg_0);il.Emit(Ldfld,visibility);il.Emit(Mul);il.Emit(Call,multiply);
        il.Emit(Ldc_R4,1.6f);il.Emit(Ldc_I4_0);il.Emit(Ldc_I4_1); // Clean white, centered, no subtitle outline.
        il.Emit(Call,fullDraw);il.Append(done);
        var artCall=draw.Body.Instructions.Single(i=>i.Operand is MethodReference m && m.Name=="HSDrawCutsceneArt");
        var titleThis=Instruction.Create(Ldarg_0);processor.InsertAfter(artCall,titleThis);processor.InsertAfter(titleThis,Instruction.Create(Call,titleDraw));
    }
}
