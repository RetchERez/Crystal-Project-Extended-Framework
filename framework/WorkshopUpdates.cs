using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ExtendedFramework.Launcher
{
    public static class WorkshopUpdates
    {
        // Increase this together with the signed Workshop host manifest on release.
        public const int FrameworkSequence=2026112001;
        public const string FrameworkId="4578eec0-f114-49c3-943b-7d217e685609";
        public const string LauncherName="Extended Framework.exe";
        public const string ManifestName="Extended Framework.efmanifest";
        public const string SignatureName="Extended Framework.efsignature";
        sealed class HostManifest
        {
            public int schema,sequence,protocolVersion,apiVersion;
            public string frameworkId,launcher,sha256;
        }
        sealed class Candidate
        {
            public string path,hash;
            public int sequence;
        }
        static Candidate ReadCandidate(string directory)
        {
            Files.RegularPath(directory);
            var manifestPath=Files.Relative(directory,ManifestName);
            var signaturePath=Files.Relative(directory,SignatureName);
            var launcher=Files.Relative(directory,LauncherName);
            if(!File.Exists(manifestPath)||!File.Exists(signaturePath)||!File.Exists(launcher))return null;
            byte[] raw,signature;
            using(var stream=File.OpenRead(manifestPath))raw=Files.ReadBounded(stream,16384);
            using(var stream=File.OpenRead(signaturePath))signature=Files.ReadBounded(stream,4096);
            using(var rsa=new RSACryptoServiceProvider()) {
                rsa.PersistKeyInCsp=false;rsa.FromXmlString(TrustedKey.PublicXml);
                if(!rsa.VerifyData(raw,CryptoConfig.MapNameToOID("SHA256"),signature))return null;
            }
            var manifest=Files.Json.Deserialize<HostManifest>(Encoding.UTF8.GetString(raw));
            if(manifest==null||manifest.schema!=1||manifest.frameworkId!=FrameworkId||manifest.sequence<1||
                manifest.protocolVersion!=2||manifest.apiVersion!=1||manifest.launcher!=LauncherName||
                manifest.sha256==null||!Regex.IsMatch(manifest.sha256,"^[0-9a-f]{64}$")||
                !Files.Matches(launcher,manifest.sha256))return null;
            return new Candidate{path=launcher,hash=manifest.sha256,sequence=manifest.sequence};
        }
        static Candidate ReadOptional(string directory)
        {
            try {return ReadCandidate(directory);}
            catch(Exception error) when(error is IOException||error is UnauthorizedAccessException||
                error is ArgumentException||error is InvalidOperationException||error is CryptographicException||error is FormatException) {return null;}
        }
        public static bool Verify(string executable)
        {
            executable=Path.GetFullPath(executable);
            var candidate=ReadOptional(Path.GetDirectoryName(executable));
            return candidate!=null&&string.Equals(candidate.path,executable,StringComparison.OrdinalIgnoreCase);
        }
        public static string Find(IEnumerable<string> itemDirs,string currentExe)
        {
            currentExe=Path.GetFullPath(currentExe);Files.RegularPath(currentExe);
            var currentHash=Files.HashFile(currentExe);
            var current=ReadOptional(Path.GetDirectoryName(currentExe));
            var sequence=current!=null&&string.Equals(current.path,currentExe,StringComparison.OrdinalIgnoreCase)?
                Math.Max(FrameworkSequence,current.sequence):FrameworkSequence;
            var directories=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Path.GetDirectoryName(currentExe)};
            foreach(var source in itemDirs) {
                try {
                    var item=Path.GetFullPath(source);Files.RegularPath(item);
                    if(!Directory.Exists(item))continue;
                    directories.Add(item);
                    foreach(var child in Directory.GetDirectories(item)) {
                        Files.RegularPath(child);
                        if(Files.Inside(item,child))directories.Add(child);
                    }
                }
                catch(Exception error) when(error is IOException||error is UnauthorizedAccessException||error is ArgumentException) { }
            }
            return directories.Select(ReadOptional).Where(c=>c!=null&&c.sequence>sequence&&c.hash!=currentHash)
                .OrderByDescending(c=>c.sequence).ThenBy(c=>c.path,StringComparer.OrdinalIgnoreCase)
                .Select(c=>c.path).FirstOrDefault();
        }
        static IEnumerable<string> WorkshopItems()
        {
            var items=new List<string>();
            foreach(var library in Discovery.Libraries()) {
                try {
                    var root=Files.Relative(library,"steamapps/workshop/content/1637730");
                    if(Directory.Exists(root))items.AddRange(Directory.GetDirectories(root)
                        .Where(path=>Regex.IsMatch(Path.GetFileName(path),"^[0-9]+$")));
                }
                catch(Exception error) when(error is IOException||error is UnauthorizedAccessException||error is ArgumentException) { }
            }
            return items;
        }
        static string QuoteArgument(string argument)
        {
            var result=new StringBuilder("\"");int slashes=0;
            foreach(char value in argument) {
                if(value=='\\') {slashes++;continue;}
                if(value=='\"')result.Append('\\',slashes*2+1).Append(value);
                else result.Append('\\',slashes).Append(value);
                slashes=0;
            }
            return result.Append('\\',slashes*2).Append('\"').ToString();
        }
        public static bool TryHandoff(string[] args)
        {
            if(args.Contains("--no-framework-update"))return false;
            var candidate=Find(WorkshopItems(),Assembly.GetExecutingAssembly().Location);
            if(candidate==null)return false;
            var start=new ProcessStartInfo(candidate,string.Join(" ",args.Concat(new[]{"--no-framework-update"}).Select(QuoteArgument)))
                {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(candidate)};
            Process child;
            // Prevent replacement between the final hash check and Windows mapping the image.
            using(var locked=new FileStream(candidate,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if(!Verify(candidate))throw new InvalidDataException("The Workshop framework update changed before launch.");
                child=Process.Start(start);
            }
            using(child) {
                child.WaitForExit();
                if(child.ExitCode!=0)throw new InvalidOperationException("The updated Extended Framework exited with code "+child.ExitCode+".");
            }
            return true;
        }
    }
}
