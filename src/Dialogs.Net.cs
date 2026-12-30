using System;
using System.Drawing;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Setup-Reiter „Audio / GhostLink“ und „Webserver“.</summary>
    public partial class SetupForm
    {
        public AudioHub AudioLive;
        public GhostLinkServer GlLive;

        readonly CheckBox chkGl = new CheckBox { Text = Lng.T("GhostLink-Server aktiv (Audio für GhostBox und GhostLink-Clients)"), AutoSize = true };
        readonly TextBox tbGlInst = new TextBox { Width = 120 };
        readonly CheckBox chkGlAuto = new CheckBox { Text = Lng.T("Ports aus dem Instanznamen"), AutoSize = true };
        readonly NumericUpDown nuGlTx = new NumericUpDown { Minimum = 1, Maximum = 65535, Width = 70 };
        readonly NumericUpDown nuGlRx = new NumericUpDown { Minimum = 1, Maximum = 65535, Width = 70 };
        readonly ComboBox cbAuIn = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
        readonly ComboBox cbAuOut = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
        readonly NumericUpDown nuAuRx = new NumericUpDown { Minimum = -30, Maximum = 30, Width = 60 };
        readonly NumericUpDown nuAuTx = new NumericUpDown { Minimum = -30, Maximum = 30, Width = 60 };
        readonly ComboBox cbGlRate = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        readonly Label lAuLevel = new Label { AutoSize = true, Font = new Font("Consolas", 9f), Margin = new Padding(3, 7, 3, 3) };
        static readonly int[] GlRates = { 16000, 24000, 32000, 48000, 64000 };

        readonly CheckBox chkWeb = new CheckBox { Text = Lng.T("Webserver aktiv (Fernbedienung im Browser)"), AutoSize = true };
        readonly NumericUpDown nuWebPort = new NumericUpDown { Minimum = 1, Maximum = 65535, Width = 70 };
        readonly TextBox tbWebAllow = new TextBox { Width = 280 };
        readonly NumericUpDown nuWebFps = new NumericUpDown { Minimum = 2, Maximum = 20, Width = 60 };
        readonly NumericUpDown nuWebQ = new NumericUpDown { Minimum = 30, Maximum = 95, Width = 60 };

        readonly CheckBox chkWebAudio = new CheckBox { Text = Lng.T("Audio im Browser (RX-Audio, Mikrofon mit PTT) – nur über HTTPS"), AutoSize = true };
        readonly ComboBox cbWebKbps = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        static readonly int[] WebKbps = { 12, 16, 24, 32, 48 };
        readonly ComboBox cbPttMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        readonly ComboBox cbPttPort = new ComboBox { Width = 280 };
        readonly NumericUpDown nuPttMax = new NumericUpDown { Minimum = 0, Maximum = 1800, Width = 70 };
        readonly ComboBox cbWkPort = new ComboBox { Width = 280 };
        readonly NumericUpDown nuWkWpm = new NumericUpDown { Minimum = 5, Maximum = 60, Width = 60 };
        readonly TextBox[] tbMacro = new TextBox[8];

        // Testton/Keine Ausgabe werden intern unter festem Namen gespeichert, aber in der eingestellten Sprache angezeigt
        static string AuShow(string n)
        {
            if (n == AudioHub.TestTone) return Lng.P(n, "(Test tone 700 Hz)");
            if (n == AudioHub.NoOutput) return Lng.P(n, "(No output)");
            return n;
        }
        static string AuStore(string n)
        {
            if (n == "(Test tone 700 Hz)") return AudioHub.TestTone;
            if (n == "(No output)") return AudioHub.NoOutput;
            return n;
        }

        void BuildNetTabs(TabControl tabs)
        {
            var tpAu = new TabPage("Audio / GhostLink") { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            var tpWeb = new TabPage(Lng.T("Webserver")) { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            var tpRem = new TabPage(Lng.T("Fernbetrieb")) { Padding = new Padding(10), UseVisualStyleBackColor = true, AutoScroll = true };
            tabs.TabPages.Add(tpAu); tabs.TabPages.Add(tpWeb); tabs.TabPages.Add(tpRem);
            BuildAudioTab(tpAu);
            BuildWebTab(tpWeb);
            BuildRemoteTab(tpRem);
        }

        void BuildAudioTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            tl.Controls.Add(chkGl, 1, r++);
            tl.Controls.Add(L(Lng.T("Instanz")), 0, r); tl.Controls.Add(tbGlInst, 1, r++);
            var fl = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            fl.Controls.Add(chkGlAuto);
            fl.Controls.Add(new Label { Text = "TX", AutoSize = true, Margin = new Padding(10, 7, 3, 3) }); fl.Controls.Add(nuGlTx);
            fl.Controls.Add(new Label { Text = "RX", AutoSize = true, Margin = new Padding(8, 7, 3, 3) }); fl.Controls.Add(nuGlRx);
            tl.Controls.Add(L("Ports"), 0, r); tl.Controls.Add(fl, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Wie in GhostLink: „Transmit PORT“ (hier kommt das RX-Audio heraus) und „Receive PORT“ (Mikrofon). Für „K3s“ 5481/5482. ") +
                                 Lng.T("Die GhostLink.exe-Instanz mit demselben Namen muss beendet sein; andere Instanzen (zweites Radio) laufen ungestört weiter. ") +
                                 Lng.T("Ports in der Windows-Firewall freigeben.")), 1, r++);
            tl.Controls.Add(L(Lng.T("Audio-Eingang (RX)")), 0, r); tl.Controls.Add(cbAuIn, 1, r++);
            tl.Controls.Add(L(Lng.T("Audio-Ausgang (TX)")), 0, r); tl.Controls.Add(cbAuOut, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Beim micro KEYER II: Eingang „Line (USB Audio CODEC)“ bzw. „Mikrofon (USB Audio CODEC)“, Ausgang „Lautsprecher (USB Audio CODEC)“. Format 48 kHz mono, Rahmen 20 ms.")), 1, r++);
            var fg = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            fg.Controls.Add(new Label { Text = "RX", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }); fg.Controls.Add(nuAuRx);
            fg.Controls.Add(new Label { Text = "dB    TX", AutoSize = true, Margin = new Padding(3, 7, 3, 3) }); fg.Controls.Add(nuAuTx);
            fg.Controls.Add(new Label { Text = "dB", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            tl.Controls.Add(L(Lng.T("Pegel")), 0, r); tl.Controls.Add(fg, 1, r++);
            tl.Controls.Add(L(Lng.T("Opus-Bitrate (RX)")), 0, r); tl.Controls.Add(cbGlRate, 1, r++);
            tl.Controls.Add(L(Lng.T("Anzeige")), 0, r); tl.Controls.Add(lAuLevel, 1, r++);
            tp.Controls.Add(tl);

            chkGl.Checked = cfg.GlEnabled;
            tbGlInst.Text = cfg.GlInstance;
            chkGlAuto.Checked = cfg.GlTxPort <= 0;
            nuGlTx.Value = cfg.GlTxPort > 0 ? cfg.GlTxPort : GhostLinkServer.DefaultTxPort(cfg.GlInstance);
            nuGlRx.Value = cfg.GlRxPort > 0 ? cfg.GlRxPort : GhostLinkServer.DefaultRxPort(cfg.GlInstance);
            Action syncPorts = () =>
            {
                nuGlTx.Enabled = nuGlRx.Enabled = !chkGlAuto.Checked;
                if (chkGlAuto.Checked)
                {
                    nuGlTx.Value = GhostLinkServer.DefaultTxPort(tbGlInst.Text.Trim());
                    nuGlRx.Value = GhostLinkServer.DefaultRxPort(tbGlInst.Text.Trim());
                }
            };
            chkGlAuto.CheckedChanged += (s, e) => syncPorts();
            tbGlInst.TextChanged += (s, e) => syncPorts();
            syncPorts();

            cbAuIn.Items.Add(Lng.T("(Windows-Standard)"));
            foreach (var n in AudioHub.InputNames()) cbAuIn.Items.Add(AuShow(n));
            cbAuOut.Items.Add(Lng.T("(Windows-Standard)"));
            foreach (var n in AudioHub.OutputNames()) cbAuOut.Items.Add(AuShow(n));
            SelectByText(cbAuIn, AuShow(cfg.AuIn));
            SelectByText(cbAuOut, AuShow(cfg.AuOut));
            nuAuRx.Value = Math.Max(-30, Math.Min(30, cfg.AuRxGain));
            nuAuTx.Value = Math.Max(-30, Math.Min(30, cfg.AuTxGain));
            foreach (var b in GlRates) cbGlRate.Items.Add(b / 1000 + " kbit/s");
            int bi = Array.IndexOf(GlRates, cfg.GlBitrate);
            cbGlRate.SelectedIndex = bi >= 0 ? bi : 2;

            var t = new Timer { Interval = 200 };
            t.Tick += (s, e) =>
            {
                var a = AudioLive; var g = GlLive;
                if (a == null || !a.Running) { lAuLevel.Text = Lng.T("Audio aus"); return; }
                string err = a.LastError.Length > 0 ? "  " + a.LastError : "";
                string glc = g == null ? "" : g.Link == LinkState.Error ? "  " + g.LastError : g.TxClient.Length > 0 || g.RxClient.Length > 0 ? "  Client " + (g.TxClient.Length > 0 ? g.TxClient : g.RxClient) : Lng.T("  kein Client");
                lAuLevel.Text = "RX " + Bar(a.RxPeak) + "  TX " + Bar(a.TxPeak) + glc + err;
            };
            t.Start();
            FormClosed += (s, e) => t.Dispose();
        }

        static string Bar(float peak)
        {
            int n = peak <= 0 ? 0 : (int)Math.Round(Math.Max(0, 20 * Math.Log10(peak) + 60) / 6.0);   // −60..0 dBFS in 10 Stufen
            n = Math.Max(0, Math.Min(10, n));
            return new string('█', n) + new string('·', 10 - n);
        }

        static void SelectByText(ComboBox cb, string text)
        {
            cb.SelectedIndex = 0;
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 1; i < cb.Items.Count; i++) if (cb.Items[i].ToString() == text) { cb.SelectedIndex = i; return; }
            cb.Items.Add(text);   // Gerät gerade nicht vorhanden: Einstellung behalten
            cb.SelectedIndex = cb.Items.Count - 1;
        }

        void BuildWebTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            tl.Controls.Add(chkWeb, 1, r++);
            tl.Controls.Add(L("Port"), 0, r); tl.Controls.Add(nuWebPort, 1, r++);
            tl.Controls.Add(L(Lng.T("Erlaubte Adressen")), 0, r); tl.Controls.Add(tbWebAllow, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Nur Verbindungen aus diesen Bereichen werden angenommen (CIDR, mit Komma getrennt), z. B. „192.168.0.0/16“ oder nur der Caddy-Rechner als „<IP>/32“. Der eigene PC (127.0.0.1) ist immer erlaubt.")), 1, r++);
            var fb = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            fb.Controls.Add(nuWebFps);
            fb.Controls.Add(new Label { Text = Lng.T("Bilder/s    JPEG-Qualität (Panadapter)"), AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            fb.Controls.Add(nuWebQ);
            tl.Controls.Add(L(Lng.T("Bildrate")), 0, r); tl.Controls.Add(fb, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Übertragen werden nur geänderte Bildteile. Weniger Bilder/s und niedrigere Qualität sparen Bandbreite (v. a. der Wasserfall).")), 1, r++);
            var urls = new System.Collections.Generic.List<string>();
            foreach (var a in FlexEmu.LocalIPv4()) urls.Add("http://" + a + ":" + cfg.WebPort);
            tl.Controls.Add(L(Lng.T("Adresse im LAN")), 0, r);
            tl.Controls.Add(new TextBox { Text = string.Join("  ", urls.ToArray()), ReadOnly = true, Width = 320, BorderStyle = BorderStyle.None, BackColor = SystemColors.Control, Margin = new Padding(3, 7, 3, 3) }, 1, r++);
            tl.Controls.Add(L("Caddy"), 0, r);
            var ip = FlexEmu.LocalIPv4();
            tl.Controls.Add(new TextBox
            {
                Multiline = true, ReadOnly = true, Width = 320, Height = 110, Font = new Font("Consolas", 8.5f), ScrollBars = ScrollBars.Vertical,
                Text = "k3.dd2ml.de {\r\n    basic_auth {\r\n        ulli " + Lng.P("<Hash von caddy hash-password>", "<hash from caddy hash-password>") + "\r\n    }\r\n    reverse_proxy " +
                       (ip.Count > 0 ? ip[0].ToString() : "<Stations-PC>") + ":" + cfg.WebPort + "\r\n}"
            }, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Caddy übernimmt HTTPS und Benutzer/Passwort; WebSockets reicht reverse_proxy ohne weitere Einstellung durch. In der Windows-Firewall den Port nur für das LAN freigeben.")), 1, r++);
            tp.Controls.Add(tl);

            chkWeb.Checked = cfg.WebEnabled;
            nuWebPort.Value = Math.Max(1, Math.Min(65535, cfg.WebPort));
            tbWebAllow.Text = cfg.WebAllow;
            nuWebFps.Value = Math.Max(2, Math.Min(20, cfg.WebFps));
            nuWebQ.Value = Math.Max(30, Math.Min(95, cfg.WebQuality));
        }

        void BuildRemoteTab(TabPage tp)
        {
            var tl = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
            int r = 0;
            tl.Controls.Add(chkWebAudio, 1, r++);
            tl.Controls.Add(L(Lng.T("Opus-Bitrate")), 0, r); tl.Controls.Add(cbWebKbps, 1, r++);
            tl.Controls.Add(Hint(Lng.T("Audiogerät und Pegel wie im Reiter „Audio / GhostLink“. Browser erlauben das Mikrofon nur über HTTPS (also über Caddy, nicht über http://…:Port im LAN).")), 1, r++);
            tl.Controls.Add(L("PTT"), 0, r); tl.Controls.Add(cbPttMode, 1, r++);
            var fp = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            fp.Controls.Add(cbPttPort);
            tl.Controls.Add(L("PTT-Port"), 0, r); tl.Controls.Add(fp, 1, r++);
            tl.Controls.Add(Hint(Lng.T("CAT: ML-Control schickt TX;/RX;. RTS/DTR: Port des microHAM-Routers mit PTT auf RTS bzw. DTR – dann schaltet der micro KEYER den Audioweg beim Senden selbst um. Der Port wird nur geöffnet, solange jemand fernbedient.")), 1, r++);
            var fm = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            fm.Controls.Add(nuPttMax);
            fm.Controls.Add(new Label { Text = Lng.T("s  (0 = aus)"), AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            tl.Controls.Add(L(Lng.T("Max. Sendezeit")), 0, r); tl.Controls.Add(fm, 1, r++);
            tl.Controls.Add(L(Lng.T("WinKey-Port (CW)")), 0, r); tl.Controls.Add(cbWkPort, 1, r++);
            var fw = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            fw.Controls.Add(nuWkWpm);
            fw.Controls.Add(new Label { Text = "WpM", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            tl.Controls.Add(L(Lng.T("CW-Tempo")), 0, r); tl.Controls.Add(fw, 1, r++);
            tl.Controls.Add(Hint(Lng.T("WinKey-Port des micro KEYER II (microHAM-Router). Er wird erst beim ersten CW-Text geöffnet und wieder freigegeben, wenn die Fernbedienung endet – solange kann der Logger ihn nicht nutzen.")), 1, r++);
            for (int i = 0; i < 8; i++)
            {
                tbMacro[i] = new TextBox { Width = 280, Text = cfg.WkMacros[i] };
                tl.Controls.Add(L("F" + (i + 1)), 0, r); tl.Controls.Add(tbMacro[i], 1, r++);
            }
            tp.Controls.Add(tl);

            chkWebAudio.Checked = cfg.WebAudio;
            foreach (var k in WebKbps) cbWebKbps.Items.Add(k + " kbit/s");
            int ki = Array.IndexOf(WebKbps, cfg.WebAudioKbps);
            cbWebKbps.SelectedIndex = ki >= 0 ? ki : 2;
            cbPttMode.Items.AddRange(new object[] { "CAT (TX; / RX;)", Lng.T("RTS am PTT-Port"), Lng.T("DTR am PTT-Port") });
            cbPttMode.SelectedIndex = Math.Max(0, Math.Min(2, cfg.PttMode));
            FillPorts(cbPttPort, cfg.PttPort);
            FillPorts(cbWkPort, cfg.WkPort);
            Action sync = () => cbPttPort.Enabled = cbPttMode.SelectedIndex > 0;
            cbPttMode.SelectedIndexChanged += (s, e) => sync();
            sync();
            nuPttMax.Value = Math.Max(0, Math.Min(1800, cfg.PttMaxSec));
            nuWkWpm.Value = Math.Max(5, Math.Min(60, cfg.WkWpm));
        }

        bool ValidateNet()
        {
            if (cbPttMode.SelectedIndex > 0 && SelectedPort(cbPttPort).Length == 0)
            {
                MessageBox.Show(this, Lng.T("Bitte den COM-Port für die PTT wählen (oder PTT über CAT)."), Text);
                return false;
            }
            if (chkWeb.Checked && WebServer.IpRange.ParseList(tbWebAllow.Text).Count == 0)
            {
                MessageBox.Show(this, Lng.T("Bitte mindestens einen erlaubten Adressbereich eintragen, z. B. 192.168.0.0/16."), Text);
                return false;
            }
            if (chkGl.Checked && tbGlInst.Text.Trim().Length == 0 && chkGlAuto.Checked)
            {
                MessageBox.Show(this, Lng.T("Bitte einen Instanznamen eintragen (z. B. K3s)."), Text);
                return false;
            }
            return true;
        }

        void SaveNet()
        {
            cfg.GlEnabled = chkGl.Checked;
            cfg.GlInstance = tbGlInst.Text.Trim();
            cfg.GlTxPort = chkGlAuto.Checked ? 0 : (int)nuGlTx.Value;
            cfg.GlRxPort = chkGlAuto.Checked ? 0 : (int)nuGlRx.Value;
            cfg.GlBitrate = GlRates[Math.Max(0, cbGlRate.SelectedIndex)];
            cfg.AuIn = cbAuIn.SelectedIndex > 0 ? AuStore(cbAuIn.SelectedItem.ToString()) : "";
            cfg.AuOut = cbAuOut.SelectedIndex > 0 ? AuStore(cbAuOut.SelectedItem.ToString()) : "";
            cfg.AuRxGain = (int)nuAuRx.Value;
            cfg.AuTxGain = (int)nuAuTx.Value;
            cfg.WebEnabled = chkWeb.Checked;
            cfg.WebPort = (int)nuWebPort.Value;
            cfg.WebAllow = tbWebAllow.Text.Trim();
            cfg.WebFps = (int)nuWebFps.Value;
            cfg.WebQuality = (int)nuWebQ.Value;
            cfg.WebAudio = chkWebAudio.Checked;
            cfg.WebAudioKbps = WebKbps[Math.Max(0, cbWebKbps.SelectedIndex)];
            cfg.PttMode = cbPttMode.SelectedIndex;
            cfg.PttPort = SelectedPort(cbPttPort);
            cfg.PttMaxSec = (int)nuPttMax.Value;
            cfg.WkPort = SelectedPort(cbWkPort);
            cfg.WkWpm = (int)nuWkWpm.Value;
            for (int i = 0; i < 8; i++) cfg.WkMacros[i] = tbMacro[i].Text.Trim();
        }
    }
}
