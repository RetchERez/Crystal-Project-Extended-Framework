using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

// Native atlas acquisition, without inventory charts. Uses the applied mod's
// actual biome remapping. Surface charts are fully visible; dungeon reveal bits,
// terrain and layer selection remain native and are never prefilled.
internal static class AutomaticMapsPatch
{
    public static void Apply(ModuleDefinition module, MethodDefinition isEnabled)
    {
        TypeDefinition T(string name) => module.GetType("Sang." + name);
        FieldDefinition F(TypeDefinition type, string name) => type.Fields.Single(f=>f.Name==name);
        MethodDefinition M(TypeDefinition type, string name, int count=0) => type.Methods.Single(m=>m.Name==name && m.Parameters.Count==count);
        var map=T("Map.CMap");var party=T("PartyData.Party");var services=T("SangServices");
        var current=F(services,"Party");var mods=F(party,"Mods");var atlas=F(party,"Atlas");
        var atlasBiomes=F(atlas.FieldType.Resolve(),"Biomes");var cb=T("Voxel.CBiome");
        MethodDefinition Add(string name,TypeReference result,params TypeReference[] args) {
            var method=new MethodDefinition(name,MethodAttributes.Assembly|MethodAttributes.Static,result);
            foreach(var arg in args)method.Parameters.Add(new ParameterDefinition(arg));
            map.Methods.Add(method);method.Body.InitLocals=true;return method;
        }
        var enabled=Add("HSAutomaticMapsEnabled",module.TypeSystem.Boolean);
        var il=enabled.Body.GetILProcessor();var no=Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld,current);il.Emit(Brfalse,no);il.Emit(Ldsfld,current);il.Emit(Call,isEnabled);il.Emit(Ret);il.Append(no);il.Emit(Ret);

        // GetMapRevealData returning null is the stock viewer's full-chart path.
        // Use it only for this campaign's actual hollowstar surface layer.
        // No global debug setting or persistent reveal array is changed.
        var mapData=T("Map.VoxelMapData");var cache=T("Voxel.ZCache");
        var fullOutdoor=Add("HSFullOutdoorMap",module.TypeSystem.Boolean,module.TypeSystem.Int32,mapData);
        var biomeID=new VariableDefinition(module.TypeSystem.Int32);fullOutdoor.Body.Variables.Add(biomeID);
        il=fullOutdoor.Body.GetILProcessor();var fog=Instruction.Create(Ldc_I4_0);
        il.Emit(Call,enabled);il.Emit(Brfalse,fog);il.Emit(Ldarg_1);il.Emit(Brfalse,fog);
        il.Emit(Ldarg_0);il.Emit(Ldc_I4_0);il.Emit(Blt,fog);
        il.Emit(Ldsfld,F(cache,"Inst"));il.Emit(Brfalse,fog);
        il.Emit(Ldarg_0);il.Emit(Ldsfld,F(cache,"Inst"));il.Emit(Ldlen);il.Emit(Conv_I4);il.Emit(Bge,fog);
        il.Emit(Ldsfld,F(cache,"Inst"));il.Emit(Ldarg_0);il.Emit(Ldelem_Ref);il.Emit(Brfalse,fog);
        il.Emit(Ldsfld,F(cache,"Inst"));il.Emit(Ldarg_0);il.Emit(Ldelem_Ref);il.Emit(Callvirt,M(cache,"GetWorldName"));
        il.Emit(Ldstr,"hollowstar");
        var equal=new MethodReference("op_Equality",module.TypeSystem.Boolean,module.TypeSystem.String);
        equal.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));equal.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
        il.Emit(Call,equal);il.Emit(Brfalse,fog);
        il.Emit(Ldarg_1);il.Emit(Ldfld,F(mapData,"ID"));il.Emit(Stloc,biomeID);
        il.Emit(Ldloc,biomeID);il.Emit(Ldc_I4_0);il.Emit(Blt,fog);
        il.Emit(Ldloc,biomeID);il.Emit(Ldsfld,F(cb,"BIOMES"));il.Emit(Ldlen);il.Emit(Conv_I4);il.Emit(Bge,fog);
        il.Emit(Ldsfld,F(cb,"BIOMES"));il.Emit(Ldloc,biomeID);il.Emit(Ldelem_Ref);il.Emit(Brfalse,fog);
        il.Emit(Ldsfld,F(cb,"BIOMES"));il.Emit(Ldloc,biomeID);il.Emit(Ldelem_Ref);il.Emit(Ldfld,F(T("Voxel.BiomeType"),"MapLayer"));
        // Layer0 is the world overview; layer1 is the surface/town map.
        il.Emit(Ldc_I4_1);il.Emit(Cgt);il.Emit(Ldc_I4_0);il.Emit(Ceq);il.Emit(Ret);il.Append(fog);il.Emit(Ret);
        var getReveal=M(T("PartyData.MapRevealDataCollection"),"GetMapRevealData",2);
        DirectHeroStartupPatch.Prefix(getReveal,getReveal.Body.Instructions[0],
            Instruction.Create(Ldarg_1),Instruction.Create(Ldarg_2),Instruction.Create(Call,fullOutdoor),
            Instruction.Create(Brfalse,getReveal.Body.Instructions[0]),Instruction.Create(Ldnull),Instruction.Create(Ret));

        var mapList=T("PartyData.ModIDMapList");
        var resolve=Add("HSAutomaticBiomeID",module.TypeSystem.Int32,mapList,module.TypeSystem.Int32);
        var cursor=new VariableDefinition(module.TypeSystem.Int32);resolve.Body.Variables.Add(cursor);
        il=resolve.Body.GetILProcessor();var resolutionCheck=Instruction.Create(Ldloc,cursor);var resolutionNext=Instruction.Create(Ldloc,cursor);
        var resolutionLoop=Instruction.Create(Ldarg_0);
        il.Emit(Ldc_I4_0);il.Emit(Stloc,cursor);il.Emit(Br,resolutionCheck);il.Append(resolutionLoop);
        il.Emit(Ldloc,cursor);il.Emit(Callvirt,M(mapList,"get_Item",1));il.Emit(Ldfld,F(T("PartyData.ModIDMapListItem"),"OriginalID"));
        il.Emit(Ldarg_1);il.Emit(Bne_Un,resolutionNext);
        il.Emit(Ldarg_0);il.Emit(Ldloc,cursor);il.Emit(Callvirt,M(mapList,"get_Item",1));il.Emit(Ldfld,F(T("PartyData.ModIDMapListItem"),"NewID"));il.Emit(Ret);
        il.Append(resolutionNext);il.Emit(Ldc_I4_1);il.Emit(OpCodes.Add);il.Emit(Stloc,cursor);
        il.Append(resolutionCheck);il.Emit(Ldarg_0);il.Emit(Callvirt,M(mapList,"get_Count"));il.Emit(Blt,resolutionLoop);il.Emit(Ldarg_1);il.Emit(Ret);

        var prepare=Add("HSPrepareAutomaticMaps",module.TypeSystem.Void);
        var mapping=new VariableDefinition(T("PartyData.ModIDMap"));var index=new VariableDefinition(module.TypeSystem.Int32);
        prepare.Body.Variables.Add(mapping);prepare.Body.Variables.Add(index);
        il=prepare.Body.GetILProcessor();var done=Instruction.Create(Ret);
        il.Emit(Call,enabled);il.Emit(Brfalse,done);
        il.Emit(Ldsfld,current);il.Emit(Ldfld,atlas);il.Emit(Brfalse,done);
        il.Emit(Ldsfld,current);il.Emit(Ldfld,mods);il.Emit(Callvirt,M(mods.FieldType.Resolve(),"GetIDMapsList"));il.Emit(Brfalse,done);
        il.Emit(Ldsfld,current);il.Emit(Ldfld,mods);il.Emit(Callvirt,M(mods.FieldType.Resolve(),"GetIDMapsList"));
        il.Emit(Ldstr,"c9ae41e4-b58e-4979-a186-5e6bf667e4ac");il.Emit(Call,M(T("PartyData.HMods"),"GetIDMap",2));il.Emit(Stloc,mapping);
        il.Emit(Ldloc,mapping);il.Emit(Brfalse,done);
        // These stable authored slots include the true world atlas, eight regions,
        // settlements, two dungeon layers and the opening cave.185 was the retired travel plane.
        foreach(var original in new[]{1}.Concat(Enumerable.Range(150,35)).Append(186)) {
            var next=Instruction.Create(Nop);
            il.Emit(Ldloc,mapping);il.Emit(Ldfld,F(mapping.VariableType.Resolve(),"Biomes"));il.Emit(Ldc_I4,original);il.Emit(Call,resolve);il.Emit(Stloc,index);
            il.Emit(Ldloc,index);il.Emit(Ldc_I4_0);il.Emit(Blt,next);
            il.Emit(Ldloc,index);il.Emit(Ldsfld,F(cb,"BIOMES"));il.Emit(Ldlen);il.Emit(Conv_I4);il.Emit(Bge,next);
            il.Emit(Ldsfld,F(cb,"BIOMES"));il.Emit(Ldloc,index);il.Emit(Ldelem_Ref);il.Emit(Brfalse,next);
            il.Emit(Ldsfld,F(cb,"HAS_MAP"));il.Emit(Ldloc,index);il.Emit(Ldc_I4_1);il.Emit(Stelem_I1);
            il.Emit(Ldsfld,current);il.Emit(Ldfld,atlas);il.Emit(Ldfld,atlasBiomes);il.Emit(Ldloc,index);
            il.Emit(Callvirt,M(atlasBiomes.FieldType.Resolve(),"Acquire",1));il.Append(next);
        }
        il.Append(done);
        foreach(var target in new[]{M(map,"IsMapUnlocked",1),M(T("Window.Field.Atlas.WindowAtlasMapViewer"),"RefreshAvailableMapLayers"),M(T("PartyData.Party"),"SetupNewGame")})
            DirectHeroStartupPatch.Prefix(target,target.Body.Instructions[0],Instruction.Create(Call,prepare));

        var minimap=Add("HSAutomaticMinimapEnabled",module.TypeSystem.Boolean,module.TypeSystem.Boolean);
        il=minimap.Body.GetILProcessor();var stockSetting=Instruction.Create(Ldarg_0);
        il.Emit(Call,enabled);il.Emit(Brfalse,stockSetting);il.Emit(Ldc_I4_1);il.Emit(Ret);il.Append(stockSetting);il.Emit(Ret);
        var render=M(T("Field.VoxelField"),"RenderMap",1);
        var setting=render.Body.Instructions.Single(i=>i.Operand is FieldReference f && f.Name=="EnableMinimap");
        render.Body.GetILProcessor().InsertAfter(setting,Instruction.Create(Call,minimap));

        var sceneManager=T("Scene.SceneManager");var sceneList=F(sceneManager,"_sceneList");
        var battleVisible=new MethodDefinition("HSHasVisibleMapBlockingBattle",MethodAttributes.Assembly,module.TypeSystem.Boolean);
        sceneManager.Methods.Add(battleVisible);battleVisible.Body.InitLocals=true;
        var sceneIndex=new VariableDefinition(module.TypeSystem.Int32);battleVisible.Body.Variables.Add(sceneIndex);
        il=battleVisible.Body.GetILProcessor();var noBattle=Instruction.Create(Ldc_I4_0);var foundBattle=Instruction.Create(Ldc_I4_1);
        var battleCheck=Instruction.Create(Ldloc,sceneIndex);var nextScene=Instruction.Create(Ldloc,sceneIndex);var sceneLoop=Instruction.Create(Ldarg_0);
        il.Emit(Ldarg_0);il.Emit(Ldfld,sceneList);il.Emit(Brfalse,noBattle);
        il.Emit(Ldc_I4_0);il.Emit(Stloc,sceneIndex);il.Emit(Br,battleCheck);il.Append(sceneLoop);
        var sceneItem=new MethodReference("get_Item",sceneList.FieldType.Resolve().GenericParameters[0],sceneList.FieldType){HasThis=true};
        sceneItem.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
        var sceneCount=new MethodReference("get_Count",module.TypeSystem.Int32,sceneList.FieldType){HasThis=true};
        il.Emit(Ldfld,sceneList);il.Emit(Ldloc,sceneIndex);il.Emit(Callvirt,sceneItem);il.Emit(Isinst,T("Scene.SceneBattle"));il.Emit(Brfalse,nextScene);
        il.Emit(Ldarg_0);il.Emit(Ldfld,sceneList);il.Emit(Ldloc,sceneIndex);il.Emit(Callvirt,sceneItem);il.Emit(Ldfld,F(T("Scene.SceneBase"),"State"));il.Emit(Brtrue,foundBattle);
        il.Append(nextScene);il.Emit(Ldc_I4_1);il.Emit(OpCodes.Add);il.Emit(Stloc,sceneIndex);
        il.Append(battleCheck);il.Emit(Ldarg_0);il.Emit(Ldfld,sceneList);il.Emit(Callvirt,sceneCount);il.Emit(Blt,sceneLoop);
        il.Append(noBattle);il.Emit(Ret);il.Append(foundBattle);il.Emit(Ret);
        var canRender=Add("HSCanRenderAutomaticMap",module.TypeSystem.Boolean);
        il=canRender.Body.GetILProcessor();var yes=Instruction.Create(Ldc_I4_1);var noRender=Instruction.Create(Ldc_I4_0);
        il.Emit(Call,enabled);il.Emit(Brfalse,yes);
        var variables=F(party,"EntityVariables");
        var checkFlags=Instruction.Create(Ldsfld,current);
        il.Emit(Ldsfld,F(services,"SceneManager"));il.Emit(Brfalse,checkFlags);
        il.Emit(Ldsfld,F(services,"SceneManager"));il.Emit(Callvirt,battleVisible);il.Emit(Brtrue,noRender);
        il.Append(checkFlags);il.Emit(Ldfld,variables);il.Emit(Brfalse,yes);
        il.Emit(Ldsfld,current);il.Emit(Ldfld,variables);il.Emit(Ldstr,"HS_CutscenePlaying");
        il.Emit(Callvirt,M(variables.FieldType.Resolve(),"GetGlobalFlag",1));il.Emit(Ldc_I4_0);il.Emit(Ceq);il.Emit(Ret);il.Append(yes);il.Emit(Ret);il.Append(noRender);il.Emit(Ret);
        var native=render.Body.Instructions[0];
        DirectHeroStartupPatch.Prefix(render,native,Instruction.Create(Call,canRender),Instruction.Create(Brtrue,native),Instruction.Create(Ret));
    }
}
