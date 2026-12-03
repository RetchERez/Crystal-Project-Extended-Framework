using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ExtendedFramework.Launcher
{
    public sealed class ActiveMod
    {
        public string id,title,version,assembly,entryType,sha256,publisher;
        public int sequence;
        public List<ModLibrary> libraries;
    }
    public sealed class ModLibrary {public string assembly,sha256;}
    public static class ModResolver
    {
        public static string Kind(CampaignManifest m) { return m.schema==1?"campaign":m.packageType; }
        public static void ValidateManifest(CampaignManifest m)
        {
            if(m.nativeNoticeId!=null) {ValidateId(m.nativeNoticeId);if(m.nativeNoticeId==m.campaignId)throw new InvalidDataException("A vanilla notice needs a distinct identity.");}
            if(string.IsNullOrWhiteSpace(m.title)||m.title.Length>120||string.IsNullOrWhiteSpace(m.version)||m.version.Length>40)
                throw new InvalidDataException("A mod needs a bounded title and version.");
            if(m.schema==1)return;
            if((m.packageType!="campaign"&&m.packageType!="plugin")||m.apiVersion!=1)
                throw new InvalidDataException("Unsupported package kind or plugin API version.");
            foreach(var id in (m.conflicts??new List<string>()).Concat(m.supportedCampaigns??new List<string>()))ValidateId(id);
            var dependencies=m.dependencies??new List<ModDependency>();
            if(dependencies.Count>128||dependencies.Any(d=>d==null||d.minSequence<1))throw new InvalidDataException("Invalid mod dependency.");
            foreach(var dependency in dependencies)ValidateId(dependency.id);
            if(dependencies.GroupBy(d=>d.id,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))throw new InvalidDataException("Duplicate dependency.");
            if(m.packageType=="plugin"&&m.outputs.Any(o=>o.path.Equals("Crystal Project.exe",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Only the campaign can replace the game engine. Add-ons use the framework code API.");
            bool code=!string.IsNullOrEmpty(m.entryAssembly);
            if(code!=!string.IsNullOrEmpty(m.entryType)||m.packageType=="plugin"&&!code)throw new InvalidDataException("A code add-on needs an assembly and entry type.");
            if(code)
            {
                string prefix="Plugins/"+m.campaignId+"/";
                if(!m.entryAssembly.StartsWith(prefix,StringComparison.Ordinal)||!m.entryAssembly.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||
                    !m.outputs.Any(o=>o.path==m.entryAssembly&&o.kind=="file"))throw new InvalidDataException("Plugin entry assembly must be an authored DLL beneath "+prefix);
                if(m.packageType=="plugin"&&m.outputs.Any(o=>!o.path.StartsWith(prefix,StringComparison.Ordinal)))throw new InvalidDataException("Code package files must stay in their own Plugins directory.");
            }
        }
        static void ValidateId(string id) {Guid value;if(!Guid.TryParseExact(id,"D",out value)||id!=value.ToString("D"))throw new InvalidDataException("Mod IDs must be canonical GUIDs.");}
        public static CampaignPackage Resolve(CampaignPackage campaign,IEnumerable<string> requested,IEnumerable<CampaignPackage> catalog)
        {
            if(Kind(campaign.Manifest)!="campaign")throw new InvalidDataException("Select exactly one campaign.");
            var all=catalog.ToList();
            var chosen=new Dictionary<string,CampaignPackage>(StringComparer.OrdinalIgnoreCase);
            var visiting=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ordered=new List<CampaignPackage>();
            Action<CampaignPackage> visit=null;
            visit=package=> {
                var m=package.Manifest;
                if(visiting.Contains(m.campaignId))throw new InvalidDataException("Dependency cycle at "+m.title);
                CampaignPackage prior;
                if(chosen.TryGetValue(m.campaignId,out prior)) {if(prior.Digest!=package.Digest)throw new InvalidDataException("Incompatible versions requested for "+m.title);return;}
                if(m.campaignId!=campaign.Manifest.campaignId&&Kind(m)!="plugin")throw new InvalidDataException("Only one campaign may be active.");
                if(m.supportedCampaigns!=null&&m.supportedCampaigns.Count>0&&!m.supportedCampaigns.Contains(campaign.Manifest.campaignId))throw new InvalidDataException(m.title+" does not support the selected campaign.");
                visiting.Add(m.campaignId);
                foreach(var dependency in m.dependencies??new List<ModDependency>()) {
                    var options=all.Where(p=>p.Manifest.campaignId==dependency.id&&p.Manifest.sequence>=dependency.minSequence).OrderByDescending(p=>p.Manifest.sequence).ToList();
                    if(options.Count==0)throw new InvalidDataException("Missing dependency "+dependency.id+" (sequence "+dependency.minSequence+") for "+m.title);
                    if(options.Select(p=>p.PublisherFingerprint).Distinct().Count()>1)throw new InvalidDataException("Conflicting publishers claim mod ID "+dependency.id);
                    visit(options[0]);
                }
                visiting.Remove(m.campaignId);chosen.Add(m.campaignId,package);ordered.Add(package);
            };
            visit(campaign);
            foreach(var id in requested.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s=>s,StringComparer.Ordinal)) {
                ValidateId(id);
                var candidates=all.Where(p=>p.Manifest.campaignId==id).OrderByDescending(p=>p.Manifest.sequence).ToList();
                if(candidates.Count==0)throw new InvalidDataException("Selected add-on is not installed or trusted: "+id);
                if(candidates.Select(p=>p.PublisherFingerprint).Distinct().Count()>1)throw new InvalidDataException("Conflicting publishers claim mod ID "+id);
                visit(candidates[0]);
            }
            foreach(var part in ordered)foreach(var id in part.Manifest.conflicts??new List<string>())
                if(chosen.ContainsKey(id))throw new InvalidDataException(part.Manifest.title+" conflicts with "+chosen[id].Manifest.title);
            var inputs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var owners=new Dictionary<string,CampaignPackage>(StringComparer.OrdinalIgnoreCase);
            var outputs=new List<OutputFile>();
            foreach(var part in ordered) {
                foreach(var item in part.Manifest.baseFiles) {string old;if(inputs.TryGetValue(item.Key,out old)&&old!=item.Value)throw new InvalidDataException("Mods require different owned game builds: "+item.Key);inputs[item.Key]=item.Value;}
                foreach(var output in part.Manifest.outputs) {if(owners.ContainsKey(output.path))throw new InvalidDataException("Two mods replace the same runtime path: "+output.path);owners.Add(output.path,part);outputs.Add(output);}
            }
            return new CampaignPackage(new CampaignManifest{schema=2,extensionMinVersion=2,apiVersion=1,packageType="campaign",
                campaignId=campaign.Manifest.campaignId,title=campaign.Manifest.title,version=campaign.Manifest.version,sequence=campaign.Manifest.sequence,baseFiles=inputs,outputs=outputs},ordered,owners);
        }
        public static string ProfileId(CampaignPackage package)
        {
            var ids=package.ActiveMods.Select(m=>m.id).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
            return package.Manifest.campaignId+(ids.Length==1?"":"-"+Files.Hash(Encoding.UTF8.GetBytes(string.Join("\n",ids))).Substring(0,16));
        }
        public static void CheckVersions(string profile,List<ActiveMod> mods)
        {
            var publisherPath=Path.Combine(profile,"framework-publishers.json");Files.RegularPath(publisherPath);
            if(File.Exists(publisherPath)) {
                var publishers=Files.Json.Deserialize<Dictionary<string,string>>(File.ReadAllText(publisherPath));
                foreach(var mod in mods) {string publisher;if(publishers.TryGetValue(mod.id,out publisher)&&publisher!=mod.publisher)throw new InvalidDataException("Publisher changed for "+mod.title+". Existing saves will not be opened by a different publisher automatically.");}
            }
            string path=Path.Combine(profile,"framework-versions.json");Files.RegularPath(path);
            if(!File.Exists(path))return;
            var prior=Files.Json.Deserialize<Dictionary<string,int>>(File.ReadAllText(path));
            foreach(var mod in mods) {int sequence;if(prior!=null&&prior.TryGetValue(mod.id,out sequence)&&sequence>mod.sequence)throw new InvalidDataException("A newer version of "+mod.title+" has already used this save profile. Update the mod before continuing.");}
        }
        public static void RecordVersions(string profile,List<ActiveMod> mods)
        {
            Files.AtomicText(Path.Combine(profile,"framework-publishers.json"),Files.Json.Serialize(mods.ToDictionary(m=>m.id,m=>m.publisher)));
            Files.AtomicText(Path.Combine(profile,"framework-versions.json"),Files.Json.Serialize(mods.ToDictionary(m=>m.id,m=>m.sequence)));
        }
    }
}
