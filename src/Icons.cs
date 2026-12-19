// Tray icons: a glyph mask (res\*.png, drawn with Gemini) tinted with a palette color chosen per preset.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace YealinkTray
{
    enum Glyph { MonoHeadset, HeadsetMic, Headphones, Earbuds, Speaker, Laptop }

    sealed class PaletteColor
    {
        public string Name;
        public Color Color;
        public override string ToString() { return Name; }
    }

    static class Icons
    {
        public static readonly PaletteColor[] Palette =
        {
            new PaletteColor { Name = "Green", Color = Color.FromArgb(0x2E, 0xCC, 0x71) },
            new PaletteColor { Name = "Yellow", Color = Color.FromArgb(0xF5, 0xC5, 0x18) },
            new PaletteColor { Name = "Blue", Color = Color.FromArgb(0x4F, 0xA3, 0xF7) },
            new PaletteColor { Name = "Red", Color = Color.FromArgb(0xF2, 0x5C, 0x54) },
            new PaletteColor { Name = "Purple", Color = Color.FromArgb(0xB4, 0x8C, 0xF2) },
            new PaletteColor { Name = "White", Color = Color.FromArgb(0xF0, 0xF0, 0xF0) },
            new PaletteColor { Name = "Black", Color = Color.FromArgb(0x1A, 0x1A, 0x1A) }
        };

        // Shown when the current devices match no preset.
        public static readonly Color NeutralColor = Color.FromArgb(0x9A, 0x9A, 0x9A);

        // Background for icon previews: light or dark like the taskbar.
        public static Color TaskbarColor()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                bool light = k != null && Equals(k.GetValue("SystemUsesLightTheme"), 1);
                return light ? Color.FromArgb(238, 238, 238) : Color.FromArgb(32, 32, 32);
            }
        }

        public static PaletteColor ColorByName(string name)
        {
            foreach (var c in Palette) if (c.Name == name) return c;
            return Palette[0];
        }

        public static string GlyphLabel(Glyph glyph)
        {
            switch (glyph)
            {
                case Glyph.MonoHeadset: return "Single-ear headset";
                case Glyph.HeadsetMic: return "Headset with mic";
                case Glyph.Headphones: return "Headphones";
                case Glyph.Earbuds: return "Earbuds";
                case Glyph.Speaker: return "Speaker";
                default: return "Laptop";
            }
        }

        static string Resource(Glyph glyph)
        {
            switch (glyph)
            {
                case Glyph.MonoHeadset: return "mono-headset.png";
                case Glyph.HeadsetMic: return "headset-mic.png";
                case Glyph.Headphones: return "headphones.png";
                case Glyph.Earbuds: return "earbuds.png";
                case Glyph.Speaker: return "speaker.png";
                default: return "laptop.png";
            }
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        static readonly Dictionary<Glyph, Bitmap> masks = new Dictionary<Glyph, Bitmap>();

        // Mask: white with alpha, embedded in the exe as a resource.
        static Bitmap Mask(Glyph glyph)
        {
            Bitmap m;
            if (masks.TryGetValue(glyph, out m)) return m;
            using (var s = typeof(Icons).Assembly.GetManifestResourceStream(Resource(glyph)))
                m = new Bitmap(s);
            masks[glyph] = m;
            return m;
        }

        public static Bitmap Draw(Glyph glyph, Color color, int size)
        {
            var mask = Mask(glyph);
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix(new[]
                {
                    new float[] { 0, 0, 0, 0, 0 },
                    new float[] { 0, 0, 0, 0, 0 },
                    new float[] { 0, 0, 0, 0, 0 },
                    new float[] { 0, 0, 0, 1, 0 },
                    new float[] { color.R / 255f, color.G / 255f, color.B / 255f, 0, 1 }
                }));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(mask, new Rectangle(0, 0, size, size), 0, 0, mask.Width, mask.Height, GraphicsUnit.Pixel, ia);
            }
            return bmp;
        }

        // Icon.FromHandle does not own the handle: Release destroys it.
        public static Icon ToIcon(Bitmap bmp)
        {
            return Icon.FromHandle(bmp.GetHicon());
        }

        public static void Release(Icon icon)
        {
            if (icon == null) return;
            DestroyIcon(icon.Handle);
            icon.Dispose();
        }

        // App and shortcut icon: ICO with BMP entries for small sizes and PNG for 256 px.
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
            var images = new List<byte[]>();
            foreach (int s in sizes)
                using (var bmp = Draw(Glyph.MonoHeadset, Palette[0].Color, s))
                    images.Add(s >= 256 ? Png(bmp) : Dib(bmp));
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write((ushort)0);
                w.Write((ushort)1);
                w.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((ushort)1);
                    w.Write((ushort)32);
                    w.Write(images[i].Length);
                    w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (var p in images) w.Write(p);
            }
        }

        static byte[] Png(Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        // ICO BMP entry: BITMAPINFOHEADER (double height), bottom-up BGRA rows, empty AND mask.
        static byte[] Dib(Bitmap bmp)
        {
            int s = bmp.Width;
            int maskStride = ((s + 31) / 32) * 4;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(40);
                w.Write(s);
                w.Write(s * 2);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write(0);
                w.Write(s * s * 4 + maskStride * s);
                w.Write(0);
                w.Write(0);
                w.Write(0);
                w.Write(0);
                for (int y = s - 1; y >= 0; y--)
                    for (int x = 0; x < s; x++)
                    {
                        var c = bmp.GetPixel(x, y);
                        w.Write(c.B);
                        w.Write(c.G);
                        w.Write(c.R);
                        w.Write(c.A);
                    }
                w.Write(new byte[maskStride * s]);
                w.Flush();
                return ms.ToArray();
            }
        }
    }
}
