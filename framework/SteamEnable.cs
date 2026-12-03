using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace ExtendedFramework.Launcher
{
    public static class SteamEnable
    {
        public static object Prepare(string root)
        {
            // A stable path survives Workshop updates. Do not edit Steam config or any owned file.
            var current=Assembly.GetExecutingAssembly().Location;
            var target=Files.Relative(root,"Framework/Extended Framework.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            var hash=Files.HashFile(current);
            if(!Files.Matches(target,hash)) {
                var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";File.Copy(current,temp);
                try {if(File.Exists(target))File.Replace(temp,target,null);else File.Move(temp,target);}
                finally {if(File.Exists(temp))File.Delete(temp);}
            }
            if(!Files.Matches(target,hash))throw new IOException("The framework copy could not be verified.");
            if(WorkshopUpdates.Verify(current)) {
                var sourceDirectory=Path.GetDirectoryName(current);var destinationDirectory=Path.GetDirectoryName(target);
                foreach(var name in new[]{WorkshopUpdates.ManifestName,WorkshopUpdates.SignatureName}) {
                    var source=Path.Combine(sourceDirectory,name);var destination=Path.Combine(destinationDirectory,name);
                    if(!source.Equals(destination,StringComparison.OrdinalIgnoreCase))File.Copy(source,destination,true);
                }
            }
            string option="\""+target+"\" --steam %command%";
            Files.AtomicText(Files.Relative(root,"Framework/STEAM LAUNCH OPTION.txt"),option+Environment.NewLine);
            return new Dictionary<string,object>{{"launcher",target},{"launchOption",option},{"steamConfigurationChanged",false},{"gameLaunched",false}};
        }
    }
}
