using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SolvedStreak
{
    internal static class PaperSurface
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Blend { public byte Operation, Flags, Opacity, AlphaFormat; }
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDC,
            IntPtr destination, ref Size size, IntPtr sourceDC, ref Point source, uint key, ref Blend blend, uint flags);

        static readonly Bitmap Grain = CreateGrain();

        static Bitmap CreateGrain()
        {
            const int side = 192;
            var random = new Random(731);
            var tile = new Bitmap(side, side, PixelFormat.Format32bppArgb);
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    int speck = random.Next(-10, 11) + random.Next(-5, 6);
                    tile.SetPixel(x, y, Color.FromArgb(235 + speck, 230 + speck, 218 + speck));
                }
            }
            using (var grain = Graphics.FromImage(tile))
            using (var fiber = new Pen(Color.FromArgb(32, 136, 125, 99), .7f))
            {
                grain.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 280; i++)
                {
                    int x = random.Next(side), y = random.Next(side);
                    grain.DrawLine(fiber, x, y, x + random.Next(2, 7), y + random.Next(-2, 3));
                }
            }
            return tile;
        }

        static void PaintPaper(Graphics g, Rectangle bounds, int percent)
        {
            using (var attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = percent / 100f });
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                for (int y = 0; y < bounds.Height; y += Grain.Height)
                    for (int x = 0; x < bounds.Width; x += Grain.Width)
                        g.DrawImage(Grain, new Rectangle(x, y, Grain.Width, Grain.Height),
                            0, 0, Grain.Width, Grain.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        static void PaintLabel(Graphics g, Label label)
        {
            if (label.Text.Length == 0) return;
            Rectangle bounds = label.Bounds;
            bounds.Inflate(-2, 0);
            var saved = g.Save();
            g.SetClip(label.Bounds);
            using (var format = new StringFormat { LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var text = new GraphicsPath())
            using (var ink = new SolidBrush(label.ForeColor))
            using (var edge = new Pen(Color.FromArgb(228, 244, 240, 229), Math.Max(1.4f, g.DpiX / 64f)))
            {
                text.AddString(label.Text, label.Font.FontFamily, (int)label.Font.Style,
                    label.Font.SizeInPoints * g.DpiY / 72f, bounds, format);
                edge.LineJoin = LineJoin.Round;
                g.DrawPath(edge, text);
                g.FillPath(ink, text);
            }
            g.Restore(saved);
        }

        internal static bool Present(Form form, int percent)
        {
            Size size = form.ClientSize;
            if (size.Width < 3 || size.Height < 3) return false;
            using (var frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
            {
                using (var target = form.CreateGraphics()) frame.SetResolution(target.DpiX, target.DpiY);
                using (var g = Graphics.FromImage(frame))
                {
                    PaintPaper(g, form.ClientRectangle, percent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    foreach (Control control in form.Controls)
                    {
                        if (!control.Visible) continue;
                        if (control is Label) PaintLabel(g, (Label)control);
                        else if (control is Indicator)
                        {
                            var saved = g.Save();
                            g.TranslateTransform(control.Left, control.Top);
                            ((Indicator)control).Draw(g);
                            g.Restore(saved);
                        }
                        else if (control is Button)
                        {
                            // Preserve native hover, focus and disabled visuals on an opaque surface.
                            using (var button = new Bitmap(control.Width, control.Height, PixelFormat.Format24bppRgb))
                            {
                                control.DrawToBitmap(button, control.ClientRectangle);
                                g.DrawImageUnscaled(button, control.Location);
                            }
                        }
                    }
                }
                var dc = CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) return false;
                IntPtr bitmap = IntPtr.Zero, previous = IntPtr.Zero;
                try
                {
                    bitmap = frame.GetHbitmap(Color.FromArgb(0));
                    previous = SelectObject(dc, bitmap);
                    if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return false;
                    var origin = Point.Empty;
                    var blend = new Blend { Opacity = 255, AlphaFormat = 1 };
                    return UpdateLayeredWindow(form.Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref origin, 0, ref blend, 2);
                }
                finally
                {
                    if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(dc, previous);
                    if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                    DeleteDC(dc);
                }
            }
        }
    }
}
