using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SolvedStreak
{
    // Read the wallpaper itself so icons, open windows and the widget never enter the blur.
    internal sealed class WallpaperBackdrop : IDisposable
    {
        enum Position { Center, Tile, Stretch, Fit, Fill, Span }
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int Left, Top, Right, Bottom; }
        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
            uint GetMonitorDevicePathCount();
            NativeRect GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor);
            void SetBackgroundColor(uint color);
            uint GetBackgroundColor();
            void SetPosition(Position position);
            Position GetPosition();
        }

        sealed class Pane
        {
            public string Path;
            public DateTime Modified;
            public int Position;
            public Rectangle Layout;
            public Color Base;
            public Bitmap Blur;
        }
        readonly Dictionary<Rectangle, Pane> panes = new Dictionary<Rectangle, Pane>();

        internal bool Refresh()
        {
            IDesktopWallpaper shell = null;
            try
            {
                shell = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(
                    new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"), true));
                var position = shell.GetPosition();
                var color = ColorTranslator.FromWin32((int)shell.GetBackgroundColor());
                var seen = new HashSet<Rectangle>();
                bool changed = false;
                uint count = shell.GetMonitorDevicePathCount();
                for (uint i = 0; i < count; i++)
                {
                    string id = shell.GetMonitorDevicePathAt(i);
                    var r = shell.GetMonitorRECT(id);
                    var monitor = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    if (monitor.Width <= 0 || monitor.Height <= 0) continue;
                    seen.Add(monitor);
                    var layout = position == Position.Span || position == Position.Tile ? SystemInformation.VirtualScreen : monitor;
                    changed |= UpdateMonitor(monitor, layout, (int)position, shell.GetWallpaper(id), color);
                }
                foreach (var stale in panes.Keys.Where(key => !seen.Contains(key)).ToArray())
                {
                    Remove(stale);
                    changed = true;
                }
                return changed;
            }
            catch (COMException) { return Clear(); }
            finally { if (shell != null) Marshal.ReleaseComObject(shell); }
        }

        internal bool UpdateMonitor(Rectangle monitor, Rectangle layout, int position, string path, Color color)
        {
            if (String.IsNullOrEmpty(path) || !File.Exists(path)) return Remove(monitor);
            var stamp = File.GetLastWriteTimeUtc(path);
            Pane old;
            if (panes.TryGetValue(monitor, out old) && old.Path == path && old.Modified == stamp &&
                old.Position == position && old.Layout == layout && old.Base == color) return false;
            // One texel covers roughly 18 screen pixels. Downsample once, then interpolate as the widget moves.
            var small = new Bitmap(Math.Max(1, monitor.Width / 18), Math.Max(1, monitor.Height / 18));
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var picture = Image.FromStream(file))
                using (var g = Graphics.FromImage(small))
                {
                    g.Clear(color);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.ScaleTransform((float)small.Width / monitor.Width, (float)small.Height / monitor.Height);
                    g.TranslateTransform(layout.X - monitor.X, layout.Y - monitor.Y);
                    if ((Position)position == Position.Tile)
                    {
                        using (var tile = new TextureBrush(picture)) g.FillRectangle(tile, 0, 0, layout.Width, layout.Height);
                    }
                    else
                    {
                        float w = layout.Width, h = layout.Height;
                        if ((Position)position != Position.Stretch)
                        {
                            float sx = w / picture.Width, sy = h / picture.Height;
                            float scale = (Position)position == Position.Center ? 1f :
                                (Position)position == Position.Fit ? Math.Min(sx, sy) : Math.Max(sx, sy);
                            w = picture.Width * scale; h = picture.Height * scale;
                        }
                        g.DrawImage(picture, new RectangleF((layout.Width-w)/2, (layout.Height-h)/2, w, h),
                            new RectangleF(0, 0, picture.Width, picture.Height), GraphicsUnit.Pixel);
                    }
                }
                Remove(monitor);
                panes[monitor] = new Pane { Path = path, Modified = stamp, Position = position, Layout = layout, Base = color, Blur = small };
                small = null;
                return true;
            }
            catch (IOException) { return Remove(monitor); }
            catch (UnauthorizedAccessException) { return Remove(monitor); }
            catch (ArgumentException) { return Remove(monitor); }
            catch (OutOfMemoryException) { return Remove(monitor); } // GDI+ also reports unsupported image data this way.
            catch (ExternalException) { return Remove(monitor); }
            finally { if (small != null) small.Dispose(); }
        }

        internal void Paint(Graphics g, Rectangle view, float strength)
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            using (var blend = new ImageAttributes())
            {
                blend.SetColorMatrix(new ColorMatrix { Matrix33 = .43f + .53f * strength });
                blend.SetWrapMode(WrapMode.TileFlipXY);
                foreach (var item in panes)
                {
                    var r = item.Key;
                    var overlap = Rectangle.Intersect(view, r);
                    if (overlap.IsEmpty || overlap.Width <= 0 || overlap.Height <= 0) continue;
                    var blur = item.Value.Blur;
                    float sx = (float)blur.Width/r.Width, sy = (float)blur.Height/r.Height;
                    g.DrawImage(blur, new Rectangle(overlap.X-view.X, overlap.Y-view.Y, overlap.Width, overlap.Height),
                        (overlap.X-r.X)*sx, (overlap.Y-r.Y)*sy, overlap.Width*sx, overlap.Height*sy, GraphicsUnit.Pixel, blend);
                }
            }
        }
        bool Remove(Rectangle key)
        {
            Pane old;
            if (!panes.TryGetValue(key, out old)) return false;
            old.Blur.Dispose();
            return panes.Remove(key);
        }
        bool Clear()
        {
            bool changed = panes.Count > 0;
            foreach (var pane in panes.Values) pane.Blur.Dispose();
            panes.Clear();
            return changed;
        }
        public void Dispose() { Clear(); }
    }
}
