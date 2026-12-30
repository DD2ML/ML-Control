using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace K3Control
{
    /// <summary>
    /// Audio-Engine: nimmt das RX-Audio der Soundkarte (z. B. USB Audio CODEC des micro KEYER II) einmal auf
    /// und verteilt es an alle Abnehmer (GhostLink-Server, Webserver). TX-Audio kommt immer nur von einer Quelle.
    /// Format überall: 48 kHz, mono, 16 bit, Rahmen zu 20 ms (960 Samples).
    /// Windows: WinMM (waveIn/waveOut, geteilter Modus). Zusätzlich „Testton“ und „Keine Ausgabe“ zum Prüfen.
    /// </summary>
    public class AudioHub
    {
        public const int Rate = 48000, Frame = 960;
        public const string TestTone = "(Testton 700 Hz)", NoOutput = "(Keine Ausgabe)";

        public event Action<short[]> RxFrame;     // 20-ms-Rahmen, nach RX-Pegel
        public volatile string LastError = "";
        public bool Running { get; private set; }
        public double RxGainDb = 0, TxGainDb = 0;
        public volatile float RxPeak, TxPeak;      // 0..1, für Pegelanzeigen
        public long RxFrames, TxFrames, TxDropped;

        IAudioIn input;
        IAudioOut output;
        object txOwner;
        DateTime txOwnerSeen;
        readonly object txLock = new object();

        public void Start(string inName, string outName)
        {
            Stop();
            LastError = "";
            try
            {
                input = inName == TestTone || !WinMM.Available ? (IAudioIn)new ToneIn(700) : new WaveIn(inName);
                input.Frame += OnInput;
                input.Start();
            }
            catch (Exception ex) { LastError = Lng.T("Eingang: ") + ex.Message; input = null; }
            try
            {
                output = outName == NoOutput || !WinMM.Available ? (IAudioOut)new NullOut() : new WaveOut(outName);
                output.Start();
            }
            catch (Exception ex) { LastError += (LastError.Length > 0 ? " · " : "") + Lng.T("Ausgang: ") + ex.Message; output = null; }
            Running = true;
        }

        public void Stop()
        {
            Running = false;
            if (input != null) { try { input.Frame -= OnInput; input.Stop(); } catch { } input = null; }
            if (output != null) { try { output.Stop(); } catch { } output = null; }
            txOwner = null;
        }

        void OnInput(short[] pcm)
        {
            Gain(pcm, RxGainDb);
            RxPeak = Peak(pcm);
            RxFrames++;
            var h = RxFrame;
            if (h != null) h(pcm);
        }

        /// <summary>
        /// TX-Audio (Mikrofon eines Clients). Nur die zuletzt aktive Quelle wird gespielt; eine andere Quelle kommt
        /// erst zum Zug, wenn die erste 0,5 s lang nichts geschickt hat. Gibt false zurück, wenn verworfen.
        /// </summary>
        public bool PlayTx(short[] pcm, object source)
        {
            lock (txLock)
            {
                var now = DateTime.UtcNow;
                if (txOwner != null && txOwner != source && (now - txOwnerSeen).TotalMilliseconds < 500) { TxDropped++; return false; }
                txOwner = source; txOwnerSeen = now;
            }
            var o = output;
            if (o == null) return false;
            var buf = (short[])pcm.Clone();
            Gain(buf, TxGainDb);
            TxPeak = Peak(buf);
            TxFrames++;
            o.Write(buf);
            return true;
        }

        public string TxOwnerName { get { var o = txOwner; return o == null || (DateTime.UtcNow - txOwnerSeen).TotalMilliseconds > 500 ? "" : o.ToString(); } }

        static void Gain(short[] pcm, double db)
        {
            if (Math.Abs(db) < 0.05) return;
            double g = Math.Pow(10, db / 20);
            for (int i = 0; i < pcm.Length; i++)
            {
                double v = pcm[i] * g;
                pcm[i] = (short)(v > 32767 ? 32767 : v < -32768 ? -32768 : v);
            }
        }

        static float Peak(short[] pcm)
        {
            int m = 0;
            for (int i = 0; i < pcm.Length; i++) { int a = pcm[i] < 0 ? -pcm[i] : pcm[i]; if (a > m) m = a; }
            return m / 32768f;
        }

        public static List<string> InputNames()
        {
            var l = new List<string>();
            if (WinMM.Available) l.AddRange(WinMM.InNames());
            l.Add(TestTone);
            return l;
        }

        public static List<string> OutputNames()
        {
            var l = new List<string>();
            if (WinMM.Available) l.AddRange(WinMM.OutNames());
            l.Add(NoOutput);
            return l;
        }
    }

    interface IAudioIn { event Action<short[]> Frame; void Start(); void Stop(); }
    interface IAudioOut { void Start(); void Stop(); void Write(short[] pcm); }

    /// <summary>Testton als Eingang (kein Gerät nötig).</summary>
    class ToneIn : IAudioIn
    {
        public event Action<short[]> Frame;
        readonly double hz; Thread th; volatile bool run; double ph;
        public ToneIn(double hz) { this.hz = hz; }
        public void Start()
        {
            run = true;
            th = new Thread(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long n = 0;
                while (run)
                {
                    long due = n * 20;
                    long wait = due - sw.ElapsedMilliseconds;
                    if (wait > 0) Thread.Sleep((int)Math.Min(wait, 20));
                    if (sw.ElapsedMilliseconds < due) continue;
                    var f = new short[AudioHub.Frame];
                    for (int i = 0; i < f.Length; i++) { f[i] = (short)(8000 * Math.Sin(ph)); ph += 2 * Math.PI * hz / AudioHub.Rate; }
                    if (ph > 2 * Math.PI * 1000) ph -= 2 * Math.PI * 1000;
                    n++;
                    var h = Frame; if (h != null) h(f);
                }
            }) { IsBackground = true, Name = "ToneIn" };
            th.Start();
        }
        public void Stop() { run = false; }
    }

    class NullOut : IAudioOut
    {
        public void Start() { }
        public void Stop() { }
        public void Write(short[] pcm) { }
    }

    // ------------------------------------------------------------------ WinMM
    static class WinMM
    {
        public static bool Available { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

        public const int WAVE_MAPPER = -1, CALLBACK_EVENT = 0x50000, WHDR_DONE = 1;

        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }

        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WAVEINCAPS { public ushort wMid, wPid; public uint vDriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname; public uint dwFormats; public ushort wChannels, wReserved1; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WAVEOUTCAPS { public ushort wMid, wPid; public uint vDriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname; public uint dwFormats; public ushort wChannels, wReserved1; public uint dwSupport; }

        [DllImport("winmm.dll")] public static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveInGetDevCapsW")] public static extern int waveInGetDevCaps(IntPtr id, ref WAVEINCAPS caps, int size);
        [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr h, int id, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr h);

        [DllImport("winmm.dll")] public static extern int waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveOutGetDevCapsW")] public static extern int waveOutGetDevCaps(IntPtr id, ref WAVEOUTCAPS caps, int size);
        [DllImport("winmm.dll")] public static extern int waveOutOpen(out IntPtr h, int id, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] public static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveOutClose(IntPtr h);

        public static WAVEFORMATEX Format()
        {
            return new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = AudioHub.Rate, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = AudioHub.Rate * 2, cbSize = 0 };
        }

        public static List<string> InNames()
        {
            var l = new List<string>();
            int n = waveInGetNumDevs();
            for (int i = 0; i < n; i++)
            {
                var c = new WAVEINCAPS();
                if (waveInGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(WAVEINCAPS))) == 0) l.Add(c.szPname);
            }
            return l;
        }

        public static List<string> OutNames()
        {
            var l = new List<string>();
            int n = waveOutGetNumDevs();
            for (int i = 0; i < n; i++)
            {
                var c = new WAVEOUTCAPS();
                if (waveOutGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(WAVEOUTCAPS))) == 0) l.Add(c.szPname);
            }
            return l;
        }

        /// <summary>Geräte-ID zum Namen (exakt, sonst Anfang); −1 = Windows-Standardgerät.</summary>
        public static int FindId(List<string> names, string name)
        {
            if (string.IsNullOrEmpty(name)) return WAVE_MAPPER;
            for (int i = 0; i < names.Count; i++) if (names[i] == name) return i;
            for (int i = 0; i < names.Count; i++) if (names[i].StartsWith(name, StringComparison.OrdinalIgnoreCase) || name.StartsWith(names[i], StringComparison.OrdinalIgnoreCase)) return i;
            throw new Exception(Lng.T("Gerät „") + name + Lng.T("“ nicht gefunden"));
        }

        public static void Check(int r, string what) { if (r != 0) throw new Exception(what + Lng.T(" fehlgeschlagen (MMRESULT ") + r + ")"); }
    }

    /// <summary>Puffer im nicht verschiebbaren Speicher für WinMM.</summary>
    sealed class WaveBuf
    {
        public readonly IntPtr Hdr, Data;
        public readonly int Bytes;
        public static readonly int HdrSize = Marshal.SizeOf(typeof(WinMM.WAVEHDR));
        public WaveBuf(int samples)
        {
            Bytes = samples * 2;
            Data = Marshal.AllocHGlobal(Bytes);
            Hdr = Marshal.AllocHGlobal(HdrSize);
            var h = new WinMM.WAVEHDR { lpData = Data, dwBufferLength = (uint)Bytes };
            Marshal.StructureToPtr(h, Hdr, false);
        }
        public uint Flags { get { return (uint)Marshal.ReadInt32(Hdr, (int)Marshal.OffsetOf(typeof(WinMM.WAVEHDR), "dwFlags")); } }
        public int Recorded { get { return Marshal.ReadInt32(Hdr, (int)Marshal.OffsetOf(typeof(WinMM.WAVEHDR), "dwBytesRecorded")); } }
        public void SetLength(int bytes) { Marshal.WriteInt32(Hdr, (int)Marshal.OffsetOf(typeof(WinMM.WAVEHDR), "dwBufferLength"), bytes); }
        public void Free() { Marshal.FreeHGlobal(Data); Marshal.FreeHGlobal(Hdr); }
    }

    class WaveIn : IAudioIn
    {
        public event Action<short[]> Frame;
        readonly string name;
        IntPtr h;
        readonly AutoResetEvent ev = new AutoResetEvent(false);
        WaveBuf[] bufs;
        Thread th;
        volatile bool run;

        public WaveIn(string name) { this.name = name; }

        public void Start()
        {
            int id = WinMM.FindId(WinMM.InNames(), name);
            var fmt = WinMM.Format();
            WinMM.Check(WinMM.waveInOpen(out h, id, ref fmt, ev.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, WinMM.CALLBACK_EVENT), "waveInOpen");
            bufs = new WaveBuf[8];
            for (int i = 0; i < bufs.Length; i++)
            {
                bufs[i] = new WaveBuf(AudioHub.Frame);
                WinMM.Check(WinMM.waveInPrepareHeader(h, bufs[i].Hdr, WaveBuf.HdrSize), "waveInPrepareHeader");
                WinMM.Check(WinMM.waveInAddBuffer(h, bufs[i].Hdr, WaveBuf.HdrSize), "waveInAddBuffer");
            }
            run = true;
            WinMM.Check(WinMM.waveInStart(h), "waveInStart");
            th = new Thread(Loop) { IsBackground = true, Name = "WaveIn", Priority = ThreadPriority.AboveNormal };
            th.Start();
        }

        void Loop()
        {
            int next = 0;
            while (run)
            {
                ev.WaitOne(100);
                while (run && (bufs[next].Flags & WinMM.WHDR_DONE) != 0)
                {
                    var b = bufs[next];
                    int n = b.Recorded / 2;
                    if (n > 0)
                    {
                        var pcm = new short[n];
                        Marshal.Copy(b.Data, pcm, 0, n);
                        var f = Frame;
                        if (f != null && n == AudioHub.Frame) f(pcm);
                    }
                    // Kopf neu einhängen
                    WinMM.waveInUnprepareHeader(h, b.Hdr, WaveBuf.HdrSize);
                    var hd = new WinMM.WAVEHDR { lpData = b.Data, dwBufferLength = (uint)b.Bytes };
                    Marshal.StructureToPtr(hd, b.Hdr, false);
                    WinMM.waveInPrepareHeader(h, b.Hdr, WaveBuf.HdrSize);
                    if (run) WinMM.waveInAddBuffer(h, b.Hdr, WaveBuf.HdrSize);
                    next = (next + 1) % bufs.Length;
                }
            }
        }

        public void Stop()
        {
            run = false;
            if (h == IntPtr.Zero) return;
            WinMM.waveInReset(h);
            if (th != null) th.Join(500);
            foreach (var b in bufs) { WinMM.waveInUnprepareHeader(h, b.Hdr, WaveBuf.HdrSize); }
            WinMM.waveInClose(h);
            foreach (var b in bufs) b.Free();
            h = IntPtr.Zero;
        }
    }

    /// <summary>Wiedergabe mit kleinem Jitterpuffer: 3 Rahmen Vorlauf, höchstens 10 Rahmen in der Warteschlange.</summary>
    class WaveOut : IAudioOut
    {
        readonly string name;
        IntPtr h;
        readonly AutoResetEvent ev = new AutoResetEvent(false);
        readonly Queue<short[]> q = new Queue<short[]>();
        WaveBuf[] bufs;
        bool[] busy;
        Thread th;
        volatile bool run;
        bool primed;

        public WaveOut(string name) { this.name = name; }

        public void Start()
        {
            int id = WinMM.FindId(WinMM.OutNames(), name);
            var fmt = WinMM.Format();
            WinMM.Check(WinMM.waveOutOpen(out h, id, ref fmt, ev.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, WinMM.CALLBACK_EVENT), "waveOutOpen");
            bufs = new WaveBuf[12]; busy = new bool[12];
            for (int i = 0; i < bufs.Length; i++) bufs[i] = new WaveBuf(AudioHub.Frame);
            run = true;
            th = new Thread(Loop) { IsBackground = true, Name = "WaveOut", Priority = ThreadPriority.AboveNormal };
            th.Start();
        }

        public void Write(short[] pcm)
        {
            lock (q)
            {
                q.Enqueue(pcm);
                while (q.Count > 10) q.Dequeue();
            }
            ev.Set();
        }

        void Loop()
        {
            while (run)
            {
                ev.WaitOne(20);
                // fertige Puffer freigeben
                int inFlight = 0;
                for (int i = 0; i < bufs.Length; i++)
                {
                    if (busy[i] && (bufs[i].Flags & WinMM.WHDR_DONE) != 0)
                    {
                        WinMM.waveOutUnprepareHeader(h, bufs[i].Hdr, WaveBuf.HdrSize);
                        busy[i] = false;
                    }
                    if (busy[i]) inFlight++;
                }
                if (inFlight == 0) primed = false;
                lock (q)
                {
                    if (!primed && q.Count < 3) continue;
                    primed = true;
                    for (int i = 0; i < bufs.Length && q.Count > 0; i++)
                    {
                        if (busy[i]) continue;
                        var pcm = q.Dequeue();
                        var b = bufs[i];
                        Marshal.Copy(pcm, 0, b.Data, Math.Min(pcm.Length, AudioHub.Frame));
                        var hd = new WinMM.WAVEHDR { lpData = b.Data, dwBufferLength = (uint)(Math.Min(pcm.Length, AudioHub.Frame) * 2) };
                        Marshal.StructureToPtr(hd, b.Hdr, false);
                        WinMM.waveOutPrepareHeader(h, b.Hdr, WaveBuf.HdrSize);
                        WinMM.waveOutWrite(h, b.Hdr, WaveBuf.HdrSize);
                        busy[i] = true;
                    }
                }
            }
        }

        public void Stop()
        {
            run = false;
            if (h == IntPtr.Zero) return;
            if (th != null) th.Join(500);
            WinMM.waveOutReset(h);
            for (int i = 0; i < bufs.Length; i++) WinMM.waveOutUnprepareHeader(h, bufs[i].Hdr, WaveBuf.HdrSize);
            WinMM.waveOutClose(h);
            foreach (var b in bufs) b.Free();
            h = IntPtr.Zero;
        }
    }
}
