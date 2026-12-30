using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// 4O3A Power Genius XL über TCP-Port 9008 (Format wie im Node-RED-Flow):
    ///   Befehl "C&lt;n&gt;|status\n" → "R&lt;n&gt;|0|state=IDLE bandA=40 … fwd=… swr=… temp=…"
    ///   "operate=1" / "operate=0", "setup read", "setup nickname=… meffa=… ledintens=… fanmode=…".
    /// Optional: Autorisierung ("V… AUTH" → "C1|auth code=…" → "R1|0|Authorized").
    /// </summary>
    public class PowerGenius
    {
        public LinkState Link { get; private set; }
        public string LastError { get; private set; }
        public string Version { get; private set; }
        public bool Running { get { return thread != null; } }
        public volatile bool Dirty = true;

        readonly object sync = new object();
        Dictionary<string, string> status = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> setup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool haveSetup;
        public DateTime LastStatus { get; private set; }

        Thread thread;
        volatile bool running;
        TcpClient client;
        NetworkStream stream;
        string host; int port; string authCode;
        int seq;
        int statusSeq = -1, setupSeq = -1;
        DateTime statusSent;
        readonly Queue<string> outQ = new Queue<string>();

        public PowerGenius() { Link = LinkState.Stopped; LastError = ""; Version = ""; }

        // ------------------------------------------------------------------ Werte
        public string Get(string key)
        {
            lock (sync) { string v; return status.TryGetValue(key, out v) ? v : ""; }
        }

        public double Num(string key)
        {
            double d;
            return double.TryParse(Get(key), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : double.NaN;
        }

        public string State { get { return Get("state").ToUpperInvariant(); } }
        public bool Operate { get { var s = State; return s.Length > 0 && s != "STANDBY" && s != "POWERUP"; } }
        public bool Transmitting { get { return State.StartsWith("TRANSMIT"); } }

        /// <summary>Vorwärtsleistung in Watt (fwd ist in dBm, wie im Flow umgerechnet).</summary>
        public double FwdWatt
        {
            get
            {
                double dbm = Num("fwd");
                if (double.IsNaN(dbm) || dbm <= 0) return 0;
                return Math.Pow(10, dbm / 10.0) / 1000.0;
            }
        }

        /// <summary>SWR aus der Rückflussdämpfung (swr in dB, wie im Flow umgerechnet), NaN = kein Wert.</summary>
        public double Swr
        {
            get
            {
                double rl = Num("swr");
                if (double.IsNaN(rl) || rl <= 0.05) return double.NaN;
                double k = Math.Pow(10, rl / 20.0);
                return (k + 1) / (k - 1);
            }
        }

        public bool SetupKnown { get { lock (sync) return haveSetup; } }
        public string SetupValue(string key) { lock (sync) { string v; return setup.TryGetValue(key, out v) ? v : ""; } }

        // ------------------------------------------------------------------ Befehle
        void Send(string cmd) { lock (outQ) outQ.Enqueue(cmd); }

        public void SetOperate(bool on)
        {
            Send(on ? "operate=1" : "operate=0");
            lock (sync) status["state"] = on ? "IDLE" : "STANDBY";
            Dirty = true;
        }

        public void SetFanMode(string mode) { WriteSetup(null, mode); }
        public void SetMeffa(bool auto) { WriteSetup(auto ? "AUTO" : "OFF", null); }

        /// <summary>
        /// Schreibt die ganze setup-Gruppe (wie das PGXL Utility), damit nur der geänderte Wert wechselt.
        /// MEffA wird als AUTO/OFF geschrieben (gemeldet wird OFF/STANDBY/ACTIVE).
        /// </summary>
        void WriteSetup(string meffa, string fan)
        {
            string nick, led, curMeffa, curFan; bool hasAuth; string auth;
            lock (sync)
            {
                if (!haveSetup) return;
                setup.TryGetValue("nickname", out nick);
                setup.TryGetValue("ledintens", out led);
                string m; status.TryGetValue("meffa", out m);
                curMeffa = (m ?? "").ToUpperInvariant() == "OFF" ? "OFF" : "AUTO";
                status.TryGetValue("fanmode", out curFan);
                hasAuth = setup.TryGetValue("authcode", out auth);
            }
            var sb = new StringBuilder("setup nickname=" + (nick ?? "PowerGeniusXL"));
            sb.Append(" meffa=" + (meffa ?? curMeffa));
            sb.Append(" ledintens=" + (led ?? "141"));
            sb.Append(" fanmode=" + (fan ?? (string.IsNullOrEmpty(curFan) ? "STANDARD" : curFan.ToUpperInvariant())));
            if (hasAuth && string.IsNullOrEmpty(auth)) sb.Append(" authcode=");
            Send(sb.ToString());
            Send("setup read");
            lock (sync)
            {
                if (fan != null) status["fanmode"] = fan;
                if (meffa != null) status["meffa"] = meffa == "OFF" ? "OFF" : "ACTIVE";
            }
            Dirty = true;
        }

        // ------------------------------------------------------------------ Start/Stop
        public void Start(string host, int port, string authCode)
        {
            Stop();
            this.host = host; this.port = port; this.authCode = authCode ?? "";
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "PowerGenius" };
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            Close();
            if (thread != null) { thread.Join(1500); thread = null; }
            Link = LinkState.Stopped;
            Dirty = true;
        }

        void Close()
        {
            try { if (stream != null) stream.Close(); } catch { }
            try { if (client != null) client.Close(); } catch { }
            stream = null; client = null;
        }

        int Write(string cmd)
        {
            seq++; if (seq > 9999) seq = 2;
            var b = Encoding.ASCII.GetBytes("C" + seq + "|" + cmd + "\n");
            stream.Write(b, 0, b.Length);
            return seq;
        }

        void Run()
        {
            var buf = new byte[4096];
            var line = new StringBuilder();
            while (running)
            {
                try
                {
                    Link = LinkState.Connecting; Dirty = true;
                    client = new TcpClient();
                    var ar = client.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(3000)) throw new TimeoutException(Lng.T("PGXL unter ") + host + ":" + port + Lng.T(" nicht erreichbar"));
                    client.EndConnect(ar);
                    client.NoDelay = true;
                    stream = client.GetStream();
                    lock (outQ) outQ.Clear();
                    lock (sync) { status.Clear(); setup.Clear(); haveSetup = false; }
                    seq = 1; statusSeq = setupSeq = -1;
                    line.Clear();
                    int phase = 0; // 0 = warte auf Kennung, 1 = Autorisierung läuft, 2 = bereit
                    var greetBy = DateTime.Now.AddSeconds(2);
                    DateTime nextPoll = DateTime.Now;
                    while (running)
                    {
                        if (phase == 0 && DateTime.Now > greetBy) { phase = 2; Ready(); }
                        if (phase == 2)
                        {
                            string[] cmds = null;
                            lock (outQ) { if (outQ.Count > 0) { cmds = outQ.ToArray(); outQ.Clear(); } }
                            if (cmds != null)
                                foreach (var c in cmds)
                                {
                                    int s = Write(c);
                                    if (c == "setup read") setupSeq = s;
                                }
                            var now = DateTime.Now;
                            bool inFlight = statusSeq >= 0 && (now - statusSent).TotalMilliseconds < 1000;
                            if (now >= nextPoll && !inFlight)
                            {
                                statusSeq = Write("status"); statusSent = now;
                                nextPoll = now.AddMilliseconds(Transmitting ? 100 : 250);
                            }
                        }
                        if (client.Available > 0)
                        {
                            int n = stream.Read(buf, 0, Math.Min(buf.Length, client.Available));
                            if (n <= 0) throw new System.IO.IOException(Lng.T("Verbindung vom PGXL geschlossen"));
                            for (int i = 0; i < n; i++)
                            {
                                char ch = (char)buf[i];
                                if (ch == '\n' || ch == '\r')
                                {
                                    if (line.Length == 0) continue;
                                    string l = line.ToString().Trim(); line.Clear();
                                    if (phase == 0 && l.StartsWith("V"))
                                    {
                                        bool auth = l.EndsWith(" AUTH");
                                        Version = (auth ? l.Substring(1, l.Length - 6) : l.Substring(1)).Trim();
                                        if (auth)
                                        {
                                            if (authCode.Length == 0) throw new Exception(Lng.T("PGXL verlangt einen Autorisierungscode (Setup → Power Genius XL)"));
                                            var b = Encoding.ASCII.GetBytes("C1|auth code=" + authCode + "\n");
                                            stream.Write(b, 0, b.Length);
                                            phase = 1;
                                        }
                                        else { phase = 2; Ready(); }
                                    }
                                    else if (phase == 1 && l.StartsWith("R"))
                                    {
                                        if (l == "R1|0|Authorized") { phase = 2; Ready(); }
                                        else throw new Exception(Lng.T("PGXL hat den Autorisierungscode abgelehnt"));
                                    }
                                    else if (phase == 2) ProcessLine(l);
                                }
                                else if (line.Length < 4096) line.Append(ch);
                            }
                        }
                        else
                        {
                            if (client.Client.Poll(0, SelectMode.SelectRead) && client.Available == 0)
                                throw new System.IO.IOException(Lng.T("Verbindung vom PGXL geschlossen"));
                            Thread.Sleep(5);
                        }
                        if (phase == 2 && (DateTime.Now - LastStatus).TotalSeconds > 5 && LastStatus != DateTime.MinValue && Link == LinkState.Connected)
                        { Link = LinkState.NoResponse; Dirty = true; }
                    }
                }
                catch (Exception ex)
                {
                    if (!running) break;
                    Link = LinkState.Error; LastError = ex.Message; Dirty = true;
                }
                finally { Close(); }
                for (int t = 0; t < 3000 && running; t += 50) Thread.Sleep(50);
            }
            Link = LinkState.Stopped;
        }

        void Ready()
        {
            Link = LinkState.Connected; LastError = ""; Dirty = true;
            LastStatus = DateTime.MinValue;
            setupSeq = Write("setup read");
        }

        void ProcessLine(string l)
        {
            if (!l.StartsWith("R")) return; // M|… (Hinweise) werden nicht ausgewertet
            int p1 = l.IndexOf('|'); int p2 = p1 >= 0 ? l.IndexOf('|', p1 + 1) : -1;
            if (p1 < 0 || p2 < 0) return;
            int s; int.TryParse(l.Substring(1, p1 - 1), out s);
            string code = l.Substring(p1 + 1, p2 - p1 - 1).Trim();
            string body = l.Substring(p2 + 1).Trim();
            if (s == statusSeq) statusSeq = -1;
            if (code != "0" && code.Length > 0)
            {
                if (s == setupSeq) setupSeq = -1;
                LastError = Lng.T("PGXL hat einen Befehl abgelehnt (Code ") + code + ")"; Dirty = true;
                return;
            }
            if (body.Length == 0) return;
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in body.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int e = part.IndexOf('=');
                if (e > 0) kv[part.Substring(0, e)] = part.Substring(e + 1);
            }
            if (kv.ContainsKey("state"))
            {
                lock (sync) foreach (var x in kv) status[x.Key] = x.Value;
                LastStatus = DateTime.Now;
                if (Link == LinkState.NoResponse) Link = LinkState.Connected;
                Dirty = true;
            }
            else if (s == setupSeq || kv.ContainsKey("ledintens") || kv.ContainsKey("nickname"))
            {
                lock (sync) { setup = kv; haveSetup = true; }
                setupSeq = -1;
                Dirty = true;
            }
        }
    }
}
