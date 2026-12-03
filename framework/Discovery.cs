using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ExtendedFramework.Launcher
{
    public static class Discovery
    {
        public static List<string> Libraries()
        {
            var roots=new[] {
                (string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null),
                (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath",null),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam") };
            var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var root in roots.Where(p=>!string.IsNullOrEmpty(p)&&Directory.Exists(p)))
            {
                result.Add(Path.GetFullPath(root));
                var vdf=Path.Combine(root,"steamapps","libraryfolders.vdf");if(!File.Exists(vdf))continue;
                foreach(Match m in Regex.Matches(File.ReadAllText(vdf),"\"path\"\\s*\"((?:\\\\.|[^\"\\\\])*)\""))
                {var path=m.Groups[1].Value.Replace(@"\\",@"\");if(Path.IsPathRooted(path)&&Directory.Exists(path))result.Add(Path.GetFullPath(path));}
            }
            return result.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static string Game(List<string> libraries,CampaignManifest package)
        {
            bool found=false;
            foreach(var library in libraries)
            {
                var acf=Path.Combine(library,"steamapps","appmanifest_1637730.acf");if(!File.Exists(acf))continue;
                var m=Regex.Match(File.ReadAllText(acf),"\"installdir\"\\s*\"([^\"]+)\"");if(!m.Success)continue;
                var dir=m.Groups[1].Value;if(dir.Contains('/')||dir.Contains('\\')||dir=="..")continue;
                var game=Path.Combine(library,"steamapps","common",dir);found=true;
                if(package.baseFiles.All(f=>Files.Matches(Files.Relative(game,f.Key),f.Value)))return game;
            }
            throw new InvalidOperationException(found ? "A compatible Crystal Project build is required. This release supports Windows 1.7.1.3. Your vanilla game and saves have not been changed." :
                "Install Crystal Project through Steam, let its download finish, then retry Extension.");
        }
        public static IEnumerable<string> Packages(List<string> libraries)
        {
            var result=new List<string>();
            foreach(var library in libraries)
            {
                var root=Path.Combine(library,"steamapps","workshop","content","1637730");
                if(!Directory.Exists(root))continue;
                try
                {
                    Files.RegularPath(root);
                    foreach(var item in Directory.GetDirectories(root).Where(p=>Regex.IsMatch(Path.GetFileName(p),"^[0-9]+$")))
                        result.AddRange(PackagesIn(item,3));
                }
                catch(Exception e)when(e is IOException||e is UnauthorizedAccessException){ }
            }
            return result;
        }
        static IEnumerable<string> PackagesIn(string root,int depth)
        {
            var result=new List<string>();
            try
            {
                if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)return result;
                result.AddRange(Directory.GetFiles(root,"*.hspack"));result.AddRange(Directory.GetFiles(root,"*.efmod"));
                if(depth>0)foreach(var child in Directory.GetDirectories(root))result.AddRange(PackagesIn(child,depth-1));
            }
            catch(Exception e)when(e is IOException||e is UnauthorizedAccessException){ }
            return result;
        }
    }
}
