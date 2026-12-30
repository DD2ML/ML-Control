using System;
using System.Drawing;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Setup-Reiter „Relais (Denkovi)“: Bandumschaltung über die Denkovi-Relaiskarte per SNMP.</summary>
    public partial class SetupForm
    {
        readonly CheckBox chkRl = new CheckBox { AutoSize = true };
        readonly TextBox tbRlIp = new TextBox { Width = 150 };
        readonly TextBox tbRlCom = new TextBox { Width = 150 };
        readonly TextBox tbRlOid = new TextBox { Width = 250 };
        readonly RadioButton rbRlKeep = new RadioButton { AutoSize = true };
        readonly RadioButton rbRlOff = new RadioButton { AutoSize = true };
        readonly NumericUpDown nuRlWd = new NumericUpDown { Minimum = 2, Maximum = 120, Width = 54 };
        readonly CheckBox chkRlExit = new CheckBox { AutoSize = true };
        readonly ComboBox[] cbRlMap = new ComboBox[DenkoviRelay.BandNames.Length];
        readonly Label lRlState = new Label();

        void BuildRlTab(TabPage tp)
        {
            var pn = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            int y = 0;
            chkRl.Text = Lng.P("Bandumschaltung über Denkovi-Relaiskarte aktiv", "Band switching via Denkovi relay board enabled");
            chkRl.Font = new Font(Font, FontStyle.Bold);
            chkRl.Location = new Point(0, y); pn.Controls.Add(chkRl); y += 24;
            var h1 = Hint(Lng.P("Gilt nur für dieses Profil. Das Band wird laufend vom Funkgerät gelesen – auch Bandwechsel aus anderen Programmen oder am Gerät schalten um.",
                                "Applies to this profile only (e.g. enable it in the K3S profile only). The band is read from the radio continuously, so it also switches on band changes from other programs or at the radio."));
            h1.AutoSize = false; h1.MaximumSize = Size.Empty; h1.Size = new Size(530, 34); h1.Location = new Point(2, y); pn.Controls.Add(h1); y += 44;

            // Verbindung (links) und Verhalten (rechts)
            var gCon = new GroupBox { Text = Lng.P("Verbindung (SNMP v1)", "Connection (SNMP v1)"), Location = new Point(0, y), Size = new Size(212, 126) };
            Action<string, Control, int> row = (t, c, yy) =>
            {
                gCon.Controls.Add(new Label { Text = t, AutoSize = true, Location = new Point(10, yy + 3) });
                c.Location = new Point(82, yy); c.Width = 120; gCon.Controls.Add(c);
            };
            row(Lng.P("IP-Adresse", "IP address"), tbRlIp, 22);
            row("Community", tbRlCom, 52);
            row("OID", tbRlOid, 82);
            pn.Controls.Add(gCon);

            var gBeh = new GroupBox { Text = Lng.P("Verhalten", "Behaviour"), Location = new Point(218, y), Size = new Size(316, 178) };
            gBeh.Controls.Add(new Label { Text = Lng.P("Band ohne Relais (WARC, 6 m, außerhalb):", "Band without relay (WARC, 6 m, out of band):"), AutoSize = true, Location = new Point(10, 20) });
            rbRlKeep.Text = Lng.P("letztes Relais lassen", "keep last relay"); rbRlKeep.Location = new Point(14, 38);
            rbRlOff.Text = Lng.P("alle aus", "all off"); rbRlOff.Location = new Point(170, 38);
            gBeh.Controls.Add(rbRlKeep); gBeh.Controls.Add(rbRlOff);
            gBeh.Controls.Add(new Label { Text = "Watchdog", AutoSize = true, Location = new Point(10, 72) });
            nuRlWd.Location = new Point(76, 69); gBeh.Controls.Add(nuRlWd);
            gBeh.Controls.Add(new Label { Text = Lng.P("s ohne CAT → alle aus", "s without CAT → all off"), AutoSize = true, Location = new Point(134, 72) });
            chkRlExit.Text = Lng.P("beim Beenden alle Relais aus", "all relays off on exit"); chkRlExit.Location = new Point(12, 102);
            gBeh.Controls.Add(chkRlExit);
            gBeh.Controls.Add(new CheckBox { Text = Lng.P("nie während des Sendens umschalten", "never switch while transmitting"), AutoSize = true, Checked = true, Enabled = false, Location = new Point(12, 128) });
            gBeh.Controls.Add(new Label { Text = Lng.P("(Wechsel erfolgt nach Rückkehr auf RX)", "(change happens after returning to RX)"), AutoSize = true, ForeColor = SystemColors.GrayText, Location = new Point(30, 150) });
            pn.Controls.Add(gBeh);
            y += 186;

            // Bandzuordnung
            var gMap = new GroupBox { Text = Lng.P("Bandzuordnung", "Band assignment"), Location = new Point(0, y), Size = new Size(534, 76) };
            var map = cfg.RlMapArray;
            for (int i = 0; i < DenkoviRelay.BandNames.Length; i++)
            {
                int x = 8 + i * 47;
                gMap.Controls.Add(new Label { Text = DenkoviRelay.BandNames[i].Replace("m", " m"), AutoSize = false, Size = new Size(46, 16), TextAlign = ContentAlignment.MiddleCenter, Location = new Point(x, 20) });
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(x, 40), Width = 45 };
                cb.Items.Add("–");
                for (int r = 1; r <= 6; r++) cb.Items.Add("R" + r);
                cb.SelectedIndex = Math.Max(0, Math.Min(6, map[i]));
                cbRlMap[i] = cb;
                gMap.Controls.Add(cb);
            }
            pn.Controls.Add(gMap);
            y += 86;

            // Test
            var gTest = new GroupBox { Text = Lng.P("Test (schaltet sofort)", "Test (switches immediately)"), Location = new Point(0, y), Size = new Size(534, 104) };
            int bx = 10;
            Action<string, int?, int> tb = (t, rel, w) =>
            {
                var b = new Button { Text = t, Location = new Point(bx, 20), Size = new Size(w, 25) };
                b.Click += (s, e) =>
                {
                    Cursor = Cursors.WaitCursor;
                    lRlState.Text = DenkoviRelay.Test(tbRlIp.Text.Trim(), tbRlCom.Text.Trim(), tbRlOid.Text.Trim(), rel);
                    lRlState.ForeColor = (lRlState.Text.ToUpperInvariant().StartsWith("FEHLER") || lRlState.Text.ToUpperInvariant().StartsWith("ERROR")) ? Color.Firebrick : SystemColors.ControlText;
                    Cursor = Cursors.Default;
                };
                gTest.Controls.Add(b); bx += w + 4;
            };
            tb(Lng.P("Status lesen", "Read status"), null, 92);
            for (int r = 1; r <= 6; r++) tb("R" + r, r, 38);
            tb(Lng.P("Alle aus", "All off"), 0, 76);
            lRlState.AutoSize = true; lRlState.AutoSize = false; lRlState.Size = new Size(510, 20); lRlState.Location = new Point(10, 54);
            lRlState.Text = "–";
            gTest.Controls.Add(lRlState);
            var h2 = Hint(Lng.P("Solange das Setup offen ist, schaltet ML-Control die Relais nicht selbst.", "While the setup is open, ML-Control does not switch the relays by itself."));
            h2.AutoSize = false; h2.MaximumSize = Size.Empty; h2.Size = new Size(510, 18); h2.Location = new Point(10, 78); gTest.Controls.Add(h2);
            pn.Controls.Add(gTest);
            tp.Controls.Add(pn);

            chkRl.Checked = cfg.RlEnabled;
            tbRlIp.Text = cfg.RlIp; tbRlCom.Text = cfg.RlCommunity; tbRlOid.Text = cfg.RlOid;
            rbRlKeep.Checked = !cfg.RlUnassignedOff; rbRlOff.Checked = cfg.RlUnassignedOff;
            nuRlWd.Value = Math.Max(2, Math.Min(120, cfg.RlWatchdog));
            chkRlExit.Checked = cfg.RlOffOnExit;
        }

        void SaveRl()
        {
            cfg.RlEnabled = chkRl.Checked;
            if (tbRlIp.Text.Trim().Length > 0) cfg.RlIp = tbRlIp.Text.Trim();
            if (tbRlCom.Text.Trim().Length > 0) cfg.RlCommunity = tbRlCom.Text.Trim();
            if (tbRlOid.Text.Trim().Length > 0) cfg.RlOid = tbRlOid.Text.Trim();
            cfg.RlUnassignedOff = rbRlOff.Checked;
            cfg.RlWatchdog = (int)nuRlWd.Value;
            cfg.RlOffOnExit = chkRlExit.Checked;
            var m = new int[cbRlMap.Length];
            for (int i = 0; i < m.Length; i++) m[i] = Math.Max(0, cbRlMap[i].SelectedIndex);
            cfg.RlMapArray = m;
        }
    }
}
