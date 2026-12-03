using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static partial class CampaignMonteCarlo
{
    internal sealed class Offer
    {
        public int Price, Capacity, RealmMask, MinimumLevel = 1;
        public bool Available(int clearedRealms, int level) => level >= MinimumLevel && (RealmMask & (256 | clearedRealms)) != 0;
    }

    internal sealed class GaiaEconomy
    {
        public int[] Costs, Rates;
    }

    internal sealed class OptionalEncounter
    {
        public int Id;
        public string Name;
        public int[] Profiles;
    }

    private sealed class OptionalBattleTotals
    {
        public int Wins, Wipes, Stops;
        public readonly List<int> Turns = new List<int>();
    }

    private sealed class BattleVitals
    {
        public int[] Hp, Mp;
    }

    private static void Enter(BattleVitals vitals, Build[] party, out int[] hp, out int[] mp)
    {
        hp = vitals?.Hp ?? party.Select(member => member.Hp).ToArray();
        mp = vitals?.Mp ?? party.Select(member => member.Mp).ToArray();
        if (vitals == null)
            return;
        vitals.Hp = hp;
        vitals.Mp = mp;
        for (int i = 0; i < party.Length; i++)
        {
            hp[i] = Math.Max(0, Math.Min(hp[i], party[i].Hp));
            mp[i] = Math.Max(0, Math.Min(mp[i], party[i].Mp));
        }
    }

    private sealed class SweepTotals
    {
        public int Completed, FirstTry, Wipes, Knockouts, TotalRuns;
        public readonly Dictionary<int, OptionalBattleTotals> Optional = new Dictionary<int, OptionalBattleTotals>();
        public long DamageTaken, DamageDealt;
        public int FinaleFirstCasts, FinaleSecondCasts, FinaleBothCasts;
        public int[] Stops { get; } = new int[EncounterCount];
        public List<int>[] EnemyTurns { get; } = Enumerable.Range(0, EncounterCount)
            .Select(_ => new List<int>()).ToArray();
        public List<int>[] LateOuterTurns { get; } = Enumerable.Range(0, 8)
            .Select(_ => new List<int>()).ToArray();
        public List<int> FirstOuterTurns { get; } = new List<int>();
        public List<int> LastLevels { get; } = new List<int>();
    }

    private sealed class RosterRoute
    {
        public int Level, Wipes, Knockouts, Gold, EnemyTurns, FirstEnemyTurns = -1, DamageTaken, DamageDealt, LimitSlot = -1, LimitingScore, FailedSlot = -1;
        public int Tonics, Brews, Salts, Aether, Flasks;
        public int OptionalWins, OptionalWipes, OptionalTurns, OptionalCasts, DonorFights, LimitTroop;
        public int UpgradeSpent, Upgrades, FirstUpgrade = -1, FirstProjectAtWin = -1, LastProjectAtWin = -1, Experience;
        public int[] UniteUses, FirstUniteUses, UniteEffects, UniteSlowCleared, UniteDamage;
        public int PartnerTurnsSkipped;
        public bool[] UniteAvailable;
        public int InheritedCasts, LearnedAfter = -1, DonorJP, InheritedDamage, InheritedHealing;
        public bool Completed => FailedSlot < 0;
    }

    internal static void RunExhaustive(Boss[] bosses, int[] experienceRequirements,
        Func<int, int, int, int, int, int, Build> buildStats, Offer[,,] gear, Offer[] supplies,
        int[] gifts, int startingGold, int veteranOuterThreshold, bool adverse, Unite[] catalog = null,
        InheritedSkill[][] inherited = null,
        Func<int, int, int, int, int, int, InheritedSkill, InheritedAction> inheritedStats = null, Dictionary<int, OptionalEncounter> optional = null, GaiaEconomy economy = null)
    {
        const int combinations = 10626;
        var scenarios = new[]
        {
            (Name: "OuterFirst", Seed: 13471, StartInnerAfter: 8),
            (Name: "MixedAfterSix", Seed: 26291, StartInnerAfter: 6),
            (Name: "MixedAfterFour", Seed: 50197, StartInnerAfter: 4),
        };
        if (supplies.Any(offer => offer == null || offer.Price <= 0 || offer.Capacity <= 0))
            throw new InvalidOperationException("The native campaign market is missing a priced recovery supply");

        var statsCache = new Dictionary<(int, int, int, int, int, int), Build>();
        Build BuildFor(int slot, int job, int level, int weapon, int armor, int relic)
        {
            // Keep every actual XP level instead of interpolating across levels.
            var key = (slot, job, level, weapon, armor, relic);
            if (!statsCache.TryGetValue(key, out var build))
            {
                build = buildStats(slot, job, level, weapon, armor, relic);
                statsCache.Add(key, build);
            }
            return build;
        }

        var inheritedCache = new Dictionary<(int, int, int, int, int, int, int), InheritedAction>();
        InheritedAction InheritedFor(int slot, int job, int level, int weapon, int armor, int relic, InheritedSkill skill)
        {
            var key = (slot, job, level, weapon, armor, relic, skill.AbilityId);
            if (!inheritedCache.TryGetValue(key, out var build))
            {
                build = inheritedStats(slot, job, level, weapon, armor, relic, skill);
                inheritedCache.Add(key, build);
            }
            return build;
        }

        int Level(int xp)
        {
            int level = 1;
            while (level < experienceRequirements.Length - 1 && xp >= experienceRequirements[level])
                xp -= experienceRequirements[level++];
            return level;
        }

        int Discount(int price, int kind, int unlocked) => (unlocked & (1 << kind)) != 0
            ? Math.Max(1, price * economy.Rates[kind] / 100) : price;

        void Restock(ref int units, int count, Offer offer, int cleared, Wallet wallet, int reserve, int upgrades, int level)
        {
            if (!offer.Available(cleared, level))
                return;
            int price = Discount(offer.Price, 2, upgrades);
            int quantity = Math.Min(Math.Max(0, Math.Min(count, offer.Capacity) - units),
                Math.Max(0, (wallet.Gold - reserve) / price));
            wallet.Gold -= quantity * price;
            units += quantity;
        }

        void Shop(int[] party, int[] weapons, int[] armor, int desired, int cleared, Wallet wallet, int upgrades, int level)
        {
            int reserve = supplies[0].Price * 3;
            for (var tier = desired; tier >= 0; tier--)
            for (var kind = 0; kind < 2; kind++)
            {
                int[] equipped = kind == 0 ? weapons : armor;
                for (var member = 0; member < party.Length; member++)
                {
                    var offer = gear[party[member], tier, kind];
                    if (equipped[member] >= tier || offer == null || !offer.Available(cleared, level))
                        continue;
                    int price = Discount(offer.Price, kind, upgrades);
                    if (price > wallet.Gold - reserve)
                        continue;
                    wallet.Gold -= price;
                    equipped[member] = tier;
                }
            }
            Restock(ref wallet.Tonics, cleared == 0 ? 4 : 7, supplies[0], cleared, wallet, 0, upgrades, level);
            Restock(ref wallet.Salts, cleared == 0 ? 1 : 2, supplies[2], cleared, wallet, supplies[0].Price, upgrades, level);
            Restock(ref wallet.Brews, 3, supplies[3], cleared, wallet, supplies[0].Price, upgrades, level);
            Restock(ref wallet.Aether, 2, supplies[1], cleared, wallet, supplies[0].Price, upgrades, level);
            Restock(ref wallet.Flasks, 1, supplies[4], cleared, wallet, supplies[0].Price, upgrades, level);
        }

        RosterRoute Play(int[] roster, int[] route, Random rng, SweepTotals totals, bool enableUnites, AngelPlan angel = null)
        {
            var party = (int[])roster.Clone();
            int angelSlot = angel == null ? -1 : 0;
            // Cycle equipment and threat tie-break order without changing roster identity.
            for (int i = party.Length - 1; i > 0; i--)
            {
                int other = rng.Next(i + 1);
                (party[i], party[other]) = (party[other], party[i]);
                if (angelSlot == i) angelSlot = other;
                else if (angelSlot == other) angelSlot = i;
            }
            var weapons = new[] { -1, -1, -1, -1 };
            var armor = new[] { -1, -1, -1, -1 };
            var relics = new[] { -1, -1, -1, -1 };
            var wallet = new Wallet
            {
                Gold = startingGold, Tonics = gifts[0], Aether = gifts[1],
                Salts = gifts[2], Brews = gifts[3], Flasks = gifts[4],
            };
            int experience = 0, cleared = 0, outerWins = 0, innerWins = 0, activities = 0;
            var progress = new RosterRoute();
            int firstUpgrade = economy == null ? 0 : (route[0] + roster[0] + roster[1] + roster[2] + roster[3]) & 3;
            var rosterUnites = Array.Empty<BoundUnite>();
            if (enableUnites)
            {
                progress.UniteUses = new int[catalog.Length];
                progress.FirstUniteUses = new int[catalog.Length];
                progress.UniteEffects = new int[catalog.Length];
                progress.UniteSlowCleared = new int[catalog.Length];
                progress.UniteDamage = new int[catalog.Length];
                progress.UniteAvailable = new bool[catalog.Length];
                rosterUnites = BindUnites(catalog, party, angelSlot);
            }
            BattleVitals vitals = null;
            int requiredWins = 0;
            for (int stage = 0; stage < route.Length; stage++)
            {
                int slot = route[stage];
                OptionalEncounter encounter = slot < 0 ? optional[-slot] : null;
                // A voyage has its own rest stop. Continue land and dungeon legs with the same HP/MP.
                bool voyage = encounter?.Id is 2136 or 2137;
                bool newLeg = vitals == null || voyage;
                if (newLeg && optional != null)
                    vitals = new BattleVitals();
                if (angel?.Skill != null && newLeg)
                {
                    int desiredJob = requiredWins == 0 || progress.LearnedAfter >= 0 ? roster[0] : angel.Skill.SourceJob;
                    if (party[angelSlot] != desiredJob)
                    {
                        party[angelSlot] = desiredJob;
                        // Do not count proceeds from incompatible gear or assume that it is carried over.
                        weapons[angelSlot] = -1;
                        armor[angelSlot] = -1;
                    }
                }
                int profile = encounter == null ? EncounterProfile(bosses, slot, outerWins, veteranOuterThreshold) : encounter.Profiles[0];
                int[] profiles = encounter?.Profiles ?? new[] { profile };
                var foes = profiles.Select(index => bosses[index]).ToArray();
                int level = Level(experience);
                int desired = gear.GetLength(1) - 1;
                if (newLeg)
                {
                    if (economy != null && outerWins > 0 && progress.Upgrades < 15)
                    {
                        int next = firstUpgrade;
                        while ((progress.Upgrades & (1 << next)) != 0)
                            next = (next + 1) % economy.Costs.Length;
                        int cost = economy.Costs[next];
                        if (wallet.Gold >= cost + 65)
                        {
                            wallet.Gold -= cost;
                            progress.UpgradeSpent += cost;
                            progress.Upgrades |= 1 << next;
                            if (progress.FirstUpgrade < 0)
                            {
                                progress.FirstUpgrade = next;
                                progress.FirstProjectAtWin = requiredWins;
                            }
                            progress.LastProjectAtWin = requiredWins;
                        }
                    }
                    Shop(party, weapons, armor, desired, cleared, wallet, progress.Upgrades, level);
                }
                var builds = new Build[profiles.Length][];
                void Assemble()
                {
                    for (int foe = 0; foe < profiles.Length; foe++)
                    {
                        builds[foe] = new Build[party.Length];
                        for (var member = 0; member < party.Length; member++)
                            builds[foe][member] = BuildFor(profiles[foe], party[member], level, weapons[member], armor[member], relics[member]);
                    }
                }
                Assemble();
                // Story activities count when the party reaches an outer guardian.
                // Completion of an optional battle cannot unlock a guardian flag or grant a relic.
                if (encounter == null && slot < FinalSlot && slot % 2 == 0)
                    activities |= 1 << (slot / 2);
                var available = AvailableUnites(rosterUnites, cleared, innerWins, activities);
                foreach (var bound in available)
                    progress.UniteAvailable[bound.Skill.Index] = true;

                OptionalBattleTotals optionalTotals = null;
                if (encounter != null && !totals.Optional.TryGetValue(encounter.Id, out optionalTotals))
                    totals.Optional.Add(encounter.Id, optionalTotals = new OptionalBattleTotals());
                bool won = false;
                bool useInherited = angel?.UseSkill == true && progress.LearnedAfter >= 0 && party[angelSlot] != angel.Skill.SourceJob;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var before = wallet.Copy();
                    var battleUnites = available.Length == 0 ? null : new UniteBattle(available, progress.UniteUses,
                        party.Length, progress.UniteEffects, progress.UniteSlowCleared, progress.UniteDamage);
                    InheritedBattle Borrow(int index) => new InheritedBattle
                    {
                        Slot = angelSlot,
                        Action = InheritedFor(profiles[index], party[angelSlot], level, weapons[angelSlot], armor[angelSlot],
                            relics[angelSlot], angel.Skill)
                    };
                    var borrowed = useInherited ? Enumerable.Range(0, profiles.Length).Select(Borrow).ToArray() : null;
                    var finale = slot == FinalSlot && foes[0].UseAuthoredActions ? new FinaleTelemetry() : null;
                    var result = encounter == null
                        ? Fight(foes[0], builds[0], wallet, 0, rng, adverse, battleUnites, borrowed?[0], vitals, finale)
                        : FightOptional(foes, builds, wallet, rng, adverse, battleUnites,
                            borrowed == null ? null : index => borrowed[index], vitals);
                    if (borrowed != null)
                    {
                        int casts = borrowed.Sum(move => move.Casts);
                        progress.InheritedCasts += casts;
                        progress.InheritedDamage += borrowed.Sum(move => move.Damage);
                        progress.InheritedHealing += borrowed.Sum(move => move.Healing);
                        if (encounter != null) progress.OptionalCasts += casts;
                    }
                    progress.PartnerTurnsSkipped += battleUnites?.PartnerTurnsSkipped ?? 0;
                    int turns = result.Won ? result.Rounds - 1 : result.Rounds;
                    progress.EnemyTurns += turns;
                    if (encounter != null) progress.OptionalTurns += turns;
                    progress.Tonics += before.Tonics - wallet.Tonics;
                    progress.Brews += before.Brews - wallet.Brews;
                    progress.Salts += before.Salts - wallet.Salts;
                    progress.Aether += before.Aether - wallet.Aether;
                    progress.Flasks += before.Flasks - wallet.Flasks;
                    progress.Knockouts += result.Knockouts;
                    progress.DamageTaken += result.DamageTaken;
                    progress.DamageDealt += result.DamageDealt;
                    int severity = (result.Won ? 0 : 1000000) + result.Knockouts * 1000 + result.Rounds;
                    if (severity > progress.LimitingScore)
                    {
                        progress.LimitingScore = severity;
                        progress.LimitSlot = encounter == null ? slot : profile;
                        progress.LimitTroop = encounter?.Id ?? 0;
                    }
                    if (result.Won)
                    {
                        won = true;
                        if (optionalTotals != null)
                        {
                            progress.OptionalWins++;
                            optionalTotals.Wins++;
                            optionalTotals.Turns.Add(turns);
                            break;
                        }
                        if (requiredWins == 0)
                        {
                            progress.FirstEnemyTurns = turns;
                            if (enableUnites)
                                Array.Copy(progress.UniteUses, progress.FirstUniteUses, catalog.Length);
                        }
                        totals.EnemyTurns[slot].Add(turns);
                        if (finale != null)
                        {
                            if (finale.BuriedNames) totals.FinaleFirstCasts++;
                            if (finale.LastSilence) totals.FinaleSecondCasts++;
                            if (finale.BuriedNames && finale.LastSilence) totals.FinaleBothCasts++;
                        }
                        if (slot < FinalSlot && slot % 2 == 0)
                        {
                            if (requiredWins == 0) totals.FirstOuterTurns.Add(turns);
                            if (requiredWins >= 6) totals.LateOuterTurns[slot / 2].Add(turns);
                        }
                        break;
                    }
                    progress.Wipes++;
                    if (optionalTotals != null)
                    {
                        progress.OptionalWipes++;
                        optionalTotals.Wipes++;
                    }
                    // A wipe requires a hub rest before the finite retry, with no new gold.
                    if (vitals != null)
                        vitals = new BattleVitals();
                    Shop(party, weapons, armor, desired, cleared, wallet, progress.Upgrades, level);
                    Assemble();
                }

                if (!won)
                {
                    progress.FailedSlot = encounter == null ? slot : profile;
                    if (optionalTotals == null) totals.Stops[slot]++;
                    else optionalTotals.Stops++;
                    break;
                }
                if (angel?.Skill != null && party[angelSlot] == angel.Skill.SourceJob && progress.LearnedAfter < 0)
                {
                    progress.DonorFights++;
                    progress.DonorJP += foes.Sum(enemy => enemy.JobPoints);
                    if (progress.DonorJP >= angel.Skill.RequiredJP)
                        progress.LearnedAfter = stage + 1;
                }
                experience += foes.Sum(enemy => enemy.Experience);
                wallet.Gold += foes.Sum(enemy => enemy.Gold);
                if (encounter != null)
                {
                    if (voyage) vitals = null;
                    continue;
                }
                requiredWins++;
                // Rootworn and the finale occupy consecutive gates beyond the final hub.
                if (slot != FinalSlot + 1)
                    vitals = null;
                if (slot >= FinalSlot)
                    continue;
                if (slot % 2 == 0)
                {
                    cleared |= 1 << (slot / 2);
                    outerWins++;
                    wallet.Brews = Math.Min(supplies[3].Capacity, wallet.Brews + 1);
                }
                else
                    innerWins |= 1 << (slot / 2);
                int vacant = Array.IndexOf(relics, -1);
                int relicSlot = vacant >= 0 || slot % 2 == 0 ? vacant : Array.FindIndex(relics, relic => relic % 2 == 0);
                if (relicSlot >= 0)
                    relics[relicSlot] = slot;
            }
            progress.Experience = experience;
            progress.Level = Level(experience);
            progress.Gold = wallet.Gold;
            totals.TotalRuns++;
            totals.Knockouts += progress.Knockouts;
            totals.DamageTaken += progress.DamageTaken;
            totals.DamageDealt += progress.DamageDealt;
            totals.Wipes += progress.Wipes;
            if (progress.Completed)
            {
                totals.Completed++;
                totals.LastLevels.Add(progress.Level);
                if (progress.Wipes == 0) totals.FirstTry++;
            }
            return progress;
        }

        int[] Route(int seed, int startInnerAfter)
        {
            var rng = new Random(seed);
            var realms = Enumerable.Range(0, 8).OrderBy(_ => rng.Next()).ToArray();
            var route = new List<int>();
            foreach (var realm in realms.Take(startInnerAfter))
                route.Add(realm * 2);
            for (int index = 0; index < realms.Length; index++)
            {
                if (index >= startInnerAfter)
                    route.Add(realms[index] * 2);
                route.Add(realms[index] * 2 + 1);
            }
            route.Add(FinalSlot + 1);
            route.Add(FinalSlot);
            if (optional == null)
                return route.ToArray();
            var withOptional = new List<int>();
            int density = startInnerAfter == 8 ? 2 : startInnerAfter == 6 ? 1 : 0;
            for (int index = 0; index < route.Count; index++)
            {
                int slot = route[index];
                if (index == 3 && density > 0)
                    withOptional.Add(-(2137 - (density - 1)));
                if (slot == FinalSlot)
                {
                    if (density != 0) withOptional.Add(-1992);
                    if (density != 1) withOptional.Add(-1993);
                }
                if (slot < FinalSlot)
                {
                    int realm = slot / 2;
                    bool outer = slot % 2 == 0;
                    bool selected = density == 2 || realm % 2 == density;
                    if (outer && selected)
                        withOptional.Add(-(2120 + 2 * realm + (density == 2 ? 0 : 1)));
                    if (selected || density == 1 && !outer)
                        withOptional.Add(-(1900 + 10 * realm + slot % 2));
                }
                withOptional.Add(slot);
            }
            return withOptional.ToArray();
        }

        int Percentile(IEnumerable<int> records, int percentile)
        {
            var values = records.OrderBy(value => value).ToArray();
            return values.Length == 0 ? -1 : values[(values.Length - 1) * percentile / 100];
        }

        string Quote(string field) => "\"" + field.Replace("\"", "\"\"") + "\"";
        if (inherited != null)
        {
            RunAngelSweep(inherited, scenarios, Route, Play, Percentile, bosses, catalog, Quote, optional);
            Console.WriteLine($"Angel native calculation cache | {statsCache.Count} standard builds; {inheritedCache.Count} inherited moves.");
            return;
        }

        using var report = OpenRosterReport();
        bool compareUnites = catalog != null;
        string columns = "Route,Seed,Job1,Job2,Job3,Job4,Completed,Wipes,Knockouts,Level,Gold,LimitingEncounter,StoppedAt,Tonics,Brews,Salts,Aether,Flasks";
        report?.WriteLine(compareUnites ? "Policy," + columns + ",EnemyTurns,FirstEnemyTurns,DamageTaken,DamageDealt,AvailableUnites,UniteCasts,FirstUniteCasts,UniteMPSpent,PartnerTurnsSkipped" : columns);
        Console.WriteLine("ROSTER_POLICY,Seed,Parties,Completed,WipeFree,Wipes,Knockouts,MedianLevel,FirstOuterMedianTurns,FirstOuterP95Turns,LateOuterMedianTurns,LateOuterZeroTurns,LateOuterWins");
        if (compareUnites)
        {
            Console.WriteLine("UNITE_POLICY,Route,Seed,MatchedParties,PartiesWithAvailableUnite,PartiesCasting,TotalCasts,ParticipantMPTotal,ParticipantTurnsCommitted,PartnerTurnsSkipped,EnabledCompleted,ControlCompleted,EnabledWipeFree,ControlWipeFree,EnabledWipes,ControlWipes,EnabledKnockouts,ControlKnockouts,EnabledOuterMedian,EnabledOuterP95,EnabledLateMedian,EnabledLateZeroTurns,EnabledLateWins,EnabledFinaleMedian,ControlFinaleMedian,FewerEnemyTurns,MoreEnemyTurns,EqualEnemyTurns,EnabledDamageTaken,ControlDamageTaken,EnabledDamageDealt,ControlDamageDealt");
            Console.WriteLine("UNITE_MOVE,Route,Id,Name,ParticipantCount,AvailableParties,CastingParties,Casts,FirstBattleCasts,EffectfulCasts,SlowRemoved,DirectDamage");
        }
        int runs = 0, completions = 0, pacingFailures = 0, enabledCompletions = 0, enabledPacingMisses = 0, withUniteRoutes = 0;
        var difficult = new List<(string Route, int[] Jobs, RosterRoute Result)>();
        foreach (var scenario in scenarios)
        {
            var route = Route(scenario.Seed, scenario.StartInnerAfter);
            var totals = new SweepTotals();
            var enabled = compareUnites ? new SweepTotals() : null;
            int matched = 0, availableAtAnyPoint = 0, cast = 0, casts = 0, spentMp = 0, spentTurns = 0, skippedTurns = 0, faster = 0, slower = 0;
            var uses = new int[catalog?.Length ?? 0];
            var casters = new int[uses.Length];
            var firstBattleCasts = new int[uses.Length];
            var eligible = new int[uses.Length];
            var effects = new int[uses.Length];
            var slowCleared = new int[uses.Length];
            var damage = new int[uses.Length];

            void WriteReport(string policy, int[] roster, RosterRoute result)
            {
                string limiter = result.LimitSlot < 0 ? "" : bosses[result.LimitSlot].Name;
                string stopped = result.Completed ? "" : bosses[result.FailedSlot].Name;
                string header = compareUnites ? $"{policy}," : "";
                int successfulCasts = result.UniteUses?.Sum() ?? 0;
                int mana = result.UniteUses == null ? 0 :
                    catalog.Sum(move => result.UniteUses[move.Index] * move.Cost * move.Jobs.Length);
                string expansion = compareUnites
                    ? $",{result.EnemyTurns},{result.FirstEnemyTurns},{result.DamageTaken},{result.DamageDealt},{result.UniteAvailable?.Count(value => value) ?? 0},{successfulCasts},{result.FirstUniteUses?.Sum() ?? 0},{mana},{result.PartnerTurnsSkipped}" : "";
                report?.WriteLine($"{header}{scenario.Name},{scenario.Seed},{string.Join(",", roster)},{(result.Completed ? 1 : 0)}," +
                    $"{result.Wipes},{result.Knockouts},{result.Level},{result.Gold},{Quote(limiter)},{Quote(stopped)}," +
                    $"{result.Tonics},{result.Brews},{result.Salts},{result.Aether},{result.Flasks}{expansion}");
            }

            for (int first = 0; first < 21; first++)
            for (int second = first + 1; second < 22; second++)
            for (int third = second + 1; third < 23; third++)
            for (int fourth = third + 1; fourth < 24; fourth++)
            {
                var roster = new[] { first, second, third, fourth };
                int key = ((first * 24 + second) * 24 + third) * 24 + fourth;
                int seed = unchecked(scenario.Seed * 68111 + key * 3137);
                var control = Play(roster, route, new Random(seed), totals, false);
                WriteReport("WithoutUnites", roster, control);
                difficult.Add((scenario.Name, roster, control));
                if (!compareUnites)
                    continue;

                var active = Play(roster, route, new Random(seed), enabled, true);
                WriteReport("WithUnites", roster, active);
                int castCount = active.UniteUses.Sum();
                bool hasMatch = catalog.Any(skill => skill.Jobs.All(roster.Contains));
                if (hasMatch) matched++;
                // Same-seed rosters that never use a Unite must be exactly the unchanged control.
                if (castCount == 0 && (active.Completed != control.Completed || active.Wipes != control.Wipes ||
                    active.Knockouts != control.Knockouts || active.Gold != control.Gold || active.EnemyTurns != control.EnemyTurns ||
                    active.DamageTaken != control.DamageTaken || active.DamageDealt != control.DamageDealt))
                    throw new InvalidOperationException($"Unite policy changed {scenario.Name} roster {key} without casting an ability");
                if (active.UniteAvailable.Any(value => value)) availableAtAnyPoint++;
                if (castCount > 0) cast++;
                casts += castCount;
                skippedTurns += active.PartnerTurnsSkipped;
                if (active.EnemyTurns < control.EnemyTurns) faster++;
                if (active.EnemyTurns > control.EnemyTurns) slower++;
                foreach (var move in catalog)
                {
                    int count = active.UniteUses[move.Index];
                    if (active.UniteAvailable[move.Index]) eligible[move.Index]++;
                    if (count > 0) casters[move.Index]++;
                    uses[move.Index] += count;
                    firstBattleCasts[move.Index] += active.FirstUniteUses[move.Index];
                    effects[move.Index] += active.UniteEffects[move.Index];
                    slowCleared[move.Index] += active.UniteSlowCleared[move.Index];
                    damage[move.Index] += active.UniteDamage[move.Index];
                    spentMp += count * move.Cost * move.Jobs.Length;
                    spentTurns += count * move.Jobs.Length;
                }
            }

            bool ReportPacing(SweepTotals results, bool control)
            {
                if (results.TotalRuns != combinations)
                    throw new InvalidOperationException($"Roster enumeration produced {results.TotalRuns}, expected {combinations}");
                var lateOuter = results.LateOuterTurns.SelectMany(values => values).ToArray();
                int firstMedian = Percentile(results.FirstOuterTurns, 50);
                int firstHigh = Percentile(results.FirstOuterTurns, 95);
                int outerMedian = Percentile(lateOuter, 50);
                int zeroTurns = lateOuter.Count(value => value == 0);
                if (control)
                    Console.WriteLine($"ROSTER_POLICY,{scenario.Name},{scenario.Seed},{results.TotalRuns},{results.Completed},{results.FirstTry}," +
                        $"{results.Wipes},{results.Knockouts},{Percentile(results.LastLevels, 50)},{firstMedian},{firstHigh},{outerMedian},{zeroTurns},{lateOuter.Length}");
                else
                    Console.WriteLine($"UNITE_POLICY,{scenario.Name},{scenario.Seed},{matched},{availableAtAnyPoint},{cast},{casts},{spentMp},{spentTurns},{skippedTurns}," +
                        $"{results.Completed},{totals.Completed},{results.FirstTry},{totals.FirstTry},{results.Wipes},{totals.Wipes}," +
                        $"{results.Knockouts},{totals.Knockouts},{firstMedian},{firstHigh},{outerMedian},{zeroTurns}," +
                        $"{lateOuter.Length},{Percentile(results.EnemyTurns[FinalSlot], 50)},{Percentile(totals.EnemyTurns[FinalSlot], 50)}," +
                        $"{faster},{slower},{results.TotalRuns - faster - slower},{results.DamageTaken},{totals.DamageTaken}," +
                        $"{results.DamageDealt},{totals.DamageDealt}");
                for (int slot = 0; slot < EncounterCount; slot++)
                {
                    var turns = results.EnemyTurns[slot];
                    if (turns.Count == 0 && results.Stops[slot] == 0)
                        continue;
                    Console.WriteLine($"{(control ? "ROSTER_ENCOUNTER" : "UNITE_ENCOUNTER")},{scenario.Name},{Quote(bosses[slot].Name)},{turns.Count},{results.Stops[slot]}," +
                        $"{Percentile(turns, 10)},{Percentile(turns, 50)},{Percentile(turns, 95)},{turns.Count(value => value == 0)}");
                }
                return firstMedian >= 2 && firstHigh <= 7 && outerMedian >= 2 && zeroTurns * 100 <= lateOuter.Length;
            }

            if (!ReportPacing(totals, true)) pacingFailures++;
            if (compareUnites)
            {
                if (!ReportPacing(enabled, false)) enabledPacingMisses++;
                foreach (var move in catalog)
                    Console.WriteLine($"UNITE_MOVE,{scenario.Name},{2300 + move.Index},{Quote(move.Name)},{move.Jobs.Length}," +
                        $"{eligible[move.Index]},{casters[move.Index]},{uses[move.Index]},{firstBattleCasts[move.Index]},{effects[move.Index]},{slowCleared[move.Index]},{damage[move.Index]}");
                enabledCompletions += enabled.Completed;
                withUniteRoutes += cast;
            }
            runs += totals.TotalRuns;
            completions += totals.Completed;
        }
        foreach (var entry in difficult.OrderByDescending(row => !row.Result.Completed).ThenByDescending(row => row.Result.Wipes)
            .ThenByDescending(row => row.Result.Knockouts).ThenByDescending(row => row.Result.LimitingScore).Take(12))
        {
            var result = entry.Result;
            Console.WriteLine($"ROSTER_TAIL,{entry.Route},{string.Join(",", entry.Jobs)},{(result.Completed ? 1 : 0)}," +
                $"{result.Wipes},{result.Knockouts},{Quote(bosses[result.LimitSlot].Name)}");
        }
        Console.WriteLine($"Roster sweep | {completions}/{runs} completed, {combinations} distinct four-job rosters, " +
            $"{scenarios.Length} seeded routes, {statsCache.Count} native stat/damage fixtures, {pacingFailures} pacing misses, " +
            $"{(adverse ? "adverse damage sensitivity" : "Normal")}, no optional or repeated fights.");
        if (compareUnites)
            Console.WriteLine($"Paired Unite sweep | {enabledCompletions}/{runs} completed with Unites vs. {completions}/{runs} without, " +
                $"{withUniteRoutes} campaigns used Unites, {enabledPacingMisses}/{pacingFailures} pacing misses with/without.");
        if (Environment.GetEnvironmentVariable("HOLLOW_STAR_ENFORCE_BALANCE") == "1" &&
            (completions != runs || pacingFailures != 0 || compareUnites && (enabledCompletions != runs || enabledPacingMisses != 0)))
            throw new InvalidOperationException("The exhaustive roster completion or outer pacing gate failed");
    }

    private static StreamWriter OpenRosterReport()
    {
        var path = Environment.GetEnvironmentVariable("HOLLOW_STAR_ROSTER_REPORT");
        return string.IsNullOrWhiteSpace(path) ? null : new StreamWriter(path);
    }
}
