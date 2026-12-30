using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;

namespace K3Control
{
    /// <summary>Persistente Einstellungen in %AppData%\ML-Control\settings*.ini</summary>
    public class Settings
    {
        public string Radio = "K3";          // Funkgerät: K3 (Elecraft K3/K3S), FT2000 (Yaesu FT-2000) oder IC7300 (Icom IC-7300)
        public int IcAddr = 0x94;            // CI-V-Adresse (IC-7300: 94h)
        public string Port = "COM1";
        public int Baud = 38400;
        public int PollMs = 100;
        public bool AutoConnect = true;
        public bool RtsDtrOff = true;
        public int MaxPower = 100;     // 100 = K3/100 (KPA3), 12 = K3/10
        public int Step = 10;          // Abstimmschritt in Hz
        public bool TopMost = false;
        public bool FnOpen = false;          // Funktionsleiste aufgeklappt
        public int PanPos = 0;              // Panadapter: 0 rechts, 1 links, 2 oben, 3 unten
        public int WinLayout = -1;          // Layout, zu dem WinX/WinY/WinW/WinH gehören

        // FlexControl (Remote-VFO-Knopf)
        public bool FcEnabled = false;
        public string FcPort = "COM20";
        public bool FcAccel = true;
        public bool FcReverse = false;
        // Panadapter (RTL-SDR über rtl_tcp)
        public bool PanShow = false;
        public string PanHost = "127.0.0.1";
        public int PanPort = 1234;
        public bool PanAutoStart = true;
        public string PanExe = "";
        public int PanRate = 2048000;
        public int PanPpm = 0;
        public bool PanRtlAgc = true;
        public int PanGain = -1;          // Zehntel dB, -1 = automatisch
        public bool PanInvert = false;
        public long PanUpconv = 0;
        public bool PanDirectAuto = true;
        public int PanSpan = 100000;
        public int PanRef = -30;
        public int PanRange = 80;
        public int PanAvg = 4;
        public bool PanFixed = false;
        public bool PanPeak = false;
        public bool PanRxAnt = true;      // RX ANT beim Verbinden einschalten

        // Antenna Genius
        public bool AgEnabled = false;
        public string AgHost = "";
        public int AgTcpPort = 9007;
        public int AgRadioPort = 1;        // 1 = A, 2 = B
        public bool AgSetBand = true;      // Band aus der K3-Frequenz an den AG senden
        public string AgMem = "";          // Antennen pro Band: "port:band=rx/tx,…"

        // Power Genius XL
        // Audio / GhostLink-Server
        public bool GlEnabled = false;
        public string GlInstance = "K3s";
        public int GlTxPort = 0, GlRxPort = 0;      // 0 = aus dem Instanznamen
        public int GlBitrate = 32000;
        public string AuIn = "", AuOut = "";
        public int AuRxGain = 0, AuTxGain = 0;      // dB
        // Webserver
        public bool WebEnabled = false;
        public int WebPort = 8080;
        public string WebAllow = "192.168.0.0/16";
        public int WebFps = 8, WebQuality = 70;
        // Fernbetrieb im Browser: Audio, PTT, CW (WinKey)
        public bool WebAudio = true;
        public int WebAudioKbps = 24;
        public int PttMode = 0;              // 0 CAT (TX;/RX;), 1 RTS, 2 DTR
        public string PttPort = "";
        public int PttMaxSec = 180;
        public string WkPort = "";
        public int WkWpm = 28;
        public string[] WkMacros = { "CQ TEST DD2ML", "5NN 14", "TU", "DD2ML", "AGN?", "NR?", "QRZ?", "73" };
        public bool PgEnabled = false;
        public string PgHost = "";
        public int PgPort = 9008;
        public string PgAuth = "";

        // Denkovi-Relaiskarte (Bandumschaltung per SNMP)
        public bool RlEnabled = false;
        public string RlIp = "192.168.10.160";
        public string RlCommunity = "private";
        public string RlOid = ".1.3.6.1.4.1.19865.1.2.1.33.0";
        public string RlMap = "1,2,0,3,0,4,0,5,0,6,0";   // Relais je Band 160 … 6 m (0 = keins)
        public bool RlUnassignedOff = false;
        public int RlWatchdog = 10;
        public bool RlOffOnExit = true;

        /// <summary>Bandzuordnung als Feld (11 Bänder, Werte 0–6).</summary>
        public int[] RlMapArray
        {
            get
            {
                var m = DenkoviRelay.DefaultMap();
                var p = (RlMap ?? "").Split(',');
                for (int i = 0; i < m.Length && i < p.Length; i++) { int v; if (int.TryParse(p[i].Trim(), out v) && v >= 0 && v <= 6) m[i] = v; }
                return m;
            }
            set { RlMap = string.Join(",", value); }
        }

        // Flex-Emulation
        public bool FxEnabled = false;
        public string FxName = "K3-Control";
        public string FxSerial = "2450-1213-6600-0301";
        public string FxModel = "FLEX-6600";
        public string FxVersion = "auto";        // „auto“ = Version eines echten Flex im LAN übernehmen
        public string FxCall = "DD2ML";
        public int FxPanSpan = 100000;      // Spanne für Flex-Clients (unabhängig vom eigenen Panadapter)
        public int FxAudioLevel = 50;
        public string Language = "en";      // Oberflächensprache: en (Standard für Neuinstallationen) oder de
        public string FxCwPort = "";        // eigener COM-Port für die CW-Tastung durch Flex-Clients
        public int FxCwLine = 0;            // 0 = DTR, 1 = RTS
        public int FxCwDelay = 50;          // ms Ausgleichsverzögerung gegen Netz-Jitter       // Lautstärke des Remote-Audios (0–100, wie audio_level)
        public string FxIp = "";

        public string FcMap = "X1S=step,X2S=target,X3S=split,X1C=ab,X2C=ritclr,X3C=atob,X1L=bandup,X2L=banddn,X3L=rit";
        public int WinX = int.MinValue, WinY = int.MinValue, WinW = 0, WinH = 0;

        /// <summary>Tastenbelegung als Dictionary: Code (z. B. X1S) → Aktion.</summary>
        public Dictionary<string, string> GetFcMap()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (FcMap ?? "").Split(','))
            {
                int i = part.IndexOf('=');
                if (i > 0) d[part.Substring(0, i).Trim()] = part.Substring(i + 1).Trim();
            }
            return d;
        }

        public void SetFcMap(Dictionary<string, string> d)
        {
            var parts = new List<string>();
            foreach (var kv in d) if (!string.IsNullOrEmpty(kv.Value) && kv.Value != "none") parts.Add(kv.Key + "=" + kv.Value);
            FcMap = string.Join(",", parts.ToArray());
        }

        /// <summary>Gemerkte Antennen für Port/Band: true, wenn vorhanden.</summary>
        public bool GetAgMem(int port, int band, out int rx, out int tx)
        {
            rx = tx = -1;
            string key = port + ":" + band + "=";
            foreach (var part in (AgMem ?? "").Split(','))
            {
                if (!part.StartsWith(key)) continue;
                var v = part.Substring(key.Length).Split('/');
                if (v.Length == 2 && int.TryParse(v[0], out rx) && int.TryParse(v[1], out tx)) return true;
            }
            rx = tx = -1;
            return false;
        }

        public void SetAgMem(int port, int band, int rx, int tx)
        {
            string key = port + ":" + band + "=";
            var parts = new List<string>();
            foreach (var part in (AgMem ?? "").Split(',')) if (part.Length > 0 && !part.StartsWith(key)) parts.Add(part);
            parts.Add(key + rx + "/" + tx);
            AgMem = string.Join(",", parts.ToArray());
        }

        /// <summary>Profilname (Kommandozeile /profile:NAME); leer = Standardprofil.</summary>
        public static string Profile = "";
        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ML-Control"); }
        }
        public static string FileFor(string profile) { return Path.Combine(Dir, string.IsNullOrEmpty(profile) ? "settings.ini" : "settings_" + profile + ".ini"); }
        static string FilePath { get { return FileFor(Profile); } }

        /// <summary>Vorhandene Profile (ohne Standardprofil).</summary>
        public bool IsFt2000 { get { return Radio == "FT2000"; } }
        public bool IsIc7300 { get { return Radio == "IC7300"; } }
        public bool IsK3 { get { return !IsFt2000 && !IsIc7300; } }
        /// <summary>Gerät lässt sich per CAT ein-/ausschalten.</summary>
        public bool HasPower { get { return IsFt2000 || IsIc7300; } }
        /// <summary>Anzeigename des Funkgeräts.</summary>
        public string RadioName { get { return Radios.GetOrDefault(Radio).Short; } }
        public RadioInfo RadioInfo { get { return Radios.GetOrDefault(Radio); } }

        public static List<string> Profiles()
        {
            var l = new List<string>();
            try { foreach (var f in Directory.GetFiles(Dir, "settings_*.ini")) l.Add(Path.GetFileNameWithoutExtension(f).Substring(9)); } catch { }
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        /// <summary>Einmalig: Einstellungen und Logs aus dem früheren Ordner %AppData%\K3Control übernehmen.</summary>
        static void Migrate()
        {
            try
            {
                string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "K3Control");
                string oldIni = Path.Combine(old, "settings.ini");
                if (File.Exists(FileFor("")) || !File.Exists(oldIni)) return;
                Directory.CreateDirectory(Dir);
                File.Copy(oldIni, FileFor(""));
            }
            catch { }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (Profile.Length == 0) Migrate();
                if (!File.Exists(FilePath)) return s;
                s.Language = "de";   // bestehende Installation ohne Spracheintrag: bisherige Oberfläche (Deutsch) beibehalten
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i < 1) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    int n;
                    bool isNum = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                    switch (k)
                    {
                        case "Port": if (v.Length > 0) s.Port = v; break;
                        case "Baud": if (isNum) s.Baud = n; break;
                        case "PollMs": if (isNum && n >= 20) s.PollMs = n; break;
                        case "AutoConnect": s.AutoConnect = v == "1"; break;
                        case "RtsDtrOff": s.RtsDtrOff = v == "1"; break;
                        case "MaxPower": if (isNum && n > 0) s.MaxPower = n; break;
                        case "Step": if (isNum && n > 0) s.Step = n; break;
                        case "TopMost": s.TopMost = v == "1"; break;
                        case "LayoutSide": if (v == "0") s.PanPos = 2; break;   // bis 0.1.8
                        case "FnOpen": s.FnOpen = v == "1"; break;
                        case "PanPos": if (isNum && n >= 0 && n <= 3) s.PanPos = n; break;
                        case "WinLayout": if (isNum) s.WinLayout = n; break;
                        case "FcEnabled": s.FcEnabled = v == "1"; break;
                        case "FcPort": if (v.Length > 0) s.FcPort = v; break;
                        case "FcAccel": s.FcAccel = v == "1"; break;
                        case "FcReverse": s.FcReverse = v == "1"; break;
                        case "FcMap": s.FcMap = v; break;
                        case "FxEnabled": s.FxEnabled = v == "1"; break;
                        case "RlEnabled": s.RlEnabled = v == "1"; break;
                        case "RlIp": if (v.Length > 0) s.RlIp = v; break;
                        case "RlCommunity": if (v.Length > 0) s.RlCommunity = v; break;
                        case "RlOid": if (v.Length > 0) s.RlOid = v; break;
                        case "RlMap": if (v.Length > 0) s.RlMap = v; break;
                        case "RlUnassignedOff": s.RlUnassignedOff = v == "1"; break;
                        case "RlWatchdog": { int w; if (int.TryParse(v, out w) && w >= 2 && w <= 120) s.RlWatchdog = w; } break;
                        case "RlOffOnExit": s.RlOffOnExit = v == "1"; break;
                        case "FxName": if (v.Length > 0) s.FxName = v; break;
                        case "FxSerial": if (v.Length > 0) s.FxSerial = v; break;
                        case "FxModel": if (v.Length > 0) s.FxModel = v; break;
                        case "FxVersion": if (v.Length > 0) s.FxVersion = v == "4.1.5.39794" ? "auto" : v; break;
                        case "FxCall": s.FxCall = v; break;
                        case "Radio": s.Radio = Radios.GetOrDefault(v).Id; break;
                        case "IcAddr": { int a; if (int.TryParse(v, System.Globalization.NumberStyles.HexNumber, null, out a) && a > 0 && a < 0xE0) s.IcAddr = a; } break;
                        case "Language": s.Language = v == "de" ? "de" : "en"; break;
                        case "FxCwPort": s.FxCwPort = v; break;
                        case "FxCwLine": { int t; if (int.TryParse(v, out t)) s.FxCwLine = t == 1 ? 1 : 0; } break;
                        case "FxCwDelay": { int t; if (int.TryParse(v, out t)) s.FxCwDelay = Math.Max(0, Math.Min(500, t)); } break;
                        case "FxPanSpan": { int t; if (int.TryParse(v, out t) && t >= 5000) s.FxPanSpan = t; } break;
                        case "FxAudioLevel": { int t; if (int.TryParse(v, out t)) s.FxAudioLevel = Math.Max(0, Math.Min(100, t)); } break;
                        case "FxIp": s.FxIp = v; break;
                        case "GlEnabled": s.GlEnabled = v == "1"; break;
                        case "GlInstance": s.GlInstance = v; break;
                        case "GlTxPort": if (isNum && n >= 0) s.GlTxPort = n; break;
                        case "GlRxPort": if (isNum && n >= 0) s.GlRxPort = n; break;
                        case "GlBitrate": if (isNum && n >= 6000) s.GlBitrate = n; break;
                        case "AuIn": s.AuIn = v; break;
                        case "AuOut": s.AuOut = v; break;
                        case "AuRxGain": if (isNum) s.AuRxGain = n; break;
                        case "AuTxGain": if (isNum) s.AuTxGain = n; break;
                        case "WebEnabled": s.WebEnabled = v == "1"; break;
                        case "WebPort": if (isNum && n > 0) s.WebPort = n; break;
                        case "WebAllow": s.WebAllow = v; break;
                        case "WebAudio": s.WebAudio = v == "1"; break;
                        case "WebAudioKbps": if (isNum && n >= 8 && n <= 64) s.WebAudioKbps = n; break;
                        case "PttMode": if (isNum && n >= 0 && n <= 2) s.PttMode = n; break;
                        case "PttPort": s.PttPort = v; break;
                        case "PttMaxSec": if (isNum && n >= 0) s.PttMaxSec = n; break;
                        case "WkPort": s.WkPort = v; break;
                        case "WkWpm": if (isNum && n >= 5 && n <= 60) s.WkWpm = n; break;
                        case "WkMacro1": case "WkMacro2": case "WkMacro3": case "WkMacro4":
                        case "WkMacro5": case "WkMacro6": case "WkMacro7": case "WkMacro8":
                            s.WkMacros[k[7] - '1'] = v; break;
                        case "WebFps": if (isNum && n > 0) s.WebFps = n; break;
                        case "WebQuality": if (isNum && n > 0) s.WebQuality = n; break;
                        case "PgEnabled": s.PgEnabled = v == "1"; break;
                        case "PgHost": s.PgHost = v; break;
                        case "PgPort": if (isNum && n > 0) s.PgPort = n; break;
                        case "PgAuth": s.PgAuth = v; break;
                        case "AgEnabled": s.AgEnabled = v == "1"; break;
                        case "AgHost": s.AgHost = v; break;
                        case "AgTcpPort": if (isNum && n > 0) s.AgTcpPort = n; break;
                        case "AgRadioPort": if (n == 1 || n == 2) s.AgRadioPort = n; break;
                        case "AgSetBand": s.AgSetBand = v == "1"; break;
                        case "AgMem": s.AgMem = v; break;
                        case "PanShow": s.PanShow = v == "1"; break;
                        case "PanHost": if (v.Length > 0) s.PanHost = v; break;
                        case "PanPort": if (isNum && n > 0) s.PanPort = n; break;
                        case "PanAutoStart": s.PanAutoStart = v == "1"; break;
                        case "PanExe": s.PanExe = v; break;
                        case "PanRate": if (isNum && n > 200000) s.PanRate = n; break;
                        case "PanPpm": if (isNum) s.PanPpm = n; break;
                        case "PanRtlAgc": s.PanRtlAgc = v == "1"; break;
                        case "PanGain": if (isNum) s.PanGain = n; break;
                        case "PanInvert": s.PanInvert = v == "1"; break;
                        case "PanUpconv": { long l; if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) s.PanUpconv = l; break; }
                        case "PanDirectAuto": s.PanDirectAuto = v == "1"; break;
                        case "PanSpan": if (isNum && n >= 5000) s.PanSpan = n; break;
                        case "PanRef": if (isNum) s.PanRef = n; break;
                        case "PanRange": if (isNum && n >= 10) s.PanRange = n; break;
                        case "PanAvg": if (isNum && n >= 1) s.PanAvg = n; break;
                        case "PanFixed": s.PanFixed = v == "1"; break;
                        case "PanPeak": s.PanPeak = v == "1"; break;
                        case "PanRxAnt": s.PanRxAnt = v == "1"; break;
                        case "WinX": if (isNum) s.WinX = n; break;
                        case "WinY": if (isNum) s.WinY = n; break;
                        case "WinW": if (isNum) s.WinW = n; break;
                        case "WinH": if (isNum) s.WinH = n; break;
                    }
                }
            }
            catch { }
            Lng.Set(s.Language);
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, new[]
                {
                    "Port=" + Port,
                    "Baud=" + Baud,
                    "PollMs=" + PollMs,
                    "AutoConnect=" + (AutoConnect ? 1 : 0),
                    "RtsDtrOff=" + (RtsDtrOff ? 1 : 0),
                    "MaxPower=" + MaxPower,
                    "Step=" + Step,
                    "TopMost=" + (TopMost ? 1 : 0),
                    "PanPos=" + PanPos,
                    "FnOpen=" + (FnOpen ? 1 : 0),
                    "FcEnabled=" + (FcEnabled ? 1 : 0),
                    "FcPort=" + FcPort,
                    "FcAccel=" + (FcAccel ? 1 : 0),
                    "FcReverse=" + (FcReverse ? 1 : 0),
                    "FcMap=" + FcMap,
                    "RlEnabled=" + (RlEnabled ? 1 : 0),
                    "RlIp=" + RlIp,
                    "RlCommunity=" + RlCommunity,
                    "RlOid=" + RlOid,
                    "RlMap=" + RlMap,
                    "RlUnassignedOff=" + (RlUnassignedOff ? 1 : 0),
                    "RlWatchdog=" + RlWatchdog,
                    "RlOffOnExit=" + (RlOffOnExit ? 1 : 0),
                    "FxEnabled=" + (FxEnabled ? 1 : 0),
                    "FxName=" + FxName,
                    "FxSerial=" + FxSerial,
                    "FxModel=" + FxModel,
                    "FxVersion=" + FxVersion,
                    "FxCall=" + FxCall,
                    "FxPanSpan=" + FxPanSpan,
                    "Language=" + Language,
                    "Radio=" + Radio,
                    "IcAddr=" + IcAddr.ToString("X2"),
                    "FxCwPort=" + FxCwPort,
                    "FxCwLine=" + FxCwLine,
                    "FxCwDelay=" + FxCwDelay,
                    "FxAudioLevel=" + FxAudioLevel,
                    "FxIp=" + FxIp,
                    "GlEnabled=" + (GlEnabled ? 1 : 0),
                    "GlInstance=" + GlInstance,
                    "GlTxPort=" + GlTxPort,
                    "GlRxPort=" + GlRxPort,
                    "GlBitrate=" + GlBitrate,
                    "AuIn=" + AuIn,
                    "AuOut=" + AuOut,
                    "AuRxGain=" + AuRxGain,
                    "AuTxGain=" + AuTxGain,
                    "WebEnabled=" + (WebEnabled ? 1 : 0),
                    "WebPort=" + WebPort,
                    "WebAllow=" + WebAllow,
                    "WebAudio=" + (WebAudio ? 1 : 0),
                    "WebAudioKbps=" + WebAudioKbps,
                    "PttMode=" + PttMode,
                    "PttPort=" + PttPort,
                    "PttMaxSec=" + PttMaxSec,
                    "WkPort=" + WkPort,
                    "WkWpm=" + WkWpm,
                    "WkMacro1=" + WkMacros[0], "WkMacro2=" + WkMacros[1], "WkMacro3=" + WkMacros[2], "WkMacro4=" + WkMacros[3],
                    "WkMacro5=" + WkMacros[4], "WkMacro6=" + WkMacros[5], "WkMacro7=" + WkMacros[6], "WkMacro8=" + WkMacros[7],
                    "WebFps=" + WebFps,
                    "WebQuality=" + WebQuality,
                    "PgEnabled=" + (PgEnabled ? 1 : 0),
                    "PgHost=" + PgHost,
                    "PgPort=" + PgPort,
                    "PgAuth=" + PgAuth,
                    "AgEnabled=" + (AgEnabled ? 1 : 0),
                    "AgHost=" + AgHost,
                    "AgTcpPort=" + AgTcpPort,
                    "AgRadioPort=" + AgRadioPort,
                    "AgSetBand=" + (AgSetBand ? 1 : 0),
                    "AgMem=" + AgMem,
                    "PanShow=" + (PanShow ? 1 : 0),
                    "PanHost=" + PanHost,
                    "PanPort=" + PanPort,
                    "PanAutoStart=" + (PanAutoStart ? 1 : 0),
                    "PanExe=" + PanExe,
                    "PanRate=" + PanRate,
                    "PanPpm=" + PanPpm,
                    "PanRtlAgc=" + (PanRtlAgc ? 1 : 0),
                    "PanGain=" + PanGain,
                    "PanInvert=" + (PanInvert ? 1 : 0),
                    "PanUpconv=" + PanUpconv,
                    "PanDirectAuto=" + (PanDirectAuto ? 1 : 0),
                    "PanSpan=" + PanSpan,
                    "PanRef=" + PanRef,
                    "PanRange=" + PanRange,
                    "PanAvg=" + PanAvg,
                    "PanFixed=" + (PanFixed ? 1 : 0),
                    "PanPeak=" + (PanPeak ? 1 : 0),
                    "PanRxAnt=" + (PanRxAnt ? 1 : 0),
                    "WinX=" + WinX, "WinY=" + WinY, "WinW=" + WinW, "WinH=" + WinH, "WinLayout=" + WinLayout
                });
            }
            catch { }
        }
    }
}
