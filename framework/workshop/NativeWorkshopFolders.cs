using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

// Actual unmodified native Workshop/header methods. No game entrypoint or UI.
static class NativeWorkshopFolders
{
    const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static int Main(string[] args)
    {
        try
        {
            var executable = Path.GetFullPath(args[0]);
            using(var sha = SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(executable))).Replace("-", "").ToLowerInvariant() !=
                   "718e43e25668c373247c56e32f2028b8a5cef3d80deb0517d628881d9f09158e")
                    throw new Exception("Only the exact unmodified Steam build may provide native proof");
            var gameDirectory = Path.GetDirectoryName(executable);
            var uploadRoot = Path.GetFullPath(args[1]);
            var scratch = Path.GetFullPath(args[2]);
            Directory.CreateDirectory(scratch);
            AppDomain.CurrentDomain.AssemblyResolve += (sender, request) => {
                var path = Path.Combine(gameDirectory, new AssemblyName(request.Name).Name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
            var game = Assembly.LoadFrom(executable);
            game.GetType("Sang.GameSystem", true).GetField("SavePath", Flags).SetValue(null, scratch + Path.DirectorySeparatorChar);
            var mods = game.GetType("Sang.SangData.ModManager", true);
            mods.GetMethod("Initialize", Flags).Invoke(null, null);
            var dirs = (List<string>)mods.GetField("_modDirs", Flags).GetValue(null);
            dirs.Clear();
            var control = Path.Combine(scratch, "Control");
            Directory.CreateDirectory(control);
            const string controlId = "aaac4641-91b7-4e7b-90c2-e7c257e21350";
            File.WriteAllText(Path.Combine(control,"control.json"),
                "{\"ID\":\""+controlId+"\",\"Title\":\"Native positive control\",\"Author\":\"Fixture\",\"Version\":\"1.0\",\"EditorVersion\":35,\"Timestamp\":\"2026-11-20T00:00:00Z\",\"System\":null}");
            dirs.Add(control);
            var steam = game.GetType("Sang.Utility.SteamManager", true);
            steam.GetField("_isInitialized", Flags).SetValue(null, true);
            var load = steam.GetMethod("LoadWorkshopItemFromFile", Flags);
            foreach(var directory in Directory.GetDirectories(uploadRoot, "*", SearchOption.AllDirectories))
                load.Invoke(null, new object[] { directory });
            var headers = (IEnumerable)mods.GetMethod("LoadAllHeaders", Flags).Invoke(null, null);
            var ids = new List<string>();
            foreach(var header in headers)
                ids.Add((string)header.GetType().GetField("ID").GetValue(header));
            if(ids.Count != 2 || !ids.Contains(controlId) || !ids.Contains("779423f9-8781-480d-9d0a-5faf6812d047"))
                throw new Exception("Native loader saw an unexpected header or missed the positive control/notice: " + string.Join(",", ids));
            Console.WriteLine("PASS native Workshop loader: only Hollow Star notice and ordinary positive control; Framework and zipped SDK invisible.");
            return 0;
        }
        catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
