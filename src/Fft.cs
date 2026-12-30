using System;

namespace K3Control
{
    /// <summary>Komplexe Radix-2-FFT (in-place) mit vorberechneten Drehfaktoren.</summary>
    public class Fft
    {
        public readonly int N;
        readonly int[] rev;
        readonly float[] cosT, sinT;

        public Fft(int n)
        {
            if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("FFT-Größe muss eine Zweierpotenz sein");
            N = n;
            int bits = 0;
            while ((1 << bits) < n) bits++;
            rev = new int[n];
            for (int i = 0; i < n; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                rev[i] = r;
            }
            cosT = new float[n / 2];
            sinT = new float[n / 2];
            for (int i = 0; i < n / 2; i++)
            {
                double a = -2.0 * Math.PI * i / n;
                cosT[i] = (float)Math.Cos(a);
                sinT[i] = (float)Math.Sin(a);
            }
        }

        public void Transform(float[] re, float[] im)
        {
            int n = N;
            for (int i = 0; i < n; i++)
            {
                int j = rev[i];
                if (j > i)
                {
                    float t = re[i]; re[i] = re[j]; re[j] = t;
                    t = im[i]; im[i] = im[j]; im[j] = t;
                }
            }
            for (int size = 2; size <= n; size <<= 1)
            {
                int half = size >> 1, step = n / size;
                for (int start = 0; start < n; start += size)
                {
                    for (int k = 0, t = 0; k < half; k++, t += step)
                    {
                        int a = start + k, b = a + half;
                        float wr = cosT[t], wi = sinT[t];
                        float xr = re[b] * wr - im[b] * wi;
                        float xi = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi;
                        re[a] += xr; im[a] += xi;
                    }
                }
            }
        }

        /// <summary>4-Term-Blackman-Harris-Fenster.</summary>
        public static float[] BlackmanHarris(int n)
        {
            var w = new float[n];
            for (int i = 0; i < n; i++)
            {
                double x = 2 * Math.PI * i / (n - 1);
                w[i] = (float)(0.35875 - 0.48829 * Math.Cos(x) + 0.14128 * Math.Cos(2 * x) - 0.01168 * Math.Cos(3 * x));
            }
            return w;
        }
    }
}
