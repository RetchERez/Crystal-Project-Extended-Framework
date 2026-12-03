using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class CampaignMonteCarlo
{
    private const int FinalSlot = 16;
    private const int EncounterCount = 20;
    internal sealed class Boss
    {
        public int Slot, Rank, Hp, Mp, Speed, Experience, Gold, JobPoints;
        public string Name;
        public bool UseAuthoredActions;
        public Move[] Moves;
    }

    internal sealed class Move
    {
        public int Ability, PowerCost, CastTime, Weight, Status, Chance, Turns;
        public int Priority, MaxHpPercent, AfterAbility;
        public bool All, Physical, Magical, Once;
    }

    internal sealed class Build
    {
        public int Hp, Mp, Speed, Melee, Spell, SpellCost, SpellCast, Healing, Armor;
        public double Accuracy;
        public int[] Incoming, UnitePower;
    }

    private sealed class Wallet
    {
        public int Gold, Tonics, Brews, Salts, Aether, Flasks;
        public Wallet Copy() => (Wallet)MemberwiseClone();
    }

    private sealed class Totals
    {
        public int Attempts, Wins, Wipes, FirstBattleWins, Fights, FirstFinaleWins;
        public int[] TriesByBoss = new int[EncounterCount], WinsByBoss = new int[EncounterCount];
        public List<int>[] RoundsByBoss = Enumerable.Range(0, EncounterCount).Select(_ => new List<int>()).ToArray();
        public List<int> Levels = new List<int>(), Bank = new List<int>(), FinishTurns = new List<int>();
    }

    private static readonly int[][] Roles =
    {
        new[] { 0, 5, 10, 15, 20, 23 },
        new[] { 3, 8, 11, 16, 21 },
        new[] { 4, 12, 17 },
        new[] { 1, 2, 6, 7, 9, 13, 14, 18, 19, 22 },
    };

    internal static void Run(Boss[] bosses, int[] expNext,
        Func<int, int, int, int, int, int, Build> buildStats,
        Func<int, int, bool, int> gearPrice, int[] prices, int samples, bool adverse, int veteranOuterThreshold)
    {
        bool trace = int.TryParse(Environment.GetEnvironmentVariable("HOLLOW_STAR_SIM_TRACE_SEED"), out int traceSeed);
        int Level(int experience)
        {
            var level = 1;
            while (level < expNext.Length - 1 && experience >= expNext[level])
            {
                experience -= expNext[level];
                level++;
            }
            return level;
        }

        int Pick(int[] candidates, Random rng, int[] party, int length)
        {
            var choices = candidates.Where(index => Array.IndexOf(party, index, 0, length) < 0).ToArray();
            return choices[rng.Next(choices.Length)];
        }

        void Buy(ref int amount, int target, int price, Wallet wallet, int reserve)
        {
            int units = Math.Min(Math.Max(0, target - amount), Math.Max(0, (wallet.Gold - reserve) / price));
            amount += units;
            wallet.Gold -= units * price;
        }

        void Upgrade(int[] job, int[] weapon, int[] armor, int tier, Wallet wallet)
        {
            for (int i = 0; i < job.Length; i++)
            {
                if (weapon[i] >= tier)
                    continue;
                int cost = gearPrice(job[i], tier, false);
                if (cost > wallet.Gold - 21)
                    continue;
                wallet.Gold -= cost;
                weapon[i] = tier;
            }
            for (int i = 0; i < job.Length; i++)
            {
                if (armor[i] >= tier)
                    continue;
                int cost = gearPrice(job[i], tier, true);
                if (cost > wallet.Gold - 21)
                    continue;
                wallet.Gold -= cost;
                armor[i] = tier;
            }
        }

        var statsCache = new Dictionary<(int, int, int, int, int, int), Build>();
        Build BuildFor(int boss, int job, int level, int weapon, int armor, int relic)
        {
            // Use level buckets to amortize the native calculator. Rounding
            // down keeps a fixture conservative by at most one XP level.
            int bucket = Math.Min(33, 1 + ((level - 1) / 2) * 2);
            var key = (boss, job, bucket, weapon, armor, relic);
            if (!statsCache.TryGetValue(key, out var build))
            {
                build = buildStats(boss, job, bucket, weapon, armor, relic);
                statsCache.Add(key, build);
            }
            return build;
        }

        void SimulateCampaign(int mode, Random rng, Totals summary)
        {
            int size = mode == 0 ? 4 : 3;
            var jobs = new int[size];
            for (int i = 0; i < size; i++)
                jobs[i] = Pick(mode == 2 ? Enumerable.Range(0, 24).ToArray()
                                       : Roles[size == 3 && i > 0 ? i + 1 : i], rng, jobs, i);
            if (trace)
                Console.WriteLine("TRACE_PARTY," + string.Join(",", jobs));
            var weapon = Enumerable.Repeat(-1, size).ToArray();
            var armor = Enumerable.Repeat(-1, size).ToArray();
            var gates = new int[8];
            var relics = Enumerable.Repeat(-1, size).ToArray();
            var wallet = new Wallet { Gold = 152, Tonics = 4, Aether = 2, Salts = 1 };
            int xp = 0, seals = 0, victories = 0, turns = 0, patrols = 0;
            summary.Attempts++;
            for (int stage = 0; stage < EncounterCount; stage++)
            {
                int level = Level(xp);
                // At each stop choose among legal next encounters. The
                // exploration policy can enter a newly opened inner sanctum.
                var options = new List<int>();
                for (int realm = 0; realm < 8; realm++)
                {
                    if (gates[realm] == 0)
                        options.Add(2 * realm);
                    if (gates[realm] == 1 && (mode == 2 || level >= bosses[2 * realm + 1].Rank + 4 || stage >= 8))
                        options.Add(2 * realm + 1);
                }
                if (options.Count == 0 && seals != 8)
                    for (int realm = 0; realm < 8; realm++)
                        if (gates[realm] == 1) options.Add(2 * realm + 1);
                int slot = seals == 8
                    ? (patrols < 3 ? FinalSlot + 1 + patrols : FinalSlot)
                    : options[rng.Next(options.Count)];
                int profile = EncounterProfile(bosses, slot, gates.Count(gate => gate > 0), veteranOuterThreshold);
                var foe = bosses[profile];
                bool advancedStock = gates.Any(flag => flag > 0);
                int nrExplorations = mode == 0 ? rng.Next(1, 3) : rng.Next(0, 2);
                if (slot <= FinalSlot && foe.Rank > level && mode < 2)
                    nrExplorations++;
                // A few local patrol rewards are bundled in before a boss.
                // Their battles and travel time are outside this model.
                for (int encounter = 0; seals < 8 && encounter < nrExplorations; encounter++)
                {
                    xp += advancedStock && foe.Rank > 1 ? 155 : 70;
                    wallet.Gold += advancedStock && foe.Rank > 1 ? 16 : 8;
                }
                level = Level(xp);
                int desired = level >= 15 ? 3 : level >= 11 ? 2 : level >= 5 ? 1 : 0;
                if (mode == 2) desired = Math.Max(0, desired - 1);
                if (mode != 2 || stage % 2 == 0)
                {
                    Upgrade(jobs, weapon, armor, desired, wallet);
                    Buy(ref wallet.Tonics, mode == 0 ? 5 : 3, prices[0], wallet, 0);
                    if (level >= 5 && mode < 2)
                        Buy(ref wallet.Brews, stage > 10 ? 2 : 1, prices[3], wallet, 0);
                    if (mode == 0)
                    {
                        Buy(ref wallet.Salts, 1, prices[2], wallet, 10);
                        Buy(ref wallet.Aether, 1, prices[1], wallet, 10);
                    }
                }
                var builds = jobs.Select((job, i) => BuildFor(profile, job, level, weapon[i], armor[i], relics[i])).ToArray();
                bool won = false;
                for (int attempt = 0; attempt < (mode == 2 ? 1 : 3); attempt++)
                {
                    summary.Fights++;
                    summary.TriesByBoss[slot]++;
                    var inBattle = wallet.Copy();
                    var result = Fight(foe, builds, inBattle, mode, rng, adverse);
                    if (trace)
                        Console.WriteLine($"TRACE_BATTLE,{slot},{level},{attempt + 1},{result.Won},{result.Rounds},{wallet.Gold},{foe.Name}");
                    if (result.Won)
                    {
                        won = true;
                        summary.WinsByBoss[slot]++;
                        summary.RoundsByBoss[slot].Add(result.Rounds);
                        if (victories == 0 && attempt == 0) summary.FirstBattleWins++;
                        if (slot == FinalSlot && attempt == 0) summary.FirstFinaleWins++;
                        wallet = inBattle;
                        turns += result.Rounds;
                        break;
                    }
                    // The retry models a town rest and another attempt with
                    // the pre-battle loadout. No flag or reward advances.
                    summary.Wipes++;
                }
                if (!won)
                    return;
                xp += foe.Experience;
                if (trace) Console.WriteLine($"TRACE_GROWTH,{Level(xp)}");
                wallet.Gold += foe.Gold;
                victories++;
                if (slot == FinalSlot)
                {
                    summary.Wins++;
                    summary.Levels.Add(level);
                    summary.Bank.Add(wallet.Gold);
                    summary.FinishTurns.Add(turns);
                    return;
                }
                if (slot > FinalSlot)
                {
                    patrols++;
                    continue;
                }
                int vacant = Array.IndexOf(relics, -1);
                if (vacant >= 0)
                    relics[vacant] = slot;
                else if (slot % 2 == 1)
                {
                    int upgrade = Array.FindIndex(relics, relic => relic % 2 == 0);
                    if (upgrade >= 0)
                        relics[upgrade] = slot;
                }
                gates[slot / 2]++;
                if (slot % 2 == 1)
                    seals++;
                else
                    wallet.Brews = Math.Min(7, wallet.Brews + 1);
            }
        }

        if (trace)
        {
            var result = new Totals();
            SimulateCampaign(0, new Random(traceSeed), result);
            Console.WriteLine($"TRACE_END,{traceSeed},{result.Wins},{result.Fights},{result.Wipes},{result.Bank.SingleOrDefault()}");
            return;
        }

        int Median(List<int> values) => values.Count == 0 ? 0 : values.OrderBy(value => value).ElementAt(values.Count / 2);
        Console.WriteLine("CampaignPolicy,Seed,Runs,Completed,BossAttempts,Wipes,FirstBossFirstTry,FinalFirstTry,MedianFinalLevel,MedianGold,MedianBossRounds");
        for (var mode = 0; mode < 3; mode++)
        foreach (var seed in new[] { 13471, 26291, 50197 })
        {
            var summary = new Totals();
            var rng = new Random(seed);
            for (var trial = 0; trial < samples; trial++)
                SimulateCampaign(mode, rng, summary);
            string policy = new[] { "PreparedFour", "FrugalThree", "MixedThree" }[mode];
            Console.WriteLine($"{policy},{seed},{summary.Attempts},{summary.Wins},{summary.Fights},{summary.Wipes},{summary.FirstBattleWins},{summary.FirstFinaleWins},{Median(summary.Levels)},{Median(summary.Bank)},{Median(summary.FinishTurns)}");
            for (int slot = 0; slot < EncounterCount; slot++)
                Console.WriteLine($"CAMPAIGN_BOSS,{policy},{seed},{bosses[slot].Name},{summary.TriesByBoss[slot]},{summary.WinsByBoss[slot]},{Median(summary.RoundsByBoss[slot])}");
        }
        Console.WriteLine($"Campaign Monte Carlo | {9 * samples} complete attempts across three seeds; {statsCache.Count} native stat and damage fixtures; {(adverse ? "boss damage +20%, party damage -15%" : "baseline damage")}.");
    }

    private static (bool Won, int Rounds, int Knockouts, int DamageTaken, int DamageDealt) Fight(Boss boss, Build[] party, Wallet supplies, int mode, Random rng, bool adverse,
        UniteBattle unites = null, InheritedBattle borrowed = null, BattleVitals vitals = null, FinaleTelemetry finale = null)
    {
        Enter(vitals, party, out int[] hp, out int[] mp);
        var statuses = new int[party.Length];
        var duration = new int[party.Length];
        var time = party.Select(member => Delay(member.Speed) * (0.4 + rng.NextDouble() * 0.6)).ToArray();
        double enemyTime = Delay(boss.Speed) * (0.55 + rng.NextDouble() * 0.55);
        int bossHp = boss.Hp, bossMp = boss.Mp, turns = 0, knockouts = 0;
        bool usedSignature = false;
        var usedMoves = boss.UseAuthoredActions ? new bool[boss.Moves.Length] : null;
        int damageTaken = 0;

        bool UseUnite(int actor, int status)
        {
            if (unites == null)
                return false;
            foreach (var bound in unites.Moves)
            {
                if (!CanUnite(bound, actor, status, hp, mp, statuses, duration, unites.SkippedTurns))
                    continue;
                var skill = bound.Skill;
                int authoredPower = party[actor].UnitePower[skill.Index];
                if (skill.Enemy)
                {
                    int offense = unites.Rate(actor, skill.Physical ? 200 : 202);
                    int resistance = unites.Rate(-1, skill.Magical ? 203 : 201);
                    int hit = authoredPower * offense * resistance / 10000;
                    if (skill.Physical && status == 16)
                        hit = hit * 65 / 100;
                    int SeparateDamage(int slot) => party[slot].SpellCost <= mp[slot]
                        ? Math.Max(party[slot].Melee, party[slot].Spell) : party[slot].Melee;
                    int expectedSeparate = bound.Slots.Sum(SeparateDamage);
                    // Spend the team turn for a likely decisive hit, a useful status, or damage comparable to solo turns.
                    // All campaign fights in this sweep have one enemy, so group strikes carry no assumed extra targets.
                    bool decisive = bossHp > SeparateDamage(actor) && bossHp * 100 <= hit * 86;
                    if (!decisive && (hit < SeparateDamage(actor) || hit * 100 < expectedSeparate *
                        (skill.TargetStatuses.Length == 0 ? 95 : 75)))
                        continue;
                    SpendUnite(bound, actor, mp, unites);
                    double accuracy = skill.Magical ? 0.98 : status == 7 ? party[actor].Accuracy * 0.50 : party[actor].Accuracy;
                    if (rng.NextDouble() < accuracy)
                    {
                        int dealt = Vary(hit * (adverse ? 85 : 100) / 100, rng)
                                    * (rng.NextDouble() < 0.05 ? 140 : 100) / 100;
                        unites.Damage[skill.Index] += Math.Min(bossHp, dealt);
                        unites.Effects[skill.Index]++;
                        bossHp -= dealt;
                        unites.Apply(-1, skill.TargetStatuses, rng);
                    }
                    unites.Apply(actor, skill.UserStatuses, rng);
                    return true;
                }

                int recovered = 0, affected = 0, costlyDebuffs = 0, alive = 0;
                for (int slot = 0; slot < party.Length; slot++)
                {
                    if (hp[slot] <= 0)
                        continue;
                    alive++;
                    var missing = party[slot].Hp - hp[slot];
                    var healing = Math.Max(0, -authoredPower);
                    recovered += Math.Min(missing, healing);
                    if (missing >= Math.Min(healing, party[slot].Hp / 4) && healing > 0)
                        affected++;
                    if (duration[slot] > 0)
                    {
                        int effect = statuses[slot];
                        costlyDebuffs += effect == 0 || effect == 6 ? 2 : effect == 47 || effect == 87 ? 1 : 0;
                    }
                }
                bool usefulHealing = authoredPower < 0 && (affected >= 2 && recovered >= 70 ||
                    skill.ClearDebuffs && costlyDebuffs >= 2 && recovered >= 25);
                bool usefulBuff = skill.TargetStatuses.Length > 0 &&
                    skill.TargetStatuses.All(effect => !unites.Statuses(actor).ContainsKey(effect.Id)) &&
                    alive >= 3 && bossHp >= bound.Slots.Sum(slot => Math.Max(party[slot].Melee, party[slot].Spell)) * 2 &&
                    (skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(201)) && boss.Moves.Any(move => move.Physical) ||
                     skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(203)) && boss.Moves.Any(move => move.Magical) ||
                     skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(202)) ||
                     skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(200)) &&
                         party.Count(member => member.Melee >= member.Spell) >= 2);
                if (!usefulHealing && !usefulBuff)
                    continue;
                SpendUnite(bound, actor, mp, unites);
                if (recovered > 0 || usefulBuff || costlyDebuffs > 0)
                    unites.Effects[skill.Index]++;
                for (int slot = 0; slot < party.Length; slot++)
                {
                    if (hp[slot] <= 0 || !skill.All && slot != actor)
                        continue;
                    hp[slot] = Math.Min(party[slot].Hp, hp[slot] + Math.Max(0, -authoredPower));
                    if (skill.ClearDebuffs)
                    {
                        if (statuses[slot] == 47 && duration[slot] > 0)
                            unites.SlowCleared[skill.Index]++;
                        statuses[slot] = -1;
                        duration[slot] = 0;
                    }
                    unites.Apply(slot, skill.TargetStatuses, rng);
                }
                unites.Apply(actor, skill.UserStatuses, rng);
                return true;
            }
            return false;
        }

        while (turns < 85)
        {
            int actor = -1, wounded = -1, dead = -1;
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0)
                {
                    dead = i;
                    continue;
                }
                if (actor < 0 || time[i] < time[actor]) actor = i;
                if (hp[i] * 100 < party[i].Hp * 52 &&
                    (wounded < 0 || hp[i] * party[wounded].Hp < hp[wounded] * party[i].Hp))
                    wounded = i;
            }
            if (actor < 0) return (false, turns, knockouts, damageTaken, boss.Hp - bossHp);
            if (enemyTime <= time[actor])
            {
                turns++;
                int action = 0;
                var special = boss.Moves[boss.Moves.Length - 1];
                if (boss.UseAuthoredActions)
                    action = ChooseCastleAction(boss, bossHp, bossMp, usedMoves, rng);
                else if (boss.Rank > 1 && bossHp * 100 <= boss.Hp * 55 && !usedSignature && bossMp >= special.PowerCost)
                {
                    usedSignature = true;
                    action = boss.Moves.Length - 1;
                }
                else if (boss.Moves.Length > 1 && bossMp >= boss.Moves[1].PowerCost &&
                         rng.Next(100 + boss.Moves[1].Weight) < boss.Moves[1].Weight)
                    action = 1;
                var move = boss.Moves[action];
                if (usedMoves != null)
                    usedMoves[action] = true;
                if (finale != null)
                    finale.Record(move.Ability);
                bossMp -= move.PowerCost;
                int target = actor;
                if (rng.NextDouble() >= (mode == 0 ? 0.58 : 0.29))
                {
                    do target = rng.Next(party.Length); while (hp[target] <= 0);
                }
                else
                {
                    for (int i = 0; i < hp.Length; i++)
                        if (hp[i] > 0 && party[i].Armor > party[target].Armor) target = i;
                }
                for (int i = 0; i < hp.Length; i++)
                {
                    if (hp[i] <= 0 || (!move.All && i != target))
                        continue;
                    if (rng.NextDouble() >= 0.94) continue;
                    int damage = party[i].Incoming[action];
                    if (unites != null && (move.Physical || move.Magical))
                        damage = damage * unites.Rate(-1, move.Magical ? 202 : 200)
                                        * unites.Rate(i, move.Magical ? 203 : 201) / 10000;
                    int hit = Vary(damage * (adverse ? 120 : 100) / 100, rng);
                    damageTaken += Math.Min(hp[i], hit);
                    hp[i] -= hit;
                    if (hp[i] <= 0) knockouts++;
                    if (move.Turns > 0 && rng.Next(100) < move.Chance)
                    {
                        statuses[i] = move.Status;
                        duration[i] = move.Turns;
                    }
                }
                double bossDelay = Delay(boss.Speed);
                int bossDelayRate = unites?.Rate(-1, 270) ?? 100;
                if (bossDelayRate != 100)
                    bossDelay = bossDelay * bossDelayRate / 100;
                enemyTime += bossDelay + move.CastTime * 0.30;
                unites?.Tick(-1);
                continue;
            }

            var member = party[actor];
            int status = duration[actor] > 0 ? statuses[actor] : -1;
            if (duration[actor] > 0) duration[actor]--;
            double allyDelay = Delay(member.Speed) * (status == 47 ? 1.25 : status == 87 ? 1.65 : 1.0);
            int allyDelayRate = unites?.Rate(actor, 270) ?? 100;
            if (allyDelayRate != 100)
                allyDelay = allyDelay * allyDelayRate / 100;
            time[actor] += allyDelay;
            bool owedTurn = unites?.ClaimSkippedTurn(actor) ?? false;
            if (status == 0 || status == 6)
            {
                int tickDamage = member.Hp * 15 / 100;
                damageTaken += Math.Min(hp[actor], tickDamage);
                hp[actor] -= tickDamage;
                if (hp[actor] <= 0)
                {
                    knockouts++;
                    unites?.Tick(actor);
                    continue;
                }
            }
            if (owedTurn || (status == 10 && rng.NextDouble() < 0.34))
            {
                unites?.Tick(actor);
                continue;
            }
            if (mode == 0 && UseUnite(actor, status))
            {
                unites.Tick(actor);
                if (bossHp <= 0) return (true, turns + 1, knockouts, damageTaken, boss.Hp);
                continue;
            }
            bool urgentRevive = dead >= 0 && supplies.Salts > 0 && mode < 2;
            if (!urgentRevive && borrowed?.Slot == actor &&
                TryInherited(borrowed, actor, wounded, status, member, party, hp, mp, time, ref bossHp, rng, adverse))
            {
                unites?.Tick(actor);
                if (bossHp <= 0) return (true, turns + 1, knockouts, damageTaken, boss.Hp);
                continue;
            }

            if (urgentRevive)
            {
                supplies.Salts--;
                hp[dead] = Math.Max(10, party[dead].Hp / 10);
                time[dead] = time[actor] + 3;
            }
            else if (wounded >= 0 && member.Healing > 0 && mp[actor] >= 5 && status != 8)
            {
                hp[wounded] = Math.Min(party[wounded].Hp, hp[wounded] + member.Healing);
                mp[actor] -= 5;
                time[actor] += 3;
            }
            else if (wounded >= 0 && (supplies.Tonics > 0 || supplies.Brews > 0) &&
                     (mode < 2 || hp[wounded] * 4 < party[wounded].Hp))
            {
                int missing = party[wounded].Hp - hp[wounded];
                bool useBrew = (missing >= 105 || supplies.Tonics == 0) && supplies.Brews > 0;
                if (useBrew) supplies.Brews--; else supplies.Tonics--;
                hp[wounded] = Math.Min(party[wounded].Hp, hp[wounded] + (useBrew ? 250 : 50));
            }
            else if (member.Spell > member.Melee * 3 / 2 && mp[actor] < member.SpellCost &&
                     (supplies.Aether > 0 || supplies.Flasks > 0) && mode == 0)
            {
                bool useFlask = supplies.Flasks > 0 && (supplies.Aether == 0 || member.Mp - mp[actor] >= 45);
                if (useFlask) supplies.Flasks--; else supplies.Aether--;
                mp[actor] = Math.Min(member.Mp, mp[actor] + (useFlask ? 60 : 20));
            }
            else
            {
                bool spell = status != 8 && member.Spell > member.Melee && mp[actor] >= member.SpellCost;
                if (spell)
                {
                    mp[actor] -= member.SpellCost;
                    time[actor] += member.SpellCast * 0.30;
                }
                if (rng.NextDouble() < (spell ? 0.98 : status == 7 ? member.Accuracy * 0.50 : member.Accuracy))
                {
                    int hit = spell ? member.Spell : member.Melee * (status == 16 ? 65 : 100) / 100;
                    if (unites != null)
                        hit = hit * unites.Rate(actor, spell ? 202 : 200) * unites.Rate(-1, spell ? 203 : 201) / 10000;
                    bossHp -= Vary(hit * (adverse ? 85 : 100) / 100, rng)
                              * (rng.NextDouble() < 0.05 ? 140 : 100) / 100;
                }
                if (bossHp <= 0) return (true, turns + 1, knockouts, damageTaken, boss.Hp);
            }
            unites?.Tick(actor);
        }
        return (false, turns, knockouts, damageTaken, boss.Hp - bossHp);
    }

    private static int EncounterProfile(Boss[] bosses, int slot, int outerWins, int veteranOuterThreshold)
    {
        return bosses.Length > EncounterCount && slot < FinalSlot && slot % 2 == 0 && outerWins >= veteranOuterThreshold
            ? EncounterCount + slot / 2
            : slot;
    }

    private static double Delay(int speed) => 1000.0 / (speed + 24);
    private static int Vary(int amount, Random rng) => Math.Max(1, (int)(amount * (0.86 + rng.NextDouble() * 0.31)));
}
