using System;
using System.Linq;

internal static partial class CampaignMonteCarlo
{
    private sealed class FinaleTelemetry
    {
        public bool BuriedNames, LastSilence;

        public void Record(int ability)
        {
            if (ability == 1988) BuriedNames = true;
            if (ability == 1989) LastSilence = true;
        }
    }

    private static int ChooseCastleAction(Boss boss, int hp, int mp, bool[] used, Random rng)
    {
        int highestPriority = -1, weight = 0;
        bool Eligible(int index)
        {
            var move = boss.Moves[index];
            if (move.PowerCost > mp || move.Once && used[index] || hp * 100 > boss.Hp * move.MaxHpPercent)
                return false;
            if (move.AfterAbility < 0)
                return true;
            int prerequisite = Array.FindIndex(boss.Moves, candidate => candidate.Ability == move.AfterAbility);
            return prerequisite >= 0 && used[prerequisite];
        }

        for (int i = 0; i < boss.Moves.Length; i++)
        {
            var move = boss.Moves[i];
            if (move.Priority < highestPriority || !Eligible(i))
                continue;
            if (move.Priority > highestPriority)
            {
                highestPriority = move.Priority;
                weight = 0;
            }
            weight += move.Weight;
        }
        if (weight == 0)
            return 0;
        int draw = rng.Next(weight);
        for (int i = 0; i < boss.Moves.Length; i++)
        {
            var move = boss.Moves[i];
            if (move.Priority != highestPriority || !Eligible(i))
                continue;
            draw -= move.Weight;
            if (draw < 0)
                return i;
        }
        throw new InvalidOperationException("No eligible castle action for the priority roll");
    }

    internal static void VerifyFinalePhases(Boss boss)
    {
        int first = Array.FindIndex(boss.Moves, move => move.Ability == 1988);
        int second = Array.FindIndex(boss.Moves, move => move.Ability == 1989);
        if (first < 0 || second < 0 || !boss.UseAuthoredActions || !boss.Moves[first].All || !boss.Moves[second].All ||
            boss.Moves[first].MaxHpPercent != 67 || boss.Moves[second].MaxHpPercent != 32 ||
            boss.Moves[first].CastTime != 28 || boss.Moves[second].CastTime != 36)
            throw new InvalidOperationException("The final boss is missing an advertised phase");
        var used = new bool[boss.Moves.Length];
        var rng = new Random(1024);
        int Choose(int percent) => ChooseCastleAction(boss, boss.Hp * percent / 100, boss.Mp, used, rng);
        int opening = Choose(100);
        if (opening == first || opening == second || Choose(20) != first)
            throw new InvalidOperationException("Only The Buried Names can start the phase sequence");
        used[first] = true;
        if (Choose(20) != second || Choose(40) == first || Choose(40) == second)
            throw new InvalidOperationException("The Last Silence requires the first phase and its own HP gate");
        used[second] = true;
        if (Enumerable.Range(0, 8).Select(_ => Choose(20)).Any(move => move == first || move == second))
            throw new InvalidOperationException("The final boss repeated a one-time phase");
        Console.WriteLine("PASS published finale move data and simulator phase order, HP gates, cast cues and once-only use");
    }
}
