using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ExtendedFramework.Runtime
{
    public static class RuntimeHost
    {
        private static readonly object Sync = new object();
        private static readonly List<Context> Contexts = new List<Context>();
        private static string logPath;
        private static bool initialized;
        private static bool failed;
        private static bool ready;
        private static string statusText = "Extended Framework active!";

        public static void Initialize()
        {
            lock (Sync)
            {
                if (failed) throw new InvalidOperationException("Extended Framework startup already failed.");
                if (initialized) return;
                try
                {
                    string root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                    string configPath = Path.Combine(root, "framework-runtime.json");
                    if (new FileInfo(configPath).Length > 4 * 1024 * 1024)
                        throw new InvalidDataException("Runtime configuration exceeds the size limit.");
                    var config = new JavaScriptSerializer().Deserialize<Configuration>(File.ReadAllText(configPath));
                    if (config == null || config.apiVersion != 1)
                        throw new InvalidDataException("Unsupported Extended Framework API version.");
                    if (string.IsNullOrWhiteSpace(config.profile) || !Path.IsPathRooted(config.profile))
                        throw new InvalidDataException("Runtime profile must be an absolute path.");
                    string profile = Path.GetFullPath(config.profile);
                    logPath = Path.Combine(profile, "Logs", "extended-framework.log");
                    Directory.CreateDirectory(Path.GetDirectoryName(logPath));
                    Log("Runtime API 1 starting.");
                    if (config.mods == null) throw new InvalidDataException("Active mods list is required.");

                    // Finish validation and retain the exact hashed bytes before loading any module.
                    var identifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var validated = new List<ValidatedMod>();
                    var assemblies = new List<ValidatedAssembly>();
                    foreach (var mod in config.mods)
                    {
                        if (mod == null || string.IsNullOrEmpty(mod.id) ||
                            !Regex.IsMatch(mod.id, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z") ||
                            mod.id.EndsWith(".", StringComparison.Ordinal) ||
                            Regex.IsMatch(mod.id, @"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase) ||
                            !identifiers.Add(mod.id))
                            throw new InvalidDataException("Invalid or duplicate mod ID.");
                        if (string.IsNullOrWhiteSpace(mod.title) || string.IsNullOrWhiteSpace(mod.version))
                            throw new InvalidDataException("Mod title and version are required: " + mod.id);
                        bool hasAssembly = !string.IsNullOrEmpty(mod.assembly);
                        bool hasType = !string.IsNullOrEmpty(mod.entryType);
                        if (hasAssembly != hasType)
                            throw new InvalidDataException("Entry assembly and type must be specified together: " + mod.id);
                        var item = new ValidatedMod { Record = mod };
                        if (hasAssembly)
                        {
                            item.Entry = ValidateAssembly(root, mod.assembly, mod.sha256, mod.id, paths, false);
                            assemblies.Add(item.Entry);
                        }
                        if (mod.libraries != null)
                        {
                            foreach (var library in mod.libraries)
                            {
                                if (library == null) throw new InvalidDataException("Null plugin library: " + mod.id);
                                assemblies.Add(ValidateAssembly(root, library.assembly, library.sha256, mod.id, paths, true));
                            }
                        }
                        validated.Add(item);
                    }

                    var active = Array.AsReadOnly(validated.Select(m =>
                        new ModInfo(m.Record.id, m.Record.title, m.Record.version)).ToArray());
                    // The loadout is immutable for this process. Build the label
                    // once instead of formatting names during every draw frame.
                    statusText = string.Join("\n", new[] { "Extended Framework active!" }.Concat(
                        active.Where(m => m.Id != NativeMenuBridge.StockCampaign)
                            .Select(m => Regex.Replace(m.Title, @"\s+", " ").Trim() + " enabled!")));
                    Log("Active mods: " + string.Join(", ", active.Select(m => m.Id + " " + m.Version)));
                    Assembly game = Assembly.GetEntryAssembly();
                    if (game == null) throw new InvalidOperationException("The game entry assembly is unavailable.");
                    var reserved = new HashSet<string>(AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name),
                        StringComparer.OrdinalIgnoreCase);
                    var modules = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in assemblies)
                    {
                        // Loading from the hashed buffer closes the file replacement window.
                        item.Assembly = Assembly.Load(item.Bytes);
                        string name = item.Assembly.GetName().Name;
                        if (reserved.Contains(name) || modules.ContainsKey(name))
                            throw new InvalidDataException("Duplicate or reserved plugin assembly identity: " + name);
                        modules.Add(name, item.Assembly);
                    }
                    AppDomain.CurrentDomain.AssemblyResolve += (sender, args) => {
                        Assembly assembly;
                        return modules.TryGetValue(new AssemblyName(args.Name).Name, out assembly) &&
                            AssemblyName.ReferenceMatchesDefinition(new AssemblyName(args.Name), assembly.GetName())
                            ? assembly : null;
                    };
                    NativeMenuBridge.Initialize(game, root);
                    foreach (var item in validated.Where(m => m.Entry != null))
                    {
                        var context = new Context(item.Record, profile, game, active);
                        Contexts.Add(context);
                        Type type = item.Entry.Assembly.GetType(item.Record.entryType, true, false);
                        if (!typeof(IExtendedMod).IsAssignableFrom(type) || type.IsAbstract || !type.IsPublic)
                            throw new InvalidDataException("Entry type must be a public concrete IExtendedMod: " + item.Record.id);
                        var plugin = (IExtendedMod)Activator.CreateInstance(type);
                        plugin.Initialize(context);
                        Log("Initialized " + item.Record.id);
                    }
                    initialized = true;
                    Log("Runtime initialized.");
                }
                catch (Exception error)
                {
                    failed = true;
                    Contexts.Clear();
                    Log("STARTUP FAILED: " + error);
                    throw new InvalidOperationException("Extended Framework could not initialize. " + error.Message, error);
                }
            }
        }

        public static void GameReady()
        {
            lock (Sync)
            {
                if (!initialized || failed || ready) return;
                ready = true;
                foreach (var context in Contexts) context.Dispatch(true);
            }
        }

        public static void Frame()
        {
            lock (Sync)
            {
                if (!initialized || failed) return;
                NativeMenuBridge.Frame();
                foreach (var context in Contexts) context.Dispatch(false);
            }
        }

        public static string StatusText()
        {
            lock (Sync)
                return statusText;
        }

        private static string PluginPath(string root, string relative)
        {
            if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative) || relative.IndexOf(':') >= 0)
                throw new InvalidDataException("Plugin assembly must be relative and inside Plugins.");
            string[] parts = relative.Replace('\\', '/').Split('/');
            if (parts.Length < 2 || !parts[0].Equals("Plugins", StringComparison.OrdinalIgnoreCase) ||
                parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.EndsWith(".") || p.EndsWith(" ")))
                throw new InvalidDataException("Plugin assembly must be inside Plugins without traversal.");
            string pluginRoot = Path.GetFullPath(Path.Combine(root, "Plugins")) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, relative));
            if (!full.StartsWith(pluginRoot, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetExtension(full).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Plugin entry assembly must be a DLL inside Plugins.");
            // A junction or symlink must not turn a bounded path into an external load.
            for (string current = full; !current.Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
                 current = Path.GetDirectoryName(current))
            {
                if (current == null || (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Plugin assembly path contains a reparse point.");
            }
            return full;
        }

        private static ValidatedAssembly ValidateAssembly(string root, string relative, string expectedHash,
            string owner, HashSet<string> paths, bool privateLibrary)
        {
            string path = PluginPath(root, relative);
            if (privateLibrary)
            {
                string ownerRoot = Path.GetFullPath(Path.Combine(root, "Plugins", owner)) + Path.DirectorySeparatorChar;
                if (!path.StartsWith(ownerRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Private library must be inside its owner's Plugins directory: " + owner);
            }
            if (!paths.Add(path)) throw new InvalidDataException("Duplicate plugin assembly path.");
            if (expectedHash == null || !Regex.IsMatch(expectedHash, @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("Invalid module hash: " + owner);
            byte[] bytes = File.ReadAllBytes(path);
            string hash;
            using (var sha = SHA256.Create()) hash = Hex(sha.ComputeHash(bytes));
            if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Module hash mismatch: " + owner + " " + relative);
            return new ValidatedAssembly { Bytes = bytes };
        }

        private static string Hex(byte[] data) { return BitConverter.ToString(data).Replace("-", "").ToLowerInvariant(); }

        internal static void Log(string text)
        {
            string line = DateTime.UtcNow.ToString("o") + " " + text + Environment.NewLine;
            if (logPath == null) { Console.Error.Write(line); return; }
            try { File.AppendAllText(logPath, line, new UTF8Encoding(false)); }
            catch (Exception error) { Console.Error.WriteLine("Extended Framework log failed: " + error.Message); }
        }

        private sealed class Context : IModContext
        {
            public string Id { get; private set; }
            public string Title { get; private set; }
            public string ProfileDirectory { get; private set; }
            public Assembly GameAssembly { get; private set; }
            public IReadOnlyList<ModInfo> ActiveMods { get; private set; }
            public event Action GameReady;
            public event Action Frame;
            private bool disabled;

            public Context(ModRecord mod, string profile, Assembly game, IReadOnlyList<ModInfo> active)
            {
                Id = mod.id; Title = mod.title; GameAssembly = game; ActiveMods = active;
                ProfileDirectory = Path.Combine(profile, "Mods", mod.id);
                Directory.CreateDirectory(ProfileDirectory);
            }

            public void Log(string message) { lock (Sync) RuntimeHost.Log("[" + Id + "] " + message); }

            public void Dispatch(bool gameReady)
            {
                if (disabled) return;
                var handlers = gameReady ? GameReady : Frame;
                if (handlers == null) return;
                foreach (Action handler in handlers.GetInvocationList())
                {
                    try { handler(); }
                    catch (Exception error)
                    {
                        disabled = true;
                        RuntimeHost.Log("DISABLED " + Id + " after " + (gameReady ? "GameReady" : "Frame") + " failure: " + error);
                        break;
                    }
                }
            }
        }

        private sealed class ValidatedMod
        {
            public ModRecord Record;
            public ValidatedAssembly Entry;
        }

        private sealed class ValidatedAssembly
        {
            public byte[] Bytes;
            public Assembly Assembly;
        }

        // Public setters are needed by the .NET Framework JSON serializer.
        private sealed class Configuration
        {
            public int apiVersion { get; set; }
            public string profile { get; set; }
            public ModRecord[] mods { get; set; }
        }

        private sealed class ModRecord
        {
            public string id { get; set; }
            public string title { get; set; }
            public string version { get; set; }
            public string assembly { get; set; }
            public string entryType { get; set; }
            public string sha256 { get; set; }
            public LibraryRecord[] libraries { get; set; }
        }

        private sealed class LibraryRecord
        {
            public string assembly { get; set; }
            public string sha256 { get; set; }
        }
    }
}
