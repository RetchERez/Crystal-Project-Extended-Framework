using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Web.Script.Serialization;

public sealed class FakeGame
{
    public int Exits;
    public int ExitThread;
    public void Exit() { Exits++; ExitThread = Thread.CurrentThread.ManagedThreadId; }
}

internal static class NativeBridgeHarness
{
    const string Stock = "4b3887af-245f-4bee-8356-33c0ec6e3e3a";
    const string HS = "c9ae41e4-b58e-4979-a186-5e6bf667e4ac";
    const string Addon = "f6b014b7-086e-4ea3-9436-83f622330202";
    const string Notice = "779423f9-8781-480d-9d0a-5faf6812d047";
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static Assembly game;
    static Type bridge;
    static Type T(string name) { return game.GetType("Sang." + name, true); }
    static FieldInfo F(Type type, string name)
    {
        for (; type != null; type = type.BaseType)
        {
            var field = type.GetField(name, Flags | BindingFlags.DeclaredOnly);
            if (field != null) return field;
        }
        throw new MissingFieldException(name);
    }
    static object Read(object owner, string name) { return F(owner.GetType(), name).GetValue(owner); }
    static void Write(object owner, string name, object value) { F(owner.GetType(), name).SetValue(owner, value); }
    static object Call(Type type, object owner, string name, params object[] args)
    { return type.GetMethods(Flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(owner, args); }
    static object B(string name, params object[] args) { return Call(bridge, null, name, args); }
    static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    static object Bare(Type type) { return FormatterServices.GetUninitializedObject(type); }
    static IList Headers() { return (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(T("SangData.SangModHeader"))); }
    static object Header(string id, string title)
    {
        object header = Activator.CreateInstance(T("SangData.SangModHeader"));
        Write(header, "ID", id); Write(header, "Title", title); Write(header, "Version", "1.0");
        return header;
    }
    static object Row(object header)
    {
        object row = Bare(T("Window.Title.MenuItemMod"));
        Call(row.GetType(), row, "SetMod", header);
        object wrapper = Bare(T("Window.Shared.MenuItemFlashable"));
        Write(wrapper, "_menuItem", row);
        return wrapper;
    }
    static object Checkbox(object wrapper) { return Read(wrapper, "_menuItem"); }
    static string Id(object header) { return (string)Read(header, "ID"); }
    static bool On(object wrapper) { var row = Checkbox(wrapper); return (bool)Call(row.GetType(), row, "GetIsOn"); }
    static void Set(object wrapper, bool on) { var row = Checkbox(wrapper); Call(row.GetType(), row, "Set", on, on ? 1 : 0, false); }
    static int Main(string[] args)
    {
        try
        {
            string root = Path.GetFullPath(args[1]);
            AppDomain.CurrentDomain.AssemblyResolve += (sender, request) => {
                string name = new AssemblyName(request.Name).Name + ".dll";
                string path = Path.Combine(root, name);
                if (!File.Exists(path)) path = Path.Combine(args[2], name);
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
            game = Assembly.LoadFrom(args[0]);
            bridge = Assembly.LoadFrom(Path.Combine(root, "ExtendedFramework.Runtime.dll"))
                .GetType("ExtendedFramework.Runtime.NativeMenuBridge", false);
            Check(bridge != null, "Native menu bridge is not implemented");
            B("Initialize", game, root);
            Type manager = T("SangData.ModManager");
            Call(manager, null, "Initialize");
            F(manager, "_modDirs").SetValue(null, new List<string>());
            F(T("Utility.SteamManager"), "_workshopFiles").SetValue(null, new List<string>());
            if (args[3] == "installed")
            {
                // Read-only audit of a prepared private runtime. Do not invoke Apply, Exit, an entrypoint, or any save operation.
                F(manager, "_modDirs").SetValue(null, new List<string> { Path.Combine(root, "Content", "Mods") });
                IList available = (IList)Call(manager, null, "LoadAllHeaders");
                var config = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(
                    File.ReadAllText(Path.Combine(root, "framework-catalog.json")));
                var packageIds = ((IEnumerable)config["packages"]).Cast<Dictionary<string, object>>()
                    .Select(record => (string)record["id"]).ToArray();
                var activeIds = new HashSet<string>(((IEnumerable)config["currentMods"]).Cast<string>(), StringComparer.Ordinal);
                activeIds.Add((string)config["currentCampaign"]);
                foreach (string id in packageIds) Check(available.Cast<object>().Count(header => Id(header) == id) == 1, "Missing or duplicate installed catalog header");
                object actualWindow = Bare(T("Window.Title.WindowModSelect"));
                object actualMenu = Bare(T("Window.Menu"));
                IList actualItems = (IList)Activator.CreateInstance(F(actualMenu.GetType(), "Items").FieldType);
                Write(actualMenu, "Items", actualItems); Write(actualWindow, "Menu", actualMenu);
                Write(actualWindow, "_selectedMods", Headers());
                foreach (object header in available) actualItems.Add(Row(header));
                B("ApplySelection", actualWindow);
                foreach (object wrapper in actualItems)
                {
                    string id = Id(Call(Checkbox(wrapper).GetType(), Checkbox(wrapper), "GetMod"));
                    if (packageIds.Contains(id)) Check(On(wrapper) == activeIds.Contains(id), "Installed active checkbox mismatch");
                }
                var paths = (IDictionary)F(manager, "_modPaths").GetValue(null);
                foreach (string id in activeIds)
                    if (id != Stock && packageIds.Contains(id) &&
                        ((IEnumerable)config["packages"]).Cast<Dictionary<string, object>>().Any(p => (string)p["id"] == id && (string)p["kind"] == "campaign"))
                        Check(!((string)paths[id]).Contains("Native Catalog"), "Active campaign was replaced by a synthetic notice");
                Console.WriteLine("PASS installed runtime catalog, native headers and active checkboxes; no game entrypoint, data apply or save access");
                return 0;
            }
            IList real = Headers(); object actualHS = Header(HS, "Real authored Hollow Star");
            if (args[3] != "notices-stock") real.Add(actualHS);
            if (args[3] == "notices" || args[3] == "notices-stock") real.Add(Header(Notice, "Hollow Star Workshop notice"));
            F(manager, "_modHeaders").SetValue(null, real);
            string realPath = Path.Combine(root, "real-hollowstar.json");
            ((IDictionary)F(manager, "_modPaths").GetValue(null))[HS] = realPath;
            IList headers = (IList)Call(manager, null, "LoadAllHeaders");
            Check(headers.Count == 3, "Native header return did not include catalog headers");
            if (args[3] != "notices-stock")
            {
                Check(ReferenceEquals(headers.Cast<object>().Single(h => Id(h) == HS), actualHS), "Real HS header replaced");
                Check((string)((IDictionary)F(manager, "_modPaths").GetValue(null))[HS] == realPath, "Real HS path replaced");
            }
            object window = Bare(T("Window.Title.WindowModSelect"));
            object menu = Bare(T("Window.Menu"));
            IList items = (IList)Activator.CreateInstance(F(menu.GetType(), "Items").FieldType);
            Write(menu, "Items", items); Write(window, "Menu", menu);
            Write(window, "_selectedMods", Headers());
            Write(window, "_menuItemApply", Bare(T("Window.Shared.MenuItemText")));
            foreach (object header in headers) items.Add(Row(header));
            var rows = items.Cast<object>().ToDictionary(r => Id(Call(Checkbox(r).GetType(), Checkbox(r), "GetMod")));
            string mode = args[3];
            if (mode == "foreign-save" || mode == "matching-save" || mode == "stock-save" || mode == "stock-matching")
            {
                object load = Bare(T("Window.Title.WindowLoad"));
                object loadMenu = Bare(T("Window.Menu"));
                IList slots = (IList)Activator.CreateInstance(F(loadMenu.GetType(), "Items").FieldType);
                Write(loadMenu, "Items", slots); Write(load, "Menu", loadMenu);
                object saved = Bare(T("PartyData.SaveDataHeader"));
                IList savedMods = Headers();
                if (mode != "foreign-save" && mode != "stock-matching") savedMods.Add(actualHS);
                Write(saved, "Mods", savedMods);
                object slot = Bare(T("Window.Shared.MenuItemSaveSlot")); Write(slot, "_saveDataHeader", saved);
                object slotWrapper = Bare(T("Window.Shared.MenuItemFlashable")); Write(slotWrapper, "_menuItem", slot);
                slots.Add(slotWrapper);
                if (mode == "matching-save" || mode == "stock-matching")
                {
                    B("ValidateSaveLoad", load);
                    Check(ReferenceEquals(Read(saved, "Mods"), savedMods) && savedMods.Count == (mode == "stock-matching" ? 0 : 1), "Matching save header changed");
                    Console.WriteLine("PASS matching save accepted"); return 0;
                }
                try { Call(load.GetType(), load, "AsyncLoad"); throw new Exception("Foreign save reached native loading"); }
                catch (TargetInvocationException error)
                {
                    Check(error.InnerException is InvalidOperationException && error.InnerException.Message.Contains("campaign"), "Foreign save rejection was too late");
                }
                Check(ReferenceEquals(Read(saved, "Mods"), savedMods) && savedMods.Count == (mode == "stock-save" ? 1 : 0), "Foreign save header changed");
                Console.WriteLine("PASS foreign save rejected"); return 0;
            }
            if (mode == "saved" || mode == "saved-same") Write(window, "_saveDataHeader", Bare(T("Window.Shared.MenuItemSaveSlot")));
            if (mode == "saved-same") Set(rows[HS], true);
            B("ApplySelection", window);
            if (mode == "notices" || mode == "notices-stock")
            {
                Check(!headers.Cast<object>().Any(h => Id(h) == Notice), "Workshop notice created a duplicate campaign choice");
                Check(headers.Cast<object>().Count(h => Id(h) == HS) == 1, "Real campaign choice missing or duplicated");
                Console.WriteLine("PASS notice cleanup"); return 0;
            }
            if (mode == "saved-same")
            {
                Check(!(bool)B("TrySwitch", window), "Unchanged saved editor requested a switch");
                B("RefreshSelectedMods", window);
                IList selected = (IList)Read(window, "_selectedMods");
                Check(selected.Count == 1 && ReferenceEquals(selected[0], actualHS), "Unchanged saved header selection changed");
                Console.WriteLine("PASS unchanged saved editor"); return 0;
            }
            if (mode == "headers")
            {
                Check(On(rows[HS]) && On(rows[Addon]) && !On(rows[Stock]), "Framework active checkboxes incorrect");
                Check((string)Read(actualHS, "Title") == "Real authored Hollow Star", "Authored title changed");
                Console.WriteLine("PASS headers and checkboxes"); return 0;
            }
            if (mode == "same")
            {
                Check(!(bool)B("TrySwitch", window), "Same loadout requested switch");
                B("RefreshSelectedMods", window);
                IList selected = (IList)Read(window, "_selectedMods");
                Check(selected.Count == 1 && ReferenceEquals(selected[0], actualHS), "Synthetic headers entered native data apply");
                Console.WriteLine("PASS same loadout"); return 0;
            }
            if (mode == "automatic")
            {
                Write(window, "HSAutomaticCampaign", true);
                Set(rows[Addon], false);
                Check(!(bool)B("TrySwitch", window), "Automatic HS load removed framework addon");
                Console.WriteLine("PASS automatic campaign"); return 0;
            }
            if (mode == "saved")
            {
                Set(rows[Stock], true);
                try { B("TrySwitch", window); throw new Exception("Saved editor allowed profile switch"); }
                catch (TargetInvocationException error) { Check(error.InnerException is InvalidOperationException, "Wrong saved editor error"); }
                Console.WriteLine("PASS saved editor rejected"); return 0;
            }
            if (mode == "unknown")
            {
                Set(rows[HS], true);
                object unknown = Row(Header("00000000-0000-0000-0000-000000000099", "Unknown"));
                Set(unknown, true); items.Add(unknown);
                try { B("TrySwitch", window); throw new Exception("Unknown mod accepted into request"); }
                catch (TargetInvocationException error) { Check(error.InnerException is InvalidOperationException, "Wrong unknown mod error"); }
                Console.WriteLine("PASS unknown rejected"); return 0;
            }
            if (mode == "stock") { Set(rows[Stock], true); Set(rows[Addon], false); }
            else { Set(rows[HS], true); Set(rows[Addon], true); }
            // Real native worker runs with no data manager/party/graphics services. The bridge must return before data mutation.
            FieldInfo errorField = F(window.GetType(), "_asyncApplyModsErrCode");
            errorField.SetValue(window, Enum.ToObject(errorField.FieldType, 5));
            Call(window.GetType(), window, "AsyncApplyMods");
            Check(Convert.ToInt32(errorField.GetValue(window)) == 0, "Switch worker retained an earlier native Apply error");
            Check(File.Exists(Path.Combine(root, "framework-switch-request.json")), "Native Apply did not request switch");
            var fake = new FakeGame(); B("AttachGame", fake);
            var worker = new Thread(() => B("Frame")); worker.Start(); worker.Join();
            Check(fake.Exits == 0, "Exit called from a background thread");
            B("Frame"); B("Frame");
            Check(fake.Exits == 1 && fake.ExitThread == Thread.CurrentThread.ManagedThreadId, "Exit not issued once on main thread");
            Console.WriteLine(mode == "stock" ? "PASS stock switch" : "PASS switch and main-thread exit");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
