using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// Bandumschaltung über eine Denkovi-Relaiskarte (DAEnetIP2) per SNMP v1 – Übernahme der Logik aus dem
    /// Node-RED-Flow „K3S CAT Master“: Bitmaske auf der OID (Relais 1 = 1, Relais 2 = 2, Relais 3 = 4 …),
    /// immer nur ein Relais an, Rücklesen nach dem Schalten und alle 30 s, Watchdog ohne CAT → alle aus.
    /// Zusätzlich: nie während des Sendens umschalten (Wechsel wird nach RX nachgeholt).
    /// </summary>
    public class DenkoviRelay
    {
        // ------------------------------------------------------------------ Einstellungen
        public bool Enabled;
        public string Ip = "192.168.10.160";
        public string Community = "private";
        public string Oid = ".1.3.6.1.4.1.19865.1.2.1.33.0";
        /// <summary>Relais je Band (Index wie BandNames: 160 … 6 m), 0 = kein Relais.</summary>
        public int[] Map = DefaultMap();
        public bool UnassignedOff;
        public int WatchdogSec = 10;

        public static readonly string[] BandNames = { "160m", "80m", "60m", "40m", "30m", "20m", "17m", "15m", "12m", "10m", "6m" };
        public static int[] DefaultMap() { return new[] { 1, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0 }; }

        // ------------------------------------------------------------------ Zustand (für Anzeige)
        /// <summary>Zuletzt gesendetes Relais (0 = alle aus, -1 = noch nichts gesendet).</summary>
        public volatile int Requested = -1;
        /// <summary>Zurückgelesenes Relais (0 = alle aus, -1 = mehrere an, -2 = unbekannt).</summary>
        public volatile int Active = -2;
        public volatile string LastError = "";
        public volatile string BandText = "";
        public volatile bool WatchdogOff;
        /// <summary>Wechsel wartet auf das Ende des Sendens.</summary>
        public volatile bool PendingTx;
        /// <summary>Während das Setup offen ist (Testknöpfe), nicht selbst schalten.</summary>
        public volatile bool Paused;
        public volatile bool Dirty;

        int candBand = -2; DateTime candSince; int band = -2;
        DateTime nextPoll, lastSet;
        readonly object qLock = new object();
        readonly Queue<Action> q = new Queue<Action>();
        Thread worker; volatile bool running;

        public void Start()
        {
            Stop();
            if (!Enabled) return;
            Requested = -1; Active = -2; LastError = ""; WatchdogOff = false; PendingTx = false;
            band = -2; candBand = -2; nextPoll = DateTime.Now.AddMilliseconds(500);
            running = true;
            worker = new Thread(Work) { IsBackground = true, Name = "Denkovi" };
            worker.Start();
            Dirty = true;
        }

        public void Stop()
        {
            running = false;
            lock (qLock) Monitor.PulseAll(qLock);
            if (worker != null) { worker.Join(500); worker = null; }
            lock (qLock) q.Clear();
        }

        /// <summary>Beim Beenden: alle Relais aus (synchron, kurz).</summary>
        public void AllOffNow()
        {
            if (!Enabled) return;
            Stop();
            try { Snmp(true, 0, 800); } catch { }
        }

        void Enqueue(Action a) { lock (qLock) { q.Enqueue(a); Monitor.Pulse(qLock); } }

        void Work()
        {
            while (running)
            {
                Action a = null;
                lock (qLock)
                {
                    if (q.Count == 0) Monitor.Wait(qLock, 250);
                    if (q.Count > 0) a = q.Dequeue();
                }
                if (a != null) try { a(); } catch (Exception ex) { LastError = ex.Message; Dirty = true; }
            }
        }

        /// <summary>Band aus der Frequenz (Amateurbandgrenzen); -1 = außerhalb.</summary>
        public static int BandOf(long hz)
        {
            double m = hz / 1e6;
            if (m >= 1.8 && m <= 2.0) return 0;
            if (m >= 3.5 && m <= 4.0) return 1;
            if (m >= 5.25 && m <= 5.45) return 2;
            if (m >= 7.0 && m <= 7.3) return 3;
            if (m >= 10.1 && m <= 10.15) return 4;
            if (m >= 14.0 && m <= 14.35) return 5;
            if (m >= 18.068 && m <= 18.168) return 6;
            if (m >= 21.0 && m <= 21.45) return 7;
            if (m >= 24.89 && m <= 24.99) return 8;
            if (m >= 28.0 && m <= 29.7) return 9;
            if (m >= 50.0 && m <= 54.0) return 10;
            return -1;
        }

        /// <summary>Takt aus der Oberfläche (alle 40 ms).</summary>
        public void Tick(long freq, bool tx, bool catAlive, double catSilentSec)
        {
            if (!Enabled || !running || Paused) return;
            var now = DateTime.Now;

            // Watchdog: zu lange keine CAT-Antwort → alle Relais aus (einmal)
            if (!catAlive && catSilentSec >= WatchdogSec)
            {
                if (!WatchdogOff) { WatchdogOff = true; band = -2; candBand = -2; Set(0); Dirty = true; }
                Poll(now);
                return;
            }
            if (catAlive && WatchdogOff) { WatchdogOff = false; Dirty = true; }

            // Band erst übernehmen, wenn es ~250 ms stabil gelesen wurde (entspricht zweifacher Bestätigung)
            int b = catAlive && freq > 0 ? BandOf(freq) : band;
            if (b != candBand) { candBand = b; candSince = now; }
            if (catAlive && (now - candSince).TotalMilliseconds >= 250 && candBand != band) { band = candBand; Dirty = true; }

            int target = Requested;
            if (band >= 0 && band < Map.Length && Map[band] > 0) target = Map[band];
            else if (band != -2 && UnassignedOff) target = 0;           // Band ohne Relais (WARC, 6 m, außerhalb)
            BandText = band >= 0 ? BandNames[band] : band == -1 ? Lng.P("außerhalb", "out of band") : "";

            bool need = target >= 0 && (target != Requested || (Active != -2 && Active != target && (now - lastSet).TotalSeconds > 3));
            if (need)
            {
                if (tx) { if (!PendingTx) { PendingTx = true; Dirty = true; } }   // nie während Senden schalten
                else { PendingTx = false; Set(target); }
            }
            else if (PendingTx) { PendingTx = false; Dirty = true; }
            Poll(now);
        }

        void Set(int relay)
        {
            Requested = relay; lastSet = DateTime.Now;
            nextPoll = DateTime.Now.AddMilliseconds(300);
            Dirty = true;
            Enqueue(() => { Snmp(true, relay, 1500); });
        }

        void Poll(DateTime now)
        {
            if (now < nextPoll) return;
            nextPoll = now.AddSeconds(30);
            Enqueue(() => { Snmp(false, 0, 1500); });
        }

        /// <summary>SNMP-SET (Relais setzen) oder GET (zurücklesen); Ergebnis in Active/LastError.</summary>
        int Snmp(bool set, int relay, int timeoutMs)
        {
            try
            {
                int value = relay <= 0 ? 0 : 1 << (relay - 1);
                int v = SnmpV1.Request(Ip, Community, Oid, set ? (int?)value : null, timeoutMs);
                int a = 0;
                for (int r = 1; r <= 8; r++)
                    if ((v & (1 << (r - 1))) != 0) { if (a == 0) a = r; else { a = -1; break; } }
                Active = a; LastError = "";
                Dirty = true;
                return a;
            }
            catch (Exception ex)
            {
                Active = -2; LastError = ex.Message; Dirty = true;
                return -2;
            }
        }

        // ------------------------------------------------------------------ Testfunktionen (Setup)
        /// <summary>Einmalige Abfrage/Schaltung mit gegebenen Parametern (Setup-Knöpfe).</summary>
        public static string Test(string ip, string community, string oid, int? relay)
        {
            try
            {
                int? val = relay.HasValue ? (int?)(relay.Value <= 0 ? 0 : 1 << (relay.Value - 1)) : null;
                int v = SnmpV1.Request(ip, community, oid, val, 1500);
                var on = new List<string>();
                for (int r = 1; r <= 8; r++) if ((v & (1 << (r - 1))) != 0) on.Add("R" + r);
                if (on.Count == 0) return Lng.P("Alle Relais aus", "All relays off");
                if (on.Count > 1) return Lng.P("FEHLER: mehrere Relais an (", "ERROR: several relays on (") + string.Join(", ", on) + ")";
                return on[0] + Lng.P(" aktiv", " active");
            }
            catch (Exception ex) { return Lng.P("Fehler: ", "Error: ") + ex.Message; }
        }
    }

    /// <summary>Minimales SNMP v1 (GET/SET eines INTEGER-Werts) über UDP 161 – ohne externe Bibliothek.</summary>
    public static class SnmpV1
    {
        static int reqId = new Random().Next(1, 100000);

        /// <summary>GET (setValue null) oder SET; liefert den INTEGER-Wert aus der Antwort.</summary>
        public static int Request(string host, string community, string oid, int? setValue, int timeoutMs)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(host.Trim(), out ip))
            {
                var all = Dns.GetHostAddresses(host.Trim());
                ip = Array.Find(all, a => a.AddressFamily == AddressFamily.InterNetwork);
                if (ip == null) throw new Exception(Lng.P("Adresse nicht gefunden: ", "Address not found: ") + host);
            }
            int id = Interlocked.Increment(ref reqId);
            byte[] pkt = Build(community, oid, setValue, id);
            using (var u = new UdpClient(AddressFamily.InterNetwork))
            {
                u.Client.ReceiveTimeout = timeoutMs;
                var ep = new IPEndPoint(ip, 161);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    u.Send(pkt, pkt.Length, ep);
                    try
                    {
                        var deadline = DateTime.Now.AddMilliseconds(timeoutMs);
                        while (DateTime.Now < deadline)
                        {
                            var from = new IPEndPoint(IPAddress.Any, 0);
                            byte[] r = u.Receive(ref from);
                            int rid, err; int? val;
                            if (!Parse(r, out rid, out err, out val) || rid != id) continue;
                            if (err != 0) throw new Exception("SNMP error-status " + err + (err == 2 ? " (noSuchName – OID prüfen)" : err == 3 ? " (badValue)" : err == 5 ? " (genErr)" : ""));
                            if (!val.HasValue) throw new Exception(Lng.P("Antwort ohne Zahlenwert", "Response without integer value"));
                            return val.Value;
                        }
                    }
                    catch (SocketException) { }
                }
            }
            throw new Exception(Lng.P("Keine Antwort von ", "No response from ") + host + Lng.P(" (IP, Community, Netzwerk prüfen)", " (check IP, community, network)"));
        }

        // ---------- BER-Kodierung
        static byte[] Tlv(byte tag, byte[] content)
        {
            var o = new List<byte> { tag };
            int n = content.Length;
            if (n < 128) o.Add((byte)n);
            else if (n < 256) { o.Add(0x81); o.Add((byte)n); }
            else { o.Add(0x82); o.Add((byte)(n >> 8)); o.Add((byte)n); }
            o.AddRange(content);
            return o.ToArray();
        }

        static byte[] Int(int v)
        {
            var b = new List<byte>();
            long x = v;
            do { b.Insert(0, (byte)(x & 0xFF)); x >>= 8; } while (x != 0 && x != -1);
            if (v >= 0 && (b[0] & 0x80) != 0) b.Insert(0, 0);
            if (v < 0 && (b[0] & 0x80) == 0) b.Insert(0, 0xFF);
            return Tlv(0x02, b.ToArray());
        }

        static byte[] OidBytes(string oid)
        {
            var parts = oid.Trim().TrimStart('.').Split('.');
            if (parts.Length < 2) throw new Exception("OID?");
            var b = new List<byte> { (byte)(int.Parse(parts[0]) * 40 + int.Parse(parts[1])) };
            for (int i = 2; i < parts.Length; i++)
            {
                uint v = uint.Parse(parts[i]);
                var tmp = new List<byte> { (byte)(v & 0x7F) };
                v >>= 7;
                while (v > 0) { tmp.Insert(0, (byte)(0x80 | (v & 0x7F))); v >>= 7; }
                b.AddRange(tmp);
            }
            return Tlv(0x06, b.ToArray());
        }

        static byte[] Cat(params byte[][] a)
        {
            var o = new List<byte>();
            foreach (var x in a) o.AddRange(x);
            return o.ToArray();
        }

        static byte[] Build(string community, string oid, int? setValue, int id)
        {
            byte[] value = setValue.HasValue ? Int(setValue.Value) : new byte[] { 0x05, 0x00 };
            byte[] vb = Tlv(0x30, Cat(OidBytes(oid), value));
            byte[] vbl = Tlv(0x30, vb);
            byte[] pdu = Tlv(setValue.HasValue ? (byte)0xA3 : (byte)0xA0, Cat(Int(id), Int(0), Int(0), vbl));
            return Tlv(0x30, Cat(Int(0), Tlv(0x04, System.Text.Encoding.ASCII.GetBytes(community)), pdu));
        }

        // ---------- BER-Auswertung (nur was gebraucht wird)
        static bool Read(byte[] d, ref int p, out byte tag, out int start, out int len)
        {
            tag = 0; start = 0; len = 0;
            if (p + 2 > d.Length) return false;
            tag = d[p++];
            int l = d[p++];
            if ((l & 0x80) != 0)
            {
                int n = l & 0x7F; l = 0;
                for (int i = 0; i < n; i++) { if (p >= d.Length) return false; l = (l << 8) | d[p++]; }
            }
            start = p; len = l;
            return p + l <= d.Length;
        }

        static int ReadInt(byte[] d, int s, int l)
        {
            long v = (d[s] & 0x80) != 0 ? -1 : 0;
            for (int i = 0; i < l; i++) v = (v << 8) | d[s + i];
            return (int)v;
        }

        static bool Parse(byte[] d, out int id, out int err, out int? val)
        {
            id = 0; err = 0; val = null;
            int p = 0; byte t; int s, l;
            if (!Read(d, ref p, out t, out s, out l) || t != 0x30) return false;      // Message
            p = s;
            if (!Read(d, ref p, out t, out s, out l) || t != 0x02) return false; p = s + l;   // version
            if (!Read(d, ref p, out t, out s, out l) || t != 0x04) return false; p = s + l;   // community
            if (!Read(d, ref p, out t, out s, out l) || t != 0xA2) return false;      // GetResponse
            p = s;
            if (!Read(d, ref p, out t, out s, out l) || t != 0x02) return false; id = ReadInt(d, s, l); p = s + l;
            if (!Read(d, ref p, out t, out s, out l) || t != 0x02) return false; err = ReadInt(d, s, l); p = s + l;
            if (!Read(d, ref p, out t, out s, out l) || t != 0x02) return false; p = s + l;   // error-index
            if (!Read(d, ref p, out t, out s, out l) || t != 0x30) return false; p = s;       // varbind list
            if (!Read(d, ref p, out t, out s, out l) || t != 0x30) return false; p = s;       // varbind
            if (!Read(d, ref p, out t, out s, out l) || t != 0x06) return false; p = s + l;   // OID
            if (!Read(d, ref p, out t, out s, out l)) return true;
            if (t == 0x02 || t == 0x41 || t == 0x42) val = ReadInt(d, s, l) & (t == 0x02 ? -1 : int.MaxValue);   // INTEGER, Counter32, Gauge32
            return true;
        }
    }
}
