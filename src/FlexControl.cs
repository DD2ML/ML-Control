using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// FlexControl (FlexRadio USB-Knopf) als Remote-VFO.
    /// Das Gerät ist eine virtuelle serielle Schnittstelle (9600 8N1) und sendet Text:
    ///   U; / D;          eine Rastung im / gegen den Uhrzeigersinn
    ///   U02; … D06;      schnelleres Drehen (Beschleunigungsstufe)
    ///   X1S/X2S/X3S;     AUX-Taste kurz, X1C… doppelt, X1L… lang (beim Loslassen)
    /// Anschluss lokal (COMx), über einen virtuellen SerialLoom-Port oder direkt per tcp:host:port.
    /// </summary>
    public class FlexControlInput
    {
        readonly ConcurrentQueue<string> tokens = new ConcurrentQueue<string>();
        public LinkState Link { get; private set; }
        public string LastError { get; private set; }
        public bool Running { get { return thread != null; } }
        /// <summary>Wird im Lese-Thread für jeden empfangenen Code ausgelöst (für den Monitor im Setup).</summary>
        public event Action<string> TokenReceived;

        Thread thread;
        volatile bool running;
        string portName;
        ICatLink link;

        public FlexControlInput() { Link = LinkState.Stopped; LastError = ""; }

        public void Start(string portName)
        {
            Stop();
            this.portName = portName;
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "FlexControl" };
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            var l = link; link = null;
            if (l != null) l.Dispose();   // blockierendes Lesen sofort beenden
            if (thread != null) { thread.Join(1500); thread = null; }
            Link = LinkState.Stopped;
            string dummy;
            while (tokens.TryDequeue(out dummy)) { }
        }

        public bool TryDequeue(out string token) { return tokens.TryDequeue(out token); }

        void Run()
        {
            var sb = new StringBuilder();
            var buf = new byte[256];
            while (running)
            {
                try
                {
                    Link = LinkState.Connecting;
                    link = CatLinks.Create(portName, 9600, true);
                    link.Open();
                    link.DiscardIn();
                    sb.Clear();
                    Link = LinkState.Connected; LastError = "";
                    while (running)
                    {
                        int n = link.Available;
                        if (n <= 0) { Thread.Sleep(5); continue; }
                        int got = link.Read(buf, 0, Math.Min(n, buf.Length));
                        for (int i = 0; i < got; i++)
                        {
                            char c = (char)buf[i];
                            if (c == ';')
                            {
                                string t = sb.ToString().Trim();
                                sb.Clear();
                                if (t.Length == 0) continue;
                                tokens.Enqueue(t);
                                var h = TokenReceived;
                                if (h != null) { try { h(t); } catch { } }
                            }
                            else if (c >= 32 && c < 127) { if (sb.Length < 32) sb.Append(c); }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!running) break;
                    Link = LinkState.Error; LastError = ex.Message;
                }
                finally
                {
                    var l = link; link = null;
                    if (l != null) l.Dispose();
                }
                for (int t = 0; t < 2000 && running; t += 50) Thread.Sleep(50);
            }
            Link = LinkState.Stopped;
        }

        // ------------------------------------------------------------------ Auswertung

        /// <summary>Drehimpuls auswerten: liefert Schritte (+/-) oder 0, wenn kein Drehcode.</summary>
        public static int TurnSteps(string token, bool accel)
        {
            if (token.Length == 0) return 0;
            char c = token[0];
            if (c != 'U' && c != 'D') return 0;
            int level = 1;
            if (token.Length > 1)
            {
                int v;
                if (!int.TryParse(token.Substring(1), out v)) return 0;
                level = v;
            }
            int steps = 1;
            if (accel)
            {
                // Beschleunigung: Stufe 1..6+ → 1, 2, 4, 8, 12, 20 Schritte
                if (level <= 1) steps = 1;
                else if (level == 2) steps = 2;
                else if (level == 3) steps = 4;
                else if (level == 4) steps = 8;
                else if (level == 5) steps = 12;
                else steps = 20;
            }
            return c == 'U' ? steps : -steps;
        }

        public static bool IsButton(string token)
        {
            return token.Length >= 2 && token[0] == 'X';
        }

        // ------------------------------------------------------------------ Aktionen für die Tasten

        public static readonly string[][] Actions =
        {
            new[] { "none",      Lng.T("— keine —") },
            new[] { "step",      Lng.T("Schrittweite umschalten (10 Hz / 100 Hz / 1 kHz)") },
            new[] { "target",    Lng.T("Knopf-Ziel weiterschalten (VFO A → VFO B → RIT)") },
            new[] { "targetA",   Lng.T("Knopf-Ziel: VFO A") },
            new[] { "targetB",   Lng.T("Knopf-Ziel: VFO B") },
            new[] { "targetRit", Lng.T("Knopf-Ziel: RIT") },
            new[] { "ab",        Lng.T("A/B tauschen") },
            new[] { "atob",      "A → B" },
            new[] { "split",     Lng.T("SPLIT ein/aus") },
            new[] { "rit",       Lng.T("RIT ein/aus") },
            new[] { "ritclr",    Lng.T("RIT löschen") },
            new[] { "bandup",    "Band +" },
            new[] { "banddn",    "Band −" },
            new[] { "mode",      Lng.T("Mode weiter (LSB/USB/CW/DATA/AM/FM)") },
            new[] { "filter",    Lng.T("Filter weiter (250/400/2400)") },
            new[] { "pre",       Lng.T("PRE ein/aus") },
            new[] { "nb",        Lng.T("NB ein/aus") },
            new[] { "nr",        Lng.T("NR ein/aus") },
            new[] { "rxant",     Lng.T("RX ANT ein/aus") },
        };

        public static readonly string[][] ButtonCodes =
        {
            new[] { "X1S", Lng.T("AUX 1 – kurz") }, new[] { "X1C", Lng.T("AUX 1 – doppelt") }, new[] { "X1L", Lng.T("AUX 1 – lang") },
            new[] { "X2S", Lng.T("AUX 2 – kurz") }, new[] { "X2C", Lng.T("AUX 2 – doppelt") }, new[] { "X2L", Lng.T("AUX 2 – lang") },
            new[] { "X3S", Lng.T("AUX 3 – kurz") }, new[] { "X3C", Lng.T("AUX 3 – doppelt") }, new[] { "X3L", Lng.T("AUX 3 – lang") },
        };
    }
}
