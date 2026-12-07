$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$outDir = Split-Path $PSScriptRoot -Leaf
$outDir = Join-Path $root $outDir

$code = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

public static class FluentIconDesign
{
    private const float S = 1024f;

    public static Bitmap Render(int size, bool simple)
    {
        Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.ScaleTransform(size / S, size / S);
            Draw(g, simple || size <= 48);
        }

        return bitmap;
    }

    private static void Draw(Graphics g, bool simple)
    {
        RectangleF circleRect = new RectangleF(82, 82, 860, 860);
        GraphicsPath circle = new GraphicsPath();
        circle.AddEllipse(circleRect);

        LinearGradientBrush split = new LinearGradientBrush(
            circleRect,
            Color.White,
            Color.Black,
            45f);
        split.InterpolationColors = new ColorBlend
        {
            Colors = new Color[]
            {
                Color.FromArgb(255, 245, 248, 255),
                Color.FromArgb(255, 213, 227, 255),
                Color.FromArgb(255, 24, 34, 64),
                Color.FromArgb(255, 9, 13, 26)
            },
            Positions = new float[] { 0f, 0.48f, 0.52f, 1f }
        };
        g.FillPath(split, circle);
        split.Dispose();

        if (!simple)
        {
            GraphicsState state = g.Save();
            g.SetClip(circle, CombineMode.Intersect);
            LinearGradientBrush seamBrush = new LinearGradientBrush(
                circleRect,
                Color.FromArgb(190, 76, 194, 255),
                Color.FromArgb(190, 135, 100, 184),
                45f);
            using (Pen seam = new Pen(seamBrush, 10f))
            {
                g.DrawLine(seam, 150, 874, 874, 150);
            }
            seamBrush.Dispose();
            g.Restore(state);

            using (Pen highlight = new Pen(Color.FromArgb(55, 255, 255, 255), 6f))
            {
                g.DrawEllipse(highlight, 98, 98, 828, 828);
            }
        }

        LinearGradientBrush borderBrush = new LinearGradientBrush(
            circleRect,
            Color.FromArgb(195, 76, 194, 255),
            Color.FromArgb(195, 135, 100, 184),
            45f);
        using (Pen border = new Pen(borderBrush, 10f))
        {
            g.DrawEllipse(border, circleRect);
        }
        borderBrush.Dispose();

        float sunX = 340f;
        float sunY = 340f;
        float sunRadius = simple ? 82f : 62f;
        using (SolidBrush sun = new SolidBrush(Color.FromArgb(245, 255, 185, 0)))
        {
            g.FillEllipse(
                sun,
                sunX - sunRadius,
                sunY - sunRadius,
                sunRadius * 2f,
                sunRadius * 2f);
        }

        if (!simple)
        {
            using (Pen ray = new Pen(Color.FromArgb(220, 255, 185, 0), 8f))
            {
                for (int index = 0; index < 8; index++)
                {
                    double angle = index * Math.PI / 4.0;
                    float x1 = sunX + (float)Math.Cos(angle) * (sunRadius + 18f);
                    float y1 = sunY + (float)Math.Sin(angle) * (sunRadius + 18f);
                    float x2 = sunX + (float)Math.Cos(angle) * (sunRadius + 42f);
                    float y2 = sunY + (float)Math.Sin(angle) * (sunRadius + 42f);
                    g.DrawLine(ray, x1, y1, x2, y2);
                }
            }
        }

        float moonX = 684f;
        float moonY = 684f;
        float moonRadius = simple ? 100f : 82f;
        float offset = simple ? 48f : 32f;

        using (GraphicsPath moon = CrescentPath(moonX, moonY, moonRadius, offset, -offset * 0.35f))
        using (SolidBrush moonBrush = new SolidBrush(Color.FromArgb(245, 232, 241, 255)))
        {
            if (moon != null)
            {
                g.FillPath(moonBrush, moon);
            }
        }
    }

    private static GraphicsPath CrescentPath(float cx, float cy, float radius, float dx, float dy)
    {
        float distance = (float)Math.Sqrt(dx * dx + dy * dy);
        if (distance < 0.001f || distance >= radius)
        {
            return null;
        }

        float half = distance / 2f;
        float height = (float)Math.Sqrt(radius * radius - half * half);
        float alpha = (float)(Math.Atan2(height, half) * 180.0 / Math.PI);
        float phi = (float)(Math.Atan2(dy, dx) * 180.0 / Math.PI);

        RectangleF outerRect = new RectangleF(cx - radius, cy - radius, radius * 2f, radius * 2f);
        RectangleF innerRect = new RectangleF(
            cx + dx - radius,
            cy + dy - radius,
            radius * 2f,
            radius * 2f);

        GraphicsPath path = new GraphicsPath();
        path.StartFigure();
        path.AddArc(outerRect, phi - alpha, -(360f - 2f * alpha));
        path.AddArc(innerRect, phi + 180f - alpha, 2f * alpha);
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        GraphicsPath path = new GraphicsPath();
        float diameter = radius * 2f;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void SaveIcon(int size, bool simple, string path)
    {
        using (Bitmap bitmap = Render(size, simple))
        {
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    public static void SaveIco(string path, int[] sizes)
    {
        List<byte[]> images = new List<byte[]>();
        for (int index = 0; index < sizes.Length; index++)
        {
            int size = sizes[index];
            using (Bitmap bitmap = Render(size, size <= 48))
            {
                images.Add(size >= 256 ? EncodePng(bitmap) : EncodeDib(bitmap));
            }
        }

        using (FileStream stream = File.Create(path))
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)sizes.Length);

            int offset = 6 + sizes.Length * 16;
            for (int index = 0; index < sizes.Length; index++)
            {
                int size = sizes[index];
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)0);
                writer.Write((byte)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(images[index].Length);
                writer.Write(offset);
                offset += images[index].Length;
            }

            for (int index = 0; index < images.Count; index++)
            {
                writer.Write(images[index]);
            }
        }
    }

    private static byte[] EncodePng(Bitmap bitmap)
    {
        using (MemoryStream stream = new MemoryStream())
        {
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
    }

    private static byte[] EncodeDib(Bitmap bitmap)
    {
        int size = bitmap.Width;
        int stride = size * 4;
        int maskStride = ((size + 31) / 32) * 4;
        byte[] pixels = new byte[stride * size];

        BitmapData data = bitmap.LockBits(
            new Rectangle(0, 0, size, size),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < size; y++)
            {
                Marshal.Copy(
                    new IntPtr(data.Scan0.ToInt64() + y * data.Stride),
                    pixels,
                    y * stride,
                    stride);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            writer.Write(40);
            writer.Write(size);
            writer.Write(size * 2);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(0);
            writer.Write(size * size * 4);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);

            for (int y = size - 1; y >= 0; y--)
            {
                writer.Write(pixels, y * stride, stride);
            }

            byte[] maskRow = new byte[maskStride];
            for (int y = 0; y < size; y++)
            {
                writer.Write(maskRow);
            }

            return stream.ToArray();
        }
    }

    public static void BuildPreview(string path)
    {
        int width = 1800;
        int height = 1200;
        using (Bitmap canvas = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(canvas))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (LinearGradientBrush background = new LinearGradientBrush(
                new Rectangle(0, 0, width, height),
                Color.FromArgb(255, 15, 17, 22),
                Color.FromArgb(255, 31, 33, 41),
                35f))
            {
                g.FillRectangle(background, 0, 0, width, height);
            }

            using (SolidBrush glow = new SolidBrush(Color.FromArgb(18, 76, 194, 255)))
            {
                g.FillEllipse(glow, 90, -180, 1000, 1000);
            }

            using (SolidBrush glow2 = new SolidBrush(Color.FromArgb(14, 135, 100, 184)))
            {
                g.FillEllipse(glow2, 780, -260, 1100, 1100);
            }

            using (Font titleFont = new Font("Segoe UI", 44f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font subtitleFont = new Font("Segoe UI", 19f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font labelFont = new Font("Segoe UI", 15f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font sizeFont = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush titleBrush = new SolidBrush(Color.FromArgb(255, 245, 246, 250)))
            using (SolidBrush subtitleBrush = new SolidBrush(Color.FromArgb(255, 155, 160, 174)))
            using (SolidBrush darkText = new SolidBrush(Color.FromArgb(255, 40, 42, 50)))
            using (SolidBrush lightText = new SolidBrush(Color.FromArgb(255, 235, 237, 244)))
            {
                g.DrawString("Status Bar Theme", titleFont, titleBrush, 80, 52);
                g.DrawString("Fluent icon concept  /  v2", subtitleFont, subtitleBrush, 82, 112);
                g.DrawString("Circular theme icon  /  diagonal light-dark split  /  sun + moon", subtitleFont, subtitleBrush, 82, 142);

                DrawPanel(g, new RectangleF(80, 200, 800, 520), true);
                DrawPanel(g, new RectangleF(920, 200, 800, 520), false);

                using (Bitmap iconDark = Render(460, false))
                using (Bitmap iconLight = Render(460, false))
                {
                    DrawIconShadow(g, 80 + (800 - 460) / 2, 200 + (520 - 460) / 2, 460, false);
                    g.DrawImage(iconDark, 80 + (800 - 460) / 2, 200 + (520 - 460) / 2, 460, 460);

                    DrawIconShadow(g, 920 + (800 - 460) / 2, 200 + (520 - 460) / 2, 460, true);
                    g.DrawImage(iconLight, 920 + (800 - 460) / 2, 200 + (520 - 460) / 2, 460, 460);
                }

                g.DrawString("Dark surface", labelFont, lightText, 104, 738);
                g.DrawString("Light surface", labelFont, subtitleBrush, 944, 738);

                DrawSizeStrip(g, 80, 800, 1640, 170, true, sizeFont, lightText);
                DrawSizeStrip(g, 80, 990, 1640, 170, false, sizeFont, darkText);

                g.DrawString("Circular silhouette keeps the mark readable at 16-32 px.", labelFont, subtitleBrush, 82, 1172);
                g.DrawString("Circle = theme  |  diagonal = light / dark  |  sun + moon = day / night", labelFont, subtitleBrush, 980, 1172);
            }

            canvas.Save(path, ImageFormat.Png);
        }
    }

    private static void DrawPanel(Graphics g, RectangleF rect, bool dark)
    {
        using (GraphicsPath panel = RoundedRect(rect, 28f))
        {
            using (SolidBrush fill = new SolidBrush(dark
                ? Color.FromArgb(255, 27, 28, 33)
                : Color.FromArgb(255, 243, 244, 247)))
            {
                g.FillPath(fill, panel);
            }

            using (Pen border = new Pen(dark
                ? Color.FromArgb(255, 48, 51, 62)
                : Color.FromArgb(255, 214, 218, 228), 2f))
            {
                g.DrawPath(border, panel);
            }
        }
    }

    private static void DrawIconShadow(Graphics g, float x, float y, float size, bool light)
    {
        for (int index = 6; index >= 1; index--)
        {
            float offset = index * 2.2f;
            using (SolidBrush shadow = new SolidBrush(light
                ? Color.FromArgb(6, 0, 0, 0)
                : Color.FromArgb(12, 0, 0, 0)))
            {
                g.FillEllipse(
                    shadow,
                    x + offset,
                    y + offset + 8,
                    size - offset * 2,
                    size - offset * 2);
            }
        }
    }

    private static void DrawSizeStrip(
        Graphics g,
        float x,
        float y,
        float width,
        float height,
        bool dark,
        Font sizeFont,
        SolidBrush textBrush)
    {
        RectangleF strip = new RectangleF(x, y, width, height);
        using (GraphicsPath path = RoundedRect(strip, 24f))
        {
            using (SolidBrush fill = new SolidBrush(dark
                ? Color.FromArgb(255, 27, 28, 33)
                : Color.FromArgb(255, 243, 244, 247)))
            {
                g.FillPath(fill, path);
            }

            using (Pen border = new Pen(dark
                ? Color.FromArgb(255, 48, 51, 62)
                : Color.FromArgb(255, 214, 218, 228), 2f))
            {
                g.DrawPath(border, path);
            }
        }

        int[] sizes = new int[] { 16, 24, 32, 48, 64, 128 };
        float gap = 62f;
        float total = 0f;
        for (int index = 0; index < sizes.Length; index++)
        {
            total += sizes[index] + (index == sizes.Length - 1 ? 0 : gap);
        }

        float cursor = x + (width - total) / 2f;
        for (int index = 0; index < sizes.Length; index++)
        {
            int size = sizes[index];
            float top = y + 14f + (128 - size) / 2f;
            using (Bitmap icon = Render(size, size <= 48))
            {
                g.DrawImage(icon, cursor, top, size, size);
            }

            string label = size.ToString();
            SizeF labelSize = g.MeasureString(label, sizeFont);
            g.DrawString(label, sizeFont, textBrush, cursor + (size - labelSize.Width) / 2f, y + height - 28f);

            cursor += size + gap;
        }
    }
}
'@

Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing

if (-not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir | Out-Null
}

[FluentIconDesign]::SaveIcon(1024, $false, (Join-Path $outDir 'StatusBarTheme-icon-1024.png'))
[FluentIconDesign]::SaveIcon(256, $false, (Join-Path $outDir 'StatusBarTheme-icon-256.png'))
[FluentIconDesign]::SaveIcon(48, $true, (Join-Path $outDir 'StatusBarTheme-icon-48.png'))
[FluentIconDesign]::SaveIcon(32, $true, (Join-Path $outDir 'StatusBarTheme-icon-32.png'))
[FluentIconDesign]::SaveIcon(16, $true, (Join-Path $outDir 'StatusBarTheme-icon-16.png'))
[FluentIconDesign]::SaveIco((Join-Path $outDir 'StatusBarTheme.ico'), [int[]](16, 24, 32, 48, 64, 128, 256))
[FluentIconDesign]::BuildPreview((Join-Path $outDir 'icon-preview.png'))

Get-ChildItem $outDir -Filter '*.png' | Select-Object Name, Length
