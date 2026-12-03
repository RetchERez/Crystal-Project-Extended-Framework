using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

internal static class NativeShopChecks
{
    internal static void Run(Assembly game, object party, List<object> shops)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        Type T(string name) => game.GetType("Sang." + name, true);
        FieldInfo F(Type type, string name) => type.GetField(name, flags);
        object R(object owner, string name) => F(owner.GetType(), name).GetValue(owner);
        void W(object owner, string name, object value) => F(owner.GetType(), name).SetValue(owner, value);
        object Call(object owner, string name, params object[] args) => owner.GetType().GetMethods(flags)
            .Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(owner, args);
        int Tag(object condition) => Convert.ToInt32(condition.GetType().GetProperty("ConditionType", flags).GetValue(condition));
        int Level(object condition)
        {
            if (Tag(condition) == 12) return Convert.ToInt32(R(R(condition, "Data"), "Count"));
            if (Tag(condition) != 2) return 1;
            var data = R(condition, "Data");
            Check(Convert.ToInt32(R(data, "Op")) == 0 && !(bool)R(condition, "IsNegation"), "Shop gate must be positive native AND");
            return Math.Max(Level(R(data, "LHS")), Level(R(data, "RHS")));
        }
        IEnumerable<string> RegionalFlags(object condition)
        {
            if (Tag(condition) == 3)
            {
                var data = R(condition, "Data");
                var key = (string)R(data, "VariableKey");
                Check(Convert.ToInt32(R(data, "Scope")) == 2 && !(bool)R(condition, "IsNegation") &&
                      key.StartsWith("THS_BOSS_", StringComparison.Ordinal), "Shop uses a nonlocal or non-victory flag");
                yield return key;
            }
            else if (Tag(condition) == 2)
            {
                foreach (var side in new[] { "LHS", "RHS" })
                    foreach (var key in RegionalFlags(R(R(condition, "Data"), side))) yield return key;
            }
        }
        void Check(bool pass, string why) { if (!pass) throw new InvalidOperationException(why); }
        var previousBank = R(party, "HSRosterMembers"); var previousRecruited = R(party, "HSRecruited");
        var bank = Array.CreateInstance(T("Battle.BattlerMember"), 25);
        var recruited = new bool[25]; recruited[24] = true;
        foreach (var i in Enumerable.Range(0, 25))
        {
            var member = FormatterServices.GetUninitializedObject(T("Battle.BattlerMember"));
            var levels = FormatterServices.GetUninitializedObject(T("PartyData.LevelsCollection"));
            W(levels, "Level", 1); W(member, "Levels", levels); W(member, "IsPresent", false);
            bank.SetValue(member, i);
        }
        try
        {
            W(party, "HSRosterMembers", bank); W(party, "HSRecruited", recruited);
            var evaluate = T("Field.ConditionEvaluator").GetMethod("EvaluateCondition", flags);
            var common = shops.Select(shop => ((Array)R(shop, "Stock")).Cast<object>().ToArray()).Where(rows => rows.Length == 82).ToArray();
            Check(common.Length >= 7, "Practical town merchants must share the complete catalog");
            string Key(object row) => R(row, "LootType") + ":" + R(row, "LootValue");
            int Gate(object row) => Level(R(row, "Condition"));
            var keys = common[0].Select(Key).ToArray();
            Check(keys.Distinct().Count() == 82 && common.All(rows => rows.Select(Key).SequenceEqual(keys)),
                  "Town catalog contains duplicates or region-specific missing stock");
            var variables = R(party, "EntityVariables");
            var allFlags = common.SelectMany(rows => rows).SelectMany(row => RegionalFlags(R(row, "Condition"))).Distinct().ToArray();
            bool regional = allFlags.Length > 0;
            var previousFlags = allFlags.ToDictionary(key => key, key => (bool)Call(variables, "GetGlobalFlag", key));
            void Flag(string key, bool value) => Call(variables, "SetGlobalFlag", key, value);
            try
            {
                foreach (var rows in shops.Select(shop => ((Array)R(shop, "Stock")).Cast<object>().ToArray()))
                {
                    var localFlags = rows.SelectMany(row => RegionalFlags(R(row, "Condition"))).Distinct().ToArray();
                    Check(!regional || localFlags.Length == 1, "A merchant must use precisely its own first-demon flag");
                    int basicCount = rows.Count(row => !RegionalFlags(R(row, "Condition")).Any());
                    foreach (var boundary in new[] { (1,23), (4,23), (5,43), (7,43), (8,44), (10,44), (11,63), (14,63), (15,82), (99,82) })
                    {
                        W(R(bank.GetValue(24), "Levels"), "Level", boundary.Item1);
                        Check((int)Call(party, "HSGetShopLevel") == boundary.Item1, "Benched protagonist lost shop progression");
                        int Available() => rows.Count(row => (bool)evaluate.Invoke(null, new[] { R(row, "Condition"), null }));
                        foreach (var key in allFlags) Flag(key, false);
                        if (regional)
                        {
                            Check(Available() == basicCount, "High level bypassed the local first victory");
                            foreach (var key in allFlags.Where(key => key != localFlags[0])) Flag(key, true);
                            Check(Available() == basicCount, "A different region unlocked this merchant");
                            Flag(localFlags[0], true);
                        }
                        int expected = rows.Length == 82 ? boundary.Item2 : rows.Count(row => Gate(row) <= boundary.Item1);
                        Check(Available() == expected, "Native stock unlock boundary is wrong at level " + boundary.Item1);
                        if (regional)
                        {
                            Flag(localFlags[0], false);
                            Check(Available() == basicCount, "Same spawned inventory did not reevaluate its victory flag");
                        }
                    }
                }
            }
            finally { foreach (var pair in previousFlags) Flag(pair.Key, pair.Value); }
            W(R(bank.GetValue(24), "Levels"), "Level", 1);
            W(R(bank.GetValue(0), "Levels"), "Level", 99);
            Check((int)Call(party, "HSGetShopLevel") == 1, "Unrecruited character inflated stock");
            recruited[0] = true;
            Check((int)Call(party, "HSGetShopLevel") == 99, "Benched recruited companion lost earned stock");
            Console.WriteLine("PASS native shared shops at all ten level boundaries, benched progression and unrecruited exclusion");

            var comparerType = T("Common.ListHelper").GetNestedType("ShopStockTypeLevelComparer", flags);
            var comparer = FormatterServices.GetUninitializedObject(comparerType);
            var ordered = common[0].ToList();
            ordered.Reverse();
            ordered.Sort((left, right) => (int)Call(comparer, "Compare", left, right));
            Check(Gate(ordered[0]) == 15 && Gate(ordered.Last()) == 1, "Native UI sort did not put best tiers first");
            for (int i = 1; i < ordered.Count; i++)
                Check(Gate(ordered[i-1]) >= Gate(ordered[i]), "Native UI sort moved a weaker tier above a stronger one");
            var orderedItems = ordered.Where(row => Convert.ToInt32(R(row, "LootType")) == 1).ToArray();
            Check(Gate(orderedItems[0]) == 8 && Gate(orderedItems.Last()) == 1,
                  "Native UI sort must keep advanced consumables above basic provisions under regional AND gates");
            Check(shops.Where(shop => ((Array)R(shop, "Stock")).Length != 82).All(shop =>
                ((Array)R(shop, "Stock")).Cast<object>().All(row => keys.Contains(Key(row)))),
                "Gaia specialty shop differs from matching town stock");
            Console.WriteLine("PASS native strongest-first shop comparer, advanced consumables and matching Gaia specialty catalogs");
            if (regional) Console.WriteLine("PASS native local first-demon AND company-level gates, wrong-region rejection and same-spawn flag rechecks");
        }
        finally { W(party, "HSRosterMembers", previousBank); W(party, "HSRecruited", previousRecruited); }
    }
}
