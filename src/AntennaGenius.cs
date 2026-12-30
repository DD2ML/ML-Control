using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// 4O3A Antenna Genius über die TCP-API (Port 9007).
    /// Befehle: "C&lt;seq&gt;|befehl\r", Antworten: "R&lt;seq&gt;|&lt;hex&gt;|&lt;text&gt;", Status: "S0|&lt;text&gt;".
    /// Nach dem Verbinden sendet das Gerät "V&lt;version&gt; AG".
    /// Abgefragt werden antenna list, band list, port get 1/2; mit "sub port all" kommen Änderungen als Status.
    /// </summary>
    public class AntennaGenius
    {
        public class Antenna { public int Id; public string Name = ""; public ushort TxMask, RxMask; }
        public class Band { public int Id; public string Name = ""; public double StartMHz, StopMHz; }
        public class PortState { public int Band, RxAnt, TxAnt; public bool Auto, Tx, Inhibit; public string Source = ""; public bool Known; }

        public LinkState Link { get; private set; }
        public string LastError { get; private set; }
        public string Version { get; private set; }
        public bool Running { get { return thread != null; } }
        public volatile bool Dirty = true;

        readonly object sync = new object();
        readonly List<Antenna> antennas = new List<Antenna>();
        readonly List<Band> bands = new List<Band>();
        readonly PortState[] ports = { new PortState(), new PortState() };

        Thread thread;
        volatile bool running;
        TcpClient client;
        NetworkStream stream;
        string host; int tcpPort;
        int seq = 1;
        readonly Queue<string> outQ = new Queue<string>();
        DateTime lastPing;

        public AntennaGenius() { Link = LinkState.Stopped; LastError = ""; Version = ""; }

        // ------------------------------------------------------------------ Zugriff (Kopien, thread-sicher)
        public List<Antenna> Antennas { get { lock (sync) return new List<Antenna>(antennas); } }
        public List<Band> Bands { get { lock (sync) return new List<Band>(bands); } }
        public PortState GetPort(int port)
        {
            lock (sync)
            {
                var p = ports[port == 2 ? 1 : 0];
                return new PortState { Band = p.Band, RxAnt = p.RxAnt, TxAnt = p.TxAnt, Auto = p.Auto, Tx = p.Tx, Inhibit = p.Inhibit, Source = p.Source, Known = p.Known };
            }
        }

        public string BandName(int id)
        {
            lock (sync) foreach (var b in bands) if (b.Id == id) return b.Name;
            return id > 0 ? "Band " + id : "–";
        }

        /// <summary>AG-Band zu einer Frequenz (0 = keines).</summary>
        public int BandFor(long hz)
        {
            double mhz = hz / 1e6;
            lock (sync)
                foreach (var b in bands)
                    if (b.Id > 0 && mhz >= b.StartMHz && mhz <= b.StopMHz) return b.Id;
            return 0;
        }

        public bool CanTx(int ant, int band)
        {
            if (band <= 0 || band > 15) return false;
            lock (sync) foreach (var a in antennas) if (a.Id == ant) return ((a.TxMask >> band) & 1) != 0;
            return false;
        }

        public bool CanRx(int ant, int band)
        {
            if (band <= 0 || band > 15) return false;
            lock (sync) foreach (var a in antennas) if (a.Id == ant) return ((a.RxMask >> band) & 1) != 0;
            return false;
        }

        public bool BandsKnown { get { lock (sync) return bands.Count > 0; } }

        // ------------------------------------------------------------------ Befehle
        public void Send(string cmd)
        {
            lock (outQ) outQ.Enqueue(cmd);
        }

        /// <summary>Band (und optional Antennen) an einem Radioport setzen.</summary>
        public void SetPort(int port, int band, int rxAnt, int txAnt, bool setBand)
        {
            var sb = new StringBuilder("port set " + port);
            if (setBand) sb.Append(" auto=0 source=MANUAL band=" + band);
            if (rxAnt >= 0) sb.Append(" rxant=" + rxAnt);
            if (txAnt >= 0) sb.Append(" txant=" + txAnt);
            lock (sync)
            {
                var p = ports[port == 2 ? 1 : 0];
                if (setBand) p.Band = band;
                if (rxAnt >= 0) p.RxAnt = rxAnt;
                if (txAnt >= 0) p.TxAnt = txAnt;
            }
            Send(sb.ToString());
            Dirty = true;
        }

        // ------------------------------------------------------------------ Start/Stop
        public void Start(string host, int port)
        {
            Stop();
            this.host = host; tcpPort = port;
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "AntennaGenius" };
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

        void Write(string cmd)
        {
            string line = "C" + seq + "|" + cmd + "\r\n";
            seq++; if (seq > 255) seq = 1;
            var b = Encoding.ASCII.GetBytes(line);
            stream.Write(b, 0, b.Length);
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
                    var ar = client.BeginConnect(host, tcpPort, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(3000)) throw new TimeoutException(Lng.T("Antenna Genius unter ") + host + ":" + tcpPort + Lng.T(" nicht erreichbar"));
                    client.EndConnect(ar);
                    client.NoDelay = true;
                    stream = client.GetStream();
                    lock (outQ) outQ.Clear();
                    lock (sync) { antennas.Clear(); bands.Clear(); ports[0] = new PortState(); ports[1] = new PortState(); }
                    line.Clear();
                    bool greeted = false;
                    var greetBy = DateTime.Now.AddSeconds(3);
                    lastPing = DateTime.Now;
                    while (running)
                    {
                        // senden
                        if (greeted)
                        {
                            string[] cmds = null;
                            lock (outQ) { if (outQ.Count > 0) { cmds = outQ.ToArray(); outQ.Clear(); } }
                            if (cmds != null) foreach (var c in cmds) Write(c);
                            if ((DateTime.Now - lastPing).TotalSeconds >= 5) { Write("ping"); lastPing = DateTime.Now; }
                        }
                        else if (DateTime.Now > greetBy)
                        {
                            // manche Firmware sendet die Kennung erst nach dem ersten Befehl
                            greeted = true; Init();
                        }
                        // empfangen
                        if (client.Available > 0)
                        {
                            int n = stream.Read(buf, 0, Math.Min(buf.Length, client.Available));
                            if (n <= 0) throw new System.IO.IOException(Lng.T("Verbindung vom Antenna Genius geschlossen"));
                            for (int i = 0; i < n; i++)
                            {
                                char ch = (char)buf[i];
                                if (ch == '\r' || ch == '\n')
                                {
                                    if (line.Length > 0)
                                    {
                                        string l = line.ToString(); line.Clear();
                                        if (!greeted && l.StartsWith("V") && l.Contains("AG"))
                                        {
                                            Version = l.Substring(1).Split(' ')[0];
                                            greeted = true;
                                            Init();
                                        }
                                        else ProcessLine(l);
                                    }
                                }
                                else if (line.Length < 2048) line.Append(ch);
                            }
                        }
                        else
                        {
                            if (client.Client.Poll(0, SelectMode.SelectRead) && client.Available == 0)
                                throw new System.IO.IOException(Lng.T("Verbindung vom Antenna Genius geschlossen"));
                            Thread.Sleep(10);
                        }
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

        void Init()
        {
            Write("antenna list");
            Write("band list");
            Write("port get 1");
            Write("port get 2");
            Write("sub port all");
            Link = LinkState.Connected; LastError = ""; Dirty = true;
        }

        // ------------------------------------------------------------------ Parser
        void ProcessLine(string l)
        {
            if (l.Length < 2) return;
            string body;
            if (l[0] == 'R')
            {
                int p1 = l.IndexOf('|'); int p2 = p1 >= 0 ? l.IndexOf('|', p1 + 1) : -1;
                if (p1 < 0 || p2 < 0) return;
                int code;
                int.TryParse(l.Substring(p1 + 1, p2 - p1 - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code);
                body = l.Substring(p2 + 1);
                if (code != 0) { LastError = Lng.T("AG meldet Fehler 0x") + code.ToString("X") + (body.Length > 0 ? ": " + body : ""); Dirty = true; return; }
            }
            else if (l[0] == 'S')
            {
                int p1 = l.IndexOf('|');
                if (p1 < 0) return;
                body = l.Substring(p1 + 1);
            }
            else return;
            if (body.Length == 0) return;

            if (body.StartsWith("antenna "))
            {
                int id; var kv = KeyValues(body, out id);
                if (id <= 0) return;
                var a = new Antenna { Id = id };
                string v;
                if (kv.TryGetValue("name", out v)) a.Name = v.Replace('_', ' ');
                if (kv.TryGetValue("tx", out v)) a.TxMask = ParseMask(v);
                if (kv.TryGetValue("rx", out v)) a.RxMask = ParseMask(v);
                lock (sync)
                {
                    antennas.RemoveAll(x => x.Id == id);
                    antennas.Add(a);
                    antennas.Sort((x, y) => x.Id.CompareTo(y.Id));
                }
                Dirty = true;
            }
            else if (body.StartsWith("band "))
            {
                int id; var kv = KeyValues(body, out id);
                if (id < 0) return;
                var b = new Band { Id = id };
                string v; double d;
                if (kv.TryGetValue("name", out v)) b.Name = v.Replace('_', ' ');
                if (kv.TryGetValue("freq_start", out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) b.StartMHz = d;
                if (kv.TryGetValue("freq_stop", out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) b.StopMHz = d;
                lock (sync)
                {
                    bands.RemoveAll(x => x.Id == id);
                    bands.Add(b);
                    bands.Sort((x, y) => x.Id.CompareTo(y.Id));
                }
                Dirty = true;
            }
            else if (body.StartsWith("port "))
            {
                int id; var kv = KeyValues(body, out id);
                if (id != 1 && id != 2) return;
                lock (sync)
                {
                    var p = ports[id - 1];
                    string v; int n;
                    if (kv.TryGetValue("band", out v) && int.TryParse(v, out n)) p.Band = n;
                    if (kv.TryGetValue("rxant", out v) && int.TryParse(v, out n)) p.RxAnt = n;
                    if (kv.TryGetValue("txant", out v) && int.TryParse(v, out n)) p.TxAnt = n;
                    if (kv.TryGetValue("auto", out v)) p.Auto = v == "1";
                    if (kv.TryGetValue("tx", out v)) p.Tx = v == "1";
                    if (kv.TryGetValue("inhibit", out v)) p.Inhibit = v == "1";
                    if (kv.TryGetValue("source", out v)) p.Source = v;
                    p.Known = true;
                }
                Dirty = true;
            }
        }

        static ushort ParseMask(string v)
        {
            ushort m;
            return ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out m) ? m : (ushort)0;
        }

        /// <summary>"antenna 3 name=Beam tx=0FFE …" → id=3 und Schlüssel/Werte.</summary>
        static Dictionary<string, string> KeyValues(string body, out int id)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var parts = body.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            id = -1;
            if (parts.Length > 1) int.TryParse(parts[1], out id);
            for (int i = 2; i < parts.Length; i++)
            {
                int e = parts[i].IndexOf('=');
                if (e > 0) d[parts[i].Substring(0, e)] = parts[i].Substring(e + 1);
            }
            return d;
        }

        // ------------------------------------------------------------------ Suche im LAN (UDP 9007)
        public class Found { public string Ip, Name, Serial, Version; public int Port = 9007; public override string ToString() { return Ip + "  –  " + Name + (Serial.Length > 0 ? " (" + Serial + ")" : ""); } }

        /// <summary>Lauscht einige Sekunden auf die UDP-Meldungen "AG ip=… port=… name=…".</summary>
        public static List<Found> Discover(int ms)
        {
            var res = new List<Found>();
            UdpClient u = null;
            try
            {
                u = new UdpClient();
                u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(IPAddress.Any, 9007));
                u.Client.ReceiveTimeout = 300;
                var end = DateTime.Now.AddMilliseconds(ms);
                while (DateTime.Now < end)
                {
                    try
                    {
                        var ep = new IPEndPoint(IPAddress.Any, 0);
                        var data = u.Receive(ref ep);
                        string s = Encoding.ASCII.GetString(data).Trim('\0', ' ', '\r', '\n');
                        if (!s.StartsWith("AG ")) continue;
                        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var p in s.Substring(3).Split(' '))
                        {
                            int e = p.IndexOf('=');
                            if (e > 0) d[p.Substring(0, e)] = p.Substring(e + 1);
                        }
                        string v;
                        var f = new Found
                        {
                            Ip = d.TryGetValue("ip", out v) ? v : ep.Address.ToString(),
                            Name = d.TryGetValue("name", out v) ? v.Replace('_', ' ') : "Antenna Genius",
                            Serial = d.TryGetValue("serial", out v) ? v : "",
                            Version = d.TryGetValue("v", out v) ? v : ""
                        };
                        int port;
                        if (d.TryGetValue("port", out v) && int.TryParse(v, out port)) f.Port = port;
                        if (!res.Exists(x => x.Ip == f.Ip)) res.Add(f);
                    }
                    catch (SocketException) { }
                }
            }
            catch { }
            finally { if (u != null) u.Close(); }
            return res;
        }
    }
}
