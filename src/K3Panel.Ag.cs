using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Antennenleiste für den 4O3A Antenna Genius unterhalb der Frontplatte.</summary>
    public partial class K3Panel
    {
        public const float AgHeight = 78f;
        public AntennaGenius Ag;
        /// <summary>Wird aufgerufen, wenn der Benutzer eine Antenne wählt (rx, tx; -1 = unverändert).</summary>
        public Action<int, int> AgSelect;
        /// <summary>Aktuelles Band (vom AG oder aus der K3-Frequenz berechnet).</summary>
        public Func<int> AgCurrentBand;

        public bool ShowAg { get { return cfg.AgEnabled; } }
        public float AgH { get { return ShowAg ? AgHeight : 0f; } }

        const float AgBtnX = 176, AgBtnY = 22, AgBtnW = 102, AgBtnH = 38, AgBtnGap = 8;
        readonly List<KeyValuePair<RectangleF, int>> agHits = new List<KeyValuePair<RectangleF, int>>();
        int agHover = -1;

        string PortLetter(int p) { return p == 2 ? "B" : "A"; }

        void DrawAg(Graphics g)
        {
            if (!rowLayout) using (var p = new Pen(Color.FromArgb(70, 70, 70))) g.DrawLine(p, 0, 1, AgWidth, 1);
            agHits.Clear();
            int port = cfg.AgRadioPort;
            var ag = Ag;
            bool on = ag != null && ag.Link == LinkState.Connected;

            using (var b = new SolidBrush(Color.FromArgb(150, 160, 170))) g.DrawString("ANTENNA GENIUS", fLbl, b, 24, 10);
            Color sc = ag == null || ag.Link == LinkState.Stopped ? Color.Gray : on ? Color.FromArgb(60, 200, 90)
                     : ag.Link == LinkState.Error ? Color.FromArgb(230, 70, 60) : Color.FromArgb(230, 160, 40);
            using (var b = new SolidBrush(sc)) g.FillEllipse(b, 24, 30, 9, 9);
            using (var b = new SolidBrush(Color.FromArgb(225, 225, 225))) g.DrawString("PORT " + PortLetter(port), fBtn, b, 38, 26);

            if (!on)
            {
                string msg = ag == null || ag.Link == LinkState.Stopped ? Lng.T("aus") : ag.Link == LinkState.Connecting ? Lng.T("verbinde …") : ag.LastError;
                using (var b = new SolidBrush(ag != null && ag.Link == LinkState.Error ? Color.FromArgb(255, 110, 100) : Color.FromArgb(150, 150, 150)))
                    g.DrawString(msg, fLbl, b, new RectangleF(AgBtnX, AgBtnY + 10, AgWidth - AgBtnX - 20, 20));
                return;
            }

            var ps = ag.GetPort(port);
            var other = ag.GetPort(port == 1 ? 2 : 1);
            int band = ps.Band > 0 ? ps.Band : (AgCurrentBand != null ? AgCurrentBand() : 0);
            using (var b = new SolidBrush(AmberText)) g.DrawString(ag.BandName(band), fBtn, b, 24, 48);
            if (ps.Tx || ps.Inhibit)
                using (var b = new SolidBrush(Color.FromArgb(255, 80, 70)))
                    g.DrawString(ps.Inhibit ? "INHIBIT" : "TX", fLbl, b, 96, 51);

            var ants = ag.Antennas;
            float x = AgBtnX;
            int na = Math.Max(1, ants.Count);
            float bw = Math.Max(70f, Math.Min(AgBtnW, (AgWidth - 10 - AgBtnX - (na - 1) * AgBtnGap) / na));
            foreach (var a in ants)
            {
                if (x + bw > AgWidth - 6) break;
                var r = new RectangleF(x, AgBtnY, bw, AgBtnH);
                agHits.Add(new KeyValuePair<RectangleF, int>(r, a.Id));
                bool isRx = ps.RxAnt == a.Id, isTx = ps.TxAnt == a.Id;
                bool canRx = band > 0 && ag.CanRx(a.Id, band), canTx = band > 0 && ag.CanTx(a.Id, band);
                bool otherUses = other.Known && (other.RxAnt == a.Id || other.TxAnt == a.Id);
                bool usable = (canRx || canTx) && (!otherUses || isRx || isTx);
                bool hover = agHover == a.Id && usable;

                using (var path = Round(r, 3))
                {
                    Color c1 = hover ? Color.FromArgb(78, 79, 84) : Color.FromArgb(58, 59, 62);
                    Color c2 = hover ? Color.FromArgb(44, 45, 48) : Color.FromArgb(32, 33, 36);
                    using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), c1, c2, LinearGradientMode.Vertical))
                        g.FillPath(br, path);
                    using (var pen = new Pen(Color.Black)) g.DrawPath(pen, path);
                    if (isTx) using (var pen = new Pen(Amber, 2f)) g.DrawPath(pen, path);
                    else if (isRx) using (var pen = new Pen(Color.FromArgb(80, 210, 110), 2f)) g.DrawPath(pen, path);
                }
                Color tc = !usable ? Color.FromArgb(95, 95, 95) : isTx ? AmberText : isRx ? Color.FromArgb(150, 240, 170) : Color.FromArgb(238, 238, 238);
                using (var tb = new SolidBrush(tc))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(a.Name.Length > 0 ? a.Name : "ANT " + a.Id, fBtn, tb, new RectangleF(r.X + 3, r.Y + 2, r.Width - 6, r.Height - 14), sf);
                // Kennzeichen unten: RX / TX / anderer Port
                var tags = new List<string>();
                if (isRx) tags.Add("RX");
                if (isTx) tags.Add("TX");
                if (otherUses) tags.Add("PORT " + PortLetter(port == 1 ? 2 : 1));
                if (tags.Count > 0)
                    using (var tb = new SolidBrush(Color.FromArgb(isRx || isTx ? 230 : 140, tc)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                        g.DrawString(string.Join(" ", tags.ToArray()), fScale, tb, r.X + r.Width / 2, r.Bottom - 15, sf);
                x += bw + AgBtnGap;
            }
            if (ants.Count == 0)
                using (var b = new SolidBrush(Color.FromArgb(150, 150, 150)))
                    g.DrawString(Lng.T("lade Antennenliste …"), fLbl, b, AgBtnX, AgBtnY + 12);
        }

        int AgHit(PointF local)
        {
            foreach (var h in agHits) if (h.Key.Contains(local)) return h.Value;
            return -1;
        }

        PointF ToAgLocal(Point p)
        {
            var raw = ToRaw(p);
            Relayout(); return Sub(raw, rAg);
        }

        bool InAg(Point p) { if (!ShowAg) return false; var l = ToAgLocal(p); return l.Y >= 0 && l.Y < AgHeight; }

        /// <summary>Linksklick = RX und TX, Rechtsklick = nur RX.</summary>
        bool AgMouseDown(MouseEventArgs e)
        {
            if (!InAg(e.Location)) return false;
            int id = AgHit(ToAgLocal(e.Location));
            if (id < 0 || Ag == null || Ag.Link != LinkState.Connected || AgSelect == null) return true;
            int band = Ag.GetPort(cfg.AgRadioPort).Band;
            if (band <= 0 && AgCurrentBand != null) band = AgCurrentBand();
            bool canRx = Ag.CanRx(id, band), canTx = Ag.CanTx(id, band);
            var other = Ag.GetPort(cfg.AgRadioPort == 1 ? 2 : 1);
            if (other.Known && (other.RxAnt == id || other.TxAnt == id)) return true; // belegt durch den anderen Radioport
            if (e.Button == MouseButtons.Right) { if (canRx) AgSelect(id, -1); }
            else if (e.Button == MouseButtons.Left)
            {
                if (canRx && canTx) AgSelect(id, id);
                else if (canRx) AgSelect(id, -1);
                else if (canTx) AgSelect(-1, id);
            }
            Invalidate();
            return true;
        }

        void AgMouseMove(Point p)
        {
            int id = InAg(p) ? AgHit(ToAgLocal(p)) : -1;
            if (id != agHover) { agHover = id; Invalidate(); }
        }
    }
}
