using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace K3Control
{
    /// <summary>
    /// Yaesu FT-2000: Übersetzung zwischen den intern verwendeten K3-Befehlen und dem FT-2000-CAT
    /// (FT-2000 Series CAT Operation Reference Book). Alles Übrige – Zustand, Halten nach Bedienung,
    /// Panel, Flex-Emulation, Web – arbeitet unverändert mit den K3-Befehlen.
    ///
    /// Abweichungen/Näherungen:
    ///  • Frequenz 8-stellig (K3: 11)        • S-Meter 0–255 → K3-Skala 0–21 (S9 ≈ 120)
    ///  • Leistung PC 0–255 (Rohwert)          • Bandbreite: WIDTH (SH 00–31) + NARROW (NA) → geschätzte Hz
    ///  • Band: BS setzen, Band-Anzeige aus der Frequenz   • Kein freier CW-Text über CAT (nur Keyer-Speicher)
    /// </summary>
    public partial class K3Cat
    {
        /// <summary>true = Yaesu FT-2000 statt Elecraft K3.</summary>
        public bool Ft;
        /// <summary>Höchstleistung des FT-2000 (100 W; FT-2000D 200 W) für die Umrechnung von PC/PO.</summary>
        public int FtMaxW = 100;

        /// <summary>Nach PS0 (Aus) gesetzt, bis das Gerät wieder antwortet.</summary>
        public volatile bool PoweredOff;
        /// <summary>Zeitpunkt des letzten TUNE (FT-2000: Tuner-Abstimmung).</summary>
        public DateTime TuneStart = DateTime.MinValue;
        volatile bool ftTuning;
        /// <summary>FT-2000: Tuner stimmt gerade ab (für die Anzeige der TUNE-Taste).</summary>
        public bool Tuning
        {
            get
            {
                double t = (DateTime.Now - TuneStart).TotalSeconds;
                return t < 30 && (t < 2 || ftTuning || State.Tx);
            }
        }

        /// <summary>FT-2000 einschalten. Im ausgeschalteten Zustand weckt das erste Zeichen nur die CAT-Schnittstelle,
        /// daher wird PS1 nach gut einer Sekunde wiederholt.</summary>
        public void PowerOn()
        {
            Send("PS1;");
            if (Ic) { RefreshSoon(); return; }   // IC-7300: Präambel + 18 01 genügt
            new System.Threading.Thread(() => { System.Threading.Thread.Sleep(1200); Send("PS1;"); RefreshSoon(); }) { IsBackground = true }.Start();
        }

        /// <summary>FT-2000 ausschalten.</summary>
        public void PowerOff() { PoweredOff = true; poweredOffAt = DateTime.Now; Send("PS0;"); Dirty = true; }
        DateTime poweredOffAt;

        int ftSh = 16, ftNa = 0;   // Breitenregler und Narrow für die Bandbreitenschätzung
        int ftAnt = 1;
        static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

        // K3-Modus ↔ FT-2000-Modus
        static char K3ToFtMode(int k3)
        {
            switch (k3)
            {
                case 1: return '1'; case 2: return '2'; case 3: return '3'; case 4: return '4'; case 5: return '5';
                case 6: return 'C';  // DATA → PKT-U
                case 7: return '7';  // CW-REV → CW-R
                case 9: return '8';  // DATA-REV → PKT-L
                default: return '2';
            }
        }
        static int FtToK3Mode(char c)
        {
            switch (c)
            {
                case '1': return 1; case '2': return 2; case '3': return 3; case '4': return 4; case '5': return 5;
                case '6': return 6;  // FSK (RTTY-L)
                case '7': return 7;
                case '8': return 9;  // PKT-L
                case '9': return 6;  // FSK-R
                case 'A': case 'B': return 4;  // PKT-FM, FM-N
                case 'C': return 6;  // PKT-U
                default: return -1;
            }
        }

        static int BandOf(long hz)
        {
            double m = hz / 1e6;
            if (m < 2.1) return 0; if (m < 4.1) return 1; if (m < 5.6) return 2; if (m < 7.4) return 3;
            if (m < 10.5) return 4; if (m < 14.6) return 5; if (m < 18.3) return 6; if (m < 21.6) return 7;
            if (m < 25.1) return 8; if (m < 30) return 9; if (m >= 49 && m < 55) return 10;
            return -1;
        }

        static string D(int v, int n) { return Math.Max(0, v).ToString(new string('0', n), Ci); }
        static int Scale(int v, int fromMax, int toMax) { return (int)Math.Round(Math.Max(0, Math.Min(fromMax, v)) * (double)toMax / fromMax); }

        // Bandbreite über den WIDTH-Regler (SH 00–31, 16 = 12-Uhr-Stellung = 2,4 kHz).
        // NARROW wird nicht verwendet: es schaltet auf eine feste Menü-Breite um, mit der WIDTH dann anders wirkt.
        // Stufen nach den im Handbuch genannten Breiten – Zuordnung je Stellung bitte am Gerät prüfen.
        static readonly int[] WidthCw =   // CW / RTTY / PKT: 25 Hz … 2,4 kHz
            { 25, 25, 25, 25, 25, 50, 100, 200, 300, 400, 500, 800, 1200, 1400, 1700, 2000, 2400,
              2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400, 2400 };
        static readonly int[] WidthSsb =  // SSB: 200 Hz … 4 kHz
            { 200, 200, 200, 200, 200, 400, 600, 850, 1100, 1350, 1500, 1650, 1800, 1950, 2100, 2250, 2400,
              2500, 2600, 2700, 2800, 2900, 3000, 3200, 3400, 3600, 3800, 4000, 4000, 4000, 4000, 4000 };
        bool FtNarrowTable { get { int m = State.Mode; return m == 3 || m == 7 || m == 6 || m == 9; } }
        int FtBwHz()
        {
            if (ftNa > 0) return FtNarrowTable ? 500 : 1800;   // NAR eingeschaltet (am Gerät): Werksvorgabe
            var t = FtNarrowTable ? WidthCw : WidthSsb;
            return t[Math.Max(0, Math.Min(31, ftSh))];
        }
        int FtShFor(int hz)
        {
            var t = FtNarrowTable ? WidthCw : WidthSsb;
            int best = 16, bd = int.MaxValue;
            for (int i = 0; i < t.Length; i++)
            {
                int d = Math.Abs(t[i] - hz);
                // bei gleichen Breiten die Stellung nahe der Mitte nehmen
                if (d < bd || (d == bd && Math.Abs(i - 16) < Math.Abs(best - 16))) { bd = d; best = i; }
            }
            return best;
        }

        // ------------------------------------------------------------------ K3 → FT-2000
        string FtOut(string k3)
        {
            var sb = new StringBuilder();
            foreach (var raw in k3.Split(';'))
            {
                if (raw.Length < 2) continue;
                string c = raw.Substring(0, 2), a = raw.Substring(2);
                var s = State;
                // Tastenbefehle zuerst (SWT../SWH.. beginnen wie die SWR-Abfrage „SW“)
                if (raw.StartsWith("SWT") || raw.StartsWith("SWH")) { sb.Append(FtSwitch(raw)); continue; }
                switch (c)
                {
                    case "FA": case "FB":
                        if (a.Length == 0) sb.Append(c + ";");
                        else { long f; if (long.TryParse(a, out f)) sb.Append(c + D((int)Math.Min(99999999, f), 8) + ";"); }
                        break;
                    case "MD": sb.Append(a.Length == 0 ? "MD0;" : "MD0" + K3ToFtMode(Num(a, 0, 1)) + ";"); break;
                    case "BW":
                        if (a.Length == 0) sb.Append("SH0;NA0;");
                        else
                        {
                            int hz = Num(a, 0, 4) * 10;
                            ftNa = 0; ftSh = FtShFor(hz);
                            sb.Append("NA00;SH0" + D(ftSh, 2) + ";");
                        }
                        break;
                    case "SM": sb.Append("SM0;"); break;
                    case "TQ": sb.Append("TX;"); break;
                    case "TX": sb.Append("TX1;"); break;
                    case "RX": sb.Append("TX0;"); break;
                    case "BG": sb.Append("RM5;"); break;
                    case "SW": sb.Append("RM6;"); break;
                    case "PC": sb.Append(a.Length == 0 ? "PC;" : "PC" + D(Scale(Num(a, 0, 3), FtMaxW, 255), 3) + ";"); break;
                    case "BN": if (a.Length > 0) { int bn = Num(a, 0, 2); if (bn >= 0 && bn <= 10) sb.Append("BS" + D(bn, 2) + ";"); } break;
                    case "PA": sb.Append(a.Length == 0 ? "PA0;" : "PA0" + Math.Max(0, Math.Min(2, Num(a, 0, 1))) + ";"); break;       // 0 IPO, 1 AMP1, 2 AMP2
                    case "RA": sb.Append(a.Length == 0 ? "RA0;" : "RA0" + Math.Max(0, Math.Min(3, Num(a, 0, 2))) + ";"); break;       // 0 aus, 1–3 = 6/12/18 dB
                    case "NB": sb.Append(a.Length == 0 ? "NB0;" : "NB0" + (Num(a, 0, 1) > 0 ? "1" : "0") + ";"); break;
                    case "AN":
                        if (a.Length == 0) sb.Append("AN0;");
                        else { int n = Num(a, 0, 1); if (n == 1 || n == 2) { ftAnt = n; sb.Append("AN0" + n + ";"); } }
                        break;
                    case "AR":
                        // RX ANT: „5“ schaltet die Empfangsantenne zu, Antennennummer stellt sie zurück
                        if (a.Length > 0) sb.Append(Num(a, 0, 1) > 0 ? "AN05;" : "AN0" + ftAnt + ";");
                        break;
                    case "IF": sb.Append("IF;"); break;
                    case "DS": sb.Append("NR0;BC0;BP00;CO00;AC;BI;FT;"); break;   // Statusflags statt K3-Display
                    case "KS": sb.Append(a.Length == 0 ? "KS;" : "KS" + D(Math.Max(4, Math.Min(60, Num(a, 0, 3))), 3) + ";"); break;
                    case "AG": sb.Append(a.Length == 0 ? "AG0;" : "AG0" + D(Math.Min(255, Num(a, 0, 3)), 3) + ";"); break;
                    case "RG": sb.Append(a.Length == 0 ? "RG0;" : "RG0" + D(Scale(Num(a, 0, 3), 250, 255), 3) + ";"); break;
                    case "SQ": sb.Append(a.Length == 0 ? "SQ0;" : "SQ0" + D(Scale(Num(a, 0, 3), 29, 255), 3) + ";"); break;
                    case "GT":
                        if (a.Length == 0) sb.Append("GT0;");
                        else { int g = Num(a, 0, 3); sb.Append("GT0" + (g == 0 ? "0" : g <= 2 ? "1" : g == 3 ? "2" : "3") + ";"); }   // K3 002 FAST, 003 MID, 004 SLOW
                        break;
                    case "AP": if (a.Length > 0) sb.Append("CO000" + (Num(a, 0, 1) > 0 ? "02" : "00") + ";"); break;
                    case "CW": sb.Append("KP;"); break;
                    case "MG": sb.Append(a.Length == 0 ? "MG;" : "MG" + D(Scale(Num(a, 0, 3), 60, 255), 3) + ";"); break;
                    case "CP":
                        if (a.Length == 0) sb.Append("PL;PR;");
                        else { int v = Num(a, 0, 3); sb.Append("PL" + D(Scale(v, 40, 255), 3) + ";PR" + (v > 0 ? "1" : "0") + ";"); }
                        break;
                    case "ML": sb.Append(a.Length == 0 ? "ML1;" : "ML1" + D(Math.Max(1, Scale(Num(a, 0, 3), 60, 255)), 3) + ";"); break;
                    case "VX": case "LK": case "RT": case "XT": case "RC": case "PS": sb.Append(raw + ";"); break;
                    case "RU": case "RD": sb.Append(c + "0010;"); break;
                    case "RO":
                        {
                            int off = Num(a, 1, 4); if (off < 0) break;
                            sb.Append("RC;");
                            if (off > 0) sb.Append((a.StartsWith("-") ? "RD" : "RU") + D(Math.Min(9999, off), 4) + ";");
                        }
                        break;
                    case "FT": sb.Append(a.Length == 0 ? "FT;" : "FT3;"); break;        // Split ein: Senden auf VFO B
                    case "FR": sb.Append("FT2;"); break;                                 // Split aus: Senden auf VFO A
                    case "AI": sb.Append("AI0;"); break;
                    case "RV": sb.Append("ID;"); break;
                    default:
                        // K31, IC, TM, NL, IS, SB, DV, DT, XF, LN, KY, …: beim FT-2000 nicht vorhanden
                        break;
                }
            }
            return sb.ToString();
        }

        string FtSwitch(string sw)
        {
            var s = State;
            switch (sw)
            {
                case "SWT11": return "SV;";                                  // A/B tauschen
                case "SWT13": return "AB;";                                  // A → B
                case "SWH16": case "SWT19": TuneStart = DateTime.Now; ftTuning = true; return "AC001;AC002;";   // Tuner ein und abstimmen
                // Umschalter: Zustand sofort umstellen (Hold setzt der Aufrufer), dann den neuen Wert senden
                case "SWH19": s.Atu = !s.Atu; Dirty = true; return "AC00" + (s.Atu ? "1" : "0") + ";";            // Tuner ein/aus
                case "SWH10": s.Qsk = !s.Qsk; Dirty = true; return "BI" + (s.Qsk ? "1" : "0") + ";";              // Break-in
                case "SWT32": s.Notch = !s.Notch; Dirty = true; return "BC0" + (s.Notch ? "1" : "0") + ";";       // Auto-Notch (DNF)
                case "SWH32": s.ManNotch = !s.ManNotch; Dirty = true; return "BP00" + (s.ManNotch ? "001" : "000") + ";";
                case "SWT34": return "NR0" + (s.Nr ? "1" : "0") + ";";       // DNR (ToggleNr hat schon umgestellt)
                case "SWH27": return "GT00;";                                // AGC aus
                default: return "";
            }
        }

        // ------------------------------------------------------------------ FT-2000 → K3
        /// <summary>Antwort des FT-2000 in K3-Antworten umsetzen; Statusflags werden direkt übernommen.</summary>
        List<string> FtIn(string t)
        {
            var o = new List<string>();
            if (t.Length < 2) return o;
            string c = t.Substring(0, 2);
            var s = State;
            int v;
            switch (c)
            {
                case "FA": case "FB":
                    {
                        long f; if (t.Length >= 10 && long.TryParse(t.Substring(2, 8), out f))
                        {
                            o.Add(c + f.ToString("00000000000", Ci));
                            if (c == "FA") { int bn = BandOf(f); if (bn >= 0) o.Add("BN" + D(bn, 2)); }
                        }
                    }
                    break;
                case "MD": if (t.Length >= 4) { int m = FtToK3Mode(t[3]); if (m > 0) { o.Add("MD" + m); o.Add("BW" + D(FtBwHz() / 10, 4)); } } break;
                case "SH": v = Num(t, 3, 2); if (v >= 0) { ftSh = v; o.Add("BW" + D(FtBwHz() / 10, 4)); } break;
                case "NA": v = Num(t, 3, 1); if (v >= 0) { ftNa = v; o.Add("BW" + D(FtBwHz() / 10, 4)); } break;
                case "SM":
                    v = Num(t, 3, 3);
                    if (v >= 0) o.Add("SM" + D(v <= 120 ? (int)Math.Round(v * 9 / 120.0) : 9 + (int)Math.Round((v - 120) * 12 / 135.0), 4));
                    break;
                case "TX": v = Num(t, 2, 1); if (v >= 0) o.Add("TQ" + (v > 0 ? "1" : "0")); break;
                case "RM":
                    if (t.Length >= 6)
                    {
                        int which = t[2] - '0'; v = Num(t, 3, 3);
                        if (which == 5 && v >= 0)
                        {
                            // PO 0–255 ≈ 0–100 W → K3-Balken (Watt pro Balken wie im Panel)
                            int w = Scale(v, 255, FtMaxW);
                            o.Add("BG" + D(Math.Min(12, w / (FtMaxW > 150 ? 20 : 10)), 2) + "T");
                        }
                        else if (which == 6 && v >= 0)
                        {
                            // SWR-Anzeige ist nicht linear und nicht dokumentiert – grobe Näherung
                            double swr = 1.0 + v / 255.0 * 4.0;
                            o.Add("SW" + D((int)Math.Round(swr * 10), 3));
                        }
                    }
                    break;
                case "PC": v = Num(t, 2, 3); if (v >= 0) o.Add("PC" + D(Scale(v, 255, FtMaxW), 3)); break;
                case "PA": v = Num(t, 3, 1); if (v >= 0) lock (hold) if (!Held("PA")) { s.PreLvl = Math.Min(2, v); s.Pre = v > 0; } break;
                case "RA": v = Num(t, 3, 1); if (v >= 0) lock (hold) if (!Held("RA")) { s.AttLvl = Math.Min(3, v); s.Att = v > 0; } break;
                case "NB": v = Num(t, 3, 1); if (v >= 0) o.Add("NB" + (v > 0 ? "1" : "0")); break;
                case "AN":
                    if (t.Length >= 5)
                    {
                        int a = t[3] - '0', r = t[4] - '0';
                        if (a == 1 || a == 2) { ftAnt = a; o.Add("AN" + a); }
                        if (r == 0 || r == 1) o.Add("AR" + r);
                    }
                    break;
                case "IF":
                    // IF ccc ffffffff ±oooo r x m v t tt s
                    if (t.Length >= 2 + 3 + 8 + 5 + 3)
                    {
                        lock (hold)
                        {
                            if (!Held("RO")) { int off = Num(t, 14, 4); if (off >= 0) s.RitOffset = t[13] == '-' ? -off : off; }
                            if (!Held("RT")) s.Rit = t[18] == '1';
                            s.Xit = t[19] == '1';
                        }
                    }
                    break;
                case "NR": v = Num(t, 3, 1); if (v >= 0) lock (hold) if (!Held("NR")) s.Nr = v > 0; break;
                case "BC": v = Num(t, 3, 1); if (v >= 0) lock (hold) if (!Held("NT")) s.Notch = v > 0; break;
                case "BP": if (t.Length >= 7 && t[3] == '0') { v = Num(t, 4, 3); lock (hold) if (!Held("NT")) s.ManNotch = v > 0; } break;
                case "CO": if (t.Length >= 7 && t[3] == '0') { v = Num(t, 4, 3); lock (hold) if (!Held("AP")) s.Apf = v == 2; } break;
                case "AC": v = Num(t, 4, 1); if (v >= 0) { ftTuning = v == 2; lock (hold) if (!Held("ATU")) s.Atu = v > 0; } break;
                case "BI": v = Num(t, 2, 1); if (v >= 0) lock (hold) if (!Held("QSK")) s.Qsk = v > 0; break;
                case "FT": v = Num(t, 2, 1); if (v >= 0) lock (hold) if (!Held("FT")) s.Split = v == 1; break;
                case "AG": v = Num(t, 3, 3); if (v >= 0) o.Add("AG" + D(v, 3)); break;
                case "RG": v = Num(t, 3, 3); if (v >= 0) o.Add("RG" + D(Scale(v, 255, 250), 3)); break;
                case "SQ": v = Num(t, 3, 3); if (v >= 0) o.Add("SQ" + D(Scale(v, 255, 29), 3)); break;
                case "GT": v = Num(t, 3, 1); if (v >= 0) o.Add("GT" + (v == 0 ? "000" : v == 1 || v == 4 ? "002" : v == 2 || v == 5 ? "003" : "004")); break;
                case "KP": v = Num(t, 2, 2); if (v >= 0) o.Add("CW" + D((300 + v * 50) / 10, 2)); break;
                case "MG": v = Num(t, 2, 3); if (v >= 0) o.Add("MG" + D(Scale(v, 255, 60), 3)); break;
                case "PL": v = Num(t, 2, 3); if (v >= 0) o.Add("CP" + D(Scale(v, 255, 40), 3)); break;
                case "ML": if (t.Length >= 6 && t[2] == '1') { v = Num(t, 3, 3); if (v >= 0) o.Add("ML" + D(Scale(v, 255, 60), 3)); } break;
                case "KS": case "VX": case "LK": case "RT": case "XT": o.Add(t); break;
                case "ID":
                    v = Num(t, 2, 4);
                    o.Add("RVM" + (v == 252 ? "FT-2000D" : "FT-2000") + (v > 0 ? " (ID " + D(v, 4) + ")" : ""));
                    break;
            }
            return o;
        }

        /// <summary>Verbindungstest für den FT-2000 (Setup).</summary>
        public static string ProbeFt(string name, int baud, bool rtsDtrOff)
        {
            ICatLink p = null;
            try
            {
                p = CatLinks.Create(name, baud, rtsDtrOff);
                p.Open();
                p.DiscardIn();
                p.Write(Encoding.ASCII.GetBytes("ID;FA;"));
                var sb = new StringBuilder();
                var end = DateTime.Now.AddMilliseconds(1200);
                while (DateTime.Now < end)
                {
                    int n = p.Available;
                    if (n > 0) { var b = new byte[n]; int g = p.Read(b, 0, n); for (int i = 0; i < g; i++) sb.Append((char)b[i]); }
                    else System.Threading.Thread.Sleep(20);
                    if (sb.ToString().Contains("FA") && sb.ToString().EndsWith(";")) break;
                }
                string all = sb.ToString();
                if (all.Length == 0) return Lng.T("Keine Antwort. Baudrate (FT-2000: Menü CAT RATE) und Kabel prüfen.");
                string id = Extract(all, "ID"), fa = Extract(all, "FA");
                var r = new StringBuilder(Lng.T("FT-2000 antwortet.\r\n"));
                if (id != null) r.Append("ID: " + id + (id == "0251" ? " (FT-2000)" : id == "0252" ? " (FT-2000D)" : "") + "\r\n");
                long f; if (fa != null && long.TryParse(fa, out f)) r.Append("VFO A: " + (f / 1000.0).ToString("0.00", Ci) + " kHz");
                return r.ToString();
            }
            catch (Exception ex) { return Lng.T("Fehler: ") + ex.Message; }
            finally { if (p != null) p.Dispose(); }
        }
    }
}
