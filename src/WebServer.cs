using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// Eingebauter Webserver für die Fernbedienung im Browser (HTTP + WebSocket, ohne Zusatzsoftware).
    /// HTTPS und Benutzer/Passwort übernimmt ein Reverse Proxy davor (z. B. Caddy); ML-Control nimmt nur
    /// Verbindungen aus den erlaubten Adressbereichen an.
    /// Die Oberfläche wird im Programm gezeichnet und als geänderte Bildausschnitte übertragen (PNG, im
    /// Panadapter JPEG); Mausaktionen kommen zurück und werden wie lokale Klicks verarbeitet.
    /// </summary>
    public partial class WebServer
    {
        public int Port = 8080;
        public string Allow = "192.168.0.0/16";
        public int Fps = 8, JpegQuality = 70;
        public volatile LinkState Link = LinkState.Stopped;
        public volatile string LastError = "";

        readonly K3Panel panel;
        readonly K3Cat cat;
        readonly Settings cfg;
        TcpListener listener;
        Thread th;
        volatile bool run;
        readonly List<Session> sessions = new List<Session>();
        Session controller;
        List<IpRange> allowList = new List<IpRange>();
        static byte[] indexHtml;

        public WebServer(K3Panel panel, K3Cat cat, Settings cfg) { this.panel = panel; this.cat = cat; this.cfg = cfg; }

        public int SessionCount { get { lock (sessions) return sessions.Count; } }
        public string Summary
        {
            get
            {
                lock (sessions)
                {
                    var l = new List<string>();
                    foreach (var s in sessions) l.Add(s.Who + (s == controller ? Lng.T(" (bedient)") : Lng.T(" (schaut zu)")));
                    return l.Count == 0 ? Lng.T("keine Browser verbunden") : string.Join(", ", l.ToArray());
                }
            }
        }

        public void Start()
        {
            Stop();
            LastError = "";
            allowList = IpRange.ParseList(Allow);
            try
            {
                listener = new TcpListener(IPAddress.Any, Port);
                listener.Start();
            }
            catch (Exception ex)
            {
                LastError = ex is SocketException && ((SocketException)ex).SocketErrorCode == SocketError.AddressAlreadyInUse ? "Port " + Port + Lng.T(" ist belegt") : ex.Message;
                Link = LinkState.Error;
                return;
            }
            run = true;
            Link = LinkState.Connected;
            StartAudio();
            th = new Thread(AcceptLoop) { IsBackground = true, Name = "Web" };
            th.Start();
        }

        public void Stop()
        {
            run = false;
            StopAudio();
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
            List<Session> all;
            lock (sessions) { all = new List<Session>(sessions); }
            foreach (var s in all) s.Close();
            Link = LinkState.Stopped;
        }

        void AcceptLoop()
        {
            while (run)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch { if (!run) return; Thread.Sleep(100); continue; }
                var t = new Thread(() => Handle(c)) { IsBackground = true, Name = "Web-Client" };
                t.Start();
            }
        }

        // ------------------------------------------------------------------ HTTP
        void Handle(TcpClient c)
        {
            var ep = (IPEndPoint)c.Client.RemoteEndPoint;
            try
            {
                c.NoDelay = true;
                var s = c.GetStream();
                if (!Allowed(ep.Address)) { Reply(s, "403 Forbidden", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(Lng.T("Zugriff von ") + ep.Address + Lng.T(" nicht erlaubt (ML-Control → Setup → Webserver)."))); c.Close(); return; }
                c.ReceiveTimeout = 15000;
                var head = ReadHead(s);
                if (head == null) { c.Close(); return; }
                var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                var req = lines[0].Split(' ');
                string path = req.Length > 1 ? req[1] : "/";
                var hd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    int k = lines[i].IndexOf(':');
                    if (k > 0) hd[lines[i].Substring(0, k).Trim()] = lines[i].Substring(k + 1).Trim();
                }
                string q = path.Contains("?") ? path.Substring(0, path.IndexOf('?')) : path;
                string up;
                if (q == "/ws" && hd.TryGetValue("Upgrade", out up) && up.ToLowerInvariant() == "websocket")
                {
                    string key;
                    if (!hd.TryGetValue("Sec-WebSocket-Key", out key)) { c.Close(); return; }
                    string accept = Convert.ToBase64String(SHA1.Create().ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                    var resp = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n";
                    var b = Encoding.ASCII.GetBytes(resp);
                    s.Write(b, 0, b.Length);
                    string fwd;
                    string who = hd.TryGetValue("X-Forwarded-For", out fwd) && fwd.Length > 0 ? fwd.Split(',')[0].Trim() : ep.Address.ToString();
                    c.ReceiveTimeout = 0;
                    RunSession(new Session(this, c, who));
                    return;
                }
                if (q == "/" || q == "/index.html")
                {
                    Reply(s, "200 OK", "text/html; charset=utf-8", IndexHtml());
                }
                else if (q == "/opus-decoder.js")
                {
                    Reply(s, "200 OK", "application/javascript; charset=utf-8", Resource("opus-decoder.js"));
                }
                else if (q == "/favicon.ico")
                {
                    var ico = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
                    if (ico != null) { var ms = new MemoryStream(); ico.CopyTo(ms); Reply(s, "200 OK", "image/x-icon", ms.ToArray()); }
                    else Reply(s, "404 Not Found", "text/plain", new byte[0]);
                }
                else Reply(s, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(Lng.T("nicht gefunden")));
            }
            catch { }
            try { c.Close(); } catch { }
        }

        static string ReadHead(Stream s)
        {
            var sb = new StringBuilder();
            int b, n = 0;
            while ((b = s.ReadByte()) >= 0)
            {
                sb.Append((char)b);
                if (++n > 16384) return null;
                if (n >= 4 && sb[n - 1] == '\n' && sb[n - 2] == '\r' && sb[n - 3] == '\n' && sb[n - 4] == '\r') return sb.ToString(0, n - 4);
            }
            return null;
        }

        static void Reply(Stream s, string status, string type, byte[] body)
        {
            var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            s.Write(h, 0, h.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        static readonly Dictionary<string, byte[]> resCache = new Dictionary<string, byte[]>();
        static byte[] Resource(string name)
        {
            lock (resCache)
            {
                byte[] b;
                if (resCache.TryGetValue(name, out b)) return b;
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    var ms = new MemoryStream();
                    if (st != null) st.CopyTo(ms);
                    b = ms.ToArray();
                }
                resCache[name] = b;
                return b;
            }
        }

        static byte[] IndexHtml()
        {
            if (indexHtml == null)
            {
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("web.html"))
                {
                    var ms = new MemoryStream();
                    if (st != null) st.CopyTo(ms);
                    indexHtml = ms.ToArray();
                }
            }
            // Sprache der Oberfläche mitgeben (die Seite übersetzt sich selbst)
            return System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(indexHtml).Replace("<html lang=\"de\">", "<html lang=\"" + Lng.Code + "\">"));
        }

        bool Allowed(IPAddress a)
        {
            if (IPAddress.IsLoopback(a)) return true;
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            foreach (var r in allowList) if (r.Contains(a)) return true;
            return false;
        }

        // ------------------------------------------------------------------ Sitzung
        void RunSession(Session s)
        {
            lock (sessions)
            {
                sessions.Add(s);
                if (controller == null) controller = s;
            }
            BroadcastRoles();
            var sender = new Thread(() => FrameLoop(s)) { IsBackground = true, Name = "Web-Frames" };
            sender.Start();
            SendHello(s);
            try
            {
                while (true)
                {
                    int op; byte[] data = s.ReadMessage(out op);
                    if (data == null) break;
                    if (op == 2) OnBinary(s, data);
                    else OnMessage(s, Encoding.UTF8.GetString(data));
                }
            }
            catch { }
            s.Close();
            bool wasCtl;
            lock (sessions)
            {
                sessions.Remove(s);
                wasCtl = controller == s;
                if (wasCtl) controller = null;
            }
            if (wasCtl)
            {
                // Sicherheit: wer bedient hat, ist weg → laufendes Senden beenden, gedrückte Maus loslassen
                ControllerGone(s);
                if (cat.State.Tx) cat.ForceRx();
                Ui(() => panel.RemoteMouse("up", new PointF(-1000, -1000), false, 0));
            }
            BroadcastRoles();
        }

        void BroadcastRoles()
        {
            List<Session> all;
            lock (sessions) all = new List<Session>(sessions);
            foreach (var s in all)
                s.SendText("{\"t\":\"role\",\"control\":" + (s == controller ? "true" : "false") + ",\"clients\":" + all.Count + "}");
        }

        void OnMessage(Session s, string msg)
        {
            var a = msg.Split(' ');
            if (a.Length == 0) return;
            var ci = CultureInfo.InvariantCulture;
            switch (a[0])
            {
                case "view":   // view <w> <h>
                    {
                        int w, h;
                        if (a.Length >= 3 && int.TryParse(a[1], out w) && int.TryParse(a[2], out h))
                        {
                            s.ViewW = Math.Max(200, Math.Min(3000, w));
                            s.ViewH = Math.Max(100, Math.Min(2000, h));
                            s.Reset = true;
                        }
                        return;
                    }
                case "ack": s.Acked = true; return;
                case "take":
                    Session prevCtl;
                    lock (sessions) { prevCtl = controller; controller = s; }
                    if (prevCtl != null && prevCtl != s) ControllerGone(prevCtl);
                    BroadcastRoles();
                    return;
                case "ping": s.SendText("{\"t\":\"pong\",\"v\":\"" + (a.Length > 1 ? a[1] : "") + "\"}"); return;
            }
            if (a[0] == "audio") { s.WantAudio = a.Length > 1 && a[1] == "1"; return; }
            if (s != controller) return;   // nur der Bedienende darf schalten
            if (OnRemoteCommand(s, msg, a)) return;
            switch (a[0])
            {
                case "m":      // m <down|move|up|wheel> <x> <y> <btn> <steps>   (x,y in View-Pixeln)
                    {
                        if (a.Length < 6) return;
                        float x, y; int btn, steps;
                        if (!float.TryParse(a[2], NumberStyles.Float, ci, out x) || !float.TryParse(a[3], NumberStyles.Float, ci, out y)) return;
                        int.TryParse(a[4], out btn); int.TryParse(a[5], out steps);
                        string kind = a[1];
                        int vw = s.ViewW, vh = s.ViewH;
                        Ui(() => panel.RemoteMouse(kind, panel.RemoteToDesign(x, y, vw, vh), btn == 2, steps));
                        return;
                    }
                case "dbl":    // dbl <x> <y> → Frequenzeingabe im Browser
                    {
                        float x, y;
                        if (a.Length < 3 || !float.TryParse(a[1], NumberStyles.Float, ci, out x) || !float.TryParse(a[2], NumberStyles.Float, ci, out y)) return;
                        int vw = s.ViewW, vh = s.ViewH;
                        string vfo = null;
                        Ui(() => { vfo = panel.RemoteVfoAt(panel.RemoteToDesign(x, y, vw, vh)); });
                        if (vfo != null)
                        {
                            long hz = vfo == "A" ? cat.State.FreqA : cat.State.FreqB;
                            s.SendText("{\"t\":\"askfreq\",\"vfo\":\"" + vfo + "\",\"khz\":\"" + (hz / 1000.0).ToString("0.000", ci) + "\"}");
                        }
                        return;
                    }
                case "freq":   // freq <A|B> <Hz>
                    {
                        long hz;
                        if (a.Length < 3 || !long.TryParse(a[2], out hz) || hz < 100000 || hz > 60000000000L) return;
                        if (a[1] == "B") cat.SetFreqB(hz); else cat.SetFreqA(hz);
                        return;
                    }
                case "key":    // key <Up|Down|PageUp|PageDown>
                    {
                        if (a.Length < 2 || cat.Link != LinkState.Connected) return;
                        int st = a[1] == "Up" ? 1 : a[1] == "Down" ? -1 : a[1] == "PageUp" ? 10 : a[1] == "PageDown" ? -10 : 0;
                        if (st != 0) cat.TuneA(st, cfg.Step);
                        return;
                    }
            }
        }

        void Ui(Action a)
        {
            try
            {
                if (panel.IsDisposed) return;
                panel.Invoke(a);
            }
            catch { }
        }

        // ------------------------------------------------------------------ Bildübertragung
        const int Tile = 64;

        void FrameLoop(Session s)
        {
            int[] prev = null; int pw = 0, ph = 0;
            var jpeg = GetEncoder(ImageFormat.Jpeg);
            var png = GetEncoder(ImageFormat.Png);
            DateTime lastSent = DateTime.MinValue;
            while (s.Open && run)
            {
                int interval = 1000 / Math.Max(1, Math.Min(20, Fps));
                Thread.Sleep(Math.Max(5, interval - (int)(DateTime.Now - lastSent).TotalMilliseconds));
                if (!s.Open) break;
                SendStatusIfDue(s);
                if (s.ViewW == 0) continue;
                // Gegendruck: neuer Rahmen erst, wenn der Browser den letzten gezeichnet hat (max. 3 s warten)
                if (!s.Acked && (DateTime.Now - lastSent).TotalMilliseconds < 3000) continue;
                int w = s.ViewW, h = s.ViewH;
                Bitmap bmp = null; RectangleF panPx = RectangleF.Empty;
                Ui(() => { RectangleF pp; bmp = panel.RenderRemote(w, h, out pp); panPx = pp; });
                if (bmp == null) continue;
                try
                {
                    var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    var cur = new int[w * h];
                    System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, cur, 0, cur.Length);
                    bmp.UnlockBits(bd);
                    bool full = s.Reset || prev == null || pw != w || ph != h;
                    s.Reset = false;
                    int tx = (w + Tile - 1) / Tile, ty = (h + Tile - 1) / Tile;
                    var parts = new List<byte[]>();
                    for (int r = 0; r < ty; r++)
                    {
                        int y0 = r * Tile, th = Math.Min(Tile, h - y0);
                        int c = 0;
                        while (c < tx)
                        {
                            if (!full && !TileChanged(cur, prev, w, c * Tile, y0, Math.Min(Tile, w - c * Tile), th)) { c++; continue; }
                            int c0 = c;
                            while (c < tx && (full || TileChanged(cur, prev, w, c * Tile, y0, Math.Min(Tile, w - c * Tile), th))) c++;
                            var rect = new Rectangle(c0 * Tile, y0, Math.Min(w, c * Tile) - c0 * Tile, th);
                            bool photo = !panPx.IsEmpty && panPx.IntersectsWith(rect) && Overlap(panPx, rect) > 0.5f;
                            parts.Add(EncodeRect(bmp, rect, photo ? jpeg : png, photo));
                        }
                    }
                    prev = cur; pw = w; ph = h;
                    if (parts.Count > 0)
                    {
                        foreach (var p in parts) s.SendBinary(p);
                        s.SendBinary(new byte[] { 2 });   // Rahmenende
                        s.Acked = false;
                        lastSent = DateTime.Now;
                    }
                }
                catch { }
                finally { bmp.Dispose(); }
            }
        }

        static float Overlap(RectangleF a, Rectangle b)
        {
            var i = RectangleF.Intersect(a, b);
            return i.Width * i.Height / Math.Max(1f, b.Width * b.Height);
        }

        static bool TileChanged(int[] cur, int[] prev, int w, int x0, int y0, int tw, int th)
        {
            for (int y = y0; y < y0 + th; y++)
            {
                int o = y * w + x0;
                for (int x = 0; x < tw; x++) if (cur[o + x] != prev[o + x]) return true;
            }
            return false;
        }

        byte[] EncodeRect(Bitmap src, Rectangle r, ImageCodecInfo codec, bool photo)
        {
            using (var part = src.Clone(r, PixelFormat.Format24bppRgb))
            using (var ms = new MemoryStream())
            {
                // Kopf: Typ 1, x, y, w, h (je uint16 LE), Format (0 = PNG, 1 = JPEG)
                ms.WriteByte(1);
                foreach (int v in new[] { r.X, r.Y, r.Width, r.Height }) { ms.WriteByte((byte)v); ms.WriteByte((byte)(v >> 8)); }
                ms.WriteByte((byte)(photo ? 1 : 0));
                if (photo)
                {
                    var ep = new EncoderParameters(1);
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Max(20, Math.Min(95, JpegQuality)));
                    part.Save(ms, codec, ep);
                }
                else part.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        static ImageCodecInfo GetEncoder(ImageFormat f)
        {
            foreach (var c in ImageCodecInfo.GetImageEncoders()) if (c.FormatID == f.Guid) return c;
            return null;
        }

        // ------------------------------------------------------------------ WebSocket (RFC 6455, nur was wir brauchen)
        class Session
        {
            readonly WebServer srv;
            readonly TcpClient tcp;
            readonly NetworkStream s;
            readonly object wlock = new object();
            public readonly string Who;
            public override string ToString() { return "Browser " + Who; }
            public volatile bool Open = true, Acked = true, Reset = true;
            public volatile int ViewW, ViewH;

            public Session(WebServer srv, TcpClient tcp, string who) { this.srv = srv; this.tcp = tcp; tcp.SendTimeout = 3000; s = tcp.GetStream(); Who = who; }

            public volatile bool WantAudio;
            public DateTime LastStatus;
            public short MicLast;
            public readonly List<short> MicAcc = new List<short>();

            public byte[] ReadMessage(out int opcode)
            {
                opcode = 1;
                int first = -1;
                var msg = new MemoryStream();
                while (true)
                {
                    int b0 = s.ReadByte(), b1 = s.ReadByte();
                    if (b0 < 0 || b1 < 0) return null;
                    bool fin = (b0 & 0x80) != 0; int op = b0 & 0x0F;
                    bool masked = (b1 & 0x80) != 0; long len = b1 & 0x7F;
                    if (len == 126) len = (ReadByteOrThrow() << 8) | ReadByteOrThrow();
                    else if (len == 127) { len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | (uint)ReadByteOrThrow(); }
                    if (len > 1 << 20) return null;
                    var mask = new byte[4];
                    if (masked) ReadExact(mask, 4);
                    var data = new byte[len];
                    ReadExact(data, (int)len);
                    if (masked) for (int i = 0; i < data.Length; i++) data[i] ^= mask[i & 3];
                    if (op == 8) { Send(8, new byte[0]); return null; }        // Close
                    if (op == 9) { Send(10, data); continue; }               // Ping → Pong
                    if (op == 10) continue;
                    if (op != 0) first = op;
                    msg.Write(data, 0, data.Length);
                    if (fin) { opcode = first < 0 ? 1 : first; return msg.ToArray(); }
                }
            }

            int ReadByteOrThrow() { int b = s.ReadByte(); if (b < 0) throw new IOException(); return b; }
            void ReadExact(byte[] buf, int n) { int o = 0; while (o < n) { int r = s.Read(buf, o, n - o); if (r <= 0) throw new IOException(); o += r; } }

            public void SendText(string t) { Send(1, Encoding.UTF8.GetBytes(t)); }
            public void SendBinary(byte[] b) { Send(2, b); }

            void Send(int op, byte[] data)
            {
                if (!Open) return;
                try
                {
                    lock (wlock)
                    {
                        var h = new MemoryStream();
                        h.WriteByte((byte)(0x80 | op));
                        if (data.Length < 126) h.WriteByte((byte)data.Length);
                        else if (data.Length < 65536) { h.WriteByte(126); h.WriteByte((byte)(data.Length >> 8)); h.WriteByte((byte)data.Length); }
                        else { h.WriteByte(127); for (int i = 7; i >= 0; i--) h.WriteByte((byte)((long)data.Length >> (8 * i))); }
                        var hb = h.ToArray();
                        s.Write(hb, 0, hb.Length);
                        s.Write(data, 0, data.Length);
                    }
                }
                catch { Close(); }
            }

            public void Close()
            {
                Open = false;
                try { tcp.Close(); } catch { }
            }
        }

        // ------------------------------------------------------------------ erlaubte Adressbereiche
        public class IpRange
        {
            uint net, mask;
            public static List<IpRange> ParseList(string s)
            {
                var l = new List<IpRange>();
                foreach (var part in (s ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var r = Parse(part.Trim());
                    if (r != null) l.Add(r);
                }
                return l;
            }
            public static IpRange Parse(string s)
            {
                int bits = 32;
                string ip = s;
                int k = s.IndexOf('/');
                if (k > 0) { ip = s.Substring(0, k); if (!int.TryParse(s.Substring(k + 1), out bits) || bits < 0 || bits > 32) return null; }
                IPAddress a;
                if (!IPAddress.TryParse(ip, out a) || a.AddressFamily != AddressFamily.InterNetwork) return null;
                uint m = bits == 0 ? 0 : 0xFFFFFFFFu << (32 - bits);
                return new IpRange { net = ToUint(a) & m, mask = m };
            }
            static uint ToUint(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
            public bool Contains(IPAddress a)
            {
                if (a.AddressFamily != AddressFamily.InterNetwork) return false;
                return (ToUint(a) & mask) == net;
            }
        }
    }
}
