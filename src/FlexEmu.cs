using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// Emuliert ein FlexRadio so weit, dass sich Zubehör wie der Power Genius XL im Flex-Modus anmelden kann:
    ///  • Discovery: VITA-49-Broadcast auf UDP 4992 (Text "discovery_protocol_version=… model=… serial=… ip=… port=4992 …")
    ///  • API: TCP 4992, "V…"/"H…" beim Verbinden, Befehle "C&lt;n&gt;|…", Antworten "R&lt;n&gt;|0|…", Status "S&lt;h&gt;|…"
    ///  • Der K3 erscheint als Slice 0 (bei SPLIT zusätzlich Slice 1 als TX), Senden als Interlock-Zustand.
    /// Schritt 1: Alles, was Clients schicken, wird mitgeschnitten (Logdatei + Monitor), um das Verhalten anzupassen.
    /// </summary>
    public partial class FlexEmu
    {
        readonly K3Cat cat;
        /// <summary>Echtes Flex-Format: vier Blöcke à 4 Ziffern (z. B. 3523-1104-6402-6630). Maestro prüft das.</summary>
        public static bool ValidSerial(string s)
        {
            return s != null && System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{4}-\d{4}-\d{4}-\d{4}$");
        }
        /// <summary>Gültige Seriennummer passend zum Modell (dritter Block = Modellnummer).</summary>
        public static string MakeSerial(string model)
        {
            var m = System.Text.RegularExpressions.Regex.Match(model ?? "", @"\d{4}");
            return "2450-1213-" + (m.Success ? m.Value : "6600") + "-0301";
        }
        public static string FixSerial(string serial, string model) { return ValidSerial(serial) ? serial : MakeSerial(model); }

        public string Nickname = "K3-Control", Serial = "2450-1213-6600-0301", Model = "FLEX-6600", Version = "4.1.5.39794", Callsign = "DD2ML";
        public string BindIp = "";          // leer = automatisch
        public LinkState Link { get; private set; }
        public string LastError { get; private set; }
        public string LogPath { get; private set; }
        public event Action<string> Log;

        TcpListener listener;
        UdpClient udp;
        Thread acceptThread, bcastThread, pushThread;
        volatile bool running;
        readonly List<Client> clients = new List<Client>();
        readonly object logLock = new object();
        StreamWriter logFile;
        int nextAmp = 0x40000001, nextMeter = 49, nextInterlock = 1;
        readonly Random rnd = new Random();
        IPAddress ip;
        // virtueller SmartSDR-GUI-Client, dem die Slices gehören (wie bei einem echten Flex mit laufendem SmartSDR)
        public const uint GuiHandle = 0x2C3D4E5F;
        static string GuiH { get { return "0x" + GuiHandle.ToString("X8"); } }

        class Client
        {
            public TcpClient Tcp;
            public NetworkStream Stream;
            public uint Handle;
            public string Name;
            public readonly object WriteLock = new object();
            public readonly HashSet<string> Subs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public string Program = "";
            // Bedien-Client (AetherSDR, Maestro, SmartSDR)
            public bool IsGui;
            public string Uuid = "", Station = "";
            public int UdpPort;
            public IPAddress Ip;
            public uint RxAudioStream, TxAudioStream;
            public override string ToString() { return Lng.T("Flex-Client ") + Name; }
            public DateTime LastSeen = DateTime.UtcNow;
            public uint NetCwStream;
            public Concentus.Structs.OpusDecoder MicDec;
            public readonly List<short> MicAcc = new List<short>();
            public short MicLast;
            public bool RxOpus = true;          // false: unkomprimiert float32 (PCC 0x03E3), wie Maestro/SmartSDR im LAN
        }

        // gemeldete Objekte (vom Client angelegt)
        readonly Dictionary<string, string> amplifiers = new Dictionary<string, string>();

        public FlexEmu(K3Cat cat) { this.cat = cat; Link = LinkState.Stopped; LastError = ""; }

        public int ClientCount { get { lock (clients) return clients.Count; } }

        public string ClientSummary
        {
            get
            {
                lock (clients)
                {
                    var l = new List<string>();
                    foreach (var c in clients) l.Add(c.Program.Length > 0 ? c.Program + "@" + c.Name : c.Name);
                    return string.Join(", ", l.ToArray());
                }
            }
        }

        // ------------------------------------------------------------------ Netzwerk
        public static List<IPAddress> LocalIPv4()
        {
            var res = new List<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address)) res.Add(ua.Address);
                }
            }
            catch { }
            return res;
        }

        static IPAddress MaskFor(IPAddress a)
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.Equals(a) && ua.IPv4Mask != null) return ua.IPv4Mask;
            }
            catch { }
            return IPAddress.Parse("255.255.255.0");
        }

        /// <summary>true = IP fest eingetragen → nur auf dieser Adresse lauschen (zweite Instanz möglich).</summary>
        bool FixedIp { get { IPAddress a; return !string.IsNullOrEmpty(BindIp) && IPAddress.TryParse(BindIp, out a); } }
        /// <summary>Adresse für TCP 4992 und UDP 4992/4991: feste IP oder alle Adressen (z. B. auch VPN).</summary>
        IPAddress BindAddr { get { return FixedIp ? ip : IPAddress.Any; } }

        IPAddress PickIp()
        {
            IPAddress a;
            if (!string.IsNullOrEmpty(BindIp) && IPAddress.TryParse(BindIp, out a)) return a;
            var all = LocalIPv4();
            foreach (var x in all) if (x.ToString().StartsWith("192.168.10.")) return x;
            return all.Count > 0 ? all[0] : IPAddress.Loopback;
        }

        // ------------------------------------------------------------------ Start/Stop
        public void Start()
        {
            Stop();
            ip = PickIp();
            try
            {
                listener = new TcpListener(BindAddr, 4992);
                listener.ExclusiveAddressUse = false;
                listener.Start();
            }
            catch (Exception ex)
            {
                Link = LinkState.Error;
                LastError = Lng.T("TCP-Port 4992 auf ") + (FixedIp ? ip.ToString() : Lng.T("allen Adressen")) +
                    Lng.T(" belegt – läuft eine weitere ML-Control-Instanz oder SmartSDR-Software? Jede Instanz braucht eine eigene IP (Setup → Flex-Emulation → Netzwerk): ") + ex.Message;
                listener = null; return;
            }
            try
            {
                udp = new UdpClient(new IPEndPoint(ip, 0));
                udp.EnableBroadcast = true;
            }
            catch (Exception ex) { LastError = "UDP: " + ex.Message; }
            try
            {
                string dir = Settings.Dir;
                Directory.CreateDirectory(dir);
                LogPath = Path.Combine(dir, "flexemu_" + (Settings.Profile.Length > 0 ? Settings.Profile + "_" : "") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");
                logFile = new StreamWriter(LogPath, false, Encoding.UTF8) { AutoFlush = true };
            }
            catch { logFile = null; }
            running = true;
            Link = LinkState.Connected; if (LastError.StartsWith("UDP") == false) LastError = "";
            Emit(Lng.T("Flex-Emulation gestartet: ") + Model + " „" + Nickname + "“ S/N " + Serial + Lng.T(" auf ") + ip + Lng.T(", Version ") + EffVersion);
            acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "FlexEmuAccept" }; acceptThread.Start();
            bcastThread = new Thread(BroadcastLoop) { IsBackground = true, Name = "FlexEmuDiscovery" }; bcastThread.Start();
            StartListen();
            pushThread = new Thread(PushLoop) { IsBackground = true, Name = "FlexEmuPush" }; pushThread.Start();
            StartTx();
        }

        public void Stop()
        {
            if (running) StopTx();
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
            try { if (udp != null) udp.Close(); } catch { }
            udp = null;
            try { if (listenUdp != null) listenUdp.Close(); } catch { }
            listenUdp = null;
            lock (clients) { foreach (var c in clients) { try { c.Tcp.Close(); } catch { } } clients.Clear(); }
            foreach (var t in new[] { acceptThread, bcastThread, pushThread }) if (t != null) t.Join(1000);
            acceptThread = bcastThread = pushThread = null;
            lock (logLock) { if (logFile != null) { try { logFile.Dispose(); } catch { } logFile = null; } }
            Link = LinkState.Stopped;
        }

        void Emit(string s)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff ") + s;
            lock (logLock) { if (logFile != null) { try { logFile.WriteLine(line); } catch { } } }
            var h = Log; if (h != null) { try { h(line); } catch { } }
        }

        // ------------------------------------------------------------------ Discovery (VITA-49)
        byte[] DiscoveryPacket()
        {
            int n = ClientCount;
            var inv = CultureInfo.InvariantCulture;
            string payload =
                "discovery_protocol_version=3.0.0.2 model=" + Model + " serial=" + Serial + " version=" + EffVersion +
                " nickname=" + Nickname + " callsign=" + Callsign + " ip=" + ip + " port=4992 status=Available" +
                " inuse_ip= inuse_host= max_licensed_version=v4 radio_license_id=00-1C-2D-00-00-00 requires_additional_license=0" +
                " fpc_mac= wan_connected=0 licensed_clients=2 available_clients=" + Math.Max(0, 2 - n).ToString(inv) +
                " max_panadapters=4 available_panadapters=4 max_slices=4 available_slices=4" +
                " gui_client_ips=" + ip + " gui_client_hosts=K3-Control gui_client_programs=SmartSDR-Win gui_client_stations=" + Nickname + " gui_client_handles=" + GuiH +
                " min_software_version=3.0.0.0 turf_region=EU";
            var pb = Encoding.ASCII.GetBytes(payload);
            int padded = (pb.Length + 3) & ~3;
            var pkt = new byte[28 + padded];
            uint words = (uint)(pkt.Length / 4);
            uint hdr = (3u << 28) | (1u << 27) | (3u << 22) | (1u << 20) | ((uint)(pktCount & 15) << 16) | words;
            pktCount++;
            PutBE(pkt, 0, hdr);
            PutBE(pkt, 4, 0x00000800);      // Stream-ID Discovery
            PutBE(pkt, 8, 0x00001C2D);      // OUI FlexRadio
            PutBE(pkt, 12, 0x534CFFFF);     // Information Class 0x534C, Packet Class 0xFFFF (Discovery)
            Array.Copy(pb, 0, pkt, 28, pb.Length);
            return pkt;
        }
        int pktCount;

        static void PutBE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        void BroadcastLoop()
        {
            while (running)
            {
                try
                {
                    var u = udp;
                    if (u != null)
                    {
                        var pkt = DiscoveryPacket();
                        var a = ip.GetAddressBytes(); var m = MaskFor(ip).GetAddressBytes();
                        var bc = new byte[4]; for (int i = 0; i < 4; i++) bc[i] = (byte)(a[i] | ~m[i]);
                        u.Send(pkt, pkt.Length, new IPEndPoint(new IPAddress(bc), 4992));
                        u.Send(pkt, pkt.Length, new IPEndPoint(IPAddress.Broadcast, 4992));
                    }
                }
                catch { }
                for (int t = 0; t < 1000 && running; t += 50) Thread.Sleep(50);
            }
        }

        // ------------------------------------------------------------------ API
        void AcceptLoop()
        {
            while (running)
            {
                try
                {
                    var tcp = listener.AcceptTcpClient();
                    tcp.NoDelay = true;
                    var rep = (IPEndPoint)tcp.Client.RemoteEndPoint;
                    var c = new Client { Tcp = tcp, Stream = tcp.GetStream(), Handle = (uint)rnd.Next(0x10000000, 0x7FFFFFFF), Name = rep.Address.ToString(), Ip = rep.Address };
                    new Thread(() => ClientLoop(c)) { IsBackground = true, Name = "FlexEmuClient" }.Start();
                }
                catch { if (!running) return; Thread.Sleep(200); }
            }
        }

        void Send(Client c, string line)
        {
            var b = Encoding.ASCII.GetBytes(line + "\n");
            try { lock (c.WriteLock) c.Stream.Write(b, 0, b.Length); }
            catch { try { c.Tcp.Close(); } catch { } }
            Emit(c.Name + " ← " + line);
        }

        void Status(Client c, string body) { Send(c, "S" + OwnerHandle.ToString("X8") + "|" + body); }

        void BroadcastStatus(string topic, string body)
        {
            Client[] list; lock (clients) list = clients.ToArray();
            foreach (var c in list)
            {
                bool sub;
                lock (c.Subs) sub = c.Subs.Contains(topic + " all") || c.Subs.Contains(topic);
                if (sub) Status(c, body);
            }
        }

        void ClientLoop(Client c)
        {
            lock (clients) clients.Add(c);
            Emit(Lng.T("verbunden: ") + c.Name + " (Handle 0x" + c.Handle.ToString("X8") + ")");
            try
            {
                Send(c, "V1.4.0.0");
                Send(c, "H" + c.Handle.ToString("X8"));
                Status(c, GuiClientStatus());
                var buf = new byte[4096];
                var sb = new StringBuilder();
                while (running)
                {
                    int n = c.Stream.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    for (int i = 0; i < n; i++)
                    {
                        char ch = (char)buf[i];
                        if (ch == '\n' || ch == '\r')
                        {
                            if (sb.Length > 0) { string l = sb.ToString(); sb.Clear(); TxSeen(c); if (!l.EndsWith("|ping") && !l.Contains("|ping ")) Emit(c.Name + " → " + l); Handle(c, l); }
                        }
                        else if (sb.Length < 8192) sb.Append(ch);
                    }
                }
            }
            catch { }
            finally
            {
                lock (clients) clients.Remove(c);
                try { c.Tcp.Close(); } catch { }
                Emit(Lng.T("getrennt: ") + c.Name);
                TxClientGone(c);
                GuiClientGone(c);
            }
        }

        void Handle(Client c, string line)
        {
            if (!line.StartsWith("C") && !line.StartsWith("c")) return;
            int bar = line.IndexOf('|');
            if (bar < 0) return;
            string seqTxt = line.Substring(1, bar - 1);
            if (seqTxt.StartsWith("D", StringComparison.OrdinalIgnoreCase)) seqTxt = seqTxt.Substring(1); // CD<seq>| = Debug-Variante
            string cmd = line.Substring(bar + 1).Trim();
            string lower = cmd.ToLowerInvariant();
            string resp = "";
            respCode = 0;
            var after = new List<string>();

            if (HandleGui(c, cmd, lower, ref resp, after)) { }
            else if (lower.StartsWith("sub "))
            {
                string topic = lower.Substring(4).Trim();
                lock (c.Subs) c.Subs.Add(topic);
                string t0 = topic.Split(' ')[0];
                if (t0 == "slice") after.AddRange(SliceStatus());
                else if (t0 == "interlock") after.Add(InterlockStatus());
                else if (t0 == "radio") after.Add(RadioStatus());
                else if (t0 == "tx" || t0 == "transmit") { after.Add(TransmitStatus()); after.Add(InterlockStatus()); }
                else if (t0 == "client") after.AddRange(ClientStatuses());
                else if (t0 == "pan" || t0 == "display") after.AddRange(PanStatuses());
                else if (t0 == "meter") after.Add(MeterDefs());
                else if (t0 == "audio_stream" || t0 == "stream") after.AddRange(StreamStatuses());
                else if (t0 == "amplifier" || t0 == "amp") lock (amplifiers) foreach (var a in amplifiers.Values) after.Add(a);
            }
            else if (lower.StartsWith("unsub ")) { lock (c.Subs) c.Subs.Remove(lower.Substring(6).Trim()); }
            else if (lower.StartsWith("client program ")) c.Program = cmd.Substring(15).Trim();
            else if (lower == "info") resp = InfoText();
            else if (lower == "version") resp = "SmartSDR-MB=" + EffVersion + "#PSoC-MBTRX=3.10.8#PSoC-MBPA100=2.0.17#FPGA-MB=3.10.0.0";
            else if (lower == "ant list") resp = "ANT1,ANT2,RX_A,RX_B,XVTA,XVTB";
            else if (lower == "slice list") resp = cat.State.Split || slice1Open ? "0 1" : "0";
            else if (lower.StartsWith("amplifier create") || lower.StartsWith("amp create"))
            {
                string h;
                lock (amplifiers)
                {
                    h = (nextAmp++).ToString("X8");
                    string rest = cmd.Substring(cmd.IndexOf("create", StringComparison.OrdinalIgnoreCase) + 6).Trim();
                    amplifiers[h] = "amplifier 0x" + h + " " + rest + " state=IDLE";
                }
                resp = h;
                after.Add("__amp:" + h);
            }
            else if (lower.StartsWith("amplifier set") || lower.StartsWith("amp set"))
            {
                // amplifier set <handle> key=value …  → in den gemeldeten Status übernehmen und verteilen
                var p = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 3)
                {
                    string h = p[2].Replace("0x", "").Replace("0X", "").ToUpperInvariant().PadLeft(8, '0');
                    lock (amplifiers)
                    {
                        string cur; amplifiers.TryGetValue(h, out cur);
                        var kv = new SortedDictionary<string, string>();
                        if (cur != null) foreach (var t in cur.Split(' ')) { int e = t.IndexOf('='); if (e > 0) kv[t.Substring(0, e)] = t.Substring(e + 1); }
                        for (int i = 3; i < p.Length; i++) { int e = p[i].IndexOf('='); if (e > 0) kv[p[i].Substring(0, e)] = p[i].Substring(e + 1); }
                        var sb = new StringBuilder("amplifier 0x" + h);
                        foreach (var x in kv) sb.Append(" " + x.Key + "=" + x.Value);
                        amplifiers[h] = sb.ToString();
                        after.Add("__amp:" + h);
                    }
                }
            }
            else if (lower.StartsWith("amplifier remove") || lower.StartsWith("amp remove")) { }
            else if (lower.StartsWith("meter create")) resp = (nextMeter++).ToString(CultureInfo.InvariantCulture);
            else if (lower.StartsWith("interlock create")) resp = (nextInterlock++).ToString(CultureInfo.InvariantCulture);
            else if (lower == "meter list") resp = "";
            // alles andere: OK ohne Inhalt (wird mitgeschnitten)

            Send(c, "R" + seqTxt + "|" + (respCode == 0 ? "0" : respCode.ToString("X8")) + "|" + resp);
            foreach (var a in after)
            {
                if (a.StartsWith("__amp:"))
                {
                    string h = a.Substring(6), st;
                    lock (amplifiers) amplifiers.TryGetValue(h, out st);
                    if (st != null) BroadcastStatus("amplifier", st);
                    if (st != null) { bool subd; lock (c.Subs) subd = c.Subs.Contains("amplifier all"); if (!subd) Status(c, st); }
                }
                else Status(c, a);
            }
        }

        // ------------------------------------------------------------------ Statusinhalte aus dem K3
        static string F(long hz) { return (hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture); }

        static string Mode(int md)
        {
            switch (md)
            {
                case 1: return "LSB"; case 2: return "USB"; case 3: case 7: return "CW"; case 4: return "FM";
                case 5: return "AM"; case 6: return "DIGU"; case 8: return "RTTY"; case 9: return "DIGL"; default: return "USB";
            }
        }

        string SliceLine(int idx, long hz, int md, bool active, bool tx)
        {
            string mode = Mode(md);
            int lo, hi;
            if (mode == "LSB" || mode == "DIGL") { lo = -2900; hi = -100; }
            else if (mode == "CW") { lo = -200; hi = 200; }
            else if (mode == "AM" || mode == "FM") { lo = -3000; hi = 3000; }
            else { lo = 100; hi = 2900; }
            var inv = CultureInfo.InvariantCulture;
            return "slice " + idx + " in_use=1 sample_rate=24000 RF_frequency=" + F(hz) +
                " client_handle=" + OwnerH + " index_letter=" + (idx == 0 ? "A" : "B") +
                " rit_on=" + (idx == 0 && cat.State.Rit ? 1 : 0) + " rit_freq=" + (idx == 0 ? cat.State.RitOffset : 0) +
                " xit_on=" + (idx == 0 && cat.State.Xit ? 1 : 0) + " xit_freq=" + (idx == 0 ? cat.State.RitOffset : 0) +
                " rxant=" + RxAntName() + " mode=" + mode + " wide=0" +
                " filter_lo=" + FilterLo(mode).ToString(inv) + " filter_hi=" + FilterHi(mode).ToString(inv) +
                " step=10 step_list=1,10,50,100,500,1000,2000,3000 agc_mode=med agc_threshold=65 agc_off_level=10" +
                " pan=0x40000000 txant=" + TxAntName() + " loopa=0 loopb=0 qsk=0 dax=0 dax_clients=0 lock=0" +
                " tx=" + (tx ? 1 : 0) + " active=" + (active ? 1 : 0) +
                " audio_level=" + AudioLevel() + " audio_pan=50 audio_mute=0 record=0 play=disabled record_time=0.0" +
                " nb=" + (cat.State.Nb ? 1 : 0) + " nr=" + (cat.State.Nr ? 1 : 0) + " anf=" + (cat.State.Notch ? 1 : 0) +
                " ant_list=ANT1,ANT2,RX_A,RX_B,XVTA,XVTB tx_ant_list=ANT1,ANT2,XVTA,XVTB" +
                " mode_list=LSB,USB,AM,CW,DIGL,DIGU,SAM,FM,NFM,DFM,RTTY" +
                " diversity=0 diversity_parent=0 diversity_child=0 diversity_index=0 detached=0";
        }

        List<string> SliceStatus()
        {
            var s = cat.State;
            var l = new List<string>();
            bool b = s.Split || slice1Open;
            if (!b) activeSlice = 0;
            l.Add(SliceLine(0, s.FreqA, s.Mode, activeSlice == 0, !s.Split));
            // Slice B = VFO B des K3; Senden auf Slice B = SPLIT
            if (b) l.Add(SliceLine(1, s.FreqB > 0 ? s.FreqB : s.FreqA, s.Mode, activeSlice == 1, s.Split));
            else l.Add("slice 1 in_use=0");
            return l;
        }

        string InterlockStatus() { return InterlockStatus(cat.State.Tx ? "TRANSMITTING" : "READY"); }

        string InterlockStatus(string state)
        {
            bool tx = state != "READY";
            return "interlock acc_txreq_enable=0 rca_txreq_enable=0 acc_tx_enabled=1 tx1_enabled=1 tx2_enabled=1 tx3_enabled=1" +
                " tx_delay=0 acc_tx_delay=0 tx1_delay=0 tx2_delay=0 tx3_delay=0 acc_txreq_polarity=0 rca_txreq_polarity=0 timeout=0" +
                " state=" + state + " tx_allowed=1 source=" + (tx ? "SW" : "") + " reason= tx_client_handle=" + (tx ? OwnerH : "0x00000000") + " amplifier=";
        }

        string GuiClientStatus()
        {
            return "client " + GuiH + " connected local_ptt=1 client_id=00000000-0000-0000-0000-00002C3D4E5F program=SmartSDR-Win station=" + Nickname;
        }

        string TransmitStatus()
        {
            var s = cat.State;
            return "transmit freq=" + F(s.Split && s.FreqB > 0 ? s.FreqB : s.FreqA) + " rfpower=" + RfPowerPercent() + " tunepower=" + tunePower +
                   " tune=" + (tuneOn ? 1 : 0) + " mox=" + (s.Tx ? 1 : 0) + " max_power_level=100 hwalc_enabled=0 inhibit=0 met_in_rx=0 vox_enable=" + (s.Vox ? 1 : 0) +
                   " speech_processor_enable=" + (s.Cmp > 0 ? 1 : 0) + " speech_processor_level=" + Math.Max(0, s.Cmp) + " miclevel=" + Math.Max(0, s.Mic) +
                   " mon=0 compander=0 dax=0 sb_monitor=0 cw_sync_cwx=1 break_in=" + (s.Qsk ? 1 : 0) + " speed=" + Math.Max(5, s.Wpm) +
                   " pitch=" + Math.Max(300, s.Pitch) + " tx_filter_low=100 tx_filter_high=2900 show_tx_in_waterfall=0";
        }

        string RadioStatus()
        {
            return "radio slices=" + (cat.State.Split || slice1Open ? 2 : 3) + " panadapters=" + (HasGui ? 3 : 4) + " lineout_gain=50 lineout_mute=0 headphone_gain=50 headphone_mute=0 remote_on_enabled=0 nickname=" + Nickname +
                   " callsign=" + Callsign + " full_duplex_enabled=0 band_persistence_enabled=1 mf_enable=1 auto_save=1";
        }

        string InfoText()
        {
            return "model=\"" + Model + "\",chassis_serial=\"" + Serial + "\",name=\"" + Nickname + "\",callsign=\"" + Callsign +
                   "\",gps=\"Not Present\",atu_present=0,num_scu=2,num_slice=4,num_tx=1,software_ver=" + EffVersion +
                   ",ip=" + ip + ",region=\"EU\",options=\"None\"";
        }

        string lastSliceText = "", lastTxText = ""; bool lastTx; int pushTick;

        void PushLoop()
        {
            while (running)
            {
                Thread.Sleep(10);
                if (ClientCount == 0) continue;
                var s = cat.State;
                if (s.FreqA <= 0) continue;
                bool txChanged = s.Tx != lastTx;
                if (txChanged)
                {
                    lastTx = s.Tx;
                    if (s.Tx) BroadcastAll("interlock", InterlockStatus("PTT_REQUESTED"));
                    BroadcastAll("interlock", InterlockStatus());
                }
                // Slice- und Sendestatus nur bei Änderung verteilen (alle 10 ms Frequenz, sonst alle 100 ms geprüft)
                if (!txChanged && ++pushTick % 10 != 0 && s.FreqA == lastFreqSeen) continue;
                lastFreqSeen = s.FreqA;
                var sl = SliceStatus();
                string st = string.Join("\n", sl.ToArray());
                if (st != lastSliceText || txChanged) { lastSliceText = st; foreach (var l in sl) BroadcastAll("slice", l); }
                string tx = TransmitStatus();
                if (tx != lastTxText || txChanged) { lastTxText = tx; BroadcastAll("tx", tx); }
            }
        }
        long lastFreqSeen;
    }
}
