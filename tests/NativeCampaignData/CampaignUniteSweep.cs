using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class CampaignMonteCarlo
{
    internal sealed class Unite
    {
        public int Index, Cost;
        public string Name, Flag;
        public int[] Jobs;
        public bool Enemy, All, Physical, Magical, ClearDebuffs;
        public int RequiredOuter = -1, RequiredInner = -1, RequiredActivity = -1;
        public UniteEffect[] TargetStatuses = Array.Empty<UniteEffect>();
        public UniteEffect[] UserStatuses = Array.Empty<UniteEffect>();

        public bool PartyOnly;

        public bool Available(int outer, int inner, int activities) => PartyOnly ||
            ((RequiredOuter < 0 || (outer & (1 << RequiredOuter)) != 0) &&
            (RequiredInner < 0 || (inner & (1 << RequiredInner)) != 0) &&
            (RequiredActivity < 0 || (activities & (1 << RequiredActivity)) != 0));
    }

    internal sealed class UniteEffect
    {
        public int Id, Chance, Turns;
        public Dictionary<int, int> Rates;
    }

    private sealed class BoundUnite
    {
        public Unite Skill { get; }
        public int[] Slots { get; }

        public BoundUnite(Unite skill, int[] slots)
        {
            Skill = skill;
            Slots = slots;
        }
    }

    private static BoundUnite[] BindUnites(Unite[] catalog, int[] activeParty, int angelSlot = -1)
    {
        int[] named = activeParty.Select((job, index) => index == angelSlot ? -1 : job).ToArray();
        return catalog.Where(skill => skill.Jobs.All(named.Contains))
            .Select(skill => new BoundUnite(skill, skill.Jobs.Select(job => Array.IndexOf(named, job)).ToArray()))
            .ToArray();
    }

    private static BoundUnite[] AvailableUnites(BoundUnite[] bound, int outer, int inner, int activities) =>
        bound.Length == 0 ? bound : bound.Where(item => item.Skill.Available(outer, inner, activities)).ToArray();

    private sealed class UniteBattle
    {
        public BoundUnite[] Moves { get; }
        public int[] Uses { get; }
        public int[] SkippedTurns { get; }
        public int[] Effects { get; }
        public int[] SlowCleared { get; }
        public int[] Damage { get; }
        public int PartnerTurnsSkipped { get; private set; }
        private readonly Dictionary<int, (UniteEffect Effect, int Left)>[] statuses;

        public UniteBattle(BoundUnite[] moves, int[] uses, int size = 3, int[] effects = null, int[] slowCleared = null, int[] damage = null)
        {
            Moves = moves;
            Uses = uses;
            Effects = effects ?? new int[uses.Length];
            SlowCleared = slowCleared ?? new int[uses.Length];
            Damage = damage ?? new int[uses.Length];
            SkippedTurns = new int[size];
            statuses = Enumerable.Range(0, size + 1)
                .Select(_ => new Dictionary<int, (UniteEffect, int)>()).ToArray();
        }

        // The final status collection is the enemy. An owed party turn still ticks statuses.
        public Dictionary<int, (UniteEffect Effect, int Left)> Statuses(int battler) =>
            statuses[battler < 0 ? statuses.Length - 1 : battler];

        public void Tick(int battler)
        {
            var active = Statuses(battler);
            foreach (var id in active.Keys.ToArray())
            {
                var (effect, left) = active[id];
                if (left <= 1)
                    active.Remove(id);
                else
                    active[id] = (effect, left - 1);
            }
        }

        public bool ClaimSkippedTurn(int battler)
        {
            if (SkippedTurns[battler] == 0)
                return false;
            SkippedTurns[battler]--;
            PartnerTurnsSkipped++;
            return true;
        }

        public int Rate(int battler, int tag)
        {
            int rate = 100;
            foreach (var (effect, _) in Statuses(battler).Values)
                if (effect.Rates.TryGetValue(tag, out int effectRate))
                    rate = rate * effectRate / 100;
            return rate;
        }

        public void Apply(int battler, UniteEffect[] effects, Random rng)
        {
            var active = Statuses(battler);
            foreach (var effect in effects)
                if (effect.Chance == 100 || rng.Next(100) < effect.Chance)
                    active[effect.Id] = (effect, effect.Turns);
        }
    }

    private static bool CanUnite(BoundUnite bound, int actor, int actorStatus, int[] hp, int[] mp,
        int[] statuses, int[] duration, int[] owedTurns = null)
    {
        if (Array.IndexOf(bound.Slots, actor) < 0)
            return false;
        foreach (var slot in bound.Slots)
        {
            int status = slot == actor ? actorStatus : duration[slot] > 0 ? statuses[slot] : -1;
            if (hp[slot] <= 0 || mp[slot] < bound.Skill.Cost || (owedTurns != null && owedTurns[slot] > 0) ||
                (status == 8 && bound.Skill.Magical) || status == 9 || status == 10 || status == 11 || status == 48)
                return false;
        }
        return true;
    }

    private static void SpendUnite(BoundUnite bound, int actor, int[] mp, UniteBattle battle)
    {
        foreach (var slot in bound.Slots)
        {
            mp[slot] -= bound.Skill.Cost;
            if (slot != actor)
                battle.SkippedTurns[slot]++;
        }
        battle.Uses[bound.Skill.Index]++;
    }
}
