using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>
    /// Selbst gezeichnete K3-Frontplatte. Alles wird in festen Design-Koordinaten
    /// (DW x DH) gezeichnet und per Transformation auf die Fenstergröße skaliert.
    /// </summary>
    public partial class K3Panel : Control
    {
        public const float DW = 1060f, DH = 405f;

        class Btn
        {
            public RectangleF R;
            public Func<string> Text;
            public Func<bool> On;
            public Action Click;
            public bool AlwaysEnabled;
            public Func<bool> Avail;   // null = immer vorhanden; false = beim gewählten Funkgerät nicht verfügbar
            public bool Usable { get { return Avail == null || Avail(); } }
            public Func<bool> Show;    // null = immer sichtbar
            public bool Visible { get { return Show == null || Show(); } }
        }

        readonly K3Cat cat;
        /// <summary>Ein/Aus-Taste (Parameter: Klick kam aus der Browser-Fernbedienung).</summary>
        public event Action<bool> PowerClick;
        bool remoteClick;
        readonly Settings cfg;
        readonly List<Btn> btns = new List<Btn>();
        public bool LinkOk;
        /// <summary>Ziel des FlexControl-Knopfs: 0 = VFO A, 1 = VFO B, 2 = RIT</summary>
        public int KnobTarget;
        public bool FcActive;

        float scale = 1f, ox, oy;
        Btn hover, pressed;

        // Bereiche (Design-Koordinaten)
        readonly RectangleF lcdOuter = new RectangleF(110, 40, 620, 214);
        RectangleF lcd;                                     // Innenfläche
        RectangleF vfoARect, vfoBRect;
        readonly PointF knobC = new PointF(895, 140);
        const float KnobR = 76f;
        readonly RectangleF sliderTrack = new RectangleF(166, 282, 470, 8);
        RectangleF sliderHit, smHit;

        bool dragSlider; int sliderVal = -1;
        bool dragKnob; double knobLast, knobAccum;
        readonly Timer pwrTimer = new Timer { Interval = 400 };

        // Fonts
        static readonly List<PrivateFontCollection> pfcs = new List<PrivateFontCollection>();
        FontFamily famSeg7, famSeg14;
        FontStyle styleSeg7, styleSeg14;
        Font fA, fB, f14, f14s, fLbl, fBtn, fBrand, fBrandSmall, fIcon, fScale, fNoLink, fPwr;

        // Farben
        static readonly Color Ink = Color.FromArgb(29, 18, 5);
        // Akzentfarbe: K3/FT-2000 Bernstein, IC-7300 Weiß (wie die Gerätebedienung)
        Color Amber { get { return Tft ? Color.FromArgb(222, 225, 230) : Color.FromArgb(232, 163, 58); } }
        Color AmberText { get { return Tft ? Color.White : Color.FromArgb(255, 210, 122); } }
        Color AccentHi { get { return Tft ? Color.FromArgb(240, 242, 245) : Color.FromArgb(242, 176, 74); } }
        Color AccentLo { get { return Tft ? Color.FromArgb(170, 175, 182) : Color.FromArgb(196, 122, 20); } }

        static readonly string[] BandNames = { "160", "80", "60", "40", "30", "20", "17", "15", "12", "10", "6" };

        public K3Panel(K3Cat cat, Settings cfg)
        {
            this.cat = cat; this.cfg = cfg;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            DoubleBuffered = true;
            TabStop = true;
            BackColor = Color.FromArgb(21, 22, 24);
            lcd = new RectangleF(lcdOuter.X + 7, lcdOuter.Y + 7, lcdOuter.Width - 14, lcdOuter.Height - 14);
            vfoARect = new RectangleF(lcd.X + 4, lcd.Y + 46, 340, 86);
            vfoBRect = new RectangleF(lcd.Right - 230, lcd.Y + 72, 226, 60);
            sliderHit = RectangleF.Inflate(sliderTrack, 12, 14);
            LoadFonts();
            BuildButtons();
            BuildFn();
            InitPan();
            pwrTimer.Tick += (s, e) => { pwrTimer.Stop(); if (sliderVal >= 0) { cat.SetPower(sliderVal); sliderVal = -1; } };
        }

        // ------------------------------------------------------------------ Fonts
        static FontFamily LoadResourceFont(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var st = asm.GetManifestResourceStream(name))
            {
                if (st == null) return null;
                var data = new byte[st.Length];
                st.Read(data, 0, data.Length);
                var pfc = new PrivateFontCollection();
                pfcs.Add(pfc); // Referenz halten
                if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                {
                    IntPtr mem = Marshal.AllocCoTaskMem(data.Length); // bewusst nie freigegeben (GDI+ braucht den Speicher)
                    Marshal.Copy(data, 0, mem, data.Length);
                    pfc.AddMemoryFont(mem, data.Length);
                }
                else
                {
                    // Mono/libgdiplus: Speicher-Fonts unzuverlässig → temporäre Datei
                    string tmp = Path.Combine(Path.GetTempPath(), "K3Control_" + name);
                    File.WriteAllBytes(tmp, data);
                    pfc.AddFontFile(tmp);
                }
                var fams = pfc.Families;
                return fams.Length > 0 ? fams[0] : null;
            }
        }

        static FontStyle BestStyle(FontFamily f)
        {
            if (f.IsStyleAvailable(FontStyle.Bold)) return FontStyle.Bold;
            return FontStyle.Regular;
        }

        void LoadFonts()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                // libgdiplus (Mono) zeichnet private Fonts nicht – installierte Schrift verwenden, falls vorhanden
                try { famSeg7 = new FontFamily("DSEG7 Classic"); } catch { }
                try { famSeg14 = new FontFamily("DSEG14 Classic"); } catch { }
            }
            try { if (famSeg7 == null) famSeg7 = LoadResourceFont("DSEG7.ttf"); } catch { }
            try { if (famSeg14 == null) famSeg14 = LoadResourceFont("DSEG14.ttf"); } catch { }
            if (famSeg7 == null) famSeg7 = FontFamily.GenericMonospace;
            if (famSeg14 == null) famSeg14 = FontFamily.GenericMonospace;
            styleSeg7 = BestStyle(famSeg7); styleSeg14 = BestStyle(famSeg14);

            fA = new Font(famSeg7, 60f, styleSeg7, GraphicsUnit.Pixel);
            fB = new Font(famSeg7, 32f, styleSeg7, GraphicsUnit.Pixel);
            f14 = new Font(famSeg14, 24f, styleSeg14, GraphicsUnit.Pixel);
            f14s = new Font(famSeg14, 18f, styleSeg14, GraphicsUnit.Pixel);
            string ui = "Segoe UI";
            fLbl = new Font(ui, 10f, FontStyle.Bold, GraphicsUnit.Pixel);
            fBtn = new Font(ui, 12f, FontStyle.Bold, GraphicsUnit.Pixel);
            fBrand = new Font(ui, 20f, FontStyle.Bold, GraphicsUnit.Pixel);
            fBrandSmall = new Font(ui, 12f, FontStyle.Bold, GraphicsUnit.Pixel);
            fIcon = new Font(ui, 12f, FontStyle.Bold, GraphicsUnit.Pixel);
            fScale = new Font(ui, 11f, FontStyle.Bold, GraphicsUnit.Pixel);
            fNoLink = new Font(famSeg14, 30f, styleSeg14, GraphicsUnit.Pixel);
            fPwr = new Font(ui, 15f, FontStyle.Bold, GraphicsUnit.Pixel);
            // IC-7300: Bildschirmschrift statt Segmentanzeige
            fTftA = new Font(ui, 62f, FontStyle.Regular, GraphicsUnit.Pixel);
            fTftB = new Font(ui, 30f, FontStyle.Regular, GraphicsUnit.Pixel);
            fTftL = new Font(ui, 22f, FontStyle.Bold, GraphicsUnit.Pixel);
            fTftS = new Font(ui, 17f, FontStyle.Bold, GraphicsUnit.Pixel);
        }
        Font fTftA, fTftB, fTftL, fTftS;

        // ------------------------------------------------------------------ Tasten
        void Add(float x, float y, float w, float h, string text, Func<bool> on, Action click, bool always = false)
        {
            btns.Add(new Btn { R = new RectangleF(x, y, w, h), Text = () => text, On = on, Click = click, AlwaysEnabled = always });
        }

        static string PreName(int lvl) { return lvl <= 0 ? "IPO" : "AMP" + Math.Min(2, lvl); }
        static string AttName(int lvl) { return lvl <= 0 ? "ATT" : (lvl * 6) + " dB"; }

        // ------------------------------------------------------------------ Darstellung je Funkgerät
        /// <summary>FT-2000: türkises Anzeigefeld wie das VFD des Geräts; sonst K3-Bernstein.</summary>
        bool Vfd { get { return cfg.IsFt2000; } }
        /// <summary>IC-7300: schwarzer Bildschirm mit weißer Schrift wie der Touchscreen des Geräts.</summary>
        bool Tft { get { return cfg.IsIc7300; } }
        static readonly Color TftInk = Color.FromArgb(242, 243, 245);
        static readonly Color TftDim = Color.FromArgb(70, 74, 80);
        static readonly Color TftB = Color.FromArgb(197, 201, 207);
        static readonly Color VfdInk = Color.FromArgb(89, 227, 242);
        static readonly Color VfdGhost = Color.FromArgb(16, 44, 48);
        static readonly Color VfdOrange = Color.FromArgb(255, 171, 74);

        void BuildButtons()
        {
            var s = cat.State;
            // linke Spalte
            float lx = 24, ly = 44, lw = 66, lh = 27, ld = 31;
            // PRE/ATT: beim FT-2000 durchschalten (IPO/AMP1/AMP2, ATT 6/12/18 dB)
            btns.Add(new Btn { R = new RectangleF(lx, ly + 0 * ld, lw, lh), Text = () => cfg.IsFt2000 ? PreName(s.PreLvl) : cfg.IsIc7300 ? (s.PreLvl > 0 ? "P.AMP" + s.PreLvl : "P.AMP") : "PRE", On = () => s.Pre, Click = cat.CyclePre });
            btns.Add(new Btn { R = new RectangleF(lx, ly + 1 * ld, lw, lh), Text = () => !cfg.IsFt2000 || s.AttLvl == 0 ? "ATT" : AttName(s.AttLvl), On = () => s.Att, Click = cat.CycleAtt });
            Add(lx, ly + 2 * ld, lw, lh, "NB", () => s.Nb, () => cat.SetNb(!s.Nb));
            btns.Add(new Btn { R = new RectangleF(lx, ly + 3 * ld, lw, lh), Text = () => cfg.IsFt2000 ? "DNR" : "NR", On = () => s.Nr, Click = cat.ToggleNr });
            btns.Add(new Btn { R = new RectangleF(lx, ly + 4 * ld, lw, lh), Text = () => "ANT " + s.Ant, On = () => false, Click = () => cat.SetAnt(s.Ant == 1 ? 2 : 1), Show = () => !cfg.IsIc7300 });
            Add(lx, ly + 5 * ld, lw, lh, "RX ANT", () => s.RxAnt, () => cat.SetRxAnt(!s.RxAnt));
            btns[btns.Count - 1].Show = () => !cfg.IsIc7300;   // IC-7300: nur eine Antenne
            Add(lx, ly + 6 * ld, lw, lh, "RIT", () => s.Rit, () => cat.SetRit(!s.Rit));
            btns[btns.Count - 1].Show = () => !cfg.IsIc7300;
            Add(lx, ly + 4 * ld, lw, lh, "RIT", () => s.Rit, () => cat.SetRit(!s.Rit));   // IC-7300: rückt nach oben (kein ANT/RX ANT)
            btns[btns.Count - 1].Show = () => cfg.IsIc7300;

            // Ein/Aus (FT-2000: PS, IC-7300: CI-V 18); auch ohne Antwort des Geräts bedienbar
            btns.Add(new Btn
            {
                R = new RectangleF(236, 7, 84, 24), AlwaysEnabled = true, Show = () => cfg.HasPower,
                Text = () => "POWER",
                On = () => cat.Link == LinkState.Connected && !cat.PoweredOff,
                Click = () => { if (PowerClick != null) PowerClick(remoteClick); }
            });

            // rechts unter dem Knopf
            float bw = 62, bh = 27, gap = 8, rx0 = knobC.X - (3 * bw + 2 * gap) / 2;
            Add(rx0, 236, bw, bh, "A/B", () => false, () => cat.SwapAB());
            Add(rx0 + bw + gap, 236, bw, bh, "A→B", () => false, () => cat.CopyAtoB());
            Add(rx0 + 2 * (bw + gap), 236, bw, bh, "SPLIT", () => s.Split, () => cat.SetSplit(!s.Split));
            Add(rx0, 272, bw, bh, "10 Hz", () => cfg.Step == 10, () => { cfg.Step = 10; Invalidate(); }, true);
            Add(rx0 + bw + gap, 272, bw, bh, "100 Hz", () => cfg.Step == 100, () => { cfg.Step = 100; Invalidate(); }, true);
            Add(rx0 + 2 * (bw + gap), 272, bw, bh, "1 kHz", () => cfg.Step == 1000, () => { cfg.Step = 1000; Invalidate(); }, true);

            // untere Reihe
            float by = 352, bh2 = 30;
            string[] modes = { "LSB", "USB", "CW", "DATA", "AM", "FM" };
            int[] mdCodes = { 1, 2, 3, 6, 5, 4 };
            for (int i = 0; i < modes.Length; i++)
            {
                int md = mdCodes[i]; string name = modes[i];
                btns.Add(new Btn
                {
                    R = new RectangleF(24 + i * 50, by, 45, bh2),
                    Text = () => md == 6 && cfg.IsFt2000 ? "PKT" : name,
                    On = () => s.Mode == md || (md == 3 && s.Mode == 7) || (md == 6 && s.Mode == 9),
                    Click = () => cat.SetMode(md),
                    Show = () => !cfg.IsIc7300
                });
            }
            // IC-7300: eigene Modusreihe (CW-R und RTTY getrennt, DATA schaltet USB-D/LSB-D)
            string[] icModes = { "LSB", "USB", "CW", "CW-R", "RTTY", "AM", "FM", "DATA" };
            int[] icCodes = { 1, 2, 3, 7, 8, 5, 4, -1 };
            for (int i = 0; i < icModes.Length; i++)
            {
                int md = icCodes[i]; string name = icModes[i];
                btns.Add(new Btn
                {
                    R = new RectangleF(24 + i * 41, by, 38, bh2),
                    Text = () => name,
                    On = md < 0 ? (Func<bool>)(() => s.Mode == 6 || s.Mode == 9)
                                : () => s.Mode == md || (md == 1 && s.Mode == 9) || (md == 2 && s.Mode == 6),
                    Click = md < 0 ? (Action)(() => cat.SetMode(s.Mode == 6 ? 2 : s.Mode == 9 ? 1 : s.Mode == 1 ? 9 : 6))
                                   : () => cat.SetMode(md),
                    Show = () => cfg.IsIc7300
                });
            }
            int[] bws = { 250, 400, 2400 };
            for (int i = 0; i < bws.Length; i++)
            {
                int hz = bws[i];
                Add(344 + i * 53, by, 48, bh2, hz.ToString(), () => Math.Abs(s.Bw * 10 - hz) <= 10, () => cat.SetBandwidth(hz));
                btns[btns.Count - 1].Show = () => !cfg.IsIc7300;
                int fl = i + 1;
                btns.Add(new Btn { R = new RectangleF(358 + i * 50, by, 46, bh2), Text = () => "FIL" + fl, On = () => s.FilSlot == fl, Click = () => cat.SetFilterSlot(fl), Show = () => cfg.IsIc7300 });
            }
            for (int i = 0; i < BandNames.Length; i++)
            {
                int bn = i;
                Add(526 + i * 47, by, 42, bh2, BandNames[i], () => s.Band == bn, () => cat.SetBand(bn));
            }
        }

        // ------------------------------------------------------------------ Geometrie
        void UpdateTransform()
        {
            float dh = DesignH, dw = DesignW;
            scale = Math.Min(Width / dw, Height / dh);
            if (scale <= 0) scale = 0.01f;
            ox = (Width - dw * scale) / 2f;
            oy = (Height - dh * scale) / 2f;
        }

        /// <summary>Koordinaten der Frontplatte (unterhalb des Panadapters).</summary>
        PointF ToDesign(Point p) { Relayout(); var r = ToRaw(p); return new PointF(r.X - rK3.X, r.Y - rK3.Y); }
        /// <summary>Rohe Design-Koordinaten (inkl. Panadapter oben).</summary>
        PointF ToRaw(Point p) { if (remoteRaw.HasValue) return remoteRaw.Value; return new PointF((p.X - ox) / scale, (p.Y - oy) / scale); }
        /// <summary>Gesetzt, während eine Mausaktion aus dem Browser verarbeitet wird (Design-Koordinaten).</summary>
        PointF? remoteRaw;

        Btn HitButton(PointF p)
        {
            foreach (var b in btns) if (b.Visible && b.R.Contains(p)) return b;
            return HitFnButton(p);
        }

        bool InKnob(PointF p)
        {
            float dx = p.X - knobC.X, dy = p.Y - knobC.Y;
            return dx * dx + dy * dy <= KnobR * KnobR;
        }

        // ------------------------------------------------------------------ Zeichnen
        protected override void OnPaint(PaintEventArgs e)
        {
            UpdateTransform();
            PaintScene(e.Graphics, ClientRectangle, scale, ox, oy);
        }

        /// <summary>Zeichnet die komplette Oberfläche (auch für den Webserver in ein Bitmap).</summary>
        void PaintScene(Graphics g, Rectangle client, float scale, float ox, float oy)
        {
            using (var bg = new LinearGradientBrush(client.Width > 0 && client.Height > 0 ? client : new Rectangle(0, 0, 1, 1),
                       Color.FromArgb(43, 44, 47), Color.FromArgb(21, 22, 24), LinearGradientMode.Vertical))
                g.FillRectangle(bg, client);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(ox, oy);
            g.ScaleTransform(scale, scale);
            Relayout();
            var baseTf = g.Transform;
            if (ShowPan) { g.TranslateTransform(rPan.X, rPan.Y); DrawPan(g); g.Transform = baseTf; }
            g.TranslateTransform(rK3.X, rK3.Y);

            // Marke
            using (var b = new SolidBrush(Color.FromArgb(235, 235, 235)))
            {
                // Modell groß, Programmname klein daneben
                string model = cfg.RadioName;
                g.DrawString(model, fBrand, b, 22, 6);
                float mw = g.MeasureString(model, fBrand).Width;
                using (var b2 = new SolidBrush(Color.FromArgb(170, 170, 170)))
                    g.DrawString("ML-CONTROL", fBrandSmall, b2, 22 + mw + 2, 13);
            }

            DrawLcd(g);
            DrawSlider(g);
            DrawKnob(g);

            // Gruppenbeschriftungen
            DrawGroup(g, "MODE", 24, 294);
            DrawGroup(g, "FILTER", 344, 154);
            DrawGroup(g, "BAND", 526, 512);
            using (var b = new SolidBrush(Color.FromArgb(220, 220, 220)))
            {
                // „TUNING“ + Hinweis nebeneinander, gemeinsam über dem Knopf zentriert (Länge je nach Sprache)
                string wl = Lng.T("Mausrad");
                float wa = g.MeasureString("TUNING", fLbl).Width, ww = g.MeasureString(wl, fLbl).Width;
                float x0 = knobC.X + 9 - (wa + ww + 2) / 2;
                g.DrawString("TUNING", fLbl, b, x0, 40);
                using (var y = new SolidBrush(Color.FromArgb(232, 192, 64)))
                    g.DrawString(wl, fLbl, y, x0 + wa + 2, 40);
            }

            foreach (var b in btns) if (b.Visible) DrawButton(g, b);
            g.Transform = baseTf;
            if (ShowFn) { g.TranslateTransform(rFn.X, rFn.Y); DrawFn(g); g.Transform = baseTf; }
            if (rowLayout)
                using (var p = new Pen(Color.FromArgb(70, 70, 70)))
                {
                    g.DrawLine(p, 0, rPg.Y + 1, designW, rPg.Y + 1);
                    g.DrawLine(p, rPg.X, rPg.Y + 8, rPg.X, rPg.Y + RowH - 8);
                }
            if (ShowAg) { g.TranslateTransform(rAg.X, rAg.Y); DrawAg(g); g.Transform = baseTf; }
            if (ShowPg) { g.TranslateTransform(rPg.X, rPg.Y); DrawPgxl(g); g.Transform = baseTf; }
        }

        void DrawGroup(Graphics g, string text, float x, float w)
        {
            using (var b = new SolidBrush(Color.FromArgb(150, 160, 170)))
                g.DrawString(text, fLbl, b, x, 328);
            using (var p = new Pen(Color.FromArgb(70, 70, 70), 1f))
                g.DrawLine(p, x, 344, x + w, 344);
        }

        static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void DrawButton(Graphics g, Btn b)
        {
            bool enabled = (LinkOk || b.AlwaysEnabled) && b.Usable;
            bool on = enabled && b.On();
            bool isHover = enabled && b == hover;
            bool isPressed = enabled && b == pressed && isHover;
            var r = b.R;
            if (isPressed) r.Offset(0, 1);
            using (var path = Round(r, 3))
            {
                Color c1 = isHover ? Color.FromArgb(78, 79, 84) : Color.FromArgb(58, 59, 62);
                Color c2 = isHover ? Color.FromArgb(44, 45, 48) : Color.FromArgb(32, 33, 36);
                if (isPressed) { var t = c1; c1 = c2; c2 = t; }
                using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), c1, c2, LinearGradientMode.Vertical))
                    g.FillPath(br, path);
                using (var pen = new Pen(Color.Black, 1f)) g.DrawPath(pen, path);
                using (var hl = new Pen(Color.FromArgb(85, 85, 85), 1f)) g.DrawLine(hl, r.X + 3, r.Y + 1, r.Right - 3, r.Y + 1);
                if (on)
                    using (var pen = new Pen(Amber, 2f)) g.DrawPath(pen, path);
            }
            Color tc = !enabled ? Color.FromArgb(110, 110, 110) : on ? AmberText : Color.FromArgb(238, 238, 238);
            using (var tb = new SolidBrush(tc))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(b.Text(), fBtn, tb, new RectangleF(r.X, r.Y + 1, r.Width, r.Height), sf);
        }

        void DrawLcd(Graphics g)
        {
            using (var path = Round(lcdOuter, 8))
            using (var b = new SolidBrush(Color.FromArgb(11, 11, 11)))
                g.FillPath(b, path);

            var L = lcd;
            var st = cat.State;
            bool on = LinkOk;

            // Hintergrundbeleuchtung
            var state = g.Save();
            using (var clip = Round(L, 4))
            {
                g.SetClip(clip);
                if (Vfd || Tft)
                {
                    // FT-2000: dunkles Vakuum-Fluoreszenz-Display, IC-7300: schwarzer Bildschirm
                    using (var b = new SolidBrush(Tft ? Color.Black : Color.FromArgb(3, 7, 7))) g.FillRectangle(b, L);
                }
                else if (on)
                {
                    using (var b = new SolidBrush(Color.FromArgb(196, 122, 23))) g.FillRectangle(b, L);
                    var er = RectangleF.Inflate(L, L.Width * 0.18f, L.Height * 0.45f);
                    using (var ep = new GraphicsPath())
                    {
                        ep.AddEllipse(er);
                        using (var pb = new PathGradientBrush(ep))
                        {
                            pb.CenterColor = Color.FromArgb(247, 186, 82);
                            pb.SurroundColors = new[] { Color.FromArgb(196, 122, 23) };
                            pb.CenterPoint = new PointF(L.X + L.Width / 2, L.Y + L.Height * 0.4f);
                            g.FillPath(pb, ep);
                        }
                    }
                }
                else
                {
                    using (var b = new LinearGradientBrush(L, Color.FromArgb(62, 44, 20), Color.FromArgb(40, 28, 12), LinearGradientMode.Vertical))
                        g.FillRectangle(b, L);
                }
            }
            g.Restore(state);

            Color ink = Tft ? (on ? TftInk : TftDim) : Vfd ? (on ? VfdInk : Color.FromArgb(40, 100, 108)) : on ? Ink : Color.FromArgb(90, 70, 40);
            Color ghost = Tft ? Color.FromArgb(34, 36, 40) : Vfd ? VfdGhost : Color.FromArgb(on ? 22 : 12, 40, 20, 0);
            using (var inkVfoB = new SolidBrush(Vfd ? VfdOrange : Tft ? TftB : ink))
            using (var inkB = new SolidBrush(ink))
            using (var ghostB = new SolidBrush(ghost))
            {
                var typo = StringFormat.GenericTypographic;

                // ---- S-Meter (K31: 0..21, S9 = 9, darüber 5 dB/Segment); bei TX: PWR bzw. ALC aus BG
                float sx = L.X + 24, sy = L.Y + 20, segW = 13, segH = 10, segG = 2;
                bool tx = on && st.Tx;
                int sm;
                if (!tx) sm = on ? st.SMeter : 0;
                else if (st.Bg < 0 || !st.BgTx) sm = 0;
                else sm = (int)Math.Round(st.Bg * 21.0 / (st.TxMeter == 1 ? 7.0 : 12.0));
                for (int i = 1; i <= 21; i++)
                {
                    var r = new RectangleF(sx + (i - 1) * (segW + segG), sy, segW, segH);
                    using (var b = new SolidBrush(i <= sm ? ink : ghost)) g.FillRectangle(b, r);
                }
                smHit = new RectangleF(L.X, L.Y, sx + 21 * (segW + segG) - L.X, sy + segH + 18 - L.Y);
                var csf = new StringFormat { Alignment = StringAlignment.Center };
                float step = segW + segG;
                if (!tx)
                {
                    string[] lab = { "1", "3", "5", "7", "9", "+20", "+40", "+60" };
                    int[] pos = { 1, 3, 5, 7, 9, 13, 17, 21 };
                    g.DrawString("S", fScale, inkB, L.X + 8, L.Y + 5);
                    for (int i = 0; i < lab.Length; i++)
                        g.DrawString(lab[i], fScale, inkB, sx + (pos[i] - 1) * step + segW / 2, L.Y + 5, csf);
                    string smTxt = !on ? "" : sm <= 9 ? "S" + Math.Max(sm, 0) : "S9+" + (sm - 9) * 5;
                    g.DrawString("S-METER   " + smTxt, fLbl, inkB, L.X + 8, sy + segH + 3);
                }
                else if (st.TxMeter == 1)
                {
                    g.DrawString("A", fScale, inkB, L.X + 8, L.Y + 5);
                    for (int a = 1; a <= 7; a++)
                        g.DrawString(a.ToString(), fScale, inkB, sx + (a * 3 - 1) * step + segW / 2, L.Y + 5, csf);
                    g.DrawString("ALC   " + TxMeterText().Substring(4), fLbl, inkB, L.X + 8, sy + segH + 3);
                }
                else
                {
                    int wpb = WattPerBar;
                    g.DrawString("W", fScale, inkB, L.X + 8, L.Y + 5);
                    for (int bar = 2; bar <= 12; bar += 2)
                    {
                        float x = sx + (bar * 21f / 12f - 1) * step + segW / 2;
                        g.DrawString((bar * wpb).ToString(), fScale, inkB, x, L.Y + 5, csf);
                    }
                    g.DrawString("PWR   " + TxMeterText().Substring(4), fLbl, inkB, L.X + 8, sy + segH + 3);
                }

                // ---- Filtergrafik
                float cx = L.Right - 92, baseY = L.Y + 36, topY = L.Y + 10;
                int bwHz = st.Bw * 10;
                using (var p = new Pen(ink, 2f)) g.DrawLine(p, cx - 80, baseY, cx + 80, baseY);
                if (on && bwHz > 0)
                {
                    float half = Math.Max(3f, Math.Min(66f, bwHz / 3000f * 60f));
                    using (var p = new Pen(ink, 3f) { LineJoin = LineJoin.Miter })
                        g.DrawLines(p, new[] { new PointF(cx - half - 7, baseY), new PointF(cx - half, topY), new PointF(cx + half, topY), new PointF(cx + half + 7, baseY) });
                    using (var p = new Pen(ink, 1f) { DashStyle = DashStyle.Dot }) g.DrawLine(p, cx, topY - 4, cx, baseY);
                }
                g.DrawString(on && bwHz > 0 ? "BW " + (bwHz / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) : "BW", fLbl, inkB, cx, baseY + 3, csf);

                // ---- VFO A
                g.DrawString("VFO A", fLbl, inkB, L.X + 10, L.Y + 50);
                if (on && FcActive && KnobTarget == 0) DrawTag(g, "FC", L.X + 52, L.Y + 50, ink);
                string fa = on ? FmtFreq(st.FreqA) : FmtFreq(0);
                float ax = L.X + 6, ay = L.Y + 66;
                if (Tft) { if (on) g.DrawString(fa, fTftA, inkB, ax, ay - 6, typo); }   // IC-7300: keine Segmentschatten
                else
                {
                    g.DrawString(GhostOf(fa), fA, ghostB, ax, ay, typo);
                    if (on) g.DrawString(fa, fA, inkB, ax, ay, typo);
                }

                // ---- VFO B (rechtsbündig)
                string fb = on ? FmtFreq(st.FreqB) : FmtFreq(0);
                var fBx = Tft ? fTftB : fB;
                float bwid = g.MeasureString(Tft ? fb : GhostOf(fb), fBx, 1000, typo).Width;
                float bx = L.Right - 10 - bwid, by = L.Y + 96;
                var rsf = new StringFormat { Alignment = StringAlignment.Far };
                g.DrawString("VFO B", fLbl, inkVfoB, L.Right - 10, L.Y + 80, rsf);
                if (on && FcActive && KnobTarget == 1) DrawTag(g, "FC", L.Right - 84, L.Y + 80, ink);
                if (!Tft) g.DrawString(GhostOf(fb), fB, ghostB, bx, by, typo);
                if (on) g.DrawString(fb, fBx, inkVfoB, bx, by, typo);

                // ---- Textzeile (14 Segment; IC-7300: Bildschirmschrift mit Filterkennung)
                if (on)
                {
                    if (Tft)
                    {
                        string mn = ModeName(st.Mode);
                        g.DrawString(mn, fTftL, inkB, L.X + 10, L.Y + 140, typo);
                        float mx = L.X + 18 + g.MeasureString(mn, fTftL, 1000, typo).Width;
                        string fil = "FIL" + Math.Max(1, st.FilSlot);
                        var fs = g.MeasureString(fil, fScale);
                        var fr = new RectangleF(mx, L.Y + 145, fs.Width + 4, fs.Height + 1);
                        using (var b = new SolidBrush(Color.FromArgb(217, 220, 225))) g.FillRectangle(b, fr);
                        g.DrawString(fil, fScale, Brushes.Black, fr.X + 2, fr.Y + 1);
                        g.DrawString(BandName(st.Band), fTftL, inkB, fr.Right + 10, L.Y + 140, typo);
                    }
                    else
                    g.DrawString(ModeName(st.Mode) + "  " + BandName(st.Band), f14, inkB, L.X + 10, L.Y + 140, typo);
                    bool ritTarget = FcActive && KnobTarget == 2;
                    string pw;
                    if (st.Rit || st.Xit || ritTarget)
                        pw = (st.Xit && !st.Rit ? "XIT" : "RIT") + (st.RitOffset < 0 ? "-" : "+") +
                             (Math.Abs(st.RitOffset) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
                    else
                        pw = st.Power >= 0 ? "PWR " + st.Power + "W" : "PWR ---";
                    var fpw = Tft ? fTftS : f14s;
                    if (Tft) pw = pw.Replace("PWR ", "Po ").Replace("XIT", "ΔTX");
                    float pwW = g.MeasureString(pw, fpw, 1000, typo).Width;
                    g.DrawString(pw, fpw, inkB, L.Right - 10 - pwW, L.Y + 144, typo);
                    if (ritTarget) DrawTag(g, "FC", L.Right - 10 - pwW - 30, L.Y + 147, ink);
                }
                else
                {
                    string nl = cat.PoweredOff ? "POWER OFF" : "NO LINK";
                    float w = g.MeasureString(nl, fNoLink, 1000, typo).Width;
                    using (var b = new SolidBrush(Vfd ? Color.FromArgb(170, 89, 227, 242) : Color.FromArgb(150, 232, 163, 58)))
                        g.DrawString(nl, fNoLink, b, L.X + (L.Width - w) / 2, L.Y + 136, typo);
                }

                // ---- Icons
                var icons = new List<KeyValuePair<string, bool>>
                {
                    new KeyValuePair<string,bool>("NB", st.Nb),
                    new KeyValuePair<string,bool>("NR", st.Nr),
                    new KeyValuePair<string,bool>("PRE", st.Pre),
                    new KeyValuePair<string,bool>("ATT", st.Att),
                    new KeyValuePair<string,bool>("ANT" + st.Ant, true),
                    new KeyValuePair<string,bool>("RX ANT", st.RxAnt),
                    new KeyValuePair<string,bool>("SPLT", st.Split),
                    new KeyValuePair<string,bool>("RIT", st.Rit),
                    new KeyValuePair<string,bool>("XIT", st.Xit),
                };
                if (cfg.IsIc7300)
                    icons = new List<KeyValuePair<string, bool>>
                    {
                        new KeyValuePair<string,bool>(st.PreLvl > 0 ? "P.AMP" + st.PreLvl : "P.AMP", st.Pre),
                        new KeyValuePair<string,bool>("ATT", st.Att),
                        new KeyValuePair<string,bool>("NB", st.Nb),
                        new KeyValuePair<string,bool>("NR", st.Nr),
                        new KeyValuePair<string,bool>("AN", st.Notch),
                        new KeyValuePair<string,bool>("MN", st.ManNotch),
                        new KeyValuePair<string,bool>(st.Agc == 2 ? "AGC-F" : st.Agc == 3 ? "AGC-M" : "AGC-S", true),
                        new KeyValuePair<string,bool>("SPLIT", st.Split),
                        new KeyValuePair<string,bool>("RIT", st.Rit),
                        new KeyValuePair<string,bool>("ΔTX", st.Xit),
                        new KeyValuePair<string,bool>("TUNER", st.Atu),
                        new KeyValuePair<string,bool>("VOX", st.Vox),
                    };
                if (cfg.IsFt2000)
                    icons = new List<KeyValuePair<string, bool>>
                    {
                        new KeyValuePair<string,bool>(PreName(st.PreLvl), true),
                        new KeyValuePair<string,bool>(st.AttLvl > 0 ? "ATT " + st.AttLvl * 6 : "ATT", st.Att),
                        new KeyValuePair<string,bool>("NB", st.Nb),
                        new KeyValuePair<string,bool>("DNR", st.Nr),
                        new KeyValuePair<string,bool>("DNF", st.Notch),
                        new KeyValuePair<string,bool>("ANT" + st.Ant, true),
                        new KeyValuePair<string,bool>("RX ANT", st.RxAnt),
                        new KeyValuePair<string,bool>("SPLIT", st.Split),
                        new KeyValuePair<string,bool>("RIT", st.Rit),
                        new KeyValuePair<string,bool>("XIT", st.Xit),
                        new KeyValuePair<string,bool>("ATU", st.Atu),
                        new KeyValuePair<string,bool>("LOCK", st.Lock),
                    };
                float ix = L.X + 10, iy = L.Y + 176;
                foreach (var ic in icons)
                {
                    bool a = on && ic.Value;
                    if (Tft)
                    {
                        // IC-7300: Anzeigen als kleine umrandete Kästchen
                        var isz = g.MeasureString(ic.Key, fScale);
                        var ir = new RectangleF(ix, iy, isz.Width + 4, isz.Height + 2);
                        using (var pn = new Pen(a ? Color.FromArgb(200, 204, 210) : Color.FromArgb(52, 55, 60)))
                        {
                            if (a) using (var b = new SolidBrush(Color.FromArgb(38, 40, 44))) g.FillRectangle(b, ir);
                            g.DrawRectangle(pn, ir.X, ir.Y, ir.Width, ir.Height);
                        }
                        using (var b = new SolidBrush(a ? Color.White : Color.FromArgb(82, 86, 92))) g.DrawString(ic.Key, fScale, b, ix + 2, iy + 1);
                        ix += ir.Width + 5;
                        continue;
                    }
                    using (var b = new SolidBrush(a ? ink : ghost)) g.DrawString(ic.Key, fIcon, b, ix, iy);
                    ix += g.MeasureString(ic.Key, fIcon).Width + 6;
                }
                if (on)
                {
                    string rt = st.Tx ? "TX" : "RX";
                    g.DrawString(rt, fIcon, inkB, L.Right - 10, iy, rsf);
                }
            }
        }

        /// <summary>Kleines invertiertes Kennzeichen im Display (z. B. „FC“ = FlexControl-Ziel).</summary>
        void DrawTag(Graphics g, string text, float x, float y, Color ink)
        {
            var sz = g.MeasureString(text, fLbl);
            var r = new RectangleF(x, y, sz.Width + 2, sz.Height);
            using (var path = Round(r, 2))
            using (var b = new SolidBrush(ink)) g.FillPath(b, path);
            using (var b = new SolidBrush(Vfd || Tft ? Color.Black : Color.FromArgb(240, 176, 72))) g.DrawString(text, fLbl, b, x + 1, y);
        }

        void DrawSlider(Graphics g)
        {
            var s = cat.State;
            int max = Math.Max(1, cfg.MaxPower);
            int val = sliderVal >= 0 ? sliderVal : Math.Max(0, s.Power);
            bool en = LinkOk && s.Power >= 0 || sliderVal >= 0;
            float frac = Math.Max(0f, Math.Min(1f, val / (float)max));

            using (var b = new SolidBrush(Color.FromArgb(220, 220, 220))) g.DrawString("PWR", fLbl, b, 116, sliderTrack.Y - 5);
            var t = sliderTrack;
            using (var path = Round(t, 3))
            {
                using (var b = new SolidBrush(Color.FromArgb(12, 12, 13))) g.FillPath(b, path);
                using (var p = new Pen(Color.Black)) g.DrawPath(p, path);
            }
            if (en && frac > 0)
            {
                var fr = new RectangleF(t.X, t.Y, Math.Max(6, t.Width * frac), t.Height);
                using (var path = Round(fr, 3))
                using (var b = new LinearGradientBrush(new RectangleF(fr.X, fr.Y - 1, fr.Width, fr.Height + 2), AccentHi, AccentLo, LinearGradientMode.Vertical))
                    g.FillPath(b, path);
            }
            float tx = t.X + t.Width * frac;
            var thumb = new RectangleF(tx - 9, t.Y - 8, 18, 24);
            using (var path = Round(thumb, 3))
            {
                using (var b = new LinearGradientBrush(new RectangleF(thumb.X, thumb.Y - 1, thumb.Width, thumb.Height + 2), Color.FromArgb(96, 97, 102), Color.FromArgb(34, 35, 38), LinearGradientMode.Vertical))
                    g.FillPath(b, path);
                using (var p = new Pen(Color.Black)) g.DrawPath(p, path);
                using (var p = new Pen(Color.FromArgb(20, 20, 20), 1.5f)) g.DrawLine(p, tx, thumb.Y + 6, tx, thumb.Bottom - 6);
            }
            string txt = en ? val + " W" : "--- W";
            using (var b = new SolidBrush(en ? AmberText : Color.FromArgb(110, 110, 110)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                g.DrawString(txt, fPwr, b, lcdOuter.Right, sliderTrack.Y - 8, sf);
        }

        void DrawKnob(Graphics g)
        {
            var c = knobC;
            var outer = new RectangleF(c.X - KnobR, c.Y - KnobR, 2 * KnobR, 2 * KnobR);
            // Schatten
            using (var b = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillEllipse(b, RectangleF.Inflate(new RectangleF(outer.X, outer.Y + 5, outer.Width, outer.Height), 2, 2));
            using (var b = new SolidBrush(Color.FromArgb(6, 6, 6))) g.FillEllipse(b, RectangleF.Inflate(outer, 3, 3));
            using (var b = new SolidBrush(Color.FromArgb(38, 39, 42))) g.FillEllipse(b, outer);
            // gerändelter Ring
            using (var p = new Pen(Color.FromArgb(28, 28, 30), 1.2f))
                for (int i = 0; i < 90; i++)
                {
                    double a = i * Math.PI * 2 / 90;
                    g.DrawLine(p, (float)(c.X + Math.Cos(a) * (KnobR - 12)), (float)(c.Y + Math.Sin(a) * (KnobR - 12)),
                                  (float)(c.X + Math.Cos(a) * (KnobR - 1)), (float)(c.Y + Math.Sin(a) * (KnobR - 1)));
                }
            var inner = RectangleF.Inflate(outer, -13, -13);
            using (var ep = new GraphicsPath())
            {
                ep.AddEllipse(inner);
                using (var pb = new PathGradientBrush(ep))
                {
                    pb.CenterPoint = new PointF(c.X - 16, c.Y - 20);
                    pb.CenterColor = Color.FromArgb(92, 93, 98);
                    pb.SurroundColors = new[] { Color.FromArgb(24, 24, 26) };
                    g.FillPath(pb, ep);
                }
            }
            // Fingermulde dreht mit der Frequenz
            long f = cat.State.FreqA;
            double ang = ((f / 10) % 100) / 100.0 * Math.PI * 2 - Math.PI / 2;
            float dr = KnobR - 34;
            var dc = new PointF((float)(c.X + Math.Cos(ang) * dr), (float)(c.Y + Math.Sin(ang) * dr));
            var dimple = new RectangleF(dc.X - 9, dc.Y - 9, 18, 18);
            using (var ep = new GraphicsPath())
            {
                ep.AddEllipse(dimple);
                using (var pb = new PathGradientBrush(ep))
                {
                    pb.CenterPoint = new PointF(dc.X + 2, dc.Y + 3);
                    pb.CenterColor = Color.FromArgb(40, 40, 42);
                    pb.SurroundColors = new[] { Color.FromArgb(4, 4, 4) };
                    g.FillPath(pb, ep);
                }
            }
            using (var p = new Pen(Color.FromArgb(80, 255, 255, 255), 1f)) g.DrawArc(p, dimple, 20, 120);
        }

        // ------------------------------------------------------------------ Formatierung
        static string FmtFreq(long hz)
        {
            if (hz <= 0) return "!-.---.--";
            long mhz = hz / 1000000, khz = (hz / 1000) % 1000, d = (hz / 10) % 100;
            string s = mhz.ToString(CultureInfo.InvariantCulture) + "." + khz.ToString("000") + "." + d.ToString("00");
            if (mhz < 10) s = "!" + s; // DSEG: '!' = leere Stelle
            return s;
        }

        static string GhostOf(string s)
        {
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++) if (c[i] != '.') c[i] = '8';
            return new string(c);
        }

        string ModeName(int md)
        {
            if (cfg.IsIc7300)
                switch (md) { case 6: return "USB-D"; case 9: return "LSB-D"; case 8: return "RTTY"; }
            switch (md)
            {
                case 1: return "LSB"; case 2: return "USB"; case 3: return "CW"; case 4: return "FM";
                case 5: return "AM"; case 6: return "DATA"; case 7: return "CW-R"; case 8: return "RTTY"; case 9: return "DATA-R";
                default: return "---";
            }
        }

        static string BandName(int bn)
        {
            if (bn >= 0 && bn < BandNames.Length) return BandNames[bn] + "M";
            if (bn >= 16 && bn <= 24) return "XV" + (bn - 15);
            return "";
        }

        // ------------------------------------------------------------------ Maus & Tastatur
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = ToDesign(e.Location);
            if (dragSlider) { SetSliderFromX(p.X); return; }
            if (FnMouseMove(p)) return;
            if (dragKnob)
            {
                double a = Math.Atan2(p.Y - knobC.Y, p.X - knobC.X);
                double d = a - knobLast;
                if (d > Math.PI) d -= 2 * Math.PI;
                if (d < -Math.PI) d += 2 * Math.PI;
                knobLast = a;
                knobAccum += d;
                double unit = Math.PI * 2 / 40; // 40 Schritte pro Umdrehung
                int steps = (int)(knobAccum / unit);
                if (steps != 0 && LinkOk) { knobAccum -= steps * unit; cat.TuneA(steps, cfg.Step); Invalidate(); }
                return;
            }
            AgMouseMove(e.Location);
            PgMouseMove(e.Location);
            if (InAg(e.Location)) { if (hover != null) { hover = null; Invalidate(); } Cursor = agHover >= 0 ? Cursors.Hand : Cursors.Default; return; }
            if (InPg(e.Location)) { if (hover != null) { hover = null; Invalidate(); } Cursor = pgHover >= 0 ? Cursors.Hand : Cursors.Default; return; }
            var raw = ToRaw(e.Location);
            bool inPan = InPanRegion(raw);
            var praw = inPan ? Sub(raw, rPan) : raw;
            var h = inPan ? HitPanButton(praw) : HitButton(p);
            if (h != hover) { hover = h; Invalidate(); }
            Cursor = (h != null || (!inPan && (sliderHit.Contains(p) || InKnob(p) || HitFnSlider(p) != null || smHit.Contains(p)))) ? Cursors.Hand
                   : (inPan && panArea.Contains(praw)) ? Cursors.Cross : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != null) { hover = null; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (AgMouseDown(e)) return;
            if (PgMouseDown(e)) return;
            if (e.Button != MouseButtons.Left) return;
            if (PanMouseDown(ToRaw(e.Location))) return;
            var p = ToDesign(e.Location);
            var b = HitButton(p);
            if (b != null) { pressed = b; Invalidate(); return; }
            if (FnMouseDown(p)) return;
            if (LinkOk && smHit.Contains(p)) { cat.SetTxMeter(cat.State.TxMeter == 1 ? 0 : 1); Invalidate(); return; }
            if (LinkOk && sliderHit.Contains(p)) { dragSlider = true; pwrTimer.Stop(); SetSliderFromX(p.X); Capture = true; return; }
            if (InKnob(p)) { dragKnob = true; knobAccum = 0; knobLast = Math.Atan2(p.Y - knobC.Y, p.X - knobC.X); Capture = true; }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var p = ToDesign(e.Location);
            if (dragSlider)
            {
                dragSlider = false; Capture = false;
                if (sliderVal >= 0) cat.SetPower(sliderVal);
                sliderVal = -1;
                Invalidate();
                return;
            }
            if (dragKnob) { dragKnob = false; Capture = false; return; }
            if (FnMouseUp()) return;
            if (pressed != null)
            {
                var b = pressed; pressed = null;
                bool inside = panBtns.Contains(b) ? b.R.Contains(Sub(ToRaw(e.Location), rPan))
                            : fnBtns.Contains(b) ? b.R.Contains(FnLocal(p)) : b.R.Contains(p);
                if (inside && (LinkOk || b.AlwaysEnabled) && b.Usable) b.Click();
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (!LinkOk) return;
            var p = ToDesign(e.Location);
            if (vfoARect.Contains(p)) EnterFreq(true);
            else if (vfoBRect.Contains(p)) EnterFreq(false);
        }

        void EnterFreq(bool a)
        {
            long cur = a ? cat.State.FreqA : cat.State.FreqB;
            using (var f = new FreqForm(a ? "VFO A" : "VFO B", cur))
            {
                if (f.ShowDialog(FindForm()) == DialogResult.OK)
                {
                    if (a) cat.SetFreqA(f.Hz); else cat.SetFreqB(f.Hz);
                }
            }
        }

        void SetSliderFromX(float x)
        {
            float frac = (x - sliderTrack.X) / sliderTrack.Width;
            frac = Math.Max(0, Math.Min(1, frac));
            sliderVal = (int)Math.Round(frac * cfg.MaxPower);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int steps = e.Delta / 120;
            if (steps == 0) steps = Math.Sign(e.Delta);
            if (PanWheel(ToRaw(e.Location), steps)) return;
            if (!LinkOk) return;
            var p = ToDesign(e.Location);
            if (FnWheel(p, steps)) { Invalidate(); return; }
            if (sliderHit.Contains(p))
            {
                int baseVal = sliderVal >= 0 ? sliderVal : Math.Max(0, cat.State.Power);
                sliderVal = Math.Max(0, Math.Min(cfg.MaxPower, baseVal + steps));
                pwrTimer.Stop(); pwrTimer.Start();
            }
            else if (vfoBRect.Contains(p)) cat.TuneB(steps, cfg.Step);
            else cat.TuneA(steps, cfg.Step);
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Left || keyData == Keys.Right) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!LinkOk) return;
            switch (e.KeyCode)
            {
                case Keys.Up: case Keys.Right: cat.TuneA(1, cfg.Step); break;
                case Keys.Down: case Keys.Left: cat.TuneA(-1, cfg.Step); break;
                case Keys.PageUp: cat.TuneA(10, cfg.Step); break;
                case Keys.PageDown: cat.TuneA(-10, cfg.Step); break;
                default: return;
            }
            e.Handled = true;
            Invalidate();
        }
    }
}
