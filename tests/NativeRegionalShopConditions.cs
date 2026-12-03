// Headless proof of actual native stock-condition evaluation and UI comparison.
// Synthetic catalog fixture uses the production authoring code. Never calls Main.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

class NativeRegionalShopConditions
{
    static void Main(string[] args)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var directory = Path.GetDirectoryName(Path.GetFullPath(args[0]));
        AppDomain.CurrentDomain.AssemblyResolve += (_, request) =>
            Assembly.LoadFrom(Path.Combine(directory, new AssemblyName(request.Name).Name + ".dll"));
        var game = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        Type T(string name) => game.GetType("Sang." + name, true);
        object R(object row, string field) => row.GetType().GetField(field, flags).GetValue(row);
        void W(object row, string field, object value) => row.GetType().GetField(field, flags).SetValue(row, value);
        object Blank(Type type) => FormatterServices.GetUninitializedObject(type);
        var json = Assembly.LoadFrom(Path.Combine(directory, "Newtonsoft.Json.dll")).GetType("Newtonsoft.Json.JsonConvert");
        var deserialize = json.GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) });
        var source = File.ReadAllText(args[1]);
        object Parse(Type type) => deserialize.Invoke(null, new object[] { source, type });
        var mod = Parse(T("SangData.SangMod"));
        var manager = Blank(T("SangData.SangDataManager"));
        foreach (var table in new[] { "Items", "Equipment" })
        {
            var rows = (Array)R(mod, table);
            var dense = Array.CreateInstance(rows.GetType().GetElementType(), rows.Cast<object>().Max(row => (int)R(row, "ID")) + 1);
            foreach (var row in rows) dense.SetValue(row, (int)R(row, "ID"));
            W(manager, table, dense);
        }
        var party = Blank(T("PartyData.Party"));
        W(party, "EntityVariables", Activator.CreateInstance(T("PartyData.EntityVariableCollection"), true));
        var mods = Blank(T("PartyData.ModsCollection"));
        var list = Activator.CreateInstance(mods.GetType().GetField("_mods", flags).FieldType);
        list.GetType().GetMethod("Add").Invoke(list, new[] { Parse(T("SangData.SangModHeader")) });
        W(mods, "_mods", list); W(party, "Mods", mods);
        T("SangServices").GetField("Party", flags).SetValue(null, party);
        T("SangServices").GetField("FieldState", flags).SetValue(null, Blank(T("Field.FieldState")));
        T("SangServices").GetField("SangDataManager", flags).SetValue(null, manager);
        T("Common.ListHelper").GetMethod("Initialize", flags).Invoke(null, null);
        var shops = ((Array)R(mod, "Entities")).Cast<object>().Select(row =>
            R(((Array)R(((Array)R(R(row, "NpcData"), "Pages")).GetValue(0), "Actions")).GetValue(0), "Data")).ToList();
        NativeShopChecks.Run(game, party, shops);
        Console.WriteLine("PASS production regional catalogs on native condition evaluator and comparer; no game entrypoint launched");
    }
}
