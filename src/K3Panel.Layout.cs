using System;
using System.Drawing;

namespace K3Control
{
    /// <summary>
    /// Anordnung der Module. Untereinander (bisher): Panadapter, K3, AG, PGXL gestapelt.
    /// Nebeneinander: K3 links, Panadapter rechts daneben, AG und PGXL als Leiste darunter.
    /// </summary>
    public enum PanPosition { Rechts = 0, Links = 1, Oben = 2, Unten = 3 }

    public partial class K3Panel
    {
        public const float PanSideW = 700f, AgSideW = 840f, RowH = 92f;

        RectangleF rPan, rK3, rAg, rPg, rFn;
        float designW = DW, designH = DH;
        bool rowLayout;      // AG und PGXL nebeneinander in einer Zeile
        string layoutKey = "";

        public PanPosition PanPos { get { return (PanPosition)Math.Max(0, Math.Min(3, cfg.PanPos)); } }
        public bool SideLayout { get { return PanPos == PanPosition.Rechts || PanPos == PanPosition.Links; } }
        public float DesignW { get { Relayout(); return designW; } }
        public float DesignH { get { Relayout(); return designH; } }

        /// <summary>Kompakte PGXL-Leiste (schmalere Balken) in der Zeilenanordnung.</summary>
        bool PgCompact { get { return rowLayout; } }
        float AgWidth { get { return rAg.Width; } }
        float PgWidth { get { return rPg.Width; } }

        void Relayout()
        {
            string key = ((int)PanPos).ToString() + (ShowPan ? "P" : "") + (ShowAg ? "A" : "") + (ShowPg ? "G" : "") + (ShowFn ? "F" : "");
            if (key == layoutKey) return;
            layoutKey = key;
            rowLayout = false;
            rPan = rAg = rPg = rFn = RectangleF.Empty;
            float fnH = ShowFn ? FnHeight : 0f;
            if (SideLayout && ShowPan)
            {
                designW = DW + PanSideW;
                bool left = PanPos == PanPosition.Links;
                rK3 = new RectangleF(left ? PanSideW : 0, 0, DW, DH);
                rPan = new RectangleF(left ? 0 : DW, 0, PanSideW, DH + fnH);
                if (ShowFn) rFn = new RectangleF(rK3.X, DH, DW, FnHeight);
                float y = DH + fnH;
                if (ShowAg && ShowPg)
                {
                    rowLayout = true;
                    rAg = new RectangleF(0, y + (RowH - AgHeight) / 2f, AgSideW, AgHeight);
                    rPg = new RectangleF(AgSideW, y, designW - AgSideW, PgHeight);
                    y += RowH;
                }
                else if (ShowAg) { rAg = new RectangleF(0, y, designW, AgHeight); y += AgHeight; }
                else if (ShowPg) { rPg = new RectangleF(0, y, designW, PgHeight); y += PgHeight; }
                designH = y;
                ApplyPanGeometry(true, rPan.Height);
            }
            else
            {
                designW = DW;
                float y = 0;
                bool top = PanPos != PanPosition.Unten;
                if (ShowPan && top) { rPan = new RectangleF(0, 0, DW, PanHeight); y = PanHeight; }
                rK3 = new RectangleF(0, y, DW, DH); y += DH;
                if (ShowFn) { rFn = new RectangleF(0, y, DW, FnHeight); y += FnHeight; }
                if (ShowAg) { rAg = new RectangleF(0, y, DW, AgHeight); y += AgHeight; }
                if (ShowPg) { rPg = new RectangleF(0, y, DW, PgHeight); y += PgHeight; }
                if (ShowPan && !top) { rPan = new RectangleF(0, y, DW, PanHeight); y += PanHeight; }
                designH = y;
                ApplyPanGeometry(false, PanHeight);
            }
        }

        static PointF Sub(PointF p, RectangleF r) { return new PointF(p.X - r.X, p.Y - r.Y); }
        bool InPanRegion(PointF raw) { return ShowPan && rPan.Contains(raw); }
    }
}
