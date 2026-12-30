using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Concentus.Enums;
using Concentus.Structs;

namespace K3Control
{
    /// <summary>
    /// Fernbetrieb im Browser: RX-Audio (Opus, 20 ms), Mikrofon (PCM 16 kHz, nur während PTT), PTT und CW über WinKey.
    /// Binärnachrichten: 3 = RX-Audio (Server → Browser, Opus), 4 = Mikrofon (Browser → Server, Int16 LE, 16 kHz).
    /// </summary>
    public partial class WebServer
    {
        public AudioHub Hub;
        public PttControl Ptt;
        public WinKey Wk;
        public bool AudioEnabled = true;
        public int AudioKbps = 24;
        public string[] Macros = new string[8];

        OpusEncoder webEnc;
        readonly Queue<short[]> audioQ = new Queue<short[]>();
        readonly AutoResetEvent audioEv = new AutoResetEvent(false);
        Thread audioTh;
        volatile bool audioRun;

        void StartAudio()
        {
            if (!AudioEnabled || Hub == null) return;
            try
            {
                webEnc = OpusEncoder.Create(AudioHub.Rate, 1, OpusApplication.OPUS_APPLICATION_AUDIO);
                webEnc.Bitrate = Math.Max(8, Math.Min(64, AudioKbps)) * 1000;
                webEnc.Complexity = 5;
            }
            catch (Exception ex) { LastError = "Opus: " + ex.Message; return; }
            audioRun = true;
            Hub.RxFrame += OnRxFrame;
            audioTh = new Thread(AudioLoop) { IsBackground = true, Name = "Web-Audio" };
            audioTh.Start();
        }

        void StopAudio()
        {
            audioRun = false;
            if (Hub != null) Hub.RxFrame -= OnRxFrame;
            audioEv.Set();
            if (Ptt != null) { Ptt.Release(Lng.T("Webserver gestoppt")); Ptt.ClosePort(); }
            if (Wk != null) Wk.Close();
        }

        void OnRxFrame(short[] pcm)
        {
            if (!AnyAudioListener()) return;
            lock (audioQ)
            {
                audioQ.Enqueue(pcm);
                while (audioQ.Count > 10) audioQ.Dequeue();
            }
            audioEv.Set();
        }

        bool AnyAudioListener()
        {
            lock (sessions) foreach (var s in sessions) if (s.WantAudio) return true;
            return false;
        }

        void AudioLoop()
        {
            var buf = new byte[1500];
            while (audioRun)
            {
                audioEv.WaitOne(200);
                while (audioRun)
                {
                    short[] pcm;
                    lock (audioQ) { if (audioQ.Count == 0) break; pcm = audioQ.Dequeue(); }
                    int n;
                    try { n = webEnc.Encode(pcm, 0, AudioHub.Frame, buf, 0, buf.Length); }
                    catch { continue; }
                    var msg = new byte[1 + n];
                    msg[0] = 3;
                    Buffer.BlockCopy(buf, 0, msg, 1, n);
                    List<Session> all;
                    lock (sessions) all = new List<Session>(sessions);
                    foreach (var s in all) if (s.WantAudio) s.SendBinary(msg);
                }
            }
        }

        // ------------------------------------------------------------------ Mikrofon
        void OnBinary(Session s, byte[] d)
        {
            if (d.Length < 3 || d[0] != 4) return;
            if (s != controller || Ptt == null || !Ptt.OwnedBy(s) || Hub == null) return;
            int n = (d.Length - 1) / 2;
            // 16 kHz → 48 kHz, lineare Interpolation (Faktor 3)
            for (int i = 0; i < n; i++)
            {
                short v = (short)(d[1 + 2 * i] | d[2 + 2 * i] << 8);
                short p = s.MicLast;
                s.MicAcc.Add((short)((2 * p + v) / 3));
                s.MicAcc.Add((short)((p + 2 * v) / 3));
                s.MicAcc.Add(v);
                s.MicLast = v;
            }
            while (s.MicAcc.Count >= AudioHub.Frame)
            {
                var f = s.MicAcc.GetRange(0, AudioHub.Frame).ToArray();
                s.MicAcc.RemoveRange(0, AudioHub.Frame);
                Hub.PlayTx(f, s);
            }
        }

        // ------------------------------------------------------------------ PTT und CW
        bool OnRemoteCommand(Session s, string msg, string[] a)
        {
            switch (a[0])
            {
                case "ptt":
                    if (Ptt == null) return true;
                    if (a.Length > 1 && a[1] == "1")
                    {
                        if (!Ptt.Press(s)) SendStatus(s);
                    }
                    else if (Ptt.OwnedBy(s)) { Ptt.Release("losgelassen"); s.MicAcc.Clear(); }
                    return true;
                case "cw":
                    if (Wk != null && msg.Length > 3) { Wk.Send(msg.Substring(3)); SendStatus(s); }
                    return true;
                case "cwm":
                    {
                        int k;
                        if (Wk != null && a.Length > 1 && int.TryParse(a[1], out k) && k >= 1 && k <= 8 && !string.IsNullOrEmpty(Macros[k - 1]))
                        { Wk.Send(Macros[k - 1] + " "); SendStatus(s); }
                        return true;
                    }
                case "cwstop":
                    if (Wk != null) Wk.Stop();
                    return true;
                case "cwwpm":
                    {
                        int w;
                        if (Wk != null && a.Length > 1 && int.TryParse(a[1], out w)) { Wk.SetWpm(w); SendStatus(s); }
                        return true;
                    }
            }
            return false;
        }

        void ControllerGone(Session s)
        {
            if (Ptt != null && Ptt.OwnedBy(s)) Ptt.Release(Lng.T("Bedienung beendet"));
            if (Ptt != null) Ptt.ClosePort();
            if (Wk != null) Wk.Close();
            s.MicAcc.Clear();
        }

        void SendHello(Session s)
        {
            var sb = new StringBuilder("{\"t\":\"hello\",\"audio\":");
            sb.Append(AudioEnabled && Hub != null && Hub.Running ? "true" : "false");
            sb.Append(",\"ptt\":").Append(Ptt != null ? "true" : "false");
            sb.Append(",\"cw\":").Append(Wk != null && !string.IsNullOrEmpty(Wk.Port) ? "true" : "false");
            sb.Append(",\"wpm\":").Append(Wk != null ? Wk.Wpm : 0);
            sb.Append(",\"macros\":[");
            for (int i = 0; i < 8; i++) { if (i > 0) sb.Append(','); sb.Append(Json(Macros[i] ?? "")); }
            sb.Append("]}");
            s.SendText(sb.ToString());
        }

        void SendStatusIfDue(Session s)
        {
            if ((DateTime.UtcNow - s.LastStatus).TotalMilliseconds < 250) return;
            SendStatus(s);
        }

        void SendStatus(Session s)
        {
            s.LastStatus = DateTime.UtcNow;
            var p = Ptt;
            string err = "";
            if (p != null && p.LastError.Length > 0) err = p.LastError;
            if (Wk != null && Wk.LastError.Length > 0) err += (err.Length > 0 ? " · " : "") + Wk.LastError;
            if (Hub != null && Hub.LastError.Length > 0) err += (err.Length > 0 ? " · " : "") + Hub.LastError;
            s.SendText("{\"t\":\"st\",\"ptt\":" + (p != null && p.OwnedBy(s) ? "true" : "false") +
                ",\"pttAny\":" + (p != null && p.On ? "true" : "false") +
                ",\"tx\":" + (cat.State.Tx ? "true" : "false") +
                ",\"reason\":" + Json(p != null ? p.Reason : "") +
                ",\"wpm\":" + (Wk != null ? Wk.Wpm : 0) +
                ",\"busy\":" + (Wk != null && Wk.Busy ? "true" : "false") +
                ",\"txf\":" + (Hub != null ? Hub.TxFrames : 0) +
                ",\"err\":" + Json(err) + "}");
        }

        static string Json(string v)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in v ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
