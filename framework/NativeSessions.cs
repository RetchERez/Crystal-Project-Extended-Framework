using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ExtendedFramework.Launcher
{
    public sealed class NativePackageInfo {public string id,title,version,kind,noticeId;}
    public sealed class NativeCatalog {public int schema=1;public string currentCampaign;public string[] currentMods;public List<NativePackageInfo> packages;}
    public sealed class NativeSwitchRequest {public string nonce,sourceCampaign,campaign;public string[] mods;}
    public sealed class NativeSession {public string nonce,sourceCampaign;}
    public static class NativeSessions
    {
        public const string StockCampaign="4b3887af-245f-4bee-8356-33c0ec6e3e3a";
        static readonly string[] Tables={"Abilities","Animations","Biomes","Difficulties","Equipment","Genders","Items","Jobs","Monsters","Passives","Recipes","Sparks","Statuses","Troops","Entities"};
        public static void Begin(Prepared prepared,IEnumerable<CampaignPackage> available)
        {
            var catalog=new NativeCatalog{currentCampaign=prepared.campaignId,currentMods=prepared.mods.Where(m=>m.id!=prepared.campaignId).Select(m=>m.id).ToArray(),
                packages=available.GroupBy(p=>p.Manifest.campaignId).Select(g=>g.OrderByDescending(p=>p.Manifest.sequence).First())
                    .Select(p=>new NativePackageInfo{id=p.Manifest.campaignId,title=p.Manifest.title,version=p.Manifest.version,kind=ModResolver.Kind(p.Manifest),noticeId=p.Manifest.nativeNoticeId}).ToList()};
            // Only the catalog belongs here. Native data files remain inside each private runtime.
            foreach(var package in catalog.packages) {
                var record=new Dictionary<string,object>{{"ID",package.id},{"Title",package.title},{"Version",package.version},
                    {"Author","Extended Framework package"},{"Description","Loaded by Extended Framework. Campaigns and add-ons use separate save profiles."},
                    {"EditorVersion",35},{"Timestamp","2026-11-20T00:00:00Z"},{"System",null}};
                foreach(var table in Tables)record.Add(table,new object[0]);
                Files.AtomicText(Files.Relative(prepared.runtime,"Framework/Native Catalog/"+package.id+".json"),Files.Json.Serialize(record));
            }
            Files.AtomicText(Files.Relative(prepared.runtime,"framework-catalog.json"),Files.Json.Serialize(catalog));
            Files.AtomicText(Files.Relative(prepared.runtime,"framework-session.json"),Files.Json.Serialize(new NativeSession{nonce=Guid.NewGuid().ToString("D"),sourceCampaign=prepared.campaignId}));
            var request=Files.Relative(prepared.runtime,"framework-switch-request.json");if(File.Exists(request))File.Delete(request);
        }
        public static NativeSwitchRequest Consume(Prepared prepared)
        {
            var path=Files.Relative(prepared.runtime,"framework-switch-request.json");if(!File.Exists(path))return null;
            if(new FileInfo(path).Length>32768)throw new InvalidDataException("Native mod selection is too large.");
            var session=Files.Json.Deserialize<NativeSession>(File.ReadAllText(Files.Relative(prepared.runtime,"framework-session.json")));
            var request=Files.Json.Deserialize<NativeSwitchRequest>(File.ReadAllText(path));
            if(request==null||session==null||request.nonce!=session.nonce||request.sourceCampaign!=prepared.campaignId||session.sourceCampaign!=prepared.campaignId)
                throw new InvalidDataException("Invalid or stale native mod-selection request.");
            Guid id;if(!Guid.TryParseExact(request.campaign,"D",out id)||id.ToString("D")!=request.campaign||request.mods==null||request.mods.Length>128)
                throw new InvalidDataException("Invalid native campaign selection.");
            foreach(var mod in request.mods)if(!Guid.TryParseExact(mod,"D",out id)||mod!=id.ToString("D"))throw new InvalidDataException("Invalid native add-on selection.");
            return request;
        }
    }
}
