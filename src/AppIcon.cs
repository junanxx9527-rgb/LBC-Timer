using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace LbcTimer
{
    internal static class AppIcon
    {
        internal static Icon Load()
        {
            string path = Path.Combine(Program.ProjectDirectory, "assets", "lbc-timer.ico");
            try { if (File.Exists(path)) return new Icon(path); } catch { }
            return SystemIcons.Application;
        }

        internal static Bitmap DrawPreview(int size)
        {
            string path = Path.Combine(Program.ProjectDirectory, "assets", "lbc-timer.ico");
            try
            {
                if (File.Exists(path)) using (var icon = new Icon(path, new Size(size, size))) return icon.ToBitmap();
            }
            catch { }
            return SystemIcons.Application.ToBitmap();
        }
    }
}
