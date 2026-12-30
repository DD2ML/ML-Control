using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// Icom IC-7300 (CI-V, binär): Übersetzung zwischen den intern verwendeten K3-Befehlen und CI-V
    /// (IC-7300 CI-V Reference). Wie beim FT-2000 arbeiten Zustand, Panel, Flex-Emulation und Web
    /// unverändert mit den K3-Befehlen.
    ///
    /// Besonderheiten:
    ///  • CI-V ist halbduplex: Frames werden einzeln gesendet, der nächste erst nach der Antwort (oder Zeitablauf).
    ///  • Scope: 27 10/11 schalten Anzeige und Datenausgabe ein, 27 00 liefert die Wellenform in
    ///    Teilstücken (USB: 1 Info + 10 Daten). Daten gehen per ScopeData an den Panadapter.
    ///  • Band: der IC-7300 hat keinen Band-Befehl → zuletzt benutzte Frequenz je Band (sonst Vorgabe).
    ///  • Nur eine Antenne, kein APF, kein AGC-Aus über CI-V.
    /// </summary>
    public partial class K3Cat
    {
        /// <summary>true = Icom IC-7300 (CI-V).</summary>
        public bool Ic;
        /// <summary>CI-V-Adresse des Geräts (IC-7300: 94h).</summary>
        public byte IcAddr = 0x94;
        const byte IcMe = 0xE0;

        /// <summary>Scope-Wellenform: Werte 0–160, untere und obere Frequenz in Hz.</summary>
        public event Action<byte[], long, long> ScopeData;
        /// <summary>Benötigte Gesamtspanne des Scopes in Hz (0 = Scope-Ausgabe aus), Argument: VFO-Frequenz.</summary>
        public Func<long, int> ScopeNeed;

        sealed class IcFrame { public byte[] B; public bool Read; }
        readonly Queue<IcFrame> icQ = new Queue<IcFrame>();
        bool icWait; DateTime icSent;
        int icMode = 1, icFil = 1, icWidth = -1; bool icData;
        int icAtt;
        int icScopeSpan; bool icScopeOn; DateTime icScopeDue;
        byte[] icScopeBuf; int icScopeLen; long icScopeLo, icScopeHi; int icScopeNext;
        readonly Dictionary<int, long> icBandFreq = new Dictionary<int, long>();

        static readonly long[] IcBandDefault = { 1840000, 3700000, 5351500, 7100000, 10120000, 14200000, 18120000, 21200000, 24940000, 28500000, 50150000 };
        static readonly int[] IcSpans = { 2500, 5000, 10000, 25000, 50000, 100000, 250000, 500000 };  // ± Hz

        // ------------------------------------------------------------------ BCD
        static byte Bcd(int v) { v = Math.Max(0, Math.Min(99, v)); return (byte)(((v / 10) << 4) | (v % 10)); }
        static int FromBcd(byte b) { return (b >> 4) * 10 + (b & 0x0F); }
        static byte[] Bcd2(int v) { v = Math.Max(0, Math.Min(9999, v)); return new[] { Bcd(v / 100), Bcd(v % 100) }; }
        static int FromBcd2(byte[] d, int i) { return i + 1 < d.Length ? FromBcd(d[i]) * 100 + FromBcd(d[i + 1]) : -1; }
        /// <summary>Frequenz als 5 Byte BCD, niederwertigste Stelle zuerst.</summary>
        static byte[] BcdFreq(long hz)
        {
            var b = new byte[5];
            for (int i = 0; i < 5; i++) { b[i] = Bcd((int)(hz % 100)); hz /= 100; }
            return b;
        }
        static long FromBcdFreq(byte[] d, int i, int n = 5)
        {
            if (i + n > d.Length) return -1;
            long f = 0;
            for (int k = n - 1; k >= 0; k--) f = f * 100 + FromBcd(d[i + k]);
            return f;
        }

        // ------------------------------------------------------------------ Senden
        byte[] IcFrameOf(params byte[] body)
        {
            var b = new byte[body.Length + 5];
            b[0] = 0xFE; b[1] = 0xFE; b[2] = IcAddr; b[3] = IcMe;
            Array.Copy(body, 0, b, 4, body.Length);
            b[b.Length - 1] = 0xFD;
            return b;
        }

        void IcAdd(List<IcFrame> o, bool read, params byte[] body) { o.Add(new IcFrame { B = IcFrameOf(body), Read = read }); }
        static byte[] Cat(byte[] a, byte[] b) { var r = new byte[a.Length + b.Length]; a.CopyTo(r, 0); b.CopyTo(r, a.Length); return r; }

        /// <summary>K3-Befehle in die Sendeschlange (Lesebefehle werden bei voller Schlange verworfen).</summary>
        void IcEnqueue(string k3)
        {
            var frames = IcOut(k3);
            lock (icQ)
            {
                foreach (var f in frames)
                {
                    if (f.Read)
                    {
                        if (icQ.Count > 40) continue;
                        bool dup = false;
                        foreach (var q in icQ) if (q.Read && SameBytes(q.B, f.B)) { dup = true; break; }
                        if (dup) continue;
                    }
                    icQ.Enqueue(f);
                }
            }
        }

        static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>Nächsten Frame senden, wenn der vorige beantwortet oder abgelaufen ist.</summary>
        void IcPump()
        {
            if (icWait && (DateTime.Now - icSent).TotalMilliseconds < 80) return;
            IcFrame f = null;
            lock (icQ) if (icQ.Count > 0) f = icQ.Dequeue();
            if (f == null) { icWait = false; return; }
            port.Write(f.B);
            icWait = true; icSent = DateTime.Now;
        }

        /// <summary>Scope nach Bedarf ein-/ausschalten und die Spanne nachführen.</summary>
        void IcScopeTick()
        {
            var now = DateTime.Now;
            if (now < icScopeDue) return;
            icScopeDue = now.AddMilliseconds(1000);
            int need = ScopeNeed != null ? ScopeNeed(State.FreqA) : 0;
            var o = new List<IcFrame>();
            if (need > 0)
            {
                int half = IcSpans[IcSpans.Length - 1];
                foreach (int h in IcSpans) if (h * 2 >= need) { half = h; break; }
                if (!icScopeOn || half != icScopeSpan || now.Second % 10 == 0)
                {
                    IcAdd(o, false, 0x27, 0x10, 0x01);             // Scope-Anzeige ein
                    IcAdd(o, false, 0x27, 0x11, 0x01);             // Wellenform über CI-V ausgeben
                    IcAdd(o, false, 0x27, 0x14, 0x00, 0x00);       // Center-Modus
                    IcAdd(o, false, Cat(new byte[] { 0x27, 0x15, 0x00 }, BcdFreq(half)));
                    icScopeOn = true; icScopeSpan = half;
                }
            }
            else if (icScopeOn)
            {
                IcAdd(o, false, 0x27, 0x11, 0x00);
                icScopeOn = false;
            }
            if (o.Count > 0) lock (icQ) foreach (var f in o) icQ.Enqueue(f);
        }

        /// <summary>Einschalten: Präambel aus FEh (bei 115200 Bd ca. 150 Stück), dann 18 01.</summary>
        void IcPowerOn()
        {
            var pre = new byte[150];
            for (int i = 0; i < pre.Length; i++) pre[i] = 0xFE;
            lock (icQ)
            {
                icQ.Enqueue(new IcFrame { B = Cat(pre, IcFrameOf(0x18, 0x01)) });
            }
            icScopeOn = false; icScopeDue = DateTime.Now.AddSeconds(4);
        }

        // ------------------------------------------------------------------ K3 → CI-V
        List<IcFrame> IcOut(string k3)
        {
            var o = new List<IcFrame>();
            var s = State;
            foreach (var raw in k3.Split(';'))
            {
                if (raw.Length < 2) continue;
                string c = raw.Substring(0, 2), a = raw.Substring(2);
                int v;
                if (raw.StartsWith("SWT") || raw.StartsWith("SWH")) { IcSwitch(o, raw); continue; }   // vor „SW“ (SWR) prüfen
                switch (c)
                {
                    case "FA":
                        if (a.Length == 0) IcAdd(o, true, 0x03);
                        else { long f; if (long.TryParse(a, out f)) IcAdd(o, false, Cat(new byte[] { 0x05 }, BcdFreq(f))); }
                        break;
                    case "FB":
                        if (a.Length == 0) IcAdd(o, true, 0x25, 0x01);
                        else { long f; if (long.TryParse(a, out f)) IcAdd(o, false, Cat(new byte[] { 0x25, 0x01 }, BcdFreq(f))); }
                        break;
                    case "MD":
                        if (a.Length == 0) { IcAdd(o, true, 0x04); IcAdd(o, true, 0x1A, 0x06); }
                        else
                        {
                            int m = Num(a, 0, 1), im; bool data = false;
                            switch (m)
                            {
                                case 1: im = 0x00; break;
                                case 2: im = 0x01; break;
                                case 3: im = 0x03; break;
                                case 4: im = 0x05; break;
                                case 5: im = 0x02; break;
                                case 6: im = 0x01; data = true; break;   // DATA → USB-D
                                case 7: im = 0x07; break;
                                case 8: im = 0x04; break;                 // RTTY
                                case 9: im = 0x00; data = true; break;   // DATA-REV → LSB-D
                                default: im = 0x01; break;
                            }
                            IcAdd(o, false, 0x06, (byte)im, (byte)Math.Max(1, Math.Min(3, icFil)));
                            if (im == 0x00 || im == 0x01 || im == 0x02 || im == 0x05)
                                IcAdd(o, false, 0x1A, 0x06, (byte)(data ? 0x01 : 0x00), (byte)(data ? Math.Max(1, Math.Min(3, icFil)) : 0x00));
                            IcAdd(o, true, 0x1A, 0x03);
                        }
                        break;
                    case "BW":
                        if (a.Length == 0) IcAdd(o, true, 0x1A, 0x03);
                        else
                        {
                            int hz = Num(a, 0, 4) * 10;
                            if (icMode == 0x05) break;   // FM: feste Filter
                            int idx = icMode == 0x02
                                ? Math.Max(0, Math.Min(49, (int)Math.Round((hz - 200) / 200.0)))
                                : hz <= 500 ? Math.Max(0, Math.Min(9, (int)Math.Round((hz - 50) / 50.0)))
                                            : Math.Max(10, Math.Min(40, 10 + (int)Math.Round((hz - 600) / 100.0)));
                            icWidth = idx;
                            IcAdd(o, false, 0x1A, 0x03, Bcd(idx));
                        }
                        break;
                    case "SM": IcAdd(o, true, 0x15, 0x02); break;
                    case "TQ": IcAdd(o, true, 0x1C, 0x00); break;
                    case "TX": IcAdd(o, false, 0x1C, 0x00, 0x01); break;
                    case "RX": IcAdd(o, false, 0x1C, 0x00, 0x00); break;
                    case "BG": IcAdd(o, true, 0x15, 0x11); break;
                    case "SW": IcAdd(o, true, 0x15, 0x12); break;
                    case "PC":
                        if (a.Length == 0) IcAdd(o, true, 0x14, 0x0A);
                        else IcAdd(o, false, Cat(new byte[] { 0x14, 0x0A }, Bcd2(Scale(Num(a, 0, 3), FtMaxW, 255))));
                        break;
                    case "BN":
                        if (a.Length > 0)
                        {
                            int bn = Num(a, 0, 2);
                            if (bn >= 0 && bn <= 10)
                            {
                                long f; if (!icBandFreq.TryGetValue(bn, out f)) f = IcBandDefault[bn];
                                IcAdd(o, false, Cat(new byte[] { 0x05 }, BcdFreq(f)));
                                IcAdd(o, true, 0x03);
                            }
                        }
                        break;
                    case "PA":
                        if (a.Length == 0) IcAdd(o, true, 0x16, 0x02);
                        else IcAdd(o, false, 0x16, 0x02, (byte)Math.Max(0, Math.Min(2, Num(a, 0, 1))));   // 0 aus, 1 P.AMP1, 2 P.AMP2
                        break;
                    case "XF":   // intern: Filter FIL1–FIL3 (IC-7300); die K3-Abfrage „XF;“ wird ignoriert
                        if (a.Length > 0)
                        {
                            int fl = Math.Max(1, Math.Min(3, Num(a, 0, 1)));
                            icFil = fl;
                            IcAdd(o, false, 0x06, (byte)icMode, (byte)fl);
                            if (icData) IcAdd(o, false, 0x1A, 0x06, 0x01, (byte)fl);
                            IcAdd(o, true, 0x04); IcAdd(o, true, 0x1A, 0x03);
                        }
                        break;
                    case "RA":
                        if (a.Length == 0) IcAdd(o, true, 0x11);
                        else IcAdd(o, false, 0x11, (byte)(Num(a, 0, 2) > 0 ? 0x20 : 0x00));
                        break;
                    case "NB":
                        if (a.Length == 0) IcAdd(o, true, 0x16, 0x22);
                        else IcAdd(o, false, 0x16, 0x22, (byte)(Num(a, 0, 1) > 0 ? 1 : 0));
                        break;
                    case "NL":
                        if (a.Length == 0) IcAdd(o, true, 0x14, 0x12);
                        else
                        {
                            v = Num(a, 0, 2);
                            if (v > 0) IcAdd(o, false, Cat(new byte[] { 0x14, 0x12 }, Bcd2(Scale(v, 21, 255))));
                            IcAdd(o, false, 0x16, 0x22, (byte)(v > 0 ? 1 : 0));
                        }
                        break;
                    case "IF":
                        IcAdd(o, true, 0x21, 0x00); IcAdd(o, true, 0x21, 0x01); IcAdd(o, true, 0x21, 0x02); IcAdd(o, true, 0x0F);
                        break;
                    case "DS":   // Statusflags statt K3-Display
                        IcAdd(o, true, 0x16, 0x40); IcAdd(o, true, 0x16, 0x41); IcAdd(o, true, 0x16, 0x48);
                        IcAdd(o, true, 0x1C, 0x01); IcAdd(o, true, 0x16, 0x47);
                        break;
                    case "KS":
                        if (a.Length == 0) IcAdd(o, true, 0x14, 0x0C);
                        else IcAdd(o, false, Cat(new byte[] { 0x14, 0x0C }, Bcd2(Scale(Math.Max(6, Math.Min(48, Num(a, 0, 3))) - 6, 42, 255))));
                        break;
                    case "AG": IcLevel(o, 0x01, a, 255); break;
                    case "RG": IcLevel(o, 0x02, a, 250); break;
                    case "SQ": IcLevel(o, 0x03, a, 29); break;
                    case "MG": IcLevel(o, 0x0B, a, 60); break;
                    case "GT":
                        if (a.Length == 0) IcAdd(o, true, 0x16, 0x12);
                        else { int g = Num(a, 0, 3); if (g > 0) IcAdd(o, false, 0x16, 0x12, (byte)(g <= 2 ? 0x01 : g == 3 ? 0x02 : 0x03)); }   // FAST/MID/SLOW
                        break;
                    case "CW": IcAdd(o, true, 0x14, 0x09); break;
                    case "CP":
                        if (a.Length == 0) { IcAdd(o, true, 0x14, 0x0E); IcAdd(o, true, 0x16, 0x44); }
                        else
                        {
                            v = Num(a, 0, 3);
                            if (v > 0) IcAdd(o, false, Cat(new byte[] { 0x14, 0x0E }, Bcd2(Scale(v, 40, 255))));
                            IcAdd(o, false, 0x16, 0x44, (byte)(v > 0 ? 1 : 0));
                        }
                        break;
                    case "ML":
                        if (a.Length == 0) { IcAdd(o, true, 0x14, 0x15); }
                        else
                        {
                            v = Num(a, 0, 3);
                            if (v > 0) IcAdd(o, false, Cat(new byte[] { 0x14, 0x15 }, Bcd2(Scale(v, 60, 255))));
                            IcAdd(o, false, 0x16, 0x45, (byte)(v > 0 ? 1 : 0));
                        }
                        break;
                    case "VX": IcOnOff(o, 0x16, 0x46, a); break;
                    case "LK": IcOnOff(o, 0x16, 0x50, a); break;
                    case "RT": IcOnOff(o, 0x21, 0x01, a); break;
                    case "XT": IcOnOff(o, 0x21, 0x02, a); break;
                    case "RC": IcRit(o, 0); break;
                    case "RU": IcRit(o, s.RitOffset + 10); break;
                    case "RD": IcRit(o, s.RitOffset - 10); break;
                    case "RO": { int off = Num(a, 1, 4); if (off >= 0) IcRit(o, a.StartsWith("-") ? -off : off); } break;
                    case "FT": if (a.Length == 0) IcAdd(o, true, 0x0F); else IcAdd(o, false, 0x0F, 0x01); break;
                    case "FR": IcAdd(o, false, 0x0F, 0x00); break;
                    case "RV": IcAdd(o, true, 0x19, 0x00); break;
                    case "PS":
                        if (a == "0") { IcAdd(o, false, 0x18, 0x00); icScopeOn = false; }
                        else if (a == "1") IcPowerOn();
                        break;
                    case "KY":
                        {
                            string t = a.TrimStart(' ');
                            if (t == "@") IcAdd(o, false, 0x17, 0xFF);
                            else if (t.Length > 0)
                            {
                                var b = new byte[t.Length + 1]; b[0] = 0x17;
                                for (int i = 0; i < t.Length; i++) b[i + 1] = (byte)t[i];
                                IcAdd(o, false, b);
                            }
                        }
                        break;
                    default:
                        // AI, K31, IC, TM, IS, SB, DV, DT, XF, LN, AN, AR, AP: beim IC-7300 nicht vorhanden
                        break;
                }
            }
            return o;
        }

        void IcLevel(List<IcFrame> o, byte sub, string a, int k3Max)
        {
            if (a.Length == 0) IcAdd(o, true, 0x14, sub);
            else IcAdd(o, false, Cat(new byte[] { 0x14, sub }, Bcd2(Scale(Num(a, 0, 3), k3Max, 255))));
        }

        void IcOnOff(List<IcFrame> o, byte cmd, byte sub, string a)
        {
            if (a.Length == 0) IcAdd(o, true, cmd, sub);
            else IcAdd(o, false, cmd, sub, (byte)(Num(a, 0, 1) > 0 ? 1 : 0));
        }

        void IcRit(List<IcFrame> o, int hz)
        {
            hz = Math.Max(-9999, Math.Min(9999, hz));
            int m = Math.Abs(hz);
            IcAdd(o, false, 0x21, 0x00, Bcd(m % 100), Bcd(m / 100), (byte)(hz < 0 ? 1 : 0));
            IcAdd(o, true, 0x21, 0x00);
        }

        void IcSwitch(List<IcFrame> o, string sw)
        {
            var s = State;
            switch (sw)
            {
                case "SWT11": IcAdd(o, false, 0x07, 0xB0); IcAdd(o, true, 0x03); IcAdd(o, true, 0x25, 0x01); break;   // A/B tauschen
                case "SWT13": IcAdd(o, false, 0x07, 0xA0); IcAdd(o, true, 0x25, 0x01); break;                        // A → B
                case "SWH16": case "SWT19": TuneStart = DateTime.Now; IcAdd(o, false, 0x1C, 0x01, 0x02); break;                                  // Tuner abstimmen
                case "SWH19": s.Atu = !s.Atu; Dirty = true; IcAdd(o, false, 0x1C, 0x01, (byte)(s.Atu ? 1 : 0)); break;        // Tuner ein/aus
                case "SWH10": s.Qsk = !s.Qsk; Dirty = true; IcAdd(o, false, 0x16, 0x47, (byte)(s.Qsk ? 2 : 0)); break;        // Full Break-in
                case "SWT32": s.Notch = !s.Notch; Dirty = true; IcAdd(o, false, 0x16, 0x41, (byte)(s.Notch ? 1 : 0)); break;  // Auto-Notch
                case "SWH32": s.ManNotch = !s.ManNotch; Dirty = true; IcAdd(o, false, 0x16, 0x48, (byte)(s.ManNotch ? 1 : 0)); break;   // Manual Notch
                case "SWT34": IcAdd(o, false, 0x16, 0x40, (byte)(s.Nr ? 1 : 0)); break;                                        // NR (ToggleNr hat schon umgestellt)
            }
        }

        // ------------------------------------------------------------------ CI-V → K3
        void IcParse()
        {
            bool changed = false;
            while (true)
            {
                int st = -1;
                for (int i = 0; i + 1 < rx.Length; i++) if (rx[i] == (char)0xFE && rx[i + 1] == (char)0xFE) { st = i; break; }
                if (st < 0) { if (rx.Length > 1) rx.Remove(0, rx.Length - 1); break; }
                if (st > 0) rx.Remove(0, st);
                // weitere FE (Präambel) überspringen
                int p = 2; while (p < rx.Length && rx[p] == (char)0xFE) p++;
                if (p > 2) { rx.Remove(0, p - 2); }
                int end = -1;
                for (int i = 2; i < rx.Length; i++) if (rx[i] == (char)0xFD) { end = i; break; }
                if (end < 0) { if (rx.Length > 2048) rx.Clear(); break; }
                var fr = new byte[end + 1];
                for (int i = 0; i <= end; i++) fr[i] = (byte)rx[i];
                rx.Remove(0, end + 1);
                if (fr.Length < 6) continue;
                byte to = fr[2], from = fr[3];
                if (from == IcMe) continue;                 // Echo der eigenen Befehle
                if (from != IcAddr || (to != IcMe && to != 0x00)) continue;
                var d = new byte[fr.Length - 5];
                Array.Copy(fr, 4, d, 0, d.Length);
                bool scope = d.Length >= 2 && d[0] == 0x27 && d[1] == 0x00;
                if (to == IcMe && !scope) icWait = false;   // Antwort auf unseren Frame → nächster darf raus
                foreach (var k in IcIn(d)) ParseK3Token(k);
                changed = true;
            }
            if (changed) Dirty = true;
        }

        int IcBwHz()
        {
            switch (icMode)
            {
                case 0x05: return icFil == 1 ? 15000 : icFil == 2 ? 10000 : 7000;
                case 0x02: return icWidth >= 0 ? 200 + icWidth * 200 : (icFil == 1 ? 9000 : icFil == 2 ? 6000 : 3000);
                default:
                    if (icWidth < 0) return icMode == 0x03 || icMode == 0x07 ? (icFil == 1 ? 1200 : icFil == 2 ? 500 : 250) : (icFil == 1 ? 3000 : icFil == 2 ? 2400 : 1800);
                    return icWidth <= 9 ? 50 + icWidth * 50 : 600 + (icWidth - 10) * 100;
            }
        }

        int IcK3Mode()
        {
            switch (icMode)
            {
                case 0x00: return icData ? 9 : 1;
                case 0x01: return icData ? 6 : 2;
                case 0x02: return 5;
                case 0x03: return 3;
                case 0x04: return 8;   // RTTY
                case 0x05: return 4;
                case 0x07: return 7;
                case 0x08: return 8;   // RTTY-R
                default: return 2;
            }
        }

        static int MeterSwr(int v)
        {
            // 0 = 1,0  48 = 1,5  80 = 2,0  120 = 3,0 (Icom-Tabelle), darüber grob
            double swr = v <= 48 ? 1.0 + v / 48.0 * 0.5 : v <= 80 ? 1.5 + (v - 48) / 32.0 * 0.5 : v <= 120 ? 2.0 + (v - 80) / 40.0 : 3.0 + (v - 120) / 45.0;
            return (int)Math.Round(Math.Min(9.9, swr) * 10);
        }

        static int MeterPoPercent(int v)
        {
            // 0 = 0 %, 143 = 50 %, 213 = 100 %
            double p = v <= 143 ? v / 143.0 * 50 : 50 + (v - 143) / 70.0 * 50;
            return (int)Math.Round(Math.Max(0, Math.Min(120, p)));
        }

        List<string> IcIn(byte[] d)
        {
            var o = new List<string>();
            var s = State;
            if (d.Length == 0) return o;
            byte c = d[0];
            int v;
            switch (c)
            {
                case 0x00: case 0x03:   // Frequenz (00 = Transceive-Meldung)
                    {
                        long f = FromBcdFreq(d, 1);
                        if (f > 0)
                        {
                            o.Add("FA" + f.ToString("00000000000", Ci));
                            int bn = BandOf(f);
                            if (bn >= 0) { o.Add("BN" + D(bn, 2)); icBandFreq[bn] = f; }
                        }
                    }
                    break;
                case 0x25:
                    if (d.Length >= 7 && d[1] == 0x01) { long f = FromBcdFreq(d, 2); if (f > 0) o.Add("FB" + f.ToString("00000000000", Ci)); }
                    else if (d.Length >= 7 && d[1] == 0x00) { long f = FromBcdFreq(d, 2); if (f > 0) o.Add("FA" + f.ToString("00000000000", Ci)); }
                    break;
                case 0x01: case 0x04:   // Modus + Filter
                    if (d.Length >= 2)
                    {
                        icMode = d[1];
                        if (d.Length >= 3) { icFil = d[2]; lock (hold) if (!Held("FIL")) s.FilSlot = Math.Max(1, Math.Min(3, (int)icFil)); }
                        if (icMode != 0x00 && icMode != 0x01 && icMode != 0x02 && icMode != 0x05) icData = false;
                        o.Add("MD" + IcK3Mode()); o.Add("BW" + D(Math.Min(9999, IcBwHz() / 10), 4));
                    }
                    break;
                case 0x1A:
                    if (d.Length >= 3 && d[1] == 0x03) { icWidth = FromBcd(d[2]); o.Add("BW" + D(Math.Min(9999, IcBwHz() / 10), 4)); }
                    else if (d.Length >= 3 && d[1] == 0x06) { icData = d[2] > 0; o.Add("MD" + IcK3Mode()); }
                    break;
                case 0x15:
                    if (d.Length >= 4)
                    {
                        v = FromBcd2(d, 2);
                        if (d[1] == 0x02) o.Add("SM" + D(v <= 120 ? (int)Math.Round(v * 9 / 120.0) : 9 + (int)Math.Round((v - 120) * 12 / 121.0), 4));
                        else if (d[1] == 0x11)
                        {
                            int w = MeterPoPercent(v) * FtMaxW / 100;
                            o.Add("BG" + D(Math.Min(12, w / (FtMaxW > 150 ? 20 : 10)), 2) + "T");
                        }
                        else if (d[1] == 0x12) o.Add("SW" + D(MeterSwr(v), 3));
                    }
                    break;
                case 0x1C:
                    if (d.Length >= 3 && d[1] == 0x00) o.Add("TQ" + (d[2] > 0 ? "1" : "0"));
                    else if (d.Length >= 3 && d[1] == 0x01) lock (hold) if (!Held("ATU")) s.Atu = d[2] > 0;
                    break;
                case 0x14:
                    if (d.Length >= 4)
                    {
                        v = FromBcd2(d, 2);
                        switch (d[1])
                        {
                            case 0x01: o.Add("AG" + D(v, 3)); break;
                            case 0x02: o.Add("RG" + D(Scale(v, 255, 250), 3)); break;
                            case 0x03: o.Add("SQ" + D(Scale(v, 255, 29), 3)); break;
                            case 0x09: o.Add("CW" + D((300 + (int)Math.Round(v * 600 / 255.0)) / 10, 2)); break;
                            case 0x0A: o.Add("PC" + D(Scale(v, 255, FtMaxW), 3)); break;
                            case 0x0B: o.Add("MG" + D(Scale(v, 255, 60), 3)); break;
                            case 0x0C: o.Add("KS" + D(6 + Scale(v, 255, 42), 3)); break;
                            case 0x0E: o.Add("CP" + D(Scale(v, 255, 40), 3)); break;
                            case 0x12: lock (hold) if (!Held("NL")) { s.NbDsp = s.Nb ? Math.Max(1, Scale(v, 255, 21)) : 0; s.NbIf = 0; } break;
                            case 0x15: o.Add("ML" + D(Scale(v, 255, 60), 3)); break;
                        }
                    }
                    break;
                case 0x11: if (d.Length >= 2) { icAtt = d[1]; o.Add("RA0" + (d[1] > 0 ? "1" : "0")); } break;
                case 0x16:
                    if (d.Length >= 3)
                    {
                        bool on = d[2] > 0;
                        lock (hold)
                            switch (d[1])
                            {
                                case 0x02: if (!Held("PA")) { s.PreLvl = Math.Min(2, (int)d[2]); s.Pre = d[2] > 0; } break;
                                case 0x22: o.Add("NB" + (on ? "1" : "0")); break;
                                case 0x12: o.Add("GT" + (d[2] == 0x01 ? "002" : d[2] == 0x02 ? "003" : "004")); break;
                                case 0x40: if (!Held("NR")) s.Nr = on; break;
                                case 0x41: if (!Held("NT")) s.Notch = on; break;
                                case 0x48: if (!Held("NT")) s.ManNotch = on; break;
                                case 0x47: if (!Held("QSK")) s.Qsk = d[2] == 0x02; break;
                                case 0x46: o.Add("VX" + (on ? "1" : "0")); break;
                                case 0x50: o.Add("LK" + (on ? "1" : "0")); break;
                                case 0x44: if (!on) o.Add("CP000"); break;
                            }
                    }
                    break;
                case 0x21:
                    if (d.Length >= 5 && d[1] == 0x00)
                    {
                        int off = FromBcd(d[2]) + FromBcd(d[3]) * 100;
                        if (d[4] == 1) off = -off;
                        lock (hold) if (!Held("RO")) s.RitOffset = off;
                    }
                    else if (d.Length >= 3 && d[1] == 0x01) o.Add("RT" + (d[2] > 0 ? "1" : "0"));
                    else if (d.Length >= 3 && d[1] == 0x02) lock (hold) s.Xit = d[2] > 0;
                    break;
                case 0x0F: if (d.Length >= 2) lock (hold) if (!Held("FT")) s.Split = d[1] == 0x01; break;
                case 0x19: if (d.Length >= 3 && d[1] == 0x00) o.Add("RVM" + (d[2] == 0x94 ? "IC-7300" : "Icom") + " (CI-V " + d[2].ToString("X2") + "h)"); break;
                case 0x27: if (d.Length >= 2 && d[1] == 0x00) IcScopeFrame(d); break;
            }
            return o;
        }

        /// <summary>Scope-Wellenform: 27 00 [Haupt/Sub] [Teil] [Teile] … (Teil 1: Modus, Frequenz, Spanne, Bereichsüberschreitung).</summary>
        void IcScopeFrame(byte[] d)
        {
            if (d.Length < 5) return;
            int seq = FromBcd(d[3]), max = FromBcd(d[4]);
            int p = 5;
            if (seq == 1)
            {
                if (d.Length < 5 + 12) return;
                int mode = d[5];
                long f1 = FromBcdFreq(d, 6), f2 = FromBcdFreq(d, 11);
                if (mode == 0x00 || mode == 0x02) { icScopeLo = f1 - f2; icScopeHi = f1 + f2; }   // Center: Mitte ± Spanne
                else { icScopeLo = f1; icScopeHi = f2; }                                          // Fixed: Grenzen
                icScopeLen = 0; icScopeNext = 2;
                if (icScopeBuf == null) icScopeBuf = new byte[1024];
                bool oor = d[16] != 0;
                p = 17;
                if (oor) { icScopeNext = -1; return; }
            }
            else
            {
                if (seq != icScopeNext) { icScopeNext = -1; return; }   // Teil fehlt → Zeile verwerfen
                icScopeNext = seq + 1;
            }
            if (icScopeBuf == null) return;
            for (int i = p; i < d.Length && icScopeLen < icScopeBuf.Length; i++) icScopeBuf[icScopeLen++] = d[i];
            if (seq == max && icScopeLen > 10 && icScopeHi > icScopeLo)
            {
                var vals = new byte[icScopeLen];
                Array.Copy(icScopeBuf, vals, icScopeLen);
                var h = ScopeData;
                if (h != null) h(vals, icScopeLo, icScopeHi);
                icScopeNext = -1;
            }
        }

        /// <summary>Verbindungstest für den IC-7300 (Setup).</summary>
        public static string ProbeIc(string name, int baud, bool rtsDtrOff, byte addr)
        {
            ICatLink p = null;
            try
            {
                p = CatLinks.Create(name, baud, rtsDtrOff);
                p.Open();
                p.DiscardIn();
                p.Write(new byte[] { 0xFE, 0xFE, addr, IcMe, 0x19, 0x00, 0xFD });
                Thread.Sleep(60);
                p.Write(new byte[] { 0xFE, 0xFE, addr, IcMe, 0x03, 0xFD });
                var buf = new List<byte>();
                var end = DateTime.Now.AddMilliseconds(1200);
                long freq = -1; int id = -1;
                while (DateTime.Now < end && (freq < 0 || id < 0))
                {
                    int n = p.Available;
                    if (n > 0) { var b = new byte[n]; int g = p.Read(b, 0, n); for (int i = 0; i < g; i++) buf.Add(b[i]); }
                    else Thread.Sleep(20);
                    for (int i = 0; i + 5 < buf.Count; i++)
                    {
                        if (buf[i] != 0xFE || buf[i + 1] != 0xFE || buf[i + 3] != addr) continue;
                        int e = buf.IndexOf(0xFD, i);
                        if (e < 0) break;
                        if (buf[i + 4] == 0x19 && e - i >= 7) id = buf[i + 6];
                        if (buf[i + 4] == 0x03 && e - i >= 10) freq = FromBcdFreq(buf.GetRange(i + 5, 5).ToArray(), 0);
                    }
                }
                if (buf.Count == 0) return Lng.T("Keine Antwort. Baudrate (IC-7300: CI-V USB Baud Rate), CI-V-Adresse und Kabel prüfen.");
                if (id < 0 && freq < 0) return Lng.T("Daten empfangen, aber keine passende Antwort – CI-V-Adresse prüfen.");
                var r = new StringBuilder(Lng.T("IC-7300 antwortet.\r\n"));
                if (id >= 0) r.Append("CI-V: " + id.ToString("X2") + "h" + (id == 0x94 ? " (IC-7300)" : "") + "\r\n");
                if (freq > 0) r.Append("VFO: " + (freq / 1000.0).ToString("0.00", Ci) + " kHz\r\n");
                if (baud < 115200) r.Append(Lng.T("Hinweis: Für die Scope-Daten 115200 Baud verwenden."));
                return r.ToString();
            }
            catch (Exception ex) { return Lng.T("Fehler: ") + ex.Message; }
            finally { if (p != null) p.Dispose(); }
        }
    }
}
