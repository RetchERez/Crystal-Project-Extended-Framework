using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ExtendedFramework.Runtime
{
    // This bridge only exchanges signed catalog IDs with the parent launcher. It never loads a package or a save.
    public static class NativeMenuBridge
    {
        internal const string StockCampaign = "4b3887af-245f-4bee-8356-33c0ec6e3e3a";
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly object Sync = new object();
        private static readonly HashSet<object> SyntheticHeaders = new HashSet<object>();
        private static readonly ConditionalWeakTable<object, SelectionSnapshot> SavedSelections = new ConditionalWeakTable<object, SelectionSnapshot>();
        private static Dictionary<string, Package> packages;
        private static Catalog catalog;
        private static Session session;
        private static Assembly gameAssembly;
        private static string root;
        private static Type headerType;
        private static Type windowType;
        private static bool pending;
        private static object attachedGame;
        private static int mainThreadId;
        private static bool exitIssued;

        public static void Initialize(Assembly game, string runtimeDirectory)
        {
            lock (Sync)
            {
                if (catalog != null) return;
                string directory = Path.GetFullPath(runtimeDirectory);
                string catalogFile = Path.Combine(directory, "framework-catalog.json");
                if (!File.Exists(catalogFile)) return;
                Type nativeHeader = game.GetType("Sang.SangData.SangModHeader", false);
                Type nativeWindow = game.GetType("Sang.Window.Title.WindowModSelect", false);
                // Generic managed console fixtures do not have a native menu.
                if (nativeHeader == null && nativeWindow == null) return;
                if (nativeHeader == null || nativeWindow == null) throw new InvalidDataException("Incomplete native Mods menu API.");
                var loaded = ReadJson<Catalog>(catalogFile);
                if (loaded == null || loaded.schema != 1 || loaded.packages == null || loaded.currentMods == null)
                    throw new InvalidDataException("Invalid framework catalog.");
                var known = new Dictionary<string, Package>(StringComparer.Ordinal);
                foreach (var package in loaded.packages)
                {
                    if (package == null || !CanonicalId(package.id) || string.IsNullOrWhiteSpace(package.title) ||
                        string.IsNullOrWhiteSpace(package.version) || (package.kind != "campaign" && package.kind != "plugin") || known.ContainsKey(package.id))
                        throw new InvalidDataException("Invalid or duplicate framework catalog package.");
                    known.Add(package.id, package);
                }
                var notices = new HashSet<string>(StringComparer.Ordinal);
                foreach (var package in loaded.packages.Where(p => !string.IsNullOrEmpty(p.noticeId)))
                    if (!CanonicalId(package.noticeId) || known.ContainsKey(package.noticeId) || !notices.Add(package.noticeId))
                        throw new InvalidDataException("Invalid or colliding framework Workshop notice ID.");
                Package current;
                if (!CanonicalId(loaded.currentCampaign) || !known.TryGetValue(loaded.currentCampaign, out current) || current.kind != "campaign" ||
                    !known.ContainsKey(StockCampaign) || known[StockCampaign].kind != "campaign")
                    throw new InvalidDataException("The framework catalog has no valid current or stock campaign.");
                var active = new HashSet<string>(StringComparer.Ordinal);
                foreach (string id in loaded.currentMods)
                {
                    Package addon;
                    if (!CanonicalId(id) || !active.Add(id) || !known.TryGetValue(id, out addon) || addon.kind != "plugin")
                        throw new InvalidDataException("Invalid active framework add-on.");
                }
                var play = ReadJson<Session>(Path.Combine(directory, "framework-session.json"));
                if (play == null || string.IsNullOrWhiteSpace(play.nonce) || play.nonce.Length > 256 || play.sourceCampaign != loaded.currentCampaign)
                    throw new InvalidDataException("Invalid framework Play session.");
                root = directory; packages = known; gameAssembly = game;
                headerType = nativeHeader; windowType = nativeWindow; session = play; catalog = loaded;
                RuntimeHost.Log("Native Mods menu bridge ready.");
            }
        }

        public static void AppendHeaders(object nativeList)
        {
            lock (Sync)
            {
                if (catalog == null) return;
                var list = nativeList as IList;
                if (list == null) throw new InvalidDataException("Native Mods header list is unavailable.");
                var existing = new HashSet<string>(list.Cast<object>().Select(HeaderId), StringComparer.OrdinalIgnoreCase);
                foreach (var package in catalog.packages)
                {
                    if (existing.Contains(package.id)) continue;
                    string noticePath = Path.Combine(root, "Framework", "Native Catalog", package.id + ".json");
                    var notice = ReadJson<Notice>(noticePath);
                    if (notice == null || notice.ID != package.id)
                        throw new InvalidDataException("Native framework notice has an unexpected package ID.");
                    object header = Activator.CreateInstance(headerType);
                    SetField(header, "ID", package.id);
                    SetField(header, "Title", package.title + (package.kind == "campaign" ? " (Campaign)" : " (Add-on)"));
                    SetField(header, "Version", package.version);
                    SetField(header, "Author", notice.Author ?? "");
                    SetField(header, "Description", notice.Description ?? "");
                    SetField(header, "IsLocalization", false);
                    list.Add(header); SyntheticHeaders.Add(header); existing.Add(package.id);
                    // Native details can show a harmless notice path; synthetic data never reaches ApplyPatches.
                    Type manager = gameAssembly.GetType("Sang.SangData.ModManager", true);
                    SetDictionary(manager, "_modPaths", package.id, noticePath);
                    SetDictionary(manager, "_modEditorVersions", package.id, 35);
                    var fontsType = gameAssembly.GetType("Sang.SangData.SangFonts", true);
                    SetDictionary(manager, "_modFonts", package.id, Activator.CreateInstance(fontsType));
                }
                // A subscribed native notice is still useful outside Framework. Inside this menu its real signed package is the selectable row.
                var represented = new HashSet<string>(list.Cast<object>().Select(HeaderId), StringComparer.Ordinal);
                var redundantNotices = new HashSet<string>(catalog.packages.Where(p =>
                    !string.IsNullOrEmpty(p.noticeId) && represented.Contains(p.id)).Select(p => p.noticeId), StringComparer.Ordinal);
                for (int index = list.Count - 1; index >= 0; index--)
                    if (redundantNotices.Contains(HeaderId(list[index]))) list.RemoveAt(index);
            }
        }

        public static void ApplySelection(object window)
        {
            lock (Sync)
            {
                if (catalog == null) return;
                RequireWindow(window);
                if (GetField(window, "_saveDataHeader") != null)
                {
                    SavedSelections.Remove(window);
                    SavedSelections.Add(window, new SelectionSnapshot { Ids = SelectedKnownIds(window) });
                    return;
                }
                var active = new List<string> { catalog.currentCampaign };
                active.AddRange(catalog.currentMods);
                foreach (var row in Rows(window))
                {
                    string id = HeaderId(Invoke(row.Item, "GetMod"));
                    if (!packages.ContainsKey(id)) continue;
                    int index = active.IndexOf(id);
                    Invoke(row.Item, "Set", index >= 0, index >= 0 ? active.Count - index : 0, false);
                    FieldInfo skin = FindField(row.Wrapper.GetType(), "SkinOverride", false);
                    if (skin != null)
                    {
                        Type enumType = Nullable.GetUnderlyingType(skin.FieldType) ?? skin.FieldType;
                        skin.SetValue(row.Wrapper, index >= 0 ? Enum.ToObject(enumType, 2) : null);
                    }
                }
            }
        }

        public static bool TrySwitch(object window)
        {
            lock (Sync)
            {
                if (catalog == null) return false;
                RequireWindow(window);
                // The campaign's automatic New Game loader intentionally selects only its native data header.
                FieldInfo automatic = FindField(window.GetType(), "HSAutomaticCampaign", false);
                if (automatic != null && (bool)automatic.GetValue(window)) return false;
                if (pending) return true;
                Invoke(window, "RefreshSelectedMods");
                var selected = ((IEnumerable)GetField(window, "_selectedMods")).Cast<object>().Select(HeaderId).ToArray();
                var known = new HashSet<string>(selected.Where(id => packages.ContainsKey(id)), StringComparer.Ordinal);
                if (GetField(window, "_saveDataHeader") != null)
                {
                    SelectionSnapshot initial;
                    if (!SavedSelections.TryGetValue(window, out initial) || !initial.Ids.SetEquals(known))
                        throw new InvalidOperationException("Change framework campaigns and add-ons from the title Mods menu, before choosing a save.");
                    return false;
                }
                string[] campaigns = known.Where(id => packages[id].kind == "campaign").ToArray();
                string target = StockCampaign;
                if (campaigns.Length == 1) target = campaigns[0];
                else if (campaigns.Length > 1)
                {
                    string[] newlySelected = campaigns.Where(id => id != catalog.currentCampaign).ToArray();
                    if (newlySelected.Length != 1)
                        throw new InvalidOperationException("Select one framework campaign.");
                    target = newlySelected[0];
                }
                string[] mods = known.Where(id => packages[id].kind == "plugin").OrderBy(id => id, StringComparer.Ordinal).ToArray();
                if (target == catalog.currentCampaign && new HashSet<string>(catalog.currentMods, StringComparer.Ordinal).SetEquals(mods)) return false;
                if (selected.Any(id => !packages.ContainsKey(id)))
                    throw new InvalidOperationException("Only available framework packages can be included when changing framework profiles.");
                var request = new SwitchRequest { nonce = session.nonce, sourceCampaign = session.sourceCampaign, campaign = target, mods = mods };
                string destination = Path.Combine(root, "framework-switch-request.json");
                string temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(request), new UTF8Encoding(false));
                    File.Move(temporary, destination);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
                var errorCode = FindField(window.GetType(), "_asyncApplyModsErrCode", true);
                errorCode.SetValue(window, Enum.ToObject(errorCode.FieldType, 0));
                pending = true;
                RuntimeHost.Log("Native Mods menu requested a framework profile switch to " + target + ".");
                return true;
            }
        }

        // Bootstrap replaces both calls inside AsyncApplyMods with this wrapper. The prefix has already inspected the full UI selection.
        public static void RefreshSelectedMods(object window)
        {
            Invoke(window, "RefreshSelectedMods");
            lock (Sync)
            {
                if (catalog == null) return;
                var selected = (IList)GetField(window, "_selectedMods");
                for (int index = selected.Count - 1; index >= 0; index--)
                    if (SyntheticHeaders.Contains(selected[index])) selected.RemoveAt(index);
            }
        }

        public static void AttachGame(object game)
        {
            lock (Sync)
            {
                if (catalog == null || attachedGame != null) return;
                if (game == null || game.GetType().GetMethod("Exit", Type.EmptyTypes) == null)
                    throw new InvalidOperationException("Native game Exit method is unavailable.");
                attachedGame = game; mainThreadId = Thread.CurrentThread.ManagedThreadId;
            }
        }

        public static void ValidateSaveLoad(object window)
        {
            lock (Sync)
            {
                if (catalog == null) return;
                Type loadType = gameAssembly.GetType("Sang.Window.Title.WindowLoad", true);
                if (window == null || !loadType.IsInstanceOfType(window))
                    throw new InvalidOperationException("Campaign save validation requires the native Continue menu.");
                object menu = GetField(window, "Menu");
                object wrapper = menu.GetType().GetProperty("SelectedItem", Members).GetValue(menu, null);
                if (wrapper == null) throw new InvalidOperationException("Choose a save for the current framework campaign.");
                object slot = GetField(wrapper, "_menuItem");
                var headers = Invoke(slot, "GetMods") as IEnumerable;
                var saved = headers == null ? new HashSet<string>(StringComparer.Ordinal) :
                    new HashSet<string>(headers.Cast<object>().Select(HeaderId), StringComparer.Ordinal);
                if (catalog.currentCampaign != StockCampaign)
                {
                    if (!saved.Contains(catalog.currentCampaign))
                        throw new InvalidOperationException("This save belongs to a different campaign. Select its campaign in the title Mods menu before choosing a save.");
                }
                else if (saved.Any(id => id != StockCampaign && packages.ContainsKey(id) && packages[id].kind == "campaign"))
                    throw new InvalidOperationException("This save requires another framework campaign. Select that campaign in the title Mods menu first.");
            }
        }

        public static void Frame()
        {
            lock (Sync)
            {
                if (!pending || attachedGame == null || exitIssued || Thread.CurrentThread.ManagedThreadId != mainThreadId) return;
                exitIssued = true;
                Invoke(attachedGame, "Exit");
            }
        }

        private static void RequireWindow(object window)
        {
            if (window == null || !windowType.IsInstanceOfType(window))
                throw new InvalidOperationException("Framework selection requires the native title Mods menu.");
        }

        private static HashSet<string> SelectedKnownIds(object window)
        {
            return new HashSet<string>(Rows(window).Where(row => (bool)Invoke(row.Item, "GetIsOn"))
                .Select(row => HeaderId(Invoke(row.Item, "GetMod"))).Where(id => packages.ContainsKey(id)), StringComparer.Ordinal);
        }

        private static IEnumerable<MenuRow> Rows(object window)
        {
            object menu = GetField(window, "Menu");
            foreach (object wrapper in (IEnumerable)GetField(menu, "Items"))
            {
                FieldInfo itemField = FindField(wrapper.GetType(), "_menuItem", false);
                if (itemField == null) continue;
                object item = itemField.GetValue(wrapper);
                if (item != null && item.GetType().FullName == "Sang.Window.Title.MenuItemMod")
                    yield return new MenuRow { Wrapper = wrapper, Item = item };
            }
        }

        private static void SetDictionary(Type owner, string name, string id, object value)
        {
            var dictionary = FindField(owner, name, true).GetValue(null) as IDictionary;
            if (dictionary != null) dictionary[id] = value;
        }
        private static string HeaderId(object header) { return (string)GetField(header, "ID") ?? ""; }
        private static object GetField(object owner, string name) { return FindField(owner.GetType(), name, true).GetValue(owner); }
        private static void SetField(object owner, string name, object value) { FindField(owner.GetType(), name, true).SetValue(owner, value); }
        private static FieldInfo FindField(Type owner, string name, bool required)
        {
            for (Type type = owner; type != null; type = type.BaseType)
            {
                var field = type.GetField(name, Members | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }
            if (required) throw new MissingFieldException(owner.FullName, name);
            return null;
        }
        private static object Invoke(object owner, string name, params object[] args)
        {
            MethodInfo method = owner.GetType().GetMethods(Members).Single(m => m.Name == name && m.GetParameters().Length == args.Length);
            try { return method.Invoke(owner, args); }
            catch (TargetInvocationException error) { throw new InvalidOperationException("Native " + name + " failed: " + error.InnerException.Message, error.InnerException); }
        }
        private static bool CanonicalId(string value) { Guid parsed; return Guid.TryParse(value, out parsed) && value == parsed.ToString("D"); }
        private static T ReadJson<T>(string path)
        {
            if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Framework control file exceeds its size limit.");
            return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path));
        }
        private sealed class MenuRow { public object Wrapper; public object Item; }
        private sealed class SelectionSnapshot { public HashSet<string> Ids; }
        private sealed class Catalog
        {
            public int schema { get; set; }
            public string currentCampaign { get; set; }
            public string[] currentMods { get; set; }
            public Package[] packages { get; set; }
        }
        private sealed class Package
        {
            public string id { get; set; }
            public string title { get; set; }
            public string version { get; set; }
            public string kind { get; set; }
            public string noticeId { get; set; }
        }
        private sealed class Session { public string nonce { get; set; } public string sourceCampaign { get; set; } }
        private sealed class Notice { public string ID { get; set; } public string Author { get; set; } public string Description { get; set; } }
        private sealed class SwitchRequest
        {
            public string nonce { get; set; }
            public string sourceCampaign { get; set; }
            public string campaign { get; set; }
            public string[] mods { get; set; }
        }
    }
}
