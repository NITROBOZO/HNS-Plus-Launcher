using System.IO;

namespace WheelWizard.HnsPlus;

// The console's texture formats that character models use, as RGBA bytes.
static class GxTexture
{
    const int Rgb565 = 4,
        Rgb5A3 = 5,
        Rgba32 = 6,
        Cmpr = 14;

    public static bool Known(int format) => format is Rgb565 or Rgb5A3 or Rgba32 or Cmpr;

    static (int Red, int Green, int Blue) From565(int c) => ((c >> 11) * 255 / 31, (c >> 5 & 63) * 255 / 63, (c & 31) * 255 / 31);

    static int To565(int r, int g, int b) => (r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255;

    public static byte[] Decode(byte[] d, int at, int format, int width, int height)
    {
        var pixels = new byte[4 * width * height];
        void Set(int x, int y, int r, int g, int b, int a)
        {
            if (x >= width || y >= height)
                return;
            int i = 4 * (y * width + x);
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)r, (byte)g, (byte)b, (byte)a);
        }
        int size = format == Cmpr ? 8 : 4;
        for (int ty = 0; ty < height; ty += size)
        for (int tx = 0; tx < width; tx += size)
        {
            if (format == Cmpr)
            {
                for (int block = 0; block < 4; block++, at += 8)
                {
                    int one = d[at] << 8 | d[at + 1],
                        two = d[at + 2] << 8 | d[at + 3];
                    var colors = Palette(one, two);
                    for (int i = 0; i < 16; i++)
                    {
                        var c = colors[d[at + 4 + i / 4] >> (6 - 2 * (i % 4)) & 3];
                        Set(tx + block % 2 * 4 + i % 4, ty + block / 2 * 4 + i / 4, c.R, c.G, c.B, c.A);
                    }
                }
                continue;
            }
            for (int i = 0; i < 16; i++)
            {
                int x = tx + i % 4,
                    y = ty + i / 4;
                if (format == Rgba32)
                {
                    Set(x, y, d[at + 2 * i + 1], d[at + 32 + 2 * i], d[at + 33 + 2 * i], d[at + 2 * i]);
                    continue;
                }
                int c = d[at + 2 * i] << 8 | d[at + 2 * i + 1];
                if (format == Rgb565)
                {
                    var (r, g, b) = From565(c);
                    Set(x, y, r, g, b, 255);
                }
                else if (c >> 15 != 0)
                    Set(x, y, (c >> 10 & 31) * 255 / 31, (c >> 5 & 31) * 255 / 31, (c & 31) * 255 / 31, 255);
                else
                    Set(x, y, (c >> 8 & 15) * 17, (c >> 4 & 15) * 17, (c & 15) * 17, (c >> 12) * 255 / 7);
            }
            at += format == Rgba32 ? 64 : 32;
        }
        return pixels;
    }

    static (int R, int G, int B, int A)[] Palette(int one, int two)
    {
        var (r, g, b) = From565(one);
        var (s, h, c) = From565(two);
        return one > two
            ?
            [
                (r, g, b, 255),
                (s, h, c, 255),
                ((5 * r + 3 * s) / 8, (5 * g + 3 * h) / 8, (5 * b + 3 * c) / 8, 255),
                ((3 * r + 5 * s) / 8, (3 * g + 5 * h) / 8, (3 * b + 5 * c) / 8, 255),
            ]
            : [(r, g, b, 255), (s, h, c, 255), ((r + s) / 2, (g + h) / 2, (b + c) / 2, 255), ((r + s) / 2, (g + h) / 2, (b + c) / 2, 0)];
    }

    // The average of all pixels that fall on each new one.
    public static byte[] Resize(byte[] from, int width, int height, int w, int h)
    {
        var to = new byte[4 * w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            double x0 = (double)x * width / w,
                x1 = (double)(x + 1) * width / w,
                y0 = (double)y * height / h,
                y1 = (double)(y + 1) * height / h;
            double r = 0,
                g = 0,
                b = 0,
                a = 0,
                all = 0;
            for (int v = (int)y0; v < Math.Min(height, Math.Ceiling(y1)); v++)
            for (int u = (int)x0; u < Math.Min(width, Math.Ceiling(x1)); u++)
            {
                double part = (Math.Min(u + 1, x1) - Math.Max(u, x0)) * (Math.Min(v + 1, y1) - Math.Max(v, y0));
                int i = 4 * (v * width + u);
                double solid = part * from[i + 3];
                r += solid * from[i];
                g += solid * from[i + 1];
                b += solid * from[i + 2];
                a += solid;
                all += part;
            }
            int o = 4 * (y * w + x);
            if (a > 0)
                (to[o], to[o + 1], to[o + 2]) = ((byte)Math.Round(r / a), (byte)Math.Round(g / a), (byte)Math.Round(b / a));
            to[o + 3] = (byte)Math.Round(a / all);
        }
        return to;
    }

    public static byte[] Encode(int format, byte[] pixels, int width, int height)
    {
        var data = new List<byte>();
        int size = format == Cmpr ? 8 : 4;
        (int R, int G, int B, int A) At(int x, int y)
        {
            int i = 4 * (Math.Min(y, height - 1) * width + Math.Min(x, width - 1));
            return (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
        }
        void Half(int v)
        {
            data.Add((byte)(v >> 8));
            data.Add((byte)v);
        }
        for (int ty = 0; ty < height; ty += size)
        for (int tx = 0; tx < width; tx += size)
        {
            if (format == Cmpr)
            {
                for (int block = 0; block < 4; block++)
                    data.AddRange(
                        Block(Enumerable.Range(0, 16).Select(i => At(tx + block % 2 * 4 + i % 4, ty + block / 2 * 4 + i / 4)).ToArray())
                    );
                continue;
            }
            var tile = Enumerable.Range(0, 16).Select(i => At(tx + i % 4, ty + i / 4)).ToArray();
            if (format == Rgba32)
            {
                foreach (var (r, _, _, a) in tile)
                    Half(a << 8 | r);
                foreach (var (_, g, b, _) in tile)
                    Half(g << 8 | b);
                continue;
            }
            foreach (var (r, g, b, a) in tile)
                if (format == Rgb565)
                    Half(To565(r, g, b));
                else if (a >= 224)
                    Half(0x8000 | (r * 31 + 127) / 255 << 10 | (g * 31 + 127) / 255 << 5 | (b * 31 + 127) / 255);
                else
                    Half((a * 7 + 127) / 255 << 12 | (r * 15 + 127) / 255 << 8 | (g * 15 + 127) / 255 << 4 | (b * 15 + 127) / 255);
        }
        if (!Known(format))
            throw new InvalidDataException("Unknown texture format.");
        return data.ToArray();
    }

    // Two colours for 16 pixels. The two farthest along the direction in which they differ
    // most, then the best pair for the choice each pixel made.
    static byte[] Block((int R, int G, int B, int A)[] p)
    {
        bool holes = p.Any(c => c.A < 128);
        var solid = p.Where(c => c.A >= 128).Select(c => new double[] { c.R, c.G, c.B }).ToArray();
        if (solid.Length == 0)
            return [0, 0, 0, 0, 255, 255, 255, 255];
        double[] middle = [solid.Average(c => c[0]), solid.Average(c => c[1]), solid.Average(c => c[2])];
        double[] axis = [.3, .6, .1];
        for (int turn = 0; turn < 8; turn++)
        {
            double[] next = [0, 0, 0];
            foreach (var c in solid)
            {
                double along = Enumerable.Range(0, 3).Sum(k => (c[k] - middle[k]) * axis[k]);
                for (int k = 0; k < 3; k++)
                    next[k] += along * (c[k] - middle[k]);
            }
            double length = Math.Sqrt(next.Sum(x => x * x));
            if (length < 1e-6)
                break;
            axis = next.Select(x => x / length).ToArray();
        }
        double Along(double[] c) => c[0] * axis[0] + c[1] * axis[1] + c[2] * axis[2];
        double[] high = solid.MaxBy(Along)!,
            low = solid.MinBy(Along)!;
        byte[]? best = null;
        double least = double.MaxValue;
        for (int turn = 0; turn < 3; turn++)
        {
            int Color(double[] c) =>
                To565(
                    (int)Math.Clamp(Math.Round(c[0]), 0, 255),
                    (int)Math.Clamp(Math.Round(c[1]), 0, 255),
                    (int)Math.Clamp(Math.Round(c[2]), 0, 255)
                );
            int one = Color(high),
                two = Color(low);
            // The order says whether there is a transparent colour.
            if (holes ? one > two : one < two)
            {
                (one, two) = (two, one);
                (high, low) = (low, high);
            }
            var colors = Palette(one, two);
            var block = new byte[8];
            (block[0], block[1], block[2], block[3]) = ((byte)(one >> 8), (byte)one, (byte)(two >> 8), (byte)two);
            double error = 0,
                aa = 0,
                ab = 0,
                bb = 0;
            double[] ax = [0, 0, 0],
                bx = [0, 0, 0];
            for (int i = 0; i < 16; i++)
            {
                int pick = 3;
                if (p[i].A >= 128)
                {
                    double near = double.MaxValue;
                    for (int k = 0; k < 4; k++)
                    {
                        if (colors[k].A == 0)
                            continue;
                        double r = colors[k].R - p[i].R,
                            g = colors[k].G - p[i].G,
                            b = colors[k].B - p[i].B,
                            far = r * r * 2 + g * g * 4 + b * b;
                        if (far < near)
                            (near, pick) = (far, k);
                    }
                    error += near;
                    double share =
                        pick == 0 ? 1
                        : pick == 1 ? 0
                        : one <= two ? .5
                        : pick == 2 ? .625
                        : .375;
                    aa += share * share;
                    ab += share * (1 - share);
                    bb += (1 - share) * (1 - share);
                    int[] c = [p[i].R, p[i].G, p[i].B];
                    for (int k = 0; k < 3; k++)
                    {
                        ax[k] += share * c[k];
                        bx[k] += (1 - share) * c[k];
                    }
                }
                block[4 + i / 4] |= (byte)(pick << (6 - 2 * (i % 4)));
            }
            if (error < least)
                (least, best) = (error, block);
            double det = aa * bb - ab * ab;
            if (Math.Abs(det) < 1e-6)
                break;
            high = Enumerable.Range(0, 3).Select(k => (ax[k] * bb - bx[k] * ab) / det).ToArray();
            low = Enumerable.Range(0, 3).Select(k => (bx[k] * aa - ax[k] * ab) / det).ToArray();
        }
        return best!;
    }
}
