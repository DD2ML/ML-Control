using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Concentus.Enums;
using Concentus.Structs;

namespace K3Control
{
    /// <summary>
    /// Senden über Flex-Bedien-Clients (Maestro, AetherSDR):
    ///  • xmit 1/0 → PTT (gemeinsame PttControl, wie Browser-Fernbetrieb: CAT/RTS/DTR)
    ///  • remote_audio_tx (Opus 24 kHz stereo per UDP an Port 4991) → Audio-Ausgabe zum K3
    ///  • transmit tune 1/0 → TUNE am K3 mit Tune-Leistung
    ///  • cw key/ptt (TCP und netcw-UDP, 4-fach gesendet, laufende Nummer) → Tastleitung DTR/RTS eines eigenen COM-Ports,
    ///    mit fester Verzögerung nach den Zeitstempeln des Clients wiedergegeben (gleichmäßige Zeichen trotz Netz-Jitter)
    /// Sicherungen: nur der Bedien-Client, Rückfall auf Empfang bei Trennung/fehlendem Ping (3 s)/max. Sendezeit,
    /// Taste nach 5 s gedrückt automatisch los.
    /// </summary>
    public partial class FlexEmu
    {
        public PttControl Ptt;

        UdpClient txUdp;
        Thread txUdpThread, txThread;

        volatile Client xmitClient;      // hält PTT per xmit
        volatile bool tuneOn; int tunePrevPower = -1; DateTime tuneStart;
        volatile float micPeakDb = -150, micAvgDb = -150;

        // ------------------------------------------------------------------ Start/Stop (aus FlexEmu.Start/Stop)
        void StartTx()
        {
            try
            {
                var u = new UdpClient();
                if (!FixedIp) u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(BindAddr, 4991));
                txUdp = u;
                txUdpThread = new Thread(TxUdpLoop) { IsBackground = true, Name = "FlexEmuTxUdp" };
                txUdpThread.Start();
            }
            catch (Exception ex) { Emit(Lng.T("UDP 4991 (Senden vom Client) nicht verfügbar: ") + ex.Message); }
            try { timeBeginPeriod(1); } catch { }
            txThread = new Thread(TxLoop) { IsBackground = true, Name = "FlexEmuTx" };
            txThread.Start();
        }

        void StopTx()
        {
            TxStopAll(null, Lng.T("Flex-Emulation beendet"));
            try { if (txUdp != null) txUdp.Close(); } catch { }
            txUdp = null;
            CwClose();
            try { timeEndPeriod(1); } catch { }
        }

        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        // ------------------------------------------------------------------ Befehle
        bool HandleTx(Client c, string cmd, string lower, string[] p, ref string resp, List<string> after)
        {
            if (lower.StartsWith("xmit "))
            {
                bool on = p.Length > 1 && p[1] == "1";
                if (!on) { TxRelease(c, "xmit 0"); return true; }
                if (c != Owner) { respCode = 0x50001000; resp = "not the transmit client"; return true; }
                if (Ptt == null) { respCode = 0x50001000; resp = "transmit not available"; return true; }
                if (!Ptt.Press(c))
                {
                    respCode = 0x50001000; resp = "transmit not available";
                    Emit(Lng.T("Senden abgelehnt: ") + (Ptt.LastError.Length > 0 ? Ptt.LastError : Lng.T("PTT gehört einem anderen (Browser-Fernbetrieb)")));
                    return true;
                }
                xmitClient = c;
                Emit(Lng.T("Senden EIN durch ") + c.Name);
                return true;
            }
            if (lower.StartsWith("transmit tune ") || lower.StartsWith("transmit t "))
            {
                bool on = p.Length > 2 && p[2] == "1";
                if (on && c != Owner) { respCode = 0x50001000; resp = "not the transmit client"; return true; }
                SetTune(on, on ? Lng.T("TUNE vom Client") : Lng.T("TUNE aus"));
                return true;
            }
            if (lower.StartsWith("cw key ") || lower.StartsWith("cw ptt "))
            {
                if (c == Owner) CwEvent(c, cmd);
                return true;
            }
            if (lower.StartsWith("cw wpm ") || lower.StartsWith("cw speed "))
            {
                // CW-Tempo aus dem Client → K3 (KS) und WinKey; sonst meldet der Status das alte Tempo zurück
                int w;
                if (p.Length > 2 && int.TryParse(p[2], out w) && w >= 5 && w <= 100)
                {
                    cat.SetWpm(Math.Min(w, 60));
                    if (Wk != null && !string.IsNullOrEmpty(Wk.Port)) Wk.SetWpm(Math.Min(w, 60));
                    if (Cfg != null) Cfg.WkWpm = Math.Min(w, 60);
                    after.Add(TransmitStatus().Replace("speed=" + Math.Max(5, cat.State.Wpm), "speed=" + Math.Min(w, 60)));
                }
                return true;
            }
            if (lower.StartsWith("cw break_in "))
            {
                bool on = p.Length > 2 && p[2] == "1";
                if (on != cat.State.Qsk) cat.Switch("SWH10", "QSK");
                return true;
            }
            if (lower.StartsWith("stream create") && lower.Contains("netcw"))
            {
                c.NetCwStream = 0x0B000003 + ((c.Handle & 0xF) << 4);
                resp = "0x" + c.NetCwStream.ToString("X8");
                after.Add("stream 0x" + c.NetCwStream.ToString("X8") + " type=netcw client_handle=0x" + c.Handle.ToString("X8"));
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ PTT / TUNE
        void TxRelease(Client c, string why)
        {
            var x = xmitClient;
            if (x != null && (c == null || c == x))
            {
                xmitClient = null;
                if (Ptt != null && Ptt.OwnedBy(x) && !(cwPttOn && cwPttOwner == x)) { Ptt.Release(why); Emit(Lng.T("Senden AUS (") + why + ")"); }
            }
        }

        /// <summary>Alles abschalten (Trennung, Programmende): PTT, TUNE, CW.</summary>
        void TxStopAll(Client c, string why)
        {
            TxRelease(c, why);
            if (c == null || c == Owner || c == cwOwner) { if (tuneOn) SetTune(false, why); CwAllUp(why); }
        }

        void SetTune(bool on, string why)
        {
            var s = cat.State;
            if (on && !tuneOn)
            {
                if (Ptt != null && Ptt.On && !Ptt.OwnedBy(xmitClient)) { Emit(Lng.T("TUNE abgelehnt: PTT gehört dem Browser-Fernbetrieb")); return; }
                tunePrevPower = s.Power;
                int w = (int)Math.Round(tunePower * Math.Max(1, Cfg != null ? Cfg.MaxPower : 100) / 100.0);
                if (w > 0) cat.SetPower(w);
                cat.Switch("SWH16");
                tuneOn = true; tuneStart = DateTime.UtcNow;
                Emit(Lng.T("TUNE EIN (") + w + " W)");
            }
            else if (!on && tuneOn)
            {
                tuneOn = false;
                cat.ForceRx();
                if (tunePrevPower > 0) cat.SetPower(tunePrevPower);
                Emit(Lng.T("TUNE AUS (") + why + ")");
            }
            BroadcastAll("tx", TransmitStatus());
        }

        /// <summary>Wird bei jeder Zeile eines Clients aufgerufen (Keepalive).</summary>
        void TxSeen(Client c) { c.LastSeen = DateTime.UtcNow; }

        void TxClientGone(Client c) { TxStopAll(c, Lng.T("Client getrennt")); }

        // ------------------------------------------------------------------ Hauptschleife: Keepalive, Watchdogs, CW-Wiedergabe
        void TxLoop()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long nextKeep = 0;
            while (running)
            {
                long now = sw.ElapsedMilliseconds;
                if (now >= nextKeep)
                {
                    nextKeep = now + 250;
                    var x = xmitClient;
                    if (x != null)
                    {
                        if ((DateTime.UtcNow - x.LastSeen).TotalSeconds > 3) TxStopAll(x, Lng.T("keine Pings vom Client"));
                        else if (Ptt != null && !Ptt.Press(x)) { xmitClient = null; Emit(Lng.T("Senden beendet: ") + (Ptt.Reason.Length > 0 ? Ptt.Reason : Ptt.LastError)); }
                    }
                    var o = Owner;
                    if (tuneOn)
                    {
                        int max = Cfg != null && Cfg.PttMaxSec > 0 ? Cfg.PttMaxSec : 180;
                        if (o == null || (DateTime.UtcNow - o.LastSeen).TotalSeconds > 3) SetTune(false, Lng.T("keine Pings vom Client"));
                        else if ((DateTime.UtcNow - tuneStart).TotalSeconds > max) SetTune(false, Lng.T("maximale Sendezeit erreicht"));
                    }
                    if (cwPttOn && o != null && Ptt != null) Ptt.Press(cwPttOwner);
                    if ((cwKeyDown || cwPttOn) && (o == null || (DateTime.UtcNow - o.LastSeen).TotalSeconds > 3)) CwAllUp(Lng.T("keine Pings vom Client"));
                    if (micSeen.ElapsedMilliseconds > 300) { micPeakDb = -150; micAvgDb = -150; }
                }
                CwService();
                Thread.Sleep(1);
            }
        }

        // ------------------------------------------------------------------ UDP vom Client: Mikrofon und netcw
        void TxUdpLoop()
        {
            var u = txUdp;
            var from = new IPEndPoint(IPAddress.Any, 0);
            while (running && u != null)
            {
                byte[] d;
                try { d = u.Receive(ref from); }
                catch { if (!running) break; Thread.Sleep(10); continue; }
                if (d.Length < 28) continue;
                uint stream = BE32(d, 4);
                ushort pcc = (ushort)(BE32(d, 12) & 0xFFFF);
                Client c = null;
                lock (clients) foreach (var k in clients) if (k.IsGui && (k.TxAudioStream == stream || k.NetCwStream == stream)) { c = k; break; }
                if (c == null) continue;
                c.LastSeen = DateTime.UtcNow;
                if (stream == c.NetCwStream && c.NetCwStream != 0)
                {
                    int len = d.Length - 28; while (len > 0 && d[28 + len - 1] == 0) len--;
                    string text = Encoding.ASCII.GetString(d, 28, len).Trim();
                    if (c == Owner && (text.StartsWith("cw key ") || text.StartsWith("cw ptt "))) CwEvent(c, text);
                }
                else if (stream == c.TxAudioStream) MicPacket(c, pcc, d);
            }
        }

        static uint BE32(byte[] b, int o) { return (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]); }

        readonly System.Diagnostics.Stopwatch micSeen = System.Diagnostics.Stopwatch.StartNew();
        void MicPacket(Client c, ushort pcc, byte[] d)
        {
            // 24 kHz stereo → mono → 48 kHz
            short[] mono24;
            if (pcc == PCC_OPUS)
            {
                if (c.MicDec == null) c.MicDec = OpusDecoder.Create(24000, 2);
                var pcm = new short[2 * 960];
                int n;
                try { n = c.MicDec.Decode(d, 28, d.Length - 28, pcm, 0, 960, false); } catch { return; }
                mono24 = new short[n];
                for (int i = 0; i < n; i++) mono24[i] = (short)((pcm[2 * i] + pcm[2 * i + 1]) / 2);
            }
            else if (pcc == PCC_IFAUDIO)
            {
                int n = (d.Length - 28) / 8;
                mono24 = new short[n];
                for (int i = 0; i < n; i++)
                {
                    float l = BitConverter.ToSingle(BitConverter.GetBytes(BE32(d, 28 + i * 8)), 0);
                    mono24[i] = (short)Math.Max(-32767, Math.Min(32767, l * 32767));
                }
            }
            else return;
            // Pegel für die Mikrofon-Anzeige
            int pk = 0; double sum = 0;
            foreach (var v in mono24) { int a = Math.Abs((int)v); if (a > pk) pk = a; sum += (double)v * v; }
            micPeakDb = pk > 0 ? (float)(20 * Math.Log10(pk / 32768.0)) : -150;
            micAvgDb = sum > 0 ? (float)(10 * Math.Log10(sum / mono24.Length / (32768.0 * 32768.0))) : -150;
            micSeen.Restart();
            // nur während der Client sendet zum K3 ausgeben
            var x = xmitClient;
            bool sending = (x == c && Ptt != null && Ptt.OwnedBy(c)) || (cwPttOn && cwPttOwner == c);
            if (!sending || Hub == null) { c.MicAcc.Clear(); return; }
            foreach (var v in mono24)
            {
                short pv = c.MicLast;
                c.MicAcc.Add((short)((pv + v) / 2));
                c.MicAcc.Add(v);
                c.MicLast = v;
            }
            while (c.MicAcc.Count >= AudioHub.Frame)
            {
                var f = c.MicAcc.GetRange(0, AudioHub.Frame).ToArray();
                c.MicAcc.RemoveRange(0, AudioHub.Frame);
                Hub.PlayTx(f, "Flex " + c.Name);
            }
        }

        // ------------------------------------------------------------------ CW
        // Ereignisse kommen mehrfach (4× UDP + 1× TCP) mit laufender Nummer und 16-Bit-ms-Zeitstempel.
        struct CwEdge { public long At; public bool Down; public bool IsPtt; public int Index; }
        readonly List<CwEdge> cwQueue = new List<CwEdge>();
        readonly HashSet<int> cwSeen = new HashSet<int>(); readonly Queue<int> cwSeenOrder = new Queue<int>();
        readonly System.Diagnostics.Stopwatch cwClock = System.Diagnostics.Stopwatch.StartNew();
        long cwBase = long.MinValue; int cwLastT = -1; long cwLastArrival;
        volatile bool cwKeyDown, cwPttOn; Client cwPttOwner; long cwDownSince;
        SerialPort cwPort;

        void CwEvent(Client c, string text)
        {
            var p = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3) return;
            bool isPtt = p[1] == "ptt";
            if (p[2] == "immediate") { if (p.Length > 3) CwApply(p[3] == "1", false, c); return; }
            bool down = p[2] == "1";
            int t = -1, idx = int.MinValue;
            for (int i = 3; i < p.Length; i++)
            {
                if (p[i].StartsWith("time=0x")) int.TryParse(p[i].Substring(7), NumberStyles.HexNumber, null, out t);
                else if (p[i].StartsWith("index=")) int.TryParse(p[i].Substring(6), out idx);
            }
            long now = cwClock.ElapsedMilliseconds;
            lock (cwQueue)
            {
                if (idx != int.MinValue)
                {
                    if (cwSeen.Contains(idx)) return;      // Kopie schon verarbeitet
                    cwSeen.Add(idx); cwSeenOrder.Enqueue(idx);
                    while (cwSeenOrder.Count > 256) cwSeen.Remove(cwSeenOrder.Dequeue());
                }
                int delay = Cfg != null ? Math.Max(0, Math.Min(500, Cfg.FxCwDelay)) : 50;
                long at;
                if (t < 0) at = now + delay;
                else
                {
                    // Uhr des Clients (16 Bit ms) auf unsere abbilden; nach Pause oder Sprung neu verankern
                    long ext;
                    if (cwBase == long.MinValue || cwLastT < 0 || now - cwLastArrival > 3000) { cwBase = now; ext = t; cwBaseT = t; }
                    else
                    {
                        int dt = (t - cwLastT) & 0xFFFF; if (dt > 0x8000) dt -= 0x10000;
                        ext = cwLastExt + dt;
                    }
                    cwLastT = t; cwLastExt = ext;
                    at = cwBase + (ext - cwBaseT) + delay;
                    if (at < now) { cwBase += now - at; at = now; }   // verspätet: Anker nachziehen, damit folgende Zeichen nicht gestaucht werden
                }
                cwLastArrival = now;
                cwQueue.Add(new CwEdge { At = at, Down = down, IsPtt = isPtt, Index = idx });
                cwQueue.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : (a.Index - b.Index));
                if (cwOwner != c) cwOwner = c;
            }
        }
        long cwLastExt, cwBaseT; Client cwOwner;

        void CwService()
        {
            long now = cwClock.ElapsedMilliseconds;
            while (true)
            {
                CwEdge e;
                lock (cwQueue)
                {
                    if (cwQueue.Count == 0 || cwQueue[0].At > now) break;
                    e = cwQueue[0]; cwQueue.RemoveAt(0);
                }
                CwApply(e.Down, e.IsPtt, cwOwner);
            }
            if (cwKeyDown && now - cwDownSince > 5000) { CwKey(false); Emit(Lng.T("CW: Taste länger als 5 s gedrückt – losgelassen")); }
        }

        void CwApply(bool down, bool isPtt, Client c)
        {
            if (isPtt)
            {
                if (down && !cwPttOn)
                {
                    if (Ptt != null && Ptt.Press(c)) { cwPttOn = true; cwPttOwner = c; }
                    else Emit(Lng.T("CW-PTT abgelehnt: ") + (Ptt != null && Ptt.LastError.Length > 0 ? Ptt.LastError : Lng.T("PTT belegt")));
                }
                else if (!down && cwPttOn)
                {
                    cwPttOn = false;
                    if (Ptt != null && Ptt.OwnedBy(cwPttOwner) && xmitClient != cwPttOwner) Ptt.Release(Lng.T("CW-PTT aus"));
                    cwPttOwner = null;
                }
                return;
            }
            CwKey(down);
        }

        void CwKey(bool down)
        {
            if (down == cwKeyDown) return;
            if (cwFake) { cwKeyDown = down; if (down) cwDownSince = cwClock.ElapsedMilliseconds; Emit("CW " + (down ? "▼" : "▲") + " " + cwClock.ElapsedMilliseconds); return; }
            if (down && (cwPort == null || !cwPort.IsOpen) && cwClock.ElapsedMilliseconds < cwRetryAt) return;
            try
            {
                if (cwPort == null || !cwPort.IsOpen)
                {
                    if (!down) { cwKeyDown = false; return; }
                    string port = Cfg != null ? Cfg.FxCwPort : "";
                    if (string.IsNullOrEmpty(port)) { if (!cwWarned) { cwWarned = true; Emit(Lng.T("CW vom Client: kein CW-Port eingestellt (Setup → Flex)")); } return; }
                    cwPort = new SerialPort(port, 9600) { RtsEnable = false, DtrEnable = false, Handshake = Handshake.None };
                    cwPort.Open();
                    Emit(Lng.T("CW-Port ") + port + Lng.T(" geöffnet (") + (Cfg.FxCwLine == 1 ? "RTS" : "DTR") + ")");
                }
                if (Cfg != null && Cfg.FxCwLine == 1) cwPort.RtsEnable = down; else cwPort.DtrEnable = down;
                cwKeyDown = down;
                if (down) cwDownSince = cwClock.ElapsedMilliseconds;
                if (cwTrace) Emit("CW " + (down ? "▼" : "▲") + " " + cwClock.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                cwKeyDown = false;
                Emit(Lng.T("CW-Port: ") + ex.Message + Lng.T(" – neuer Versuch in 5 s"));
                cwRetryAt = cwClock.ElapsedMilliseconds + 5000;
                try { if (cwPort != null) cwPort.Close(); } catch { }
                cwPort = null;
            }
        }
        bool cwWarned; long cwRetryAt;
        static readonly bool cwFake = Environment.GetEnvironmentVariable("K3C_CWFAKE") == "1";
        static readonly bool cwTrace = Environment.GetEnvironmentVariable("K3C_CWTRACE") == "1";

        void CwAllUp(string why)
        {
            lock (cwQueue) cwQueue.Clear();
            if (cwKeyDown) { CwKey(false); Emit(Lng.T("CW: Taste los (") + why + ")"); }
            if (cwPttOn)
            {
                cwPttOn = false;
                if (Ptt != null && Ptt.OwnedBy(cwPttOwner)) Ptt.Release(why);
                cwPttOwner = null;
            }
        }

        void CwClose()
        {
            CwAllUp("Ende");
            try { if (cwPort != null) cwPort.Close(); } catch { }
            cwPort = null;
        }
    }
}
