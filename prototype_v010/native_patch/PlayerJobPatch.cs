using Mono.Cecil;
using Mono.Cecil.Cil;
using static Mono.Cecil.Cil.OpCodes;

internal static class PlayerJobPatch
{
    private const int PlayerId = 24;

    public static MethodDefinition Apply(ModuleDefinition module, MethodDefinition isEnabled)
    {
        TypeDefinition Type(string name) => module.GetType("Sang." + name)
            ?? throw new InvalidOperationException($"Missing native type {name}");
        static FieldDefinition Field(TypeDefinition type, string name) => type.Fields.Single(f => f.Name == name);
        static MethodDefinition Method(TypeDefinition type, string name) => type.Methods.Single(m => m.Name == name);
        static VariableDefinition Local(MethodDefinition method, TypeReference type)
        {
            var local = new VariableDefinition(type);
            method.Body.Variables.Add(local);
            return local;
        }
        static void Insert(MethodDefinition method, Instruction anchor, params Instruction[] instructions)
        {
            var body = method.Body;
            foreach (var prior in body.Instructions)
                if (ReferenceEquals(prior.Operand, anchor))
                    prior.Operand = instructions[0];

            var il = body.GetILProcessor();
            foreach (var instruction in instructions)
                il.InsertBefore(anchor, instruction);
        }
        var party = isEnabled.DeclaringType;
        var member = Type("Battle.BattlerMember");
        var services = Type("SangServices");
        var liveParty = Field(services, "Party");
        var manager = Field(services, "SangDataManager");
        var jobs = Field(manager.FieldType.Resolve(), "Jobs");
        var bank = Field(party, "HSRosterMembers");
        var recruited = Field(party, "HSRecruited");
        var origin = Field(party, "HSOriginHeroId");
        var memberJob = Field(member, "Job");
        var job = memberJob.FieldType.Resolve();
        var jobId = Field(job, "ID");
        var setJob = Method(member, "SetJob");
        var setSubJob = Method(member, "SetSubJob");
        var boolean = module.TypeSystem.Boolean;
        var integer = module.TypeSystem.Int32;

        var switchJob = new MethodDefinition("HSSwitchPlayerJob",
            MethodAttributes.Assembly | MethodAttributes.HideBySig, boolean);
        switchJob.Parameters.Add(new ParameterDefinition("jobId", ParameterAttributes.None, integer));
        party.Methods.Add(switchJob);
        switchJob.Body.InitLocals = true;
        var roster = Local(switchJob, bank.FieldType);
        var recruitFlags = Local(switchJob, recruited.FieldType);
        var player = Local(switchJob, member);
        var index = Local(switchJob, integer);
        var jobTable = Local(switchJob, jobs.FieldType);
        var newJob = Local(switchJob, job);
        var il = switchJob.Body.GetILProcessor();
        var no = Instruction.Create(Ldc_I4_0);
        var yes = Instruction.Create(Ldc_I4_1);
        var loop = Instruction.Create(Ldloc, roster);
        var loopCheck = Instruction.Create(Ldloc, index);

        il.Emit(Ldarg_0); il.Emit(Ldsfld, liveParty); il.Emit(Bne_Un, no);
        il.Emit(Ldarg_0); il.Emit(Call, isEnabled); il.Emit(Brfalse, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, origin); il.Emit(Ldc_I4, PlayerId); il.Emit(Bne_Un, no);
        il.Emit(Ldarg_1); il.Emit(Ldc_I4, PlayerId); il.Emit(Bge_Un, no);

        il.Emit(Ldarg_0); il.Emit(Ldfld, bank); il.Emit(Stloc, roster);
        il.Emit(Ldloc, roster); il.Emit(Brfalse, no);
        il.Emit(Ldloc, roster); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4, PlayerId + 1); il.Emit(Bne_Un, no);
        il.Emit(Ldarg_0); il.Emit(Ldfld, recruited); il.Emit(Stloc, recruitFlags);
        il.Emit(Ldloc, recruitFlags); il.Emit(Brfalse, no);
        il.Emit(Ldloc, recruitFlags); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Ldc_I4, PlayerId + 1); il.Emit(Bne_Un, no);
        il.Emit(Ldloc, recruitFlags); il.Emit(Ldc_I4, PlayerId); il.Emit(Ldelem_U1); il.Emit(Brfalse, no);
        il.Emit(Ldloc, roster); il.Emit(Ldc_I4, PlayerId); il.Emit(Ldelem_Ref); il.Emit(Stloc, player);
        il.Emit(Ldloc, player); il.Emit(Brfalse, no);
        il.Emit(Ldloc, player); il.Emit(Ldfld, memberJob); il.Emit(Brfalse, no);

        // An invalid imported roster must never let a named record occupy the player identity as well.
        il.Emit(Br, loopCheck);
        il.Append(loop); il.Emit(Ldloc, index); il.Emit(Ldelem_Ref); il.Emit(Ldloc, player); il.Emit(Beq, no);
        il.Emit(Ldloc, index); il.Emit(Ldc_I4_1); il.Emit(Add); il.Emit(Stloc, index);
        il.Append(loopCheck); il.Emit(Ldc_I4, PlayerId); il.Emit(Blt, loop);

        il.Emit(Ldsfld, manager); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, manager); il.Emit(Ldfld, jobs); il.Emit(Stloc, jobTable);
        il.Emit(Ldloc, jobTable); il.Emit(Brfalse, no);
        il.Emit(Ldarg_1); il.Emit(Ldloc, jobTable); il.Emit(Ldlen); il.Emit(Conv_I4); il.Emit(Bge_Un, no);
        il.Emit(Ldloc, jobTable); il.Emit(Ldarg_1); il.Emit(Ldelem_Ref); il.Emit(Stloc, newJob);
        il.Emit(Ldloc, newJob); il.Emit(Brfalse, no);
        il.Emit(Ldloc, newJob); il.Emit(Ldfld, jobId); il.Emit(Ldarg_1); il.Emit(Bne_Un, no);
        il.Emit(Ldloc, player); il.Emit(Ldfld, memberJob); il.Emit(Ldloc, newJob); il.Emit(Beq, yes);

        // Stock SetJob revalidates gear, equipped passives and auto-ability. It clamps current
        // resources to the new maxima and preserves the member's history and per-job progress.
        il.Emit(Ldloc, player); il.Emit(Ldloc, newJob); il.Emit(Callvirt, setJob);
        il.Append(yes); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        var campaignActive = new MethodDefinition("HSIsLiveCampaign",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, boolean);
        party.Methods.Add(campaignActive);
        il = campaignActive.Body.GetILProcessor();
        no = Instruction.Create(Ldc_I4_0);
        il.Emit(Ldsfld, liveParty); il.Emit(Brfalse, no);
        il.Emit(Ldsfld, liveParty); il.Emit(Callvirt, isEnabled); il.Emit(Ret);
        il.Append(no); il.Emit(Ret);

        // Preserve the stock field menu shape and disable its job/subjob rows. The campaign
        // custom-hero command uses the guarded bank method independently of these native rows.
        var memberMenu = Type("Window.Field.Member.WindowMemberMenu");
        var refreshJobContent = Method(memberMenu, "RefreshJobContent");
        var stockRows = refreshJobContent.Body.Instructions.Single(i => i.Offset == 0x00a8);
        Insert(refreshJobContent, stockRows,
            Instruction.Create(Call, campaignActive), Instruction.Create(Brfalse, stockRows),
            Instruction.Create(Ldc_I4_0), Instruction.Create(Stloc_0),
            Instruction.Create(Ldc_I4_0), Instruction.Create(Stloc_1));

        // Revalidate at the stock confirmation and subjob application paths as an open menu may
        // have captured a selection made before the campaign state was established.
        MethodDefinition ProtectStockSetter(string methodName, MethodDefinition setter)
        {
            var guarded = new MethodDefinition(methodName,
                MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
            guarded.Parameters.Add(new ParameterDefinition(member));
            guarded.Parameters.Add(new ParameterDefinition(job));
            party.Methods.Add(guarded);
            var body = guarded.Body.GetILProcessor();
            var done = Instruction.Create(Ret);
            body.Emit(Call, campaignActive); body.Emit(Brtrue, done);
            body.Emit(Ldarg_0); body.Emit(Ldarg_1); body.Emit(Callvirt, setter);
            body.Append(done);
            return guarded;
        }
        static void ReplaceSetterCalls(MethodDefinition owner, MethodDefinition setter, MethodDefinition replacement)
        {
            var calls = owner.Body.Instructions.Where(i => i.Operand is MethodReference reference
                && reference.FullName == setter.FullName).ToArray();
            if (calls.Length == 0)
                throw new InvalidOperationException($"Expected native call to {setter.FullName} in {owner.FullName}");

            foreach (var call in calls)
            {
                call.OpCode = Call;
                call.Operand = replacement;
            }
        }

        var stockJob = ProtectStockSetter("HSApplyStockJob", setJob);
        var stockSubJob = ProtectStockSetter("HSApplyStockSubJob", setSubJob);
        ReplaceSetterCalls(Method(Type("Window.Field.Shared.WindowLoadoutChangeConfirm"), "ApplyChange"), setJob, stockJob);
        ReplaceSetterCalls(Method(Type("Window.Field.Loadout.WindowSubJobSelect"), "UpdateInput"), setSubJob, stockSubJob);
        ReplaceSetterCalls(Method(memberMenu, "UpdateInput"), setSubJob, stockSubJob);

        // Stock templates can still apply gear and passives, but they cannot import a job/subjob.
        var applyTemplate = Method(Type("PartyData.MemberTemplate"), "Apply");
        var first = applyTemplate.Body.Instructions[0];
        Insert(applyTemplate, first,
            Instruction.Create(Call, campaignActive), Instruction.Create(Brfalse, first),
            Instruction.Create(Ldc_I4_0), Instruction.Create(Starg, applyTemplate.Parameters[1]));

        return switchJob;
    }
}
