using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace ExtendedFramework.Launcher
{
    public sealed class CampaignManifest
    {
        public int schema, extensionMinVersion, sequence, apiVersion;
        public string packageType, entryAssembly, entryType, nativeNoticeId;
        public List<ModDependency> dependencies;
        public List<string> conflicts, supportedCampaigns;
        public string campaignId, title, version;
        public Dictionary<string,string> baseFiles;
        public List<OutputFile> outputs;
    }
    public sealed class ModDependency { public string id; public int minSequence; }
    public sealed class OutputFile
    {
        public string path, kind, source, payload, sha256, payloadSha256;
        public long bytes;
    }
    public sealed class Prepared
    {
        public string runtime, profile, packageHash, campaignId;
        public List<ActiveMod> mods;
        public int sequence;
        public bool reused;
    }
    public static class Files
    {
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 4*1024*1024 };
        public static string Hash(byte[] bytes) { using(var h=new SHA256Cng()) return Hex(h.ComputeHash(bytes)); }
        static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant(); }
        public static string HashFile(string path) { RegularPath(path); using(var h=new SHA256Cng()) using(var s=File.OpenRead(path)) return Hex(h.ComputeHash(s)); }
        public static bool Inside(string parent,string child) { return Path.GetFullPath(child).StartsWith(Path.GetFullPath(parent).TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase); }
        public static bool Overlap(string a,string b) { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'),Path.GetFullPath(b).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)||Inside(a,b)||Inside(b,a); }
        public static string Relative(string root,string name)
        {
            if(string.IsNullOrEmpty(name)||name.Contains('\\')||name.Contains(':')||Path.IsPathRooted(name)) throw new InvalidDataException("Unsafe package path.");
            foreach(var p in name.Split('/'))
                if(p==""||p=="."||p==".."||p.EndsWith(".")||p.EndsWith(" ")||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    System.Text.RegularExpressions.Regex.IsMatch(p,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    throw new InvalidDataException("Unsafe package path.");
            var result=Path.GetFullPath(Path.Combine(root,name.Replace('/',Path.DirectorySeparatorChar)));
            if(!Inside(root,result)) throw new InvalidDataException("Package path escaped its directory.");
            RegularPath(result); return result;
        }
        public static void RegularPath(string path)
        {
            for(var p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.Exists(p)||Directory.Exists(p))&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("A redirected filesystem path is not allowed: "+p);
        }
        public static void ProfileTree(string root)
        {
            RegularPath(root);if(!Directory.Exists(root))throw new IOException("The campaign profile is missing.");
            var queue=new Queue<string>();queue.Enqueue(root);int count=0;
            while(queue.Count>0)
            {
                var dir=queue.Dequeue();RegularPath(dir);
                foreach(var path in Directory.EnumerateFileSystemEntries(dir))
                {
                    if(++count>100000)throw new IOException("The campaign profile contains too many entries to verify safely.");
                    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("A redirected path inside the campaign profile is not allowed: "+path);
                    if(Directory.Exists(path))queue.Enqueue(path);
                }
            }
        }
        public static void AtomicText(string path,string text)
        {
            RegularPath(path); Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { var bytes=new UTF8Encoding(false).GetBytes(text);f.Write(bytes,0,bytes.Length);f.Flush(true); }
            if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
        }
        public static bool Matches(string path,string hash,long length=-1)
        {
            return File.Exists(path)&&(length<0||new FileInfo(path).Length==length)&&HashFile(path)==hash;
        }
        public static byte[] ReadBounded(Stream stream,int maximum)
        {
            using(var output=new MemoryStream())
            { var buffer=new byte[65536];int n;while((n=stream.Read(buffer,0,buffer.Length))>0){if(output.Length+n>maximum)throw new InvalidDataException("Package exceeds its size limit.");output.Write(buffer,0,n);}return output.ToArray(); }
        }
    }
    public sealed class CampaignPackage : IDisposable
    {
        readonly ZipArchive zip;
        readonly List<CampaignPackage> parts;
        readonly Dictionary<string,CampaignPackage> owners;
        public string PublisherFingerprint { get; private set; }
        public readonly CampaignManifest Manifest;
        public readonly string Digest;
        public readonly string Origin;
        public CampaignPackage(Stream stream,string origin) : this(stream,origin,new string[0]) { }
        public CampaignPackage(Stream stream,string origin,IEnumerable<string> trustedPublishers)
        {
            Origin=origin;
            try
            {
                zip=new ZipArchive(stream,ZipArchiveMode.Read,false);
                if(zip.Entries.Count>1024)throw new InvalidDataException("Too many package files.");
                var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var e in zip.Entries)
                {
                    Files.Relative(Path.GetTempPath(),e.FullName);
                    if(!unique.Add(e.FullName)||e.Length>512L*1024*1024)throw new InvalidDataException("Invalid package entries.");
                }
                var raw=Read("manifest.json",4*1024*1024);var signature=Read("manifest.sig",4096);
                string publicKey=TrustedKey.PublicXml;
                if(unique.Contains("publisher.xml"))publicKey=Encoding.UTF8.GetString(Read("publisher.xml",16384));
                PublisherFingerprint=PublisherTrust.Fingerprint(publicKey);
                var accepted=new HashSet<string>(trustedPublishers.Select(PublisherTrust.Fingerprint),StringComparer.Ordinal);
                accepted.Add(PublisherTrust.Fingerprint(TrustedKey.PublicXml));
                if(!accepted.Contains(PublisherFingerprint))throw new InvalidDataException("Untrusted mod publisher "+PublisherFingerprint+". Review and explicitly trust the author's public key first.");
                using(var rsa=new RSACryptoServiceProvider())
                { rsa.PersistKeyInCsp=false;rsa.FromXmlString(publicKey);
                    if(!rsa.VerifyData(raw,CryptoConfig.MapNameToOID("SHA256"),signature))throw new InvalidDataException("Mod signature verification failed. Download the original package again."); }
                Digest=Files.Hash(raw);Manifest=Files.Json.Deserialize<CampaignManifest>(Encoding.UTF8.GetString(raw));
                Guid id;
                if(Manifest==null||(Manifest.schema!=1&&Manifest.schema!=2)||Manifest.extensionMinVersion>2||Manifest.extensionMinVersion<1||Manifest.sequence<1||
                    !Guid.TryParseExact(Manifest.campaignId,"D",out id)||Manifest.baseFiles==null||Manifest.outputs==null)
                    throw new InvalidDataException("This mod requires a compatible Extended Framework version.");
                if(Manifest.campaignId!=id.ToString("D"))throw new InvalidDataException("Campaign IDs must be canonical lowercase GUIDs.");
                if(Manifest.outputs.Any(o=>o==null||string.IsNullOrEmpty(o.path)||string.IsNullOrEmpty(o.payload)))throw new InvalidDataException("Invalid mod output record.");
                ModResolver.ValidateManifest(Manifest);
                var outputs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var item in Manifest.baseFiles)
                { ValidateRuntimePath(item.Key);ValidateHash(item.Value); }
                if(!Manifest.baseFiles.ContainsKey("Crystal Project.exe"))throw new InvalidDataException("Missing game compatibility requirement.");
                foreach(var o in Manifest.outputs)
                {
                    ValidateRuntimePath(o.path); Files.Relative(Path.GetTempPath(),o.payload);ValidateHash(o.sha256);ValidateHash(o.payloadSha256);
                    if(o.bytes<0||o.bytes>1024L*1024*1024||!outputs.Add(o.path)||!unique.Contains(o.payload))throw new InvalidDataException("Invalid campaign output.");
                    if(o.kind!="file"&&o.kind!="delta"&&o.kind!="world")throw new InvalidDataException("Unknown campaign format.");
                    if(o.kind=="delta"&&(o.source==null||!Manifest.baseFiles.ContainsKey(o.source)))throw new InvalidDataException("Delta source is not a verified owned file.");
                }

            }
            catch { if(zip!=null)zip.Dispose();else stream.Dispose();throw; }
        }
        static void ValidateRuntimePath(string path)
        {
            Files.Relative(Path.GetTempPath(),path);
            if(path.StartsWith("Framework/",StringComparison.OrdinalIgnoreCase)||path.Equals("framework-runtime.json",StringComparison.OrdinalIgnoreCase)||path.Equals("active-mods.json",StringComparison.OrdinalIgnoreCase)||path.Equals("ExtendedFramework.Api.dll",StringComparison.OrdinalIgnoreCase)||path.Equals("ExtendedFramework.Runtime.dll",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Mods cannot replace framework controls.");
            if(path.Split('/').Any(p=>p.Equals("Profile",StringComparison.OrdinalIgnoreCase))||path.EndsWith(".sav",StringComparison.OrdinalIgnoreCase)||
                path.Equals("portable.txt",StringComparison.OrdinalIgnoreCase)||path.Equals("profile.txt",StringComparison.OrdinalIgnoreCase)||
                path.Equals("steam_appid.txt",StringComparison.OrdinalIgnoreCase)||path.Equals("extension-receipt.json",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Campaign packages cannot replace profile or launcher controls.");
        }
        static void ValidateHash(string hash) { if(hash==null||!System.Text.RegularExpressions.Regex.IsMatch(hash,"^[0-9a-f]{64}$"))throw new InvalidDataException("Invalid package hash."); }
        public byte[] Read(string path,int max)
        {
            var entry=zip.GetEntry(path);if(entry==null||entry.Length>max)throw new InvalidDataException("Incomplete campaign download: "+path);
            using(var s=entry.Open())return Files.ReadBounded(s,max);
        }
        public byte[] Payload(OutputFile output)
        { if(parts!=null)return owners[output.path].Payload(output); var bytes=Read(output.payload,512*1024*1024);if(Files.Hash(bytes)!=output.payloadSha256)throw new InvalidDataException("Campaign download is damaged: "+output.payload);return bytes; }
        public void Cache(string root)
        {
            if(parts!=null){foreach(var part in parts)part.Cache(root);return;}
            // Steam owns these downloads. A second discoverable copy would survive
            // unsubscribe and silently turn a subscription into a manual install.
            if(SteamWorkshop.IsContentPath(Origin))return;
            var path=Files.Relative(root,"Packages/"+Digest+".hspack");
            if(string.Equals(Path.GetFullPath(Origin.StartsWith("included ",StringComparison.Ordinal)?path+".included":Origin),path,StringComparison.OrdinalIgnoreCase))return;
            if(File.Exists(path))
            {
                try
                {
                    using(var cached=new CampaignPackage(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete),path,new[]{PublisherTrust.PublicKeyFor(PublisherFingerprint,root)}))
                    {if(cached.Digest==Digest){foreach(var item in cached.Manifest.outputs)cached.Payload(item);return;}}
                }
                catch(Exception e)when(e is InvalidDataException||e is IOException||e is System.Security.Cryptography.CryptographicException){ }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    using(var target=new ZipArchive(file,ZipArchiveMode.Create,true))
                    foreach(var entry in zip.Entries)
                    {var next=target.CreateEntry(entry.FullName,CompressionLevel.Optimal);using(var input=entry.Open())using(var output=next.Open())input.CopyTo(output);}
                    file.Flush(true);
                }
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        public CampaignPackage(CampaignManifest manifest,List<CampaignPackage> components,Dictionary<string,CampaignPackage> payloadOwners)
        { Manifest=manifest;parts=components;owners=payloadOwners;Origin="resolved loadout";
          Digest=Files.Hash(Encoding.UTF8.GetBytes("Extended Framework v2\n"+string.Join("\n",components.Select(p=>p.Digest)))); }
        public List<ActiveMod> ActiveMods { get {return (parts??new List<CampaignPackage>{this}).Select(p=>new ActiveMod{
            id=p.Manifest.campaignId,title=p.Manifest.title,version=p.Manifest.version,sequence=p.Manifest.sequence,publisher=p.PublisherFingerprint,
            assembly=p.Manifest.entryAssembly,entryType=p.Manifest.entryType,sha256=string.IsNullOrEmpty(p.Manifest.entryAssembly)?null:p.Manifest.outputs.Single(o=>o.path==p.Manifest.entryAssembly).sha256,
            libraries=p.Manifest.outputs.Where(o=>o.path.StartsWith("Plugins/"+p.Manifest.campaignId+"/",StringComparison.Ordinal)&&o.path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&o.path!=p.Manifest.entryAssembly).Select(o=>new ModLibrary{assembly=o.path,sha256=o.sha256}).ToList()
        }).ToList();} }
        public void Dispose() { if(zip!=null)zip.Dispose(); }
    }
    public static class EngineDelta
    {
        public static void Apply(string source,byte[] delta,string output,long expectedSize)
        {
            using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var reader=new BinaryReader(new MemoryStream(delta)))
            using(var target=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                if(Encoding.ASCII.GetString(reader.ReadBytes(8))!="HSDIFF1\0"||reader.ReadInt32()!=expectedSize)throw new InvalidDataException("Invalid engine patch.");
                var buffer=new byte[65536];
                for(int count=0;count<1000000;count++)
                {
                    int op=reader.ReadByte();if(op==255){if(target.Length!=expectedSize||reader.BaseStream.Position!=reader.BaseStream.Length)throw new InvalidDataException("Incomplete engine patch.");return;}
                    int offset=op==0?reader.ReadInt32():0;int length=reader.ReadInt32();
                    if((op!=0&&op!=1)||length<0||target.Length+length>expectedSize||(op==0&&(offset<0||(long)offset+length>input.Length)))throw new InvalidDataException("Engine patch is out of bounds.");
                    Stream from=op==0?input:reader.BaseStream;if(op==0)input.Position=offset;
                    while(length>0){int n=from.Read(buffer,0,Math.Min(length,buffer.Length));if(n==0)throw new EndOfStreamException();target.Write(buffer,0,n);length-=n;}
                }
                throw new InvalidDataException("Engine patch is too complex.");
            }
        }
    }
    public sealed class ExtensionSession : IDisposable
    {
        readonly FileStream sessionLock;
        readonly string root;
        public ExtensionSession(string destination,string game,IEnumerable<string> steamLibraries)
        {
            root=Path.GetFullPath(destination);game=Path.GetFullPath(game);
            Files.RegularPath(root);Files.RegularPath(game);
            if(Files.Overlap(root,game)||steamLibraries.Any(p=>Files.Overlap(root,p)))throw new IOException("Extension files must stay outside your Steam libraries and vanilla game.");
            Directory.CreateDirectory(root);
            try{sessionLock=new FileStream(Path.Combine(root,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException){throw new IOException("An Extended Framework session is already running or preparing. Close that session before trying again.");}
        }
        public Prepared Prepare(string game,CampaignPackage package,Action<string> status)
        {
            var manifest=package.Manifest;status("Checking your Crystal Project installationâ€¦");
            foreach(var file in manifest.baseFiles)
                if(!Files.Matches(Files.Relative(game,file.Key),file.Value))throw new InvalidDataException("A compatible Crystal Project installation is required. This package supports the tested Windows 1.7.1.3 build. Steam and your saves have not been changed.");
            var profile=Files.Relative(root,"Profiles/"+ModResolver.ProfileId(package));
            Files.RegularPath(profile);Directory.CreateDirectory(profile);Files.ProfileTree(profile);
            var pointer=Path.Combine(profile,"framework-active.json");
            if(!File.Exists(pointer)&&File.Exists(Path.Combine(root,"active.json"))) {
                var legacy=Files.Json.Deserialize<Prepared>(File.ReadAllText(Path.Combine(root,"active.json")));
                if(legacy!=null&&legacy.campaignId==manifest.campaignId&&legacy.profile==profile) Files.AtomicText(pointer,Files.Json.Serialize(legacy));
            }
            if(File.Exists(pointer))
            {
                try
                {
                    Files.RegularPath(pointer);
                    var active=Files.Json.Deserialize<Prepared>(File.ReadAllText(pointer));
                    if(active!=null&&active.campaignId==manifest.campaignId&&active.sequence>manifest.sequence)
                        throw new InvalidDataException("A newer campaign release has already used this profile. Restore that campaign download or update Extension; your saves will not be opened with an older release.");
                    if(active!=null&&active.packageHash==package.Digest&&active.profile==profile&&active.campaignId==manifest.campaignId&&
                        Files.Inside(Path.Combine(root,"Runtimes"),active.runtime)&&VerifyRuntime(active.runtime,profile,package))
                    { ModResolver.CheckVersions(profile,package.ActiveMods);active.mods=package.ActiveMods;active.reused=true;return active; }
                }
                catch(Exception e) when(e is IOException||e is ArgumentException||e is InvalidOperationException) { }
            }
            ModResolver.CheckVersions(profile,package.ActiveMods);
            var stage=Files.Relative(root,"Staging/"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                status("Preparing your isolated mod runtime. First launch onlyâ€¦");
                foreach(var file in manifest.baseFiles)
                {
                    string src=Files.Relative(game,file.Key),dst=Files.Relative(stage,file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));File.Copy(src,dst);
                    if(!Files.Matches(dst,file.Value))throw new IOException("Crystal Project changed during preparation. Wait for Steam to finish updating, then retry.");
                }
                status("Applying the selected campaign and add-ons...");
                foreach(var file in manifest.outputs)
                {
                    string dst=Files.Relative(stage,file.path);Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    var bytes=package.Payload(file);
                    if(File.Exists(dst))File.Delete(dst);
                    if(file.kind=="delta")EngineDelta.Apply(Files.Relative(game,file.source),bytes,dst,file.bytes);
                    else if(file.kind=="world")WorldRecipe.Build(bytes,dst);
                    else File.WriteAllBytes(dst,bytes);
                    if(!Files.Matches(dst,file.sha256,file.bytes))throw new InvalidDataException("Prepared campaign verification failed: "+file.path);
                }
                Directory.CreateDirectory(profile);
                File.WriteAllText(Path.Combine(stage,"profile.txt"),profile+Environment.NewLine,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(stage,"steam_appid.txt"),"1637730",Encoding.ASCII);
                FrameworkKernel.Install(stage,profile,package.ActiveMods,manifest);
                if(!VerifyRuntime(stage,profile,package))throw new InvalidDataException("The completed runtime failed verification.");
                // Persist the verified package before activation. A full/blocked
                // package cache must leave the previous active runtime untouched.
                package.Cache(root);
                var target=Files.Relative(root,"Runtimes/"+package.Digest.Substring(0,16)+"-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                for(int attempt=0;;attempt++) {
                    try {Directory.Move(stage,target);break;}
                    catch(Exception error) when(attempt<8&&(error is IOException||error is UnauthorizedAccessException)) {System.Threading.Thread.Sleep(100);}
                }
                var result=new Prepared{runtime=target,profile=profile,packageHash=package.Digest,campaignId=manifest.campaignId,sequence=manifest.sequence,reused=false,mods=package.ActiveMods};
                Files.AtomicText(Path.Combine(target,"extension-receipt.json"),Files.Json.Serialize(result));
                ModResolver.RecordVersions(profile,package.ActiveMods);
                Files.AtomicText(pointer,Files.Json.Serialize(result));
                Files.AtomicText(Path.Combine(root,"active.json"),Files.Json.Serialize(result));return result;
            }
            finally { if(Directory.Exists(stage))try {DeleteStage(stage);}catch(IOException) { }catch(UnauthorizedAccessException) { } }
        }
        static void DeleteStage(string path)
        {
            // Only a newly created staging tree is eligible for removal. Never follow links.
            Files.RegularPath(path);
            foreach(var d in Directory.EnumerateDirectories(path))DeleteStage(d);
            foreach(var f in Directory.EnumerateFiles(path)){Files.RegularPath(f);File.Delete(f);}Directory.Delete(path);
        }
        static bool VerifyRuntime(string runtime,string profile,CampaignPackage package)
        {
            var manifest=package.Manifest;
            Files.RegularPath(runtime);Files.RegularPath(profile);
            if(!Directory.Exists(runtime)||!Directory.Exists(profile)||File.Exists(Path.Combine(runtime,"portable.txt")))return false;
            var appid=Files.Relative(runtime,"steam_appid.txt");
            if(!File.Exists(appid)||File.ReadAllText(appid)!="1637730")return false;
            var profileFile=Files.Relative(runtime,"profile.txt");
            if(!File.Exists(profileFile)||File.ReadAllText(profileFile).Trim()!=profile)return false;
            var outputs=new HashSet<string>(manifest.outputs.Select(o=>o.path),StringComparer.OrdinalIgnoreCase);
            foreach(var file in manifest.baseFiles)
                if(file.Key!="Crystal Project.exe"&&!outputs.Contains(file.Key)&&!Files.Matches(Files.Relative(runtime,file.Key),file.Value))return false;
            foreach(var file in manifest.outputs)
                if(file.path!="Crystal Project.exe"&&!Files.Matches(Files.Relative(runtime,file.path),file.sha256,file.bytes))return false;
            var mods=Files.Relative(runtime,"Content/Mods");
            if(Directory.Exists(mods))
            {
                // Native mods may include signed custom art. Permit only declared
                // outputs and the directories needed to contain those outputs.
                var modFiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var modDirectories=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var file in manifest.outputs.Where(o=>o.path.StartsWith("Content/Mods/",StringComparison.OrdinalIgnoreCase)))
                {
                    var path=Files.Relative(runtime,file.path);modFiles.Add(path);
                    for(var directory=Path.GetDirectoryName(path);Files.Inside(mods,directory);directory=Path.GetDirectoryName(directory))
                        modDirectories.Add(directory);
                }
                var pending=new Queue<string>();pending.Enqueue(mods);
                while(pending.Count>0)
                foreach(var entry in Directory.EnumerateFileSystemEntries(pending.Dequeue()))
                {
                    // Check before enqueueing so redirected directories are never followed.
                    Files.RegularPath(entry);
                    if((File.GetAttributes(entry)&FileAttributes.Directory)!=0)
                    {
                        if(!modDirectories.Contains(entry))return false;
                        pending.Enqueue(entry);
                    }
                    else if(!modFiles.Contains(entry))return false;
                }
            }
            if(!FrameworkKernel.Verify(runtime,profile,package.ActiveMods,manifest))return false;
            return true;
        }
        public void Play(Prepared prepared,Action<string> status)
        {
            Files.RegularPath(prepared.runtime);Files.RegularPath(prepared.profile);
            Files.ProfileTree(prepared.profile);
            if(!Directory.Exists(prepared.profile)||File.Exists(Path.Combine(prepared.runtime,"portable.txt"))||File.ReadAllText(Path.Combine(prepared.runtime,"profile.txt")).Trim()!=prepared.profile)
                throw new IOException("The campaign profile changed. Restart Extension to repair its runtime.");
            status("Starting your selected mod loadoutâ€¦");
            WindowsGame.Run(Path.Combine(prepared.runtime,"Crystal Project.exe"),prepared.runtime,sessionLock);
        }
        public void Dispose(){sessionLock.Dispose();}
    }
    static class WindowsGame
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup
        {public int cb;public string reserved,desktop,title;public int x,y,width,height,xChars,yChars,fill,flags;public short show,reservedBytes;public IntPtr reservedPtr,input,output,error;}
        [StructLayout(LayoutKind.Sequential)] struct ProcessInfo {public IntPtr process,thread;public int pid,tid;}
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateProcess(string app,StringBuilder command,IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref Startup startup,out ProcessInfo process);
        [DllImport("kernel32.dll",SetLastError=true)]static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
        [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
        public static void Run(string exe,string cwd,FileStream sessionLock)
        {
            var handle=sessionLock.SafeFileHandle.DangerousGetHandle();
            if(!SetHandleInformation(handle,1,1))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var startup=new Startup{cb=Marshal.SizeOf(typeof(Startup))};ProcessInfo child;
            bool started;
            try{started=CreateProcess(exe,new StringBuilder("\""+exe+"\""),IntPtr.Zero,IntPtr.Zero,true,0,IntPtr.Zero,cwd,ref startup,out child);}
            finally{SetHandleInformation(handle,1,0);}
            if(!started)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(child.thread);
            // The actual game inherits the exclusive lock handle. It remains held
            // even if the launcher dies, until that game process exits.
            try{if(WaitForSingleObject(child.process,uint.MaxValue)!=0)throw new IOException("Could not wait for the campaign process.");}
            finally{CloseHandle(child.process);}
        }
    }
}
