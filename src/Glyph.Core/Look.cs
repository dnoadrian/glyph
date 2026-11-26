// CPU replica of what the wallpaper shader puts on screen, used for the terminal preview:
// each cell's light = glyph coverage x colour + soft underlay + two glow layers, optional
// colour tint, then the whole screen is scaled down into a small RGB image.
namespace Glyph.Core;

public static class Look
{
    // average ink coverage of a Consolas glyph per brightness bin (regular weight)
    static readonly float[] cover = { 0.06f, 0.11f, 0.17f, 0.21f, 0.29f, 0.39f, 0.45f };

    public static bool ParseHex(string hex, out float r, out float g, out float b)
    {
        r = g = b = 0;
        if (!Settings.IsHex(hex ?? "")) return false;
        int v = Convert.ToInt32(hex[1..], 16);
        r = ((v >> 16) & 255) / 255f; g = ((v >> 8) & 255) / 255f; b = (v & 255) / 255f;
        return true;
    }

    // Same mapping as the shader: keep the brightness, take the hue from the chosen colour.
    public static void Tint(ref float r, ref float g, ref float b, float tr, float tg, float tb)
    {
        float l = Math.Clamp((0.2126f * r + 0.7152f * g + 0.0722f * b) * 1.25f, 0f, 1.2f);
        if (l < 0.55f) { float t = l / 0.55f; r = tr * t; g = tg * t; b = tb * t; }
        else { float t = Math.Min(1f, (l - 0.55f) / 0.6f); r = tr + (1 - tr) * t; g = tg + (1 - tg) * t; b = tb + (1 - tb) * t; }
    }

    // Light of every cell as the wallpaper shows it (cols*rows*3 floats, 0..~1.5).
    public static float[] Cells(byte[] frame, int cols, int rows, string tintHex, float[] buf = null, float[] glyphCover = null)
    {
        int n = cols * rows;
        var col = new float[n * 3];
        bool tint = ParseHex(tintHex, out float tr, out float tg, out float tb);
        var light = buf != null && buf.Length == n * 3 ? buf : new float[n * 3];
        for (int i = 0; i < n; i++)
        {
            float r = frame[i * 4] / 255f, g = frame[i * 4 + 1] / 255f, b = frame[i * 4 + 2] / 255f;
            if (tint) Tint(ref r, ref g, ref b, tr, tg, tb);
            col[i * 3] = r; col[i * 3 + 1] = g; col[i * 3 + 2] = b;
            byte gl = frame[i * 4 + 3];
            float ink = 0;
            if (gl != Glyphs.Empty)
            {
                if (glyphCover != null) ink = glyphCover[gl];
                else ink = cover[Math.Max(0, Glyphs.BinOfChar[gl & 127])] * ((gl & 128) != 0 ? 1.15f : 1f);
            }
            light[i * 3] = r * (ink + 0.40f); light[i * 3 + 1] = g * (ink + 0.40f); light[i * 3 + 2] = b * (ink + 0.40f);
        }
        // glow: a near and a wide blur of the cell colours
        var near = Blur(col, cols, rows, 2, 1);
        var wide = Blur(col, cols, rows, 8, 5);
        // + the CRT scanlines darken every third pixel row by 18% (0.94 on average)
        for (int i = 0; i < n * 3; i++) light[i] = (light[i] + near[i] * 0.30f + wide[i] * 0.17f) * 0.94f;
        return light;
    }

    static float[] Blur(float[] src, int w, int h, int rx, int ry)
    {
        var a = (float[])src.Clone(); var t = new float[a.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            for (int y = 0; y < h; y++)
                for (int c = 0; c < 3; c++)
                {
                    float s = 0; int cnt = 0;
                    for (int x = -rx; x <= rx; x++) if (x >= 0 && x < w) { s += a[(y * w + x) * 3 + c]; cnt++; }
                    for (int x = 0; x < w; x++)
                    {
                        t[(y * w + x) * 3 + c] = s / (2 * rx + 1);
                        int xo = x - rx, xi = x + rx + 1;
                        if (xo >= 0) s -= a[(y * w + xo) * 3 + c];
                        if (xi < w) s += a[(y * w + xi) * 3 + c];
                    }
                }
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 3; c++)
                {
                    float s = 0;
                    for (int y = -ry; y <= ry; y++) if (y >= 0 && y < h) s += t[(y * w + x) * 3 + c];
                    for (int y = 0; y < h; y++)
                    {
                        a[(y * w + x) * 3 + c] = s / (2 * ry + 1);
                        int yo = y - ry, yi = y + ry + 1;
                        if (yo >= 0) s -= t[(yo * w + x) * 3 + c];
                        if (yi < h) s += t[(yi * w + x) * 3 + c];
                    }
                }
        }
        return a;
    }

    // Scales the whole screen (cols x rows cells of 9x16 px) into a pw x ph pixel image
    // (square pixels), letterboxed in black. out = 0xRRGGBB per pixel.
    public static void Image(float[] light, int cols, int rows, int pw, int ph, int[] outRgb)
    {
        double srcW = cols * (double)Grid.CellW, srcH = rows * (double)Grid.CellH;
        double s = Math.Max(srcW / pw, srcH / ph);                 // source px per preview px
        double ox = (srcW - pw * s) / 2, oy = (srcH - ph * s) / 2;
        for (int py = 0; py < ph; py++)
            for (int px = 0; px < pw; px++)
            {
                double x0 = ox + px * s, y0 = oy + py * s, x1 = x0 + s, y1 = y0 + s;
                int c0 = Math.Max(0, (int)(x0 / Grid.CellW)), c1 = Math.Min(cols - 1, (int)((x1 - 0.001) / Grid.CellW));
                int r0 = Math.Max(0, (int)(y0 / Grid.CellH)), r1 = Math.Min(rows - 1, (int)((y1 - 0.001) / Grid.CellH));
                float R = 0, G = 0, B = 0; int n = 0;
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++) { int i = (r * cols + c) * 3; R += light[i]; G += light[i + 1]; B += light[i + 2]; n++; }
                if (n == 0) { outRgb[py * pw + px] = 0; continue; }
                int ri = (int)Math.Clamp(R / n * 255, 0, 255), gi = (int)Math.Clamp(G / n * 255, 0, 255), bi = (int)Math.Clamp(B / n * 255, 0, 255);
                outRgb[py * pw + px] = (ri << 16) | (gi << 8) | bi;
            }
    }
}
