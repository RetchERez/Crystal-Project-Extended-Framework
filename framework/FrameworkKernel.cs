using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ExtendedFramework.Launcher
{
    public static class FrameworkKernel
    {
        static readonly string[] Binaries={"ExtendedFramework.Api.dll","ExtendedFramework.Runtime.dll","Framework/Tools/ExtendedFramework.Bootstrap.exe","Framework/Tools/Mono.Cecil.dll"};
        static byte[] Resource(string name)
        {using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kernel."+Path.GetFileName(name))) {if(stream==null)throw new InvalidDataException("Framework kernel resource missing: "+name);return Files.ReadBounded(stream,8*1024*1024);}}
        static string InputHash(CampaignManifest manifest)
        {var output=manifest.outputs.SingleOrDefault(o=>o.path.Equals("Crystal Project.exe",StringComparison.OrdinalIgnoreCase));return output==null?manifest.baseFiles["Crystal Project.exe"]:output.sha256;}
        static string Configuration(string profile,List<ActiveMod> mods)
        {return Files.Json.Serialize(new{apiVersion=1,profile=profile,mods=mods});}
        public static void Install(string runtime,string profile,List<ActiveMod> mods,CampaignManifest manifest)
        {
            foreach(var path in Binaries) {var target=Files.Relative(runtime,path);Directory.CreateDirectory(Path.GetDirectoryName(target));File.WriteAllBytes(target,Resource(path));}
            var engine=Files.Relative(runtime,"Crystal Project.exe");
            if(!Files.Matches(engine,InputHash(manifest)))throw new InvalidDataException("Campaign engine differs before framework bootstrap.");
            var input=Files.Relative(runtime,"Framework/Engine.input.bin");File.Copy(engine,input);
            var output=Files.Relative(runtime,"Framework/Engine.patched.exe");Patch(runtime,input,output);
            File.Delete(engine);File.Move(output,engine);
            File.WriteAllText(Files.Relative(runtime,"framework-runtime.json"),Configuration(profile,mods));
            File.WriteAllText(Files.Relative(runtime,"active-mods.json"),Files.Json.Serialize(mods));
        }
        static void Patch(string runtime,string input,string output)
        {
            var executable=Files.Relative(runtime,"Framework/Tools/ExtendedFramework.Bootstrap.exe");
            var info=new ProcessStartInfo(executable,"\""+input+"\" \""+output+"\" \""+Files.Relative(runtime,"ExtendedFramework.Runtime.dll")+"\"")
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=runtime};
            using(var process=Process.Start(info)) {
                var stdout=process.StandardOutput.ReadToEnd();var error=process.StandardError.ReadToEnd();
                if(!process.WaitForExit(30000)){process.Kill();throw new IOException("Framework bootstrap timed out.");}
                if(process.ExitCode!=0)throw new InvalidDataException("Framework bootstrap failed: "+error+stdout);
            }
        }
        public static bool Verify(string runtime,string profile,List<ActiveMod> mods,CampaignManifest manifest)
        {
            var allowedCode=new HashSet<string>(manifest.baseFiles.Keys.Concat(manifest.outputs.Select(o=>o.path)).Concat(Binaries),StringComparer.OrdinalIgnoreCase);
            foreach(var file in Directory.EnumerateFiles(runtime,"*",SearchOption.AllDirectories)) {
                Files.RegularPath(file);
                if((file.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))&&!allowedCode.Contains(file.Substring(runtime.Length+1).Replace('\\','/')))return false;
            }
            foreach(var path in Binaries)if(!Files.Matches(Files.Relative(runtime,path),Files.Hash(Resource(path))))return false;
            var config=Files.Relative(runtime,"framework-runtime.json");var active=Files.Relative(runtime,"active-mods.json");
            if(!File.Exists(config)||File.ReadAllText(config)!=Configuration(profile,mods)||!File.Exists(active)||File.ReadAllText(active)!=Files.Json.Serialize(mods))return false;
            var input=Files.Relative(runtime,"Framework/Engine.input.bin");if(!Files.Matches(input,InputHash(manifest)))return false;
            var expected=Files.Relative(runtime,"Framework/verify-"+Guid.NewGuid().ToString("N")+".exe");
            try {Patch(runtime,input,expected);return Files.Matches(Files.Relative(runtime,"Crystal Project.exe"),Files.HashFile(expected));}
            finally {if(File.Exists(expected))File.Delete(expected);}
        }
    }
}
