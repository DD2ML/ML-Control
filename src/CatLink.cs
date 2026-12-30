using System;
using System.IO.Ports;
using System.Net.Sockets;
using System.Text;

namespace K3Control
{
    /// <summary>Transport für die CAT-Befehle: serielle Schnittstelle oder (optional) TCP, z. B. ser2net.</summary>
    public interface ICatLink : IDisposable
    {
        void Open();
        void Write(byte[] data);
        int Available { get; }
        int Read(byte[] buf, int off, int count);
        void DiscardIn();
    }

    public static class CatLinks
    {
        /// <summary>"COM5" → serielle Schnittstelle, "tcp:host:port" → TCP-Verbindung.</summary>
        public static ICatLink Create(string name, int baud, bool rtsDtrOff)
        {
            if (name.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = name.Substring(4);
                int i = rest.LastIndexOf(':');
                if (i < 1) throw new ArgumentException(Lng.T("TCP-Adresse bitte als tcp:host:port angeben"));
                return new TcpLink(rest.Substring(0, i), int.Parse(rest.Substring(i + 1)));
            }
            return new SerialLink(name, baud, rtsDtrOff);
        }
    }

    class SerialLink : ICatLink
    {
        readonly SerialPort p;
        public SerialLink(string name, int baud, bool rtsDtrOff)
        {
            p = new SerialPort(name, baud, Parity.None, 8, StopBits.One);
            p.Handshake = Handshake.None;
            p.ReadTimeout = 200;
            p.WriteTimeout = 1000;
            p.Encoding = Encoding.GetEncoding(28591);
            if (rtsDtrOff) { p.DtrEnable = false; p.RtsEnable = false; }
        }
        public void Open() { p.Open(); }
        public void Write(byte[] d) { p.Write(d, 0, d.Length); }
        public int Available { get { return p.BytesToRead; } }
        public int Read(byte[] b, int o, int c) { return p.Read(b, o, c); }
        public void DiscardIn() { try { p.DiscardInBuffer(); } catch { } }
        public void Dispose()
        {
            try { if (p.IsOpen) p.Close(); } catch { }
            try { p.Dispose(); } catch { }
        }
    }

    class TcpLink : ICatLink
    {
        readonly string host; readonly int port;
        TcpClient c; NetworkStream s;
        public TcpLink(string host, int port) { this.host = host; this.port = port; }
        public void Open()
        {
            c = new TcpClient();
            var ar = c.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(3000)) { c.Close(); throw new TimeoutException(Lng.T("TCP-Verbindung zu ") + host + ":" + port + Lng.T(" fehlgeschlagen")); }
            c.EndConnect(ar);
            c.NoDelay = true;
            s = c.GetStream();
        }
        public void Write(byte[] d) { s.Write(d, 0, d.Length); }
        public int Available
        {
            get
            {
                if (c.Client.Poll(0, SelectMode.SelectRead) && c.Client.Available == 0) throw new SocketException(10054);
                return c.Available;
            }
        }
        public int Read(byte[] b, int o, int n) { return s.Read(b, o, n); }
        public void DiscardIn() { }
        public void Dispose() { try { if (c != null) c.Close(); } catch { } }
    }
}
