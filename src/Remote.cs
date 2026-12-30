using System;
using System.IO.Ports;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// PTT für den Fernbetrieb: per CAT (TX;/RX;) oder über RTS/DTR eines COM-Ports (z. B. PTT-Port des
    /// microHAM-Routers – dann schaltet der micro KEYER auch den Audioweg passend um).
    /// Sicherungen: Haltesignal vom Browser (sonst nach 1,2 s aus), maximale Sendezeit, Abbruch beim Trennen.
    /// </summary>
    public class PttControl
    {
        public enum Mode { Cat = 0, Rts = 1, Dtr = 2 }

        readonly K3Cat cat;
        public Mode PttMode = Mode.Cat;
        public string Port = "";
        public int MaxSeconds = 180;
        public volatile string LastError = "";
        public volatile bool On;
        public volatile string Reason = "";     // warum zuletzt abgeschaltet
        object owner;
        DateTime started, lastKeep;
        SerialPort sp;
        readonly object lk = new object();
        Thread watch;
        volatile bool run = true;

        public PttControl(K3Cat cat)
        {
            this.cat = cat;
            watch = new Thread(Watchdog) { IsBackground = true, Name = "PTT-Watchdog" };
            watch.Start();
        }

        /// <summary>PTT halten (wiederholt aufrufen, mindestens alle 1,2 s).</summary>
        public bool Press(object who)
        {
            lock (lk)
            {
                lastKeep = DateTime.UtcNow;
                if (On) return owner == who;
                LastError = "";
                try
                {
                    if (PttMode == Mode.Cat) cat.PttOn();
                    else
                    {
                        if (sp == null || !sp.IsOpen)
                        {
                            if (string.IsNullOrEmpty(Port)) throw new Exception(Lng.T("kein PTT-Port eingestellt"));
                            sp = new SerialPort(Port, 9600) { RtsEnable = false, DtrEnable = false, Handshake = Handshake.None };
                            sp.Open();
                        }
                        if (PttMode == Mode.Rts) sp.RtsEnable = true; else sp.DtrEnable = true;
                    }
                }
                catch (Exception ex) { LastError = "PTT: " + ex.Message; return false; }
                On = true; owner = who; started = DateTime.UtcNow; Reason = "";
                return true;
            }
        }

        public void Release(string why)
        {
            lock (lk)
            {
                if (!On) return;
                On = false; owner = null; Reason = why;
                try
                {
                    if (PttMode == Mode.Cat) cat.ForceRx();
                    else if (sp != null && sp.IsOpen) { sp.RtsEnable = false; sp.DtrEnable = false; }
                }
                catch (Exception ex) { LastError = "PTT: " + ex.Message; }
            }
        }

        /// <summary>PTT-Port freigeben (z. B. wenn niemand mehr fernbedient), damit andere Programme ihn nutzen können.</summary>
        public void ClosePort()
        {
            lock (lk)
            {
                if (On) return;
                try { if (sp != null) sp.Close(); } catch { }
                sp = null;
            }
        }

        public bool OwnedBy(object who) { return On && owner == who; }

        void Watchdog()
        {
            while (run)
            {
                Thread.Sleep(100);
                if (!On) continue;
                var now = DateTime.UtcNow;
                if ((now - lastKeep).TotalMilliseconds > 1200) Release(Lng.T("Verbindung unterbrochen (") + (owner != null ? owner.ToString() : "?") + ")");
                else if (MaxSeconds > 0 && (now - started).TotalSeconds > MaxSeconds) Release(Lng.T("maximale Sendezeit erreicht"));
            }
        }

        public void Dispose() { run = false; Release(Lng.T("Programmende")); ClosePort(); }
    }

    /// <summary>
    /// WinKeyer-Hostprotokoll (K1EL WinKey, im micro KEYER II eingebaut): 1200 Baud, 8N2.
    /// Host öffnen 00 02, Tempo 02 nn, Text als ASCII, Puffer löschen 0A, Host schließen 00 03.
    /// Der Port wird erst beim ersten CW-Befehl geöffnet und mit Close() wieder freigegeben.
    /// </summary>
    public class WinKey
    {
        public string Port = "";
        public int Wpm = 28;
        public volatile string LastError = "";
        public volatile bool Busy;
        SerialPort sp;
        readonly object lk = new object();

        public bool IsOpen { get { return sp != null && sp.IsOpen; } }

        bool Ensure()
        {
            if (IsOpen) return true;
            if (string.IsNullOrEmpty(Port)) { LastError = Lng.T("kein WinKey-Port eingestellt"); return false; }
            try
            {
                sp = new SerialPort(Port, 1200, Parity.None, 8, StopBits.Two) { Handshake = Handshake.None, DtrEnable = true, RtsEnable = false, ReadTimeout = 500, WriteTimeout = 1000 };
                sp.DataReceived += (s, e) =>
                {
                    try
                    {
                        while (sp != null && sp.BytesToRead > 0)
                        {
                            int b = sp.ReadByte();
                            if ((b & 0xC0) == 0xC0) Busy = (b & 0x04) != 0;   // Statusbyte: Bit 2 = beschäftigt
                        }
                    }
                    catch { }
                };
                sp.Open();
                Write(new byte[] { 0x00, 0x02 });          // Host-Modus öffnen
                Thread.Sleep(150);
                SetWpm(Wpm);
                LastError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastError = "WinKey: " + ex.Message + Lng.T(" (Port belegt? z. B. vom Logger)");
                try { if (sp != null) sp.Close(); } catch { }
                sp = null;
                return false;
            }
        }

        void Write(byte[] b) { sp.Write(b, 0, b.Length); }

        public void SetWpm(int wpm)
        {
            Wpm = Math.Max(5, Math.Min(60, wpm));
            lock (lk) { if (IsOpen) try { Write(new byte[] { 0x02, (byte)Wpm }); } catch (Exception ex) { LastError = "WinKey: " + ex.Message; } }
        }

        public bool Send(string text)
        {
            lock (lk)
            {
                if (!Ensure()) return false;
                var sb = new StringBuilder();
                foreach (char ch in (text ?? "").ToUpperInvariant())
                {
                    if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || " /?.,=+-:'()\"@".IndexOf(ch) >= 0) sb.Append(ch);
                }
                if (sb.Length == 0) return true;
                try { var b = Encoding.ASCII.GetBytes(sb.ToString()); Write(b); return true; }
                catch (Exception ex) { LastError = "WinKey: " + ex.Message; return false; }
            }
        }

        /// <summary>Sendung sofort abbrechen (Puffer löschen).</summary>
        public void Stop()
        {
            lock (lk) { if (IsOpen) try { Write(new byte[] { 0x0A }); } catch { } }
        }

        public void Close()
        {
            lock (lk)
            {
                if (!IsOpen) { sp = null; return; }
                try { Write(new byte[] { 0x0A }); Write(new byte[] { 0x00, 0x03 }); Thread.Sleep(50); } catch { }
                try { sp.Close(); } catch { }
                sp = null;
            }
        }
    }
}
