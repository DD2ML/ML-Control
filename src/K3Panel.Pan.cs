using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Panadapter im P3-Stil oberhalb der Frontplatte (Spektrum + Wasserfall).</summary>
    public partial class K3Panel
    {
        public const float PanHeight = 330f;
        public RtlPan Pan;

        public bool ShowPan { get { return cfg.PanShow && !cfg.IsFt2000; } }   // FT-2000: (noch) kein SDR
        public float PanH { get { return ShowPan ? PanHeight : 0f; } }

        // Geometrie (Design-Koordinaten im Panadapter-Bereich)
        // werden in ApplyPanGeometry je nach Anordnung gesetzt
        float PX0 = 110, PX1 = 952, PW = 842;
        float SY = 14, SH = 96, AXH = 18, WY = 128, WH = 150;
        float panW = DW, panHt = PanHeight;
        RectangleF panBezel, panArea;
        PointF panInfo = new PointF(22, 12);

        void ApplyPanGeometry(bool side, float height)
        {

            float bh = 26, gap, bw, bx, by;
            if (!side)
            {
                panW = DW; panHt = PanHeight;
                PX0 = 110; PX1 = 952; SY = 14; SH = 96; AXH = 18; WH = 150;
                WY = SY + SH + AXH;
                bw = 66; gap = 6; bx = PX0 + 4; by = WY + WH + 16;
                for (int i = 0; i < 4; i++) valueBoxes[i] = new RectangleF(966, SY - 2 + i * 68, 82, 60);
                panInfo = new PointF(22, 12);
            }
            else
            {
                panW = PanSideW; panHt = height;
                PX0 = 22; PX1 = panW - 110; SY = 14; SH = 120; AXH = 18;
                WY = SY + SH + AXH;
                by = panHt - 40;
                WH = by - 14 - WY;
                gap = 5; bx = PX0 - 6; bw = (panW - 12 - bx - 9 * gap) / 10f;
                for (int i = 0; i < 4; i++) valueBoxes[i] = new RectangleF(panW - 94, SY - 2 + i * 66, 82, 58);
                panInfo = new PointF(panW - 92, SY - 2 + 4 * 66 + 6);
            }
            PW = PX1 - PX0;
            panBezel = new RectangleF(PX0 - 8, SY - 6, PW + 16, SH + AXH + WH + 12);
            panArea = new RectangleF(PX0, SY, PW, SH + AXH + WH);
            for (int i = 0; i < panBtns.Count; i++) panBtns[i].R = new RectangleF(bx + i * (bw + gap), by, bw, bh);
        }

        static readonly int[] Spans = { 10000, 20000, 50000, 100000, 200000, 500000, 1000000, 1600000 };
        static readonly int[] Avgs = { 1, 2, 4, 8, 16 };

        readonly List<Btn> panBtns = new List<Btn>();
        RectangleF[] valueBoxes = new RectangleF[4];

        // Wasserfall
        const int WFW = RtlPan.DispBins, WFH = 200;
        readonly int[] wf = new int[WFW * WFH];
        Bitmap wfBmp;
        bool wfDirty;
        long wfCenter; int wfSpan; double wfFrac;
        readonly int[] palette = new int[256];

        // Spektrum
        float[] spec; long specCenter; int specSpan;
        float[] peak;
        long dispCenter;
        public bool AutoRefPending = true;

        void InitPan()
        {
            float bx = PX0 + 4, by = SY + SH + AXH + WH + 16, bw = 66, bh = 26, gap = 6;
            Action<string, Func<string>, Func<bool>, Action> add = (t, tf, on, click) =>
            {
                panBtns.Add(new Btn { R = new RectangleF(bx, by, bw, bh), Text = tf ?? (() => t), On = on, Click = click, AlwaysEnabled = true });
                bx += bw + gap;
            };
            add("SPAN −", null, () => false, () => StepSpan(-1));
            add("SPAN +", null, () => false, () => StepSpan(+1));
            add("REF −", null, () => false, () => { cfg.PanRef = Math.Max(-160, cfg.PanRef - 5); Invalidate(); });
            add("REF +", null, () => false, () => { cfg.PanRef = Math.Min(20, cfg.PanRef + 5); Invalidate(); });
            add("AUTO", null, () => false, AutoRef);
            add("RNG −", null, () => false, () => { cfg.PanRange = Math.Max(20, cfg.PanRange - 10); Invalidate(); });
            add("RNG +", null, () => false, () => { cfg.PanRange = Math.Min(140, cfg.PanRange + 10); Invalidate(); });
            add("AVG", null, () => cfg.PanAvg > 1, () =>
            {
                int i = Array.IndexOf(Avgs, cfg.PanAvg);
                cfg.PanAvg = Avgs[(i + 1) % Avgs.Length]; Invalidate();
            });
            add("", () => cfg.PanFixed ? "FIXED" : "CENTER", () => true, () => { cfg.PanFixed = !cfg.PanFixed; dispCenter = 0; Invalidate(); });
            add("PEAK", null, () => cfg.PanPeak, () => { cfg.PanPeak = !cfg.PanPeak; peak = null; Invalidate(); });

            layoutKey = ""; Relayout();
            BuildPalette();
            wfBmp = new Bitmap(WFW, WFH, PixelFormat.Format32bppRgb);
            ClearWaterfall();
        }

        void BuildPalette()
        {
            // schwarz → dunkelblau → blau → cyan/grün → gelb → rot → weiß
            int[][] st = { new[] { 0, 0, 0 }, new[] { 0, 0, 90 }, new[] { 0, 60, 200 }, new[] { 0, 200, 180 }, new[] { 60, 220, 40 }, new[] { 250, 230, 0 }, new[] { 255, 70, 0 }, new[] { 255, 255, 255 } };
            for (int i = 0; i < 256; i++)
            {
                double p = i / 255.0 * (st.Length - 1);
                int k = Math.Min(st.Length - 2, (int)p);
                double f = p - k;
                int r = (int)(st[k][0] + (st[k + 1][0] - st[k][0]) * f);
                int g = (int)(st[k][1] + (st[k + 1][1] - st[k][1]) * f);
                int b = (int)(st[k][2] + (st[k + 1][2] - st[k][2]) * f);
                palette[i] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }
        }

        void ClearWaterfall()
        {
            int c = palette[0];
            for (int i = 0; i < wf.Length; i++) wf[i] = c;
            wfDirty = true; wfFrac = 0;
        }

        void StepSpan(int dir)
        {
            int i = Array.IndexOf(Spans, cfg.PanSpan);
            if (i < 0) i = 3;
            i = Math.Max(0, Math.Min(Spans.Length - 1, i + dir));
            int max = Pan != null ? (int)(Pan.SampleRate * 0.85) : 1600000;
            while (i > 0 && Spans[i] > max) i--;
            cfg.PanSpan = Spans[i];
            dispCenter = 0; peak = null;
            ClearWaterfall();
            Invalidate();
        }

        void AutoRef()
        {
            if (spec == null) return;
            var s = (float[])spec.Clone();
            Array.Sort(s);
            float floor = s[s.Length / 2];
            cfg.PanRef = (int)Math.Round((floor + cfg.PanRange * 0.8) / 5.0) * 5;
            Invalidate();
        }

        // ------------------------------------------------------------------ Takt aus der UI (40 ms)
        public void PanTick()
        {
            if (!ShowPan || Pan == null) return;
            var st = cat.State;
            Pan.Freeze = st.Tx;
            long vfo = st.FreqA;
            int span = cfg.PanSpan;
            if (vfo > 0 && LinkOk)
            {
                if (!cfg.PanFixed || dispCenter == 0) dispCenter = vfo;
                else if (Math.Abs(vfo - dispCenter) > span * 0.45) dispCenter = vfo;
                Pan.Request(dispCenter, span, cfg.PanAvg);
            }
            if (dispCenter == 0) return;

            double hzpp = (double)span / WFW;
            if (wfSpan != span) { ClearWaterfall(); wfSpan = span; wfCenter = dispCenter; }
            if (wfCenter != dispCenter)
            {
                ShiftWaterfall((wfCenter - dispCenter) / hzpp);
                wfCenter = dispCenter;
                peak = null;
            }

            RtlPan.PanRow row;
            int got = 0;
            while (Pan.TryGetRow(out row))
            {
                if (row.Span != span) continue;
                AddRow(row.Db, (int)Math.Round((row.Center - dispCenter) / hzpp));
                got++;
            }
            long c; int sp;
            var s = Pan.GetSpectrum(out c, out sp);
            if (s != null && sp == span)
            {
                spec = s; specCenter = c; specSpan = sp;
                if (AutoRefPending) { AutoRefPending = false; AutoRef(); }
                if (cfg.PanPeak)
                {
                    int sh = (int)Math.Round((specCenter - dispCenter) / hzpp);
                    if (peak == null) { peak = new float[WFW]; for (int i = 0; i < WFW; i++) peak[i] = -999; }
                    for (int i = 0; i < WFW; i++)
                    {
                        int j = i - sh;
                        if (j >= 0 && j < WFW && s[j] > peak[i]) peak[i] = s[j];
                    }
                }
            }
            if (got > 0 || wfDirty) { UpdateWfBitmap(); Invalidate(); }
            else if (s != null) Invalidate();
        }

        void ShiftWaterfall(double px)
        {
            wfFrac += px;
            int sh = (int)Math.Round(wfFrac);
            if (sh == 0) return;
            wfFrac -= sh;
            int bg = palette[0];
            if (Math.Abs(sh) >= WFW) { ClearWaterfall(); return; }
            var tmp = new int[WFW];
            for (int y = 0; y < WFH; y++)
            {
                int o = y * WFW;
                for (int x = 0; x < WFW; x++)
                {
                    int src = x - sh;
                    tmp[x] = src >= 0 && src < WFW ? wf[o + src] : bg;
                }
                Array.Copy(tmp, 0, wf, o, WFW);
            }
            wfDirty = true;
        }

        void AddRow(float[] db, int shift)
        {
            Array.Copy(wf, 0, wf, WFW, WFW * (WFH - 1));
            float lo = cfg.PanRef - cfg.PanRange, rng = Math.Max(1, cfg.PanRange);
            for (int x = 0; x < WFW; x++)
            {
                int j = x - shift;
                if (j < 0 || j >= WFW) { wf[x] = palette[0]; continue; }
                int v = (int)((db[j] - lo) / rng * 255f);
                wf[x] = palette[v < 0 ? 0 : v > 255 ? 255 : v];
            }
            wfDirty = true;
        }

        void UpdateWfBitmap()
        {
            if (!wfDirty) return;
            var bd = wfBmp.LockBits(new Rectangle(0, 0, WFW, WFH), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                if (bd.Stride == WFW * 4) Marshal.Copy(wf, 0, bd.Scan0, wf.Length);
                else for (int y = 0; y < WFH; y++) Marshal.Copy(wf, y * WFW, IntPtr.Add(bd.Scan0, y * bd.Stride), WFW);
            }
            finally { wfBmp.UnlockBits(bd); }
            wfDirty = false;
        }

        // ------------------------------------------------------------------ Zeichnen
        void DrawPan(Graphics g)
        {
            var st = cat.State;
            int span = cfg.PanSpan;
            long c = dispCenter > 0 ? dispCenter : st.FreqA;
            float refDb = cfg.PanRef, rng = Math.Max(1, cfg.PanRange);

            // Trennlinie zur Frontplatte
            using (var p = new Pen(Color.FromArgb(70, 70, 70)))
            {
                switch (PanPos)
                {
                    case PanPosition.Rechts: g.DrawLine(p, 1, 8, 1, panHt - 8); break;
                    case PanPosition.Links: g.DrawLine(p, panW - 2, 8, panW - 2, panHt - 8); break;
                    case PanPosition.Unten: g.DrawLine(p, 0, 1, DW, 1); break;
                    default: g.DrawLine(p, 0, PanHeight - 1, DW, PanHeight - 1); break;
                }
            }

            // Links: Bezeichnung + Status
            using (var b = new SolidBrush(Color.FromArgb(225, 225, 225))) g.DrawString("PAN", fBrandSmall, b, panInfo.X, panInfo.Y);
            Color sc = Pan == null ? Color.Gray : Pan.Link == LinkState.Connected ? Color.FromArgb(60, 200, 90) : Pan.Link == LinkState.Error ? Color.FromArgb(230, 70, 60) : Color.FromArgb(230, 160, 40);
            using (var b = new SolidBrush(sc)) g.FillEllipse(b, panInfo.X + 2, panInfo.Y + 22, 9, 9);
            using (var b = new SolidBrush(Color.FromArgb(150, 160, 170)))
            {
                g.DrawString(Pan != null && Pan.ScopeFeed ? "SCOPE" : "SDR", fLbl, b, panInfo.X + 15, panInfo.Y + 20);
                if (Pan != null && Pan.ScopeFeed)
                {
                    g.DrawString(Pan.ScopeName, fLbl, b, panInfo.X, panInfo.Y + 38);
                    g.DrawString("CI-V 27", fLbl, b, panInfo.X, panInfo.Y + 52);
                    if (Pan.Link == LinkState.Connected && Pan.ScopeHi > Pan.ScopeLo)
                        g.DrawString("± " + FmtSpan((int)((Pan.ScopeHi - Pan.ScopeLo) / 2)), fLbl, b, panInfo.X, panInfo.Y + 66);
                }
                else if (Pan != null && Pan.Link == LinkState.Connected)
                {
                    g.DrawString(Pan.Tuner, fLbl, b, panInfo.X, panInfo.Y + 38);
                    g.DrawString(Pan.DirectActive ? "DIRECT Q" : "I/Q", fLbl, b, panInfo.X, panInfo.Y + 52);
                    g.DrawString("LO " + (Pan.LoHz / 1e6).ToString("0.000", CultureInfo.InvariantCulture), fLbl, b, panInfo.X, panInfo.Y + 66);
                }
            }

            using (var path = Round(panBezel, 8))
            using (var b = new SolidBrush(Color.FromArgb(8, 8, 8))) g.FillPath(b, path);
            g.FillRectangle(Brushes.Black, panArea);

            double hzpp = (double)span / WFW;
            double fLeft = c - span / 2.0;

            // Wasserfall
            if (wfBmp != null)
            {
                var im = g.InterpolationMode; var pm = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(wfBmp, new RectangleF(PX0, WY, PW, WH), new RectangleF(0, 0, WFW, WFH), GraphicsUnit.Pixel);
                g.InterpolationMode = im; g.PixelOffsetMode = pm;
            }

            // Raster
            using (var gp = new Pen(Color.FromArgb(55, 120, 140, 120), 1f))
            {
                for (int k = 1; k < 4; k++) { float y = SY + k * SH / 4; g.DrawLine(gp, PX0, y, PX1, y); }
            }
            // Frequenzachse
            g.FillRectangle(new SolidBrush(Color.FromArgb(17, 17, 17)), PX0, SY + SH, PW, AXH);
            double stepHz = NiceStep(span / 6.0);
            double first = Math.Ceiling(fLeft / stepHz) * stepHz;
            using (var gp = new Pen(Color.FromArgb(55, 120, 140, 120), 1f))
            using (var tb = new SolidBrush(Amber))
            using (var csf = new StringFormat { Alignment = StringAlignment.Center })
            {
                string fmt = stepHz < 1000 ? "0.0000" : "0.000";
                for (double f = first; f <= fLeft + span; f += stepHz)
                {
                    float x = (float)(PX0 + (f - fLeft) / span * PW);
                    g.DrawLine(gp, x, SY, x, SY + SH);
                    if (x > PX0 + 20 && x < PX1 - 20)
                        g.DrawString((f / 1e6).ToString(fmt, CultureInfo.InvariantCulture), fLbl, tb, x, SY + SH + 2, csf);
                }
            }

            // Durchlassbereich + VFO-Marke
            if (st.FreqA > 0 && LinkOk)
            {
                int bw = Math.Max(50, st.Bw * 10);
                double lo, hi;
                switch (st.Mode)
                {
                    case 1: lo = -bw - 100; hi = -100; break;     // LSB
                    case 2: case 6: case 8: case 9: lo = 100; hi = bw + 100; break; // USB / DATA / RTTY
                    default: lo = -bw / 2.0; hi = bw / 2.0; break;
                }
                float x0 = (float)(PX0 + (st.FreqA + lo - fLeft) / span * PW);
                float x1 = (float)(PX0 + (st.FreqA + hi - fLeft) / span * PW);
                if (x1 - x0 < 2) { float m = (x0 + x1) / 2; x0 = m - 1; x1 = m + 1; }
                var clip = g.Clip; g.SetClip(panArea);
                using (var b = new SolidBrush(Color.FromArgb(55, 120, 140, 255))) g.FillRectangle(b, x0, SY, x1 - x0, SH);
                float vx = (float)(PX0 + (st.FreqA - fLeft) / span * PW);
                using (var p = new Pen(Color.FromArgb(255, 64, 64), 1.5f)) g.DrawLine(p, vx, SY, vx, SY + SH);
                using (var b = new SolidBrush(Color.FromArgb(255, 64, 64)))
                    g.FillPolygon(b, new[] { new PointF(vx - 5, SY), new PointF(vx + 5, SY), new PointF(vx, SY + 7) });
                // VFO B (Split) als gelbe Marke
                if (st.Split && st.FreqB > 0)
                {
                    float bx = (float)(PX0 + (st.FreqB - fLeft) / span * PW);
                    using (var p = new Pen(Color.FromArgb(230, 200, 60), 1f) { DashStyle = DashStyle.Dash }) g.DrawLine(p, bx, SY, bx, SY + SH);
                }
                g.Clip = clip;
            }

            // Spektrum
            if (spec != null && specSpan == span)
            {
                int sh = (int)Math.Round((specCenter - c) / hzpp);
                var pts = new List<PointF>(WFW + 2);
                for (int x = 0; x < WFW; x++)
                {
                    int j = x - sh;
                    if (j < 0 || j >= WFW) continue;
                    float y = SY + SH * (refDb - spec[j]) / rng;
                    y = Math.Max(SY, Math.Min(SY + SH, y));
                    pts.Add(new PointF(PX0 + x * PW / WFW, y));
                }
                if (pts.Count > 2)
                {
                    var fill = new List<PointF>(pts);
                    fill.Add(new PointF(pts[pts.Count - 1].X, SY + SH));
                    fill.Add(new PointF(pts[0].X, SY + SH));
                    using (var b = new LinearGradientBrush(new RectangleF(PX0, SY - 1, PW, SH + 2), Color.FromArgb(140, 80, 255, 120), Color.FromArgb(30, 30, 120, 60), LinearGradientMode.Vertical))
                        g.FillPolygon(b, fill.ToArray());
                    using (var p = new Pen(Color.FromArgb(156, 255, 156), 1.1f)) g.DrawLines(p, pts.ToArray());
                }
                if (cfg.PanPeak && peak != null)
                {
                    var pp = new List<PointF>();
                    for (int x = 0; x < WFW; x++)
                    {
                        if (peak[x] < -900) continue;
                        float y = Math.Max(SY, Math.Min(SY + SH, SY + SH * (refDb - peak[x]) / rng));
                        pp.Add(new PointF(PX0 + x * PW / WFW, y));
                    }
                    if (pp.Count > 2) using (var p = new Pen(Color.FromArgb(160, 255, 200, 80), 1f)) g.DrawLines(p, pp.ToArray());
                }
            }

            // dB-Skala
            using (var b = new SolidBrush(Color.FromArgb(150, 170, 170, 170)))
                for (int k = 1; k <= 3; k++)
                    g.DrawString(((int)(refDb - k * rng / 4)).ToString(), fScale, b, PX0 + 3, SY + k * SH / 4 - 14);

            // Infozeile
            using (var b = new SolidBrush(Amber))
            {
                g.DrawString("SPAN " + FmtSpan(span), fLbl, b, PX0 + 40, SY + 2);
                if (c > 0) g.DrawString("CTR " + (c / 1000000) + "." + ((c / 1000) % 1000).ToString("000") + "." + ((c / 10) % 100).ToString("00"), fLbl, b, PX0 + 140, SY + 2);
                if (cfg.PanFixed) g.DrawString("FIXED", fLbl, b, PX0 + 260, SY + 2);
            }
            string msg = null; Color mc = Amber;
            if (Pan == null || !Pan.Running) { msg = Lng.T("Panadapter aus"); mc = Color.Gray; }
            else if (Pan.Link == LinkState.Error) { msg = Pan.LastError; mc = Color.FromArgb(255, 90, 80); }
            else if (Pan.Link == LinkState.Connecting && Pan.ScopeFeed) msg = Lng.T("warte auf Scope-Daten vom Funkgerät (CI-V 115200 Bd)");
            else if (Pan.Link == LinkState.Connecting) msg = Lng.T("verbinde mit rtl_tcp ") + Pan.Host + ":" + Pan.Port + " …";
            else if (LinkOk && cfg.IsK3 && !st.RxAnt) { msg = Lng.T("RX ANT ist aus – Panadapter bekommt kein Signal"); mc = Color.FromArgb(255, 90, 80); }
            else if (st.Tx) msg = Lng.T("TX – Anzeige angehalten");
            if (msg != null)
                using (var b = new SolidBrush(mc))
                using (var rsf = new StringFormat { Alignment = StringAlignment.Far })
                    g.DrawString(msg, fLbl, b, new RectangleF(PX0 + 300, SY + 2, PW - 306, 16), rsf);

            // Werte rechts
            string[] lab = { "SPAN", "REF", "RANGE", "AVG" };
            string[] val = { FmtSpan(span), cfg.PanRef + " dB", cfg.PanRange + " dB", cfg.PanAvg.ToString() };
            using (var lb = new SolidBrush(Color.FromArgb(200, 200, 200)))
            using (var vb = new SolidBrush(AmberText))
            using (var csf = new StringFormat { Alignment = StringAlignment.Center })
            {
                for (int i = 0; i < 4; i++)
                {
                    var r = valueBoxes[i];
                    using (var path = Round(r, 4))
                    {
                        using (var b = new SolidBrush(Color.FromArgb(24, 25, 27))) g.FillPath(b, path);
                        using (var p = new Pen(Color.FromArgb(5, 5, 5))) g.DrawPath(p, path);
                    }
                    g.DrawString(lab[i], fLbl, lb, r.X + r.Width / 2, r.Y + 8, csf);
                    g.DrawString(val[i], fBtn, vb, r.X + r.Width / 2, r.Y + 28, csf);
                }
            }

            foreach (var b in panBtns) DrawButton(g, b);
        }

        static double NiceStep(double raw)
        {
            double e = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double m = raw / e;
            return (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * e;
        }

        static string FmtSpan(int hz)
        {
            return hz >= 1000000 ? (hz / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + " MHz" : (hz / 1000) + " kHz";
        }

        // ------------------------------------------------------------------ Maus im Panadapter
        Btn HitPanButton(PointF raw)
        {
            foreach (var b in panBtns) if (b.R.Contains(raw)) return b;
            return null;
        }

        bool PanMouseDown(PointF rawAll)
        {
            if (!InPanRegion(rawAll)) return false;
            var raw = Sub(rawAll, rPan);
            var b = HitPanButton(raw);
            if (b != null) { pressed = b; Invalidate(); return true; }
            if (panArea.Contains(raw) && LinkOk)
            {
                long c = dispCenter > 0 ? dispCenter : cat.State.FreqA;
                if (c <= 0) return true;
                double f = c - cfg.PanSpan / 2.0 + (raw.X - PX0) / PW * cfg.PanSpan;
                long hz = (long)Math.Round(f / 10.0) * 10;
                cat.SetFreqA(hz);
                Invalidate();
            }
            return true;
        }

        bool PanWheel(PointF rawAll, int steps)
        {
            if (!InPanRegion(rawAll)) return false;
            var raw = Sub(rawAll, rPan);
            for (int i = 0; i < 4; i++)
            {
                if (!valueBoxes[i].Contains(raw)) continue;
                switch (i)
                {
                    case 0: StepSpan(steps > 0 ? 1 : -1); break;
                    case 1: cfg.PanRef = Math.Max(-160, Math.Min(20, cfg.PanRef + 5 * Math.Sign(steps))); break;
                    case 2: cfg.PanRange = Math.Max(20, Math.Min(140, cfg.PanRange + 10 * Math.Sign(steps))); break;
                    case 3:
                        {
                            int k = Array.IndexOf(Avgs, cfg.PanAvg);
                            k = Math.Max(0, Math.Min(Avgs.Length - 1, (k < 0 ? 2 : k) + Math.Sign(steps)));
                            cfg.PanAvg = Avgs[k];
                            break;
                        }
                }
                Invalidate();
                return true;
            }
            if (LinkOk) cat.TuneA(steps, cfg.Step);
            Invalidate();
            return true;
        }
    }
}
