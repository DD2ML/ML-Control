using System;
using System.Diagnostics;

namespace K3Control
{
    /// <summary>
    /// Zweite Panadapter-Quelle: Scope-Daten des Funkgeräts (IC-7300, CI-V 27 00) statt RTL-SDR.
    /// Die Wellenform (Werte 0–160 über die Scope-Spanne) wird auf die angeforderten Ausschnitte von
    /// Panel und Flex-Clients umgerechnet und wie RTL-Zeilen ausgeliefert.
    /// </summary>
    public partial class RtlPan
    {
        /// <summary>true = Daten kommen über PushScope vom Funkgerät, kein rtl_tcp.</summary>
        public bool ScopeFeed;
        /// <summary>Name der Quelle für die Anzeige.</summary>
        public string ScopeName = "IC-7300";

        volatile bool scopeRunning, scopeGot;
        readonly Stopwatch scopeSeen = new Stopwatch();
        readonly Stopwatch mainSeen = new Stopwatch();
        long scopeLo, scopeHi;

        /// <summary>Breiteste mögliche Scope-Spanne des IC-7300 (± 500 kHz).</summary>
        public const int ScopeMaxSpan = 1000000;

        void StartScope()
        {
            scopeGot = false; scopeSeen.Restart();
            Tuner = ScopeName + " Scope"; LastError = "";
            SampleRate = 1250000;   // begrenzt die wählbaren Spannen auf ≤ 1 MHz
            scopeRunning = true;
        }

        /// <summary>Gerade abgedeckter Frequenzbereich des Scopes (für die Anzeige).</summary>
        public long ScopeLo { get { return scopeLo; } }
        public long ScopeHi { get { return scopeHi; } }

        /// <summary>Benötigte Gesamtspanne des Geräte-Scopes, damit alle aktiven Ausschnitte abgedeckt sind (0 = keiner aktiv).</summary>
        public int ScopeNeed(long vfo)
        {
            if (!ScopeFeed || !scopeRunning || vfo <= 0) return 0;
            long need = 0;
            lock (reqLock)
            {
                if (mainSeen.IsRunning && mainSeen.ElapsedMilliseconds < 2000 && reqSpan > 0)
                    need = Math.Max(need, reqSpan + 2 * Math.Abs(reqCenter - vfo));
                if (auxSeen.ElapsedMilliseconds < 3000 && auxReqSpan > 0 && auxReqCenter > 0)
                    need = Math.Max(need, auxReqSpan + 2 * Math.Abs(auxReqCenter - vfo));
            }
            return (int)Math.Min(ScopeMaxSpan, need);
        }

        /// <summary>Eine Scope-Zeile vom Funkgerät (läuft im CAT-Thread).</summary>
        public void PushScope(byte[] vals, long lo, long hi)
        {
            if (!ScopeFeed || !scopeRunning || vals == null || vals.Length < 2 || hi <= lo) return;
            scopeLo = lo; scopeHi = hi;
            scopeGot = true; scopeSeen.Restart();
            if (Freeze) return;

            var db = new float[vals.Length];
            float floor = float.MaxValue;
            for (int i = 0; i < vals.Length; i++) { db[i] = -135f + vals[i] * 0.5f; if (db[i] < floor) floor = db[i]; }

            long mc, ac; int ms, msAvg, asp, aAvg; bool auxOn;
            lock (reqLock)
            {
                mc = reqCenter; ms = reqSpan; msAvg = reqAvg;
                ac = auxReqCenter; asp = auxReqSpan; aAvg = auxReqAvg;
                auxOn = auxSeen.ElapsedMilliseconds < 3000;
            }
            lock (outLock)
            {
                if (mc > 0 && ms > 0)
                {
                    var row = Resample(db, lo, hi, mc, ms, -999f);
                    main.rows.Enqueue(new PanRow { Db = row, Center = mc, Span = ms });
                    while (main.rows.Count > 8) main.rows.Dequeue();
                    Average(main, row, mc, ms, msAvg);
                }
                if (auxOn && ac > 0 && asp > 0)
                    Average(aux, Resample(db, lo, hi, ac, asp, floor), ac, asp, aAvg);
            }
        }

        static void Average(PanView v, float[] row, long c, int span, int avg)
        {
            if (v.avgSpec == null || v.avgCenter != c || v.avgSpan != span)
            {
                v.avgSpec = (float[])row.Clone(); v.avgCenter = c; v.avgSpan = span;
                return;
            }
            float a = 1f / Math.Max(1, avg);
            for (int i = 0; i < row.Length; i++)
            {
                if (row[i] < -900 || v.avgSpec[i] < -900) v.avgSpec[i] = row[i];
                else v.avgSpec[i] += (row[i] - v.avgSpec[i]) * a;
            }
        }

        /// <summary>Scope-Punkte auf DispBins Punkte des Ausschnitts umrechnen (breite Bins: Maximum, schmale: Interpolation).</summary>
        static float[] Resample(float[] db, long lo, long hi, long center, int span, float outside)
        {
            var o = new float[DispBins];
            int n = db.Length;
            double ppHz = n / (double)(hi - lo);
            double left = center - span / 2.0, step = (double)span / DispBins;
            for (int x = 0; x < DispBins; x++)
            {
                double f0 = left + x * step, f1 = f0 + step;
                double p0 = (f0 - lo) * ppHz, p1 = (f1 - lo) * ppHz;
                if (p1 <= 0 || p0 >= n) { o[x] = outside; continue; }
                int i0 = (int)Math.Floor(p0), i1 = (int)Math.Floor(p1);
                if (i1 > i0)
                {
                    float m = float.MinValue;
                    for (int i = Math.Max(0, i0); i <= Math.Min(n - 1, i1); i++) if (db[i] > m) m = db[i];
                    o[x] = m;
                }
                else
                {
                    double p = (p0 + p1) / 2 - 0.5;
                    int i = (int)Math.Floor(p); double fr = p - i;
                    if (i < 0) { o[x] = db[0]; continue; }
                    if (i >= n - 1) { o[x] = db[n - 1]; continue; }
                    o[x] = (float)(db[i] + (db[i + 1] - db[i]) * fr);
                }
            }
            return o;
        }
    }
}
