using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

internal static class GenerateIcon
{
    private static Bitmap Draw(int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            bool compact = size <= 24;
            float tileInset = Math.Max(0.8F, size * 0.055F);
            float radius = size * 0.235F;
            RectangleF shadowTile = new RectangleF(tileInset, tileInset + Math.Max(0.5F, size * 0.018F), size - tileInset * 2, size - tileInset * 2);
            RectangleF tile = new RectangleF(tileInset, tileInset, size - tileInset * 2, size - tileInset * 2);
            using (GraphicsPath shadowPath = Rounded(shadowTile, radius))
            using (var shadow = new SolidBrush(Color.FromArgb(compact ? 22 : 30, 17, 24, 35))) g.FillPath(shadow, shadowPath);
            using (GraphicsPath path = Rounded(tile, radius))
            using (var background = new LinearGradientBrush(tile, Color.White, Color.FromArgb(245, 247, 250), 90F)) g.FillPath(background, path);
            using (GraphicsPath path = Rounded(tile, radius))
            using (var border = new Pen(Color.FromArgb(205, 211, 219), Math.Max(0.8F, size * 0.014F))) g.DrawPath(border, path);

            float center = size / 2F;
            float orbitRadius = size * 0.34F;
            float orbitWidth = Math.Max(1.15F, size * (compact ? 0.055F : 0.045F));
            using (var orbit = new Pen(Color.FromArgb(29, 35, 43), orbitWidth))
            {
                orbit.StartCap = LineCap.Round; orbit.EndCap = LineCap.Round;
                g.DrawArc(orbit, center - orbitRadius, center - orbitRadius, orbitRadius * 2, orbitRadius * 2, -79, 302);
            }

            if (!compact)
            {
                float terminalRadius = size * 0.026F;
                float terminalAngle = 223F * (float)Math.PI / 180F;
                float terminalX = center + (float)Math.Cos(terminalAngle) * orbitRadius;
                float terminalY = center + (float)Math.Sin(terminalAngle) * orbitRadius;
                using (var terminal = new SolidBrush(Color.FromArgb(102, 139, 222))) g.FillEllipse(terminal, terminalX - terminalRadius, terminalY - terminalRadius, terminalRadius * 2, terminalRadius * 2);
            }

            float clockRadius = size * (compact ? 0.235F : 0.225F);
            float clockWidth = Math.Max(1.1F, size * (compact ? 0.058F : 0.043F));
            using (var face = new SolidBrush(Color.FromArgb(253, 253, 252))) g.FillEllipse(face, center - clockRadius, center - clockRadius, clockRadius * 2, clockRadius * 2);
            using (var clock = new Pen(Color.FromArgb(22, 28, 35), clockWidth)) g.DrawEllipse(clock, center - clockRadius, center - clockRadius, clockRadius * 2, clockRadius * 2);

            if (!compact)
            {
                using (var marker = new Pen(Color.FromArgb(104, 111, 121), Math.Max(0.75F, size * 0.014F)))
                {
                    marker.StartCap = LineCap.Round; marker.EndCap = LineCap.Round;
                    for (int i = 0; i < 4; i++)
                    {
                        double angle = (-90 + i * 90) * Math.PI / 180;
                        float x1 = center + (float)Math.Cos(angle) * clockRadius * 0.70F;
                        float y1 = center + (float)Math.Sin(angle) * clockRadius * 0.70F;
                        float x2 = center + (float)Math.Cos(angle) * clockRadius * 0.84F;
                        float y2 = center + (float)Math.Sin(angle) * clockRadius * 0.84F;
                        g.DrawLine(marker, x1, y1, x2, y2);
                    }
                }
            }

            float handWidth = Math.Max(1.1F, size * (compact ? 0.06F : 0.046F));
            using (var hand = new Pen(Color.FromArgb(17, 22, 28), handWidth))
            {
                hand.StartCap = LineCap.Round; hand.EndCap = LineCap.Round;
                g.DrawLine(hand, center, center, center, center - clockRadius * 0.57F);
                g.DrawLine(hand, center, center, center + clockRadius * 0.48F, center + clockRadius * 0.30F);
            }
            float dotRadius = Math.Max(1.15F, size * 0.034F);
            using (var dot = new SolidBrush(Color.FromArgb(17, 22, 28))) g.FillEllipse(dot, center - dotRadius, center - dotRadius, dotRadius * 2, dotRadius * 2);
        }
        return bitmap;
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath(); float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }

    private static void Main(string[] args)
    {
        string ico = args[0]; string preview = args[1]; int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var images = new List<byte[]>();
        foreach (int size in sizes) using (Bitmap bitmap = Draw(size)) using (var stream = new MemoryStream()) { bitmap.Save(stream, ImageFormat.Png); images.Add(stream.ToArray()); }
        using (var writer = new BinaryWriter(File.Create(ico)))
        {
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length); int offset = 6 + sizes.Length * 16;
            for (int i = 0; i < sizes.Length; i++) { writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(images[i].Length); writer.Write(offset); offset += images[i].Length; }
            foreach (byte[] image in images) writer.Write(image);
        }
        using (Bitmap previewBitmap = Draw(512)) previewBitmap.Save(preview, ImageFormat.Png);
        if (args.Length > 2)
        {
            using (var contact = new Bitmap(720, 220, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(contact))
            {
                g.Clear(Color.FromArgb(245, 248, 252));
                int[] smallSizes = { 16, 20, 24, 32, 48 };
                for (int i = 0; i < smallSizes.Length; i++)
                {
                    int actual = smallSizes[i]; int display = actual * 3; int x = 28 + i * 138;
                    using (Bitmap small = Draw(actual))
                    {
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(small, new Rectangle(x, 36, display, display));
                    }
                    using (var font = new Font("Segoe UI", 10F)) g.DrawString(actual + " px", font, Brushes.Black, x, 160);
                }
                contact.Save(args[2], ImageFormat.Png);
            }
        }
    }
}
