using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

internal static class AngelInheritedCatalog
{
    private const int JobCount = 24;
    private const int AngelId = 24;
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    internal static CampaignMonteCarlo.InheritedSkill[][] Read(Assembly game, object manager, object header, bool tunedQuakesand)
    {
        Type Native(string name) => game.GetType("Sang." + name, true);
        FieldInfo Field(Type owner, string name) => owner.GetField(name, Members)
            ?? throw new MissingFieldException(owner.FullName, name);
        object Get(object obj, string name) => Field(obj.GetType(), name).GetValue(obj);
        void Set(object obj, string name, object value) => Field(obj.GetType(), name).SetValue(obj, value);
        int Number(object obj, string name) => Convert.ToInt32(Get(obj, name));
        bool Flag(object obj, string name) => (bool)Get(obj, name);
        object New(Type type, params object[] args) =>
            Activator.CreateInstance(type, Members & ~BindingFlags.Static, null, args, null);
        MethodInfo Method(Type type, string name, int arity) => type.GetMethods(Members)
            .Single(m => m.Name == name && m.GetParameters().Length == arity);
        void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Native inherited catalog: " + message);
        }

        var member = Native("Battle.BattlerMember");
        var partyType = Native("PartyData.Party");
        var services = Native("SangServices");
        var audio = Native("Audio.AudioManager");
        var abilities = (Array)Get(manager, "Abilities");
        var jobs = (Array)Get(manager, "Jobs");
        var result = Enumerable.Range(0, JobCount).Select(_ => new List<CampaignMonteCarlo.InheritedSkill>()).ToArray();
        var createPlayer = Method(partyType, "HSCreatePlayer", 2);
        var switchJob = Method(partyType, "HSSwitchPlayerJob", 1);
        var getBorrowable = Method(member, "HSGetBorrowableAbility", 2);
        var equip = Method(member, "HSEquipInheritedAbility", 2);
        var getEquipped = Method(member, "HSGetInheritedAbility", 0);
        var resolveId = Method(member, "HSResolveTreeAbilityId", 1);
        var nodeCost = Method(member, "HSGetJobNodeCost", 3);
        var rank = Method(member, "HSGetJobRank", 1);
        var earned = Method(member, "HSGetJobEarnedJP", 1);
        var rewardType = Native("Window.Battle.End.MemberRewardInfo");
        var finishReward = Method(rewardType, "FinishJP", 0);
        var heals = Method(Native("SangData.HAbility"), "Heals", 1);
        var preserved = new Dictionary<FieldInfo, object>();
        void Remember(FieldInfo field)
        {
            if (!preserved.ContainsKey(field))
                preserved.Add(field, field.GetValue(null));
        }
        void Install(FieldInfo field, object value)
        {
            Remember(field);
            field.SetValue(null, value);
        }
        void EnsureInitialized(Type type, string sentinel)
        {
            if (Field(type, sentinel).GetValue(null) != null)
                return;
            foreach (var field in type.GetFields(Members).Where(f => f.IsStatic && !f.IsLiteral && !f.IsInitOnly))
                Remember(field);
            Method(type, "Initialize", 0).Invoke(null, null);
        }

        // The damage model applies these direct effects with the recipient's native build.
        // Weapon-independent records remain legal through field gear changes during a route.
        bool IsModeled(object ability)
        {
            if (ability == null || Number(ability, "ID") <= 0
                || Flag(ability, "BattleDisabled") || Flag(ability, "IsBasic")
                || ((string)Get(ability, "Comments") ?? "").StartsWith("THS_UNITE|", StringComparison.Ordinal)
                || Flag(ability, "EnabledUnarmed") || ((Array)Get(ability, "EnabledWeaponTypes")).Length != 0
                || Number(ability, "Attribute") != 0 || Number(ability, "Scope") > 1
                || Number(ability, "HPCost") != 0 || Number(ability, "APCost") != 0 || Number(ability, "CDCost") != 0)
                return false;

            // NeverMiss does not alter eligibility or introduce a resource or target prerequisite.
            if (((Array)Get(ability, "AbilityMods")).Cast<object>().Any(mod => Number(mod, "Tag") != 20))
                return false;
            if (!new[] { "BasePower", "BasePAtkRate", "ScalingPower", "ScalingPAtkRate" }
                    .Any(field => Number(ability, field) != 0))
                return false;
            bool healing = (bool)heals.Invoke(null, new[] { ability });
            int target = Number(ability, "Target");
            return healing ? target == 1 || target == 3 : target == 0;
        }

        var failedSources = new List<string>();
        try
        {
            Install(Field(services, "SangDataManager"), manager);
            Install(Field(services, "Randomizer"), New(Native("PartyData.Randomizer")));
            Install(Field(services, "FieldState"), FormatterServices.GetUninitializedObject(Native("Field.FieldState")));
            Install(Field(services, "BattleState"), New(Native("Battle.BattleState")));
            Install(Field(audio, "_effectManager"), New(Native("Audio.Disabled.DisabledEffectManager")));
            var textures = Field(Native("Gfx.Cache"), "_textures");
            var headlessTextures = (IDictionary)New(textures.FieldType);
            headlessTextures.Add("System/NullTexture", null);
            Install(textures, headlessTextures);
            var dummyMembers = Field(Native("Window.WindowHelper"), "_dummyMembers");
            Install(dummyMembers, New(dummyMembers.FieldType));
            EnsureInitialized(Native("PartyData.CParty"), "EXP_REQ");
            EnsureInitialized(Native("Battle.HMotion"), "MOTION_ANIM_FRAMES");

            for (int source = 0; source < JobCount; source++)
            {
                object donor = jobs.GetValue(source);
                Assert(donor != null && Number(donor, "ID") == source, "missing canonical source job " + source);
                // Establish the actual campaign identity through ghost-to-player creation, then train
                // as a switched-to donor. No fixture forcibly learns a node or alters weapon eligibility.
                var party = New(partyType);
                Install(Field(services, "Party"), party);
                var mods = Get(party, "Mods");
                Method(mods.GetType(), "AddMod", 1).Invoke(mods, new[] { header });
                var mapping = Get(party, "RandomizerMapping");
                Method(mapping.GetType(), "Clear", 0).Invoke(mapping, null);
                Set(party, "HSOriginHeroId", -1);
                Set(party, "HSLeaderHeroId", -1);
                var bank = Array.CreateInstance(member, JobCount + 1);
                Set(party, "HSRosterMembers", bank);
                Set(party, "HSRecruited", new bool[JobCount + 1]);
                Set(party, "HSActiveHeroIds", new[] { -1, -1, -1, -1 });
                int target = (source + 1) % JobCount;
                Assert((bool)createPlayer.Invoke(party, new object[] { target, "Angel" }),
                    "actual custom protagonist creation failed for initial job " + target);
                var hero = bank.GetValue(AngelId);
                Assert(hero != null && ReferenceEquals(hero, ((Array)Get(party, "Members")).GetValue(0)),
                    "Angel is not the exact active roster member");
                Assert((bool)switchJob.Invoke(party, new object[] { source }), "guarded donor switch failed for job " + source);
                var grid = ((Array)Get(donor, "LearnTree")).Cast<Array>().ToArray();
                var teaching = new Dictionary<int, object>();
                var thresholds = new List<int>();
                int total = 0;
                for (int y = 0; y < grid.Max(column => column.Length); y++)
                foreach (var column in grid.Where(column => y < column.Length))
                {
                    var node = column.GetValue(y);
                    var arguments = new[] { node, (object)0, false };
                    int cost = (int)nodeCost.Invoke(null, arguments);
                    if (cost > 0)
                    {
                        total += cost;
                        thresholds.Add(total);
                    }
                    if (Number(node, "NodeType") != 2) continue;
                    int id = (int)resolveId.Invoke(null, new object[] { Number(node, "DataID") });
                    if (id <= 0 || id >= abilities.Length) continue;
                    var ability = abilities.GetValue(id);
                    if (IsModeled(ability) && !teaching.ContainsKey(id)) teaching.Add(id, ability);
                }
                if (teaching.Count == 0) continue;

                var learned = (Array)Get(hero, "LearnedAbilities");
                var learnedAt = new Dictionary<int, int>();
                void CaptureLearned(int threshold)
                {
                    foreach (int id in teaching.Keys)
                        if (Convert.ToInt32(learned.GetValue(id)) == 2 && !learnedAt.ContainsKey(id))
                            learnedAt.Add(id, threshold);
                }

                Assert((int)earned.Invoke(hero, new[] { donor }) == 0, "a fresh donor inherited earned JP");
                CaptureLearned(0);
                var reward = New(rewardType);
                Set(reward, "Member", hero);
                int previous = 0;
                for (int i = 0; i < thresholds.Count; i++)
                {
                    int threshold = thresholds[i];
                    Set(reward, "JPReward", threshold - previous);
                    finishReward.Invoke(reward, null);
                    Assert((int)earned.Invoke(hero, new[] { donor }) == threshold
                        && (int)rank.Invoke(hero, new[] { donor }) == i + 2,
                        "native victory JP/rank progression disagrees for donor " + source);
                    CaptureLearned(threshold);
                    previous = threshold;
                }
                if (learnedAt.Count == 0)
                    failedSources.Add($"{source}:{Get(donor, "Name")} earned {previous} JP, "
                        + $"rank {(int)rank.Invoke(hero, new[] { donor })}, "
                        + $"learned job state {Convert.ToInt32(((Array)Get(hero, "LearnedJobs")).GetValue(source))}");

                for (int active = 0; active < JobCount; active++)
                {
                    if (active == source) continue;
                    Assert((bool)switchJob.Invoke(party, new object[] { active }), "guarded return-to-target switch failed for job " + active);
                    foreach (var entry in learnedAt)
                    {
                        int id = entry.Key;
                        var arguments = new[] { donor, (object)id };
                        var ability = getBorrowable.Invoke(hero, arguments);
                        if (ability == null) continue;
                        Assert(ReferenceEquals(ability, teaching[id]), "borrowable lookup returned a different record for native ability " + id);
                        Assert((int)equip.Invoke(hero, arguments) == 1, "native field equip rejected eligible ability " + id);
                        var effective = getEquipped.Invoke(hero, null);
                        if (tunedQuakesand && source == 11 && id == 132)
                        {
                            Assert(effective != null && !ReferenceEquals(effective, ability)
                                && Number(effective, "ID") == id && Number(effective, "BasePower") == 205
                                && Number(effective, "ScalingPower") == 148 && Number(ability, "BasePower") == 250
                                && Number(ability, "ScalingPower") == 180 && Number(effective, "MPCost") == Number(ability, "MPCost")
                                && Number(effective, "CTCost") == Number(ability, "CTCost"), "inherited Quakesand balance diverged");
                        }
                        else
                            Assert(ReferenceEquals(effective, ability), "native equip changed the stock ability " + id);
                        Assert((int)equip.Invoke(hero, arguments) == 2 && getEquipped.Invoke(hero, null) == null,
                            "native field equip toggle failed to clear native ability " + id);
                        result[active].Add(new CampaignMonteCarlo.InheritedSkill
                        {
                            AbilityId = id,
                            EffectiveAbility = effective,
                            SourceJob = source,
                            RequiredJP = entry.Value,
                            Mana = Number(ability, "MPCost"),
                            Cast = Number(ability, "CTCost"),
                            Healing = (bool)heals.Invoke(null, new[] { ability }),
                            Physical = Flag(ability, "IsPAbil"),
                            All = Number(ability, "Scope") == 1,
                            Name = (string)Get(ability, "Name"),
                        });
                    }
                }
            }
        }
        finally
        {
            foreach (var entry in preserved.Reverse())
                entry.Key.SetValue(null, entry.Value);
        }

        if (failedSources.Count > 0)
            Console.WriteLine("Native training produced no modeled inherited move for " + string.Join(", ", failedSources));
        var published = result.Select(catalog => catalog.OrderBy(skill => skill.RequiredJP)
            .ThenBy(skill => skill.SourceJob).ThenBy(skill => skill.AbilityId).ToArray()).ToArray();
        int missing = published.Count(catalog => catalog.Length == 0 || !catalog.Any(skill => skill.Healing) || !catalog.Any(skill => !skill.Healing));
        Assert(missing == 0, $"{missing} recipient jobs lack a verified healing or damage option after native training");
        var unique = published.SelectMany(catalog => catalog).GroupBy(skill => (skill.SourceJob, skill.AbilityId))
            .Select(group => group.First()).ToArray();
        Console.WriteLine($"PASS native Angel inherited catalog {published.Sum(rows => rows.Length)} class/ability pairs across {JobCount} classes, "
            + $"{unique.Length} source moves from {unique.Select(skill => skill.SourceJob).Distinct().Count()} jobs, "
            + $"{unique.Count(skill => skill.Healing)} heals, {unique.Count(skill => skill.Physical)} physical, "
            + $"{unique.Count(skill => skill.Healing && skill.All)} party heals");
        return published;
    }
}
