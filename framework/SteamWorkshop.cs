using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ExtendedFramework.Launcher
{
    // Steam can leave content folders behind after unsubscribe. Only its installed
    // item list authorizes Workshop discovery; portable Packages folders are separate.
    public static class SteamWorkshop
    {
        public static bool IsContentPath(string path)
        {
            return Path.IsPathRooted(path) && Regex.IsMatch(Path.GetFullPath(path).Replace('\\', '/'),
                "/steamapps/workshop/content/1637730/[1-9][0-9]{0,19}/", RegexOptions.IgnoreCase);
        }
        public static IEnumerable<string> Items(IEnumerable<string> libraries)
        {
            var result = new List<string>();
            foreach (var library in libraries) try
            {
                var manifest = Files.Relative(library, "steamapps/workshop/appworkshop_1637730.acf");
                Files.RegularPath(manifest);
                if (!File.Exists(manifest) || new FileInfo(manifest).Length > 4 * 1024 * 1024) continue;
                var document = new Reader(File.ReadAllText(manifest)).Read();
                object appValue, id, installedValue;
                if (document.Count != 1 || !document.TryGetValue("AppWorkshop", out appValue)) continue;
                var app = appValue as Dictionary<string, object>;
                if (app == null || !app.TryGetValue("appid", out id) || !Object.Equals(id, "1637730") ||
                    !app.TryGetValue("WorkshopItemsInstalled", out installedValue)) continue;
                var installed = installedValue as Dictionary<string, object>;
                if (installed == null || installed.Any(p => !Regex.IsMatch(p.Key, "^[1-9][0-9]{0,19}$") || !(p.Value is Dictionary<string, object>))) continue;
                foreach (var item in installed.Keys)
                {
                    var directory = Files.Relative(library, "steamapps/workshop/content/1637730/" + item);
                    Files.RegularPath(directory);
                    if (Directory.Exists(directory)) result.Add(directory);
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is FormatException || error is ArgumentException) { }
            return result;
        }

        sealed class Reader
        {
            readonly string text;
            int position, nodes;
            public Reader(string text) { this.text = text; }
            public Dictionary<string, object> Read() { return Object(false, 0); }
            void White()
            {
                while (position < text.Length)
                {
                    if (Char.IsWhiteSpace(text[position]) || text[position] == '\uFEFF') { position++; continue; }
                    if (position + 1 < text.Length && text[position] == '/' && text[position + 1] == '/')
                    { position += 2; while (position < text.Length && text[position] != '\n') position++; continue; }
                    break;
                }
            }
            string String()
            {
                White();
                if (position == text.Length || text[position++] != '"') throw new FormatException();
                var value = new StringBuilder();
                while (position < text.Length)
                {
                    char c = text[position++];
                    if (c == '"') return value.ToString();
                    if (c == '\\')
                    {
                        if (position == text.Length) throw new FormatException();
                        c = text[position++];
                        if (c != '\\' && c != '"') throw new FormatException();
                    }
                    if (c == '\0') throw new FormatException();
                    value.Append(c);
                }
                throw new FormatException();
            }
            Dictionary<string, object> Object(bool nested, int depth)
            {
                if (depth > 16) throw new FormatException();
                var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                while (true)
                {
                    White();
                    if (position == text.Length) { if (nested) throw new FormatException(); return result; }
                    if (text[position] == '}') { if (!nested) throw new FormatException(); position++; return result; }
                    if (++nodes > 25000) throw new FormatException();
                    string key = String(); White();
                    object value;
                    if (position < text.Length && text[position] == '{') { position++; value = Object(true, depth + 1); }
                    else value = String();
                    if (result.ContainsKey(key)) throw new FormatException();
                    result.Add(key, value);
                }
            }
        }
    }
}
