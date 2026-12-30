using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Kurzinfo zu einem Profil, direkt aus seiner Einstellungsdatei gelesen (ohne Nebenwirkungen auf die laufende Instanz).</summary>
    public sealed class ProfileInfo
    {
        public string Name;          // "" = Standardprofil
        public Dictionary<string, string> Ini = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Get(string k, string d = "") { string v; return Ini.TryGetValue(k, out v) ? v : d; }
        public RadioInfo Radio { get { return Radios.GetOrDefault(Get("Radio", "K3")); } }
        public string Display { get { return Name.Length == 0 ? Lng.P("(Standard)", "(default)") : Name; } }
        public bool Running { get { return Program.IsProfileRunning(Name); } }

        public static ProfileInfo Read(string name)
        {
            var p = new ProfileInfo { Name = name };
            try
            {
                foreach (var line in File.ReadAllLines(Settings.FileFor(name)))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) p.Ini[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch { }
            return p;
        }

        /// <summary>Alle Profile: Standard zuerst, dann alphabetisch.</summary>
        public static List<ProfileInfo> All()
        {
            var l = new List<ProfileInfo> { Read("") };
            foreach (var n in Settings.Profiles().Where(n => n.Length > 0).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)) l.Add(Read(n));
            return l;
        }
    }

    /// <summary>Datei → Instanzen verwalten: alle Profile mit Funkgerät, Anschluss, Flex-IP und Status.</summary>
    public class InstanceForm : Form
    {
        readonly ListView lv = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Size = new Size(650, 230) };
        readonly Button bStart, bNew, bSetup, bRename, bDelete;
        readonly Settings cur;
        readonly Action openOwnSetup;

        public InstanceForm(Settings current, Action openOwnSetup)
        {
            cur = current; this.openOwnSetup = openOwnSetup;
            Text = Lng.P("Instanzen verwalten", "Manage instances");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(12);
            Font = SystemFonts.MessageBoxFont;

            lv.Columns.Add(Lng.P("Profil", "Profile"), 110);
            lv.Columns.Add(Lng.P("Funkgerät", "Radio"), 130);
            lv.Columns.Add(Lng.P("Anschluss", "Connection"), 160);
            lv.Columns.Add(Lng.P("Flex-IP", "Flex IP"), 110);
            lv.Columns.Add(Lng.P("Status", "Status"), 126);

            Func<string, Button> mk = t => new Button { Text = t, Width = 150, Height = 28, Margin = new Padding(0, 0, 0, 6) };
            bStart = mk(Lng.P("Starten", "Start"));
            bNew = mk(Lng.P("Neues Profil …", "New profile …"));
            bSetup = mk(Lng.P("Einstellungen …", "Settings …"));
            bRename = mk(Lng.P("Umbenennen …", "Rename …"));
            bDelete = mk(Lng.P("Löschen", "Delete"));
            var bClose = new Button { Text = Lng.P("Schließen", "Close"), Width = 150, Height = 28, DialogResult = DialogResult.Cancel };

            var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(12, 0, 0, 0) };
            side.Controls.AddRange(new Control[] { bStart, bNew, bSetup, bRename, bDelete });
            var info = new Label
            {
                AutoSize = true, MaximumSize = new Size(650, 0), ForeColor = Color.DimGray, Margin = new Padding(0, 6, 0, 0),
                Text = Lng.P("Jede Instanz hat ein eigenes Profil mit eigenem Funkgerät, Port und eigener Flex-IP. „läuft“ = in einem Fenster geöffnet. Doppelklick startet.",
                             "Each instance has its own profile with its own radio, port and Flex IP. “running” = open in a window. Double-click starts it.")
            };
            var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            left.Controls.Add(lv); left.Controls.Add(info);
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
            tl.Controls.Add(left, 0, 0); tl.Controls.Add(side, 1, 0);
            var closeRow = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
            closeRow.Controls.Add(bClose);
            tl.Controls.Add(closeRow, 1, 1);
            Controls.Add(tl);
            CancelButton = bClose;

            lv.SelectedIndexChanged += (s, e) => UpdateButtons();
            lv.DoubleClick += (s, e) => StartSelected();
            bStart.Click += (s, e) => StartSelected();
            bNew.Click += (s, e) => NewProfile();
            bSetup.Click += (s, e) => SetupSelected();
            bRename.Click += (s, e) => RenameSelected();
            bDelete.Click += (s, e) => DeleteSelected();
            Activated += (s, e) => Reload();   // Status nach dem Starten anderer Fenster auffrischen
            Reload();
        }

        ProfileInfo Sel { get { return lv.SelectedItems.Count > 0 ? (ProfileInfo)lv.SelectedItems[0].Tag : null; } }
        bool IsMe(ProfileInfo p) { return p != null && p.Name == Settings.Profile; }

        void Reload(string select = null)
        {
            string keep = select ?? (Sel != null ? Sel.Name : null);
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var p in ProfileInfo.All())
            {
                string port = p.Get("Port", "–") + " · " + p.Get("Baud", p.Radio.Baud.ToString());
                string ip = p.Get("FxEnabled", "0") == "1" ? (p.Get("FxIp").Length > 0 ? p.Get("FxIp") : Lng.P("automatisch", "automatic")) : Lng.P("aus", "off");
                string st = IsMe(p) ? Lng.P("● dieses Fenster", "● this window") : p.Running ? Lng.P("● läuft", "● running") : Lng.P("bereit", "ready");
                var it = new ListViewItem(new[] { p.Display, p.Radio.Short, port, ip, st }) { Tag = p };
                if (IsMe(p) || p.Running) it.ForeColor = Color.FromArgb(20, 110, 40);
                lv.Items.Add(it);
                if (p.Name == keep) it.Selected = true;
            }
            if (lv.SelectedItems.Count == 0 && lv.Items.Count > 0) lv.Items[Math.Min(1, lv.Items.Count - 1)].Selected = true;
            lv.EndUpdate();
            UpdateButtons();
        }

        void UpdateButtons()
        {
            var p = Sel;
            bool running = p != null && (IsMe(p) || p.Running);
            bStart.Enabled = p != null && !running;
            bSetup.Enabled = p != null && (IsMe(p) || !p.Running);
            bRename.Enabled = bDelete.Enabled = p != null && p.Name.Length > 0 && !running;
        }

        void StartSelected()
        {
            var p = Sel;
            if (p == null) return;
            if (IsMe(p) || p.Running) { MessageBox.Show(this, Lng.P("Dieses Profil ist bereits geöffnet.", "This profile is already open."), Text); return; }
            Program.StartProfile(p.Name, false);
            Thread.Sleep(600); Reload(p.Name);
        }

        void SetupSelected()
        {
            var p = Sel;
            if (p == null) return;
            if (IsMe(p)) { Close(); openOwnSetup(); return; }
            if (p.Running) { MessageBox.Show(this, Lng.P("Das Profil läuft in einem anderen Fenster – bitte dort das Setup öffnen.", "The profile is running in another window – please open the setup there."), Text); return; }
            Program.StartProfile(p.Name, true);
            Thread.Sleep(600); Reload(p.Name);
        }

        void NewProfile()
        {
            using (var f = new NewProfileForm(cur))
                if (f.ShowDialog(this) == DialogResult.OK) Reload(f.CreatedName);
        }

        void RenameSelected()
        {
            var p = Sel;
            if (p == null || p.Name.Length == 0) return;
            string n = Prompt(Lng.P("Neuer Name für „", "New name for “") + p.Name + Lng.P("“:", "”:"), p.Name);
            if (n == null) return;
            n = Program.SafeProfile(n);
            if (n.Length == 0 || n == p.Name) return;
            if (File.Exists(Settings.FileFor(n))) { MessageBox.Show(this, Lng.P("Ein Profil mit diesem Namen gibt es schon.", "A profile with this name already exists."), Text); return; }
            try { File.Move(Settings.FileFor(p.Name), Settings.FileFor(n)); Reload(n); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        void DeleteSelected()
        {
            var p = Sel;
            if (p == null || p.Name.Length == 0) return;
            if (MessageBox.Show(this, Lng.P("Profil „", "Delete profile “") + p.Name + Lng.P("“ mit allen Einstellungen löschen?", "” with all its settings?"), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { File.Delete(Settings.FileFor(p.Name)); Reload(""); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        string Prompt(string label, string value)
        {
            using (var f = new Form { Text = Text, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12), Font = Font })
            {
                var tb = new TextBox { Text = value, Width = 260 };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
                var ca = new Button { Text = Lng.T("Abbrechen"), DialogResult = DialogResult.Cancel, AutoSize = true };
                var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
                var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = 260 };
                bp.Controls.Add(ca); bp.Controls.Add(ok);
                fl.Controls.Add(new Label { Text = label, AutoSize = true }); fl.Controls.Add(tb); fl.Controls.Add(bp);
                f.Controls.Add(fl); f.AcceptButton = ok; f.CancelButton = ca;
                return f.ShowDialog(this) == DialogResult.OK ? tb.Text.Trim() : null;
            }
        }
    }

    /// <summary>Neues Profil: Name, Funkgerät aus der Gerätetabelle, optional Einstellungen aus dem Standardprofil übernehmen.</summary>
    public class NewProfileForm : Form
    {
        readonly TextBox tbName = new TextBox { Width = 300 };
        readonly RadioPicker picker = new RadioPicker { Size = new Size(250, 260) };
        readonly Label lTitle = new Label { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 11f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) };
        readonly TableLayoutPanel details = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
        readonly CheckBox chkCopy = new CheckBox { AutoSize = true, Checked = true };
        readonly CheckBox chkOpen = new CheckBox { AutoSize = true, Checked = true };
        readonly Settings cur;
        string autoName = "";
        public string CreatedName = "";

        public NewProfileForm(Settings current)
        {
            cur = current;
            Text = Lng.P("Neues Profil", "New profile");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(12);
            Font = SystemFonts.MessageBoxFont;

            var top = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            top.Controls.Add(new Label { Text = Lng.P("Profilname", "Profile name"), AutoSize = true, Margin = new Padding(0, 6, 12, 0) });
            top.Controls.Add(tbName);

            var box = new Panel { Size = new Size(350, 260), BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Window, Padding = new Padding(10), Margin = new Padding(12, 0, 0, 0) };
            var inner = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
            inner.Controls.Add(lTitle); inner.Controls.Add(details);
            box.Controls.Add(inner);
            var mid = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            mid.Controls.Add(picker); mid.Controls.Add(box);

            chkCopy.Text = Lng.P("Audio-, Web- und GhostLink-Einstellungen aus „(Standard)“ übernehmen (Ports werden angepasst)",
                                 "Copy audio, web and GhostLink settings from “(default)” (ports are adjusted)");
            chkOpen.Text = Lng.P("Nach dem Anlegen starten und Setup öffnen (COM-Port, Flex-IP)", "Start after creating and open the setup (COM port, Flex IP)");
            var bOk = new Button { Text = Lng.P("Anlegen", "Create"), AutoSize = true };
            var bCancel = new Button { Text = Lng.T("Abbrechen"), DialogResult = DialogResult.Cancel, AutoSize = true };
            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
            bp.Controls.Add(bCancel); bp.Controls.Add(bOk);

            var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            fl.Controls.Add(top); fl.Controls.Add(mid);
            chkCopy.Margin = new Padding(0, 10, 0, 0);
            fl.Controls.Add(chkCopy); fl.Controls.Add(chkOpen); fl.Controls.Add(bp);
            Controls.Add(fl);
            AcceptButton = bOk; CancelButton = bCancel;

            picker.SelectionChanged += (s, e) => ShowDetails();
            picker.Selected = Radios.All.FirstOrDefault(r => r.Id != cur.Radio) ?? Radios.All[0];
            bOk.Click += (s, e) => Create();
        }

        void ShowDetails()
        {
            var r = picker.Selected;
            if (r == null) return;
            lTitle.Text = r.Title;
            details.Controls.Clear();
            Action<string, string> row = (k, v) =>
            {
                details.Controls.Add(new Label { Text = k, AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 2, 10, 4) });
                details.Controls.Add(new Label { Text = v, AutoSize = true, MaximumSize = new Size(215, 0), Margin = new Padding(0, 2, 0, 4) });
            };
            row(Lng.P("Schnittstelle", "Interface"), r.Iface);
            row(Lng.T("Baudrate"), r.Baud.ToString());
            row(Lng.P("Leistung", "Power"), string.Join(" / ", r.Powers.Select(w => w + " W")));
            row(Lng.P("Wasserfall", "Waterfall"), r.Waterfall);
            row(Lng.P("Am Gerät", "On the radio"), r.Hint);
            // Namensvorschlag nachführen, solange der Name nicht selbst geändert wurde
            if (tbName.Text.Trim().Length == 0 || tbName.Text == autoName)
            {
                string n = r.Id; int k = 2;
                while (File.Exists(Settings.FileFor(n))) n = r.Id + "-" + k++;
                tbName.Text = autoName = n;
            }
        }

        void Create()
        {
            var r = picker.Selected;
            string n = Program.SafeProfile(tbName.Text.Trim());
            if (r == null) return;
            if (n.Length == 0) { MessageBox.Show(this, Lng.P("Bitte einen Profilnamen eingeben (Buchstaben, Ziffern, - und _).", "Please enter a profile name (letters, digits, - and _)."), Text); return; }
            if (File.Exists(Settings.FileFor(n))) { MessageBox.Show(this, Lng.P("Ein Profil mit diesem Namen gibt es schon.", "A profile with this name already exists."), Text); return; }
            try
            {
                var all = ProfileInfo.All();
                var h = (uint)n.GetHashCode() % 900 + 100;
                var lines = new List<string>
                {
                    "Radio=" + r.Id,
                    "Language=" + cur.Language,
                    "Baud=" + r.Baud,
                    "MaxPower=" + r.Powers[r.DefaultPower],
                    "PanShow=0",
                    "FnOpen=0",
                    "FxEnabled=0",
                    "FxName=" + n + "-Control",
                    "FxSerial=2450-1213-6600-0" + h.ToString("000"),
                    "GlInstance=" + n,
                };
                if (chkCopy.Checked)
                {
                    // Audio, Web und GhostLink aus dem Standardprofil; Webport auf den nächsten freien setzen
                    var src = all[0];
                    foreach (var k in new[] { "AuIn", "AuOut", "AuRxGain", "AuTxGain", "WebEnabled", "WebAllow", "WebFps", "WebQuality", "WebAudio", "WebAudioKbps", "GlEnabled", "GlBitrate", "FxCall", "FxAudioLevel" })
                        if (src.Ini.ContainsKey(k)) lines.Add(k + "=" + src.Ini[k]);
                    int port; int maxPort = 8080;
                    foreach (var p in all) if (int.TryParse(p.Get("WebPort", "8080"), out port)) maxPort = Math.Max(maxPort, port);
                    lines.Add("WebPort=" + (maxPort + 1));
                }
                else { lines.Add("WebEnabled=0"); lines.Add("GlEnabled=0"); }
                Directory.CreateDirectory(Settings.Dir);
                File.WriteAllLines(Settings.FileFor(n), lines);
                CreatedName = n;
                if (chkOpen.Checked) Program.StartProfile(n, true);
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }
    }
}
