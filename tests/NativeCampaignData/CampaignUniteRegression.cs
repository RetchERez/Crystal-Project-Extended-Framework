using System;
using System.Linq;

internal static partial class CampaignMonteCarlo
{
    // Run before the exhaustive sweep, including when only native data is being checked.
    internal static void ValidateUniteModel()
    {
        var battle = new UniteBattle(new[] { new BoundUnite(
            new Unite { Index = 0, Cost = 8, Magical = true, Jobs = new[] { 9, 4 }, Name = "Test Duo" },
            new[] { 0, 1 }) }, new[] { 0 });
        var hp = new[] { 120, 100, 96 };
        var mp = new[] { 14, 8, 2 };
        var statuses = new[] { -1, 47, -1 };
        var duration = new[] { 0, 2, 0 };
        var times = new[] { 21.0, 15.0, 18.0 };
        var bound = battle.Moves[0];
        if (!CanUnite(bound, 0, -1, hp, mp, statuses, duration))
            throw new InvalidOperationException("An alive partner with sufficient MP can spend their next ordinary turn under Slow");
        if (CanUnite(bound, 2, -1, hp, mp, statuses, duration))
            throw new InvalidOperationException("An unnamed combatant cannot initiate a Unite");
        hp[1] = 0;
        if (CanUnite(bound, 0, -1, hp, mp, statuses, duration))
            throw new InvalidOperationException("A knocked out partner must block the entire Unite");
        hp[1] = 100;
        mp[1]--;
        if (CanUnite(bound, 0, -1, hp, mp, statuses, duration))
            throw new InvalidOperationException("An underfunded partner must block the entire Unite");
        mp[1]++;
        statuses[1] = 8;
        if (CanUnite(bound, 0, -1, hp, mp, statuses, duration))
            throw new InvalidOperationException("A silenced partner must block the entire Unite");
        statuses[1] = 47;
        SpendUnite(bound, 0, mp, battle);
        if (!mp.SequenceEqual(new[] { 6, 0, 2 }) || !battle.SkippedTurns.SequenceEqual(new[] { 0, 1, 0 }))
            throw new InvalidOperationException("Every named participant must pay exactly eight MP and one turn");
        if (!times.SequenceEqual(new[] { 21.0, 15.0, 18.0 }) || battle.Uses[0] != 1)
            throw new InvalidOperationException("An owed turn must stay on the timeline and be skipped only when it comes up");
        if (CanUnite(bound, 0, -1, hp, new[] { 14, 8, 2 }, statuses, duration, battle.SkippedTurns))
            throw new InvalidOperationException("A participant cannot promise a normal turn already owed to another Unite");
        if (battle.ClaimSkippedTurn(0) || !battle.ClaimSkippedTurn(1) || battle.ClaimSkippedTurn(1))
            throw new InvalidOperationException("Only the partner must miss exactly one scheduled action");
        bound.Skill.Magical = false;
        statuses[1] = 8;
        if (!CanUnite(bound, 0, -1, hp, new[] { 14, 8, 2 }, statuses, duration))
            throw new InvalidOperationException("Silence must not prohibit an otherwise valid physical Unite");
        var duo = new Unite { Index = 0, Jobs = new[] { 9, 4 }, PartyOnly = true };
        var trio = new Unite { Index = 1, Jobs = new[] { 12, 5, 7 }, PartyOnly = true };
        var legacy = new Unite { Index = 2, Jobs = new[] { 9, 4 }, RequiredOuter = 7 };
        var catalog = new[] { duo, trio, legacy };
        var firstFight = AvailableUnites(BindUnites(catalog, new[] { 9, 12, 4, 7 }), 0, 0, 0);
        if (firstFight.Length != 1 || firstFight[0].Skill != duo ||
            !firstFight[0].Slots.SequenceEqual(new[] { 0, 2 }))
            throw new InvalidOperationException("Two named active heroes must have their duo immediately, with no stored lesson");
        var switched = AvailableUnites(BindUnites(catalog, new[] { 9, 12, 5, 7 }), 0, 0, 0);
        if (switched.Length != 1 || switched[0].Skill != trio)
            throw new InvalidOperationException("Moving a named hero to reserve must remove the duo and enable the completed trio");
        var switchedBack = AvailableUnites(BindUnites(catalog, new[] { 4, 12, 5, 9 }), 128, 0, 0);
        if (!switchedBack.Select(item => item.Skill).SequenceEqual(new[] { duo, legacy }))
            throw new InvalidOperationException("A returning partner restores their duo; only the RC7 fixture checks the old story flag");
        Console.WriteLine("PASS modeled immediate active-party Unites, lineup changes, MP and owed turns");
    }
}
