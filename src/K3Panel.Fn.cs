using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace K3Control
{
    /// <summary>Ausklappbare Funktionsleiste unter dem K3 (weitere CAT-Funktionen).</summary>
    public partial class K3Panel
    {
        public const float FnHeight = 214f;
        public bool ShowFn { get { return cfg.FnOpen; } }

        class FnSlider
        {
            public string Label; public RectangleF Track;
            public int Min, Max, Wheel = 1;
            public Func<int> Get; public Action<int> Set; public Func<int, string> Fmt;
            public Func<bool> Enabled;
            public Func<bool> Show;    // null = immer sichtbar
            public bool Visible { get { return Show == null || Show(); } }
            public RectangleF Hit { get { return new RectangleF(Track.X - 8, Track.Y - 9, Track.Width + 16, Track.Height + 18); } }
        }
        readonly List<FnSlider> fnSliders = new List<FnSlider>();
        readonly List<Btn> fnBtns = new List<Btn>();
        RectangleF fnRitBox, fnMeterBox;
        FnSlider fnDrag; int fnDragVal = -1; DateTime fnLastSend;
        Btn fnToggle;
        public event Action<SizeF> FnToggled;

        static readonly float[] FnColX = { 24, 280, 536, 792 };
        const float FnColW = 244;
        static readonly string[] DataSubNames = { "DATA A", "AFSK A", "FSK D", "PSK D" };

        static string Dash(int v, Func<int, string> f) { return v < 0 ? "–" : f(v); }

        void BuildFn()
        {
            var s = cat.State;
            var ci = CultureInfo.InvariantCulture;
            float[] sy = { 34, 62, 90, 118 };
            Func<int, float, string, int, int, Func<int>, Action<int>, Func<int, string>, FnSlider> sl =
                (col, y, lab, min, max, get, set, fmt) =>
                {
                    var f = new FnSlider
                    {
                        Label = lab, Track = new RectangleF(FnColX[col] + 64, y + 9, FnColW - 64 - 58, 7),
                        Min = min, Max = max, Get = get, Set = set, Fmt = fmt, Enabled = () => true
                    };
                    fnSliders.Add(f); return f;
                };
            Func<int, string> plain = v => v.ToString(ci);
            // Empfang
            sl(0, sy[0], "AF GAIN", 0, 255, () => s.AfGain, cat.SetAfGain, plain).Wheel = 5;
            sl(0, sy[1], "RF GAIN", 0, 250, () => s.RfGain, cat.SetRfGain, plain).Wheel = 5;
            sl(0, sy[2], "SQUELCH", 0, 29, () => s.Sql, cat.SetSql, plain);
            Func<bool> k3only = () => cfg.IsK3;            // nur beim K3 per CAT verfügbar
            Func<bool> notFt = () => !cfg.IsFt2000;
            Func<bool> notIc = () => !cfg.IsIc7300;
            sl(0, sy[3], "NB LEVEL", 0, 21, () => s.NbDsp, cat.SetNbLevel, v => v == 0 ? Lng.T("AUS") : v.ToString(ci)).Enabled = notFt;
            // Filter / CW
            sl(1, sy[0], "BANDW.", 5, 400, () => s.Bw, v => cat.SetBandwidth(v * 10), v => (v / 100.0).ToString("0.00", ci) + " k").Wheel = 5;
            var shf = sl(1, sy[1], "SHIFT", 200, 3000, () => s.IfShift, cat.SetIfShift, v => (v / 1000.0).ToString("0.00", ci) + " k");
            shf.Wheel = 50; shf.Enabled = k3only;
            sl(1, sy[2], "CW WPM", 8, 50, () => s.Wpm, cat.SetWpm, plain);
            var pitch = sl(1, sy[3], "PITCH", 300, 800, () => s.Pitch, null, v => v + " Hz");
            pitch.Enabled = () => false;   // nur lesbar (CW-Befehl ist GET only)
            // Senden
            sl(2, sy[0], "MIC", 0, 60, () => s.Mic, cat.SetMic, plain);
            sl(2, sy[1], "COMP", 0, 40, () => s.Cmp, cat.SetCmp, plain);
            sl(2, sy[2], "MONITOR", 0, 60, () => s.Mon, cat.SetMon, plain);
            fnMeterBox = new RectangleF(FnColX[2], sy[3], FnColW, 22);

            float b1 = 152, b2 = 184, bh = 26;
            Func<int, int, int, float, Func<string>, Func<bool>, Action, Btn> fb = (col, idx, n, y, text, on, click) =>
            {
                float gap = 6, w = (FnColW - (n - 1) * gap) / n;
                var b = new Btn { R = new RectangleF(FnColX[col] + idx * (w + gap), y, w, bh), Text = text, On = on, Click = click };
                fnBtns.Add(b); return b;
            };
            Func<string, Func<string>> T = t => () => t;
            // Empfang
            fb(0, 0, 3, b1, T("AGC SLOW"), () => s.Agc == 4, () => cat.SetAgc(4));
            fb(0, 1, 3, b1, T("AGC FAST"), () => s.Agc == 2, () => cat.SetAgc(2));
            fb(0, 2, 3, b1, T("AGC OFF"), () => false, cat.AgcOffToggle).Avail = notIc;
            fb(0, 0, 3, b2, T("SUB RX"), () => s.Sub, () => cat.SetSub(!s.Sub)).Avail = k3only;
            fb(0, 1, 3, b2, T("DIVERS."), () => s.Div, () => cat.SetDiv(!s.Div)).Avail = k3only;
            fb(0, 2, 3, b2, () => s.XFil > 0 ? "XFIL " + s.XFil : "XFIL", () => false, () => cat.Switch("SWT29")).Avail = k3only;
            // Filter / CW
            fb(1, 0, 3, b1, T("NOTCH"), () => s.Notch, () => cat.Switch("SWT32", "NT"));
            fb(1, 1, 3, b1, T("MAN NTCH"), () => s.ManNotch, () => cat.Switch("SWH32", "NT"));
            fb(1, 2, 3, b1, T("APF"), () => s.Apf, () => cat.SetApf(!s.Apf)).Avail = notIc;
            fb(1, 0, 3, b2, T("QSK"), () => s.Qsk, () => cat.Switch("SWH10", "QSK"));
            fb(1, 1, 3, b2, T("CW REV"), () => s.Mode == 7, () => cat.SetMode(s.Mode == 7 ? 3 : 7));
            fb(1, 2, 3, b2, () => s.DataSub >= 0 && s.DataSub < 4 ? DataSubNames[s.DataSub] : "DATA", () => false,
                () => { if (s.Mode == 6 || s.Mode == 9) cat.SetDataSub((Math.Max(0, s.DataSub) + 1) % 4); }).Avail = k3only;
            // Senden
            fb(2, 0, 3, b1, T("VOX"), () => s.Vox, () => cat.SetVox(!s.Vox));
            fb(2, 1, 3, b1, T("TUNE"), () => s.Tx && !s.TxTest, () => cat.Switch("SWH16"));
            fb(2, 2, 3, b1, T("ATU TUNE"), () => false, () => cat.Switch("SWT19"));
            fb(2, 0, 3, b2, T("ATU"), () => s.Atu, () => cat.Switch("SWH19", "ATU"));
            fb(2, 1, 3, b2, () => s.TxMeter == 1 ? "METER ALC" : "METER RF", () => false, () => cat.SetTxMeter(s.TxMeter == 1 ? 0 : 1)).Avail = k3only;
            fb(2, 2, 3, b2, T("TX TEST"), () => s.TxTest, () => cat.Switch("SWH18", "TEST")).Avail = k3only;
            // VFO / RIT
            fnRitBox = new RectangleF(FnColX[3], 34, FnColW, 50);
            fb(3, 0, 5, 92, T("RIT"), () => s.Rit, () => cat.SetRit(!s.Rit));
            fb(3, 1, 5, 92, T("XIT"), () => s.Xit, () => cat.SetXit(!s.Xit));
            fb(3, 2, 5, 92, T("−"), () => false, () => cat.RitStep(false));
            fb(3, 3, 5, 92, T("CLR"), () => false, cat.ClearRit);
            fb(3, 4, 5, 92, T("+"), () => false, () => cat.RitStep(true));
            fb(3, 0, 3, b1, T("LOCK"), () => s.Lock, () => cat.SetLock(!s.Lock));
            fb(3, 1, 3, b1, T("VFO LINK"), () => s.Link, () => cat.SetLink(!s.Link)).Avail = k3only;
            fb(3, 2, 3, b1, T("CWT"), () => s.Cwt, () => cat.Switch("SWT40", "CWT")).Avail = k3only;
            fb(3, 0, 3, b2, T("SB REV"), () => false, () =>
            {
                if (s.Mode == 1) cat.SetMode(2); else if (s.Mode == 2) cat.SetMode(1);
                else if (s.Mode == 6) cat.SetMode(9); else if (s.Mode == 9) cat.SetMode(6);
                else if (s.Mode == 3) cat.SetMode(7); else if (s.Mode == 7) cat.SetMode(3);
            });
            fb(3, 1, 3, b2, T("SPOT"), () => false, () => cat.Switch("SWT42")).Avail = k3only;
            fb(3, 2, 3, b2, T("BSET"), () => s.Bset, () => cat.Switch("SWH11", "BSET")).Avail = k3only;

            // ---- FT-2000: eigene Belegung (K3-Funktionen ohne Gegenstück werden ausgeblendet)
            Func<bool> ft = () => cfg.IsFt2000, k3 = () => cfg.IsK3;
            foreach (var f in fnSliders) if (f.Show == null) f.Show = k3;
            foreach (var b in fnBtns) if (b.Show == null) b.Show = k3;
            int s0 = fnSliders.Count, b0 = fnBtns.Count;
            // Empfang
            sl(0, sy[0], "AF GAIN", 0, 255, () => s.AfGain, cat.SetAfGain, plain).Wheel = 5;
            sl(0, sy[1], "RF GAIN", 0, 250, () => s.RfGain, cat.SetRfGain, plain).Wheel = 5;
            sl(0, sy[2], "SQUELCH", 0, 29, () => s.Sql, cat.SetSql, plain);
            fb(0, 0, 3, b1, T("AGC F"), () => s.Agc == 2, () => cat.SetAgc(2));
            fb(0, 1, 3, b1, T("AGC M"), () => s.Agc == 3, () => cat.SetAgc(3));
            fb(0, 2, 3, b1, T("AGC S"), () => s.Agc == 4, () => cat.SetAgc(4));
            // Filter / CW
            sl(1, sy[0], "WIDTH", 5, 400, () => s.Bw, v => cat.SetBandwidth(v * 10), v => (v / 100.0).ToString("0.00", ci) + " k").Wheel = 5;
            sl(1, sy[1], "CW WPM", 4, 60, () => s.Wpm, cat.SetWpm, plain);
            sl(1, sy[2], "PITCH", 300, 1050, () => s.Pitch, null, v => v + " Hz").Enabled = () => false;
            fb(1, 0, 3, b1, T("DNF"), () => s.Notch, () => cat.Switch("SWT32", "NT"));
            fb(1, 1, 3, b1, T("NOTCH"), () => s.ManNotch, () => cat.Switch("SWH32", "NT"));
            fb(1, 2, 3, b1, T("APF"), () => s.Apf, () => cat.SetApf(!s.Apf));
            fb(1, 0, 3, b2, T("BK-IN"), () => s.Qsk, () => cat.Switch("SWH10", "QSK"));
            fb(1, 1, 3, b2, T("CW REV"), () => s.Mode == 7, () => cat.SetMode(s.Mode == 7 ? 3 : 7));
            fb(1, 2, 3, b2, T("SB REV"), () => false, () =>
            {
                if (s.Mode == 1) cat.SetMode(2); else if (s.Mode == 2) cat.SetMode(1);
                else if (s.Mode == 6) cat.SetMode(9); else if (s.Mode == 9) cat.SetMode(6);
                else if (s.Mode == 3) cat.SetMode(7); else if (s.Mode == 7) cat.SetMode(3);
            });
            // Senden
            sl(2, sy[0], "MIC", 0, 60, () => s.Mic, cat.SetMic, plain);
            sl(2, sy[1], "PROC", 0, 40, () => s.Cmp, cat.SetCmp, plain);
            sl(2, sy[2], "MONITOR", 0, 60, () => s.Mon, cat.SetMon, plain);
            fb(2, 0, 3, b1, T("VOX"), () => s.Vox, () => cat.SetVox(!s.Vox));
            fb(2, 1, 3, b1, T("PROC"), () => s.Cmp > 0, () => cat.SetCmp(s.Cmp > 0 ? 0 : 20));
            fb(2, 2, 3, b1, T("TUNE"), () => cat.Tuning, () => cat.Switch("SWH16"));
            fb(2, 0, 3, b2, T("ATU"), () => s.Atu, () => cat.Switch("SWH19", "ATU"));
            fb(2, 1, 3, b2, T("MON"), () => s.Mon > 0, () => cat.SetMon(s.Mon > 0 ? 0 : 30));
            // VFO / RIT
            fb(3, 0, 5, 92, T("RIT"), () => s.Rit, () => cat.SetRit(!s.Rit));
            fb(3, 1, 5, 92, T("XIT"), () => s.Xit, () => cat.SetXit(!s.Xit));
            fb(3, 2, 5, 92, T("−"), () => false, () => cat.RitStep(false));
            fb(3, 3, 5, 92, T("CLR"), () => false, cat.ClearRit);
            fb(3, 4, 5, 92, T("+"), () => false, () => cat.RitStep(true));
            fb(3, 0, 3, b1, T("LOCK"), () => s.Lock, () => cat.SetLock(!s.Lock));
            for (int i = s0; i < fnSliders.Count; i++) fnSliders[i].Show = ft;
            for (int i = b0; i < fnBtns.Count; i++) fnBtns[i].Show = ft;

            // ---- IC-7300: eigene Belegung
            Func<bool> ic = () => cfg.IsIc7300;
            s0 = fnSliders.Count; b0 = fnBtns.Count;
            sl(0, sy[0], "AF GAIN", 0, 255, () => s.AfGain, cat.SetAfGain, plain).Wheel = 5;
            sl(0, sy[1], "RF GAIN", 0, 250, () => s.RfGain, cat.SetRfGain, plain).Wheel = 5;
            sl(0, sy[2], "SQUELCH", 0, 29, () => s.Sql, cat.SetSql, plain);
            sl(0, sy[3], "NB LEVEL", 0, 21, () => s.NbDsp, cat.SetNbLevel, v => v == 0 ? Lng.T("AUS") : v.ToString(ci));
            fb(0, 0, 3, b1, T("AGC F"), () => s.Agc == 2, () => cat.SetAgc(2));
            fb(0, 1, 3, b1, T("AGC M"), () => s.Agc == 3, () => cat.SetAgc(3));
            fb(0, 2, 3, b1, T("AGC S"), () => s.Agc == 4, () => cat.SetAgc(4));
            sl(1, sy[0], "WIDTH", 5, 360, () => s.Bw, v => cat.SetBandwidth(v * 10), v => (v / 100.0).ToString("0.00", ci) + " k").Wheel = 5;
            sl(1, sy[1], "CW WPM", 6, 48, () => s.Wpm, cat.SetWpm, plain);
            sl(1, sy[2], "PITCH", 300, 900, () => s.Pitch, null, v => v + " Hz").Enabled = () => false;
            fb(1, 0, 3, b1, T("AN"), () => s.Notch, () => cat.Switch("SWT32", "NT"));
            fb(1, 1, 3, b1, T("MN"), () => s.ManNotch, () => cat.Switch("SWH32", "NT"));
            fb(1, 2, 3, b1, T("BK-IN"), () => s.Qsk, () => cat.Switch("SWH10", "QSK"));
            sl(2, sy[0], "MIC", 0, 60, () => s.Mic, cat.SetMic, plain);
            sl(2, sy[1], "COMP", 0, 40, () => s.Cmp, cat.SetCmp, plain);
            sl(2, sy[2], "MONITOR", 0, 60, () => s.Mon, cat.SetMon, plain);
            fb(2, 0, 3, b1, T("VOX"), () => s.Vox, () => cat.SetVox(!s.Vox));
            fb(2, 1, 3, b1, T("COMP"), () => s.Cmp > 0, () => cat.SetCmp(s.Cmp > 0 ? 0 : 10));
            fb(2, 2, 3, b1, T("MONI"), () => s.Mon > 0, () => cat.SetMon(s.Mon > 0 ? 0 : 30));
            fb(2, 0, 3, b2, T("TUNE"), () => cat.Tuning, () => cat.Switch("SWH16"));
            fb(2, 1, 3, b2, T("TUNER"), () => s.Atu, () => cat.Switch("SWH19", "ATU"));
            fb(3, 0, 5, 92, T("RIT"), () => s.Rit, () => cat.SetRit(!s.Rit));
            fb(3, 1, 5, 92, () => "ΔTX", () => s.Xit, () => cat.SetXit(!s.Xit));
            fb(3, 2, 5, 92, T("−"), () => false, () => cat.RitStep(false));
            fb(3, 3, 5, 92, T("CLR"), () => false, cat.ClearRit);
            fb(3, 4, 5, 92, T("+"), () => false, () => cat.RitStep(true));
            fb(3, 0, 3, b1, T("LOCK"), () => s.Lock, () => cat.SetLock(!s.Lock));
            for (int i = s0; i < fnSliders.Count; i++) fnSliders[i].Show = ic;
            for (int i = b0; i < fnBtns.Count; i++) fnBtns[i].Show = ic;

            fnToggle = new Btn
            {
                R = new RectangleF(24, 262, 66, 27), Text = () => ShowFn ? Lng.T("MEHR ▲") : Lng.T("MEHR ▼"), On = () => ShowFn, AlwaysEnabled = true,
                Click = () =>
                {
                    var old = new SizeF(DesignW, DesignH);
                    cfg.FnOpen = !cfg.FnOpen;
                    cat.PollFunctions = cfg.FnOpen;
                    if (FnToggled != null) FnToggled(old);
                    Invalidate();
                }
            };
            btns.Add(fnToggle);
            cat.PollFunctions = cfg.FnOpen;
        }

        // ------------------------------------------------------------------ TX-Metering (auch fürs LCD)
        /// <summary>Watt pro Balken der K3-Leistungsanzeige (QRP 1 W, mit KPA3 10 W).</summary>
        int WattPerBar { get { return cfg.MaxPower > 150 ? 20 : cfg.MaxPower > 12 ? 10 : 1; } }

        string TxMeterText()
        {
            var s = cat.State;
            var ci = CultureInfo.InvariantCulture;
            string m = s.Bg < 0 || !s.BgTx ? (s.TxMeter == 1 ? "ALC –" : "PWR –")
                     : s.TxMeter == 1 ? "ALC " + s.Bg : "PWR ≈" + s.Bg * WattPerBar + " W";
            string swr = s.Swr >= 10 ? (s.Swr / 10.0).ToString("0.0", ci) : "–";
            return m + "   SWR " + swr;
        }

        // ------------------------------------------------------------------ Zeichnen
        void DrawFn(Graphics g)
        {
            using (var p = new Pen(Color.FromArgb(70, 70, 70))) g.DrawLine(p, 14, 1, DW - 14, 1);
            string[] heads = { Lng.T("EMPFANG"), "FILTER / CW", Lng.T("SENDEN"), "VFO / RIT" };
            for (int c = 0; c < 4; c++)
            {
                using (var b = new SolidBrush(Color.FromArgb(150, 160, 170))) g.DrawString(heads[c], fLbl, b, FnColX[c], 10);
                using (var p = new Pen(Color.FromArgb(70, 70, 70), 1f)) g.DrawLine(p, FnColX[c], 26, FnColX[c] + FnColW, 26);
            }
            foreach (var f in fnSliders) if (f.Visible) DrawMiniSlider(g, f);
            foreach (var b in fnBtns) if (b.Visible) DrawButton(g, b);

            // TX-Meter
            var s = cat.State;
            var m = fnMeterBox;
            using (var b = new SolidBrush(Color.FromArgb(220, 220, 220))) g.DrawString("TX", fLbl, b, m.X, m.Y + 5);
            using (var b = new SolidBrush(LinkOk && s.Tx ? AmberText : Color.FromArgb(150, 150, 150)))
                g.DrawString(LinkOk ? TxMeterText() : "–", fLbl, b, m.X + 64, m.Y + 5);

            // RIT/XIT-Anzeige im LCD-Stil
            var r = fnRitBox;
            bool on = LinkOk;
            using (var path = Round(r, 4))
            {
                if (Vfd || Tft)
                    using (var br = new SolidBrush(Tft ? Color.Black : Color.FromArgb(3, 7, 7))) g.FillPath(br, path);
                else if (on)
                    using (var br = new LinearGradientBrush(r, Color.FromArgb(240, 178, 70), Color.FromArgb(200, 125, 30), LinearGradientMode.Vertical))
                        g.FillPath(br, path);
                else using (var br = new SolidBrush(Color.FromArgb(52, 37, 17))) g.FillPath(br, path);
                using (var p = new Pen(Color.Black, 2f)) g.DrawPath(p, path);
            }
            using (var b = new SolidBrush(Tft ? (on ? TftInk : TftDim) : Vfd ? (on ? VfdInk : Color.FromArgb(40, 100, 108)) : on ? Ink : Color.FromArgb(90, 70, 40)))
            {
                string lab = s.Rit && s.Xit ? "RIT XIT" : s.Xit ? "XIT" : "RIT";
                g.DrawString(lab, fLbl, b, r.X + 8, r.Y + 6);
                if (!s.Rit && !s.Xit) g.DrawString(Lng.T("AUS"), fLbl, b, r.X + 8, r.Y + 32);
                string off = (s.RitOffset >= 0 ? "+" : "-") + (Math.Abs(s.RitOffset) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
                using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    g.DrawString(on ? off : "", f14s, b, new RectangleF(r.X, r.Y, r.Width - 10, r.Height), sf);
            }
        }

        void DrawMiniSlider(Graphics g, FnSlider f)
        {
            var t = f.Track;
            bool en = LinkOk && f.Enabled();
            int raw = f == fnDrag && fnDragVal >= 0 ? fnDragVal : f.Get();
            bool known = LinkOk && raw >= 0;
            using (var b = new SolidBrush(Color.FromArgb(220, 220, 220))) g.DrawString(f.Label, fLbl, b, t.X - 64, t.Y - 4);
            using (var path = Round(t, 3))
            {
                using (var b = new SolidBrush(Color.FromArgb(12, 12, 13))) g.FillPath(b, path);
                using (var p = new Pen(Color.Black)) g.DrawPath(p, path);
            }
            float frac = known ? Math.Max(0f, Math.Min(1f, (raw - f.Min) / (float)(f.Max - f.Min))) : 0f;
            if (known && frac > 0)
            {
                var fr = new RectangleF(t.X, t.Y, Math.Max(5, t.Width * frac), t.Height);
                Color c1 = en ? AccentHi : Color.FromArgb(150, 120, 80);
                Color c2 = en ? AccentLo : Color.FromArgb(110, 85, 50);
                using (var path = Round(fr, 3))
                using (var b = new LinearGradientBrush(new RectangleF(fr.X, fr.Y - 1, fr.Width, fr.Height + 2), c1, c2, LinearGradientMode.Vertical))
                    g.FillPath(b, path);
            }
            if (en && known)
            {
                float tx = t.X + t.Width * frac;
                var th = new RectangleF(tx - 6, t.Y - 7, 12, 20);
                using (var path = Round(th, 3))
                {
                    using (var b = new LinearGradientBrush(new RectangleF(th.X, th.Y - 1, th.Width, th.Height + 2), Color.FromArgb(96, 97, 102), Color.FromArgb(34, 35, 38), LinearGradientMode.Vertical))
                        g.FillPath(b, path);
                    using (var p = new Pen(Color.Black)) g.DrawPath(p, path);
                }
            }
            using (var b = new SolidBrush(known ? AmberText : Color.FromArgb(110, 110, 110)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                g.DrawString(known ? f.Fmt(raw) : "–", fLbl, b, t.Right + 58, t.Y - 4, sf);
        }

        // ------------------------------------------------------------------ Maus (Koordinaten relativ zum K3)
        PointF FnLocal(PointF k3) { return new PointF(k3.X, k3.Y - DH); }

        Btn HitFnButton(PointF k3)
        {
            if (!ShowFn) return null;
            var p = FnLocal(k3);
            foreach (var b in fnBtns) if (b.Visible && b.R.Contains(p)) return b;
            return null;
        }

        FnSlider HitFnSlider(PointF k3)
        {
            if (!ShowFn) return null;
            var p = FnLocal(k3);
            foreach (var f in fnSliders) if (f.Visible && f.Set != null && f.Hit.Contains(p)) return f;
            return null;
        }

        int FnValueAt(FnSlider f, float x)
        {
            float frac = Math.Max(0f, Math.Min(1f, (x - f.Track.X) / f.Track.Width));
            return f.Min + (int)Math.Round(frac * (f.Max - f.Min));
        }

        bool FnMouseDown(PointF k3)
        {
            var f = HitFnSlider(k3);
            if (f == null || !LinkOk || !f.Enabled()) return false;
            fnDrag = f; fnDragVal = FnValueAt(f, FnLocal(k3).X);
            fnLastSend = DateTime.MinValue;
            FnSendDrag(false);
            Capture = true; Invalidate();
            return true;
        }

        bool FnMouseMove(PointF k3)
        {
            if (fnDrag == null) return false;
            int v = FnValueAt(fnDrag, FnLocal(k3).X);
            if (v != fnDragVal) { fnDragVal = v; FnSendDrag(false); Invalidate(); }
            return true;
        }

        bool FnMouseUp()
        {
            if (fnDrag == null) return false;
            FnSendDrag(true);
            fnDrag = null; fnDragVal = -1; Capture = false; Invalidate();
            return true;
        }

        void FnSendDrag(bool final)
        {
            if (fnDrag == null || fnDragVal < 0) return;
            if (!final && (DateTime.Now - fnLastSend).TotalMilliseconds < 80) return;
            fnLastSend = DateTime.Now;
            fnDrag.Set(fnDragVal);
        }

        bool FnWheel(PointF k3, int steps)
        {
            if (!ShowFn || !LinkOk) return false;
            var p = FnLocal(k3);
            if (fnRitBox.Contains(p)) { for (int i = 0; i < Math.Abs(steps); i++) cat.RitStep(steps > 0); return true; }
            foreach (var f in fnSliders)
            {
                if (!f.Visible || !f.Hit.Contains(p)) continue;
                if (f.Set == null || !f.Enabled()) return true;
                int cur = f.Get();
                if (cur < 0) return true;
                f.Set(Math.Max(f.Min, Math.Min(f.Max, cur + steps * f.Wheel)));
                Invalidate();
                return true;
            }
            return p.Y >= 0 && p.Y < FnHeight;   // Rad in der Leiste verstellt nicht den VFO
        }
    }
}
