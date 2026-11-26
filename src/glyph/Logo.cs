// The glyph logo for the terminal header.
//
// Icon: the halftone planet of tools/make-icon.ps1 (a sphere of round dots, big and white on the
// lit side, tiny and dark on the night side, with a tilted equator band left out), rasterised
// here in software and sent as a sixel image, so it stays crisp at a few cells in size.
// Windows Terminal maps sixel pixels onto a 10 x 20 pixel virtual cell.
//
using System.Text;

namespace Glyph.Tui;

static class Logo
{
    // ---------- icon ----------
    public const int IconCols = 4, IconRows = 3;      // 40 x 60 sixel pixels; the 38 px planet is centred on the middle row

    static double[] Nrm(double x, double y, double z) { double l = Math.Sqrt(x * x + y * y + z * z); return new[] { x / l, y / l, z / l }; }
    static readonly double[] light = Nrm(-0.62, -0.58, 0.53), axis = Nrm(0.30, -0.92, 0.26);

    // brightness 0..1 at unit-disc position, -1 where there is no dot
    static double At(double dx, double dy)
    {
        double d2 = dx * dx + dy * dy;
        if (d2 > 1) return -1;
        double nz = Math.Sqrt(1 - d2);
        if (Math.Abs(dx * axis[0] + dy * axis[1] + nz * axis[2]) < 0.075) return -1;
        double t = Math.Clamp((dx * light[0] + dy * light[1] + nz * light[2] + 0.15) / 1.15, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // grey (0..255) per pixel, -1 = transparent
    static int[] Raster(int w, int h, int size, int dots, int bg)
    {
        var px = new int[w * h];
        double pitch = (double)size / dots, ox = (w - size) / 2.0, oy = (h - size) / 2.0;
        const int S = 4;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double cov = 0, grey = 0;
                for (int sj = 0; sj < S; sj++)
                    for (int si = 0; si < S; si++)
                    {
                        double u = x + (si + 0.5) / S - ox, v = y + (sj + 0.5) / S - oy;
                        int i = (int)Math.Floor(u / pitch), j = (int)Math.Floor(v / pitch);
                        if (i < 0 || j < 0 || i >= dots || j >= dots) continue;
                        double cx = (i + 0.5) * pitch, cy = (j + 0.5) * pitch;
                        double b = At(((i + 0.5) / dots * 2 - 1) * 1.04, ((j + 0.5) / dots * 2 - 1) * 1.04);
                        if (b < 0) continue;
                        double r = pitch * (0.13 + 0.34 * Math.Sqrt(b));
                        if ((u - cx) * (u - cx) + (v - cy) * (v - cy) > r * r) continue;
                        cov += 1.0 / (S * S); grey += (58 + 196 * b) / (S * S);
                    }
                px[y * w + x] = cov < 0.06 ? -1 : Math.Clamp((int)Math.Round(bg * (1 - cov) + grey), 0, 255);
            }
        return px;
    }

    // the icon as a sixel string (DCS ... ST), to be written with the cursor at its top-left cell
    public static string IconSixel(int bg)
    {
        int w = IconCols * 10, h = IconRows * 20;
        var px = Raster(w, h, 38, 10, bg & 255);   // bg is 0xRRGGBB grey; use one channel
        const int levels = 32;
        var sb = new StringBuilder(4096);
        sb.Append("\x1bP0;1;0q\"1;1;").Append(w).Append(';').Append(h);
        var used = new bool[levels];
        foreach (var g in px) if (g >= 0) used[g * (levels - 1) / 255] = true;
        for (int n = 0; n < levels; n++)
            if (used[n]) { int p = n * 100 / (levels - 1); sb.Append('#').Append(n).Append(";2;").Append(p).Append(';').Append(p).Append(';').Append(p); }
        for (int band = 0; band < h; band += 6)
        {
            bool first = true;
            for (int n = 0; n < levels; n++)
            {
                if (!used[n]) continue;
                var row = new char[w]; bool any = false;
                for (int x = 0; x < w; x++)
                {
                    int bits = 0;
                    for (int k = 0; k < 6 && band + k < h; k++)
                    {
                        int g = px[(band + k) * w + x];
                        if (g >= 0 && g * (levels - 1) / 255 == n) bits |= 1 << k;
                    }
                    row[x] = (char)(63 + bits); any |= bits != 0;
                }
                if (!any) continue;
                if (!first) sb.Append('$');
                first = false;
                sb.Append('#').Append(n);
                for (int x = 0; x < w;)                // run-length encode
                {
                    int e = x; while (e < w && row[e] == row[x]) e++;
                    if (e - x > 3) sb.Append('!').Append(e - x).Append(row[x]); else sb.Append(row[x], e - x);
                    x = e;
                }
            }
            sb.Append('-');
        }
        sb.Append("\x1b\\");
        return sb.ToString();
    }

}
