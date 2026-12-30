using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Eckdaten eines unterstützten Funkgeräts. Ein neues Gerät wird hier eingetragen und erscheint dann im Setup und bei „Neues Profil“.</summary>
    public sealed class RadioInfo
    {
        public string Id;            // Wert in der Einstellungsdatei (Radio=…)
        public string Maker;         // Hersteller (Gruppierung)
        public string Model;         // Modellbezeichnung in der Liste
        public string Short;         // Kurzname für Titel, Panel, Meldungen
        public int Baud;             // Standard-Baudrate
        public int[] Powers;         // wählbare Höchstleistungen (W)
        public string[] PowerLabels; // passende Beschriftungen (deutsch; Übersetzung über Lng.T)
        public int DefaultPower;     // Index in Powers
        public bool CivAddr;         // CI-V-Adresse einstellbar
        public string IfaceDe, IfaceEn, WfDe, WfEn, HintDe, HintEn;

        public string Iface { get { return Lng.P(IfaceDe, IfaceEn); } }
        public string Waterfall { get { return Lng.P(WfDe, WfEn); } }
        public string Hint { get { return Lng.P(HintDe, HintEn); } }
        public string Title { get { return Maker + " " + Model; } }
        public override string ToString() { return Title; }

        /// <summary>Verbindungstest im Setup.</summary>
        public string Probe(string port, int baud, bool rtsDtrOff, int civ)
        {
            switch (Id)
            {
                case "FT2000": return K3Cat.ProbeFt(port, baud, rtsDtrOff);
                case "IC7300": return K3Cat.ProbeIc(port, baud, rtsDtrOff, (byte)civ);
                default: return K3Cat.Probe(port, baud, rtsDtrOff);
            }
        }
    }

    /// <summary>Zentrale Gerätetabelle. Nur fertig umgesetzte Geräte eintragen.</summary>
    public static class Radios
    {
        public static readonly RadioInfo[] All =
        {
            new RadioInfo
            {
                Id = "K3", Maker = "Elecraft", Model = "K3 / K3S", Short = "K3", Baud = 38400,
                Powers = new[] { 12, 100 }, PowerLabels = new[] { "12 W (K3/10, ohne KPA3)", "100 W (K3/100 mit KPA3)" }, DefaultPower = 1,
                IfaceDe = "CAT (RS-232/USB)", IfaceEn = "CAT (RS-232/USB)",
                WfDe = "RTL-SDR am RX-Ausgang", WfEn = "RTL-SDR on the RX output",
                HintDe = "Baudrate muss zu CONFIG:RS232 am K3 passen.", HintEn = "Baud rate must match CONFIG:RS232 on the K3."
            },
            new RadioInfo
            {
                Id = "FT2000", Maker = "Yaesu", Model = "FT-2000 / FT-2000D", Short = "FT-2000", Baud = 38400,
                Powers = new[] { 100, 200 }, PowerLabels = new[] { "100 W (FT-2000)", "200 W (FT-2000D)" }, DefaultPower = 0,
                IfaceDe = "CAT (RS-232)", IfaceEn = "CAT (RS-232)",
                WfDe = "keiner (später SDR)", WfEn = "none (SDR later)",
                HintDe = "Baudrate muss zum Menü CAT RATE am FT-2000 passen.", HintEn = "Baud rate must match menu CAT RATE on the FT-2000."
            },
            new RadioInfo
            {
                Id = "IC7300", Maker = "Icom", Model = "IC-7300", Short = "IC-7300", Baud = 115200,
                Powers = new[] { 100 }, PowerLabels = new[] { "100 W (IC-7300)" }, DefaultPower = 0, CivAddr = true,
                IfaceDe = "CI-V über USB", IfaceEn = "CI-V via USB",
                WfDe = "Geräte-Scope (CI-V 27)", WfEn = "radio scope (CI-V 27)",
                HintDe = "Menü SET > Connectors > CI-V: CI-V USB Baud Rate 115200 (für die Scope-Daten nötig), CI-V Address 94h, CI-V USB Port „Unlink from [REMOTE]“.",
                HintEn = "Menu SET > Connectors > CI-V: CI-V USB Baud Rate 115200 (needed for scope data), CI-V Address 94h, CI-V USB Port “Unlink from [REMOTE]”."
            },
        };

        public static RadioInfo Get(string id)
        {
            foreach (var r in All) if (string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }

        public static RadioInfo GetOrDefault(string id) { return Get(id) ?? All[0]; }

        /// <summary>Beschriftung einer Leistungsstufe in der Oberflächensprache.</summary>
        public static string PowerLabel(RadioInfo r, int i) { return Lng.T(r.PowerLabels[i]); }
    }

    /// <summary>Geräteauswahl: Suchfeld und nach Hersteller gruppierte Liste.</summary>
    public class RadioPicker : UserControl
    {
        readonly TextBox tbSearch = new TextBox { Dock = DockStyle.Top };
        readonly ListBox lb = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Window };
        RadioInfo sel;
        bool filling;

        public event EventHandler SelectionChanged;

        public RadioPicker()
        {
            Size = new Size(240, 150);
            lb.ItemHeight = Math.Max(18, (int)Math.Ceiling(Font.GetHeight()) + 6);
            var gap = new Panel { Dock = DockStyle.Top, Height = 4 };
            Controls.Add(lb); Controls.Add(gap); Controls.Add(tbSearch);
            SetCue(tbSearch, Lng.P("Funkgerät suchen …", "Search radio …"));
            tbSearch.TextChanged += (s, e) => Fill();
            lb.DrawItem += DrawItem;
            lb.SelectedIndexChanged += (s, e) =>
            {
                if (filling) return;
                var r = lb.SelectedItem as RadioInfo;
                if (r == null)
                {
                    // Überschrift angeklickt → nächsten Eintrag wählen
                    int i = lb.SelectedIndex;
                    if (i >= 0 && i + 1 < lb.Items.Count && lb.Items[i + 1] is RadioInfo) lb.SelectedIndex = i + 1;
                    else if (sel != null) Select(sel);
                    return;
                }
                if (r == sel) return;
                sel = r;
                var h = SelectionChanged; if (h != null) h(this, EventArgs.Empty);
            };
            Fill();
        }

        public RadioInfo Selected
        {
            get { return sel; }
            set { sel = value; Select(value); var h = SelectionChanged; if (h != null) h(this, EventArgs.Empty); }
        }

        void Select(RadioInfo r)
        {
            filling = true;
            lb.SelectedIndex = r != null ? lb.Items.IndexOf(r) : -1;
            filling = false;
        }

        void Fill()
        {
            string q = tbSearch.Text.Trim();
            filling = true;
            lb.BeginUpdate();
            lb.Items.Clear();
            foreach (var g in Radios.All.Where(r => q.Length == 0 || r.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).GroupBy(r => r.Maker))
            {
                lb.Items.Add(g.Key.ToUpperInvariant());
                foreach (var r in g) lb.Items.Add(r);
            }
            lb.EndUpdate();
            filling = false;
            if (sel != null && lb.Items.Contains(sel)) Select(sel);
        }

        void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var it = lb.Items[e.Index];
            var g = e.Graphics;
            var r = e.Bounds;
            if (it is RadioInfo)
            {
                bool on = (e.State & DrawItemState.Selected) != 0;
                using (var b = new SolidBrush(on ? SystemColors.Highlight : lb.BackColor)) g.FillRectangle(b, r);
                TextRenderer.DrawText(g, ((RadioInfo)it).Model, lb.Font, new Rectangle(r.X + 16, r.Y, r.Width - 16, r.Height),
                    on ? SystemColors.HighlightText : lb.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(244, 245, 247))) g.FillRectangle(b, r);
                using (var f = new Font(lb.Font.FontFamily, lb.Font.Size * 0.85f, FontStyle.Bold))
                    TextRenderer.DrawText(g, it.ToString(), f, new Rectangle(r.X + 4, r.Y, r.Width - 4, r.Height), Color.DimGray, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
        }

        static void SetCue(TextBox tb, string cue)
        {
            // Platzhaltertext (EM_SETCUEBANNER) – nur unter Windows, sonst ohne
            try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) tb.HandleCreated += (s, e) => SendMessage(tb.Handle, 0x1501, (IntPtr)1, cue); }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    }
}
