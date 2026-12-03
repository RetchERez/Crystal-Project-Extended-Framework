using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace ExtendedFramework.Launcher
{
    public sealed class SteamSetupTarget
    {
        public readonly string SteamDirectory, AccountId, ConfigPath;
        public SteamSetupTarget(string steamDirectory, string accountId)
        {
            SteamDirectory = steamDirectory;
            AccountId = accountId;
            ConfigPath = Path.Combine(steamDirectory, "userdata", accountId, "config", "localconfig.vdf");
        }
    }

    public sealed class SteamSetupStatus
    {
        public bool Enabled, CanEnable, CanRestore;
        public string Message, LaunchOption;
    }

    // This class never controls Steam processes. All paths below are explicit, so tests
    // can use synthetic trees without discovering or writing a real account.
    public static class SteamSetup
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly string[] Keys = { "Software", "Valve", "Steam", "apps", "1637730", "LaunchOptions" };
        const int Limit = 32 * 1024 * 1024;

        public static SteamSetupTarget Discover()
        {
            try {
                using (var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                using (var active = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess")) {
                    if (steam == null || active == null || active.GetValueKind("ActiveUser") != RegistryValueKind.DWord) return null;
                    var directory = steam.GetValue("SteamPath") as string;
                    var raw = active.GetValue("ActiveUser");
                    if (String.IsNullOrWhiteSpace(directory) || !(raw is int)) return null;
                    uint account = unchecked((uint)(int)raw);
                    if (account == 0) return null;
                    var target = new SteamSetupTarget(Path.GetFullPath(directory), account.ToString(CultureInfo.InvariantCulture));
                    Validate(target);
                    return target;
                }
            } catch { return null; }
        }

        public static SteamSetupStatus Inspect(SteamSetupTarget target, string launcher, string stateRoot)
        { return Run(target, launcher, stateRoot, 0); }
        public static SteamSetupStatus Enable(SteamSetupTarget target, string launcher, string stateRoot)
        { return Run(target, launcher, stateRoot, 1); }
        public static SteamSetupStatus Restore(SteamSetupTarget target, string launcher, string stateRoot)
        { return Run(target, launcher, stateRoot, 2); }

        static SteamSetupStatus Run(SteamSetupTarget target, string launcher, string stateRoot, int operation)
        {
            string owned = null;
            try {
                Validate(target);
                if (String.IsNullOrWhiteSpace(launcher) || !Path.IsPathRooted(launcher) || launcher.IndexOfAny(new[] {'"', '\r', '\n', '\0'}) >= 0)
                    throw new IOException("The stable Framework launcher path is invalid.");
                owned = "\"" + Path.GetFullPath(launcher) + "\" --steam %command%";
                var directory = StateDirectory(target, stateRoot);
                SafePath(directory);
                if (operation == 0) return ReadStatus(target, owned, directory);
                EnsureStopped(target);
                PrivateDirectory(directory);
                SafePath(Path.Combine(directory, "transaction.lock"));
                using (var gate = new FileStream(Path.Combine(directory, "transaction.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) {
                    Validate(target);
                    var before = Read(target.ConfigPath);
                    var document = new Document(before);
                    var leaf = document.Leaf();
                    string value = leaf == null ? "" : leaf.Value;
                    var receipt = LoadReceipt(directory, target, owned);
                    if (value != "" && value != owned) throw new IOException("Custom Steam launch options are present. Keep them or remove them in Steam before setup.");
                    if (operation == 1) {
                        if (value == owned) {
                            if (receipt != null && !receipt.Applied) WriteReceipt(directory, target, owned, receipt.Before, receipt.After, true);
                            return Status(true, true, true, owned, "Framework is enabled for Steam.");
                        }
                        if (receipt != null && receipt.Applied) {
                            // The player cleared our option in Steam after a completed setup.
                            // Keep its verified recovery files, then begin from current preferences.
                            ArchiveReceipt(directory);
                            ClearReceipt(directory);
                            receipt = null;
                        }
                        byte[] after;
                        if (receipt != null) {
                            if (Hash(before) != receipt.BeforeHash) throw new IOException("Steam preferences changed during an unfinished setup. The backup was kept for recovery.");
                            after = receipt.After;
                        } else {
                            after = document.Set(owned);
                            SaveReceipt(directory, target, owned, before, after);
                        }
                        Commit(target, before, after);
                        WriteReceipt(directory, target, owned, before, after, true);
                        return Status(true, true, true, owned, "Framework is enabled for Steam.");
                    }
                    if (value == "") {
                        // A receipt written before an interrupted install is safe to discard
                        // only when its untouched original is still the current file.
                        if (receipt != null && Hash(before) == receipt.BeforeHash) ClearReceipt(directory);
                        return Status(false, true, false, owned, "Steam is already using vanilla launch settings.");
                    }
                    byte[] restored;
                    if (receipt == null) restored = document.Remove();
                    else if (Hash(before) == receipt.AfterHash) restored = receipt.Before;
                    else {
                        var original = new Document(receipt.Before).Leaf();
                        restored = original == null ? document.Remove() : document.Set(original.Value);
                    }
                    Commit(target, before, restored);
                    if (receipt != null) ClearReceipt(directory);
                    return Status(false, true, false, owned, "Vanilla Steam launch settings restored.");
                }
            } catch (Exception e) {
                // Never expose VDF contents, account preferences, or backup bytes in errors.
                string message = e is IOException || e is FormatException ? e.Message :
                    "Steam setup could not safely access its configuration. Close Steam and try again.";
                return Status(false, false, false, owned, message);
            }
        }

        static SteamSetupStatus ReadStatus(SteamSetupTarget target, string owned, string directory)
        {
            var data = Read(target.ConfigPath);
            var leaf = new Document(data).Leaf();
            var receipt = LoadReceipt(directory, target, owned);
            string value = leaf == null ? "" : leaf.Value;
            if (value == owned) return Status(true, true, true, owned, "Framework is enabled for Steam.");
            if (value != "") return Status(false, false, false, owned, "Custom Steam launch options are present. Direct Play is still available.");
            if (receipt != null && !receipt.Applied && Hash(data) != receipt.BeforeHash)
                throw new IOException("Steam preferences changed during an unfinished setup. The backup was kept for recovery.");
            return Status(false, true, false, owned, "Ready to enable Framework for Steam.");
        }

        static SteamSetupStatus Status(bool enabled, bool enable, bool restore, string owned, string message)
        { return new SteamSetupStatus { Enabled = enabled, CanEnable = enable, CanRestore = restore, LaunchOption = owned, Message = message }; }

        static void Validate(SteamSetupTarget target)
        {
            uint account;
            if (target == null || !UInt32.TryParse(target.AccountId, NumberStyles.None, CultureInfo.InvariantCulture, out account) || account == 0 ||
                account.ToString(CultureInfo.InvariantCulture) != target.AccountId)
                throw new IOException("A signed-in Steam account could not be identified.");
            LocalPath(target.SteamDirectory);
            SafePath(target.ConfigPath);
            if (!File.Exists(target.ConfigPath)) throw new IOException("The signed-in Steam account configuration is unavailable. Sign in to Steam first.");
        }

        static void LocalPath(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || Path.GetPathRoot(Path.GetFullPath(path)).Length != 3)
                throw new IOException("A local, unredirected path is required for Steam setup.");
        }

        static void SafePath(string path)
        {
            LocalPath(path);
            var current = Path.GetFullPath(path);
            while (!String.IsNullOrEmpty(current)) {
                // GetAttributes also catches directory junctions and existing broken links.
                try {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Redirected paths are not supported for Steam setup.");
                } catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
                current = Path.GetDirectoryName(current);
            }
        }

        static void EnsureStopped(SteamSetupTarget target)
        {
            if (IsSteamRunning(target)) throw new IOException("Close Steam before changing its launch settings.");
        }

        // A terminated process can remain enumerable while another handle retains
        // it. Toolhelp exposes its execution-thread count without opening it; only
        // live candidates need an image query. Unknown live candidates fail closed.
        public static bool IsSteamRunning(SteamSetupTarget target)
        {
            if (target == null) throw new IOException("A signed-in Steam account could not be identified.");
            LocalPath(target.SteamDirectory);
            var expected = Path.GetFullPath(Path.Combine(target.SteamDirectory, "steam.exe"));
            foreach (var id in RunningSteamIds()) {
                var image = ProcessImage(id);
                if (image != null && String.Equals(Path.GetFullPath(image), expected, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, uint id);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint id);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry
        {
            public uint Size, Usage, Id;
            public UIntPtr Heap;
            public uint Module, Threads, Parent;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
        }

        static List<uint> RunningSteamIds()
        {
            var snapshot = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
            if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) throw RunningStateUnknown();
            try {
                var ids = new List<uint>();
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                if (!Process32FirstW(snapshot, ref entry)) {
                    if (Marshal.GetLastWin32Error() == 18) return ids; // ERROR_NO_MORE_FILES
                    throw RunningStateUnknown();
                }
                do {
                    if (entry.Threads != 0 && String.Equals(entry.FileName, "steam.exe", StringComparison.OrdinalIgnoreCase)) ids.Add(entry.Id);
                } while (Process32NextW(snapshot, ref entry));
                if (Marshal.GetLastWin32Error() != 18) throw RunningStateUnknown();
                return ids;
            } finally { CloseHandle(snapshot); }
        }

        static IOException RunningStateUnknown()
        {
            return new IOException("Steam's running state could not be verified. Close Steam and try again.");
        }

        static string ProcessImage(uint id)
        {
            const uint QueryLimitedInformation = 0x1000;
            var handle = OpenProcess(QueryLimitedInformation, false, id);
            if (handle == IntPtr.Zero) {
                if (Marshal.GetLastWin32Error() == 87 || !RunningSteamIds().Contains(id)) return null;
                throw RunningStateUnknown();
            }
            try {
                var path = new StringBuilder(32768); int length = path.Capacity;
                if (!QueryFullProcessImageName(handle, 0, path, ref length)) {
                    if (!RunningSteamIds().Contains(id)) return null;
                    throw RunningStateUnknown();
                }
                return path.ToString();
            } finally { CloseHandle(handle); }
        }

        static string StateDirectory(SteamSetupTarget target, string root)
        {
            LocalPath(root);
            return Path.Combine(Path.GetFullPath(root), "SteamSetup", Hash(Utf8.GetBytes(Path.GetFullPath(target.ConfigPath).ToUpperInvariant())));
        }

        static void PrivateDirectory(string directory)
        {
            SafePath(directory);
            Directory.CreateDirectory(directory);
            SafePath(directory);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.SetOwner(WindowsIdentity.GetCurrent().User);
            foreach (var sid in new[] { WindowsIdentity.GetCurrent().User, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
                security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(directory, security);
        }

        static byte[] Read(string path)
        {
            SafePath(path);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (stream.Length > Limit) throw new IOException("Steam configuration is too large for safe setup.");
                var bytes = new byte[(int)stream.Length];
                int offset = 0, count;
                while (offset < bytes.Length && (count = stream.Read(bytes, offset, bytes.Length - offset)) > 0) offset += count;
                if (offset != bytes.Length) throw new IOException("Steam configuration changed while it was being read.");
                return bytes;
            }
        }

        static string Hash(byte[] bytes)
        { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
        static string Hash(Stream stream)
        { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(); }

        static void Durable(string path, byte[] data)
        {
            SafePath(path);
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) {
                stream.Write(data, 0, data.Length); stream.Flush(true);
            }
        }

        static void Atomic(string path, byte[] data)
        {
            SafePath(path);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                Durable(temporary, data);
                SafePath(path);
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                if (Hash(Read(path)) != Hash(data)) throw new IOException("The saved configuration could not be verified. The recovery backup was kept.");
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        // The source is hash-checked again immediately before the atomic replacement.
        // The open source handle denies in-place writers through replacement. Delete
        // sharing permits our atomic replacement; a separate arbitrary rename still
        // cannot be prevented by a pathname hash check. Steam must also be stopped.
        static void Commit(SteamSetupTarget target, byte[] expected, byte[] replacement)
        {
            Validate(target); EnsureStopped(target);
            var temporary = target.ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                Durable(temporary, replacement);
                Validate(target); EnsureStopped(target);
                using (var source = new FileStream(target.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) {
                    if (source.Length > Limit || Hash(source) != Hash(expected)) throw new IOException("Steam preferences changed before saving. Nothing was overwritten; try again.");
                    SafePath(target.ConfigPath);
                    File.Replace(temporary, target.ConfigPath, null);
                }
                if (Hash(Read(target.ConfigPath)) != Hash(replacement)) throw new IOException("The saved Steam configuration could not be verified. The recovery backup was kept.");
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        sealed class Receipt { public byte[] Before, After; public string BeforeHash, AfterHash; public bool Applied; }

        static Receipt LoadReceipt(string directory, SteamSetupTarget target, string owned)
        {
            var path = Path.Combine(directory, "transaction.receipt"); SafePath(path);
            if (!File.Exists(path)) return null;
            try {
                byte[] bytes = Read(path);
                using (var stream = new MemoryStream(bytes)) using (var reader = new BinaryReader(stream, Utf8)) {
                    if (reader.ReadString() != "FrameworkSteamSetup1" || reader.ReadString() != Path.GetFullPath(target.ConfigPath) ||
                        reader.ReadString() != owned) throw new FormatException();
                    var receipt = new Receipt { BeforeHash = reader.ReadString(), AfterHash = reader.ReadString() };
                    string phase = reader.ReadString();
                    if (phase != "prepared" && phase != "applied") throw new FormatException();
                    receipt.Applied = phase == "applied";
                    long size = stream.Position;
                    string checksum = reader.ReadString();
                    var prefix = new byte[(int)size]; Array.Copy(bytes, prefix, prefix.Length);
                    if (stream.Position != stream.Length || Hash(prefix) != checksum) throw new FormatException();
                    receipt.Before = Read(Path.Combine(directory, "before.vdf"));
                    receipt.After = Read(Path.Combine(directory, "enabled.vdf"));
                    if (Hash(receipt.Before) != receipt.BeforeHash || Hash(receipt.After) != receipt.AfterHash) throw new FormatException();
                    var original = new Document(receipt.Before).Leaf();
                    if ((original != null && original.Value != "") || new Document(receipt.After).Leaf().Value != owned) throw new FormatException();
                    // Bind the saved output to exactly the permitted edit, not just two independent hashes.
                    if (Hash(new Document(receipt.Before).Set(owned)) != receipt.AfterHash) throw new FormatException();
                    return receipt;
                }
            } catch { throw new IOException("The Steam setup receipt or backup is damaged. No preferences were changed; keep the private recovery files."); }
        }

        static void SaveReceipt(string directory, SteamSetupTarget target, string owned, byte[] before, byte[] after)
        {
            // Receipt is durable before touching Steam. An interrupted write can retry
            // only from its original hash, and never trusts an unchecked backup.
            Atomic(Path.Combine(directory, "before.vdf"), before);
            Atomic(Path.Combine(directory, "enabled.vdf"), after);
            WriteReceipt(directory, target, owned, before, after, false);
        }

        static void WriteReceipt(string directory, SteamSetupTarget target, string owned, byte[] before, byte[] after, bool applied)
        {
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream, Utf8)) {
                writer.Write("FrameworkSteamSetup1"); writer.Write(Path.GetFullPath(target.ConfigPath)); writer.Write(owned);
                writer.Write(Hash(before)); writer.Write(Hash(after)); writer.Write(applied ? "applied" : "prepared"); writer.Flush();
                writer.Write(Hash(stream.ToArray())); writer.Flush();
                Atomic(Path.Combine(directory, "transaction.receipt"), stream.ToArray());
            }
        }

        static void ArchiveReceipt(string directory)
        {
            string archive = Path.Combine(directory, "History", Guid.NewGuid().ToString("N"));
            SafePath(archive); Directory.CreateDirectory(archive); SafePath(archive);
            foreach (var name in new[] { "before.vdf", "enabled.vdf", "transaction.receipt" })
                Atomic(Path.Combine(archive, name), Read(Path.Combine(directory, name)));
        }

        static void ClearReceipt(string directory)
        {
            // Delete the receipt first; leftover backup files without a receipt never
            // authorize restoration and can be replaced by a future transaction.
            foreach (var name in new[] { "transaction.receipt", "before.vdf", "enabled.vdf" }) {
                var path = Path.Combine(directory, name); SafePath(path); File.Delete(path);
            }
        }

        sealed class Node
        {
            public string Key, Value;
            public int Start, End, ValueStart, ValueEnd, Close;
            public List<Node> Children;
        }

        // Token offsets refer to the original decoded text; untouched UTF-8 roundtrips
        // exactly (including BOM, comments, indentation, and newline style).
        sealed class Document
        {
            readonly string text;
            int position, nodes;
            readonly Node root;
            public Document(byte[] bytes)
            {
                try { text = Utf8.GetString(bytes); } catch { throw new FormatException("Steam configuration is not valid UTF-8."); }
                if (text.Length > 0 && text[0] == '\uFEFF') position++;
                var roots = Parse(false, 0);
                if (roots.Count != 1 || !String.Equals(roots[0].Key, "UserLocalConfigStore", StringComparison.OrdinalIgnoreCase) || roots[0].Children == null)
                    throw Invalid();
                root = roots[0];
                Leaf(); // Reject a scalar anywhere on the target object's path.
            }

            static FormatException Invalid() { return new FormatException("Steam configuration is malformed or contains ambiguous keys. No preferences were changed."); }

            void White()
            {
                while (position < text.Length) {
                    if (Char.IsWhiteSpace(text[position])) { position++; continue; }
                    if (position + 1 < text.Length && text[position] == '/' && text[position + 1] == '/') {
                        position += 2; while (position < text.Length && text[position] != '\n') position++; continue;
                    }
                    if (position + 1 < text.Length && text[position] == '/' && text[position + 1] == '*') {
                        int end = text.IndexOf("*/", position + 2, StringComparison.Ordinal);
                        if (end < 0) throw Invalid(); position = end + 2; continue;
                    }
                    break;
                }
            }

            string Token()
            {
                if (position >= text.Length) throw Invalid();
                if (text[position] == '"') {
                    position++; var value = new StringBuilder();
                    while (position < text.Length) {
                        char c = text[position++];
                        if (c == '"') return value.ToString();
                        if (c == '\\') {
                            if (position == text.Length) throw Invalid();
                            c = text[position++];
                            switch (c) {
                                case 'n': c = '\n'; break; case 'r': c = '\r'; break; case 't': c = '\t'; break;
                                case '\\': case '"': break; default: throw Invalid();
                            }
                        }
                        if (c == '\0') throw Invalid(); value.Append(c);
                    }
                    throw Invalid();
                }
                int start = position;
                while (position < text.Length && !Char.IsWhiteSpace(text[position]) && text[position] != '{' && text[position] != '}') {
                    char c = text[position];
                    if (c == '"' || c == '\0' || c == '[' || c == ']' || c == '#') throw Invalid();
                    if (c == '/' && position + 1 < text.Length && (text[position + 1] == '/' || text[position + 1] == '*')) break;
                    position++;
                }
                if (position == start) throw Invalid(); return text.Substring(start, position - start);
            }

            List<Node> Parse(bool block, int depth)
            {
                if (depth > 100) throw Invalid();
                var result = new List<Node>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (true) {
                    White();
                    if (position == text.Length) { if (block) throw Invalid(); return result; }
                    if (text[position] == '}') { if (!block) throw Invalid(); return result; }
                    if (text[position] == '{' || ++nodes > 250000) throw Invalid();
                    var node = new Node { Start = position, Key = Token() };
                    if (!seen.Add(node.Key)) throw Invalid();
                    White(); if (position == text.Length || text[position] == '}') throw Invalid();
                    node.ValueStart = position;
                    if (text[position] == '{') {
                        position++; node.Children = Parse(true, depth + 1); node.Close = position; position++;
                    } else node.Value = Token();
                    node.End = node.ValueEnd = position; result.Add(node);
                }
            }

            Node Child(Node parent, string key)
            {
                if (parent.Children == null) throw Invalid();
                foreach (var child in parent.Children) if (String.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase)) return child;
                return null;
            }

            public Node Leaf()
            {
                Node node = root;
                foreach (var key in Keys) { node = Child(node, key); if (node == null) return null; }
                if (node.Children != null) throw Invalid(); return node;
            }

            static string Quote(string value)
            { return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\""; }

            public byte[] Set(string value)
            {
                Node parent = root;
                for (int i = 0; i < Keys.Length; i++) {
                    var next = Child(parent, Keys[i]);
                    if (next == null) {
                        string insertion = Quote(value);
                        for (int k = Keys.Length - 1; k >= i; k--) {
                            insertion = Quote(Keys[k]) + " " + insertion;
                            if (k > i) insertion = "{ " + insertion + " }";
                        }
                        return Edit(parent.Close, parent.Close, "\n\t" + insertion + "\n");
                    }
                    if (i == Keys.Length - 1) return Edit(next.ValueStart, next.ValueEnd, Quote(value));
                    parent = next;
                }
                throw Invalid();
            }

            public byte[] Remove()
            { var leaf = Leaf(); return leaf == null ? Utf8.GetBytes(text) : Edit(leaf.Start, leaf.End, ""); }
            byte[] Edit(int start, int end, string replacement)
            { return Utf8.GetBytes(text.Substring(0, start) + replacement + text.Substring(end)); }
        }
    }
}
