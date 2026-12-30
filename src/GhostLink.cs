using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Concentus.Enums;
using Concentus.Structs;

namespace K3Control
{
    /// <summary>
    /// GhostLink-2.0-kompatibler Audio-Server (YO3HEX), nachgebaut nach dem Mitschnitt von GhostLink 2.0 BETA.
    /// Zwei TCP-Ports pro Radio:
    ///   TX-Port: der Server sendet dort das RX-Audio (Stream 1) an den Client,
    ///   RX-Port: der Client schickt dort sein Mikrofon-Audio (Stream 2).
    /// Rahmen: [uint32 LE Länge][Stream-ID][Opus-Paket], Opus mono 48 kHz, 20 ms. Kein Handshake.
    /// Pro Port ein Client; ein neuer Client ersetzt den alten (wie im Original).
    /// </summary>
    public class GhostLinkServer
    {
        public const byte StreamServerToClient = 1, StreamClientToServer = 2;
        const int MaxFrame = 65536;

        readonly AudioHub hub;
        public string Instance = "K3s";
        public int TxPort, RxPort, Bitrate = 32000;
        public volatile LinkState Link = LinkState.Stopped;
        public volatile string LastError = "";
        public volatile string TxClient = "", RxClient = "";
        public long FramesOut, FramesIn, Errors;

        TcpListener lTx, lRx;
        Thread tTx, tRx;
        volatile bool run;
        Client cTx, cRx;
        OpusEncoder enc;
        readonly object encLock = new object();

        public GhostLinkServer(AudioHub hub) { this.hub = hub; }

        public override string ToString() { return "GhostLink " + RxClient; }

        // ------------------------------------------------------------------ Ports aus dem Instanznamen (wie GhostLink)
        /// <summary>FNV-1a über die UTF-16-Zeichen, Versatz (h % 100) * 10; „default“/leer = 0.</summary>
        public static int PortOffset(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Trim().Length == 0 || name.ToLowerInvariant() == "default") return 0;
            uint h = 0x811c9dc5;
            foreach (char c in name) { h ^= c; h *= 16777619; }
            return (int)(h % 100) * 10;
        }
        public static int DefaultTxPort(string name) { return 5001 + PortOffset(name); }
        public static int DefaultRxPort(string name) { return 5002 + PortOffset(name); }

        public void Start()
        {
            Stop();
            LastError = "";
            try
            {
                lock (encLock)
                {
                    enc = OpusEncoder.Create(AudioHub.Rate, 1, OpusApplication.OPUS_APPLICATION_AUDIO);
                    enc.Bitrate = Bitrate;
                    enc.Complexity = 5;
                }
                lTx = new TcpListener(IPAddress.Any, TxPort);
                lRx = new TcpListener(IPAddress.Any, RxPort);
                lTx.Start(); lRx.Start();
            }
            catch (SocketException ex)
            {
                LastError = ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                    ? "Port " + TxPort + "/" + RxPort + Lng.T(" belegt – läuft GhostLink.exe mit dieser Instanz noch?")
                    : ex.Message;
                Link = LinkState.Error;
                CloseListeners();
                return;
            }
            catch (Exception ex) { LastError = ex.Message; Link = LinkState.Error; CloseListeners(); return; }
            run = true;
            hub.RxFrame += OnRx;
            tTx = new Thread(() => AcceptLoop(lTx, true)) { IsBackground = true, Name = "GL-TX" };
            tRx = new Thread(() => AcceptLoop(lRx, false)) { IsBackground = true, Name = "GL-RX" };
            tTx.Start(); tRx.Start();
            Link = LinkState.Connecting;   // läuft, noch kein Client
        }

        public void Stop()
        {
            run = false;
            hub.RxFrame -= OnRx;
            CloseListeners();
            var a = cTx; cTx = null; if (a != null) a.Close();
            var b = cRx; cRx = null; if (b != null) b.Close();
            TxClient = RxClient = "";
            Link = LinkState.Stopped;
        }

        void CloseListeners()
        {
            try { if (lTx != null) lTx.Stop(); } catch { }
            try { if (lRx != null) lRx.Stop(); } catch { }
            lTx = lRx = null;
        }

        public bool HasClient { get { return cTx != null || cRx != null; } }

        void AcceptLoop(TcpListener l, bool isTx)
        {
            while (run)
            {
                TcpClient tc;
                try { tc = l.AcceptTcpClient(); }
                catch { if (!run) return; Thread.Sleep(200); continue; }
                tc.NoDelay = true;
                var c = new Client(tc);
                string who = ((IPEndPoint)tc.Client.RemoteEndPoint).Address.ToString();
                if (isTx)
                {
                    var old = cTx; cTx = c; TxClient = who;
                    if (old != null) old.Close();
                    c.StartSender(() => { if (cTx == c) { cTx = null; TxClient = ""; } UpdateLink(); });
                }
                else
                {
                    var old = cRx; cRx = c; RxClient = who;
                    if (old != null) old.Close();
                    var th = new Thread(() => ReceiveLoop(c)) { IsBackground = true, Name = "GL-RX-Client" };
                    th.Start();
                }
                UpdateLink();
            }
        }

        void UpdateLink()
        {
            if (!run) return;
            Link = HasClient ? LinkState.Connected : LinkState.Connecting;
        }

        // RX-Audio → Opus → TX-Port-Client
        readonly byte[] encBuf = new byte[1500];
        void OnRx(short[] pcm)
        {
            var c = cTx;
            if (c == null) return;
            byte[] frame;
            lock (encLock)
            {
                if (enc == null) return;
                int n;
                try { n = enc.Encode(pcm, 0, AudioHub.Frame, encBuf, 0, encBuf.Length); }
                catch { Errors++; return; }
                frame = new byte[5 + n];
                BitConverter.GetBytes((uint)(n + 1)).CopyTo(frame, 0);   // Little Endian auf x86/x64
                frame[4] = StreamServerToClient;
                Buffer.BlockCopy(encBuf, 0, frame, 5, n);
            }
            c.Enqueue(frame);
            FramesOut++;
        }

        // Mikrofon-Audio vom Client → Opus-Decoder → Soundkarte
        void ReceiveLoop(Client c)
        {
            var dec = OpusDecoder.Create(AudioHub.Rate, 1);
            var pcm = new short[AudioHub.Frame * 6];   // bis 120 ms pro Paket
            var buf = new byte[8192];
            var acc = new List<byte>();
            try
            {
                var s = c.Tcp.GetStream();
                while (run && c.Open)
                {
                    int n = s.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    for (int i = 0; i < n; i++) acc.Add(buf[i]);
                    int off = 0;
                    while (acc.Count - off >= 4)
                    {
                        int len = acc[off] | acc[off + 1] << 8 | acc[off + 2] << 16 | acc[off + 3] << 24;
                        if (len < 0 || len > MaxFrame) { acc.Clear(); off = 0; Errors++; break; }   // wie GhostLink: Puffer verwerfen
                        if (acc.Count - off < 4 + len) break;
                        if (len >= 1 && acc[off + 4] == StreamClientToServer && len > 1)
                        {
                            var pkt = acc.GetRange(off + 5, len - 1).ToArray();
                            try
                            {
                                int samples = dec.Decode(pkt, 0, pkt.Length, pcm, 0, pcm.Length, false);
                                for (int p = 0; p + AudioHub.Frame <= samples; p += AudioHub.Frame)
                                {
                                    var f = new short[AudioHub.Frame];
                                    Array.Copy(pcm, p, f, 0, AudioHub.Frame);
                                    hub.PlayTx(f, this);
                                }
                                FramesIn++;
                            }
                            catch { Errors++; }
                        }
                        off += 4 + len;
                    }
                    if (off > 0) acc.RemoveRange(0, Math.Min(off, acc.Count));
                }
            }
            catch { }
            c.Close();
            if (cRx == c) { cRx = null; RxClient = ""; }
            UpdateLink();
        }

        /// <summary>Verbindung mit Sendewarteschlange; staut sich etwas (langsame Leitung), werden alte Rahmen verworfen.</summary>
        class Client
        {
            public readonly TcpClient Tcp;
            public volatile bool Open = true;
            readonly Queue<byte[]> q = new Queue<byte[]>();
            readonly AutoResetEvent ev = new AutoResetEvent(false);
            public Client(TcpClient t) { Tcp = t; }

            public void Enqueue(byte[] f)
            {
                lock (q) { q.Enqueue(f); while (q.Count > 15) q.Dequeue(); }
                ev.Set();
            }

            public void StartSender(Action onClose)
            {
                var th = new Thread(() =>
                {
                    try
                    {
                        var s = Tcp.GetStream();
                        Tcp.Client.ReceiveTimeout = 0;
                        while (Open)
                        {
                            ev.WaitOne(500);
                            while (true)
                            {
                                byte[] f;
                                lock (q) { if (q.Count == 0) break; f = q.Dequeue(); }
                                s.Write(f, 0, f.Length);
                            }
                            // Verbindungsabbruch erkennen (Client schickt auf diesem Port nichts)
                            if (Tcp.Client.Poll(0, SelectMode.SelectRead) && Tcp.Client.Available == 0) break;
                        }
                    }
                    catch { }
                    Close();
                    onClose();
                }) { IsBackground = true, Name = "GL-TX-Client" };
                th.Start();
            }

            public void Close()
            {
                Open = false;
                ev.Set();
                try { Tcp.Close(); } catch { }
            }
        }
    }
}
