using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class CampaignMonteCarlo
{
    internal sealed class InheritedSkill
    {
        public int AbilityId, SourceJob, RequiredJP, Mana, Cast;
        public bool Healing, Physical, All;
        public string Name;
        public object EffectiveAbility;
    }

    internal sealed class InheritedAction
    {
        public InheritedSkill Skill;
        public int Power;
    }

    private sealed class AngelPlan
    {
        public InheritedSkill Skill;
        public bool UseSkill;
    }

    private sealed class InheritedBattle
    {
        public int Slot, Casts, Damage, Healing;
        public InheritedAction Action;
    }

    private static bool TryInherited(InheritedBattle battle, int actor, int wounded, int status,
        Build member, Build[] party, int[] hp, int[] mp, double[] time, ref int bossHp, Random rng, bool adverse)
    {
        var move = battle.Action;
        var skill = move.Skill;
        if (move.Power <= 0 || mp[actor] < skill.Mana || status == 8 && !skill.Physical)
            return false;

        if (skill.Healing)
        {
            if (wounded < 0)
                return false;
            int baselineHeal = member.Healing > 0 && mp[actor] >= 5
                ? Math.Min(member.Healing, party[wounded].Hp - hp[wounded]) : 0;
            int recovery = 0;
            for (int i = 0; i < party.Length; i++)
                if (hp[i] > 0 && (skill.All || i == wounded))
                    recovery += Math.Min(move.Power, party[i].Hp - hp[i]);
            if (recovery < 35 || recovery <= baselineHeal)
                return false;
            for (int i = 0; i < party.Length; i++)
                if (hp[i] > 0 && (skill.All || i == wounded))
                    hp[i] = Math.Min(party[i].Hp, hp[i] + move.Power);
            battle.Healing += recovery;
        }
        else
        {
            // Favor immediate recovery over damage when already wounded.
            if (wounded >= 0)
                return false;
            bool ordinarySpell = status != 8 && mp[actor] >= member.SpellCost && member.Spell > member.Melee;
            int melee = member.Melee * (status == 16 ? 65 : 100) / 100;
            int ordinaryDamage = ordinarySpell ? member.Spell : melee;
            int damage = skill.Physical && status == 16 ? move.Power * 65 / 100 : move.Power;
            double delay = Delay(member.Speed);
            if (bossHp <= ordinaryDamage || damage / (delay + skill.Cast * 0.30) <=
                ordinaryDamage / (delay + (ordinarySpell ? member.SpellCast * 0.30 : 0)))
                return false;
            double accuracy = skill.Physical ? (status == 7 ? member.Accuracy * 0.50 : member.Accuracy) : 0.98;
            if (rng.NextDouble() < accuracy)
            {
                int dealt = Vary(damage * (adverse ? 85 : 100) / 100, rng)
                    * (rng.NextDouble() < 0.05 ? 140 : 100) / 100;
                battle.Damage += Math.Min(bossHp, dealt);
                bossHp -= dealt;
            }
        }

        battle.Casts++;
        mp[actor] -= skill.Mana;
        time[actor] += skill.Cast * 0.30;
        return true;
    }

    private sealed class AngelTotals
    {
        public int Runs, Clears, Wipes, Knockouts, Learned, CastRoutes, Casts, DamageTaken;
        public long InheritedDamage, InheritedHealing;
        public readonly List<int> TrainingFights = new List<int>();
        public readonly List<int> EnemyTurns = new List<int>();
        public readonly List<int> OpeningTurns = new List<int>();

        public void Record(RosterRoute route)
        {
            Runs++;
            if (route.Completed) Clears++;
            Wipes += route.Wipes;
            Knockouts += route.Knockouts;
            DamageTaken += route.DamageTaken;
            if (route.LearnedAfter >= 0)
            {
                Learned++;
                TrainingFights.Add(route.DonorFights);
            }
            if (route.InheritedCasts > 0) CastRoutes++;
            Casts += route.InheritedCasts;
            InheritedDamage += route.InheritedDamage;
            InheritedHealing += route.InheritedHealing;
            EnemyTurns.Add(route.EnemyTurns);
            if (route.FirstEnemyTurns >= 0) OpeningTurns.Add(route.FirstEnemyTurns);
        }
    }

    private static void RunAngelSweep(InheritedSkill[][] inherited, (string Name, int Seed, int StartInnerAfter)[] scenarios,
        Func<int, int, int[]> routeFor, Func<int[], int[], Random, SweepTotals, bool, AngelPlan, RosterRoute> play,
        Func<IEnumerable<int>, int, int> percentile, Boss[] bosses, Unite[] unites, Func<string, string> quote,
        Dictionary<int, OptionalEncounter> optional)
    {
        if (inherited.Length != 24 || unites == null)
            throw new InvalidOperationException("Angel mode requires 24 native catalogs and canonical Unites");
        const int rosterCount = 24 * 2024;
        const int duplicateCount = 24 * 253;
        bool compareInheritance = inherited.Any(options => options.Length != 0);
        var policies = compareInheritance
            ? new[] { "StayInClass", "DamageSlotEmpty", "DamageInherited", "RecoverySlotEmpty", "RecoveryInherited" }
            : new[] { "StayInClass" };
        if (optional != null && !scenarios.SelectMany(s => routeFor(s.Seed, s.StartInnerAfter))
            .Where(slot => slot < 0).Select(slot => -slot).ToHashSet().SetEquals(optional.Keys))
            throw new InvalidOperationException("The seeded routes do not cover every optional troop");
        using var report = OpenRosterReport();
        report?.WriteLine("Policy,Route,Seed,AngelClass,Companion1,Companion2,Companion3,SameClass,Donor,Ability,RequiredJP,DonorJP,LearnedAfterFight,Completed,Wipes,Knockouts,EnemyTurns,FirstEnemyTurns,DamageTaken,UniteCasts,InheritedCasts,InheritedDamage,InheritedHealing,LimitingEncounter,OptionalWins,OptionalWipes,OptionalEnemyTurns,OptionalInheritedCasts,FirstUpgrade,UpgradeMask,UpgradeSpent,FinalGold,FinalXP,FinalLevel,FirstProjectAtWin,LastProjectAtWin");
        var results = new Dictionary<(string Policy, int Job, bool Duplicate), AngelTotals>();
        var abilityUses = new Dictionary<(int SourceJob, int AbilityId, string Name, int JP), AngelTotals>();
        int pacingMisses = 0;

        foreach (var scenario in scenarios)
        {
            var route = routeFor(scenario.Seed, scenario.StartInnerAfter);
            var totalsByPolicy = policies.Select(_ => new SweepTotals()).ToArray();

            int count = 0, same = 0;
            for (int job = 0; job < 24; job++)
            {
                var damage = inherited[job].Where(skill => !skill.Healing).ToArray();
                var recovery = inherited[job].Where(skill => skill.Healing).ToArray();
                if (compareInheritance && (damage.Length == 0 || recovery.Length == 0))
                    throw new InvalidOperationException($"No modeled off-job damage or healing for angel class {job}");

                for (int one = 0; one < 22; one++)
                for (int two = one + 1; two < 23; two++)
                for (int three = two + 1; three < 24; three++)
                {
                    var roster = new[] { job, one, two, three };
                    bool duplicate = job == one || job == two || job == three;
                    count++;
                    if (duplicate) same++;
                    int seed = unchecked(scenario.Seed * 68111 + count * 3137);
                    var choose = new Random(unchecked(seed + 19148137));
                    var plans = new[] { new AngelPlan() };
                    if (compareInheritance)
                    {
                        var damaging = damage[choose.Next(damage.Length)];
                        var healing = recovery[choose.Next(recovery.Length)];
                        plans = new[]
                        {
                            plans[0],
                            new AngelPlan { Skill = damaging },
                            new AngelPlan { Skill = damaging, UseSkill = true },
                            new AngelPlan { Skill = healing },
                            new AngelPlan { Skill = healing, UseSkill = true }
                        };
                    }
                    RosterRoute baseline = null, matched = null;
                    for (int policy = 0; policy < policies.Length; policy++)
                    {
                        var plan = plans[policy];
                        var run = play(roster, route, new Random(seed), totalsByPolicy[policy], true, plan);
                        if (policy == 0)
                            baseline = run;
                        else if (policy % 2 == 1)
                            matched = run;
                        if (run.FirstEnemyTurns != baseline.FirstEnemyTurns)
                            throw new InvalidOperationException("Donor training or inheritance changed the first battle");
                        if (plan.UseSkill && (run.LearnedAfter != matched.LearnedAfter || run.DonorJP != matched.DonorJP))
                            throw new InvalidOperationException("A borrowed action changed its own training prerequisite");
                        if (run.InheritedCasts == 0 && plan.UseSkill &&
                            (run.Completed != matched.Completed || run.Wipes != matched.Wipes || run.Knockouts != matched.Knockouts ||
                             run.EnemyTurns != matched.EnemyTurns || run.OptionalWins != matched.OptionalWins ||
                             run.OptionalTurns != matched.OptionalTurns || run.DamageTaken != matched.DamageTaken || run.Gold != matched.Gold))
                            throw new InvalidOperationException("Equipping an unused inherited move changed the control");
                        if (run.InheritedCasts > 0 && (run.LearnedAfter < 0 || run.DonorJP < plan.Skill.RequiredJP))
                            throw new InvalidOperationException("Borrowed action preceded native learning threshold");

                        var policyName = policies[policy];
                        var key = (policyName, job, duplicate);
                        if (!results.TryGetValue(key, out var totals))
                            results.Add(key, totals = new AngelTotals());
                        totals.Record(run);
                        var skill = plan.Skill;
                        if (plan.UseSkill)
                        {
                            var skillKey = (skill.SourceJob, skill.AbilityId, skill.Name, skill.RequiredJP);
                            if (!abilityUses.TryGetValue(skillKey, out var use))
                                abilityUses.Add(skillKey, use = new AngelTotals());
                            use.Record(run);
                        }
                        string limiter = run.LimitTroop > 0 ? optional[run.LimitTroop].Name
                            : run.LimitSlot >= 0 ? bosses[run.LimitSlot].Name : "";
                        report?.WriteLine($"{policyName},{scenario.Name},{scenario.Seed},{job},{one},{two},{three},{(duplicate ? 1 : 0)}," +
                            $"{skill?.SourceJob},{skill?.AbilityId},{skill?.RequiredJP},{run.DonorJP},{run.LearnedAfter}," +
                            $"{(run.Completed ? 1 : 0)},{run.Wipes},{run.Knockouts},{run.EnemyTurns},{run.FirstEnemyTurns}," +
                            $"{run.DamageTaken},{run.UniteUses.Sum()},{run.InheritedCasts},{run.InheritedDamage},{run.InheritedHealing},{quote(limiter)},{run.OptionalWins},{run.OptionalWipes},{run.OptionalTurns},{run.OptionalCasts},{run.FirstUpgrade},{run.Upgrades},{run.UpgradeSpent},{run.Gold},{run.Experience},{run.Level},{run.FirstProjectAtWin},{run.LastProjectAtWin}");
                    }
                }
            }

            if (count != rosterCount || same != duplicateCount)
                throw new InvalidOperationException($"Unexpected roster enumeration {count}/{same}");
            for (int index = 0; index < policies.Length; index++)
            {
                var totals = totalsByPolicy[index];
                var late = totals.LateOuterTurns.SelectMany(x => x).ToArray();
                int first = percentile(totals.FirstOuterTurns, 50);
                int high = percentile(totals.FirstOuterTurns, 95);
                int lateMedian = percentile(late, 50);
                int lateZero = late.Count(turns => turns == 0);
                Console.WriteLine($"ANGEL_ROUTE,{scenario.Name},{policies[index]},{totals.TotalRuns},{totals.Completed},{totals.Wipes},{totals.Knockouts},{first},{high}," +
                    $"{lateMedian},{lateZero},{late.Length},{percentile(totals.EnemyTurns[FinalSlot], 50)},{totals.FirstOuterTurns.Count(t => t == 0)}");
                var keeper = totals.EnemyTurns[FinalSlot + 1];
                int keeperMedian = percentile(keeper, 50);
                int keeperHigh = percentile(keeper, 95);
                bool gateFailed = optional == null
                    ? first < 2 || high > 7 || lateMedian < 2 || lateZero * 100 > late.Length ||
                        compareInheritance && (keeperMedian < 1 || keeperHigh > 4)
                    : high > 7 || keeperHigh > 4 || totals.Optional.Values.Any(t => t.Stops > 0);
                if (bosses[FinalSlot].UseAuthoredActions)
                {
                    var finale = totals.EnemyTurns[FinalSlot];
                    int middle = percentile(finale, 50), highFinale = percentile(finale, 95);
                    Console.WriteLine($"ANGEL_FINALE,{scenario.Name},{policies[index]},{finale.Count}," +
                        $"{totals.FinaleFirstCasts},{totals.FinaleSecondCasts},{totals.FinaleBothCasts},{middle},{highFinale}");
                    gateFailed |= middle < 5 || highFinale > 12 || totals.FinaleBothCasts * 100 < finale.Count * 95;
                }
                if (gateFailed)
                    pacingMisses++;
                foreach (var entry in totals.Optional.OrderBy(t => t.Key))
                {
                    var troop = optional[entry.Key];
                    var detail = entry.Value;
                    Console.WriteLine($"ANGEL_OPTIONAL,{scenario.Name},{policies[index]},{troop.Id},{quote(troop.Name)}," +
                        $"{troop.Profiles.Length},{detail.Wins},{detail.Wipes},{detail.Stops},{percentile(detail.Turns, 50)}," +
                        $"{percentile(detail.Turns, 95)},{detail.Turns.Count(t => t == 0)}");
                }
                for (var slot = 0; slot < EncounterCount; slot++)
                {
                    var turns = totals.EnemyTurns[slot];
                    if (turns.Count > 0 || totals.Stops[slot] > 0)
                        Console.WriteLine($"ANGEL_ENCOUNTER,{scenario.Name},{policies[index]},{quote(bosses[slot].Name)},{turns.Count}," +
                            $"{totals.Stops[slot]},{percentile(turns, 50)},{percentile(turns, 95)},{turns.Count(turn => turn == 0)}");
                }
            }
        }

        foreach (var entry in results.OrderBy(row => row.Key.Job).ThenBy(row => row.Key.Duplicate).ThenBy(row => row.Key.Policy))
        {
            var (policy, job, duplicate) = entry.Key;
            var total = entry.Value;
            Console.WriteLine($"ANGEL_CLASS,{policy},{job},{(duplicate ? 1 : 0)},{total.Runs},{total.Clears},{total.Wipes},{total.Knockouts}," +
                $"{total.Learned},{total.CastRoutes},{total.Casts},{total.InheritedDamage},{total.InheritedHealing},{total.DamageTaken}," +
                $"{percentile(total.TrainingFights, 50)},{percentile(total.EnemyTurns, 50)},{percentile(total.EnemyTurns, 95)}," +
                $"{percentile(total.OpeningTurns, 50)},{percentile(total.OpeningTurns, 95)}");
        }
        foreach (var entry in abilityUses.OrderBy(row => row.Key.SourceJob).ThenBy(row => row.Key.AbilityId))
        {
            var (source, ability, name, jp) = entry.Key;
            var total = entry.Value;
            Console.WriteLine($"ANGEL_SKILL,{source},{ability},{quote(name)},{jp},{total.Runs},{total.Learned},{total.CastRoutes}," +
                $"{total.Casts},{total.InheritedDamage},{total.InheritedHealing}");
        }
        int totalRuns = results.Values.Sum(t => t.Runs);
        int clears = results.Values.Sum(t => t.Clears);
        int wipes = results.Values.Sum(t => t.Wipes);
        Console.WriteLine($"Angel sweep | {clears}/{totalRuns} cleared across {rosterCount} angel/companion lineups ({duplicateCount} same-class), " +
            $"{scenarios.Length} seeded routes, {policies.Length} policies, {wipes} wipes, {pacingMisses} pacing misses." +
            (optional == null ? " Required encounters only." : $" Includes {optional.Count} optional campaign formations."));
        if (Environment.GetEnvironmentVariable("HOLLOW_STAR_ENFORCE_BALANCE") == "1" &&
            (clears != totalRuns || pacingMisses != 0 || compareInheritance && abilityUses.Values.All(t => t.Casts == 0)))
            throw new InvalidOperationException("The angel sweep did not satisfy the Normal completion, pacing, or inherited coverage gate");
    }
}
