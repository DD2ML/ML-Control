using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Concentus.Enums;
using Concentus.Structs;

namespace K3Control
{
    /// <summary>
    /// Flex-Emulation für Bedien-Clients (AetherSDR, Maestro, SmartSDR):
    ///  • "client gui" macht einen Client zum Besitzer von Slice 0/1, Panadapter 0x40000000 und Wasserfall 0x42000000
    ///  • Panadapter/Wasserfall aus dem RTL-SDR, Messwerte aus dem K3, RX-Audio (Opus 24 kHz stereo, 10 ms) aus der Audio-Engine
    ///  • Datenströme als VITA-49 per UDP an den vom Client gemeldeten Port ("client udpport")
    ///  • Befehle (slice tune/set, filt, transmit set rfpower …) werden in K3-CAT-Befehle übersetzt
    /// Grundlage: Verbindungsablauf und Paketformate von AetherSDR (GPLv3, nur gelesen, kein Code übernommen).
    /// </summary>
    public partial class FlexEmu
    {
        public RtlPan Pan;
        public AudioHub Hub;
        public Settings Cfg;
        public int DbmOffset = 0;              // Korrektur RTL-Pegel → dBm
        public WinKey Wk;                      // CWX über WinKey, sonst über den K3-Keyer (KY)

        const uint PanId = 0x40000000, WfId = 0x42000000, MeterStream = 0x00000700;
        const uint OUI = 0x00001C2D, ICC = 0x534C;
        const ushort PCC_FFT = 0x8003, PCC_WF = 0x8004, PCC_METER = 0x8002, PCC_OPUS = 0x8005, PCC_IFAUDIO = 0x03E3;

        int respCode;
        int panRfGain;
        bool slice1Open;
        int activeSlice;   // 0 = VFO A, 1 = VFO B (Ziel für Klick-Abstimmung)
        int tunePower = 10;
        // Panadapter-Zustand (wie vom Client gewünscht)
        int xPixels = 1024, yPixels = 700, panFps = 25, wfLineMs = 100;
        double minDbm = -140, maxDbm = -40;
        int wfColorGain = 50, wfBlack = 15, wfGradient = 1; bool wfAutoBlack = true;
        long lastPanCenter; int lastPanSpan;
        Thread streamThread;
        uint fftFrame, wfTimecode;
        readonly int[] vitaSeq = new int[16];
        OpusEncoder rxEnc;
        readonly Queue<short[]> rxAudioQ = new Queue<short[]>();
        bool hubHooked;

        Client Owner { get { lock (clients) { for (int i = clients.Count - 1; i >= 0; i--) if (clients[i].IsGui) return clients[i]; } return null; } }
        bool HasGui { get { return Owner != null; } }
        uint OwnerHandle { get { var o = Owner; return o != null ? o.Handle : GuiHandle; } }
        string OwnerH { get { return "0x" + OwnerHandle.ToString("X8"); } }

        // ------------------------------------------------------------------ Befehle
        bool HandleGui(Client c, string cmd, string lower, ref string resp, List<string> after)
        {
            var inv = CultureInfo.InvariantCulture;
            var p = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (HandleTx(c, cmd, lower, p, ref resp, after)) return true;
            if (lower.StartsWith("client gui"))
            {
                c.IsGui = true;
                c.Uuid = p.Length > 2 ? p[2] : Guid.NewGuid().ToString().ToUpperInvariant();
                resp = c.Uuid;
                Emit(Lng.T("Bedien-Client: ") + c.Name + " " + c.Program + Lng.T(" – übernimmt Slices und Panadapter"));
                // allen anderen (z. B. PGXL) die neuen Besitzverhältnisse melden
                BroadcastAll("client", ClientLine(c));
                foreach (var l in SliceStatus()) BroadcastAll("slice", l);
                foreach (var l in PanStatuses()) BroadcastAll("pan", l);
                EnsureStreaming();
                return true;
            }
            if (lower.StartsWith("client program ")) { c.Program = cmd.Substring(15).Trim(); return true; }
            if (lower.StartsWith("client station ")) { c.Station = cmd.Substring(15).Trim(); return true; }
            if (lower.StartsWith("client udpport "))
            {
                int port;
                if (p.Length > 2 && int.TryParse(p[2], out port)) { c.UdpPort = port; Emit("UDP-Port " + c.Name + ": " + port); EnsureStreaming(); }
                return true;
            }
            if (lower == "client ip") { resp = c.Ip.ToString(); return true; }
            if (lower == "mic list") { resp = "MIC,BAL,LINE,ACC,PC"; return true; }
            if (lower.StartsWith("display panafall create") || lower.StartsWith("panadapter create") || lower.StartsWith("display pan create"))
            {
                if (lower.StartsWith("display panafall create") || lower.StartsWith("panadapter create")) resp = "pan=0x" + PanId.ToString("X8");
                else resp = "0x" + PanId.ToString("X8");
                ParsePanKv(p, 3);
                after.AddRange(PanStatuses());
                return true;
            }
            if (lower.StartsWith("display pan set ") || lower.StartsWith("display panafall set "))
            {
                ParsePanKv(p, 4);
                { long pc; int ps; PanGeometry(out pc, out ps); lastPanCenter = pc; lastPanSpan = ps; }
                foreach (var l in PanStatuses()) BroadcastAll("pan", l);
                return true;
            }
            if (lower.StartsWith("display waterfall set "))
            {
                for (int i = 4; i < p.Length; i++)
                {
                    string k, v; if (!KV(p[i], out k, out v)) continue; int n;
                    if (k == "line_duration" && int.TryParse(v, out n)) wfLineMs = Math.Max(10, Math.Min(1000, n));
                    else if (k == "color_gain" && int.TryParse(v, out n)) wfColorGain = n;
                    else if (k == "black_level" && int.TryParse(v, out n)) wfBlack = n;
                    else if (k == "auto_black") wfAutoBlack = v == "1";
                    else if (k == "gradient_index" && int.TryParse(v, out n)) wfGradient = n;
                }
                BroadcastAll("pan", WaterfallLine());
                return true;
            }
            if (lower.StartsWith("display pan rfgain_info")) { resp = "-8,32,8"; return true; }
            if (lower.StartsWith("display pan remove") || lower.StartsWith("display panafall remove")) return true;
            if (lower.StartsWith("slice create"))
            {
                if (slice1Open || cat.State.Split) { respCode = 0x50000003; resp = "no more slices"; return true; }
                slice1Open = true; activeSlice = 1; resp = "1";
                Emit(Lng.T("Slice B (VFO B) geöffnet"));
                foreach (var l in SliceStatus()) BroadcastAll("slice", l);
                return true;
            }
            if (lower.StartsWith("slice remove ") || lower.StartsWith("slice r "))
            {
                if (p.Length > 2 && p[2] == "1")
                {
                    slice1Open = false; activeSlice = 0;
                    if (cat.State.Split) cat.SetSplit(false);
                    BroadcastAll("slice", "slice 1 in_use=0");
                }
                return true;
            }
            if (lower.StartsWith("slice m ") || lower.StartsWith("slice move "))
            {
                // Klick/Tippen in Panadapter oder Wasserfall: slice m <MHz> pan=0x… – stimmt VFO A ab, Ausschnitt bleibt
                double mhz;
                if (p.Length > 2 && double.TryParse(p[2], NumberStyles.Float, inv, out mhz) && mhz > 0.1)
                {
                    long hz = (long)Math.Round(mhz * 1e6);
                    if (activeSlice == 1 && (slice1Open || cat.State.Split)) cat.SetFreqB(hz);
                    else { clientTuneHz = hz; cat.SetFreqA(hz); }
                }
                return true;
            }
            if (lower.StartsWith("slice tune ") || lower.StartsWith("slice t "))
            {
                double mhz; int idx;
                if (p.Length > 3 && int.TryParse(p[2], out idx) && double.TryParse(p[3], NumberStyles.Float, inv, out mhz) && mhz > 0.1)
                {
                    long hz = (long)Math.Round(mhz * 1e6);
                    if (idx == 0) cat.SetFreqA(hz); else cat.SetFreqB(hz);
                    if (idx == 0) { if (lower.Contains("autopan=1")) panCenter = hz; else clientTuneHz = hz; }
                }
                return true;
            }
            if (lower.StartsWith("slice set ") || lower.StartsWith("slice s "))
            {
                int idx; if (p.Length < 3 || !int.TryParse(p[2], out idx)) return true;
                for (int i = 3; i < p.Length; i++) SliceSet(idx, p[i]);
                return true;
            }
            if (lower.StartsWith("filt ") || lower.StartsWith("filter "))
            {
                int idx, lo, hi;
                if (p.Length > 3 && int.TryParse(p[1], out idx) && int.TryParse(p[2], out lo) && int.TryParse(p[3], out hi)) cat.SetBandwidth(Math.Abs(hi - lo));
                return true;
            }
            if (lower.StartsWith("transmit set ") || lower.StartsWith("transmit s "))
            {
                for (int i = 2; i < p.Length; i++)
                {
                    string k, v; if (!KV(p[i], out k, out v)) continue; int n;
                    if (!int.TryParse(v, out n)) continue;
                    switch (k)
                    {
                        case "rfpower": cat.SetPower(Math.Max(0, (int)Math.Round(n * Math.Max(1, Cfg != null ? Cfg.MaxPower : 100) / 100.0))); break;
                        case "tunepower": tunePower = n; break;
                        case "miclevel": cat.SetMic(Math.Max(0, Math.Min(60, n * 60 / 100))); break;
                        case "speech_processor_level": cat.SetCmp(Math.Max(0, Math.Min(40, n * 40 / 100))); break;
                        case "vox_enable": cat.SetVox(n != 0); break;
                        case "speed": if (n >= 5) { cat.SetWpm(Math.Min(60, n)); if (Wk != null) Wk.SetWpm(n); if (Cfg != null) Cfg.WkWpm = Math.Min(60, n); } break;
                    }
                }
                return true;
            }
            if (lower.StartsWith("stream create"))
            {
                if (lower.Contains("remote_audio_rx"))
                {
                    c.RxAudioStream = 0x04000008 + (uint)(c.Handle & 0xF);
                    c.RxOpus = lower.Contains("compression=opus");
                    resp = "0x" + c.RxAudioStream.ToString("X8");
                    after.Add(RxStreamLine(c));
                    Emit(Lng.T("RX-Audio für ") + c.Ip + ": " + (c.RxOpus ? "Opus" : Lng.T("unkomprimiert (float32)")));
                    EnsureStreaming();
                }
                else if (lower.Contains("remote_audio_tx"))
                {
                    c.TxAudioStream = 0x84000000 + (uint)(c.Handle & 0xF);
                    resp = "0x" + c.TxAudioStream.ToString("X8");
                    after.Add("stream 0x" + c.TxAudioStream.ToString("X8") + " type=remote_audio_tx compression=OPUS client_handle=0x" + c.Handle.ToString("X8") + " ip=" + c.Ip);
                }
                else { respCode = 0x50000016; resp = "stream type not supported"; }
                return true;
            }
            if (lower.StartsWith("stream remove "))
            {
                uint id;
                if (p.Length > 2 && uint.TryParse(p[2].Replace("0x", "").Replace("0X", ""), NumberStyles.HexNumber, inv, out id))
                {
                    if (id == c.RxAudioStream) c.RxAudioStream = 0;
                    if (id == c.TxAudioStream) c.TxAudioStream = 0;
                    after.Add("stream 0x" + id.ToString("X8") + " removed");
                }
                return true;
            }
            if (lower == "meter list") { resp = MeterDefs().Substring(6); return true; }
            if (lower.StartsWith("cwx ")) { HandleCwx(c, cmd, p, ref resp, after); return true; }
            if (lower.StartsWith("radio set") || lower.StartsWith("radio filter_sharpness") || lower.StartsWith("profile ")
                || lower.StartsWith("eq ") || lower.StartsWith("apd ") || lower.StartsWith("atu ") || lower.StartsWith("cw ") || lower.StartsWith("mixer ") || lower.StartsWith("tnf ") || lower.StartsWith("spot "))
                return true;   // angenommen, ohne Wirkung
            return false;
        }

        static bool KV(string t, out string k, out string v)
        {
            int e = t.IndexOf('=');
            if (e <= 0) { k = v = null; return false; }
            k = t.Substring(0, e).ToLowerInvariant(); v = t.Substring(e + 1);
            return true;
        }

        void ParsePanKv(string[] p, int from)
        {
            var inv = CultureInfo.InvariantCulture;
            for (int i = from; i < p.Length; i++)
            {
                string k, v; if (!KV(p[i], out k, out v)) continue;
                int n; double d;
                switch (k)
                {
                    case "x": case "x_pixels": case "xpixels": if (int.TryParse(v, out n)) xPixels = Math.Max(50, Math.Min(4096, n)); break;
                    case "y": case "y_pixels": case "ypixels": if (int.TryParse(v, out n)) yPixels = Math.Max(50, Math.Min(4096, n)); break;
                    case "fps": if (int.TryParse(v, out n)) panFps = Math.Max(1, Math.Min(30, n)); break;
                    case "min_dbm": if (double.TryParse(v, NumberStyles.Float, inv, out d)) minDbm = Math.Max(-180, d); break;
                    case "max_dbm": if (double.TryParse(v, NumberStyles.Float, inv, out d)) maxDbm = Math.Min(20, d); break;
                    case "center":
                        // Ziehen am Panadapter verschiebt nur den Ausschnitt (wie beim echten Radio)
                        if (double.TryParse(v, NumberStyles.Float, inv, out d) && d > 0.1) panCenter = (long)Math.Round(d * 1e6);
                        break;
                    case "bandwidth":
                        if (double.TryParse(v, NumberStyles.Float, inv, out d) && d > 0 && Cfg != null)
                            Cfg.FxPanSpan = Math.Max(5000, Math.Min(Pan != null ? Pan.SampleRate * 4 / 5 : 1600000, (int)Math.Round(d * 1e6)));
                        break;
                    case "rxant": cat.SetRxAnt(v.ToUpperInvariant().StartsWith("RX")); break;
                    case "band":
                        {
                            // Bandtasten des Clients → K3-Bandwahl (BN)
                            string[] nm = { "160", "80", "60", "40", "30", "20", "17", "15", "12", "10", "6" };
                            int bn = Array.IndexOf(nm, v.Trim());
                            if (bn >= 0) { cat.SetBand(bn); Emit("Band " + v + " m → K3 BN" + bn.ToString("00")); }
                            break;
                        }
                    case "rfgain":
                        // Panadapter-RF-Gain → K3-Vorverstärker/Dämpfung (−8: ATT, 0: aus, ≥ 8: PRE)
                        if (int.TryParse(v, out n))
                        {
                            panRfGain = n;
                            if (n < 0) { cat.SetPreLevel(0); cat.SetAttLevel(cat.Ft ? Math.Max(1, Math.Min(3, (int)Math.Round(-n / 6.0))) : 1); }
                            else if (n == 0) { cat.SetPreLevel(0); cat.SetAttLevel(0); }
                            else { cat.SetAttLevel(0); cat.SetPreLevel(cat.Ft && n >= 16 ? 2 : 1); }
                        }
                        break;
                }
            }
            if (minDbm >= maxDbm - 10) minDbm = maxDbm - 10;
        }

        void SliceSet(int idx, string kv)
        {
            string k, v; if (!KV(kv, out k, out v)) return;
            int n; var s = cat.State;
            switch (k)
            {
                case "mode":
                    {
                        string m = v.ToUpperInvariant(); int md = -1;
                        if (m == "LSB") md = 1; else if (m == "USB") md = 2; else if (m == "CW") md = 3;
                        else if (m == "FM" || m == "NFM" || m == "DFM") md = 4; else if (m == "AM" || m == "SAM") md = 5;
                        else if (m == "RTTY" && cat.Ic) md = 8; else if (m == "DIGU" || m == "RTTY" || m == "FDV") md = 6; else if (m == "DIGL") md = 9;
                        if (md > 0 && md != s.Mode) cat.SetMode(md);
                        break;
                    }
                case "filter_lo": case "filter_hi": break;   // kommt als Paar über "filt"
                case "rxant": cat.SetRxAnt(v.ToUpperInvariant().StartsWith("RX")); break;
                case "txant": if (v.ToUpperInvariant() == "ANT2") cat.SetAnt(2); else if (v.ToUpperInvariant() == "ANT1") cat.SetAnt(1); break;
                case "nb": cat.SetNb(v == "1"); break;
                case "nr": if ((v == "1") != s.Nr) cat.ToggleNr(); break;
                case "anf": if ((v == "1") != s.Notch) cat.Switch("SWT32", "NT"); break;
                case "audio_level":
                        // Lautstärke des Remote-Audios (wie beim echten Radio); die K3-Lautstärke bleibt unberührt
                        if (int.TryParse(v, out n) && Cfg != null) Cfg.FxAudioLevel = Math.Max(0, Math.Min(100, n));
                        break;
                case "agc_mode":
                    if (v == "fast") cat.SetAgc(2); else if (v == "slow" || v == "med") cat.SetAgc(4); else if (v == "off") cat.AgcOffToggle();
                    break;
                case "rit_on": cat.SetRit(v == "1"); break;
                case "xit_on": cat.SetXit(v == "1"); break;
                case "rit_freq": case "xit_freq": if (int.TryParse(v, out n)) cat.SetRitOffset(n); break;
                case "tx": if (idx == 1 && v == "1") cat.SetSplit(true); else if (idx == 0 && v == "1" && s.Split) cat.SetSplit(false); break;
                case "active": if (v == "1" && (idx == 0 || slice1Open || s.Split)) { activeSlice = idx == 1 ? 1 : 0; foreach (var l in SliceStatus()) BroadcastAll("slice", l); } break;
                case "lock": cat.SetLock(v == "1"); break;
            }
        }

        int PanRfGain()
        {
            var s = cat.State;
            if (cat.Ft) return s.Att ? -6 * Math.Max(1, s.AttLvl) : s.PreLvl * 8;   // FT-2000: ATT 6/12/18 dB, AMP1/AMP2
            return s.Att ? -8 : s.Pre ? 8 : 0;
        }

        // ------------------------------------------------------------------ CWX (Text-CW)
        int cwxIndex;
        void HandleCwx(Client c, string cmd, string[] p, ref string resp, List<string> after)
        {
            string sub = p.Length > 1 ? p[1].ToLowerInvariant() : "";
            bool viaWk = Wk != null && !string.IsNullOrEmpty(Wk.Port);
            if (sub == "send")
            {
                // cwx send "text" [block] – Leerzeichen kommen als 0x7F
                int a = cmd.IndexOf('"'), b = cmd.LastIndexOf('"');
                string text = a >= 0 && b > a ? cmd.Substring(a + 1, b - a - 1) : (p.Length > 2 ? p[2] : "");
                text = text.Replace('\u007f', ' ').Replace("\\u007f", " ");
                int block = 0;
                if (p.Length > 0) int.TryParse(p[p.Length - 1], out block);
                if (viaWk) { if (!Wk.Send(text)) Emit("CWX: " + Wk.LastError); }
                else cat.SendCw(text);
                int first = cwxIndex;
                cwxIndex += text.Length;
                // FlexLib erwartet „<Index des ersten Zeichens>,<Block>“
                resp = first.ToString(CultureInfo.InvariantCulture) + "," + block.ToString(CultureInfo.InvariantCulture);
                Emit("CWX “" + text + "” " + Lng.P("über ", "via ") + (viaWk ? "WinKey " + Wk.Port : "K3 (KY)"));
                after.Add("cwx sent=" + (cwxIndex - 1));
            }
            else if (sub == "wpm" && p.Length > 2)
            {
                int w; if (int.TryParse(p[2], out w)) { if (viaWk) Wk.SetWpm(w); cat.SetWpm(w); if (Cfg != null) Cfg.WkWpm = Math.Max(5, Math.Min(60, w)); after.Add("cwx wpm=" + w); }
            }
            else if (sub == "clear" || sub == "erase")
            {
                if (viaWk) Wk.Stop(); else cat.StopCw();
            }
            else if (sub == "macro")
            {
                // Makros verwaltet der Client selbst; Speichern im Radio wird nur bestätigt
            }
        }

        // ------------------------------------------------------------------ Statuszeilen
        string RxAntName() { return cat.State.RxAnt ? "RX_A" : cat.State.Ant == 2 ? "ANT2" : "ANT1"; }
        string TxAntName() { return cat.State.Ant == 2 ? "ANT2" : "ANT1"; }
        int AudioLevel() { return Cfg != null ? Cfg.FxAudioLevel : 50; }
        /// <summary>Verstärkung aus audio_level: 50 = unverändert, 100 = +12 dB, 25 = −12 dB, 0 = stumm.</summary>
        float AudioGain() { float l = AudioLevel() / 50f; return l * l; }
        int RfPowerPercent()
        {
            int max = Math.Max(1, Cfg != null ? Cfg.MaxPower : 100);
            return Math.Max(0, Math.Min(100, cat.State.Power < 0 ? 0 : (int)Math.Round(cat.State.Power * 100.0 / max)));
        }

        int FilterLo(string mode)
        {
            int bw = Math.Max(50, cat.State.Bw * 10);
            if (mode == "CW") return -bw / 2;
            if (mode == "LSB" || mode == "DIGL") return -(bw + 100);
            if (mode == "AM" || mode == "FM") return -bw / 2;
            return 100;
        }
        int FilterHi(string mode)
        {
            int bw = Math.Max(50, cat.State.Bw * 10);
            if (mode == "CW") return bw / 2;
            if (mode == "LSB" || mode == "DIGL") return -100;
            if (mode == "AM" || mode == "FM") return bw / 2;
            return bw + 100;
        }

        string ClientLine(Client c)
        {
            return "client 0x" + c.Handle.ToString("X8") + " connected local_ptt=" + (c == Owner ? 1 : 0) + " client_id=" + c.Uuid +
                   " program=" + (c.Program.Length > 0 ? c.Program.Replace(' ', '_') : "Client") + " station=" + (c.Station.Length > 0 ? c.Station.Replace(' ', '_') : c.Name);
        }

        List<string> ClientStatuses()
        {
            var l = new List<string>();
            Client[] all; lock (clients) all = clients.ToArray();
            bool any = false;
            foreach (var c in all) if (c.IsGui) { l.Add(ClientLine(c)); any = true; }
            if (!any) l.Add(GuiClientStatus());
            return l;
        }

        void GuiClientGone(Client c)
        {
            if (!c.IsGui) return;
            c.IsGui = false;
            Emit(Lng.T("Bedien-Client getrennt: ") + c.Name);
            BroadcastAll("client", "client 0x" + c.Handle.ToString("X8") + " disconnected forced=0 wan_validation_failed=0 duplicate_client_id=0");
            slice1Open = false; activeSlice = 0;
            foreach (var l in SliceStatus()) BroadcastAll("slice", l);
        }

        long panCenter, panLastVfo, clientTuneHz;
        /// <summary>
        /// Panadapter der Flex-Clients mit eigener Mitte und Spanne. Wie beim echten Radio bleibt die Mitte stehen,
        /// während der VFO innerhalb des Ausschnitts gedreht wird; erst am Rand (oder bei Bandwechsel) springt sie nach.
        /// Eine ständig mitlaufende Mitte lässt Maestro den Wasserfall bei jedem Schritt neu aufbauen (weißes Aufblitzen).
        /// </summary>
        void PanGeometry(out long center, out int span)
        {
            span = Cfg != null ? Cfg.FxPanSpan : 100000;
            if (Pan != null) span = Math.Max(5000, Math.Min(span, Pan.SampleRate * 4 / 5));
            long f = cat.State.FreqA;
            long c = panCenter;
            // nachführen nur, wenn sich der VFO bewegt hat – ein vom Client verschobener Ausschnitt bleibt stehen
            // Mit autopan=0 schiebt der Client (Maestro/AetherSDR) den Ausschnitt selbst nach – dann nicht eingreifen.
            if (c <= 0 || (f != panLastVfo && f != clientTuneHz && Math.Abs(f - c) > span * 0.45)) c = f;
            panLastVfo = f;
            panCenter = c;
            center = c;
        }

        string PanLine()
        {
            var inv = CultureInfo.InvariantCulture;
            long center; int span; PanGeometry(out center, out span);
            return "display pan 0x" + PanId.ToString("X8") + " client_handle=" + OwnerH + " wide=0 x_pixels=" + xPixels + " y_pixels=" + yPixels +
                   " center=" + F(center) + " bandwidth=" + (span / 1e6).ToString("0.000000", inv) +
                   " min_dbm=" + minDbm.ToString("0.00", inv) + " max_dbm=" + maxDbm.ToString("0.00", inv) +
                   " fps=" + panFps + " average=0 weighted_average=0 rfgain=" + PanRfGain() + " rxant=" + RxAntName() + " wnb=0 wnb_level=0 wnb_updating=0" +
                   " band_zoom=0 segment_zoom=0 daxiq_channel=0 waterfall=0x" + WfId.ToString("X8") +
                   " min_bw=0.005000 max_bw=" + ((Pan != null ? Pan.SampleRate * 0.8 : 1600000) / 1e6).ToString("0.000000", inv) +
                   " xvtr= pre= ant_list=ANT1,ANT2,RX_A loopa=0 loopb=0 band=" + BandName();
        }

        string WaterfallLine()
        {
            var inv = CultureInfo.InvariantCulture;
            long center; int span; PanGeometry(out center, out span);
            return "display waterfall 0x" + WfId.ToString("X8") + " client_handle=" + OwnerH + " x_pixels=" + xPixels +
                   " center=" + F(center) + " bandwidth=" + (span / 1e6).ToString("0.000000", inv) + " band_zoom=0 segment_zoom=0" +
                   " line_duration=" + wfLineMs + " rfgain=0 rxant=" + RxAntName() + " wide=0 loopa=0 loopb=0 band=" + BandName() +
                   " daxiq_channel=0 panadapter=0x" + PanId.ToString("X8") + " color_gain=" + wfColorGain + " auto_black=" + (wfAutoBlack ? 1 : 0) +
                   " black_level=" + wfBlack + " gradient_index=" + wfGradient + " xvtr=";
        }

        string RxStreamLine(Client c)
        {
            return "stream 0x" + c.RxAudioStream.ToString("X8") + " type=remote_audio_rx compression=" + (c.RxOpus ? "OPUS" : "NONE") +
                   " client_handle=0x" + c.Handle.ToString("X8") + " ip=" + c.Ip;
        }

        List<string> PanStatuses() { return new List<string> { PanLine(), WaterfallLine() }; }

        List<string> StreamStatuses()
        {
            var l = new List<string>();
            Client[] all; lock (clients) all = clients.ToArray();
            foreach (var c in all)
            {
                if (c.RxAudioStream != 0) l.Add(RxStreamLine(c));
                if (c.TxAudioStream != 0) l.Add("stream 0x" + c.TxAudioStream.ToString("X8") + " type=remote_audio_tx compression=OPUS client_handle=0x" + c.Handle.ToString("X8") + " ip=" + c.Ip);
            }
            return l;
        }

        string BandName()
        {
            long f = cat.State.FreqA;
            int[] lo = { 1800000, 3500000, 5250000, 7000000, 10100000, 14000000, 18068000, 21000000, 24890000, 28000000, 50000000 };
            string[] nm = { "160", "80", "60", "40", "30", "20", "17", "15", "12", "10", "6" };
            for (int i = lo.Length - 1; i >= 0; i--) if (f >= lo[i]) return nm[i];
            return "GEN";
        }

        // Messwerte: Kennung, Quelle, Nummer, Name, Einheit, min, max, Beschreibung
        static readonly object[][] Meters =
        {
            new object[] { 1, "SLC", 0, "LEVEL", "dBm", -150.0, 20.0, "Signal strength" },
            new object[] { 2, "TX-", 0, "FWDPWR", "dBm", 0.0, 60.0, "RF Power Forward" },
            new object[] { 3, "TX-", 0, "REFPWR", "dBm", 0.0, 60.0, "RF Power Reflected" },
            new object[] { 4, "TX-", 0, "SWR", "SWR", 1.0, 999.0, "RF SWR" },
            new object[] { 5, "TX-", 0, "ALC", "dBFS", -150.0, 20.0, "Post ALC peak" },
            new object[] { 6, "TX-", 0, "MICPEAK", "dBFS", -150.0, 20.0, "Mic peak" },
            new object[] { 7, "TX-", 0, "MIC", "dBFS", -150.0, 20.0, "Mic level" },
            new object[] { 8, "TX-", 0, "COMPPEAK", "dB", -150.0, 20.0, "Compression peak" },
            new object[] { 9, "RAD", 0, "PATEMP", "degC", 0.0, 100.0, "PA temperature" },
            new object[] { 10, "RAD", 0, "+13.8A", "Volts", 0.0, 20.0, "13.8 V supply" },
        };

        string MeterDefs()
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("meter ");
            bool first = true;
            foreach (var m in Meters)
            {
                int id = (int)m[0];
                foreach (var kv in new[] {
                    "src=" + m[1], "num=" + m[2], "nam=" + m[3], "unit=" + m[4],
                    "low=" + ((double)m[5]).ToString("0.0", inv), "hi=" + ((double)m[6]).ToString("0.0", inv), "desc=" + ((string)m[7]).Replace(' ', '_'), "fps=10" })
                {
                    if (!first) sb.Append('#');
                    sb.Append(id).Append('.').Append(kv);
                    first = false;
                }
            }
            return sb.ToString();
        }

        void BroadcastAll(string topic, string body)
        {
            // Bedien-Clients bekommen Statusmeldungen ihrer Objekte immer, andere (PGXL) nur bei Abo
            Client[] list; lock (clients) list = clients.ToArray();
            foreach (var c in list)
            {
                bool sub;
                lock (c.Subs) sub = c.Subs.Contains(topic + " all") || c.Subs.Contains(topic) || (topic == "pan" && c.Subs.Contains("display all"));
                if (sub || (c.IsGui && (topic == "slice" || topic == "pan"))) Status(c, body);
            }
        }

        // ------------------------------------------------------------------ Datenströme (VITA-49 per UDP)
        void EnsureStreaming()
        {
            if (streamThread != null) return;
            streamThread = new Thread(StreamLoop) { IsBackground = true, Name = "FlexEmuStreams" };
            streamThread.Start();
        }

        void StreamLoop()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long nextFft = 0, nextWf = 0, nextMeter = 0, nextPanStatus = 0;
            float[] lastBins = null;
            while (running)
            {
                Thread.Sleep(5);
                var o = Owner;
                if (o == null || o.UdpPort <= 0 || udp == null) { UnhookAudio(); continue; }
                long now = sw.ElapsedMilliseconds;
                var ep = new IPEndPoint(o.Ip, o.UdpPort);
                try
                {
                    {
                        // Geänderte Mitte/Spanne sofort melden – vor den ersten Daten mit der neuen Lage
                        long pc; int ps; PanGeometry(out pc, out ps);
                        if (pc != lastPanCenter || ps != lastPanSpan)
                        {
                            lastPanCenter = pc; lastPanSpan = ps;
                            foreach (var l in PanStatuses()) BroadcastAll("pan", l);
                        }
                    }
                    if (now >= nextFft)
                    {
                        nextFft = now + 1000 / Math.Max(1, panFps);
                        lastBins = BuildBins();
                        if (lastBins != null) SendFft(ep, lastBins);
                    }
                    if (now >= nextWf && lastBins != null)
                    {
                        nextWf = now + Math.Max(20, wfLineMs);
                        SendWaterfall(ep, lastBins);
                    }
                    if (now >= nextMeter)
                    {
                        nextMeter = now + 100;
                        SendMeters(ep);
                    }
                    if (now >= nextPanStatus)
                    {
                        nextPanStatus = now + 200;
                        long c; int sp; PanGeometry(out c, out sp);
                        if (c != lastPanCenter || sp != lastPanSpan)
                        {
                            lastPanCenter = c; lastPanSpan = sp;
                            foreach (var l in PanStatuses()) BroadcastAll("pan", l);
                        }
                    }
                    if (o.RxAudioStream != 0) { HookAudio(); SendAudio(ep, o.RxAudioStream, o.RxOpus); }
                    else UnhookAudio();
                }
                catch { }
            }
            UnhookAudio();
            streamThread = null;
        }

        /// <summary>Spektrum in dBm auf x_pixels Punkte gebracht (Maximum je Punkt), null ohne RTL-SDR.</summary>
        readonly Random noiseRnd = new Random();
        /// <summary>
        /// Ohne SDR (z. B. FT-2000): gleichmäßiges Grundrauschen, damit Maestro/AetherSDR Slice, Frequenzmarke
        /// und Wasserfall (schwarz) normal darstellen.
        /// </summary>
        float[] EmptyBins()
        {
            var r = new float[xPixels];
            for (int i = 0; i < r.Length; i++) r[i] = -127f + (float)noiseRnd.NextDouble() * 2f;
            return r;
        }

        float[] BuildBins()
        {
            long center; int span; PanGeometry(out center, out span);
            if (Pan == null || Pan.Link != LinkState.Connected) return EmptyBins();
            Pan.RequestAux(center, span, 4);
            long c; int sp;
            var spec = Pan.GetAuxSpectrum(out c, out sp);
            if (spec == null || spec.Length == 0 || sp != span) return null;
            int n = xPixels, m = spec.Length;
            var r = new float[n];
            double specLo = c - sp / 2.0, specHz = sp / (double)m;
            double lo = center - span / 2.0, pixHz = span / (double)n;
            float floor = float.MaxValue;
            foreach (var v in spec) if (v < floor) floor = v;
            for (int i = 0; i < n; i++)
            {
                int a = (int)Math.Floor((lo + i * pixHz - specLo) / specHz);
                int b = Math.Max(a + 1, (int)Math.Floor((lo + (i + 1) * pixHz - specLo) / specHz));
                float mx = float.MinValue;
                for (int j = Math.Max(0, a); j < b && j < m; j++) if (spec[j] > mx) mx = spec[j];
                r[i] = (mx == float.MinValue ? floor : mx) + DbmOffset;   // Rand außerhalb der Daten: Rauschboden statt Lücke
            }
            return r;
        }

        readonly Dictionary<uint, int> seqByStream = new Dictionary<uint, int>();
        byte[] Vita(ushort pcc, uint stream, byte[] payload, int payloadLen) { return Vita(pcc, stream, payload, payloadLen, 0); }
        double wfBlackAvg;
        long audioSamples;   // fortlaufender Sample-Zähler (24 kHz) für den Audio-Zeitstempel
        /// <param name="frac">Fraktionaler Zeitstempel (TSF = Sample-Zähler). FlexLib/Maestro sortieren Opus danach –
        /// gleiche Zeitstempel werden als Duplikat verworfen.</param>
        byte[] Vita(ushort pcc, uint stream, byte[] payload, int payloadLen, long frac)
        {
            int total = 28 + payloadLen;
            var b = new byte[total];
            uint words = (uint)((total + 3) / 4);
            int seq;
            lock (seqByStream) { seqByStream.TryGetValue(stream, out seq); seqByStream[stream] = seq + 1; }
            uint ptype = pcc == PCC_IFAUDIO ? 1u : 3u;   // Audio: IF-Daten mit Stream-ID, sonst Extension-Daten
            uint hdr = (ptype << 28) | (1u << 27) | (3u << 22) | (1u << 20) | ((uint)(seq & 15) << 16) | words;
            PutBE(b, 0, hdr);
            PutBE(b, 4, stream);
            PutBE(b, 8, OUI);
            PutBE(b, 12, (ICC << 16) | pcc);
            uint sec = (uint)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            PutBE(b, 16, sec);
            PutBE64(b, 20, frac);
            Buffer.BlockCopy(payload, 0, b, 28, payloadLen);
            return b;
        }

        static void Put16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }

        void SendFft(IPEndPoint ep, float[] dbm)
        {
            int n = dbm.Length, perPkt = 680;
            fftFrame++;
            double rng = Math.Max(1, maxDbm - minDbm);
            for (int start = 0; start < n; start += perPkt)
            {
                int cnt = Math.Min(perPkt, n - start);
                var pl = new byte[12 + cnt * 2];
                Put16(pl, 0, start); Put16(pl, 2, cnt); Put16(pl, 4, 2); Put16(pl, 6, n);
                PutBE(pl, 8, fftFrame);
                for (int i = 0; i < cnt; i++)
                {
                    double y = (maxDbm - dbm[start + i]) / rng * (yPixels - 1);
                    Put16(pl, 12 + i * 2, (int)Math.Max(0, Math.Min(yPixels - 1, y)));
                }
                var pkt = Vita(PCC_FFT, PanId, pl, pl.Length);
                udp.Send(pkt, pkt.Length, ep);
            }
        }

        void SendWaterfall(IPEndPoint ep, float[] dbm)
        {
            long center; int span; PanGeometry(out center, out span);
            int n = dbm.Length;
            double binHz = span / (double)n;
            long lowHz = center - span / 2;
            var pl = new byte[36 + n * 2];
            PutBE64(pl, 0, (long)(lowHz * 1048576.0));
            PutBE64(pl, 8, (long)(binHz * 1048576.0));
            PutBE(pl, 16, (uint)wfLineMs);
            Put16(pl, 20, n); Put16(pl, 22, 1);
            PutBE(pl, 24, ++wfTimecode);
            // Auto-Black: Rauschboden (unteres Quartil) im Rohformat – Maestro/SmartSDR setzen damit den Schwarzwert
            var srt = (float[])dbm.Clone(); Array.Sort(srt);
            double nf = Math.Max(0, Math.Min(250, srt[n / 4] + 220));
            // geglättet, damit die Helligkeit beim Drehen nicht springt
            wfBlackAvg = wfBlackAvg <= 0 ? nf : wfBlackAvg + (nf - wfBlackAvg) * 0.05;
            uint autoBlack = (uint)(wfBlackAvg * 128);
            PutBE(pl, 28, autoBlack);
            Put16(pl, 32, n); Put16(pl, 34, 0);
            for (int i = 0; i < n; i++)
            {
                double inten = Math.Max(0, Math.Min(250, dbm[i] + 220));   // Rauschen ≈ 100 wie beim echten Radio
                Put16(pl, 36 + i * 2, (int)(inten * 128));
            }
            // passt nicht in ein Paket? in Kacheln teilen
            if (pl.Length + 28 <= 1460) { var pkt = Vita(PCC_WF, WfId, pl, pl.Length); udp.Send(pkt, pkt.Length, ep); return; }
            int per = (1460 - 28 - 36) / 2;
            for (int first = 0; first < n; first += per)
            {
                int w = Math.Min(per, n - first);
                var t = new byte[36 + w * 2];
                PutBE64(t, 0, (long)((lowHz + first * binHz) * 1048576.0));
                PutBE64(t, 8, (long)(binHz * 1048576.0));
                PutBE(t, 16, (uint)wfLineMs);
                Put16(t, 20, w); Put16(t, 22, 1);
                PutBE(t, 24, wfTimecode); PutBE(t, 28, autoBlack);
                Put16(t, 32, n); Put16(t, 34, first);
                Buffer.BlockCopy(pl, 36 + first * 2, t, 36, w * 2);
                var pkt = Vita(PCC_WF, WfId, t, t.Length);
                udp.Send(pkt, pkt.Length, ep);
            }
        }

        static void PutBE64(byte[] b, int o, long v) { PutBE(b, o, (uint)(v >> 32)); PutBE(b, o + 4, (uint)v); }

        void SendMeters(IPEndPoint ep)
        {
            var s = cat.State;
            // S-Meter K31: 0..21, S9 = 9 → −73 dBm; darunter 6 dB je S-Stufe, darüber 5 dB je Segment
            double level = s.SMeter <= 9 ? -73 - (9 - s.SMeter) * 6 : -73 + (s.SMeter - 9) * 5;
            double watts = 0;
            if (s.Tx && s.BgTx && s.TxMeter == 0 && s.Bg >= 0) watts = s.Bg * ((Cfg != null && Cfg.MaxPower > 12) ? 10 : 1);
            double fwd = watts > 0.001 ? 10 * Math.Log10(watts * 1000) : 0;
            double swr = s.Swr >= 10 ? s.Swr / 10.0 : 1.0;
            double refl = watts > 0.001 ? 10 * Math.Log10(watts * 1000 * Math.Pow((swr - 1) / (swr + 1), 2) + 1e-9) : 0;
            double alc = s.Tx && s.BgTx && s.TxMeter == 1 && s.Bg >= 0 ? -20 + s.Bg * 3 : -150;
            var vals = new List<KeyValuePair<int, int>>
            {
                new KeyValuePair<int, int>(1, (int)(level * 128)),
                new KeyValuePair<int, int>(2, (int)(fwd * 128)),
                new KeyValuePair<int, int>(3, (int)(Math.Max(0, refl) * 128)),
                new KeyValuePair<int, int>(4, (int)(swr * 128)),
                new KeyValuePair<int, int>(5, (int)(alc * 128)),
                new KeyValuePair<int, int>(6, (int)(micPeakDb * 128)),
                new KeyValuePair<int, int>(7, (int)(micAvgDb * 128)),
                new KeyValuePair<int, int>(9, 35 * 64),
                new KeyValuePair<int, int>(10, (int)(13.8 * 1024)),
            };
            var pl = new byte[vals.Count * 4];
            for (int i = 0; i < vals.Count; i++)
            {
                Put16(pl, i * 4, vals[i].Key);
                int v = Math.Max(short.MinValue, Math.Min(short.MaxValue, vals[i].Value));
                Put16(pl, i * 4 + 2, v);
            }
            var pkt = Vita(PCC_METER, MeterStream, pl, pl.Length);
            udp.Send(pkt, pkt.Length, ep);
        }

        // ---- RX-Audio: Audio-Engine 48 kHz mono 20 ms → Opus 24 kHz stereo 10 ms (wie das Radio)
        void HookAudio()
        {
            if (hubHooked || Hub == null) return;
            try
            {
                rxEnc = OpusEncoder.Create(24000, 2, OpusApplication.OPUS_APPLICATION_AUDIO);
                rxEnc.Bitrate = 64000;
                rxEnc.Complexity = 5;
            }
            catch (Exception ex) { Emit("Opus: " + ex.Message); return; }
            Hub.RxFrame += OnHubFrame;
            hubHooked = true;
        }

        void UnhookAudio()
        {
            if (!hubHooked) return;
            if (Hub != null) Hub.RxFrame -= OnHubFrame;
            hubHooked = false;
            lock (rxAudioQ) rxAudioQ.Clear();
        }

        void OnHubFrame(short[] pcm)
        {
            lock (rxAudioQ) { rxAudioQ.Enqueue(pcm); while (rxAudioQ.Count > 10) rxAudioQ.Dequeue(); }
        }

        readonly byte[] opusBuf = new byte[1500];
        void SendAudio(IPEndPoint ep, uint stream, bool opus)
        {
            while (true)
            {
                short[] pcm;
                lock (rxAudioQ) { if (rxAudioQ.Count == 0) return; pcm = rxAudioQ.Dequeue(); }
                float gain = AudioGain();
                if (!opus)
                {
                    // unkomprimiert: 24 kHz float32 stereo big-endian, 4 Pakete à 120 Stereo-Paare (5 ms)
                    for (int part = 0; part < 4; part++)
                    {
                        var pl = new byte[120 * 8];
                        for (int i = 0; i < 120; i++)
                        {
                            int src = part * 240 + i * 2;
                            float v = Math.Max(-1f, Math.Min(1f, (pcm[src] + pcm[src + 1]) / 65536f * gain));
                            uint raw = BitConverter.ToUInt32(BitConverter.GetBytes(v), 0);
                            PutBE(pl, i * 8, raw); PutBE(pl, i * 8 + 4, raw);
                        }
                        audioSamples += 120;
                        var p2 = Vita(PCC_IFAUDIO, stream, pl, pl.Length, audioSamples);
                        udp.Send(p2, p2.Length, ep);
                    }
                    continue;
                }
                // 960 Samples 48 kHz → 480 Samples 24 kHz → zwei 10-ms-Rahmen zu 240 Stereo-Paaren
                for (int half = 0; half < 2; half++)
                {
                    var st = new short[480];
                    for (int i = 0; i < 240; i++)
                    {
                        int src = half * 480 + i * 2;
                        short v = (short)Math.Max(-32767, Math.Min(32767, (pcm[src] + pcm[src + 1]) / 2 * gain));
                        st[2 * i] = v; st[2 * i + 1] = v;
                    }
                    int n = rxEnc.Encode(st, 0, 240, opusBuf, 0, opusBuf.Length);
                    audioSamples += 240;
                    var pkt = Vita(PCC_OPUS, stream, opusBuf, n, audioSamples);
                    udp.Send(pkt, pkt.Length, ep);
                }
            }
        }
    }
}

namespace K3Control
{
    public partial class FlexEmu
    {
        // ------------------------------------------------------------------ Version der echten Flex-Radios im LAN übernehmen
        /// <summary>Gefundene Radios im LAN: Seriennummer → "Modell Version".</summary>
        public readonly Dictionary<string, string> LanRadios = new Dictionary<string, string>();
        public const string FallbackVersion = "4.3.19.0";
        volatile string detectedVersion;
        UdpClient listenUdp;

        public bool AutoVersion { get { return string.IsNullOrEmpty(Version) || Version.Equals("auto", StringComparison.OrdinalIgnoreCase); } }
        /// <summary>Gemeldete Version: fest eingetragen oder (bei „auto“) die eines echten Flex im LAN.</summary>
        public string EffVersion { get { return AutoVersion ? (detectedVersion ?? FallbackVersion) : Version; } }

        void StartListen()
        {
            try
            {
                var u = new UdpClient();
                if (!FixedIp) u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(BindAddr, 4992));
                listenUdp = u;
                new Thread(ListenLoop) { IsBackground = true, Name = "FlexEmuListen" }.Start();
            }
            catch (Exception ex) { Emit(Lng.T("Discovery-Empfang nicht möglich (Port 4992 belegt?): ") + ex.Message); }
        }

        void ListenLoop()
        {
            var u = listenUdp;
            while (running && u != null)
            {
                try
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    var d = u.Receive(ref from);
                    if (d.Length < 32) continue;
                    string txt = Encoding.ASCII.GetString(d, 28, d.Length - 28).TrimEnd('\0');
                    string serial = Field(txt, "serial"), ver = Field(txt, "version"), model = Field(txt, "model");
                    if (serial == null || ver == null || serial == Serial) continue;
                    bool isNew;
                    lock (LanRadios)
                    {
                        string cur; LanRadios.TryGetValue(serial, out cur);
                        string val = model + " " + ver + " (" + from.Address + ")";
                        isNew = cur != val;
                        LanRadios[serial] = val;
                    }
                    if (detectedVersion == null && AutoVersion)
                    {
                        detectedVersion = ver;
                        Emit(Lng.T("Version von ") + model + " " + serial + Lng.T(" übernommen: ") + ver);
                    }
                    else if (isNew) Emit(Lng.T("Flex im LAN: ") + model + " " + serial + " Version " + ver + " (" + from.Address + ")");
                }
                catch { if (!running) return; Thread.Sleep(200); }
            }
        }

        static string Field(string txt, string key)
        {
            foreach (var t in txt.Split(' '))
                if (t.StartsWith(key + "=")) return t.Substring(key.Length + 1);
            return null;
        }
    }
}
