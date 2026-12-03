using System;

internal static partial class CampaignMonteCarlo
{
    internal static void VerifyOptionalBattle()
    {
        Boss Foe(int hp, int speed) => new Boss { Hp = hp, Speed = speed, Moves = new[] { new Move() } };
        Build Fighter(int incoming) => new Build
        {
            Hp = 100, Mp = 10, Speed = 25, Melee = 30, Accuracy = 1,
            Incoming = new[] { incoming }, UnitePower = new[] { 40 },
        };
        var first = Foe(1, 200);
        var second = Foe(1, 200);
        var vulnerable = new[] { new[] { Fighter(40) }, new[] { Fighter(70) } };
        var wipe = FightOptional(new[] { first, second }, vulnerable, new Wallet(), new PackTestRandom(), false, null, null);
        if (wipe.Won || wipe.Rounds != 2 || wipe.Knockouts != 1 || wipe.DamageTaken != 100)
            throw new InvalidOperationException("Optional enemies must both act against the same party HP and use their own incoming damage");

        var oldRng = new Random(716);
        var packRng = new Random(716);
        var lone = Fight(first, vulnerable[0], new Wallet(), 0, oldRng, false);
        var delegated = FightOptional(new[] { first }, new[] { vulnerable[0] }, new Wallet(), packRng, false, null, null);
        if (lone != delegated || oldRng.Next() != packRng.Next())
            throw new InvalidOperationException("Single-enemy optional fights must preserve the original result and RNG calls");

        var group = new[] { Foe(75, 0), Foe(106, 0) };
        var matchups = new[] { new[] { Fighter(1) }, new[] { Fighter(1) } };
        var inherited = new InheritedSkill { AbilityId = 6, All = true, Mana = 5 };
        var instances = new[]
        {
            new InheritedBattle { Slot = 0, Action = new InheritedAction { Skill = inherited, Power = 100 } },
            new InheritedBattle { Slot = 0, Action = new InheritedAction { Skill = inherited, Power = 120 } },
        };
        var vitals = new BattleVitals { Hp = new[] { 100 }, Mp = new[] { 10 } };
        var area = FightOptional(group, matchups, new Wallet(), new PackTestRandom(), false, null, i => instances[i], vitals);
        if (!area.Won || area.DamageDealt != 181 || instances[0].Casts != 1 || instances[1].Casts != 0 || instances[0].Damage != 181 || vitals.Mp[0] != 5)
            throw new InvalidOperationException("Inherited area moves must hit both native profiles for one cast and charge");

        var useCount = new int[1];
        var unite = new Unite { Index = 0, Enemy = true, All = true, Cost = 3 };
        var unites = new UniteBattle(new[] { new BoundUnite(unite, new[] { 0, 1 }) }, useCount, 2);
        var pair = new[] { new[] { Fighter(1), Fighter(1) }, new[] { Fighter(1), Fighter(1) } };
        var team = FightOptional(new[] { Foe(35, 0), Foe(35, 0) }, pair, new Wallet(), new PackTestRandom(), false, unites, null);
        if (!team.Won || team.DamageDealt != 70 || useCount[0] != 1 || unites.Damage[0] != 70 || unites.Effects[0] != 1)
            throw new InvalidOperationException("Area Unites must damage all living targets for one shared action");
    }

    private sealed class PackTestRandom : Random
    {
        public override double NextDouble() => 0.49;
        public override int Next(int maxValue) => maxValue / 2;
    }
}
