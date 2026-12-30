using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace K3Control
{
    public class MainForm : Form
    {
        readonly Settings cfg = Settings.Load();
        readonly K3Cat cat = new K3Cat();
        readonly FlexControlInput fc = new FlexControlInput();
        readonly RtlPan pan = new RtlPan();
        readonly AntennaGenius ag = new AntennaGenius();
        readonly PowerGenius pg = new PowerGenius();
        FlexEmu fx;
        readonly AudioHub audio = new AudioHub();
        GhostLinkServer gl;
        WebServer web;
        PttControl ptt;
        readonly WinKey wk = new WinKey();
        readonly ToolStripStatusLabel lGl = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lWeb = new ToolStripStatusLabel();
        string shownGl = null, shownWeb = null;
        readonly ToolStripStatusLabel lFx = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lRl = new ToolStripStatusLabel { Margin = new Padding(0, 3, 12, 2) };
        readonly DenkoviRelay relay = new DenkoviRelay();
        DateTime relayStart;
        string shownRl = null;
        string shownFx = null;
        readonly ToolStripStatusLabel lPg = new ToolStripStatusLabel();
        LinkState shownPg = (LinkState)(-1);
        int agLastBand = -1;
        LinkState agLastLink = LinkState.Stopped;
        readonly ToolStripStatusLabel lAg = new ToolStripStatusLabel();
        LinkState shownAg = (LinkState)(-1);
        LinkState lastK3Link = LinkState.Stopped;
        DateTime? needRxAnt;
        ToolStripMenuItem miPan;
        readonly ToolStripMenuItem[] miPos = new ToolStripMenuItem[4];
        Dictionary<string, string> fcMap;
        readonly K3Panel panel;
        readonly StatusStrip ss = new StatusStrip();
        readonly ToolStripStatusLabel lLink = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lPort = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lFw = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lFc = new ToolStripStatusLabel();
        readonly ToolStripStatusLabel lMsg = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        ToolStripMenuItem miConnect, miTop;
        readonly Timer ui = new Timer { Interval = 40 };
        bool shownOff;
        LinkState shownLink = (LinkState)(-1), shownFc = (LinkState)(-1);
        string shownPort = null, shownFw = null, shownMsg = null;

        public const string Version = "0.4.1 (Beta)";

        public MainForm()
        {
            Text = "ML-Control";
            BackColor = Color.FromArgb(21, 22, 24);
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            try
            {
                var ico = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
                if (ico != null) Icon = new Icon(ico);
            }
            catch { }

            // Menü
            BuildMenu();
            Lng.Changed += OnLanguageChanged;

            // Statusleiste
            lLink.Margin = new Padding(4, 3, 12, 2);
            lPort.Margin = new Padding(0, 3, 12, 2);
            lFw.Margin = new Padding(0, 3, 12, 2);
            lFc.Margin = new Padding(0, 3, 12, 2);
            lAg.Margin = new Padding(0, 3, 12, 2);
            lPg.Margin = new Padding(0, 3, 12, 2);
            lFx.Margin = new Padding(0, 3, 12, 2);
            lGl.Margin = new Padding(0, 3, 12, 2);
            lWeb.Margin = new Padding(0, 3, 12, 2);
            ss.Items.AddRange(new ToolStripItem[] { lLink, lPort, lFw, lFc, lAg, lPg, lRl, lFx, lGl, lWeb, lMsg });
            ss.SizingGrip = true;

            panel = new K3Panel(cat, cfg) { Dock = DockStyle.Fill };
            panel.FnToggled += old => FitToDesign(old);
            panel.PowerClick += remote => TogglePower(!remote);
            panel.Pan = pan;
            cat.ScopeData += pan.PushScope;
            cat.ScopeNeed = pan.ScopeNeed;
            panel.Ag = ag;
            panel.Pg = pg;
            panel.PgToggleOperate = TogglePgOperate;
            panel.AgSelect = AgSelect;
            panel.AgCurrentBand = () => panel.LinkOk && cat.State.FreqA > 0 ? ag.BandFor(cat.State.FreqA) : 0;
            Controls.Add(panel);
            Controls.Add(ss);
            Controls.Add(ms);
            MainMenuStrip = ms;
            panel.BringToFront();

            // Größe/Position
            int chrome = ms.PreferredSize.Height + ss.PreferredSize.Height;
            float dpi = 1f;
            try { using (var g = CreateGraphics()) dpi = Math.Max(1f, g.DpiX / 96f); } catch { }
            var wa = Screen.PrimaryScreen.WorkingArea;
            float f0 = Math.Min(dpi, Math.Min((wa.Width - 40) / panel.DesignW, (wa.Height - 80 - chrome) / panel.DesignH));
            ClientSize = new Size((int)(panel.DesignW * f0), (int)(panel.DesignH * f0) + chrome);
            MinimumSize = new Size(480, 300);
            StartPosition = FormStartPosition.CenterScreen;
            if (cfg.WinW > 0 && cfg.WinH > 0 && cfg.WinLayout == cfg.PanPos + 10)
            {
                var r = new Rectangle(cfg.WinX, cfg.WinY, cfg.WinW, cfg.WinH);
                foreach (var scr in Screen.AllScreens)
                    if (scr.WorkingArea.IntersectsWith(r))
                    {
                        StartPosition = FormStartPosition.Manual;
                        Bounds = r;
                        break;
                    }
            }
            TopMost = cfg.TopMost; miTop.Checked = cfg.TopMost;

            ui.Tick += (s, e) => UiTick();
            ui.Start();
            fcMap = cfg.GetFcMap();
            miPan.Checked = cfg.PanShow;
            fx = new FlexEmu(cat);
            gl = new GhostLinkServer(audio);
            web = new WebServer(panel, cat, cfg);
            ptt = new PttControl(cat);
            Shown += (s, e) =>
            {
                if (cfg.AutoConnect) Connect(); StartFc(); StartPan(); StartAg(); StartPg(); StartRelay(); StartFx(); StartAudio(); StartWeb(); UiTick(); panel.Focus();
                if (Program.OpenSetupOnStart) { Program.OpenSetupOnStart = false; BeginInvoke(new Action(OpenSetup)); }
            };
        }

        void SetPanelScale(float f)
        {
            WindowState = FormWindowState.Normal;
            int chrome = ClientSize.Height - panel.Height;
            float dpi = 1f;
            try { using (var g = CreateGraphics()) dpi = Math.Max(1f, g.DpiX / 96f); } catch { }
            ClientSize = new Size((int)(panel.DesignW * f * dpi), (int)(panel.DesignH * f * dpi) + chrome);
        }

        void Connect()
        {
            cat.Ft = cfg.IsFt2000; cat.Ic = cfg.IsIc7300; cat.IcAddr = (byte)cfg.IcAddr; cat.FtMaxW = cfg.MaxPower;
            cat.Start(cfg.Port, cfg.Baud, cfg.PollMs, cfg.RtsDtrOff);
        }

        // ------------------------------------------------------------------ Panadapter
        void ApplyPanSettings()
        {
            pan.Host = cfg.PanHost; pan.Port = cfg.PanPort; pan.SampleRate = cfg.PanRate; pan.Ppm = cfg.PanPpm;
            pan.RtlAgc = cfg.PanRtlAgc; pan.GainTenths = cfg.PanGain; pan.Invert = cfg.PanInvert;
            pan.UpconvHz = cfg.PanUpconv; pan.DirectAuto = cfg.PanDirectAuto;
            pan.AutoStart = cfg.PanAutoStart; pan.ExePath = cfg.PanExe;
        }

        void StartPan()
        {
            // IC-7300: Panadapter aus dem Geräte-Scope; läuft auch für Flex-Clients (Maestro), wenn das Panel ihn nicht zeigt
            pan.ScopeFeed = cfg.IsIc7300; pan.ScopeName = cfg.RadioName;
            if ((cfg.PanShow && !cfg.IsFt2000) || (cfg.IsIc7300 && cfg.FxEnabled)) { ApplyPanSettings(); panel.AutoRefPending = true; pan.Start(); }
            else pan.Stop();
        }

        /// <summary>Fenstergröße anpassen, wenn Bereiche ein-/ausgeblendet oder umgeordnet wurden (Maßstab bleibt).</summary>
        void FitToDesign(SizeF old)
        {
            if (WindowState != FormWindowState.Normal) return;
            if (Math.Abs(old.Height - panel.DesignH) < 0.5f && Math.Abs(old.Width - panel.DesignW) < 0.5f) return;
            float s = panel.Width / old.Width;
            if (panel.Height > 0) s = Math.Min(s, panel.Height / old.Height);
            int chrome = ClientSize.Height - panel.Height;
            int frameW = Width - ClientSize.Width;
            var wa = Screen.FromControl(this).WorkingArea;
            if (panel.DesignH * s + chrome > wa.Height - 40) s = (wa.Height - 40 - chrome) / panel.DesignH;
            if (panel.DesignW * s + frameW > wa.Width - 20) s = (wa.Width - 20 - frameW) / panel.DesignW;
            ClientSize = new Size((int)(panel.DesignW * s), (int)(panel.DesignH * s) + chrome);
            if (Right > wa.Right) Left = Math.Max(wa.Left, wa.Right - Width);
            if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
        }

        SizeF DesignSize() { return new SizeF(panel.DesignW, panel.DesignH); }

        void SetPanPos(int pos)
        {
            var old = DesignSize();
            cfg.PanPos = pos;
            for (int i = 0; i < 4; i++) miPos[i].Checked = i == pos;
            FitToDesign(old);
            panel.Invalidate();
        }

        void TogglePan()
        {
            if (cfg.IsFt2000) return;   // FT-2000: kein SDR angeschlossen
            var old = DesignSize();
            cfg.PanShow = !cfg.PanShow;
            miPan.Checked = cfg.PanShow;
            FitToDesign(old);
            StartPan();
            if (cfg.IsK3 && cfg.PanShow && cfg.PanRxAnt && panel.LinkOk && !cat.State.RxAnt) cat.SetRxAnt(true);
            panel.Invalidate();
        }

        // ------------------------------------------------------------------ Flex-Emulation
        /// <summary>Denkovi-Relaiskarte mit den aktuellen Einstellungen (neu) starten.</summary>
        void StartRelay()
        {
            relay.Stop();
            relay.Enabled = cfg.RlEnabled;
            relay.Ip = cfg.RlIp; relay.Community = cfg.RlCommunity; relay.Oid = cfg.RlOid;
            relay.Map = cfg.RlMapArray; relay.UnassignedOff = cfg.RlUnassignedOff; relay.WatchdogSec = cfg.RlWatchdog;
            relay.Paused = false;
            relayStart = DateTime.Now;
            relay.Start();
            shownRl = null;
        }

        void RelayTick()
        {
            if (cfg.RlEnabled)
            {
                var last = cat.LastRx > relayStart ? cat.LastRx : relayStart;   // vor der ersten Antwort ab Programmstart zählen
                bool alive = cat.Link == LinkState.Connected && !cat.PoweredOff;
                relay.Tick(cat.State.FreqA, cat.State.Tx, alive, (DateTime.Now - last).TotalSeconds);
            }
            if (!relay.Dirty && shownRl != null) return;
            relay.Dirty = false;
            string txt; Color col; string tip;
            int a = relay.Active, r = relay.Requested;
            if (!cfg.RlEnabled) { txt = ""; col = Color.Gray; tip = ""; }
            else if (relay.LastError.Length > 0) { txt = Lng.P("● Relais Fehler", "● Relay error"); col = Color.Firebrick; tip = relay.LastError; }
            else if (a == -1) { txt = Lng.P("● Relais: mehrere an", "● Relay: several on"); col = Color.Firebrick; tip = Lng.P("Mehrere Relais gleichzeitig aktiv", "Several relays active at once"); }
            else
            {
                string rs = r > 0 ? "R" + r : r == 0 ? Lng.P("aus", "off") : "–";
                string bt = relay.BandText.Length > 0 ? " (" + relay.BandText + ")" : "";
                txt = "● " + Lng.P("Relais ", "Relay ") + rs + bt + (relay.PendingTx ? Lng.P(" – wartet auf RX", " – waiting for RX") : "");
                bool ok = r >= 0 && a == r;
                col = relay.PendingTx ? Color.DarkOrange : ok ? Color.ForestGreen : r < 0 ? Color.Gray : Color.DarkOrange;
                tip = cfg.RlIp + " · " + (ok ? Lng.P("bestätigt", "confirmed") : a == -2 ? Lng.P("noch nicht zurückgelesen", "not read back yet") : Lng.P("unbestätigt (Karte meldet ", "unconfirmed (board reports ") + (a == 0 ? Lng.P("alle aus", "all off") : "R" + a) + ")")
                    + (relay.WatchdogOff ? Lng.P(" · Watchdog: keine CAT-Daten → alle aus", " · watchdog: no CAT data → all off") : "");
            }
            string key = txt + "|" + col.ToArgb() + "|" + tip;
            if (key == shownRl) return;
            shownRl = key;
            lRl.Visible = cfg.RlEnabled;
            lRl.Text = txt; lRl.ForeColor = col; lRl.ToolTipText = tip;
        }

        void StartFx()
        {
            fx.Stop();
            if (cfg.FxEnabled)
            {
                fx.Nickname = cfg.FxName; cfg.FxSerial = FlexEmu.FixSerial(cfg.FxSerial, cfg.FxModel); fx.Serial = cfg.FxSerial; fx.Model = cfg.FxModel; fx.Version = cfg.FxVersion;
                fx.Callsign = cfg.FxCall; fx.BindIp = cfg.FxIp;
                fx.Pan = pan; fx.Hub = audio; fx.Cfg = cfg; fx.Wk = wk; fx.Ptt = ptt;
                fx.Start();
            }
            shownFx = null;
        }

        string FxKey()
        {
            return cfg.FxCwPort + "|" + cfg.FxCwLine + "|" + cfg.FxEnabled + "|" + cfg.FxName + "|" + cfg.FxSerial + "|" + cfg.FxModel + "|" + cfg.FxVersion + "|" + cfg.FxCall + "|" + cfg.FxIp;
        }

        void OpenFxLogFolder()
        {
            string dir = Settings.Dir;
            try { System.IO.Directory.CreateDirectory(dir); System.Diagnostics.Process.Start(dir); } catch { }
        }

        void UpdateFxStatus()
        {
            string key = !cfg.FxEnabled ? "" : fx.Link == LinkState.Error ? "E" : "C" + fx.ClientCount;
            if (key == shownFx) return;
            shownFx = key;
            lFx.Visible = cfg.FxEnabled;
            int n = fx.ClientCount;
            lFx.Text = "● Flex-Emu (" + n + ")";
            lFx.ForeColor = fx.Link == LinkState.Error ? Color.Firebrick : n > 0 ? Color.ForestGreen : Color.DarkOrange;
            lFx.ToolTipText = fx.Link == LinkState.Error ? fx.LastError : (n > 0 ? fx.ClientSummary : Lng.T("keine Clients")) + Lng.T(" – Log: ") + fx.LogPath;
        }

        // ------------------------------------------------------------------ Audio / GhostLink
        string AudioKey()
        {
            return cfg.GlEnabled + "|" + cfg.GlInstance + "|" + cfg.GlTxPort + "|" + cfg.GlRxPort + "|" + cfg.GlBitrate + "|" + cfg.AuIn + "|" + cfg.AuOut + "|" + NeedWebAudio + "|" + cfg.FxEnabled;
        }

        bool NeedWebAudio { get { return cfg.WebEnabled && cfg.WebAudio; } }

        void StartAudio()
        {
            gl.Stop();
            audio.Stop();
            audio.RxGainDb = cfg.AuRxGain; audio.TxGainDb = cfg.AuTxGain;
            if (cfg.GlEnabled || NeedWebAudio || cfg.FxEnabled) audio.Start(cfg.AuIn, cfg.AuOut);
            if (cfg.GlEnabled)
            {
                gl.Instance = cfg.GlInstance;
                gl.TxPort = cfg.GlTxPort > 0 ? cfg.GlTxPort : GhostLinkServer.DefaultTxPort(cfg.GlInstance);
                gl.RxPort = cfg.GlRxPort > 0 ? cfg.GlRxPort : GhostLinkServer.DefaultRxPort(cfg.GlInstance);
                gl.Bitrate = cfg.GlBitrate;
                gl.Start();
            }
            shownGl = null;
        }

        void UpdateGlStatus()
        {
            string key = !cfg.GlEnabled ? "" : gl.Link + "|" + gl.TxClient + "|" + gl.RxClient + "|" + audio.LastError;
            if (key == shownGl) return;
            shownGl = key;
            lGl.Visible = cfg.GlEnabled;
            lGl.Text = "● GhostLink";
            bool err = gl.Link == LinkState.Error || audio.LastError.Length > 0;
            lGl.ForeColor = err ? Color.Firebrick : gl.Link == LinkState.Connected ? Color.ForestGreen : Color.DarkOrange;
            string who = gl.TxClient.Length > 0 ? gl.TxClient : gl.RxClient;
            lGl.ToolTipText = (gl.Link == LinkState.Error ? gl.LastError : who.Length > 0 ? "Client " + who : Lng.T("wartet auf Client")) +
                Lng.T(" – Instanz ") + cfg.GlInstance + ", Ports " + gl.TxPort + "/" + gl.RxPort + (audio.LastError.Length > 0 ? " – " + audio.LastError : "");
        }

        // ------------------------------------------------------------------ Webserver
        string WebKey()
        {
            return cfg.WebEnabled + "|" + cfg.WebPort + "|" + cfg.WebAllow + "|" + cfg.WebAudio + "|" + cfg.WebAudioKbps + "|" + cfg.PttMode + "|" + cfg.PttPort +
                   "|" + cfg.PttMaxSec + "|" + cfg.WkPort + "|" + cfg.WkWpm + "|" + string.Join("\u0001", cfg.WkMacros);
        }

        void StartWeb()
        {
            web.Stop();
            web.Port = cfg.WebPort; web.Allow = cfg.WebAllow; web.Fps = cfg.WebFps; web.JpegQuality = cfg.WebQuality;
            web.Hub = audio; web.AudioEnabled = cfg.WebAudio; web.AudioKbps = cfg.WebAudioKbps;
            ptt.PttMode = (PttControl.Mode)cfg.PttMode; ptt.Port = cfg.PttPort; ptt.MaxSeconds = cfg.PttMaxSec;
            web.Ptt = ptt;
            wk.Close(); wk.Port = cfg.WkPort; wk.Wpm = cfg.WkWpm;
            web.Wk = wk;
            web.Macros = (string[])cfg.WkMacros.Clone();
            if (cfg.WebEnabled) web.Start();
            shownWeb = null;
        }

        void UpdateWebStatus()
        {
            int n = web.SessionCount;
            string key = !cfg.WebEnabled ? "" : web.Link + "|" + n;
            if (key == shownWeb) return;
            shownWeb = key;
            lWeb.Visible = cfg.WebEnabled;
            lWeb.Text = "● Web (" + n + ")";
            lWeb.ForeColor = web.Link == LinkState.Error ? Color.Firebrick : n > 0 ? Color.ForestGreen : Color.DarkOrange;
            lWeb.ToolTipText = web.Link == LinkState.Error ? web.LastError : "Port " + cfg.WebPort + " – " + web.Summary;
        }

        // ------------------------------------------------------------------ Power Genius XL
        void StartPg()
        {
            if (cfg.PgEnabled && !string.IsNullOrEmpty(cfg.PgHost)) pg.Start(cfg.PgHost, cfg.PgPort, cfg.PgAuth);
            else pg.Stop();
            shownPg = (LinkState)(-1);
            panel.Invalidate();
        }

        /// <summary>OPERATE ⇄ STANDBY (Knopf in der Leiste oder Strg+O). Während des Sendens nicht.</summary>
        void TogglePgOperate()
        {
            if (!cfg.PgEnabled || pg.Link != LinkState.Connected) return;
            string st = pg.State;
            if (st.StartsWith("TRANSMIT") || st == "POWERUP" || st.Length == 0) return;
            pg.SetOperate(st == "STANDBY");
            panel.Invalidate();
        }

        // ------------------------------------------------------------------ Antenna Genius
        void StartAg()
        {
            agLastBand = -1;
            if (cfg.AgEnabled && !string.IsNullOrEmpty(cfg.AgHost)) ag.Start(cfg.AgHost, cfg.AgTcpPort);
            else ag.Stop();
            panel.Invalidate();
        }

        int AgBand()
        {
            var ps = ag.GetPort(cfg.AgRadioPort);
            if (cfg.AgSetBand || ps.Band <= 0) return cat.State.FreqA > 0 ? ag.BandFor(cat.State.FreqA) : 0;
            return ps.Band; // Band kommt per BCD/Auto direkt am AG an
        }

        /// <summary>Benutzer hat in der Antennenleiste gewählt (rx/tx, -1 = unverändert).</summary>
        void AgSelect(int rx, int tx)
        {
            int port = cfg.AgRadioPort;
            var ps = ag.GetPort(port);
            if (ps.Tx || cat.State.Tx) return; // nicht während des Sendens umschalten
            int band = AgBand();
            ag.SetPort(port, band, rx, tx, false);
            if (band > 0)
            {
                int r = rx >= 0 ? rx : ps.RxAnt, t = tx >= 0 ? tx : ps.TxAnt;
                cfg.SetAgMem(port, band, r, t);
            }
        }

        /// <summary>Bandwechsel wie bei einem FlexRadio: Band an den AG melden und gemerkte Antennen wählen.</summary>
        void AgTick()
        {
            if (ag.Link != agLastLink) { agLastLink = ag.Link; agLastBand = -1; }
            if (!cfg.AgEnabled || ag.Link != LinkState.Connected || !ag.BandsKnown || !panel.LinkOk) return;
            if (cat.State.FreqA <= 0) return;
            int port = cfg.AgRadioPort;
            var ps = ag.GetPort(port);
            if (!ps.Known) return;
            int band = AgBand();
            if (band == agLastBand) return;
            if (cat.State.Tx || ps.Tx) return; // Bandwechsel erst nach dem Senden

            // bisherige Antennen als Vorgabe für das alte Band merken, falls dort noch nichts gespeichert ist
            int r0, t0;
            if (agLastBand > 0 && !cfg.GetAgMem(port, agLastBand, out r0, out t0) && (ps.RxAnt > 0 || ps.TxAnt > 0))
                cfg.SetAgMem(port, agLastBand, ps.RxAnt, ps.TxAnt);

            int rx = -1, tx = -1, mr, mt;
            if (band > 0 && cfg.GetAgMem(port, band, out mr, out mt))
            {
                var other = ag.GetPort(port == 1 ? 2 : 1);
                Func<int, bool> free = id => !other.Known || (other.RxAnt != id && other.TxAnt != id);
                if (mr > 0 && ag.CanRx(mr, band) && free(mr)) rx = mr;
                if (mt > 0 && ag.CanTx(mt, band) && free(mt)) tx = mt;
            }
            if (cfg.AgSetBand || rx >= 0 || tx >= 0) ag.SetPort(port, band, rx, tx, cfg.AgSetBand);
            agLastBand = band;
            panel.Invalidate();
        }

        void StartFc()
        {
            fcMap = cfg.GetFcMap();
            if (cfg.FcEnabled && !string.IsNullOrEmpty(cfg.FcPort)) fc.Start(cfg.FcPort); else fc.Stop();
            panel.FcActive = cfg.FcEnabled;
            panel.Invalidate();
        }

        // ------------------------------------------------------------------ FlexControl auswerten (UI-Thread)
        void ProcessFc()
        {
            string t;
            int steps = 0;
            int guard = 0;
            while (guard++ < 500 && fc.TryDequeue(out t))
            {
                int st = FlexControlInput.TurnSteps(t, cfg.FcAccel);
                if (st != 0) { steps += cfg.FcReverse ? -st : st; continue; }
                if (FlexControlInput.IsButton(t))
                {
                    string act;
                    if (fcMap.TryGetValue(t, out act)) DoAction(act);
                }
            }
            if (steps != 0 && panel.LinkOk)
            {
                switch (panel.KnobTarget)
                {
                    case 1: cat.TuneB(steps, cfg.Step); break;
                    case 2: cat.TuneRit(steps, Math.Min(cfg.Step, 100)); break;
                    default: cat.TuneA(steps, cfg.Step); break;
                }
            }
        }

        static readonly int[] ModeCycle = { 1, 2, 3, 6, 5, 4 };
        static readonly int[] FilterCycle = { 250, 400, 2400 };

        void DoAction(string act)
        {
            var s = cat.State;
            switch (act)
            {
                case "step": cfg.Step = cfg.Step == 10 ? 100 : cfg.Step == 100 ? 1000 : 10; panel.Invalidate(); return;
                case "target": panel.KnobTarget = (panel.KnobTarget + 1) % 3; panel.Invalidate(); return;
                case "targetA": panel.KnobTarget = 0; panel.Invalidate(); return;
                case "targetB": panel.KnobTarget = 1; panel.Invalidate(); return;
                case "targetRit": panel.KnobTarget = 2; panel.Invalidate(); return;
            }
            if (!panel.LinkOk) return;
            switch (act)
            {
                case "ab": cat.SwapAB(); break;
                case "atob": cat.CopyAtoB(); break;
                case "split": cat.SetSplit(!s.Split); break;
                case "rit": cat.SetRit(!s.Rit); break;
                case "ritclr": cat.ClearRit(); break;
                case "bandup": cat.SetBand(s.Band >= 0 && s.Band < 10 ? s.Band + 1 : 0); break;
                case "banddn": cat.SetBand(s.Band > 0 && s.Band <= 10 ? s.Band - 1 : 10); break;
                case "mode":
                    {
                        int md = s.Mode == 7 ? 3 : s.Mode == 9 ? 6 : s.Mode;
                        int i = Array.IndexOf(ModeCycle, md);
                        cat.SetMode(ModeCycle[(i + 1) % ModeCycle.Length]);
                        break;
                    }
                case "filter":
                    {
                        int cur = s.Bw * 10, next = FilterCycle[0];
                        for (int i = 0; i < FilterCycle.Length; i++)
                            if (Math.Abs(cur - FilterCycle[i]) <= 10) { next = FilterCycle[(i + 1) % FilterCycle.Length]; break; }
                        cat.SetBandwidth(next);
                        break;
                    }
                case "pre": cat.SetPre(!s.Pre); break;
                case "nb": cat.SetNb(!s.Nb); break;
                case "nr": cat.ToggleNr(); break;
                case "rxant": cat.SetRxAnt(!s.RxAnt); break;
            }
            panel.Invalidate();
        }

        readonly MenuStrip ms = new MenuStrip();

        void BuildMenu()
        {
            ms.Items.Clear();
            var mDatei = new ToolStripMenuItem(Lng.T("&Datei"));
            miConnect = new ToolStripMenuItem(Lng.T("&Verbinden"), null, (s, e) => ToggleConnect()) { ShortcutKeys = Keys.F5 };
            mDatei.DropDownItems.Add(miConnect);
            mDatei.DropDownItems.Add(new ToolStripMenuItem("PGXL &OPERATE/STANDBY", null, (s, e) => TogglePgOperate()) { ShortcutKeys = Keys.Control | Keys.O });
            mDatei.DropDownItems.Add(new ToolStripMenuItem(Lng.T("Flex-Emulation: &Log-Ordner öffnen"), null, (s, e) => OpenFxLogFolder()));
            if (cfg.HasPower)
                mDatei.DropDownItems.Add(new ToolStripMenuItem(Lng.P("Funkgerät &ein/aus", "Radio &power on/off"), null, (s, e) => TogglePower(true)) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.P });
            mDatei.DropDownItems.Add(new ToolStripSeparator());
            mDatei.DropDownItems.Add(new ToolStripMenuItem(Lng.P("&Instanzen verwalten …", "Manage &instances …"), null, (s, e) => { using (var f = new InstanceForm(cfg, OpenSetup)) f.ShowDialog(this); }));
            mDatei.DropDownItems.Add(new ToolStripSeparator());
            mDatei.DropDownItems.Add(new ToolStripMenuItem(Lng.T("&Beenden"), null, (s, e) => Close()) { ShortcutKeys = Keys.Alt | Keys.F4 });
            var mSetup = new ToolStripMenuItem("&Setup");
            mSetup.DropDownItems.Add(new ToolStripMenuItem(Lng.T("&Schnittstelle …"), null, (s, e) => OpenSetup()) { ShortcutKeys = Keys.Control | Keys.S });
            var mView = new ToolStripMenuItem(Lng.T("&Ansicht"));
            miTop = new ToolStripMenuItem(Lng.T("&Immer im Vordergrund"), null, (s, e) => { cfg.TopMost = !cfg.TopMost; TopMost = cfg.TopMost; miTop.Checked = cfg.TopMost; });
            mView.DropDownItems.Add(miTop);
            miPan = new ToolStripMenuItem("&Panadapter", null, (s, e) => TogglePan()) { ShortcutKeys = Keys.Control | Keys.P, Enabled = !cfg.IsFt2000, Checked = cfg.PanShow };
            mView.DropDownItems.Add(miPan);
            var mPos = new ToolStripMenuItem(Lng.T("Panadapter-P&osition"));
            string[] posNames = { Lng.T("&Rechts"), Lng.T("&Links"), Lng.T("&Oben"), Lng.T("&Unten") };
            for (int i = 0; i < 4; i++)
            {
                int pos = i;
                miPos[i] = new ToolStripMenuItem(posNames[i], null, (s, e) => SetPanPos(pos)) { Checked = cfg.PanPos == i };
                mPos.DropDownItems.Add(miPos[i]);
            }
            mPos.DropDownItems.Add(new ToolStripSeparator());
            mPos.DropDownItems.Add(new ToolStripMenuItem(Lng.T("&Nächste Position"), null, (s, e) => SetPanPos((cfg.PanPos + 1) % 4)) { ShortcutKeys = Keys.Control | Keys.L });
            mView.DropDownItems.Add(mPos);
            mView.DropDownItems.Add(new ToolStripMenuItem(Lng.T("&Originalgröße (100 %)"), null, (s, e) => SetPanelScale(1.0f)) { ShortcutKeys = Keys.Control | Keys.D0 });
            mView.DropDownItems.Add(new ToolStripMenuItem(Lng.T("&Kompakt (60 %)"), null, (s, e) => SetPanelScale(0.6f)));
            var mHelp = new ToolStripMenuItem(Lng.T("&Hilfe"));
            mHelp.DropDownItems.Add(new ToolStripMenuItem("&Info …", null, (s, e) => ShowInfo()));
            // Sprache – immer in der jeweiligen Sprache selbst beschriftet
            var mLang = new ToolStripMenuItem(Lng.En ? "&Language" : "&Sprache");
            mLang.DropDownItems.Add(new ToolStripMenuItem("English", null, (s, e) => SetLanguage("en")) { Checked = Lng.En });
            mLang.DropDownItems.Add(new ToolStripMenuItem("Deutsch", null, (s, e) => SetLanguage("de")) { Checked = !Lng.En });
            mView.DropDownItems.Add(new ToolStripSeparator());
            mView.DropDownItems.Add(mLang);
            ms.Items.AddRange(new ToolStripItem[] { mDatei, mSetup, mView, mHelp });
        }

        /// <summary>FT-2000/IC-7300 ein-/ausschalten. Ausschalten am PC mit Rückfrage, aus dem Browser ohne.</summary>
        void TogglePower(bool ask)
        {
            if (!cfg.HasPower || !cat.Running) return;
            bool isOn = cat.Link == LinkState.Connected && !cat.PoweredOff;
            if (!isOn) { cat.PowerOn(); return; }
            if (ask && MessageBox.Show(this, Lng.P(cfg.RadioName + " ausschalten?", "Switch the " + cfg.RadioName + " off?"), "ML-Control",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            cat.PowerOff();
        }

        void SetLanguage(string code)
        {
            cfg.Language = code;
            Lng.Set(code);
            try { cfg.Save(); } catch { }
        }

        void OnLanguageChanged()
        {
            if (InvokeRequired) { BeginInvoke((Action)OnLanguageChanged); return; }
            BuildMenu();
            shownLink = (LinkState)(-1); shownFc = (LinkState)(-1);   // Statusleiste neu beschriften
            UiTick();
            panel.Invalidate();
        }

        void ToggleConnect()
        {
            if (cat.Running) cat.Stop(); else Connect();
            UiTick();
        }

        void OpenSetup()
        {
            bool was = cat.Running;
            cat.Stop();   // Ports freigeben (auch für Test/Monitor im Setup)
            fc.Stop();
            pan.Stop();   // rtl_tcp freigeben
            ag.Stop();
            pg.Stop();
            relay.Paused = true;   // Testknöpfe im Setup schalten selbst
            string fxKey = FxKey();   // Emulation läuft weiter, der PGXL bleibt verbunden
            string auKey = AudioKey(), webKey = WebKey();   // Audio und Webserver laufen weiter, wenn unverändert
            var oldH = DesignSize();
            using (var f = new SetupForm(cfg) { CatSource = cat, FxLive = fx, AudioLive = audio, GlLive = gl })
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    cfg.Save();
                    Lng.Set(cfg.Language);
                    BuildMenu();
                    Connect();
                }
                else if (was) Connect();
            }
            FitToDesign(oldH);
            StartFc();
            StartPan();
            StartAg();
            StartPg();
            StartRelay();
            if (FxKey() != fxKey || (cfg.FxEnabled && fx.Link != LinkState.Connected)) StartFx();
            audio.RxGainDb = cfg.AuRxGain; audio.TxGainDb = cfg.AuTxGain;
            if (AudioKey() != auKey || (cfg.GlEnabled && gl.Link == LinkState.Error)) StartAudio();
            web.Fps = cfg.WebFps; web.JpegQuality = cfg.WebQuality;
            if (WebKey() != webKey || (cfg.WebEnabled && web.Link == LinkState.Error)) StartWeb();
            UiTick();
        }

        void ShowInfo()
        {
            MessageBox.Show(this,
                "ML-Control " + Version + "\r\n" +
                Lng.T("Status- und Bedienfenster für Elecraft K3/K3S, Yaesu FT-2000 und Icom IC-7300 per CAT/CI-V (RS-232/USB).\r\n\r\n") +
                Lng.T("Bedienung:\r\n") +
                Lng.T("  • Mausrad über der Anzeige/dem Knopf: VFO A abstimmen\r\n") +
                Lng.T("  • Mausrad über VFO B: VFO B abstimmen\r\n") +
                Lng.T("  • Knopf mit der Maus drehen: abstimmen\r\n") +
                Lng.T("  • Pfeiltasten / Bild↑↓: abstimmen (1 bzw. 10 Schritte)\r\n") +
                Lng.T("  • Doppelklick auf eine Frequenz: direkt eingeben\r\n") +
                Lng.T("  • PWR-Regler: ziehen oder Mausrad, gesendet wird beim Loslassen\r\n") +
                Lng.T("  • FlexControl: Knopf stimmt das Ziel ab (VFO A, VFO B oder RIT),\r\n") +
                Lng.T("    AUX-Tasten nach Belegung im Setup\r\n") +
                Lng.T("  • Panadapter (Strg+P): Klick ins Spektrum/den Wasserfall stimmt VFO A ab,\r\n") +
                Lng.T("    Mausrad stimmt ab bzw. ändert SPAN/REF/RANGE/AVG über den Wertefeldern\r\n") +
                Lng.T("  • Antenna Genius: Linksklick = RX+TX-Antenne, Rechtsklick = nur RX;\r\n") +
                Lng.T("    die Wahl wird pro Band gemerkt und beim Bandwechsel wieder eingestellt\r\n") +
                Lng.T("  • Power Genius XL: OPERATE/STANDBY per Knopf oder Strg+O, FAN und MEffA umschaltbar\r\n") +
                Lng.T("  • Flex-Emulation (Beta): K3 erscheint im LAN als FlexRadio, z. B. für den PGXL\r\n") +
                Lng.T("  • GhostLink-Server: RX-/TX-Audio für GhostBox und GhostLink-Clients\r\n") +
                Lng.T("  • Webserver: Fernbedienung im Browser mit Audio, PTT und CW (HTTPS/Passwort über Caddy)\r\n\r\n") +
                Lng.T("Befehle nach K3S/K3/KX3/KX2 Programmer's Reference.\r\n") +
                Lng.T("Schrift DSEG © keshikan, SIL Open Font License 1.1.\r\n") +
                Lng.T("Opus-Codec: Concentus (libopus-Portierung), BSD-Lizenz.\r\n") +
                Lng.T("Browser-Decoder: opus-decoder (wasm-audio-decoders) © Ethan Halsall, MIT-Lizenz."),
                "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void UiTick()
        {
            panel.LinkOk = cat.Link == LinkState.Connected;
            if (cat.Link != lastK3Link)
            {
                // RX ANT einschalten, damit der Panadapter (an RX ANT OUT) Signal bekommt
                if (cat.Link == LinkState.Connected && cfg.IsK3 && cfg.PanShow && cfg.PanRxAnt) needRxAnt = DateTime.Now.AddMilliseconds(1500);
                lastK3Link = cat.Link;
            }
            if (needRxAnt.HasValue && DateTime.Now >= needRxAnt.Value)
            {
                needRxAnt = null;
                if (panel.LinkOk && !cat.State.RxAnt) cat.SetRxAnt(true);
            }
            ProcessFc();
            panel.PanTick();
            AgTick();
            RelayTick();
            UpdateFxStatus();
            UpdateGlStatus();
            UpdateWebStatus();
            if (ag.Dirty) { ag.Dirty = false; panel.Invalidate(); }
            if (pg.Dirty) { pg.Dirty = false; panel.Invalidate(); }
            var pl = cfg.PgEnabled ? pg.Link : LinkState.Stopped;
            if (pl != shownPg)
            {
                shownPg = pl;
                lPg.Visible = cfg.PgEnabled;
                lPg.Text = "● PGXL";
                lPg.ForeColor = pl == LinkState.Connected ? Color.ForestGreen : pl == LinkState.Error ? Color.Firebrick : Color.DarkOrange;
                lPg.ToolTipText = pl == LinkState.Error ? pg.LastError : cfg.PgHost;
            }
            var al = cfg.AgEnabled ? ag.Link : LinkState.Stopped;
            if (al != shownAg)
            {
                shownAg = al;
                lAg.Visible = cfg.AgEnabled;
                lAg.Text = "● Antenna Genius";
                lAg.ForeColor = al == LinkState.Connected ? Color.ForestGreen : al == LinkState.Error ? Color.Firebrick : Color.DarkOrange;
                lAg.ToolTipText = al == LinkState.Error ? ag.LastError : cfg.AgHost;
            }
            var fl = cfg.FcEnabled ? fc.Link : LinkState.Stopped;
            if (fl != shownFc)
            {
                shownFc = fl;
                lFc.Visible = cfg.FcEnabled;
                lFc.Text = "● FlexControl";
                lFc.ForeColor = fl == LinkState.Connected ? Color.ForestGreen : fl == LinkState.Error ? Color.Firebrick : Color.DarkOrange;
                lFc.ToolTipText = fl == LinkState.Error ? fc.LastError : cfg.FcPort;
            }
            if (cat.Dirty) { cat.Dirty = false; panel.Invalidate(); }

            var link = cat.Link;
            if (link != shownLink || cat.PoweredOff != shownOff)
            {
                shownLink = link; shownOff = cat.PoweredOff;
                switch (link)
                {
                    case LinkState.Connected: lLink.Text = Lng.T("● Verbunden"); lLink.ForeColor = Color.ForestGreen; break;
                    case LinkState.Connecting: lLink.Text = Lng.T("● Verbinde …"); lLink.ForeColor = Color.DarkOrange; break;
                    case LinkState.NoResponse:
                        if (cat.PoweredOff) { lLink.Text = Lng.P("● Funkgerät aus", "● Radio off"); lLink.ForeColor = Color.Gray; }
                        else { lLink.Text = Lng.T("● Keine Antwort"); lLink.ForeColor = Color.DarkOrange; }
                        break;
                    case LinkState.Error: lLink.Text = Lng.T("● Fehler"); lLink.ForeColor = Color.Firebrick; break;
                    default: lLink.Text = Lng.T("● Getrennt"); lLink.ForeColor = Color.Gray; break;
                }
                miConnect.Text = cat.Running ? Lng.T("&Trennen") : Lng.T("&Verbinden");
                panel.Invalidate();
            }
            string port = cfg.Port + " · " + cfg.Baud + " Bd · 8N1 · Poll " + cfg.PollMs + " ms";
            if (port != shownPort) { shownPort = port; lPort.Text = port; }
            string fw = cat.State.FwMcu.Length > 0 ? (!cfg.IsK3 ? cat.State.FwMcu : "K3 FW MCU " + cat.State.FwMcu) : "";
            string title = "ML-Control – " + cfg.RadioName + (Settings.Profile.Length > 0 ? "  [" + Settings.Profile + "]" : "");
            if (Text != title) Text = title;
            if (fw != shownFw) { shownFw = fw; lFw.Text = fw; }
            string msg = link == LinkState.Connected || cat.PoweredOff ? "" : cat.LastError ?? "";
            if (msg.Length == 0 && cfg.FcEnabled && fc.Link == LinkState.Error) msg = "FlexControl: " + fc.LastError;
            if (msg != shownMsg) { shownMsg = msg; lMsg.Text = msg; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            ui.Stop();
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            cfg.WinX = b.X; cfg.WinY = b.Y; cfg.WinW = b.Width; cfg.WinH = b.Height; cfg.WinLayout = cfg.PanPos + 10;
            cfg.Save();
            fc.Stop();
            pan.Stop();
            ag.Stop();
            pg.Stop();
            if (cfg.RlEnabled && cfg.RlOffOnExit) relay.AllOffNow(); else relay.Stop();   // beim Beenden alle Relais aus
            if (fx != null) fx.Stop();
            if (web != null) web.Stop();
            if (ptt != null) ptt.Dispose();
            wk.Close();
            if (gl != null) gl.Stop();
            audio.Stop();
            cat.Stop();
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        /// <summary>Profilname auf Datei-taugliche Zeichen beschränken.</summary>
        public static string SafeProfile(string p)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in (p ?? "").Trim()) if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') sb.Append(ch);
            return sb.Length > 24 ? sb.ToString(0, 24) : sb.ToString();
        }

        /// <summary>/setup: nach dem Start gleich das Setup öffnen (neues Profil).</summary>
        public static bool OpenSetupOnStart;
        static System.Threading.Mutex profileMutex;

        static string MutexName(string profile) { return "Local\\MLControl_" + (profile.Length == 0 ? "_default" : profile.ToLowerInvariant()); }

        /// <summary>Läuft dieses Profil schon in einem anderen Fenster?</summary>
        public static bool IsProfileRunning(string profile)
        {
            if (profile == Settings.Profile) return true;
            try { using (System.Threading.Mutex.OpenExisting(MutexName(profile))) return true; }
            catch { return false; }
        }

        /// <summary>Profil in einem neuen Fenster starten.</summary>
        public static void StartProfile(string profile, bool openSetup)
        {
            string exe = Application.ExecutablePath;
            string args = (profile.Length > 0 ? "/profile:" + profile : "") + (openSetup ? " /setup" : "");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args.Trim()) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) });
        }

        [STAThread]
        static void Main(string[] args)
        {
            // /profile:NAME → eigene Einstellungsdatei (zweite Instanz, z. B. für ein weiteres Funkgerät)
            foreach (var a in args)
            {
                if (a.StartsWith("/profile:", StringComparison.OrdinalIgnoreCase) || a.StartsWith("-profile:", StringComparison.OrdinalIgnoreCase))
                    Settings.Profile = SafeProfile(a.Substring(9));
                if (a.Equals("/setup", StringComparison.OrdinalIgnoreCase) || a.Equals("-setup", StringComparison.OrdinalIgnoreCase))
                    OpenSetupOnStart = true;
            }
            // Ein Profil nur einmal öffnen (sonst kollidieren COM-Port, Flex-IP und Webport)
            bool created;
            profileMutex = new System.Threading.Mutex(true, MutexName(Settings.Profile), out created);
            if (!created)
            {
                MessageBox.Show(Lng.P("Dieses Profil ist bereits in einem anderen Fenster geöffnet.", "This profile is already open in another window.") +
                    (Settings.Profile.Length > 0 ? "\r\n(" + Settings.Profile + ")" : ""), "ML-Control", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            GC.KeepAlive(profileMutex);
            try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
