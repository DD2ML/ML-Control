using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Statusleiste und Bedienung für den 4O3A Power Genius XL (unterste Leiste).</summary>
    public partial class K3Panel
    {
        public const float PgHeight = 92f;
        public PowerGenius Pg;

        public bool ShowPg { get { return cfg.PgEnabled; } }
        public float PgH { get { return ShowPg ? PgHeight : 0f; } }

        static readonly RectangleF pgOperate = new RectangleF(176, 14, 104, 30);
        static readonly RectangleF pgFan = new RectangleF(176, 50, 50, 26);
        static readonly RectangleF pgMeffa = new RectangleF(230, 50, 50, 26);
        int pgHover = -1; // 0 operate, 1 fan, 2 meffa
        static readonly string[] FanModes = { "STANDARD", "CONTEST", "BROADCAST" };

        PointF ToPgLocal(Point p)
        {
            var raw = ToRaw(p);
            Relayout(); return Sub(raw, rPg);
        }

        bool InPg(Point p) { if (!ShowPg) return false; var l = ToPgLocal(p); return l.Y >= 0 && l.Y < PgHeight; }

        int PgHit(PointF l)
        {
            if (pgOperate.Contains(l)) return 0;
            if (pgFan.Contains(l)) return 1;
            if (pgMeffa.Contains(l)) return 2;
            return -1;
        }

        void DrawPgButton(Graphics g, RectangleF r, string text, bool hover, Color? fill, bool on, bool enabled)
        {
            using (var path = Round(r, 3))
            {
                Color c1, c2;
                if (fill.HasValue) { c1 = ControlPaint.Light(fill.Value, hover ? 0.4f : 0.15f); c2 = ControlPaint.Dark(fill.Value, 0.15f); }
                else { c1 = hover ? Color.FromArgb(78, 79, 84) : Color.FromArgb(58, 59, 62); c2 = hover ? Color.FromArgb(44, 45, 48) : Color.FromArgb(32, 33, 36); }
                using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), c1, c2, LinearGradientMode.Vertical))
                    g.FillPath(br, path);
                using (var pen = new Pen(Color.Black)) g.DrawPath(pen, path);
                if (on) using (var pen = new Pen(Amber, 2f)) g.DrawPath(pen, path);
            }
            using (var tb = new SolidBrush(!enabled ? Color.FromArgb(110, 110, 110) : on && !fill.HasValue ? AmberText : Color.White))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, fBtn, tb, r, sf);
        }

        void DrawBar(Graphics g, float x, float y, float w, string label, double frac, Color c, string value, float labelW = 38, float valueW = 64)
        {
            using (var b = new SolidBrush(Color.FromArgb(200, 200, 200))) g.DrawString(label, fLbl, b, x, y);
            var r = new RectangleF(x + labelW, y + 1, w, 13);
            using (var path = Round(r, 3))
            {
                g.FillPath(Brushes.Black, path);
                if (!double.IsNaN(frac) && frac > 0)
                {
                    var fr = new RectangleF(r.X, r.Y, (float)(r.Width * Math.Min(1, frac)), r.Height);
                    using (var fp = Round(fr, 3)) using (var br = new SolidBrush(c)) g.FillPath(br, fp);
                }
            }
            using (var vb = new SolidBrush(AmberText))
            using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                g.DrawString(value, fLbl, vb, x + labelW + w + valueW, y, sf);
        }

        static Color Level(double v, double warn, double hi)
        {
            if (v >= hi) return Color.FromArgb(230, 0, 0);
            if (v >= warn) return Color.FromArgb(255, 153, 0);
            return Color.FromArgb(0, 179, 60);
        }

        void DrawPgxl(Graphics g)
        {
            if (!rowLayout) using (var p = new Pen(Color.FromArgb(70, 70, 70))) g.DrawLine(p, 0, 1, PgWidth, 1);
            var pg = Pg;
            bool on = pg != null && (pg.Link == LinkState.Connected || pg.Link == LinkState.NoResponse) && pg.State.Length > 0;
            var ci = CultureInfo.InvariantCulture;

            using (var b = new SolidBrush(Color.FromArgb(150, 160, 170))) g.DrawString("POWER GENIUS XL", fLbl, b, 24, 9);
            Color sc = pg == null || pg.Link == LinkState.Stopped ? Color.Gray : pg.Link == LinkState.Connected ? Color.FromArgb(60, 200, 90)
                     : pg.Link == LinkState.Error ? Color.FromArgb(230, 70, 60) : Color.FromArgb(230, 160, 40);
            using (var b = new SolidBrush(sc)) g.FillEllipse(b, 24, 29, 9, 9);

            if (!on)
            {
                string msg = pg == null || pg.Link == LinkState.Stopped ? Lng.T("aus") : pg.Link == LinkState.Connecting ? Lng.T("verbinde …") : pg.LastError;
                using (var b = new SolidBrush(pg != null && pg.Link == LinkState.Error ? Color.FromArgb(255, 110, 100) : Color.FromArgb(150, 150, 150)))
                    g.DrawString(msg, fLbl, b, new RectangleF(38, 26, PgWidth - 60, 20));
                return;
            }

            string st = pg.State;
            using (var b = new SolidBrush(Color.FromArgb(230, 230, 230)))
                g.DrawString(st == "TRANSMITA" ? "TX A" : st == "TRANSMITB" ? "TX B" : st, fBtn, b, 38, 24);
            using (var b = new SolidBrush(AmberText))
                g.DrawString("A: " + BandLabel(pg.Get("bandA")) + "  " + pg.Get("bsrcA"), fLbl, b, 24, 46);
            using (var b = new SolidBrush(Color.FromArgb(170, 170, 170)))
                g.DrawString("B: " + BandLabel(pg.Get("bandB")) + "  " + pg.Get("bsrcB"), fLbl, b, 24, 63);

            // OPERATE / STANDBY
            Color opFill = st == "STANDBY" ? Color.FromArgb(90, 90, 90) : st.StartsWith("TRANSMIT") ? Color.FromArgb(200, 30, 20)
                         : st == "POWERUP" ? Color.FromArgb(41, 100, 190) : Color.FromArgb(25, 140, 50);
            string opText = st == "STANDBY" ? "STANDBY" : st == "POWERUP" ? "STARTUP" : st.StartsWith("TRANSMIT") ? "TRANSMIT" : "OPERATE";
            DrawPgButton(g, pgOperate, opText, pgHover == 0, opFill, false, true);
            string fan = pg.Get("fanmode").ToUpperInvariant();
            string meffa = pg.Get("meffa").ToUpperInvariant();
            bool setupOk = pg.SetupKnown;
            DrawPgButton(g, pgFan, "FAN", pgHover == 1 && setupOk, null, fan == "CONTEST" || fan == "BROADCAST", setupOk);
            DrawPgButton(g, pgMeffa, "MEffA", pgHover == 2 && setupOk, null, meffa == "ACTIVE" || meffa == "STANDBY", setupOk);
            using (var b = new SolidBrush(Color.FromArgb(170, 170, 170)))
            {
                g.DrawString(fan, fLbl, b, 290, 49);
                g.DrawString(meffa.Length > 0 ? "MEffA " + meffa : "", fLbl, b, 290, 63);
            }

            // Balken (kompakt: schmalere Balken, damit die Leiste neben den Antenna Genius passt)
            bool cp = PgCompact;
            float mx = cp ? 368 : 380, mw = cp ? 174 : 230, tx = cp ? 660 : 730, tw = cp ? 112 : 160;
            float vacX = cp ? 752 : 832, biasX = cp ? 872 : 990;
            double w = pg.FwdWatt, swr = pg.Swr, id = pg.Num("id"), t = pg.Num("temp"), hl = pg.Num("hltemp");
            DrawBar(g, mx, 10, mw, "FWD", w / 2000.0, Level(w, 1000, 1500), w > 0.5 ? w.ToString("0", ci) + " W" : "0 W");
            DrawBar(g, mx, 32, mw, "SWR", double.IsNaN(swr) ? double.NaN : (swr - 1) / 2.0, double.IsNaN(swr) ? Color.Gray : Level(swr, 1.5, 2.0), double.IsNaN(swr) ? "–" : swr.ToString("0.00", ci));
            DrawBar(g, mx, 54, mw, "ID", double.IsNaN(id) ? double.NaN : id / 70.0, Color.FromArgb(0, 179, 60), double.IsNaN(id) ? "–" : id.ToString("0.0", ci) + " A");

            DrawBar(g, tx, 10, tw, "PA", double.IsNaN(t) ? double.NaN : (t - 15) / 65.0, double.IsNaN(t) ? Color.Gray : Level(t, 45, 65), double.IsNaN(t) ? "–" : t.ToString("0", ci) + " °C", 30, 54);
            DrawBar(g, tx, 32, tw, "HL", double.IsNaN(hl) ? double.NaN : (hl - 25) / 55.0, double.IsNaN(hl) ? Color.Gray : Level(hl, 55, 68), double.IsNaN(hl) ? "–" : hl.ToString("0", ci) + " °C", 30, 54);
            double vdd = pg.Num("vdd"), vac = pg.Num("vac");
            using (var lb = new SolidBrush(Color.FromArgb(200, 200, 200)))
            using (var vb = new SolidBrush(AmberText))
            {
                g.DrawString("VDD", fLbl, lb, tx, 54);
                g.DrawString(double.IsNaN(vdd) ? "–" : vdd.ToString("0.0", ci) + " V", fLbl, vb, tx + 30, 54);
                g.DrawString("VAC", fLbl, lb, vacX, 54);
                g.DrawString(double.IsNaN(vac) ? "–" : vac.ToString("0", ci) + " V", fLbl, vb, vacX + 30, 54);
                g.DrawString("BIAS A", fLbl, lb, biasX, 10);
                g.DrawString(pg.Get("biasA"), fLbl, vb, biasX, 24);
                g.DrawString("BIAS B", fLbl, lb, biasX, 46);
                g.DrawString(pg.Get("biasB"), fLbl, vb, biasX, 60);
            }
            if (pg.Link == LinkState.NoResponse)
                using (var b = new SolidBrush(Color.FromArgb(255, 110, 100))) g.DrawString(Lng.T("keine Antwort"), fLbl, b, 24, 78);
        }

        static string BandLabel(string b)
        {
            b = (b ?? "").Trim();
            if (b.Length == 0) return "–";
            int n;
            return int.TryParse(b, out n) ? n + "m" : b;
        }

        /// <summary>Aktion aus der PGXL-Leiste (vom Hauptfenster ausgeführt).</summary>
        public Action PgToggleOperate;

        bool PgMouseDown(MouseEventArgs e)
        {
            if (!InPg(e.Location)) return false;
            var pg = Pg;
            if (pg == null || pg.Link != LinkState.Connected || e.Button != MouseButtons.Left) return true;
            switch (PgHit(ToPgLocal(e.Location)))
            {
                case 0: if (PgToggleOperate != null) PgToggleOperate(); break;
                case 1:
                    if (pg.SetupKnown)
                    {
                        string cur = pg.Get("fanmode").ToUpperInvariant();
                        int i = Array.IndexOf(FanModes, cur);
                        pg.SetFanMode(FanModes[(i + 1) % FanModes.Length]);
                    }
                    break;
                case 2:
                    if (pg.SetupKnown) pg.SetMeffa(pg.Get("meffa").ToUpperInvariant() == "OFF");
                    break;
            }
            Invalidate();
            return true;
        }

        void PgMouseMove(Point p)
        {
            int h = InPg(p) ? PgHit(ToPgLocal(p)) : -1;
            if (h != pgHover) { pgHover = h; Invalidate(); }
        }
    }
}
