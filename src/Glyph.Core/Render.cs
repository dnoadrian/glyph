// Rasterises a built flower into the character grid: z-buffer at 4x4 samples per cell,
// screen-space occlusion between petals, glowing front edges, tone curve, palette, glyph.
namespace Glyph.Core;

public static class Glyphs
{
    // Brightness bins, dark -> bright. A cell picks one character from its bin by a fixed
    // per-cell hash, so characters only change when the light on that spot changes.
    public static readonly string[] Bins = { ".`',", ":;-~", "=+*^", "!?/|\\<>", "[]{}()%", "#&$80", "@#&%" };
    public static readonly string Chars;          // every distinct character, atlas order
    public static readonly int[] BinOfChar;
    static Glyphs()
    {
        var list = new List<char>();
        foreach (var b in Bins) foreach (var c in b) if (!list.Contains(c)) list.Add(c);
        Chars = new string(list.ToArray());
        BinOfChar = new int[Chars.Length];
        for (int i = 0; i < Chars.Length; i++)
        {
            BinOfChar[i] = -1;
            for (int b = 0; b < Bins.Length; b++) if (Bins[b].IndexOf(Chars[i]) >= 0) { BinOfChar[i] = b; break; }
        }
    }
    public static int Index(char c) => Chars.IndexOf(c);
    public const byte Empty = 255;

    // Glyph code for a cell of brightness v (same rule as the flower renderer).
    public static byte Code(int c, int r, double v)
    {
        if (v < 0.05) return Empty;
        int bin = (int)(Math.Min(0.999, v / 1.05) * Bins.Length);
        string set = Bins[bin];
        char chr = set[(int)(Scene.Hash(c * 7 + 3, r * 13 + 1) * set.Length)];
        return (byte)(Index(chr) | (bin >= 4 ? 128 : 0));
    }
}

// Framing and exposure, fixed from the first frame so the flower never jumps or pulses.
public sealed class FrameSetup
{
    public int Cols, Rows, SS = 4;
    public double Cw = 14, Ch = 24;
    public double Scale, Ocx, Ocy, Expo;
}

public sealed partial class Scene
{
    void Build()
    {
        VX.Clear(); VY.Clear(); VZ.Clear(); VL.Clear(); VM.Clear(); VK.Clear(); VK2.Clear(); VS.Clear(); TRI.Clear();
        surfId = 0;
        rotZ = Flower switch { "rose" => 0.4, "poppy" => 0.25, "daffodil" => 0.35, _ => 0.15 };
        legacy = Flower == "poppy";
        elev = Rad(56);
        Vd = new[] { 0.0, -Math.Cos(elev), Math.Sin(elev) };
        // light from the upper left and slightly from behind, so the front petals at the
        // bottom are not blown out (the poppy keeps the earlier front light the user picked)
        Ld = legacy ? Norm(new[] { -0.5, -0.45, 0.75 }) : Norm(new[] { -0.55, 0.12, 0.80 });
        wind.Head(out headAx, out headAy, out headAz);
        BuildFlower();
    }

    public static FrameSetup Setup(string flower, int cols, int rows)
    {
        var s = new FrameSetup { Cols = cols, Rows = rows };
        var sc = new Scene(flower, new Wind { T = 0 });
        sc.Build();
        double se = Math.Sin(sc.elev), ce = Math.Cos(sc.elev);
        double minx = 1e9, maxx = -1e9, miny = 1e9, maxy = -1e9;
        for (int i = 0; i < sc.VX.Count; i++)
        {
            double x = sc.VX[i], y = sc.VY[i] * se + sc.VZ[i] * ce;
            minx = Math.Min(minx, x); maxx = Math.Max(maxx, x); miny = Math.Min(miny, y); maxy = Math.Max(maxy, y);
        }
        double W = cols * s.Cw, H = rows * s.Ch;
        // about a third of the screen height, centred on pure black
        s.Scale = Math.Min(0.40 * H / (maxy - miny), 0.32 * W / (maxx - minx));
        s.Ocx = (minx + maxx) / 2; s.Ocy = (miny + maxy) / 2;
        s.Expo = 0;
        sc.Rasterize(s, out _, out double expo);
        s.Expo = expo;
        return s;
    }

    public CellFrame RenderFrame(FrameSetup s)
    {
        Build();
        return Rasterize(s, out _, out _);
    }

    CellFrame Rasterize(FrameSetup s, out double[] cellLum, out double expoOut)
    {
        int cols = s.Cols, rows = s.Rows, SS = s.SS;
        int bw = cols * SS, bh = rows * SS;
        double W = cols * s.Cw, H = rows * s.Ch;
        double se = Math.Sin(elev), ce = Math.Cos(elev);
        int nv = VX.Count;
        var sx = new double[nv]; var sy = new double[nv]; var sd = new double[nv];
        for (int i = 0; i < nv; i++)
        {
            double x = VX[i], y = VY[i] * se + VZ[i] * ce;
            sd[i] = VY[i] * ce - VZ[i] * se;
            double px = W / 2.0 + (x - s.Ocx) * s.Scale;
            double py = H / 2.0 - (y - s.Ocy) * s.Scale;
            sx[i] = px / s.Cw * SS; sy[i] = py / s.Ch * SS;
        }

        int nb = bw * bh;
        var zb = new double[nb]; var lb = new double[nb]; var mb = new double[nb];
        var kb = new int[nb]; var kb2 = new int[nb]; var sb = new int[nb];
        Array.Fill(zb, 1e9); Array.Fill(kb, -1);
        for (int t = 0; t < TRI.Count; t += 3)
        {
            int a = TRI[t], b = TRI[t + 1], c = TRI[t + 2];
            double ax = sx[a], ay = sy[a], bx = sx[b], by = sy[b], cx = sx[c], cy = sy[c];
            double area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (Math.Abs(area) < 1e-12) continue;
            int x0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))));
            int x1 = Math.Min(bw - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
            int y0 = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy))));
            int y1 = Math.Min(bh - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
            double inv = 1.0 / area;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    double w0 = ((bx - px) * (cy - py) - (by - py) * (cx - px)) * inv;
                    double w1 = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) * inv;
                    double w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    double d = w0 * sd[a] + w1 * sd[b] + w2 * sd[c];
                    int idx = y * bw + x;
                    if (d < zb[idx])
                    {
                        zb[idx] = d;
                        lb[idx] = w0 * VL[a] + w1 * VL[b] + w2 * VL[c];
                        mb[idx] = w0 * VM[a] + w1 * VM[b] + w2 * VM[c];
                        kb[idx] = VK[a]; kb2[idx] = VK2[a]; sb[idx] = VS[a];
                    }
                }
        }

        // occlusion between petals + glowing front edges
        {
            var lb2 = new double[nb];
            const int NS = 24;
            var sox = new int[NS]; var soy = new int[NS];
            for (int k = 0; k < NS; k++)
            {
                double ang = k * 2.39996, rad = 2 + 9 * Math.Sqrt((k + 0.5) / NS);
                sox[k] = (int)Math.Round(Math.Cos(ang) * rad * 1.7);
                soy[k] = (int)Math.Round(Math.Sin(ang) * rad);
            }
            int[] ex = { 2, -2, 0, 0, 2, -2, 2, -2 }, ey = { 0, 0, 1, -1, 1, 1, -1, -1 };
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                {
                    int idx = y * bw + x;
                    if (kb[idx] < 0) continue;
                    double d = zb[idx];
                    int occ = 0, cnt = 0;
                    for (int k = 0; k < NS; k++)
                    {
                        int x2 = x + sox[k], y2 = y + soy[k];
                        if (x2 < 0 || y2 < 0 || x2 >= bw || y2 >= bh) continue;
                        int j = y2 * bw + x2;
                        cnt++;
                        if (kb[j] >= 0 && (legacy || sb[j] != sb[idx]) && zb[j] < d - 0.02 && zb[j] > d - 0.6) occ++;
                    }
                    // glowing silhouette edge, strongest where the light comes from (top/left),
                    // faint along the bottom/right so the lower rim does not flare
                    double edge = 0;
                    for (int k = 0; k < ex.Length; k++)
                    {
                        int x2 = x + ex[k], y2 = y + ey[k];
                        bool open = x2 < 0 || y2 < 0 || x2 >= bw || y2 >= bh;
                        if (!open) { int j = y2 * bw + x2; open = kb[j] < 0 || zb[j] > d + 0.05; }
                        if (!open) continue;
                        double wgt = legacy ? 1 : Math.Clamp(0.62 - 0.30 * ex[k] / 2.0 - 0.45 * ey[k], 0.25, 1.0);
                        edge = Math.Max(edge, wgt);
                    }
                    double o = cnt > 0 ? occ / (double)cnt : 0;
                    lb2[idx] = lb[idx] * (1 - 0.9 * Math.Min(1, o * 2.2)) + (legacy ? 0.35 : 0.30) * edge;
                }
            lb = lb2;
        }

        // per cell
        int nc = cols * rows;
        var cv = new double[nc]; var cm = new double[nc]; var ck = new int[nc]; var ck2 = new int[nc];
        var vals = new List<double>(nc);
        int mid = SS / 2;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                double sum = 0, msum = 0; int k = -1, k2 = -1, cnt = 0;
                for (int yy = 0; yy < SS; yy++)
                    for (int xx = 0; xx < SS; xx++)
                    {
                        int idx = (r * SS + yy) * bw + c * SS + xx;
                        if (kb[idx] < 0) continue;
                        sum += lb[idx]; msum += mb[idx]; cnt++;
                        if (k < 0 || (yy == mid && xx == mid)) { k = kb[idx]; k2 = kb2[idx]; }
                    }
                int i = r * cols + c;
                cv[i] = sum / (SS * SS); cm[i] = cnt > 0 ? msum / cnt : 0;
                ck[i] = k; ck2[i] = k2;
                if (k >= 0) vals.Add(cv[i]);
            }
        cellLum = cv;
        expoOut = 1;
        if (vals.Count > 0)
        {
            vals.Sort();
            expoOut = 1.0 / Math.Max(1e-6, vals[(int)(vals.Count * (legacy ? 0.90 : 0.97))]);
        }
        double expo = s.Expo > 0 ? s.Expo : expoOut;

        var pal = Palette(Flower);
        var data = new byte[nc * 4];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int i = r * cols + c;
                if (ck[i] < 0) { data[i * 4 + 3] = Glyphs.Empty; continue; }
                double t = cv[i] * expo;
                double v = legacy ? t : Math.Min(1.15, Math.Pow(t, 1.5) * 1.1);
                MixRGB(pal, ck[i], ck2[i], cm[i], v, out byte R, out byte G, out byte B);
                data[i * 4] = R; data[i * 4 + 1] = G; data[i * 4 + 2] = B;
                double vj = v * (0.94 + 0.12 * Hash(c, r * 31 + 7));
                if (vj < 0.05) { data[i * 4 + 3] = Glyphs.Empty; continue; }
                int bin = (int)(Math.Min(0.999, vj / 1.05) * Glyphs.Bins.Length);
                string set = Glyphs.Bins[bin];
                char chr = set[(int)(Hash(c * 7 + 3, r * 13 + 1) * set.Length)];
                int code = Glyphs.Index(chr) | (bin >= 4 ? 128 : 0);
                data[i * 4 + 3] = (byte)code;
            }
        return new CellFrame { Data = data, Cols = cols, Rows = rows };
    }

    static void MixRGB(double[][][] pal, int k, int k2, double m, double s, out byte R, out byte G, out byte B)
    {
        Span<double> a = stackalloc double[3], b = stackalloc double[3];
        Shade(pal[k], s, a); Shade(pal[k2], s, b);
        R = (byte)(255 * Math.Clamp(a[0] + (b[0] - a[0]) * m, 0, 1));
        G = (byte)(255 * Math.Clamp(a[1] + (b[1] - a[1]) * m, 0, 1));
        B = (byte)(255 * Math.Clamp(a[2] + (b[2] - a[2]) * m, 0, 1));
    }
    static void Shade(double[][] p, double s, Span<double> o)
    {
        double[] a, b; double t;
        if (s < 0.55) { a = p[0]; b = p[1]; t = s / 0.55; }
        else { a = p[1]; b = p[2]; t = Math.Min(1, (s - 0.55) / 0.5); }
        for (int i = 0; i < 3; i++) o[i] = a[i] + (b[i] - a[i]) * t;
    }
}
