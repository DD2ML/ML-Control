using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO.Ports;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Setup → Schnittstelle (Reiter K3 und FlexControl)</summary>
    public partial class SetupForm : Form
    {
        readonly Settings cfg;
        // K3
        readonly ComboBox cbPort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 300 };
        readonly ComboBox cbBaud = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        readonly ComboBox cbPoll = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        readonly ComboBox cbPwr = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        readonly CheckBox chkAuto = new CheckBox { Text = Lng.T("Beim Start automatisch verbinden"), AutoSize = true };
        readonly CheckBox chkRts = new CheckBox { Text = Lng.T("RTS/DTR aus (kein PTT/Keying über den Port)"), AutoSize = true };
        // FlexControl
        readonly CheckBox chkFc = new CheckBox { Text = Lng.T("FlexControl verwenden"), AutoSize = true };
        readonly ComboBox cbFcPort = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 300 };
        readonly CheckBox chkAccel = new CheckBox { Text = Lng.T("Beschleunigung (schnell drehen = größere Schritte)"), AutoSize = true };
        readonly CheckBox chkRev = new CheckBox { Text = Lng.T("Drehrichtung umkehren"), AutoSize = true };
        readonly Dictionary<string, ComboBox> mapBoxes = new Dictionary<string, ComboBox>();
        readonly TextBox tbExtraCode = new TextBox { Width = 70 };
        readonly ComboBox cbExtraAct = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        readonly TextBox tbMonitor = new TextBox { ReadOnly = true, Width = 300, Font = new Font("Consolas", 9f) };
        readonly Button bMonitor = new Button { Text = Lng.T("Monitor starten"), AutoSize = true };
        FlexControlInput monitor;
        // Panadapter
        readonly TextBox tbPanHost = new TextBox { Width = 150 };
        readonly NumericUpDown nuPanPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Width = 80 };
        readonly CheckBox chkPanAuto = new CheckBox { Text = Lng.T("rtl_tcp automatisch starten (nur bei 127.0.0.1)"), AutoSize = true };
        readonly TextBox tbPanExe = new TextBox { Width = 230 };
        readonly ComboBox cbPanRate = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        readonly NumericUpDown nuPanPpm = new NumericUpDown { Minimum = -200, Maximum = 200, Width = 80 };
        readonly CheckBox chkPanRtlAgc = new CheckBox { Text = Lng.T("RTL-AGC (digitale Verstärkungsregelung)"), AutoSize = true };
        readonly ComboBox cbPanGain = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        readonly CheckBox chkPanDirect = new CheckBox { Text = Lng.T("Unter 24 MHz Direct Sampling (Q-Branch) verwenden"), AutoSize = true };
        readonly TextBox tbPanUpconv = new TextBox { Width = 80 };
        readonly CheckBox chkPanInvert = new CheckBox { Text = Lng.T("Spektrum spiegeln"), AutoSize = true };
        readonly CheckBox chkPanRxAnt = new CheckBox { Text = Lng.T("RX ANT am K3 automatisch einschalten"), AutoSize = true };
        // Antenna Genius
        readonly CheckBox chkAg = new CheckBox { Text = Lng.T("Antenna Genius verwenden"), AutoSize = true };
        readonly ComboBox cbAgHost = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 200 };
        readonly NumericUpDown nuAgPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Width = 80 };
        readonly RadioButton rbAgA = new RadioButton { Text = "Port A", AutoSize = true };
        readonly RadioButton rbAgB = new RadioButton { Text = "Port B", AutoSize = true };
        readonly CheckBox chkAgBand = new CheckBox { Text = Lng.T("Band aus der K3-Frequenz an den AG senden (wie ein FlexRadio)"), AutoSize = true };
        // Power Genius XL
        readonly CheckBox chkPg = new CheckBox { Text = Lng.T("Power Genius XL verwenden"), AutoSize = true };
        readonly TextBox tbPgHost = new TextBox { Width = 150 };
        readonly NumericUpDown nuPgPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Width = 80 };
        readonly TextBox tbPgAuth = new TextBox { Width = 150, UseSystemPasswordChar = true };
        // Flex-Emulation
        readonly CheckBox chkFx = new CheckBox { Text = Lng.T("Flex-Emulation aktivieren (Beta)"), AutoSize = true };
        readonly TextBox tbFxName = new TextBox { Width = 160 };
        readonly TextBox tbFxSerial = new TextBox { Width = 160 };
        readonly ComboBox cbFxModel = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 160 };
        readonly TextBox tbFxVersion = new TextBox { Width = 160 };
        readonly TextBox tbFxCall = new TextBox { Width = 160 };
        readonly RadioPicker cbRadio = new RadioPicker { Size = new Size(260, 162) };
        readonly TextBox tbCiv = new TextBox { Width = 50, MaxLength = 2, CharacterCasing = CharacterCasing.Upper };
        readonly ComboBox cbLang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        readonly ComboBox cbFxIp = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        readonly ComboBox cbFxCwPort = new ComboBox { Width = 170 };
        readonly ComboBox cbFxCwLine = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
        readonly NumericUpDown nuFxCwDelay = new NumericUpDown { Minimum = 0, Maximum = 500, Increment = 10, Width = 70 };
        readonly TextBox tbFxMon = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Width = 360, Height = 170, Font = new Font("Consolas", 8f) };
        readonly Button bFxMon = new Button { Text = Lng.T("Monitor starten"), AutoSize = true };
        FlexEmu fxMonitor;
        /// <summary>Laufende Emulation des Hauptfensters (Monitor hängt sich dort an, statt eine eigene zu starten).</summary>
        public FlexEmu FxLive;
        Action<string> fxLiveHandler;
        /// <summary>Wird vom Hauptfenster gesetzt, damit Monitor/Emulation mit dem echten K3-Zustand arbeiten.</summary>
        public K3Cat CatSource;
        static readonly int[] PanRates = { 1024000, 1400000, 2048000, 2400000 };
        static readonly double[] R820Gains = { 0.0, 0.9, 1.4, 2.7, 3.7, 7.7, 8.7, 12.5, 14.4, 15.7, 16.6, 19.7, 20.7, 22.9, 25.4, 28.0, 29.7, 32.8, 33.8, 36.4, 37.2, 38.6, 40.2, 42.1, 43.4, 43.9, 44.5, 48.0, 49.6 };
        readonly List<string> monitorLog = new List<string>();

        static readonly int[] Bauds = { 4800, 9600, 19200, 38400, 57600, 115200 };
        static readonly int[] Polls = { 50, 100, 200, 500 };

        public SetupForm(Settings cfg)
        {
            this.cfg = cfg;
            Text = Lng.T("Einstellungen – Schnittstelle");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9f);
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);

            var tabs = new TabControl { Width = 580, Height = 600 };
            var tpK3 = new TabPage(Lng.P("Funkgerät", "Radio")) { Padding = new Padding(10), UseVisualStyleBackColor = true };
            var tpFc = new TabPage("FlexControl") { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            var tpPan = new TabPage("Panadapter") { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            var tpAg = new TabPage("Antenna Genius") { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            var tpPg = new TabPage("Power Genius XL") { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            var tpFx = new TabPage(Lng.T("Flex-Emulation")) { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            var tpRl = new TabPage(Lng.P("Relais (Denkovi)", "Relays (Denkovi)")) { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            tabs.TabPages.Add(tpK3); tabs.TabPages.Add(tpFc); tabs.TabPages.Add(tpPan); tabs.TabPages.Add(tpAg); tabs.TabPages.Add(tpPg); tabs.TabPages.Add(tpRl); tabs.TabPages.Add(tpFx);

            BuildK3Tab(tpK3);
            BuildFcTab(tpFc);
            BuildPanTab(tpPan);
            BuildAgTab(tpAg);
            BuildPgTab(tpPg);
            BuildRlTab(tpRl);
            BuildFxTab(tpFx);
            BuildNetTabs(tabs);

            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Bottom, Margin = new Padding(0, 8, 0, 0) };
            var bCancel = new Button { Text = Lng.T("Abbrechen"), DialogResult = DialogResult.Cancel, AutoSize = true };
            var bOk = new Button { Text = "OK", AutoSize = true };
            bp.Controls.AddRange(new Control[] { bCancel, bOk });

            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
            root.Controls.Add(tabs, 0, 0);
            root.Controls.Add(bp, 0, 1);
            Controls.Add(root);
            AcceptButton = bOk; CancelButton = bCancel;

            bOk.Click += (s, e) => Save();
            FormClosing += (s, e) => StopMonitor();
        }

        static Label L(string t) { return new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 16, 3) }; }
        static Label Hint(string t) { return new Label { Text = t, AutoSize = true, MaximumSize = new Size(320, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 2, 3, 6) }; }

        void BuildK3Tab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            var lRadio = L(Lng.P("Funkgerät", "Radio")); lRadio.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            tl.Controls.Add(lRadio, 0, r); tl.Controls.Add(cbRadio, 1, r++);
            tl.Controls.Add(L(Lng.P("COM-Port", "COM port")), 0, r); tl.Controls.Add(cbPort, 1, r++);
            tl.Controls.Add(Hint(Lng.T("oder tcp:host:port für einen Netzwerk-Port")), 1, r++);
            tl.Controls.Add(L(Lng.T("Baudrate")), 0, r); tl.Controls.Add(cbBaud, 1, r++);
            var lCiv = L(Lng.T("CI-V-Adresse (hex)"));
            tl.Controls.Add(lCiv, 0, r); tl.Controls.Add(tbCiv, 1, r++);
            tl.Controls.Add(L(Lng.T("Datenformat")), 0, r); tl.Controls.Add(new Label { Text = Lng.T("8N1, kein Handshake (fest)"), AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, 1, r++);
            tl.Controls.Add(L(Lng.T("Abfrageintervall")), 0, r); tl.Controls.Add(cbPoll, 1, r++);
            tl.Controls.Add(L(Lng.T("Leistungsregler max.")), 0, r); tl.Controls.Add(cbPwr, 1, r++);
            tl.Controls.Add(chkAuto, 1, r++);
            tl.Controls.Add(chkRts, 1, r++);
            var hBaud = Hint(""); tl.Controls.Add(hBaud, 1, r++);
            var bRefresh = new Button { Text = Lng.T("Ports aktualisieren"), AutoSize = true };
            var bTest = new Button { Text = "Test", AutoSize = true };
            var fl = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            fl.Controls.Add(bRefresh); fl.Controls.Add(bTest);
            tl.Controls.Add(fl, 1, r++);
            tl.Controls.Add(L("Language / Sprache"), 0, r); tl.Controls.Add(cbLang, 1, r++);
            tp.Controls.Add(tl);
            cbLang.Items.AddRange(new object[] { "English", "Deutsch" });
            cbLang.SelectedIndex = cfg.Language == "de" ? 1 : 0;

            foreach (var b in Bauds) cbBaud.Items.Add(b.ToString());
            foreach (var p in Polls) cbPoll.Items.Add(p + " ms");
            tbCiv.Text = cfg.IcAddr.ToString("X2");
            RadioInfo lastRadio = null;
            // Gerätewechsel: Leistungsstufen, Hinweise, CI-V-Adresse und Standard-Baudrate aus der Gerätetabelle
            Action radioChanged = () =>
            {
                var rad = cbRadio.Selected ?? Radios.All[0];
                int keep = lastRadio == null || lastRadio == rad ? cbPwr.SelectedIndex : -1;
                cbPwr.Items.Clear();
                for (int i = 0; i < rad.Powers.Length; i++) cbPwr.Items.Add(Radios.PowerLabel(rad, i));
                cbPwr.SelectedIndex = keep >= 0 && keep < cbPwr.Items.Count ? keep : rad.DefaultPower;
                hBaud.Text = rad.Hint + "\r\n" + Lng.P("Wasserfall: ", "Waterfall: ") + rad.Waterfall;
                tbCiv.Enabled = lCiv.Enabled = rad.CivAddr;
                if (lastRadio != null && lastRadio != rad) { int bi = Array.IndexOf(Bauds, rad.Baud); if (bi >= 0) cbBaud.SelectedIndex = bi; }
                lastRadio = rad;
            };
            var cur = cfg.RadioInfo;
            cbBaud.SelectedIndex = Math.Max(0, Array.IndexOf(Bauds, cfg.Baud));
            cbRadio.Selected = cur;
            radioChanged();
            cbRadio.SelectionChanged += (s, e) => radioChanged();
            int pi = Array.IndexOf(Polls, cfg.PollMs);
            cbPoll.SelectedIndex = pi >= 0 ? pi : 1;
            int pw = Array.IndexOf(cur.Powers, cfg.MaxPower);
            cbPwr.SelectedIndex = pw >= 0 ? pw : cur.DefaultPower;
            chkAuto.Checked = cfg.AutoConnect;
            chkRts.Checked = cfg.RtsDtrOff;
            FillPorts(cbPort, cfg.Port);

            bRefresh.Click += (s, e) => { FillPorts(cbPort, SelectedPort(cbPort)); FillPorts(cbFcPort, SelectedPort(cbFcPort)); };
            bTest.Click += (s, e) =>
            {
                Cursor = Cursors.WaitCursor;
                string res = (cbRadio.Selected ?? Radios.All[0]).Probe(SelectedPort(cbPort), Bauds[cbBaud.SelectedIndex], chkRts.Checked, CivAddr());
                Cursor = Cursors.Default;
                MessageBox.Show(this, res, "Test " + SelectedPort(cbPort), MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
        }

        int CivAddr()
        {
            int a;
            return int.TryParse(tbCiv.Text.Trim(), System.Globalization.NumberStyles.HexNumber, null, out a) && a > 0 && a < 0xE0 ? a : 0x94;
        }

        void BuildFcTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            tl.Controls.Add(chkFc, 1, r++);
            tl.Controls.Add(L(Lng.T("Anschluss")), 0, r); tl.Controls.Add(cbFcPort, 1, r++);
            tl.Controls.Add(Hint(Lng.T("COM-Port (lokal oder virtueller SerialLoom-Port) oder tcp:host:port. Das Gerät arbeitet mit 9600 Bd 8N1.")), 1, r++);
            tl.Controls.Add(chkAccel, 1, r++);
            tl.Controls.Add(chkRev, 1, r++);

            var head = new Label { Text = Lng.T("Tastenbelegung"), AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 3) };
            tl.Controls.Add(head, 0, r); tl.SetColumnSpan(head, 2); r++;

            var map = cfg.GetFcMap();
            foreach (var bc in FlexControlInput.ButtonCodes)
            {
                var cb = NewActionBox();
                string a;
                SelectAction(cb, map.TryGetValue(bc[0], out a) ? a : "none");
                mapBoxes[bc[0]] = cb;
                tl.Controls.Add(L(bc[1] + "  (" + bc[0] + ")"), 0, r); tl.Controls.Add(cb, 1, r++);
            }
            // freier Code, z. B. für das Drücken des Knopfes, falls das Gerät dafür einen Code sendet
            string extraCode = "", extraAct = "none";
            foreach (var kv in map)
            {
                bool known = false;
                foreach (var bc in FlexControlInput.ButtonCodes) if (string.Equals(bc[0], kv.Key, StringComparison.OrdinalIgnoreCase)) known = true;
                if (!known) { extraCode = kv.Key; extraAct = kv.Value; break; }
            }
            CopyActions(cbExtraAct); SelectAction(cbExtraAct, extraAct);
            tbExtraCode.Text = extraCode;
            var flx = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            flx.Controls.Add(new Label { Text = Lng.T("Code:"), AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            flx.Controls.Add(tbExtraCode);
            tl.Controls.Add(flx, 0, r); tl.Controls.Add(cbExtraAct, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Weiterer Code, z. B. Druck auf den Drehknopf. Den Code zeigt der Monitor beim Betätigen an.")), 1, r++);

            tl.Controls.Add(L("Monitor"), 0, r); tl.Controls.Add(tbMonitor, 1, r++);
            tl.Controls.Add(bMonitor, 1, r++);
            tp.Controls.Add(tl);

            chkFc.Checked = cfg.FcEnabled;
            chkAccel.Checked = cfg.FcAccel;
            chkRev.Checked = cfg.FcReverse;
            FillPorts(cbFcPort, cfg.FcPort);
            bMonitor.Click += (s, e) => { if (monitor == null) StartMonitor(); else StopMonitor(); };
        }

        void BuildPanTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            var flHost = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            flHost.Controls.Add(tbPanHost);
            flHost.Controls.Add(new Label { Text = "Port", AutoSize = true, Margin = new Padding(8, 7, 3, 3) });
            flHost.Controls.Add(nuPanPort);
            tl.Controls.Add(L("rtl_tcp-Server"), 0, r); tl.Controls.Add(flHost, 1, r++);
            tl.Controls.Add(chkPanAuto, 1, r++);
            var flExe = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            var bBrowse = new Button { Text = "…", Width = 32 };
            flExe.Controls.Add(tbPanExe); flExe.Controls.Add(bBrowse);
            tl.Controls.Add(L("rtl_tcp.exe"), 0, r); tl.Controls.Add(flExe, 1, r++);
            tl.Controls.Add(Hint(Lng.T("rtl_tcp.exe aus dem RTL-SDR-Treiberpaket (z. B. rtl-sdr-blog Release für Windows). Der Stick braucht den WinUSB-Treiber (Zadig).")), 1, r++);
            tl.Controls.Add(L(Lng.T("Abtastrate")), 0, r); tl.Controls.Add(cbPanRate, 1, r++);
            tl.Controls.Add(L(Lng.T("Frequenzkorrektur")), 0, r);
            var flPpm = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            flPpm.Controls.Add(nuPanPpm); flPpm.Controls.Add(new Label { Text = "ppm", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            tl.Controls.Add(flPpm, 1, r++);
            tl.Controls.Add(chkPanRtlAgc, 1, r++);
            tl.Controls.Add(L(Lng.T("Tuner-Verstärkung")), 0, r); tl.Controls.Add(cbPanGain, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Wirkt nur im I/Q-Betrieb (ab 24 MHz bzw. mit Upconverter), nicht im Direct Sampling.")), 1, r++);
            tl.Controls.Add(chkPanDirect, 1, r++);
            var flUp = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            flUp.Controls.Add(tbPanUpconv); flUp.Controls.Add(new Label { Text = Lng.T("MHz  (0 = keiner, Ham It Up: 125)"), AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            tl.Controls.Add(L("Upconverter"), 0, r); tl.Controls.Add(flUp, 1, r++);
            tl.Controls.Add(chkPanInvert, 1, r++);
            tl.Controls.Add(chkPanRxAnt, 1, r++);
            tl.Controls.Add(Hint(Lng.T("RX ANT OUT → Splitter → RX ANT IN + SDR. Ohne eingeschaltetes RX ANT liegt am SDR kein Signal an.")), 1, r++);
            var bTest = new Button { Text = "Test", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            tl.Controls.Add(bTest, 1, r++);
            tp.Controls.Add(tl);

            foreach (var rate in PanRates) cbPanRate.Items.Add((rate / 1e6).ToString("0.000", CultureInfo.InvariantCulture) + " MS/s");
            cbPanGain.Items.Add(Lng.P("automatisch", "automatic"));
            foreach (var g in R820Gains) cbPanGain.Items.Add(g.ToString("0.0", CultureInfo.InvariantCulture) + " dB");

            tbPanHost.Text = cfg.PanHost;
            nuPanPort.Value = Math.Max(1, Math.Min(65535, cfg.PanPort));
            chkPanAuto.Checked = cfg.PanAutoStart;
            tbPanExe.Text = cfg.PanExe;
            int ri = Array.IndexOf(PanRates, cfg.PanRate); cbPanRate.SelectedIndex = ri >= 0 ? ri : 2;
            nuPanPpm.Value = Math.Max(-200, Math.Min(200, cfg.PanPpm));
            chkPanRtlAgc.Checked = cfg.PanRtlAgc;
            int gi = 0;
            if (cfg.PanGain >= 0)
                for (int i = 0; i < R820Gains.Length; i++) if (Math.Abs(R820Gains[i] * 10 - cfg.PanGain) < 1) gi = i + 1;
            cbPanGain.SelectedIndex = gi;
            chkPanDirect.Checked = cfg.PanDirectAuto;
            tbPanUpconv.Text = (cfg.PanUpconv / 1e6).ToString("0.######", CultureInfo.InvariantCulture);
            chkPanInvert.Checked = cfg.PanInvert;
            chkPanRxAnt.Checked = cfg.PanRxAnt;

            bBrowse.Click += (s, e) =>
            {
                using (var od = new OpenFileDialog { Filter = Lng.T("rtl_tcp.exe|rtl_tcp.exe|Programme (*.exe)|*.exe"), Title = Lng.T("rtl_tcp.exe auswählen") })
                    if (od.ShowDialog(this) == DialogResult.OK) tbPanExe.Text = od.FileName;
            };
            bTest.Click += (s, e) =>
            {
                var t = new RtlPan();
                FillPan(t);
                Cursor = Cursors.WaitCursor;
                t.Request(14000000, 100000, 1);
                t.Start();
                var end = DateTime.Now.AddSeconds(8);
                while (DateTime.Now < end && t.Link != LinkState.Connected && t.Link != LinkState.Error)
                { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                string msg = t.Link == LinkState.Connected ? Lng.T("rtl_tcp antwortet.\r\nTuner: ") + t.Tuner
                           : Lng.T("Keine Verbindung.\r\n") + t.LastError;
                string po = (t.ProcOutput ?? "").Trim();
                if (po.Length > 0)
                {
                    var lines = po.Replace("\r", "").Split('\n');
                    int from = Math.Max(0, lines.Length - 10);
                    msg += Lng.T("\r\n\r\nAusgabe von rtl_tcp:\r\n") + string.Join("\r\n", lines, from, lines.Length - from);
                }
                t.Stop();
                Cursor = Cursors.Default;
                MessageBox.Show(this, msg, "Test Panadapter", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
        }

        void BuildAgTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            tl.Controls.Add(chkAg, 1, r++);
            var flHost = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            var bFind = new Button { Text = Lng.T("Suchen"), AutoSize = true };
            flHost.Controls.Add(cbAgHost);
            flHost.Controls.Add(new Label { Text = "Port", AutoSize = true, Margin = new Padding(8, 7, 3, 3) });
            flHost.Controls.Add(nuAgPort);
            tl.Controls.Add(L(Lng.T("IP-Adresse")), 0, r); tl.Controls.Add(flHost, 1, r++);
            tl.Controls.Add(bFind, 1, r++);
            tl.Controls.Add(Hint(Lng.T("„Suchen“ lauscht 3 Sekunden auf die Meldungen des AG im lokalen Netz (UDP 9007). Standard-TCP-Port ist 9007.")), 1, r++);
            var flPort = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            flPort.Controls.Add(rbAgA); flPort.Controls.Add(rbAgB);
            tl.Controls.Add(L(Lng.T("Radioport des K3")), 0, r); tl.Controls.Add(flPort, 1, r++);
            tl.Controls.Add(chkAgBand, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Abschalten, wenn der AG das Band bereits per BCD (z. B. vom microHAM) bekommt. Die Antennenwahl pro Band merkt sich ML-Control in beiden Fällen.")), 1, r++);
            var bTest = new Button { Text = "Test", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            tl.Controls.Add(bTest, 1, r++);
            tp.Controls.Add(tl);

            chkAg.Checked = cfg.AgEnabled;
            cbAgHost.Text = cfg.AgHost;
            nuAgPort.Value = Math.Max(1, Math.Min(65535, cfg.AgTcpPort));
            rbAgA.Checked = cfg.AgRadioPort != 2; rbAgB.Checked = cfg.AgRadioPort == 2;
            chkAgBand.Checked = cfg.AgSetBand;

            bFind.Click += (s, e) =>
            {
                Cursor = Cursors.WaitCursor; bFind.Enabled = false;
                var found = AntennaGenius.Discover(3000);
                Cursor = Cursors.Default; bFind.Enabled = true;
                if (found.Count == 0) { MessageBox.Show(this, Lng.T("Kein Antenna Genius im lokalen Netz gefunden.\r\nIP-Adresse bitte von Hand eintragen."), Lng.T("Suchen")); return; }
                cbAgHost.Items.Clear();
                foreach (var f in found) cbAgHost.Items.Add(f);
                cbAgHost.SelectedIndex = 0;
                nuAgPort.Value = found[0].Port;
                cbAgHost.DroppedDown = found.Count > 1;
            };
            bTest.Click += (s, e) =>
            {
                string host = AgHostText();
                if (host.Length == 0) { MessageBox.Show(this, Lng.T("Bitte IP-Adresse eintragen."), "Test"); return; }
                var t = new AntennaGenius();
                Cursor = Cursors.WaitCursor;
                t.Start(host, (int)nuAgPort.Value);
                var end = DateTime.Now.AddSeconds(6);
                while (DateTime.Now < end && !(t.Link == LinkState.Connected && t.Antennas.Count > 0 && t.BandsKnown) && t.Link != LinkState.Error)
                { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                System.Threading.Thread.Sleep(300);
                string msg;
                if (t.Link == LinkState.Connected)
                {
                    var sb = new System.Text.StringBuilder(Lng.T("Antenna Genius antwortet") + (t.Version.Length > 0 ? Lng.T(" (Firmware ") + t.Version + ")" : "") + Lng.T(".\r\n\r\nAntennen:\r\n"));
                    foreach (var a in t.Antennas) sb.Append("  " + a.Id + ": " + a.Name + "\r\n");
                    int nb = 0; foreach (var b in t.Bands) if (b.Id > 0) nb++;
                    sb.Append(Lng.T("\r\nBänder: ") + nb);
                    var pa = t.GetPort(1); var pb = t.GetPort(2);
                    sb.Append(Lng.T("\r\nPort A: Band ") + t.BandName(pa.Band) + ", RX " + pa.RxAnt + ", TX " + pa.TxAnt + (pa.Auto ? " (Auto/" + pa.Source + ")" : ""));
                    sb.Append(Lng.T("\r\nPort B: Band ") + t.BandName(pb.Band) + ", RX " + pb.RxAnt + ", TX " + pb.TxAnt + (pb.Auto ? " (Auto/" + pb.Source + ")" : ""));
                    msg = sb.ToString();
                }
                else msg = Lng.T("Keine Verbindung.\r\n") + t.LastError;
                t.Stop();
                Cursor = Cursors.Default;
                MessageBox.Show(this, msg, "Test Antenna Genius", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
        }

        void BuildPgTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            tl.Controls.Add(chkPg, 1, r++);
            var flHost = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            flHost.Controls.Add(tbPgHost);
            flHost.Controls.Add(new Label { Text = "Port", AutoSize = true, Margin = new Padding(8, 7, 3, 3) });
            flHost.Controls.Add(nuPgPort);
            tl.Controls.Add(L(Lng.T("IP-Adresse")), 0, r); tl.Controls.Add(flHost, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Standard-Port des PGXL ist 9008.")), 1, r++);
            tl.Controls.Add(L(Lng.T("Autorisierungscode")), 0, r); tl.Controls.Add(tbPgAuth, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Nur nötig, wenn der PGXL beim Verbinden einen Code verlangt (neuere Firmware mit aktivierter Autorisierung). Sonst leer lassen.")), 1, r++);
            var bTest = new Button { Text = "Test", AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
            tl.Controls.Add(bTest, 1, r++);
            tp.Controls.Add(tl);

            chkPg.Checked = cfg.PgEnabled;
            tbPgHost.Text = cfg.PgHost;
            nuPgPort.Value = Math.Max(1, Math.Min(65535, cfg.PgPort));
            tbPgAuth.Text = cfg.PgAuth;

            bTest.Click += (s, e) =>
            {
                string host = tbPgHost.Text.Trim();
                if (host.Length == 0) { MessageBox.Show(this, Lng.T("Bitte IP-Adresse eintragen."), "Test"); return; }
                var t = new PowerGenius();
                Cursor = Cursors.WaitCursor;
                t.Start(host, (int)nuPgPort.Value, tbPgAuth.Text.Trim());
                var end = DateTime.Now.AddSeconds(6);
                while (DateTime.Now < end && !(t.Link == LinkState.Connected && t.State.Length > 0) && t.Link != LinkState.Error)
                { Application.DoEvents(); System.Threading.Thread.Sleep(50); }
                string msg;
                if (t.Link == LinkState.Connected && t.State.Length > 0)
                    msg = Lng.T("Power Genius XL antwortet") + (t.Version.Length > 0 ? Lng.T(" (Firmware ") + t.Version + ")" : "") + ".\r\n\r\n" +
                          Lng.T("Zustand: ") + t.State + "\r\n" +
                          Lng.T("Port A: Band ") + t.Get("bandA") + Lng.T(", Quelle ") + t.Get("bsrcA") + "\r\n" +
                          Lng.T("Port B: Band ") + t.Get("bandB") + Lng.T(", Quelle ") + t.Get("bsrcB") + "\r\n" +
                          Lng.T("Lüfter: ") + t.Get("fanmode") + ", MEffA: " + t.Get("meffa");
                else msg = Lng.T("Keine Verbindung.\r\n") + (t.LastError.Length > 0 ? t.LastError : Lng.T("Keine Statusantwort erhalten."));
                t.Stop();
                Cursor = Cursors.Default;
                MessageBox.Show(this, msg, "Test Power Genius XL", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
        }

        void BuildFxTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            tl.Controls.Add(chkFx, 1, r++);
            tl.Controls.Add(L("Name"), 0, r); tl.Controls.Add(tbFxName, 1, r++);
            tl.Controls.Add(L(Lng.T("Seriennummer")), 0, r); tl.Controls.Add(tbFxSerial, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Format 0000-0000-0000-0000, nur Ziffern (Maestro lehnt andere ab). Ungültige Eingaben werden beim Speichern ersetzt. Nach einer Änderung muss das Radio im PGXL ggf. neu ausgewählt werden.")), 1, r++);
            tl.Controls.Add(L(Lng.T("Modell")), 0, r); tl.Controls.Add(cbFxModel, 1, r++);
            tl.Controls.Add(L("Version"), 0, r); tl.Controls.Add(tbFxVersion, 1, r++);
            tl.Controls.Add(L(Lng.T("Rufzeichen")), 0, r); tl.Controls.Add(tbFxCall, 1, r++);
            tl.Controls.Add(L(Lng.T("Netzwerk")), 0, r); tl.Controls.Add(cbFxIp, 1, r++);
            var fcw = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            fcw.Controls.Add(cbFxCwPort); fcw.Controls.Add(cbFxCwLine);
            fcw.Controls.Add(new Label { Text = Lng.T("Verzögerung"), AutoSize = true, Margin = new Padding(10, 6, 4, 0) });
            fcw.Controls.Add(nuFxCwDelay); fcw.Controls.Add(new Label { Text = "ms", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
            tl.Controls.Add(L(Lng.T("CW-Tastung")), 0, r); tl.Controls.Add(fcw, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Taste/Paddle aus Maestro bzw. AetherSDR schaltet DTR oder RTS dieses Ports (z. B. CW-Port des microHAM Routers). Die Verzögerung gleicht Netzschwankungen aus (Zeichen bleiben gleichmäßig); im LAN reichen 30–50 ms. PTT und Mikrofon des Clients nutzen die Einstellungen aus „Fernbetrieb“ bzw. „Audio“.")), 1, r++);
            tl.Controls.Add(Hint(Lng.T("Version „auto“ übernimmt die Version eines echten Flex im LAN (für Maestro/SmartSDR muss sie exakt passen); ohne Flex im LAN gilt ") + FlexEmu.FallbackVersion + "."), 1, r++);
            tl.Controls.Add(Hint(Lng.T("Das nachgebildete Radio kündigt sich im LAN an (UDP 4992) und nimmt Verbindungen auf TCP 4992 an. Zubehör (PGXL: Port A „Flex“) und Bedien-Clients (AetherSDR; Maestro/SmartSDR in Erprobung) können sich verbinden. Panadapter kommt vom RTL-SDR, RX-Audio von der Audio-Engine (Reiter „Audio / GhostLink“). Senden (PTT, Mikrofon, TUNE, CW) geht über den Bedien-Client. Alles wird in %AppData%\\ML-Control\\flexemu_*.log mitgeschnitten.")), 1, r++);
            tl.Controls.Add(L("Monitor"), 0, r); tl.Controls.Add(tbFxMon, 1, r++);
            var fl = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            var bLog = new Button { Text = Lng.T("Log-Ordner öffnen"), AutoSize = true };
            fl.Controls.Add(bFxMon); fl.Controls.Add(bLog);
            tl.Controls.Add(fl, 1, r++);
            tp.Controls.Add(tl);

            foreach (var m in new[] { "FLEX-6400", "FLEX-6600", "FLEX-6700", "FLEX-8400", "FLEX-8600" }) cbFxModel.Items.Add(m);
            chkFx.Checked = cfg.FxEnabled;
            tbFxName.Text = cfg.FxName; tbFxSerial.Text = cfg.FxSerial; cbFxModel.Text = cfg.FxModel;
            tbFxVersion.Text = cfg.FxVersion; tbFxCall.Text = cfg.FxCall;
            cbFxIp.Items.Add(Lng.P("automatisch", "automatic"));
            foreach (var a in FlexEmu.LocalIPv4()) cbFxIp.Items.Add(a.ToString());
            cbFxIp.SelectedIndex = 0;
            FillPorts(cbFxCwPort, cfg.FxCwPort);
            cbFxCwLine.Items.AddRange(new object[] { "DTR", "RTS" }); cbFxCwLine.SelectedIndex = cfg.FxCwLine == 1 ? 1 : 0;
            nuFxCwDelay.Value = Math.Max(0, Math.Min(500, cfg.FxCwDelay));
            for (int i = 1; i < cbFxIp.Items.Count; i++) if (cbFxIp.Items[i].ToString() == cfg.FxIp) cbFxIp.SelectedIndex = i;

            bFxMon.Click += (s, e) => { if (fxMonitor == null && fxLiveHandler == null) StartFxMonitor(); else StopFxMonitor(); };
            bLog.Click += (s, e) =>
            {
                string dir = Settings.Dir;
                try { System.IO.Directory.CreateDirectory(dir); System.Diagnostics.Process.Start(dir); } catch { }
            };
            FormClosing += (s, e) => StopFxMonitor();
        }

        void FillFx(FlexEmu f)
        {
            f.Nickname = tbFxName.Text.Trim().Replace(' ', '_'); f.Serial = tbFxSerial.Text.Trim().Replace(' ', '-');
            f.Model = cbFxModel.Text.Trim(); f.Version = tbFxVersion.Text.Trim(); f.Callsign = tbFxCall.Text.Trim();
            f.BindIp = cbFxIp.SelectedIndex > 0 ? cbFxIp.SelectedItem.ToString() : "";
        }

        void StartFxMonitor()
        {
            tbFxMon.Text = "";
            if (FxLive != null && FxLive.Link == LinkState.Connected)
            {
                fxLiveHandler = t =>
                {
                    try { BeginInvoke((Action)(() => { if (tbFxMon.TextLength > 60000) tbFxMon.Text = tbFxMon.Text.Substring(30000); tbFxMon.AppendText(t + "\r\n"); })); }
                    catch { }
                };
                FxLive.Log += fxLiveHandler;
                tbFxMon.Text = Lng.T("Mitschnitt der laufenden Emulation (") + FxLive.ClientCount + Lng.T(" Client(s)) …\r\n");
                bFxMon.Text = Lng.T("Monitor stoppen");
                return;
            }
            fxMonitor = new FlexEmu(CatSource ?? new K3Cat());
            FillFx(fxMonitor);
            fxMonitor.Log += t =>
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (tbFxMon.TextLength > 60000) tbFxMon.Text = tbFxMon.Text.Substring(30000);
                        tbFxMon.AppendText(t + "\r\n");
                    }));
                }
                catch { }
            };
            fxMonitor.Start();
            if (fxMonitor.Link == LinkState.Error) { tbFxMon.Text = fxMonitor.LastError; fxMonitor = null; return; }
            bFxMon.Text = Lng.T("Monitor stoppen");
        }

        void StopFxMonitor()
        {
            if (fxLiveHandler != null && FxLive != null) { FxLive.Log -= fxLiveHandler; fxLiveHandler = null; }
            if (fxMonitor != null) { fxMonitor.Stop(); fxMonitor = null; }
            bFxMon.Text = Lng.T("Monitor starten");
        }

        string AgHostText()
        {
            var f = cbAgHost.SelectedItem as AntennaGenius.Found;
            if (f != null && cbAgHost.Text == f.ToString()) return f.Ip;
            string t = (cbAgHost.Text ?? "").Trim();
            int sp = t.IndexOf(' ');
            return sp > 0 ? t.Substring(0, sp) : t;
        }

        void FillPan(RtlPan t)
        {
            t.Host = tbPanHost.Text.Trim().Length > 0 ? tbPanHost.Text.Trim() : "127.0.0.1";
            t.Port = (int)nuPanPort.Value;
            t.AutoStart = chkPanAuto.Checked;
            t.ExePath = tbPanExe.Text.Trim();
            t.SampleRate = PanRates[Math.Max(0, cbPanRate.SelectedIndex)];
            t.Ppm = (int)nuPanPpm.Value;
            t.RtlAgc = chkPanRtlAgc.Checked;
            t.GainTenths = cbPanGain.SelectedIndex <= 0 ? -1 : (int)Math.Round(R820Gains[cbPanGain.SelectedIndex - 1] * 10);
            t.DirectAuto = chkPanDirect.Checked;
            t.UpconvHz = ParseUpconv();
            t.Invert = chkPanInvert.Checked;
        }

        long ParseUpconv()
        {
            double mhz;
            if (double.TryParse(tbPanUpconv.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out mhz) && mhz >= 0 && mhz < 10000)
                return (long)Math.Round(mhz * 1e6);
            return 0;
        }

        ComboBox NewActionBox()
        {
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
            CopyActions(cb);
            return cb;
        }

        static void CopyActions(ComboBox cb)
        {
            foreach (var a in FlexControlInput.Actions) cb.Items.Add(a[1]);
        }

        static void SelectAction(ComboBox cb, string key)
        {
            int idx = 0;
            for (int i = 0; i < FlexControlInput.Actions.Length; i++) if (FlexControlInput.Actions[i][0] == key) idx = i;
            cb.SelectedIndex = idx;
        }

        static string ActionKey(ComboBox cb)
        {
            int i = cb.SelectedIndex;
            return i >= 0 && i < FlexControlInput.Actions.Length ? FlexControlInput.Actions[i][0] : "none";
        }

        void StartMonitor()
        {
            string port = SelectedPort(cbFcPort);
            if (port.Length == 0) return;
            monitorLog.Clear();
            tbMonitor.Text = Lng.T("warte auf Daten von ") + port + " …";
            monitor = new FlexControlInput();
            monitor.TokenReceived += t =>
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        monitorLog.Add(t);
                        if (monitorLog.Count > 12) monitorLog.RemoveAt(0);
                        tbMonitor.Text = string.Join(" ", monitorLog.ToArray());
                        if (FlexControlInput.IsButton(t) && t.Length > 0)
                        {
                            bool known = false;
                            foreach (var bc in FlexControlInput.ButtonCodes) if (bc[0] == t) known = true;
                            if (!known && tbExtraCode.Text.Trim().Length == 0) tbExtraCode.Text = t;
                        }
                    }));
                }
                catch { }
            };
            monitor.Start(port);
            bMonitor.Text = Lng.T("Monitor stoppen");
        }

        void StopMonitor()
        {
            if (monitor != null) { monitor.Stop(); monitor = null; }
            bMonitor.Text = Lng.T("Monitor starten");
        }

        void Save()
        {
            string port = SelectedPort(cbPort);
            if (port.Length == 0) { MessageBox.Show(this, Lng.T("Bitte einen COM-Port für den K3 wählen."), Text); return; }
            string fcPort = SelectedPort(cbFcPort);
            if (chkFc.Checked && fcPort.Length == 0) { MessageBox.Show(this, Lng.T("Bitte einen Anschluss für den FlexControl wählen."), Text); return; }
            if (chkFc.Checked && string.Equals(fcPort, port, StringComparison.OrdinalIgnoreCase))
            { MessageBox.Show(this, Lng.T("K3 und FlexControl können nicht denselben Anschluss nutzen."), Text); return; }
            if (chkAg.Checked && AgHostText().Length == 0) { MessageBox.Show(this, Lng.T("Bitte die IP-Adresse des Antenna Genius eintragen."), Text); return; }
            if (chkPg.Checked && tbPgHost.Text.Trim().Length == 0) { MessageBox.Show(this, Lng.T("Bitte die IP-Adresse des Power Genius XL eintragen."), Text); return; }
            if (!ValidateNet()) return;
            StopMonitor();
            cfg.Port = port;
            cfg.Baud = Bauds[cbBaud.SelectedIndex];
            cfg.PollMs = Polls[cbPoll.SelectedIndex];
            var rsel = cbRadio.Selected ?? Radios.All[0];
            cfg.Radio = rsel.Id;
            cfg.IcAddr = CivAddr();
            cfg.MaxPower = rsel.Powers[Math.Max(0, Math.Min(rsel.Powers.Length - 1, cbPwr.SelectedIndex))];
            cfg.AutoConnect = chkAuto.Checked;
            cfg.RtsDtrOff = chkRts.Checked;
            cfg.Language = cbLang.SelectedIndex == 1 ? "de" : "en";
            cfg.FcEnabled = chkFc.Checked;
            if (fcPort.Length > 0) cfg.FcPort = fcPort;
            cfg.FcAccel = chkAccel.Checked;
            cfg.FcReverse = chkRev.Checked;
            var map = new Dictionary<string, string>();
            foreach (var kv in mapBoxes) map[kv.Key] = ActionKey(kv.Value);
            string extra = tbExtraCode.Text.Trim().TrimEnd(';').ToUpperInvariant();
            if (extra.Length > 0 && !extra.Contains(",") && !extra.Contains("=")) map[extra] = ActionKey(cbExtraAct);
            cfg.SetFcMap(map);
            var tmp = new RtlPan();
            FillPan(tmp);
            cfg.PanHost = tmp.Host; cfg.PanPort = tmp.Port; cfg.PanAutoStart = tmp.AutoStart; cfg.PanExe = tmp.ExePath;
            cfg.PanRate = tmp.SampleRate; cfg.PanPpm = tmp.Ppm; cfg.PanRtlAgc = tmp.RtlAgc; cfg.PanGain = tmp.GainTenths;
            cfg.PanDirectAuto = tmp.DirectAuto; cfg.PanUpconv = tmp.UpconvHz; cfg.PanInvert = tmp.Invert;
            cfg.PanRxAnt = chkPanRxAnt.Checked;
            cfg.AgEnabled = chkAg.Checked;
            cfg.AgHost = AgHostText();
            cfg.AgTcpPort = (int)nuAgPort.Value;
            cfg.AgRadioPort = rbAgB.Checked ? 2 : 1;
            cfg.AgSetBand = chkAgBand.Checked;
            StopFxMonitor();
            var fxTmp = new FlexEmu(new K3Cat());
            FillFx(fxTmp);
            cfg.FxEnabled = chkFx.Checked;
            cfg.FxName = fxTmp.Nickname.Length > 0 ? fxTmp.Nickname : "K3-Control";
            cfg.FxSerial = FlexEmu.FixSerial(fxTmp.Serial, fxTmp.Model.Length > 0 ? fxTmp.Model : "FLEX-6600");
            cfg.FxModel = fxTmp.Model.Length > 0 ? fxTmp.Model : "FLEX-6600";
            cfg.FxVersion = fxTmp.Version.Length > 0 ? fxTmp.Version : "auto";
            cfg.FxCall = fxTmp.Callsign;
            cfg.FxIp = fxTmp.BindIp;
            cfg.FxCwPort = SelectedPort(cbFxCwPort);
            cfg.FxCwLine = cbFxCwLine.SelectedIndex == 1 ? 1 : 0;
            cfg.FxCwDelay = (int)nuFxCwDelay.Value;
            SaveNet();
            cfg.PgEnabled = chkPg.Checked;
            cfg.PgHost = tbPgHost.Text.Trim();
            cfg.PgPort = (int)nuPgPort.Value;
            cfg.PgAuth = tbPgAuth.Text.Trim();
            SaveRl();
            DialogResult = DialogResult.OK;
        }

        static string SelectedPort(ComboBox cb)
        {
            string t = (cb.Text ?? "").Trim();
            var m = Regex.Match(t, @"^(COM\d+)", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value.ToUpperInvariant();
            return t; // tcp:host:port oder (Mono) /dev/tty…
        }

        static void FillPorts(ComboBox cb, string keep)
        {
            cb.Items.Clear();
            var names = new List<string>();
            try { names.AddRange(SerialPort.GetPortNames()); } catch { }
            var friendly = FriendlyNames();
            names.Sort((a, b) => PortNum(a).CompareTo(PortNum(b)));
            int sel = -1;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
            {
                if (!seen.Add(n)) continue;
                string f;
                string text = friendly.TryGetValue(n, out f) ? n + " – " + f : n;
                int idx = cb.Items.Add(text);
                if (string.Equals(n, keep, StringComparison.OrdinalIgnoreCase)) sel = idx;
            }
            if (sel >= 0) cb.SelectedIndex = sel;
            else cb.Text = keep ?? "";
        }

        static int PortNum(string n)
        {
            var m = Regex.Match(n, @"\d+");
            int v;
            return m.Success && int.TryParse(m.Value, out v) ? v : 9999;
        }

        /// <summary>Gerätenamen der COM-Ports per WMI (nur Windows).</summary>
        static Dictionary<string, string> FriendlyNames()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return d;
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                {
                    foreach (var o in s.Get())
                    {
                        string name = Convert.ToString(o["Name"]);
                        var m = Regex.Match(name ?? "", @"\((COM\d+)\)");
                        if (m.Success) d[m.Groups[1].Value] = name.Replace(m.Value, "").Trim();
                    }
                }
            }
            catch { }
            return d;
        }
    }

    /// <summary>Direkte Frequenzeingabe (Doppelklick auf die Anzeige).</summary>
    public class FreqForm : Form
    {
        readonly TextBox tb = new TextBox { Width = 160 };
        public long Hz { get; private set; }

        public FreqForm(string vfo, long current)
        {
            Text = Lng.T("Frequenz ") + vfo;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9f);
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
            fl.Controls.Add(new Label { Text = Lng.T("Frequenz in kHz (z. B. 14025,3):"), AutoSize = true });
            tb.Text = current > 0 ? (current / 1000.0).ToString("0.00", CultureInfo.CurrentCulture) : "";
            fl.Controls.Add(tb);
            var bp = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            var ok = new Button { Text = "OK", AutoSize = true };
            var cancel = new Button { Text = Lng.T("Abbrechen"), DialogResult = DialogResult.Cancel, AutoSize = true };
            bp.Controls.Add(cancel); bp.Controls.Add(ok);
            fl.Controls.Add(bp);
            Controls.Add(fl);
            AcceptButton = ok; CancelButton = cancel;
            ok.Click += (s, e) =>
            {
                double khz;
                string t = tb.Text.Trim().Replace(',', '.');
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out khz) && khz > 0 && khz < 100000000)
                {
                    Hz = (long)Math.Round(khz * 1000);
                    DialogResult = DialogResult.OK;
                }
                else MessageBox.Show(this, Lng.T("Ungültige Frequenz."), Text);
            };
            Shown += (s, e) => { tb.SelectAll(); tb.Focus(); };
        }
    }
}
