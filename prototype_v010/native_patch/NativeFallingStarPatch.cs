using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Native SpriteBatch scene. Only the player's owned idle actor sheet is sampled.
internal static class NativeFallingStarPatch
{
    public static MethodDefinition Apply(ModuleDefinition module, TypeDefinition window,
        FieldDefinition frame, FieldDefinition opacity)
    {
        TypeDefinition T(string name) => module.GetType("Sang." + name);
        FieldDefinition F(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        MethodDefinition Add(string name, TypeReference result, bool isStatic, params TypeReference[] args)
        {
            var method = new MethodDefinition(name, MethodAttributes.Assembly | MethodAttributes.HideBySig |
                (isStatic ? MethodAttributes.Static : 0), result);
            foreach (var arg in args) method.Parameters.Add(new ParameterDefinition(arg));
            window.Methods.Add(method); return method;
        }
        var graphics = T("Gfx.Graphics");
        var batch = F(graphics, "SpriteBatch"); var pixel = F(graphics, "Pixel");
        var width = F(graphics, "INTERNAL_RES_WIDTH"); var height = F(graphics, "INTERNAL_RES_HEIGHT");
        var batchType = batch.FieldType.Resolve();
        var simpleDraw = module.ImportReference(batchType.Methods.Single(m => m.Name == "Draw" && m.Parameters.Count == 3 &&
            m.Parameters[1].ParameterType.Name == "Rectangle"));
        var rotateDraw = module.ImportReference(batchType.Methods.Single(m => m.Name == "Draw" && m.Parameters.Count == 9 &&
            m.Parameters[1].ParameterType.Name == "Vector2" && m.Parameters[6].ParameterType.MetadataType == MetadataType.Single));
        var rect = simpleDraw.Parameters[1].ParameterType;
        var color = simpleDraw.Parameters[2].ParameterType;
        var vector = rotateDraw.Parameters[1].ParameterType;
        var rectCtor = module.ImportReference(rect.Resolve().Methods.Single(m => m.IsConstructor && m.Parameters.Count == 4 &&
            m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.Int32)));
        var vectorCtor = module.ImportReference(vector.Resolve().Methods.Single(m => m.IsConstructor && m.Parameters.Count == 2 &&
            m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.Single)));
        var colorCtor = module.ImportReference(color.Resolve().Methods.Single(m => m.IsConstructor && m.Parameters.Count == 4 &&
            m.Parameters.All(p => p.ParameterType.MetadataType == MetadataType.Int32)));
        var multiply = module.ImportReference(color.Resolve().Methods.Single(m => m.Name == "op_Multiply" &&
            m.Parameters[0].ParameterType.FullName == color.FullName && m.Parameters[1].ParameterType.MetadataType == MetadataType.Single));
        var white = module.ImportReference(color.Resolve().Methods.Single(m => m.Name == "get_White"));
        var globalSampler = F(graphics, "GlobalSpriteSamplerState");
        var pointSampler = module.ImportReference(globalSampler.FieldType.Resolve().Fields.Single(f => f.Name == "PointClamp"));
        var endBatch = module.ImportReference(batchType.Methods.Single(m => m.Name == "End" && m.Parameters.Count == 0));
        var beginPoint = graphics.Methods.Single(m => m.Name == "SpriteBatchBegin" && m.Parameters.Count == 1 &&
            m.Parameters[0].ParameterType.FullName == globalSampler.FieldType.FullName);
        var beginGlobal = graphics.Methods.Single(m => m.Name == "SpriteBatchBegin" && m.Parameters.Count == 0);
        var nullableRectCtor = new MethodReference(".ctor", module.TypeSystem.Void, rotateDraw.Parameters[2].ParameterType) { HasThis = true };
        nullableRectCtor.Parameters.Add(new ParameterDefinition(new GenericParameter("T", nullableRectCtor.DeclaringType)));
        // Use the already imported closed Nullable<Rectangle> constructor to retain CLR generic identity.
        nullableRectCtor = (MethodReference)T("Window.WindowHelper").Methods.Where(m => m.Name == "DrawActorIcon" && m.HasBody)
            .SelectMany(m => m.Body.Instructions).First(i => i.OpCode == Newobj && i.Operand is MethodReference m &&
                m.DeclaringType.FullName.StartsWith("System.Nullable`1<Microsoft.Xna.Framework.Rectangle>")).Operand;
        var math = new TypeReference("System", "Math", module, module.TypeSystem.CoreLibrary);
        var sin = new MethodReference("Sin", module.TypeSystem.Double, math);
        sin.Parameters.Add(new ParameterDefinition(module.TypeSystem.Double));

        var source = Add("HSFallingHeroSource", rect, true);
        var il = source.Body.GetILProcessor();
        // Actor_0 is75x144, three25x36 poses across four directions. The middle
        // left-facing idle pose is calm; no walking/running frames cycle in air.
        il.Emit(Ldc_I4, 25); il.Emit(Ldc_I4, 36); il.Emit(Ldc_I4, 25); il.Emit(Ldc_I4, 36);
        il.Emit(Newobj, rectCtor); il.Emit(Ret);
        var rotation = Add("HSFallingHeroRotation", module.TypeSystem.Single, true);
        il = rotation.Body.GetILProcessor(); il.Emit(Ldc_R4, MathF.PI / 2f); il.Emit(Ret);
        var scale = Add("HSFallingHeroScale", module.TypeSystem.Single, true);
        il = scale.Body.GetILProcessor(); il.Emit(Ldsfld, height); il.Emit(Conv_R4); il.Emit(Ldc_R4, .28f / 36f); il.Emit(Mul); il.Emit(Ret);
        var sampler = Add("HSFallingHeroSampler", globalSampler.FieldType, true);
        il = sampler.Body.GetILProcessor(); il.Emit(Ldsfld, pointSampler); il.Emit(Ret);
        var position = Add("HSFallingHeroPosition", vector, true, module.TypeSystem.Int32);
        il = position.Body.GetILProcessor();
        void Axis(FieldDefinition dimension, float center, float drift, double period)
        {
            il.Emit(Ldsfld, dimension); il.Emit(Conv_R4); il.Emit(Ldc_R4, center); il.Emit(Mul);
            il.Emit(Ldarg_0); il.Emit(Conv_R8); il.Emit(Ldc_R8, period); il.Emit(Div); il.Emit(Call, sin); il.Emit(Conv_R4);
            il.Emit(Ldsfld, dimension); il.Emit(Conv_R4); il.Emit(Ldc_R4, drift); il.Emit(Mul); il.Emit(Mul); il.Emit(OpCodes.Add);
        }
        Axis(width, .5f, .018f, 83); Axis(height, .43f, .018f, 61);
        il.Emit(Newobj, vectorCtor); il.Emit(Ret);

        var texture = Add("HSFallingHeroTexture", pixel.FieldType, true);
        il = texture.Body.GetILProcessor();
        var partyService = F(T("SangServices"), "Party"); var party = partyService.FieldType.Resolve();
        var members = F(party, "Members"); var member = ((ArrayType)members.FieldType).ElementType.Resolve();
        var manager = F(T("SangServices"), "SangDataManager"); var jobs = F(manager.FieldType.Resolve(), "Jobs");
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, jobs); il.Emit(Ldc_I4_0); il.Emit(Ldelem_Ref);
        il.Emit(Ldsfld, partyService); il.Emit(Ldfld, members); il.Emit(Ldc_I4_0); il.Emit(Ldelem_Ref);
        il.Emit(Ldfld, F(member, "Gender"));
        il.Emit(Call, T("Field.CField").Methods.Single(m => m.Name == "GetActorTexture" && m.Parameters.Count == 2)); il.Emit(Ret);

        // Parallax is expressed in screen coordinates and tested separately from GPU drawing.
        var plane = Add("HSFallingPlaneY", module.TypeSystem.Int32, true, module.TypeSystem.Int32, module.TypeSystem.Int32, module.TypeSystem.Int32);
        il = plane.Body.GetILProcessor();
        il.Emit(Ldarg_1); il.Emit(Ldsfld, height); il.Emit(Mul); il.Emit(Ldc_I4, 1000); il.Emit(Div);
        il.Emit(Ldarg_0); il.Emit(Ldsfld, height); il.Emit(Mul); il.Emit(Ldarg_2); il.Emit(Div); il.Emit(Sub);
        il.Emit(Ldsfld, height); il.Emit(Rem); il.Emit(Ldsfld, height); il.Emit(OpCodes.Add); il.Emit(Ldsfld, height); il.Emit(Rem); il.Emit(Ret);

        var motionFrame = Add("HSFallingMotionFrame", module.TypeSystem.Int32, false);
        il = motionFrame.Body.GetILProcessor();
        var localMotion = Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0); il.Emit(Ldfld, F(window, "HSCutscenePage"));
        il.Emit(Call, window.Methods.Single(m => m.Name == "HSLandingSceneIndex")); il.Emit(Bne_Un, localMotion);
        il.Emit(Ldarg_0); il.Emit(Ldfld, frame);
        il.Emit(Call, window.Methods.Single(m => m.Name == "HSNativeFallingSceneIndex"));
        il.Emit(Call, window.Methods.Single(m => m.Name == "HSCutsceneDuration")); il.Emit(OpCodes.Add); il.Emit(Ret);
        il.Append(localMotion); il.Emit(Ldfld, frame); il.Emit(Ret);

        var draw = Add("HSDrawFallingStar", module.TypeSystem.Void, false);
        il = draw.Body.GetILProcessor();
        void Ratio(FieldDefinition dimension, int numerator, int denominator)
        { il.Emit(Ldsfld, dimension); il.Emit(Ldc_I4, numerator); il.Emit(Mul); il.Emit(Ldc_I4, denominator); il.Emit(Div); }
        void Color(int r, int g, int b, float alpha)
        {
            il.Emit(Ldc_I4, r); il.Emit(Ldc_I4, g); il.Emit(Ldc_I4, b); il.Emit(Ldc_I4, 255); il.Emit(Newobj, colorCtor);
            il.Emit(Ldarg_0); il.Emit(Ldfld, opacity); il.Emit(Ldc_R4, alpha); il.Emit(Mul); il.Emit(Call, multiply);
        }
        void Box(Action bounds, int r, int g, int b, float alpha)
        { il.Emit(Ldsfld, batch); il.Emit(Ldsfld, pixel); bounds(); il.Emit(Newobj, rectCtor); Color(r, g, b, alpha); il.Emit(Callvirt, simpleDraw); }
        // Quiet deep blue gradient behind three independent moving planes.
        for (int band = 0; band < 12; band++)
        {
            int row = band;
            Box(() => { il.Emit(Ldc_I4_0); Ratio(height, row, 12); il.Emit(Ldsfld, width); Ratio(height, 1, 12); il.Emit(Ldc_I4_1); il.Emit(OpCodes.Add); },
                4 + row, 7 + row, 22 + row * 2, 1f);
        }
        for (int star = 0; star < 76; star++)
        {
            int seed = star; int rate = star % 3 == 0 ? 1800 : 3600;
            Box(() => {
                Ratio(width, (seed * 137 + 43) % 1000, 1000);
                il.Emit(Ldarg_0); il.Emit(Call, motionFrame); il.Emit(Ldc_I4, (seed * 263 + 79) % 1000); il.Emit(Ldc_I4, rate); il.Emit(Call, plane);
                il.Emit(Ldc_I4, seed % 3 == 0 ? 3 : 2); il.Emit(Ldc_I4, seed % 3 == 0 ? 3 : 2);
            }, 200, 220, 244, star % 3 == 0 ? .9f : .5f);
        }
        // Staggered stepped cloud silhouettes, scrolling faster than distant stars.
        for (int cloud = 0; cloud < 9; cloud++)
        for (int puff = 0; puff < 5; puff++)
        {
            int c = cloud, p = puff;
            Box(() => {
                Ratio(width, ((c * 379 + p * 39) % 1250) - 180, 1000);
                il.Emit(Ldarg_0); il.Emit(Call, motionFrame); il.Emit(Ldc_I4, (c * 191 + p * 9) % 1000); il.Emit(Ldc_I4, c % 2 == 0 ? 510 : 790); il.Emit(Call, plane);
                Ratio(width, 190 - p * 13, 1000); Ratio(height, 24 + p % 3 * 12, 1000);
            }, 81 + cloud % 3 * 9, 94 + cloud % 3 * 9, 126 + cloud % 3 * 9, cloud % 2 == 0 ? .14f : .24f);
        }
        // Reuse the stock DrawActorIcon sampler bracket: only the pixel actor
        // uses PointClamp; painted backgrounds and later text keep the global
        // sampler. End the deferred batch before changing its sampling state.
        var swappedSampler = new VariableDefinition(module.TypeSystem.Boolean);
        draw.Body.Variables.Add(swappedSampler); draw.Body.InitLocals = true;
        var drawActor = Instruction.Create(Ldsfld, batch);
        il.Emit(Ldsfld, globalSampler); il.Emit(Call, sampler); il.Emit(Ceq); il.Emit(Ldc_I4_0); il.Emit(Ceq); il.Emit(Stloc, swappedSampler);
        il.Emit(Ldloc, swappedSampler); il.Emit(Brfalse, drawActor);
        il.Emit(Ldsfld, batch); il.Emit(Callvirt, endBatch); il.Emit(Call, sampler); il.Emit(Call, beginPoint);
        il.Append(drawActor); il.Emit(Call, texture);
        il.Emit(Ldarg_0); il.Emit(Call, motionFrame); il.Emit(Call, position);
        il.Emit(Call, source); il.Emit(Newobj, nullableRectCtor);
        il.Emit(Call, white); il.Emit(Ldarg_0); il.Emit(Ldfld, opacity); il.Emit(Call, multiply);
        il.Emit(Call, rotation); il.Emit(Ldc_R4, 12.5f); il.Emit(Ldc_R4, 18f); il.Emit(Newobj, vectorCtor);
        il.Emit(Call, scale); il.Emit(Ldc_I4_0); il.Emit(Ldc_R4, 0f); il.Emit(Callvirt, rotateDraw);
        var finished = Instruction.Create(Ret);
        il.Emit(Ldloc, swappedSampler); il.Emit(Brfalse, finished);
        il.Emit(Ldsfld, batch); il.Emit(Callvirt, endBatch); il.Emit(Call, beginGlobal);
        il.Append(finished);
        return draw;
    }
}
