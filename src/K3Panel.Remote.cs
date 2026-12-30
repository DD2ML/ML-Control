using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace K3Control
{
    /// <summary>Fernbedienung über den Webserver: Oberfläche in ein Bitmap zeichnen, Mausaktionen nachspielen.</summary>
    public partial class K3Panel
    {
        /// <summary>Zeichnet die Oberfläche in der gewünschten Pixelgröße (nur im UI-Thread aufrufen).</summary>
        public Bitmap RenderRemote(int w, int h, out RectangleF panPx)
        {
            Relayout();
            float dw = designW, dh = designH;
            float s = Math.Min(w / dw, h / dh);
            float rox = (w - dw * s) / 2f, roy = (h - dh * s) / 2f;
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp)) PaintScene(g, new Rectangle(0, 0, w, h), s, rox, roy);
            panPx = ShowPan ? new RectangleF(rox + rPan.X * s, roy + rPan.Y * s, rPan.Width * s, rPan.Height * s) : RectangleF.Empty;
            return bmp;
        }

        /// <summary>Design-Koordinaten aus normierten Bildkoordinaten (0..1 bezogen auf w×h).</summary>
        public PointF RemoteToDesign(float px, float py, int w, int h)
        {
            Relayout();
            float dw = designW, dh = designH;
            float s = Math.Min(w / dw, h / dh);
            float rox = (w - dw * s) / 2f, roy = (h - dh * s) / 2f;
            return new PointF((px - rox) / s, (py - roy) / s);
        }

        /// <summary>Mausaktion aus dem Browser (kind: down, move, up, wheel). Nur im UI-Thread.</summary>
        public void RemoteMouse(string kind, PointF raw, bool right, int wheelSteps)
        {
            remoteRaw = raw;
            remoteClick = true;
            try
            {
                var e = new MouseEventArgs(right ? MouseButtons.Right : MouseButtons.Left, 1, 0, 0, wheelSteps * 120);
                switch (kind)
                {
                    case "down": OnMouseDown(e); break;
                    case "move": OnMouseMove(e); break;
                    case "up": OnMouseUp(e); break;
                    case "wheel": if (wheelSteps != 0) OnMouseWheel(e); break;
                }
            }
            finally { remoteRaw = null; remoteClick = false; Capture = false; }
        }

        /// <summary>Doppelklick: liegt er auf einer VFO-Anzeige? → "A"/"B", sonst null.</summary>
        public string RemoteVfoAt(PointF raw)
        {
            Relayout();
            var p = new PointF(raw.X - rK3.X, raw.Y - rK3.Y);
            if (vfoARect.Contains(p)) return "A";
            if (vfoBRect.Contains(p)) return "B";
            return null;
        }
    }
}
