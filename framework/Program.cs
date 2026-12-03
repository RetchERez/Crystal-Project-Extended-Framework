using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Threading.Tasks;

[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
namespace ExtendedFramework.Launcher
{
    static class Program
    {
        internal static readonly string DefaultRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Crystal Project Extension");
        static Dictionary<string,string> Parse(string[] args)
        {
            var result=new Dictionary<string,string>();
            for(int i=0;i<args.Length;i++) {
                string value=args[i];
                if(value=="--steam") {
                    result.Add(value,"true");
                    if(i+1<args.Length&&!args[i+1].StartsWith("--",StringComparison.Ordinal)) {string original=args[++i];if(!original.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Steam must pass the original Crystal Project command.");result["--game"]=Path.GetDirectoryName(Path.GetFullPath(original));}
                }
                else if(new[]{"--headless","--prepare-only","--list","--enable-steam","--setup","--manage","--no-framework-update"}.Contains(value))result.Add(value,"true");
                else if(new[]{"--game","--root","--package","--report","--campaign","--mods","--trust-key"}.Contains(value)&&i+1<args.Length) {
                    string next=args[++i];
                    if(next.IndexOfAny(new[]{'\n','\r'})>=0)throw new ArgumentException("Newlines are not allowed in options.");
                    if(value=="--package"&&result.ContainsKey(value))result[value]+="\n"+next;else result.Add(value,next);
                }
                else throw new ArgumentException("Unknown or incomplete Extended Framework option: "+value);
            }
            return result;
        }
        static string Option(Dictionary<string,string> options,string key,string fallback=null) {string value;return options.TryGetValue(key,out value)?value:fallback;}
        static string Root(Dictionary<string,string> options) {return Path.GetFullPath(Option(options,"--root",DefaultRoot));}
        static string[] SelectedMods(Dictionary<string,string> options) {return Option(options,"--mods","").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);}
        internal sealed class Catalog:IDisposable
        {
            public readonly List<CampaignPackage> Packages=new List<CampaignPackage>();
            public readonly List<string> Diagnostics=new List<string>();
            public void Dispose() {foreach(var package in Packages)package.Dispose();}
        }
        internal static Catalog ReadCatalog(Dictionary<string,string> options)
        {
            var root=Root(options);Files.RegularPath(root);var keys=PublisherTrust.Keys(root);
            var explicitPaths=Option(options,"--package","").Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).ToArray();
            var paths=new List<string>(explicitPaths);
            paths.AddRange(Discovery.Packages(Discovery.Libraries()));
            var launcherDirectory=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            foreach(var directory in new[]{launcherDirectory,Path.Combine(launcherDirectory,"Packages"),Path.Combine(root,"Packages")}) {
                Files.RegularPath(directory);if(!Directory.Exists(directory))continue;
                paths.AddRange(Directory.GetFiles(directory,"*.hspack"));paths.AddRange(Directory.GetFiles(directory,"*.efmod"));
            }
            var result=new Catalog();
            try {
                foreach(var path in paths.Distinct(StringComparer.OrdinalIgnoreCase).Take(512)) {
                    CampaignPackage candidate=null;
                    try {
                        Files.RegularPath(path);
                        candidate=new CampaignPackage(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete),path,keys);
                        if(!result.Packages.Any(p=>p.Digest==candidate.Digest)){result.Packages.Add(candidate);candidate=null;}
                    }
                    catch(Exception error) when(error is IOException||error is InvalidDataException||error is ArgumentException||error is InvalidOperationException||error is UnauthorizedAccessException||error is System.Security.Cryptography.CryptographicException) {
                        if(explicitPaths.Contains(Path.GetFullPath(path),StringComparer.OrdinalIgnoreCase))throw;
                        result.Diagnostics.Add(Path.GetFileName(path)+": "+error.Message);
                    }
                    finally {if(candidate!=null)candidate.Dispose();}
                }
                return result;
            }
            catch {result.Dispose();throw;}
        }
        static object CatalogReport(Catalog catalog)
        {return new{framework="Extended Framework",version=2,apiVersion=1,mods=catalog.Packages.Select(p=>new{id=p.Manifest.campaignId,title=p.Manifest.title,version=p.Manifest.version,sequence=p.Manifest.sequence,kind=ModResolver.Kind(p.Manifest),publisher=p.PublisherFingerprint}).ToArray(),diagnostics=catalog.Diagnostics};}
        static void LoadSelection(Dictionary<string,string> options)
        {
            if(!options.ContainsKey("--campaign")||options.ContainsKey("--mods"))return;
            Guid id;if(!Guid.TryParseExact(options["--campaign"],"D",out id))throw new ArgumentException("Campaign ID must be a GUID.");
            var path=Files.Relative(Root(options),"Selections/"+id.ToString("D")+".json");
            if(File.Exists(path))options["--mods"]=string.Join(",",Files.Json.Deserialize<string[]>(File.ReadAllText(path)));
        }
        static void SaveSelection(Dictionary<string,string> options)
        {
            if(!options.ContainsKey("--campaign"))return;
            Guid id;if(!Guid.TryParseExact(options["--campaign"],"D",out id))throw new ArgumentException("Campaign ID must be a GUID.");
            Files.AtomicText(Files.Relative(Root(options),"Selections/"+id.ToString("D")+".json"),Files.Json.Serialize(SelectedMods(options)));
            if(options.ContainsKey("--steam")&&!options.ContainsKey("--prepare-only")&&
                !(options.ContainsKey("--automatic-selection")&&id.ToString("D")==NativeSessions.StockCampaign))
                Files.AtomicText(Files.Relative(Root(options),"Framework/native-selection.json"),Files.Json.Serialize(new NativeSwitchRequest{campaign=id.ToString("D"),mods=SelectedMods(options)}));
        }
        static void LoadNativeSelection(Dictionary<string,string> options)
        {
            if(options.ContainsKey("--campaign"))return;
            string selected=Files.Relative(Root(options),"Framework/native-selection.json");
            var prior=File.Exists(selected)?Files.Json.Deserialize<NativeSwitchRequest>(File.ReadAllText(selected)):null;
            using(var catalog=ReadCatalog(options)) {
                var available=catalog.Packages.Where(p=>ModResolver.Kind(p.Manifest)=="campaign").Select(p=>p.Manifest.campaignId).Distinct().ToArray();
                Guid id;
                if(prior!=null&&Guid.TryParseExact(prior.campaign,"D",out id)&&prior.campaign==id.ToString("D")&&available.Contains(prior.campaign)) {
                    options["--campaign"]=prior.campaign;return;
                }
                var explicitPaths=Option(options,"--package","").Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).ToArray();
                var candidates=catalog.Packages.Where(p=>ModResolver.Kind(p.Manifest)=="campaign"&&p.Manifest.campaignId!=NativeSessions.StockCampaign&&
                    (explicitPaths.Length==0||explicitPaths.Contains(Path.GetFullPath(p.Origin),StringComparer.OrdinalIgnoreCase)))
                    .Select(p=>p.Manifest.campaignId).Distinct().ToArray();
                options["--automatic-selection"]="true";
                options["--campaign"]=candidates.Length==1?candidates[0]:NativeSessions.StockCampaign;
            }
        }
        static void CheckSetupDownloads(Dictionary<string,string> options)
        {
            using(var catalog=ReadCatalog(options)) {
                var campaigns=catalog.Packages.Where(p=>ModResolver.Kind(p.Manifest)=="campaign").OrderByDescending(p=>p.Manifest.campaignId==NativeSessions.StockCampaign).ToList();
                if(campaigns.Count==0)throw new InvalidOperationException("Wait for your Framework and campaign downloads to finish, then try Enable again.");
                var libraries=Discovery.Libraries();Exception last=null;
                foreach(var campaign in campaigns)try{Discovery.Game(libraries,campaign.Manifest);return;}catch(InvalidOperationException error){last=error;}
                throw last??new InvalidOperationException("Install the supported Crystal Project build in Steam before enabling Framework.");
            }
        }
        static Prepared Run(Dictionary<string,string> options,Action<string> status,Action ready)
        {
            while(true) {
                var prepared=RunOnce(options,status,ready);
                if(options.ContainsKey("--prepare-only"))return prepared;
                var request=NativeSessions.Consume(prepared);if(request==null)return prepared;
                options.Remove("--automatic-selection");
                options["--campaign"]=request.campaign;options["--mods"]=string.Join(",",request.mods);
                options.Remove("--package");status("Applying the in-game mod selection...");
            }
        }
        static Prepared RunOnce(Dictionary<string,string> options,Action<string> status,Action ready)
        {
            var root=Root(options);var libraries=Discovery.Libraries();var explicitGame=Option(options,"--game");
            if(explicitGame!=null) {
                var parent=Directory.GetParent(Path.GetFullPath(explicitGame));
                if(parent!=null&&parent.Name.Equals("common",StringComparison.OrdinalIgnoreCase)&&parent.Parent!=null&&parent.Parent.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase))libraries.Add(parent.Parent.Parent.FullName);
            }
            using(var catalog=ReadCatalog(options)) {
                string id=Option(options,"--campaign");
                var campaigns=catalog.Packages.Where(p=>ModResolver.Kind(p.Manifest)=="campaign").ToList();
                if(id==null) {var ids=campaigns.Select(p=>p.Manifest.campaignId).Distinct().ToArray();if(ids.Length!=1)throw new InvalidDataException("Select a campaign with --campaign, or open Extended Framework normally.");id=ids[0];}
                var versions=campaigns.Where(p=>p.Manifest.campaignId==id).OrderByDescending(p=>p.Manifest.sequence).ToList();
                var explicitPaths=Option(options,"--package","").Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).ToArray();
                var explicitCampaigns=versions.Where(p=>explicitPaths.Contains(Path.GetFullPath(p.Origin),StringComparer.OrdinalIgnoreCase)).ToList();
                if(explicitCampaigns.Count>0)versions=explicitCampaigns;
                if(versions.Count==0)throw new InvalidDataException("Selected campaign is not installed or trusted. Install its package and trust its publisher first.");
                if(versions.Select(p=>p.PublisherFingerprint).Distinct().Count()>1)throw new InvalidDataException("Conflicting publishers claim the campaign ID.");
                Exception last=null;
                foreach(var version in versions) {
                    ExtensionSession session=null;
                    try {
                        using(var loadout=ModResolver.Resolve(version,SelectedMods(options),catalog.Packages)) {
                            var game=explicitGame??Discovery.Game(libraries,loadout.Manifest);
                            session=new ExtensionSession(root,game,libraries);
                            var prepared=session.Prepare(game,loadout,status);
                            NativeSessions.Begin(prepared,catalog.Packages);
                            SaveSelection(options);
                            var report=Option(options,"--report");if(report!=null)Files.AtomicText(Path.GetFullPath(report),Files.Json.Serialize(prepared));
                            if(!options.ContainsKey("--prepare-only")){ready();session.Play(prepared,status);}
                            return prepared;
                        }
                    }
                    catch(Exception error) when(error is IOException||error is InvalidDataException||error is InvalidOperationException) {last=error;if(options.ContainsKey("--package"))throw;status("Checking compatible installed versions…");}
                    finally {if(session!=null)session.Dispose();}
                }
                throw last??new InvalidDataException("No compatible campaign loadout is available.");
            }
        }
        [STAThread]static int Main(string[] args)
        {
            Dictionary<string,string> options=null;
            try {
                options=Parse(args);
                if(options.ContainsKey("--steam")&&!options.ContainsKey("--headless")&&!options.ContainsKey("--prepare-only")&&!options.ContainsKey("--list")&&!options.ContainsKey("--enable-steam")&&WorkshopUpdates.TryHandoff(args))return 0;
                if(options.ContainsKey("--steam"))LoadNativeSelection(options);
                LoadSelection(options);
                bool visualStylesReady=false;
                if((options.ContainsKey("--enable-steam")||options.ContainsKey("--setup"))&&
                    (options.ContainsKey("--headless")||options.ContainsKey("--prepare-only")||options.ContainsKey("--list"))) {
                    var setup=SteamEnable.Prepare(Root(options));string json=Files.Json.Serialize(setup);
                    if(options.ContainsKey("--report"))Files.AtomicText(Path.GetFullPath(options["--report"]),json);
                    Console.WriteLine(json);
                    return 0;
                }
                if(SteamSetupWindow.ShouldShow(options,args.Length)) {
                    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);visualStylesReady=true;
                    using(var setup=new SteamSetupWindow(Root(options),new SystemSteamSetupPlatform(Root(options),()=>CheckSetupDownloads(options)))) {
                        setup.ShowDialog();if(!setup.PlayRequested)return 0;
                    }
                    options.Remove("--setup");options.Remove("--enable-steam");
                    options["--steam"]="true";LoadNativeSelection(options);LoadSelection(options);
                }
                if(options.ContainsKey("--trust-key"))PublisherTrust.Import(Root(options),options["--trust-key"]);
                if(options.ContainsKey("--list")) {using(var catalog=ReadCatalog(options)) {var report=Files.Json.Serialize(CatalogReport(catalog));Console.WriteLine(report);if(options.ContainsKey("--report"))Files.AtomicText(Path.GetFullPath(options["--report"]),report);}return 0;}
                if(options.ContainsKey("--headless")||options.ContainsKey("--prepare-only")) {Run(options,Console.WriteLine,()=>{});return 0;}
                if(!visualStylesReady){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);}
                string campaign=Option(options,"--campaign");
                if(campaign==null&&options.ContainsKey("--manage")) {
                    using(var picker=new ModPicker(options)) {if(picker.ShowDialog()!=DialogResult.OK)return 0;options["--campaign"]=picker.Campaign;options["--mods"]=picker.Addons;}
                }
                if(!options.ContainsKey("--campaign"))options["--campaign"]=NativeSessions.StockCampaign;
                LoadSelection(options);Application.Run(new LaunchWindow(options));return 0;
            }
            catch(Exception error) {
                if(options!=null&&options.ContainsKey("--report"))Files.AtomicText(Path.GetFullPath(options["--report"]),Files.Json.Serialize(new{error=error.Message}));
                if(args.Contains("--headless")||args.Contains("--prepare-only")||args.Contains("--list"))Console.Error.WriteLine(error.Message);
                else MessageBox.Show(error.Message,"Extended Framework",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return 1;
            }
        }
        sealed class ModPicker:Form
        {
            readonly ComboBox campaigns=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Left=20,Top=50,Width=540};
            readonly CheckedListBox addons=new CheckedListBox{Left=20,Top=110,Width=540,Height=180,CheckOnClick=true};
            readonly Catalog catalog;
            public string Campaign,Addons;
            sealed class Row {public CampaignPackage Package;public override string ToString(){return Package.Manifest.title+"  "+Package.Manifest.version;}}
            public ModPicker(Dictionary<string,string> options) {
                catalog=ReadCatalog(options);Text="Extended Framework - active mods";ClientSize=new Size(580,390);StartPosition=FormStartPosition.CenterScreen;
                Controls.Add(new Label{Text="Campaign",Left=20,Top=25,AutoSize=true});Controls.Add(campaigns);
                Controls.Add(new Label{Text="Compatible add-ons (required dependencies are added automatically)",Left=20,Top=85,AutoSize=true});Controls.Add(addons);
                foreach(var group in catalog.Packages.Where(p=>ModResolver.Kind(p.Manifest)=="campaign").GroupBy(p=>p.Manifest.campaignId))campaigns.Items.Add(new Row{Package=group.OrderByDescending(p=>p.Manifest.sequence).First()});
                campaigns.SelectedIndexChanged+=(s,e)=>RefreshAddons();if(campaigns.Items.Count>0)campaigns.SelectedIndex=0;
                var start=new Button{Text="Start selected mods",Left=340,Top=315,Width=220,Height=38};start.Click+=(s,e)=>{if(campaigns.SelectedItem==null)return;Campaign=((Row)campaigns.SelectedItem).Package.Manifest.campaignId;Addons=string.Join(",",addons.CheckedItems.Cast<Row>().Select(r=>r.Package.Manifest.campaignId));DialogResult=DialogResult.OK;Close();};Controls.Add(start);
                Controls.Add(new Label{Text="Normal Steam Play stays vanilla. Each campaign/loadout has separate saves.",Left=20,Top=365,Width=550});
                if(catalog.Diagnostics.Count>0)Controls.Add(new Label{Text="Some packages were rejected. Use --list for details.",Left=20,Top=295,Width=550});
                FormClosed+=(s,e)=>catalog.Dispose();
            }
            void RefreshAddons() {addons.Items.Clear();var campaign=((Row)campaigns.SelectedItem).Package.Manifest.campaignId;foreach(var group in catalog.Packages.Where(p=>ModResolver.Kind(p.Manifest)=="plugin").GroupBy(p=>p.Manifest.campaignId)) {var package=group.OrderByDescending(p=>p.Manifest.sequence).First();if(package.Manifest.supportedCampaigns==null||package.Manifest.supportedCampaigns.Count==0||package.Manifest.supportedCampaigns.Contains(campaign))addons.Items.Add(new Row{Package=package});}}
        }
        sealed class LaunchWindow:Form
        {
            readonly Label status=new Label{Left=20,Top=135,Width=570,Height=65};readonly Button play=new Button{Text="Play",Left=390,Top=210,Width=200,Height=35};
            readonly Dictionary<string,string> options;bool running;
            public LaunchWindow(Dictionary<string,string> options) {
                this.options=options;Text="Extended Framework";ClientSize=new Size(610,265);StartPosition=FormStartPosition.CenterScreen;
                Controls.Add(new Label{Text="Extended Framework",Font=new Font("Segoe UI",17,FontStyle.Bold),Left=20,Top=15,AutoSize=true});
                using(var catalog=ReadCatalog(options)) {
                    var campaign=catalog.Packages.Where(p=>p.Manifest.campaignId==options["--campaign"]).OrderByDescending(p=>p.Manifest.sequence).First();
                    using(var loadout=ModResolver.Resolve(campaign,SelectedMods(options),catalog.Packages))Controls.Add(new Label{Text="Active: "+string.Join(" | ",loadout.ActiveMods.Select(m=>m.title+" "+m.version)),Left=20,Top=60,Width=570,Height=65});
                }
                Controls.Add(status);Controls.Add(play);play.Click+=(s,e)=>Start();
                FormClosing+=(s,e)=>{if(running)e.Cancel=true;};
                // Pinned campaign shortcut remains one click; generic picker explicitly confirms Play.
                Shown+=(s,e)=>Start();
            }
            async void Start() {
                if(running)return;running=true;play.Enabled=false;
                var messages=new Progress<string>(message=>status.Text=message);
                try {await Task.Run(()=>Run(options,((IProgress<string>)messages).Report,()=>BeginInvoke(new Action(Hide))));running=false;Close();}
                catch(Exception error) {running=false;Show();status.Text=error.Message;play.Enabled=true;}
            }
        }
    }
}
