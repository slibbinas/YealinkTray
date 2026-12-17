// Dėklo piktogramos iš kaukių: Yealink ausinė (žalia - viskas per ją, geltona - dalinai), laptopas - be Yealink.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace YealinkTray
{
    enum Glyph { Headset, Computer }

    static class Icons
    {
        public static readonly Color HeadsetColor = Color.FromArgb(0x2E, 0xCC, 0x71);
        public static readonly Color MixedColor = Color.FromArgb(0xF5, 0xC5, 0x18);
        public static readonly Color ComputerColor = Color.FromArgb(0x4F, 0xA3, 0xF7);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        static readonly Dictionary<Glyph, Bitmap> masks = new Dictionary<Glyph, Bitmap>();

        // Kaukė - balta su alfa (res\*.png, nupiešta Gemini), įdėta į exe kaip resursas.
        static Bitmap Mask(Glyph glyph)
        {
            Bitmap m;
            if (masks.TryGetValue(glyph, out m)) return m;
            string name = glyph == Glyph.Headset ? "headset.png" : "laptop.png";
            using (var s = typeof(Icons).Assembly.GetManifestResourceStream(name))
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

        // Icon.FromHandle neperima rankenos: ją sunaikina Release.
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

        // Programos ir nuorodos piktograma: ICO su BMP įrašais mažiems dydžiams ir PNG - 256 px.
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
            var images = new List<byte[]>();
            foreach (int s in sizes)
                using (var bmp = Draw(Glyph.Headset, HeadsetColor, s))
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

        // ICO BMP įrašas: BITMAPINFOHEADER (dvigubas aukštis), BGRA eilutės iš apačios, tuščia AND kaukė.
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
