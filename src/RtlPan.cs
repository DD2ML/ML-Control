using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// Panadapter-Quelle: RTL-SDR über das rtl_tcp-Protokoll.
    /// Liest 8-Bit-I/Q, mischt den gewünschten Ausschnitt auf 0 Hz (NCO), dezimiert mit einem
    /// FIR-Tiefpass, rechnet FFT-Spektren und liefert fertige dB-Zeilen (DispBins Punkte) für
    /// Spektrum und Wasserfall.
    /// rtl_tcp-Befehle: 5 Byte (Befehl + 32-Bit-Parameter, Big Endian).
    /// </summary>
    public partial class RtlPan
    {
        public const int DispBins = 1024;

        public class PanRow { public float[] Db; public long Center; public int Span; }

        // ---- Einstellungen (vor Start setzen)
        public string Host = "127.0.0.1";
        public int Port = 1234;
        public int SampleRate = 2048000;
        public int Ppm = 0;
        public bool RtlAgc = true;
        public int GainTenths = -1;      // < 0 = Tuner-AGC
        public bool Invert = false;      // Spektrum spiegeln
        public long UpconvHz = 0;        // Offset eines Upconverters (z. B. 125 MHz), 0 = keiner
        public bool DirectAuto = true;   // unter 24 MHz Direct Sampling (Q-Branch)
        public bool AutoStart = false;
        public string ExePath = "";
        public int DeviceIndex = 0;

        // ---- Zustand (lesen aus der UI)
        public LinkState Link
        {
            get { return ScopeFeed && scopeRunning ? (scopeSeen.ElapsedMilliseconds < 3000 && scopeGot ? LinkState.Connected : LinkState.Connecting) : link; }
            private set { link = value; }
        }
        LinkState link;
        public string LastError { get; private set; }
        public string Tuner { get; private set; }
        public bool DirectActive { get; private set; }
        public long LoHz { get; private set; }
        public volatile bool Freeze;     // beim Senden keine neuen Zeilen
        public bool Running { get { return thread != null || (ScopeFeed && scopeRunning); } }

        Thread thread;
        volatile bool running;
        TcpClient client;
        NetworkStream stream;
        Process proc;
        volatile string procOutput = "";

        // ---- Anforderung von der UI
        readonly object reqLock = new object();
        long reqCenter; int reqSpan = 100000; int reqAvg = 4; int reqGen = 1;

        // ---- Ausgabe
        readonly object outLock = new object();
        long auxReqCenter; int auxReqSpan = 100000, auxReqAvg = 4, auxReqGen = 1;
        readonly Stopwatch auxSeen = Stopwatch.StartNew();

        public RtlPan() { Link = LinkState.Stopped; LastError = ""; Tuner = ""; }

        public void Request(long centerHz, int spanHz, int avg)
        {
            lock (reqLock)
            {
                mainSeen.Restart();
                if (centerHz == reqCenter && spanHz == reqSpan && avg == reqAvg) return;
                reqCenter = centerHz; reqSpan = spanHz; reqAvg = Math.Max(1, avg); reqGen++;
            }
        }

        /// <summary>Eigener Ausschnitt für Flex-Clients (unabhängige Mitte/Spanne). Regelmäßig aufrufen, sonst schaltet er nach 3 s ab.</summary>
        public void RequestAux(long centerHz, int spanHz, int avg)
        {
            lock (reqLock)
            {
                auxSeen.Restart();
                if (centerHz == auxReqCenter && spanHz == auxReqSpan && avg == auxReqAvg) return;
                auxReqCenter = centerHz; auxReqSpan = spanHz; auxReqAvg = Math.Max(1, avg); auxReqGen++;
            }
        }

        public float[] GetAuxSpectrum(out long center, out int span)
        {
            lock (outLock)
            {
                center = aux.avgCenter; span = aux.avgSpan;
                return aux.avgSpec == null ? null : (float[])aux.avgSpec.Clone();
            }
        }

        public bool TryGetRow(out PanRow row)
        {
            lock (outLock)
            {
                if (main.rows.Count > 0) { row = main.rows.Dequeue(); return true; }
            }
            row = null;
            return false;
        }

        public float[] GetSpectrum(out long center, out int span)
        {
            lock (outLock)
            {
                center = main.avgCenter; span = main.avgSpan;
                return main.avgSpec == null ? null : (float[])main.avgSpec.Clone();
            }
        }

        // ------------------------------------------------------------------ Start/Stop
        public void Start()
        {
            Stop();
            if (ScopeFeed) { StartScope(); return; }
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "RtlPan" };
            thread.Start();
        }

        public void Stop()
        {
            scopeRunning = false;
            running = false;
            CloseSocket();
            if (thread != null) { thread.Join(2000); thread = null; }
            KillProc();
            Link = LinkState.Stopped;
            lock (outLock) { main.rows.Clear(); main.avgSpec = null; aux.avgSpec = null; }
        }

        void CloseSocket()
        {
            try { if (stream != null) stream.Close(); } catch { }
            try { if (client != null) client.Close(); } catch { }
            stream = null; client = null;
        }

        void KillProc()
        {
            var p = proc; proc = null;
            if (p == null) return;
            try { if (!p.HasExited) { p.Kill(); p.WaitForExit(1000); } } catch { }
            try { p.Dispose(); } catch { }
        }

        bool IsLocalHost
        {
            get { return Host == "127.0.0.1" || Host.Equals("localhost", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>Letzte Ausgaben von rtl_tcp (für die Fehlersuche).</summary>
        public string ProcOutput { get { return procOutput; } }

        void EnsureProcess()
        {
            if (!AutoStart || !IsLocalHost) return;
            if (proc != null && !proc.HasExited) return;
            if (proc != null) KillProc();
            if (string.IsNullOrEmpty(ExePath) || !File.Exists(ExePath))
                throw new FileNotFoundException(Lng.T("rtl_tcp.exe nicht gefunden – Pfad im Setup (Reiter Panadapter) eintragen"));
            procOutput = "";
            var psi = new ProcessStartInfo(ExePath,
                "-a 127.0.0.1 -p " + Port + " -s " + SampleRate + " -d " + DeviceIndex)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true,
                WorkingDirectory = Path.GetDirectoryName(ExePath)
            };
            proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            DataReceivedEventHandler h = (s, e) =>
            {
                if (e.Data == null) return;
                lock (outLock)
                {
                    var t = procOutput + e.Data + "\n";
                    procOutput = t.Length > 4000 ? t.Substring(t.Length - 4000) : t;
                }
            };
            proc.OutputDataReceived += h; proc.ErrorDataReceived += h;
            proc.Start();
            proc.BeginErrorReadLine(); proc.BeginOutputReadLine();
            // warten, bis rtl_tcp "listening" meldet, sich beendet oder 8 s vergangen sind
            for (int t = 0; t < 8000 && running; t += 50)
            {
                if (proc.HasExited) break;
                if (procOutput.IndexOf("listening", StringComparison.OrdinalIgnoreCase) >= 0) { Thread.Sleep(200); return; }
                Thread.Sleep(50);
            }
            if (proc.HasExited)
            {
                try { proc.WaitForExit(); } catch { } // sorgt dafür, dass alle Ausgaben gelesen sind
                int code = 0;
                try { code = proc.ExitCode; } catch { }
                throw new IOException(ExitText(code, procOutput));
            }
        }

        static string ExitText(int code, string output)
        {
            string o = (output ?? "").Trim();
            string last = o.Length > 0 ? LastLine(o) : "";
            uint u = unchecked((uint)code);
            if (u == 0xC0000135) return Lng.T("rtl_tcp startet nicht: eine DLL fehlt (VCRUNTIME140.dll → Visual C++ Runtime installieren, oder libusb/pthread-DLL nicht neben rtl_tcp.exe)");
            if (u == 0xC000007B) return Lng.T("rtl_tcp startet nicht: 32-/64-Bit-DLLs gemischt – alle Dateien aus demselben Ordner (x64 oder x86) verwenden");
            if (o.IndexOf("No supported devices", StringComparison.OrdinalIgnoreCase) >= 0) return Lng.T("rtl_tcp: kein Stick gefunden – WinUSB-Treiber per Zadig setzen (Bulk-In, Interface 0)");
            if (o.IndexOf("usb_claim_interface", StringComparison.OrdinalIgnoreCase) >= 0 || o.IndexOf("Failed to open", StringComparison.OrdinalIgnoreCase) >= 0)
                return Lng.T("rtl_tcp: Stick belegt oder falscher Treiber – andere SDR-Programme/rtl_tcp schließen, ggf. Zadig wiederholen");
            if (o.IndexOf("bind", StringComparison.OrdinalIgnoreCase) >= 0 || o.IndexOf("10048", StringComparison.Ordinal) >= 0)
                return Lng.T("rtl_tcp: Port belegt – läuft schon ein rtl_tcp? (Task-Manager)");
            return Lng.T("rtl_tcp beendet (Code 0x") + u.ToString("X8") + ")" + (last.Length > 0 ? ": " + last : "");
        }

        static string LastLine(string s)
        {
            var lines = s.Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--) if (lines[i].Trim().Length > 0) return lines[i].Trim();
            return s;
        }

        // ------------------------------------------------------------------ rtl_tcp
        void Cmd(byte c, uint p)
        {
            var b = new byte[] { c, (byte)(p >> 24), (byte)(p >> 16), (byte)(p >> 8), (byte)p };
            stream.Write(b, 0, 5);
        }

        static readonly string[] TunerNames = { "unbekannt", "E4000", "FC0012", "FC0013", "FC2580", "R820T", "R828D" };

        void Connect()
        {
            client = new TcpClient();
            var ar = client.BeginConnect(Host, Port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(3000)) { CloseSocket(); throw new TimeoutException(Lng.T("rtl_tcp unter ") + Host + ":" + Port + Lng.T(" nicht erreichbar")); }
            client.EndConnect(ar);
            client.ReceiveBufferSize = 1 << 20;
            stream = client.GetStream();
            stream.ReadTimeout = 3000;
            var hdr = new byte[12];
            int got = 0;
            while (got < 12)
            {
                int n = stream.Read(hdr, got, 12 - got);
                if (n <= 0) throw new IOException(Lng.T("rtl_tcp hat die Verbindung geschlossen"));
                got += n;
            }
            if (hdr[0] != 'R' || hdr[1] != 'T' || hdr[2] != 'L' || hdr[3] != '0') throw new IOException(Lng.T("Kein rtl_tcp-Server (Kennung fehlt)"));
            int tt = (hdr[4] << 24) | (hdr[5] << 16) | (hdr[6] << 8) | hdr[7];
            Tuner = tt >= 0 && tt < TunerNames.Length ? TunerNames[tt] : "Tuner " + tt;

            Cmd(0x02, (uint)SampleRate);
            if (Ppm != 0) Cmd(0x05, unchecked((uint)Ppm));
            Cmd(0x08, RtlAgc ? 1u : 0u);
            if (GainTenths < 0) Cmd(0x03, 0);
            else { Cmd(0x03, 1); Cmd(0x04, (uint)GainTenths); }
            DirectActive = false; LoHz = 0; directSent = -1;
        }

        int directSent = -1;

        void Tune(long lo)
        {
            bool direct = DirectAuto && UpconvHz == 0 && lo < 24000000;
            int ds = direct ? 2 : 0;
            if (ds != directSent) { Cmd(0x09, (uint)ds); directSent = ds; }
            DirectActive = direct;
            long f = lo + UpconvHz;
            Cmd(0x01, (uint)Math.Max(0, Math.Min(uint.MaxValue, f)));
            LoHz = lo;
            discard = SampleRate / 8; // ca. 125 ms nach dem Umstimmen verwerfen (gepufferte Daten der alten LO-Frequenz)
        }

        // ------------------------------------------------------------------ DSP
        int fs;
        float dcI, dcQ;
        int discard;
        int appliedGen, appliedSpanReq, appliedAuxGen, appliedAuxSpan;
        readonly PanView main = new PanView(true), aux = new PanView(false);
        bool auxOn;

        /// <summary>
        /// Ein Ausschnitt aus dem RTL-Datenstrom: NCO auf 0 Hz, FIR-Dezimation, FFT, gleitender Mittelwert.
        /// Hauptansicht (ML-Control) und Zusatzansicht (Flex-Clients) laufen unabhängig mit eigener Spanne.
        /// </summary>
        sealed class PanView
        {
            readonly bool keepRows;
            public PanView(bool keepRows) { this.keepRows = keepRows; }
            int fs, D, L, N, hop, fd;
            float[] taps, histRe, histIm;
            int hpos, decCount;
            public Fft fft; float[] win, bufRe, bufIm, wre, wim;
            int bpos, filled, sinceFft;
            double nRe = 1, nIm = 0, wRe = 1, wIm = 0; int ncoCount;
            public long curCenter; public int curSpan, curAvg = 4;
            float dbNorm;
            public readonly Queue<PanRow> rows = new Queue<PanRow>();
            public float[] avgSpec; public long avgCenter; public int avgSpan;

            public void Setup(int fs, long center, int span, object outLock)
            {
                this.fs = fs;
                span = Math.Max(5000, Math.Min(span, (int)(fs * 0.85)));
                curSpan = span; curCenter = center;
                D = Math.Max(1, fs / (2 * span));
                fd = fs / D;
                if (D > 1)
                {
                    L = 11 * D + 1; if (L > 4001) L = 4001; if (L % 2 == 0) L++;
                    taps = new float[L];
                    double fc = 0.5 / D, sum = 0; int M = (L - 1) / 2;
                    for (int n = 0; n < L; n++)
                    {
                        int k = n - M;
                        double sn = k == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * k) / (Math.PI * k);
                        double w = 0.42 - 0.5 * Math.Cos(2 * Math.PI * n / (L - 1)) + 0.08 * Math.Cos(4 * Math.PI * n / (L - 1));
                        taps[n] = (float)(sn * w); sum += sn * w;
                    }
                    for (int n = 0; n < L; n++) taps[n] = (float)(taps[n] / sum);
                    histRe = new float[2 * L]; histIm = new float[2 * L];
                }
                int want = (int)Math.Ceiling(DispBins * 1.0 * fd / span);
                N = 512; while (N < want && N < 65536) N <<= 1;
                fft = new Fft(N);
                win = Fft.BlackmanHarris(N);
                double ws = 0; foreach (var x in win) ws += x;
                dbNorm = (float)(-20 * Math.Log10(ws));
                bufRe = new float[N]; bufIm = new float[N]; wre = new float[N]; wim = new float[N];
                hop = Math.Max(N / 4, fd / 25);
                Restart();
                lock (outLock) { avgSpec = null; rows.Clear(); }
            }

            /// <summary>Puffer leeren (nach dem Umstimmen des SDR gehören alte Abtastwerte zu einer anderen LO-Frequenz).</summary>
            public void Restart()
            {
                bpos = 0; filled = 0; sinceFft = 0; hpos = 0; decCount = 0;
                if (histRe != null) { Array.Clear(histRe, 0, histRe.Length); Array.Clear(histIm, 0, histIm.Length); }
            }

            public void SetNco(long center, long lo)
            {
                double a = -2 * Math.PI * (center - lo) / fs;
                wRe = Math.Cos(a); wIm = Math.Sin(a);
                curCenter = center;
            }

            public void Sample(float i, float q, bool freeze, object outLock)
            {
                if (fft == null) return;
                float mr = (float)(i * nRe - q * nIm);
                float mi = (float)(i * nIm + q * nRe);
                double t = nRe * wRe - nIm * wIm;
                nIm = nRe * wIm + nIm * wRe; nRe = t;
                if (++ncoCount >= 4096)
                {
                    ncoCount = 0;
                    double m = Math.Sqrt(nRe * nRe + nIm * nIm);
                    nRe /= m; nIm /= m;
                }
                if (D == 1) { Push(mr, mi, freeze, outLock); return; }
                histRe[hpos] = mr; histRe[hpos + L] = mr;
                histIm[hpos] = mi; histIm[hpos + L] = mi;
                if (++hpos == L) hpos = 0;
                if (++decCount < D) return;
                decCount = 0;
                float sr = 0, si = 0;
                var tp = taps; var hr = histRe; var hi = histIm;
                for (int k = 0, j = hpos; k < L; k++, j++) { sr += tp[k] * hr[j]; si += tp[k] * hi[j]; }
                Push(sr, si, freeze, outLock);
            }

            void Push(float re, float im, bool freeze, object outLock)
            {
                bufRe[bpos] = re; bufIm[bpos] = im;
                bpos = (bpos + 1) & (N - 1);
                if (filled < N) filled++;
                if (++sinceFft >= hop && filled >= N) { sinceFft = 0; DoFft(freeze, outLock); }
            }

            void DoFft(bool freeze, object outLock)
            {
                for (int k = 0; k < N; k++)
                {
                    int j = (bpos + k) & (N - 1);
                    wre[k] = bufRe[j] * win[k];
                    wim[k] = bufIm[j] * win[k];
                }
                fft.Transform(wre, wim);
                var row = new float[DispBins];
                double binHz = (double)fd / N;
                double pixHz = (double)curSpan / DispBins;
                for (int p = 0; p < DispBins; p++)
                {
                    double f0 = -curSpan / 2.0 + p * pixHz;
                    int k0 = (int)Math.Floor(f0 / binHz + 0.5);
                    int k1 = (int)Math.Floor((f0 + pixHz) / binHz + 0.5) - 1;
                    if (k1 < k0) k1 = k0;
                    float best = 0;
                    for (int k = k0; k <= k1; k++)
                    {
                        int idx = k & (N - 1); // negative Frequenzen liegen oben im FFT-Ergebnis
                        float pw = wre[idx] * wre[idx] + wim[idx] * wim[idx];
                        if (pw > best) best = pw;
                    }
                    row[p] = (float)(10 * Math.Log10(best + 1e-20)) + dbNorm;
                }
                if (freeze) return;
                lock (outLock)
                {
                    if (keepRows)
                    {
                        rows.Enqueue(new PanRow { Db = row, Center = curCenter, Span = curSpan });
                        while (rows.Count > 60) rows.Dequeue();
                    }
                    if (avgSpec == null || avgSpan != curSpan)
                    {
                        avgSpec = (float[])row.Clone(); avgCenter = curCenter; avgSpan = curSpan;
                        return;
                    }
                    if (avgCenter != curCenter)
                    {
                        // Beim Drehen den Mittelwert mitschieben statt neu zu beginnen
                        int shift = (int)Math.Round((curCenter - avgCenter) / pixHz);
                        if (shift != 0)
                        {
                            var ns = new float[DispBins];
                            for (int p = 0; p < DispBins; p++)
                            {
                                int q = p + shift;
                                ns[p] = q >= 0 && q < DispBins ? avgSpec[q] : row[p];
                            }
                            avgSpec = ns;
                            avgCenter += (long)Math.Round(shift * pixHz);
                        }
                    }
                    float a = 1f / Math.Max(1, curAvg);
                    for (int p = 0; p < DispBins; p++) avgSpec[p] += (row[p] - avgSpec[p]) * a;
                }
            }
        }

        /// <summary>Muss das SDR umgestimmt werden? Liefert neue LO-Frequenz oder -1.</summary>
        long NeededLo(long c, int span, bool force)
        {
            double usable = 0.42 * fs;
            double guard = Math.Max(span * 0.05, 2000);
            bool avoidDc = span + guard <= usable;
            double off = c - LoHz;
            if (!force && LoHz > 0)
            {
                bool inside = Math.Abs(off) + span / 2.0 <= (avoidDc ? usable : 0.47 * fs);
                bool dcOk = !avoidDc || Math.Abs(off) >= span / 2.0 + guard;
                if (inside && dcOk) return -1;
            }
            double o = avoidDc ? (guard + usable) / 2.0 : Math.Max(0, 0.45 * fs - span / 2.0);
            return Math.Max(0, (long)(c - o));
        }

        // ------------------------------------------------------------------ Thread
        void Run()
        {
            var raw = new byte[65536];
            int pend = -1; // übriggebliebenes Byte (I ohne Q)
            while (running)
            {
                try
                {
                    Link = LinkState.Connecting;
                    EnsureProcess();
                    Connect();
                    Link = LinkState.Connected; LastError = "";
                    appliedGen = 0; pend = -1;
                    while (running)
                    {
                        // Anforderungen übernehmen
                        long rc; int rs, ra, rg; long xc; int xs, xa, xg; bool xon;
                        lock (reqLock)
                        {
                            rc = reqCenter; rs = reqSpan; ra = reqAvg; rg = reqGen;
                            xon = auxReqCenter > 0 && auxSeen.ElapsedMilliseconds < 3000;
                            xc = auxReqCenter; xs = auxReqSpan; xa = auxReqAvg; xg = auxReqGen;
                        }
                        bool mainNew = rg != appliedGen && rc > 0, auxNew = xon && (xg != appliedAuxGen || !auxOn);
                        if (!xon && auxOn) { auxOn = false; lock (outLock) aux.avgSpec = null; }
                        if (mainNew || auxNew)
                        {
                            fs = SampleRate;
                            bool spanChanged = mainNew && (rs != appliedSpanReq || main.fft == null);
                            if (spanChanged) { main.Setup(fs, rc, rs, outLock); appliedSpanReq = rs; }
                            if (auxNew && (xs != appliedAuxSpan || aux.fft == null)) { aux.Setup(fs, xc, xs, outLock); appliedAuxSpan = xs; }
                            if (mainNew) main.curAvg = ra;
                            if (auxNew) aux.curAvg = xa;
                            auxOn = xon;
                            // LO so wählen, dass beide Ausschnitte (soweit möglich) abgedeckt sind
                            bool mainOk = rc > 0 && main.fft != null;
                            long uc = mainOk ? rc : xc; int us = mainOk ? main.curSpan : aux.curSpan;
                            if (auxOn && mainOk)
                            {
                                double lo = Math.Min(rc - main.curSpan / 2.0, xc - aux.curSpan / 2.0);
                                double hi = Math.Max(rc + main.curSpan / 2.0, xc + aux.curSpan / 2.0);
                                if (hi - lo < 0.8 * fs) { uc = (long)((lo + hi) / 2); us = (int)(hi - lo); }
                            }
                            long newLo = NeededLo(uc, us, LoHz == 0);
                            if (newLo >= 0) { Tune(newLo); main.Restart(); aux.Restart(); }
                            if (mainOk) main.SetNco(rc, LoHz);
                            if (auxOn) aux.SetNco(xc, LoHz);
                            appliedGen = rg; appliedAuxGen = xg;
                        }
                        int n = stream.Read(raw, 0, raw.Length);
                        if (n <= 0) throw new IOException(Lng.T("rtl_tcp hat die Verbindung geschlossen"));
                        if ((main.fft == null && !auxOn) || LoHz == 0) continue;
                        int i = 0;
                        if (pend >= 0) { Sample(pend, raw[0]); pend = -1; i = 1; }
                        for (; i + 1 < n; i += 2) Sample(raw[i], raw[i + 1]);
                        if (i < n) pend = raw[i];
                    }
                }
                catch (Exception ex)
                {
                    if (!running) break;
                    Link = LinkState.Error;
                    LastError = ex.Message;
                    if (proc != null && proc.HasExited && !(ex is IOException && ex.Message.StartsWith("rtl_tcp")))
                    {
                        int code = 0;
                        try { proc.WaitForExit(); code = proc.ExitCode; } catch { }
                        LastError = ExitText(code, procOutput);
                    }
                }
                finally { CloseSocket(); }
                main.fft = null; aux.fft = null; LoHz = 0; auxOn = false;
                for (int t = 0; t < 2000 && running; t += 50) Thread.Sleep(50);
            }
            Link = LinkState.Stopped;
        }

        void Sample(int bi, int bq)
        {
            if (discard > 0) { discard--; return; }
            float i = (bi - 127.4f) * (1f / 128f);
            float q = (bq - 127.4f) * (1f / 128f);
            if (Invert) q = -q;
            dcI += (i - dcI) * 0.0002f; dcQ += (q - dcQ) * 0.0002f;
            i -= dcI; q -= dcQ;
            bool fr = Freeze;
            main.Sample(i, q, fr, outLock);
            if (auxOn) aux.Sample(i, q, fr, outLock);
        }
    }
}
