using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>Aktueller Zustand des K3, wie er per CAT gelesen wurde.</summary>
    public class K3State
    {
        public long FreqA, FreqB;   // Hz
        public int Mode;            // MD: 1 LSB, 2 USB, 3 CW, 4 FM, 5 AM, 6 DATA, 7 CW-REV, 9 DATA-REV
        public int Bw;              // BW in 10-Hz-Einheiten
        public int Band = -1;       // BN: 00 = 160 m ... 10 = 6 m, 16-24 = XVTR
        public int SMeter;          // SM im K31-Modus: 0..21, S9 = 9
        public int Power = -1;      // PC in Watt
        public int Ant = 1;         // AN
        public int RitOffset;       // RIT/XIT-Ablage in Hz (aus IF)
        public bool Pre, Att, Nb, Nr, RxAnt, Rit, Xit, Split, Tx;
        /// <summary>Vorverstärker-/Dämpferstufe (FT-2000: 0 IPO, 1 AMP1, 2 AMP2 bzw. 0 aus, 1–3 = 6/12/18 dB).</summary>
        public int PreLvl, AttLvl;
        /// <summary>IC-7300: gewählter Filter FIL1–FIL3.</summary>
        public int FilSlot = 1;
        public string FwMcu = "";

        // Funktionsleiste (−1 = noch unbekannt)
        public int AfGain = -1, RfGain = -1, Sql = -1, NbDsp = -1, NbIf = -1, Agc = -1;   // Agc: 2 fast, 4 slow
        public int IfShift = -1, Wpm = -1, Pitch = -1, Mic = -1, Cmp = -1, Mon = -1, DataSub = -1, XFil = -1;
        public bool Apf, Vox, Qsk, Lock, Link, Sub, Div, Notch, ManNotch, Atu, Cwt, Bset, TxTest;
        // TX-Metering
        public int Bg = -1;          // Balken: RX 0..21, TX 0..12 (PWR) bzw. 0..7 (ALC)
        public bool BgTx;
        public int TxMeter = 0;      // TM: 0 = SWR/RF, 1 = CMP/ALC
        public int Swr = -1;         // SW in Zehnteln
    }

    public enum LinkState { Stopped, Connecting, Connected, NoResponse, Error }

    /// <summary>
    /// CAT-Kommunikation mit dem Elecraft K3 (nach K3S/K3/KX3 Programmer's Reference).
    /// Ein eigener Thread öffnet den Port, pollt zyklisch, schreibt Befehle aus einer Queue
    /// und parst die Antworten. Kein DataReceived-Event (robust auch unter Mono).
    /// </summary>
    public partial class K3Cat
    {
        public readonly K3State State = new K3State();
        public volatile bool Dirty = true;          // UI muss neu zeichnen
        public LinkState Link { get; private set; }
        public string LastError { get; private set; }
        public bool Running { get { return thread != null; } }

        ICatLink port;
        Thread thread;
        volatile bool running;
        string portName; int baud, pollMs; bool rtsDtrOff;

        readonly object qLock = new object();
        readonly StringBuilder txQueue = new StringBuilder();
        long pendingFA = -1, pendingFB = -1;
        int pendingRO = int.MinValue;

        readonly Dictionary<string, DateTime> hold = new Dictionary<string, DateTime>();
        readonly StringBuilder rx = new StringBuilder();
        DateTime lastRx, fastDue, medDue, slowDue;
        /// <summary>Zeitpunkt der letzten Antwort vom Funkgerät (Watchdog der Relaiskarte).</summary>
        public DateTime LastRx { get { return lastRx; } }

        const string PollFast = "FA;SM;TQ;";
        const string PollTx = "BG;SW;";
        const string PollMed = "FB;MD;BW;PC;";
        const string PollSlow = "BN;PA;RA;NB;AN;AR;IF;DS;IC;TM;KS;";
        const string PollFn = "AG;RG;SQ;NL;GT;AP;IS;KS;CW;MG;CP;ML;VX;LK;SB;DV;DT;XF;";
        /// <summary>Funktionsleiste offen → deren Werte mit abfragen.</summary>
        public volatile bool PollFunctions;

        public K3Cat() { Link = LinkState.Stopped; LastError = ""; }

        // ------------------------------------------------------------------ Start/Stop
        public void Start(string portName, int baud, int pollMs, bool rtsDtrOff)
        {
            Stop();
            this.portName = portName; this.baud = baud; this.pollMs = Math.Max(20, pollMs); this.rtsDtrOff = rtsDtrOff;
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "K3Cat" };
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            if (thread != null) { thread.Join(1500); thread = null; }
            ClosePort();
            SetLink(LinkState.Stopped, "");
        }

        void SetLink(LinkState s, string err)
        {
            if (Link != s || (err != null && err != LastError)) { Link = s; if (err != null) LastError = err; Dirty = true; }
        }

        void ClosePort()
        {
            var p = port; port = null;
            if (p != null) p.Dispose();
        }


        // ------------------------------------------------------------------ Thread
        void Run()
        {
            while (running)
            {
                if (port == null)
                {
                    SetLink(LinkState.Connecting, null);
                    try
                    {
                        port = CatLinks.Create(portName, baud, rtsDtrOff);
                        port.Open();
                        port.DiscardIn();
                        rx.Clear();
                        lock (icQ) icQ.Clear();
                        icWait = false; icScopeOn = false; icScopeDue = DateTime.Now.AddMilliseconds(500);
                        // AI0: wir pollen selbst; K31: erweiterte K3-Antworten (u. a. SM 0..21)
                        Write("AI0;K31;RVM;" + PollFast + PollMed + PollSlow + PollFn);
                        lastRx = DateTime.Now;
                        var now = DateTime.Now;
                        fastDue = now.AddMilliseconds(pollMs); medDue = now.AddMilliseconds(pollMs * 3); slowDue = now.AddSeconds(1);
                        SetLink(LinkState.Connecting, "");
                    }
                    catch (Exception ex)
                    {
                        ClosePort();
                        SetLink(LinkState.Error, ex.Message);
                        Sleep(2000);
                        continue;
                    }
                }

                try
                {
                    // 1) ausstehende Befehle
                    string w = null;
                    lock (qLock)
                    {
                        if (pendingFA >= 0) { txQueue.Append("FA" + pendingFA.ToString("00000000000") + ";"); pendingFA = -1; }
                        if (pendingFB >= 0) { txQueue.Append("FB" + pendingFB.ToString("00000000000") + ";"); pendingFB = -1; }
                        if (pendingRO != int.MinValue)
                        {
                            txQueue.Append("RO" + (pendingRO < 0 ? "-" : "+") + Math.Abs(pendingRO).ToString("0000") + ";");
                            pendingRO = int.MinValue;
                        }
                        if (txQueue.Length > 0) { w = txQueue.ToString(); txQueue.Clear(); }
                    }
                    if (w != null) Write(w);
                    if (Ic) { IcScopeTick(); IcPump(); }

                    // 2) Polling
                    var now = DateTime.Now;
                    if (now >= fastDue)
                    {
                        var sb = new StringBuilder(PollFast);
                        if (State.Tx) sb.Append(PollTx);
                        if (now >= medDue) { sb.Append(PollMed); medDue = now.AddMilliseconds(pollMs * 3); }
                        if (now >= slowDue) { sb.Append(PollSlow); if (PollFunctions) sb.Append(PollFn); slowDue = now.AddMilliseconds(1000); }
                        Write(sb.ToString());
                        fastDue = now.AddMilliseconds(pollMs);
                    }

                    // 3) Empfang
                    int n = port.Available;
                    if (n > 0)
                    {
                        var buf = new byte[n];
                        int got = port.Read(buf, 0, n);
                        for (int i = 0; i < got; i++) rx.Append((char)buf[i]);
                        lastRx = DateTime.Now;
                        if (PoweredOff && (DateTime.Now - poweredOffAt).TotalMilliseconds > 2500) { PoweredOff = false; Dirty = true; }
                        Parse();
                    }
                    else Thread.Sleep(5);

                    // 4) Verbindungszustand
                    if ((DateTime.Now - lastRx).TotalMilliseconds > 2000)
                        SetLink(LinkState.NoResponse, Ft ? Lng.T("Keine Antwort vom FT-2000 – Baudrate (Menü CAT RATE) und Kabel prüfen")
                            : Ic ? Lng.T("Keine Antwort vom IC-7300 – CI-V-Baudrate, CI-V-Adresse und Kabel prüfen")
                            : Lng.T("Keine Antwort vom K3 – Baudrate und Kabel prüfen"));
                    else
                        SetLink(LinkState.Connected, "");
                }
                catch (Exception ex)
                {
                    ClosePort();
                    SetLink(LinkState.Error, ex.Message);
                    Sleep(1500);
                }
            }
            ClosePort();
        }

        void Sleep(int ms)
        {
            for (int t = 0; t < ms && running; t += 50) Thread.Sleep(50);
        }

        void Write(string s)
        {
            if (Ic) { IcEnqueue(s); return; }
            if (Ft) { s = FtOut(s); if (s.Length == 0) return; }
            var b = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
            port.Write(b);
        }

        // ------------------------------------------------------------------ Parser
        void Parse()
        {
            if (Ic) { IcParse(); return; }
            bool changed = false;
            while (rx.Length > 0)
            {
                // DS-Antwort enthält Rohbytes (auch evtl. ';'), feste Länge 13: DS tttttttt a f ;
                if (!Ft && rx.Length >= 2 && rx[0] == 'D' && rx[1] == 'S')
                {
                    if (rx.Length < 13) break;
                    string ds = rx.ToString(0, 13);
                    rx.Remove(0, 13);
                    if (ds[12] == ';') { ParseDS(ds); changed = true; continue; }
                    continue; // nicht synchron → verworfen, weiter mit dem Rest

                }
                int idx = -1;
                for (int i = 0; i < rx.Length; i++) if (rx[i] == ';') { idx = i; break; }
                if (idx < 0)
                {
                    if (rx.Length > 512) rx.Clear(); // Müll
                    break;
                }
                string tok = rx.ToString(0, idx);
                rx.Remove(0, idx + 1);
                if (ParseToken(tok)) changed = true;
            }
            if (changed) Dirty = true;
        }

        bool Held(string key)
        {
            DateTime t;
            return hold.TryGetValue(key, out t) && DateTime.Now < t;
        }

        void Hold(string key, int ms = 700)
        {
            lock (hold) hold[key] = DateTime.Now.AddMilliseconds(ms);
        }

        static int Num(string s, int start, int len = -1)
        {
            int n;
            string sub = len < 0 ? s.Substring(start) : s.Substring(start, Math.Min(len, s.Length - start));
            return int.TryParse(sub.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : -1;
        }

        bool ParseToken(string t)
        {
            if (Ft)
            {
                foreach (var k in FtIn(t)) ParseK3Token(k);
                return true;
            }
            return ParseK3Token(t);
        }

        bool ParseK3Token(string t)
        {
            if (t.Length < 2) return false;
            string cmd = t.Substring(0, 2);
            bool sub = t.Length > 2 && t[2] == '$';
            if (sub) return false; // Sub-RX wird nicht angezeigt
            var s = State;
            int v;
            lock (hold)
            {
                switch (cmd)
                {
                    case "FA":
                        if (t.Length >= 13 && !Held("FA")) { long f; if (long.TryParse(t.Substring(2, 11), out f)) s.FreqA = f; }
                        return true;
                    case "FB":
                        if (t.Length >= 13 && !Held("FB")) { long f; if (long.TryParse(t.Substring(2, 11), out f)) s.FreqB = f; }
                        return true;
                    case "MD": v = Num(t, 2, 1); if (v > 0 && !Held("MD")) s.Mode = v; return true;
                    case "BW": v = Num(t, 2, 4); if (v >= 0 && !Held("BW")) s.Bw = v; return true;
                    case "BN": v = Num(t, 2, 2); if (v >= 0 && !Held("BN")) s.Band = v; return true;
                    case "SM": v = Num(t, 2, 4); if (v >= 0) s.SMeter = v; return true;
                    case "TQ": s.Tx = t.Length > 2 && t[2] == '1'; return true;
                    case "PC": v = Num(t, 2, 3); if (v >= 0 && !Held("PC")) s.Power = v; return true;
                    case "PA": if (!Held("PA")) { s.Pre = Num(t, 2, 1) > 0; s.PreLvl = s.Pre ? 1 : 0; } return true;
                    case "RA": if (!Held("RA")) { s.Att = Num(t, 2, 2) > 0; s.AttLvl = s.Att ? 1 : 0; } return true;
                    case "NB": if (!Held("NB")) s.Nb = Num(t, 2, 1) > 0; return true;
                    case "AN": v = Num(t, 2, 1); if (v > 0 && !Held("AN")) s.Ant = v; return true;
                    case "AR": if (!Held("AR")) s.RxAnt = Num(t, 2, 1) > 0; return true;
                    case "AG": v = Num(t, 2, 3); if (v >= 0 && !Held("AG")) s.AfGain = v; return true;
                    case "RG": v = Num(t, 2, 3); if (v >= 0 && !Held("RG")) s.RfGain = v; return true;
                    case "SQ": v = Num(t, 2, 3); if (v >= 0 && !Held("SQ")) s.Sql = v; return true;
                    case "NL": if (t.Length >= 6 && !Held("NL")) { s.NbDsp = Num(t, 2, 2); s.NbIf = Num(t, 4, 2); } return true;
                    case "GT": v = Num(t, 2, 3); if (v >= 0 && !Held("GT")) s.Agc = v; return true;
                    case "AP": if (!Held("AP")) s.Apf = Num(t, 2, 1) > 0; return true;
                    case "IS": v = Num(t, 2); if (v >= 0 && !Held("IS")) s.IfShift = v; return true;
                    case "KS": v = Num(t, 2, 3); if (v >= 0 && !Held("KS")) s.Wpm = v; return true;
                    case "CW": v = Num(t, 2, 2); if (v >= 0) s.Pitch = v * 10; return true;
                    case "MG": v = Num(t, 2, 3); if (v >= 0 && !Held("MG")) s.Mic = v; return true;
                    case "CP": v = Num(t, 2, 3); if (v >= 0 && !Held("CP")) s.Cmp = v; return true;
                    case "ML": v = Num(t, 2, 3); if (v >= 0 && !Held("ML")) s.Mon = v; return true;
                    case "VX": if (!Held("VX")) s.Vox = Num(t, 2, 1) > 0; return true;
                    case "LK": if (!Held("LK")) s.Lock = Num(t, 2, 1) > 0; return true;
                    case "SB": if (!Held("SB")) s.Sub = Num(t, 2, 1) > 0; return true;
                    case "DV": if (!Held("DV")) s.Div = Num(t, 2, 1) > 0; return true;
                    case "DT": v = Num(t, 2, 1); if (v >= 0 && !Held("DT")) s.DataSub = v; return true;
                    case "XF": v = Num(t, 2, 1); if (v > 0) s.XFil = v; return true;
                    case "TM": v = Num(t, 2, 1); if (v >= 0 && !Held("TM")) s.TxMeter = v; return true;
                    case "BG": v = Num(t, 2, 2); if (v >= 0) { s.Bg = v; s.BgTx = t.Length > 4 && t[4] == 'T'; } return true;
                    case "SW": v = Num(t, 2, 3); if (v >= 10) s.Swr = v; return true;
                    case "IC":
                        if (t.Length >= 7)
                        {
                            int a = t[2], b = t[3], c = t[4], d = t[5];
                            if (!Held("BSET")) s.Bset = (a & 0x40) != 0;
                            if (!Held("TEST")) s.TxTest = (a & 0x20) != 0;
                            if (!Held("LN")) s.Link = (b & 0x40) != 0;
                            if (!Held("DV")) s.Div = (b & 0x10) != 0;
                            if (!Held("SB")) s.Sub = (b & 0x01) != 0;
                            if (!Held("QSK")) s.Qsk = (c & 0x40) != 0;
                        }
                        return true;
                    case "RV":
                        if (t.Length > 3 && t[2] == 'M') s.FwMcu = t.Substring(3);
                        return true;
                    case "IF":
                        // IF[f]*****+yyyyrx*00tmvspbd1*  (Index ab Zeichen 2)
                        if (t.Length >= 2 + 31)
                        {
                            if (!Held("RT")) s.Rit = t[2 + 21] == '1';
                            if (!Held("RO"))
                            {
                                int off = Num(t, 2 + 17, 4);
                                if (off >= 0) s.RitOffset = t[2 + 16] == '-' ? -off : off;
                            }
                            s.Xit = t[2 + 22] == '1';
                            s.Tx = t[2 + 26] == '1';
                            if (!Held("FT")) s.Split = t[2 + 30] == '1';
                        }
                        return true;
                }
            }
            return false;
        }

        void ParseDS(string ds)
        {
            // Byte f (Index 11), Bit 2 = NR an (K31-Modus)
            int f = ds[11];
            lock (hold)
            {
                if (!Held("NR")) State.Nr = (f & 0x04) != 0;
                if (!Held("NT")) { State.Notch = (f & 0x02) != 0; State.ManNotch = (f & 0x01) != 0; }
                if (!Held("ATU")) State.Atu = (f & 0x10) != 0;
                if (!Held("CWT")) State.Cwt = (f & 0x08) != 0;
                if (!Held("SB")) State.Sub = (f & 0x40) != 0;
            }
        }

        // ------------------------------------------------------------------ Befehle
        void Send(string cmd)
        {
            lock (qLock) txQueue.Append(cmd);
        }

        /// <summary>Kurz nach Schaltbefehlen den Status schneller neu lesen.</summary>
        void RefreshSoon()
        {
            var t = DateTime.Now.AddMilliseconds(150);
            medDue = t; slowDue = t;
        }

        /// <summary>Senden sofort beenden (Fernbedienung getrennt).</summary>
        public void ForceRx() { Send("RX;"); RefreshSoon(); }
        public void PttOn() { Send("TX;"); RefreshSoon(); }

        /// <summary>CW-Text über den K3-Keyer (KY, je Befehl bis 24 Zeichen).</summary>
        public void SendCw(string text)
        {
            var sb = new StringBuilder();
            foreach (char ch in (text ?? "").ToUpperInvariant())
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || " /?.,=+-:'()\"%*!".IndexOf(ch) >= 0) sb.Append(ch);
            string t = sb.ToString();
            for (int i = 0; i < t.Length; i += 24) Send("KY " + t.Substring(i, Math.Min(24, t.Length - i)) + ";");
        }
        public void StopCw() { Send("KY @;"); }

        public void SetFreqA(long hz)
        {
            hz = Math.Max(0, Math.Min(99999999999L, hz));
            State.FreqA = hz; Hold("FA", 500);
            lock (qLock) pendingFA = hz;
            Dirty = true;
        }

        public void SetFreqB(long hz)
        {
            hz = Math.Max(0, Math.Min(99999999999L, hz));
            State.FreqB = hz; Hold("FB", 500);
            lock (qLock) pendingFB = hz;
            Dirty = true;
        }

        public void TuneA(int steps, int stepHz)
        {
            long f = State.FreqA;
            if (f <= 0) return;
            f = (f / stepHz) * stepHz + (long)steps * stepHz;
            if (steps < 0 && State.FreqA % stepHz != 0) f += stepHz; // erst auf Raster
            SetFreqA(f);
        }

        public void TuneB(int steps, int stepHz)
        {
            long f = State.FreqB;
            if (f <= 0) return;
            f = (f / stepHz) * stepHz + (long)steps * stepHz;
            if (steps < 0 && State.FreqB % stepHz != 0) f += stepHz;
            SetFreqB(f);
        }

        public void SetMode(int md) { State.Mode = md; Hold("MD"); Send("MD" + md + ";"); RefreshSoon(); Dirty = true; }

        /// <summary>Bandbreite in Hz (BW in 10-Hz-Einheiten).</summary>
        public void SetBandwidth(int hz)
        {
            int u = hz / 10;
            State.Bw = u; Hold("BW");
            Send("BW" + u.ToString("0000") + ";");
            RefreshSoon(); Dirty = true;
        }

        public void SetBand(int bn)
        {
            State.Band = bn; Hold("BN", 1000);
            Send("BN" + bn.ToString("00") + ";");
            RefreshSoon(); Dirty = true;
        }

        public void SetPower(int w)
        {
            w = Math.Max(0, Math.Min(110, w));
            State.Power = w; Hold("PC", 1000);
            Send("PC" + w.ToString("000") + ";");
            Dirty = true;
        }

        public void SetPre(bool on) { SetPreLevel(on ? 1 : 0); }
        public void SetAtt(bool on) { SetAttLevel(on ? (Ft ? 2 : 1) : 0); }
        /// <summary>Vorverstärkerstufe (K3: 0/1, FT-2000: 0 IPO, 1 AMP1, 2 AMP2).</summary>
        public void SetPreLevel(int lvl)
        {
            lvl = Math.Max(0, Math.Min(Ft || Ic ? 2 : 1, lvl));
            State.PreLvl = lvl; State.Pre = lvl > 0; Hold("PA"); Send("PA" + lvl + ";"); Dirty = true;
        }
        /// <summary>Dämpferstufe (K3: 0/1, FT-2000: 0 aus, 1–3 = 6/12/18 dB).</summary>
        public void SetAttLevel(int lvl)
        {
            lvl = Math.Max(0, Math.Min(Ft ? 3 : 1, lvl));
            State.AttLvl = lvl; State.Att = lvl > 0; Hold("RA"); Send("RA0" + lvl + ";"); Dirty = true;
        }
        /// <summary>Taste PRE/IPO: beim FT-2000 IPO → AMP1 → AMP2 → IPO, sonst ein/aus.</summary>
        public void CyclePre() { SetPreLevel(Ft || Ic ? (State.PreLvl + 1) % 3 : (State.Pre ? 0 : 1)); }
        /// <summary>IC-7300: Filter FIL1–FIL3 wählen.</summary>
        public void SetFilterSlot(int n) { n = Math.Max(1, Math.Min(3, n)); State.FilSlot = n; Hold("FIL", 600); Send("XF" + n + ";"); Dirty = true; }
        /// <summary>Taste ATT: beim FT-2000 aus → 6 → 12 → 18 dB → aus, sonst ein/aus.</summary>
        public void CycleAtt() { SetAttLevel(Ft ? (State.AttLvl + 1) % 4 : (State.Att ? 0 : 1)); }
        public void SetNb(bool on) { State.Nb = on; Hold("NB"); Send(on ? "NB1;" : "NB0;"); Dirty = true; }
        public void ToggleNr() { State.Nr = !State.Nr; Hold("NR", 1200); Send("SWT34;"); RefreshSoon(); Dirty = true; }
        public void SetAnt(int a) { State.Ant = a; Hold("AN"); Send("AN" + a + ";"); Dirty = true; }
        public void SetRxAnt(bool on) { State.RxAnt = on; Hold("AR"); Send(on ? "AR1;" : "AR0;"); Dirty = true; }
        public void SetRit(bool on) { State.Rit = on; Hold("RT", 1200); Send(on ? "RT1;" : "RT0;"); RefreshSoon(); Dirty = true; }
        /// <summary>RIT/XIT-Ablage absolut setzen (RO), ±9999 Hz.</summary>
        public void SetRitOffset(int hz)
        {
            hz = Math.Max(-9999, Math.Min(9999, hz));
            State.RitOffset = hz; Hold("RO", 700);
            lock (qLock) pendingRO = hz;
            Dirty = true;
        }

        public void TuneRit(int steps, int stepHz) { SetRitOffset(State.RitOffset + steps * stepHz); }

        public void ClearRit() { State.RitOffset = 0; Hold("RO", 700); lock (qLock) pendingRO = int.MinValue; Send("RC;"); RefreshSoon(); Dirty = true; }

        // ---------------- Funktionsleiste
        void SetNum(string key, string cmd, int v, int digits) { Hold(key, 1200); Send(cmd + v.ToString(new string('0', digits)) + ";"); Dirty = true; }
        public void SetAfGain(int v) { State.AfGain = v; SetNum("AG", "AG", v, 3); }
        public void SetRfGain(int v) { State.RfGain = v; SetNum("RG", "RG", v, 3); }
        public void SetSql(int v) { State.Sql = v; SetNum("SQ", "SQ", v, 3); }
        public void SetNbLevel(int dsp)
        {
            State.NbDsp = dsp; Hold("NL", 1200);
            Send("NL" + dsp.ToString("00") + Math.Max(0, State.NbIf).ToString("00") + ";"); Dirty = true;
        }
        public void SetAgc(int gt) { State.Agc = gt; SetNum("GT", "GT", gt, 3); }
        public void AgcOffToggle() { Send("SWH27;"); RefreshSoon(); }
        public void SetIfShift(int hz) { State.IfShift = hz; Hold("IS", 1200); Send("IS " + hz.ToString("0000") + ";"); Dirty = true; }
        public void CenterIfShift() { Hold("IS", 300); Send("IS 9999;"); RefreshSoon(); }
        public void SetWpm(int v) { State.Wpm = v; SetNum("KS", "KS", v, 3); }
        public void SetMic(int v) { State.Mic = v; SetNum("MG", "MG", v, 3); }
        public void SetCmp(int v) { State.Cmp = v; SetNum("CP", "CP", v, 3); }
        public void SetMon(int v) { State.Mon = v; SetNum("ML", "ML", v, 3); }
        public void SetApf(bool on) { State.Apf = on; Hold("AP", 1200); Send(on ? "AP1;" : "AP0;"); Dirty = true; }
        public void SetVox(bool on) { State.Vox = on; Hold("VX", 1200); Send(on ? "VX1;" : "VX0;"); Dirty = true; }
        public void SetLock(bool on) { State.Lock = on; Hold("LK", 1200); Send(on ? "LK1;" : "LK0;"); Dirty = true; }
        public void SetLink(bool on) { State.Link = on; Hold("LN", 1500); Send(on ? "LN1;" : "LN0;"); Dirty = true; }
        public void SetSub(bool on) { State.Sub = on; if (!on) State.Div = false; Hold("SB", 1500); Send(on ? "SB1;" : "SB0;"); Dirty = true; }
        public void SetDiv(bool on) { State.Div = on; if (on) State.Sub = true; Hold("DV", 1500); Hold("SB", 1500); Send(on ? "DV1;" : "DV0;"); Dirty = true; }
        public void SetDataSub(int v) { State.DataSub = v; Hold("DT", 1200); Send("DT" + v + ";"); Dirty = true; }
        public void SetXit(bool on) { State.Xit = on; Send(on ? "XT1;" : "XT0;"); RefreshSoon(); Dirty = true; }
        public void RitStep(bool up) { Send(up ? "RU;" : "RD;"); RefreshSoon(); }
        public void SetTxMeter(int m) { State.TxMeter = m; Hold("TM", 1200); Send("TM" + m + ";"); Dirty = true; }
        /// <summary>Tastendruck am K3 (SWT = tippen, SWH = halten), Zustand kommt über das Polling zurück.</summary>
        public void Switch(string swCode, string holdKey = null)
        {
            if (holdKey != null) Hold(holdKey, 300);
            Send(swCode + ";"); RefreshSoon(); Dirty = true;
        }

        public void SwapAB() { Send("SWT11;"); RefreshSoon(); }
        public void CopyAtoB() { Send("SWT13;"); RefreshSoon(); }
        public void SetSplit(bool on) { State.Split = on; Hold("FT", 1200); Send(on ? "FT1;" : "FR0;"); RefreshSoon(); Dirty = true; }

        // ------------------------------------------------------------------ Test aus dem Setup
        /// <summary>Öffnet den Port kurz, fragt Firmware und Optionen ab.</summary>
        public static string Probe(string name, int baud, bool rtsDtrOff)
        {
            ICatLink p = null;
            try
            {
                p = CatLinks.Create(name, baud, rtsDtrOff);
                p.Open();
                p.DiscardIn();
                var cmd = Encoding.ASCII.GetBytes("K31;RVM;RVD;OM;");
                p.Write(cmd);
                var sb = new StringBuilder();
                var end = DateTime.Now.AddMilliseconds(1200);
                while (DateTime.Now < end)
                {
                    int n = p.Available;
                    if (n > 0) { var b = new byte[n]; int g = p.Read(b, 0, n); for (int i = 0; i < g; i++) sb.Append((char)b[i]); }
                    else Thread.Sleep(20);
                    if (sb.ToString().Contains("OM")) { Thread.Sleep(50); break; }
                }
                string all = sb.ToString();
                if (all.Length == 0) return Lng.T("Keine Antwort. Baudrate (K3: CONFIG:RS232) und Kabel prüfen.");
                string mcu = Extract(all, "RVM"), dsp = Extract(all, "RVD"), om = Extract(all, "OM");
                var r = new StringBuilder(Lng.T("K3 antwortet.\r\n"));
                if (mcu != null) r.Append("Firmware MCU: " + mcu + "\r\n");
                if (dsp != null) r.Append("Firmware DSP: " + dsp + "\r\n");
                if (om != null) r.Append(Lng.T("Optionen: ") + DescribeOptions(om));
                return r.ToString();
            }
            catch (Exception ex)
            {
                return Lng.T("Fehler: ") + ex.Message;
            }
            finally
            {
                if (p != null) p.Dispose();
            }
        }

        static string Extract(string all, string prefix)
        {
            int i = all.IndexOf(prefix, StringComparison.Ordinal);
            if (i < 0) return null;
            int j = all.IndexOf(';', i);
            if (j < 0) return null;
            return all.Substring(i + prefix.Length, j - i - prefix.Length).Trim();
        }

        static string DescribeOptions(string om)
        {
            // K3: OM APXSDFfLVR--  (feste Positionen, '-' = nicht vorhanden)
            string[] names = { "KAT3 (ATU)", "KPA3 (100 W)", "KXV3", "KRX3 (Sub-RX)", "KDVR3", "Main-BPF", "Sub-BPF", "LNA", "KSYN3A", "K3S RF" };
            var list = new List<string>();
            string s = om.TrimStart();
            for (int i = 0; i < names.Length && i < s.Length; i++)
                if (s[i] != '-' && s[i] != ' ') list.Add(names[i]);
            return list.Count == 0 ? Lng.T("keine erkannt") : string.Join(", ", list.ToArray());
        }
    }
}
