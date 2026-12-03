using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class CampaignMonteCarlo
{
    private sealed class ActiveFoe
    {
        public readonly Boss Profile;
        public readonly Build[] Matchups;
        public readonly InheritedBattle Inherited;
        public int Hp, Mp;
        public double Time;
        public bool UsedSignature;
        private readonly Dictionary<int, (UniteEffect Effect, int Left)> effects = new();

        public ActiveFoe(Boss profile, Build[] matchups, InheritedBattle inherited, double time)
        {
            Profile = profile;
            Matchups = matchups;
            Inherited = inherited;
            Hp = profile.Hp;
            Mp = profile.Mp;
            Time = time;
        }

        public int Rate(int tag)
        {
            int rate = 100;
            foreach (var (effect, _) in effects.Values)
                if (effect.Rates.TryGetValue(tag, out int value)) rate = rate * value / 100;
            return rate;
        }

        public void Apply(UniteEffect[] added, Random rng)
        {
            foreach (var effect in added)
                if (effect.Chance == 100 || rng.Next(100) < effect.Chance)
                    effects[effect.Id] = (effect, effect.Turns);
        }

        public void Tick()
        {
            if (effects.Count == 0) return;
            foreach (int id in effects.Keys.ToArray())
            {
                var (effect, left) = effects[id];
                if (left <= 1) effects.Remove(id);
                else effects[id] = (effect, left - 1);
            }
        }

        public int ChooseMove(Random rng)
        {
            int last = Profile.Moves.Length - 1;
            if (Profile.Rank > 1 && !UsedSignature && Hp * 100 <= Profile.Hp * 55 && Mp >= Profile.Moves[last].PowerCost)
            {
                UsedSignature = true;
                return last;
            }

            int Weight(int index) => Profile.Moves[index].PowerCost <= Mp
                ? index == 0 ? 100 : Math.Max(0, Profile.Moves[index].Weight)
                : 0;
            int total = 0;
            for (int i = 0; i <= last; i++) total += Weight(i);
            if (total == 0) return -1;
            int draw = rng.Next(total);
            for (int i = 0; i <= last; i++)
            {
                draw -= Weight(i);
                if (draw < 0) return i;
            }
            return -1;
        }
    }

    // Every row is a native stat fixture for the same party facing that foe.
    // Borrowed damage may differ by foe, but the equipped move and party
    // resources are shared. Single-enemy encounters use the original model.
    private static (bool Won, int Rounds, int Knockouts, int DamageTaken, int DamageDealt) FightOptional(
        Boss[] foes, Build[][] partyVersusFoe, Wallet supplies, Random rng, bool adverse, UniteBattle unites,
        Func<int, InheritedBattle> inheritedForFoe, BattleVitals vitals = null)
    {
        if (foes.Length is < 1 or > 3 || partyVersusFoe.Length != foes.Length || partyVersusFoe[0].Length == 0 ||
            partyVersusFoe.Any(party => party.Length != partyVersusFoe[0].Length))
            throw new ArgumentException("An optional encounter needs one to three profiles and a fixture for each party matchup");
        if (foes.Length == 1)
            return Fight(foes[0], partyVersusFoe[0], supplies, 0, rng, adverse, unites, inheritedForFoe?.Invoke(0), vitals);

        var party = partyVersusFoe[0];
        Enter(vitals, party, out var hp, out var mp);
        var statusIds = new int[party.Length];
        var duration = new int[party.Length];
        var readyAt = party.Select(member => Delay(member.Speed) * (0.4 + rng.NextDouble() * 0.6)).ToArray();
        var foesInPlay = foes.Select((profile, index) => new ActiveFoe(profile, partyVersusFoe[index],
            inheritedForFoe?.Invoke(index), Delay(profile.Speed) * (0.55 + rng.NextDouble() * 0.55))).ToArray();
        int enemyTurns = 0, knockouts = 0, damageTaken = 0;
        int DamageDealt() => foesInPlay.Sum(foe => foe.Profile.Hp - Math.Max(0, foe.Hp));
        int RemainingHp() => foesInPlay.Sum(foe => Math.Max(0, foe.Hp));

        void HurtAlly(int slot, int damage)
        {
            damageTaken += Math.Min(hp[slot], damage);
            hp[slot] -= damage;
            if (hp[slot] <= 0) knockouts++;
        }

        void EnemyAction(ActiveFoe foe, int nextAlly)
        {
            enemyTurns++;
            int action = foe.ChooseMove(rng);
            foe.Time += Delay(foe.Profile.Speed) * foe.Rate(270) / 100;
            if (action >= 0)
            {
                var move = foe.Profile.Moves[action];
                foe.Mp -= move.PowerCost;
                foe.Time += move.CastTime * 0.30;
                int target = nextAlly;
                if (rng.NextDouble() >= 0.58)
                {
                    do target = rng.Next(party.Length); while (hp[target] <= 0);
                }
                else
                {
                    for (int i = 0; i < hp.Length; i++)
                        if (hp[i] > 0 && foe.Matchups[i].Armor > foe.Matchups[target].Armor) target = i;
                }
                for (int i = 0; i < hp.Length; i++)
                {
                    if (hp[i] <= 0 || (!move.All && i != target) || rng.NextDouble() >= 0.94) continue;
                    int damage = foe.Matchups[i].Incoming[action];
                    if (unites != null && (move.Physical || move.Magical))
                        damage = damage * foe.Rate(move.Magical ? 202 : 200)
                                        * unites.Rate(i, move.Magical ? 203 : 201) / 10000;
                    HurtAlly(i, Vary(damage * (adverse ? 120 : 100) / 100, rng));
                    if (move.Turns > 0 && rng.Next(100) < move.Chance)
                    {
                        statusIds[i] = move.Status;
                        duration[i] = move.Turns;
                    }
                }
            }
            foe.Tick();
        }

        int Hit(ActiveFoe foe, int power, double accuracy)
        {
            if (rng.NextDouble() >= accuracy) return 0;
            int damage = Vary(power * (adverse ? 85 : 100) / 100, rng)
                * (rng.NextDouble() < 0.05 ? 140 : 100) / 100;
            int dealt = Math.Min(foe.Hp, damage);
            foe.Hp -= damage;
            return dealt;
        }

        bool UseUnite(int actor, int status, ActiveFoe focus)
        {
            if (unites == null) return false;
            foreach (var bound in unites.Moves)
            {
                if (!CanUnite(bound, actor, status, hp, mp, statusIds, duration, unites.SkippedTurns)) continue;
                var skill = bound.Skill;
                int Separate(int slot) => focus.Matchups[slot].SpellCost <= mp[slot]
                    ? Math.Max(focus.Matchups[slot].Melee, focus.Matchups[slot].Spell) : focus.Matchups[slot].Melee;
                if (skill.Enemy)
                {
                    int UniteHit(ActiveFoe target) => target.Matchups[actor].UnitePower[skill.Index]
                        * unites.Rate(actor, skill.Physical ? 200 : 202) * target.Rate(skill.Magical ? 203 : 201) / 10000
                        * (skill.Physical && status == 16 ? 65 : 100) / 100;
                    var targets = skill.All ? foesInPlay.Where(foe => foe.Hp > 0).ToArray() : new[] { focus };
                    int expected = targets.Sum(target => Math.Min(target.Hp, UniteHit(target)));
                    bool decisive = focus.Hp > Separate(actor) && focus.Hp * 100 <= UniteHit(focus) * 86;
                    if (!decisive && (expected < Separate(actor) || expected * 100 < bound.Slots.Sum(Separate) *
                        (skill.TargetStatuses.Length == 0 ? 95 : 75))) continue;
                    SpendUnite(bound, actor, mp, unites);
                    double accuracy = skill.Magical ? 0.98 : status == 7 ? party[actor].Accuracy * 0.50 : party[actor].Accuracy;
                    int inflicted = 0;
                    foreach (var target in targets)
                    {
                        int actual = Hit(target, UniteHit(target), accuracy);
                        if (actual == 0) continue;
                        inflicted += actual;
                        if (target.Hp > 0) target.Apply(skill.TargetStatuses, rng);
                    }
                    if (inflicted > 0) unites.Effects[skill.Index]++;
                    unites.Damage[skill.Index] += inflicted;
                    unites.Apply(actor, skill.UserStatuses, rng);
                    return true;
                }

                int recovery = Math.Max(0, -focus.Matchups[actor].UnitePower[skill.Index]);
                int recovered = 0, affected = 0, costlyDebuffs = 0, alive = 0;
                for (int slot = 0; slot < party.Length; slot++)
                {
                    if (hp[slot] <= 0) continue;
                    alive++;
                    if (!skill.All && slot != actor) continue;
                    int missing = party[slot].Hp - hp[slot];
                    recovered += Math.Min(missing, recovery);
                    if (recovery > 0 && missing >= Math.Min(recovery, party[slot].Hp / 4)) affected++;
                    if (duration[slot] > 0)
                        costlyDebuffs += statusIds[slot] is 0 or 6 ? 2 : statusIds[slot] is 47 or 87 ? 1 : 0;
                }
                bool usefulHealing = recovery > 0 && (affected >= 2 && recovered >= 70 ||
                    skill.ClearDebuffs && costlyDebuffs >= 2 && recovered >= 25);
                bool usefulBuff = skill.TargetStatuses.Length > 0 &&
                    skill.TargetStatuses.All(effect => !unites.Statuses(actor).ContainsKey(effect.Id)) &&
                    alive >= 3 && RemainingHp() >= bound.Slots.Sum(Separate) * 2 &&
                    (skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(201)) && foesInPlay.Any(foe => foe.Hp > 0 && foe.Profile.Moves.Any(move => move.Physical)) ||
                     skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(203)) && foesInPlay.Any(foe => foe.Hp > 0 && foe.Profile.Moves.Any(move => move.Magical)) ||
                     skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(202)) ||
                     skill.TargetStatuses.Any(effect => effect.Rates.ContainsKey(200)) && party.Count(member => member.Melee >= member.Spell) >= 2);
                if (!usefulHealing && !usefulBuff) continue;
                SpendUnite(bound, actor, mp, unites);
                if (recovered > 0 || usefulBuff || costlyDebuffs > 0) unites.Effects[skill.Index]++;
                for (int slot = 0; slot < party.Length; slot++)
                {
                    if (hp[slot] <= 0 || !skill.All && slot != actor) continue;
                    hp[slot] = Math.Min(party[slot].Hp, hp[slot] + recovery);
                    if (skill.ClearDebuffs)
                    {
                        if (statusIds[slot] == 47 && duration[slot] > 0) unites.SlowCleared[skill.Index]++;
                        statusIds[slot] = -1;
                        duration[slot] = 0;
                    }
                    unites.Apply(slot, skill.TargetStatuses, rng);
                }
                unites.Apply(actor, skill.UserStatuses, rng);
                return true;
            }
            return false;
        }

        bool UseInherited(int actor, int wounded, int status, ActiveFoe focus)
        {
            var borrowed = focus.Inherited;
            if (borrowed?.Slot != actor || borrowed.Action?.Skill == null) return false;
            var member = focus.Matchups[actor];
            var skill = borrowed.Action.Skill;
            if (!skill.All || skill.Healing)
                return TryInherited(borrowed, actor, wounded, status, member, party, hp, mp, readyAt, ref focus.Hp, rng, adverse);
            if (wounded >= 0 || mp[actor] < skill.Mana || status == 8 && !skill.Physical) return false;

            int Power(ActiveFoe foe) => foe.Inherited?.Action?.Skill?.AbilityId == skill.AbilityId
                ? foe.Inherited.Action.Power * (skill.Physical && status == 16 ? 65 : 100) / 100 : 0;
            bool spell = status != 8 && mp[actor] >= member.SpellCost && member.Spell > member.Melee;
            int ordinary = spell ? member.Spell : member.Melee * (status == 16 ? 65 : 100) / 100;
            int expected = foesInPlay.Where(foe => foe.Hp > 0).Sum(foe => Math.Min(foe.Hp, Power(foe)));
            double delay = Delay(member.Speed);
            if (expected / (delay + skill.Cast * 0.30) <= Math.Min(ordinary, focus.Hp) / (delay + (spell ? member.SpellCast * 0.30 : 0)))
                return false;
            double accuracy = skill.Physical ? status == 7 ? member.Accuracy * 0.50 : member.Accuracy : 0.98;
            foreach (var foe in foesInPlay)
                if (foe.Hp > 0 && Power(foe) > 0) borrowed.Damage += Hit(foe, Power(foe), accuracy);
            borrowed.Casts++;
            mp[actor] -= skill.Mana;
            readyAt[actor] += skill.Cast * 0.30;
            return true;
        }

        while (enemyTurns < 85 * foes.Length)
        {
            ActiveFoe focus = null, nextEnemy = null;
            foreach (var foe in foesInPlay)
            {
                if (foe.Hp <= 0) continue;
                focus ??= foe;
                if (nextEnemy == null || foe.Time < nextEnemy.Time) nextEnemy = foe;
            }
            if (focus == null) return (true, enemyTurns + 1, knockouts, damageTaken, DamageDealt());
            int actor = -1, wounded = -1, dead = -1;
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0) { dead = i; continue; }
                if (actor < 0 || readyAt[i] < readyAt[actor]) actor = i;
                if (hp[i] * 100 < party[i].Hp * 52 &&
                    (wounded < 0 || hp[i] * party[wounded].Hp < hp[wounded] * party[i].Hp)) wounded = i;
            }
            if (actor < 0) break;
            if (nextEnemy.Time <= readyAt[actor]) { EnemyAction(nextEnemy, actor); continue; }

            var member = focus.Matchups[actor];
            int status = duration[actor] > 0 ? statusIds[actor] : -1;
            if (duration[actor] > 0) duration[actor]--;
            readyAt[actor] += Delay(party[actor].Speed) * (status == 47 ? 1.25 : status == 87 ? 1.65 : 1.0)
                * (unites?.Rate(actor, 270) ?? 100) / 100;
            bool owedTurn = unites?.ClaimSkippedTurn(actor) ?? false;
            if (status is 0 or 6) HurtAlly(actor, party[actor].Hp * 15 / 100);
            if (hp[actor] <= 0 || owedTurn || status == 10 && rng.NextDouble() < 0.34)
            {
                unites?.Tick(actor);
                continue;
            }
            if (UseUnite(actor, status, focus)) { unites.Tick(actor); continue; }
            bool urgentRevive = dead >= 0 && supplies.Salts > 0;
            if (!urgentRevive && UseInherited(actor, wounded, status, focus)) { unites?.Tick(actor); continue; }

            if (urgentRevive)
            {
                supplies.Salts--;
                hp[dead] = Math.Max(10, party[dead].Hp / 10);
                readyAt[dead] = readyAt[actor] + 3;
            }
            else if (wounded >= 0 && member.Healing > 0 && mp[actor] >= 5 && status != 8)
            {
                hp[wounded] = Math.Min(party[wounded].Hp, hp[wounded] + member.Healing);
                mp[actor] -= 5;
                readyAt[actor] += 3;
            }
            else if (wounded >= 0 && (supplies.Tonics > 0 || supplies.Brews > 0))
            {
                int missing = party[wounded].Hp - hp[wounded];
                bool useBrew = (missing >= 105 || supplies.Tonics == 0) && supplies.Brews > 0;
                if (useBrew) supplies.Brews--; else supplies.Tonics--;
                hp[wounded] = Math.Min(party[wounded].Hp, hp[wounded] + (useBrew ? 250 : 50));
            }
            else if (member.Spell > member.Melee * 3 / 2 && mp[actor] < member.SpellCost && (supplies.Aether > 0 || supplies.Flasks > 0))
            {
                bool useFlask = supplies.Flasks > 0 && (supplies.Aether == 0 || party[actor].Mp - mp[actor] >= 45);
                if (useFlask) supplies.Flasks--; else supplies.Aether--;
                mp[actor] = Math.Min(party[actor].Mp, mp[actor] + (useFlask ? 60 : 20));
            }
            else
            {
                bool spell = status != 8 && member.Spell > member.Melee && mp[actor] >= member.SpellCost;
                if (spell)
                {
                    mp[actor] -= member.SpellCost;
                    readyAt[actor] += member.SpellCast * 0.30;
                }
                int hit = spell ? member.Spell : member.Melee * (status == 16 ? 65 : 100) / 100;
                if (unites != null) hit = hit * unites.Rate(actor, spell ? 202 : 200) * focus.Rate(spell ? 203 : 201) / 10000;
                Hit(focus, hit, spell ? 0.98 : status == 7 ? member.Accuracy * 0.50 : member.Accuracy);
            }
            unites?.Tick(actor);
        }
        return (false, enemyTurns, knockouts, damageTaken, DamageDealt());
    }
}
