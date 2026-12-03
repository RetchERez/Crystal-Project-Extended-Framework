using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Win32;

namespace ExtendedFramework.Launcher
{
    public interface ISteamSetupPlatform
    {
        SteamSetupTarget Discover();
        SteamSetupStatus Inspect(SteamSetupTarget target);
        bool AnyGameRunning();
        bool SteamRunning(SteamSetupTarget target);
        void PrepareLauncher();
        void RequestSteamExit(SteamSetupTarget target);
        bool WaitForSteamExit(SteamSetupTarget target);
        bool AccountUnchanged(SteamSetupTarget target);
        SteamSetupStatus Apply(SteamSetupTarget target, bool enable);
        void StartSteam(SteamSetupTarget target);
    }

    public static class SteamSetupCoordinator
    {
        static void RequireNoGames(ISteamSetupPlatform platform)
        {
            if (platform.AnyGameRunning())
                throw new InvalidOperationException("Close your running games, then try setup again. Steam's launch settings are unchanged.");
        }
        static void RequireSameAccount(ISteamSetupPlatform platform, SteamSetupTarget target)
        {
            if (!platform.AccountUnchanged(target))
                throw new InvalidOperationException("The signed-in Steam account changed during setup. Open Steam and try again. Your launch settings are unchanged.");
        }
        public static SteamSetupStatus Run(ISteamSetupPlatform platform, bool enable, Action<string> progress)
        {
            Action<string> report = progress ?? delegate { };
            var target = platform.Discover();
            var current = platform.Inspect(target);
            if (enable && current.Enabled) return current;
            if (!enable && !current.CanRestore) return current;
            if (enable && !current.CanEnable)
                throw new InvalidOperationException(current.Message);
            RequireNoGames(platform);

            bool requestedExit = false, succeeded = false;
            SteamSetupStatus result = null;
            Exception failure = null;
            try
            {
                if (enable) { report("Checking your game and downloads..."); platform.PrepareLauncher(); }
                RequireNoGames(platform);
                RequireSameAccount(platform, target);
                if (platform.SteamRunning(target))
                {
                    report("Closing Steam safely...");
                    requestedExit = true;
                    platform.RequestSteamExit(target);
                    if (!platform.WaitForSteamExit(target))
                        throw new InvalidOperationException("Steam did not close. Close it normally and try again. Your launch settings are unchanged.");
                }
                RequireSameAccount(platform, target);
                RequireNoGames(platform);
                report(enable ? "Enabling Framework for Steam..." : "Restoring vanilla Steam Play...");
                result = platform.Apply(target, enable);
                if (result == null || !result.CanEnable || result.Enabled != enable)
                    throw new IOException(result == null ? "Steam setup did not return a verified result." : result.Message);
                succeeded = true;
            }
            catch (Exception error) { failure = error; }

            if ((requestedExit || succeeded) && !platform.SteamRunning(target))
            {
                try { report("Starting Steam..."); platform.StartSteam(target); }
                catch (Exception error)
                {
                    if (failure != null)
                        failure = new InvalidOperationException(failure.Message + " Open Steam normally to continue.", failure);
                    else if (result != null)
                        result.Message += " Open Steam normally to continue. " + error.Message;
                }
            }
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
            return result;
        }
    }

    public sealed class SystemSteamSetupPlatform : ISteamSetupPlatform
    {
        readonly string root, launcher, stateRoot;
        readonly Action checkDownloads;
        public SystemSteamSetupPlatform(string root, Action checkDownloads = null)
        {
            this.root = Path.GetFullPath(root);
            this.checkDownloads = checkDownloads;
            launcher = Path.Combine(this.root, "Framework", "Extended Framework.exe");
            stateRoot = Path.Combine(this.root, "Framework");
        }
        public SteamSetupTarget Discover()
        {
            var target = SteamSetup.Discover();
            if (target == null) throw new InvalidOperationException("Open Steam and sign in, then press Refresh. You can also use Play here.");
            return target;
        }
        public SteamSetupStatus Inspect(SteamSetupTarget target) { return SteamSetup.Inspect(target, launcher, stateRoot); }
        public void PrepareLauncher() { if (checkDownloads != null) checkDownloads(); SteamEnable.Prepare(root); }
        public SteamSetupStatus Apply(SteamSetupTarget target, bool enable)
        { return enable ? SteamSetup.Enable(target, launcher, stateRoot) : SteamSetup.Restore(target, launcher, stateRoot); }

        public bool AnyGameRunning()
        {
            if (Process.GetProcessesByName("Crystal Project").Length != 0) return true;
            using (var apps = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\Apps"))
            {
                if (apps == null) return false;
                foreach (string id in apps.GetSubKeyNames())
                using (var app = apps.OpenSubKey(id))
                    if (app != null && Convert.ToInt64(app.GetValue("Running", 0)) != 0) return true;
            }
            return false;
        }

        public bool SteamRunning(SteamSetupTarget target)
        {
            try { return SteamSetup.IsSteamRunning(target); }
            catch (IOException) { return true; } // An unknown state never permits a write.
        }

        static void SteamCommand(SteamSetupTarget target, string command)
        {
            var info = new ProcessStartInfo(Path.Combine(target.SteamDirectory, "steam.exe"), command)
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
              WorkingDirectory = target.SteamDirectory };
            using (var process = Process.Start(info)) { }
        }
        public void RequestSteamExit(SteamSetupTarget target) { SteamCommand(target, "-shutdown"); }
        public bool WaitForSteamExit(SteamSetupTarget target)
        {
            var timer = Stopwatch.StartNew();
            while (SteamRunning(target) && timer.Elapsed < TimeSpan.FromSeconds(20)) Thread.Sleep(100);
            return !SteamRunning(target);
        }
        public void StartSteam(SteamSetupTarget target) { SteamCommand(target, "-silent"); }
        public bool AccountUnchanged(SteamSetupTarget target)
        {
            string currentRoot = Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null));
            if (String.IsNullOrWhiteSpace(currentRoot) ||
                !String.Equals(Path.GetFullPath(currentRoot).TrimEnd('\\', '/'), target.SteamDirectory.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return false;
            object active = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", null);
            if (active == null) return false;
            long id = Convert.ToInt64(active); if (id < 0) id += 4294967296L;
            // Steam may clear ActiveUser during its own graceful shutdown.
            return id == 0 ? !SteamRunning(target) : id.ToString(System.Globalization.CultureInfo.InvariantCulture) == target.AccountId;
        }
    }
}
