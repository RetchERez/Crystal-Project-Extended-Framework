using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ExtendedFramework.Launcher
{
    public sealed class SteamSetupWindow : Form
    {
        readonly string root;
        readonly ISteamSetupPlatform platform;
        readonly Label status = new Label { Name = "setupStatus", AutoSize = true, Padding = new Padding(12), BackColor = Color.FromArgb(240, 245, 250) };
        readonly Button enable = new Button { Name = "enableSteam", Text = "Enable for Steam", Height = 40, Dock = DockStyle.Fill };
        readonly Button restore = new Button { Name = "restoreVanilla", Text = "Restore vanilla", Height = 38, Dock = DockStyle.Fill };
        readonly Button play = new Button { Name = "playFramework", Text = "Play", Height = 38, Dock = DockStyle.Fill };
        readonly List<Label> wrapping = new List<Label>();
        bool busy;
        public bool PlayRequested { get; private set; }

        public static bool ShouldShow(IDictionary<string, string> options, int argumentCount)
        {
            return !options.ContainsKey("--headless") && !options.ContainsKey("--prepare-only") &&
                !options.ContainsKey("--list") && !options.ContainsKey("--steam") &&
                (argumentCount == 0 || options.ContainsKey("--setup") || options.ContainsKey("--enable-steam"));
        }

        public SteamSetupWindow(string root, ISteamSetupPlatform platform = null)
        {
            this.root = root;
            this.platform = platform ?? new SystemSteamSetupPlatform(root);
            Text = "Extended Framework Setup";
            Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(620, 420);
            MinimumSize = new Size(530, 300);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;

            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(22, 16, 22, 16) };
            var content = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, GrowStyle = TableLayoutPanelGrowStyle.AddRows };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(content); Controls.Add(scroll);
            var title = TextLabel("Extended Framework"); title.Font = new Font("Segoe UI", 19, FontStyle.Bold);
            content.Controls.Add(title);
            content.Controls.Add(TextLabel("Set up once, then use Crystal Project's usual Steam Play button."));
            content.Controls.Add(TextLabel("Enable and Restore restart Steam safely. Close running games first."));
            wrapping.Add(status); status.Dock = DockStyle.Fill; status.Margin = new Padding(0, 6, 0, 14); content.Controls.Add(status);
            enable.Margin = new Padding(0, 0, 0, 10); content.Controls.Add(enable);
            var secondary = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 10) };
            secondary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); secondary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            play.Margin = new Padding(0, 0, 5, 0); restore.Margin = new Padding(5, 0, 0, 0);
            secondary.Controls.Add(play); secondary.Controls.Add(restore); content.Controls.Add(secondary);
            content.Controls.Add(TextLabel("Play also works directly from this window."));
            var links = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            var refresh = new LinkLabel { Text = "Refresh", AutoSize = true, Margin = new Padding(0, 0, 20, 0) };
            var advanced = new LinkLabel { Text = "Advanced manual setup", AutoSize = true };
            links.Controls.Add(refresh); links.Controls.Add(advanced); content.Controls.Add(links);
            var footer = TextLabel("Your original game files and saves stay unchanged. By Retch"); footer.Font = new Font("Segoe UI", 9); content.Controls.Add(footer);

            enable.Click += (s, e) => RunSetup(true);
            restore.Click += (s, e) => RunSetup(false);
            refresh.LinkClicked += (s, e) => { if (!busy) RefreshStatus(); };
            advanced.LinkClicked += (s, e) => { if (!busy) ShowManualSetup(); };
            play.Click += (s, e) => { if (!busy) { PlayRequested = true; DialogResult = DialogResult.OK; Close(); } };
            FormClosing += (s, e) => { if (busy) e.Cancel = true; };
            Resize += (s, e) => ResizeLabels();
            ResizeLabels(); RefreshStatus();
        }

        Label TextLabel(string text)
        {
            var label = new Label { Text = text, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 9) };
            wrapping.Add(label); return label;
        }
        void ResizeLabels()
        {
            int width = Math.Max(300, ClientSize.Width - 64);
            foreach (var label in wrapping) label.MaximumSize = new Size(width, 0);
        }
        void ApplyStatus(SteamSetupStatus state)
        {
            enable.Text = state.Enabled ? "Enabled for Steam" : "Enable for Steam";
            enable.Enabled = !busy && !state.Enabled && state.CanEnable;
            restore.Enabled = !busy && state.CanRestore;
            play.Enabled = !busy;
            status.Text = state.Message + (state.Enabled ? "\nStart Crystal Project in Steam, then choose your campaign in New Game > Mods." : "");
        }
        void RefreshStatus()
        {
            try { ApplyStatus(platform.Inspect(platform.Discover())); }
            catch (Exception error) { ShowError(error); }
        }
        void ShowError(Exception error)
        {
            status.Text = error.Message;
            enable.Enabled = false; restore.Enabled = false; play.Enabled = !busy;
        }
        async void RunSetup(bool enableSteam)
        {
            if (busy) return;
            busy = true; enable.Enabled = false; restore.Enabled = false; play.Enabled = false;
            var progress = new Progress<string>(message => status.Text = message);
            try
            {
                var result = await Task.Run(() => SteamSetupCoordinator.Run(platform, enableSteam, ((IProgress<string>)progress).Report));
                busy = false; ApplyStatus(result);
            }
            catch (Exception error)
            {
                busy = false;
                RefreshStatus();
                status.Text = error.Message;
            }
        }
        void ShowManualSetup()
        {
            try
            {
                var prepared = (Dictionary<string, object>)SteamEnable.Prepare(root);
                Clipboard.SetText((string)prepared["launchOption"]);
                MessageBox.Show(this, "The launch option has been copied.\n\nIn Steam, open Crystal Project > Properties > General > Launch Options and paste it. Keep your own custom launch settings if you use another tool.\n\nUse this only when you prefer manual setup.", "Advanced setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception error) { ShowError(error); }
        }
    }
}
