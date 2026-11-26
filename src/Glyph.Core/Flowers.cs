// The four flower models and their colours.
namespace Glyph.Core;

public static class FlowerInfo
{
    public static readonly string[] Ids = { "rose", "poppy", "daffodil", "hibiscus" };
    public static string Name(string id) => id switch
    {
        "rose" => "Rose",
        "poppy" => "Poppy",
        "daffodil" => "Daffodil",
        "hibiscus" => "Hibiscus",
        _ => id
    };
    public static string Latin(string id) => id switch
    {
        "rose" => "rosa · pink",
        "poppy" => "papaver rhoeas · rot",
        "daffodil" => "narcissus · gelb",
        "hibiscus" => "hibiscus · blau",
        _ => ""
    };
    // Accent colour used for the flower in the UI.
    public static (byte r, byte g, byte b) Accent(string id) => id switch
    {
        "rose" => (240, 110, 170),
        "poppy" => (240, 60, 40),
        "daffodil" => (250, 210, 60),
        "hibiscus" => (90, 140, 255),
        _ => (250, 178, 131)
    };
}

public sealed partial class Scene
{
    void BuildFlower()
    {
        switch (Flower)
        {
            case "rose": BuildRose(); break;
            case "poppy": BuildPoppy(); break;
            case "daffodil": BuildDaffodil(); break;
            default: BuildHibiscus(); break;
        }
    }

    // ---------- ROSE (pink) ----------
    // Tight spiral bud, looser cupped petals around it, outer petals with rolled-back margins
    // and uneven lengths. Wind: the bud barely moves, the outer petals sway the most.
    void BuildRose()
    {
        int K = 10;
        for (int k = 0; k < K; k++)
        {
            double f = k / (K - 1.0);
            int n = 3 + (int)(k * 0.8);
            for (int i = 0; i < n; i++)
            {
                double ff = f; int seed = k * 31 + i;
                double phi = i * 2 * Math.PI / n + k * 2.39996 + 0.35 * Hash(seed, 1);
                double jitter = 0.85 + 0.30 * Hash(seed, 2) * f;
                var s = WindPetal(phi, 0.012 + 0.10 * f, -0.03 * f,
                    (0.34 + 0.52 * f) * jitter,
                    (0.19 + 0.30 * f) * (0.9 + 0.2 * Hash(seed, 3)),
                    Rad(3 + 40 * Math.Pow(f, 1.5)), Rad(10 + 72 * Math.Pow(f, 1.3) + 22 * Hash(seed, 4) * f),
                    Rad(50 * f * f), 0.95 - 0.5 * f, 0, seed, 0.06 * f, 0.55 * Math.Pow(f, 1.5),
                    0.11 * Math.Pow(f, 1.6));
                AddSurface(s, 36, 24, (u, v, nn) =>
                {
                    double l = Light(nn, true);
                    l *= 0.25 + 0.75 * Sm(0.0, 0.85, u) * (0.55 + 0.45 * ff);
                    l *= 0.92 + 0.08 * Math.Cos(v * Math.PI * 7 + seed);
                    l += 0.30 * Sm(0.86, 1.0, Math.Max(Math.Abs(v), u)) * (0.4 + 0.6 * Sm(0.3, 0.9, u));
                    return l;
                }, 0, 1, (u, v) => Sm(0.65, 1.0, Math.Max(Math.Abs(v), u)) * (0.35 + 0.55 * ff));
            }
        }
    }

    // ---------- POPPY (red) — the version the user picked ----------
    // Four cupped, crinkled, papery petals: they flutter the most of all four flowers.
    void BuildPoppy()
    {
        for (int k = 0; k < 2; k++)
            for (int i = 0; i < 2; i++)
            {
                int seed = k * 7 + i; int kk = k;
                double phi = (k == 0 ? 0 : Math.PI / 2) + i * Math.PI + 0.15 * Hash(seed, 1);
                var s = WindPetal(phi, 0.06, -0.02 * k,
                    0.78 + 0.08 * k, 0.62 + 0.06 * k,
                    Rad(22 + 14 * k), Rad(72 + 18 * k), Rad(12), 0.45, 0, seed, 0.09, 0,
                    0.15 + 0.03 * k);
                AddSurface(s, 48, 40, (u, v, nn) =>
                {
                    double l = Light(nn, true);
                    l *= 1 + 0.12 * Math.Cos(v * 26 + u * 9 + seed);
                    l *= 0.15 + 0.85 * Sm(0.08, 0.32, u);
                    l += 0.25 * Sm(0.88, 1.0, Math.Max(Math.Abs(v), u)) * Sm(0.4, 0.9, u);
                    if (kk == 1) l *= 0.85;
                    return l;
                }, 0);
            }
        AddSurface(Disc(0.10, 0.21, (r, th) => 0.10 - 0.25 * (r - 0.10) + 0.012 * Math.Sin(th * 60)), 14, 240, (u, v, nn) =>
        {
            double h = Hash((int)((v + 1) * 120), (int)(u * 14));
            return Light(nn, false) * (0.12 + 0.55 * h * h * h);
        }, 1);
        AddSurface(Disc(0.0, 0.10, (r, th) => 0.10 + 0.05 * Math.Sqrt(Math.Max(0, 1 - (r / 0.10) * (r / 0.10)))), 16, 120, (u, v, nn) =>
        {
            double ray = Math.Pow(Math.Abs(Math.Cos(Math.PI * (v + 1) * 4)), 10);
            return Light(nn, false) * (0.45 + 0.6 * ray * Sm(0.1, 0.6, u));
        }, 1);
    }

    // ---------- DAFFODIL (yellow) ----------
    // Six pointed tepals in two whorls and an orange trumpet; the trumpet only moves with the
    // head, the tepals bend and flutter around it.
    void BuildDaffodil()
    {
        for (int w = 1; w >= 0; w--)
            for (int i = 0; i < 3; i++)
            {
                int seed = 600 + w * 10 + i; int ww = w;
                double phi = i * 2 * Math.PI / 3 + (w == 0 ? Math.PI / 3 : 0) + 0.10 * (Hash(seed, 1) - 0.5);
                var s = WindPetal(phi, 0.09, -0.012 * w,
                    0.64 + 0.04 * w + 0.06 * (Hash(seed, 2) - 0.5), 0.21 + 0.02 * w,
                    Rad(64 + 6 * w), Rad(90 + 6 * w + 10 * (Hash(seed, 3) - 0.5)), Rad(-6), 0.28, 4, seed, 0.035, 0,
                    0.09 + 0.02 * w);
                AddSurface(s, 44, 26, (u, v, nn) =>
                {
                    double l = Light(nn, true);
                    l *= 0.55 + 0.45 * Sm(0.0, 0.45, u);
                    l *= 0.90 + 0.10 * Math.Cos(v * Math.PI * 6);
                    l += 0.10 * Math.Exp(-v * v * 40) * u;
                    l += 0.20 * Sm(0.85, 1.0, Math.Abs(v)) * Sm(0.2, 0.8, u);
                    if (ww == 1) l *= 0.85;
                    return l;
                }, 0);
            }
        // the frilly rim of the trumpet ripples a little in the wind
        double rip = (wind.Gust(0.2) - 0.3) * 0.010 * wind.Strength;
        double ripPh = 2 * Math.PI * wind.T / wind.Loop * 3;
        AddSurface((u, v) =>
        {
            double th = Math.PI * (v + 1), fl = Sm(0.68, 1.0, u);
            double r = 0.11 + 0.07 * u + 0.10 * fl + 0.022 * Math.Sin(th * 12) * fl + rip * Math.Sin(th * 6 + ripPh) * fl;
            double z = 0.02 + 0.44 * u - 0.03 * fl * fl + 0.02 * Math.Sin(th * 12 + 0.8) * fl;
            return new[] { r * Math.Cos(th), r * Math.Sin(th), z };
        }, 48, 192, (u, v, nn) =>
        {
            double th = Math.PI * (v + 1);
            double l = Light(nn, true) * (0.65 + 0.35 * Sm(0.0, 0.6, u));
            l *= 0.86 + 0.14 * Math.Cos(th * 12);
            l += 0.55 * Sm(0.88, 1.0, u);
            return l;
        }, 1);
        AddSurface(Disc(0.0, 0.11, (r, th) => 0.02 + 0.06 * (1 - r / 0.11)), 10, 96, (u, v, nn) =>
        {
            double h = Hash((int)((v + 1) * 6), 3);
            return Light(nn, false) * (0.45 + 0.6 * h * Sm(0.2, 0.7, 1 - u));
        }, 1);
    }

    // ---------- HIBISCUS (blue, Hibiscus syriacus 'Blue Bird') ----------
    // Five broad overlapping petals with a deep indigo eye, and the cream staminal column
    // that leans and bobs a little on its own.
    void BuildHibiscus()
    {
        int n = 5;
        for (int i = 0; i < n; i++)
        {
            int seed = 700 + i;
            double phi = i * 2 * Math.PI / n + 0.10 * (Hash(seed, 1) - 0.5);
            var s = WindPetal(phi, 0.03, 0.006 * i,
                0.80 + 0.06 * (Hash(seed, 2) - 0.5), 0.50,
                Rad(52 + 6 * Hash(seed, 3)), Rad(86 + 8 * Hash(seed, 4)), Rad(6), 0.18, 0, seed, 0.09, 0,
                0.12);
            AddSurface(s, 60, 48, (u, v, nn) =>
            {
                double l = Light(nn, true);
                l *= 0.55 + 0.45 * Sm(0.05, 0.5, u);
                l *= 0.90 + 0.10 * Math.Cos(v * 34 + seed);
                l += 0.25 * Sm(0.86, 1.0, Math.Max(Math.Abs(v), u)) * Sm(0.4, 0.9, u);
                return l;
            }, 0, 1, (u, v) =>
            {
                double streak = Math.Pow(Math.Max(0, Math.Cos(v * 18 + seed)), 6);
                return Math.Max(1 - Sm(0.10, 0.24, u), streak * (1 - Sm(0.22, 0.46, u)));
            });
        }
        // staminal column: leans with its own little delayed sway
        double sway = (wind.Gust(0.35) - 0.5) * 0.25 * wind.Strength;
        double[] ax = Norm(new[] { 0.30 + sway, 0.20 + 0.06 * Math.Sin(2 * Math.PI * wind.T / wind.Loop * 2), 1.0 });
        double[] e1 = Norm(Cross(ax, new[] { 0.0, 0.0, 1.0 }));
        double[] e2 = Cross(ax, e1);
        AddSurface((u, v) =>
        {
            double th = Math.PI * (v + 1), len = 0.30;
            double rad = 0.022 + 0.022 * Sm(0.45, 0.6, u) * (1 - Sm(0.92, 1.0, u))
                       + 0.012 * Sm(0.5, 0.6, u) * Hash((int)(th * 6), (int)(u * 14)) - 0.022 * Sm(0.96, 1.0, u);
            double c = Math.Cos(th) * rad, sn = Math.Sin(th) * rad;
            return new[] { ax[0] * u * len + e1[0] * c + e2[0] * sn,
                           ax[1] * u * len + e1[1] * c + e2[1] * sn,
                           0.02 + ax[2] * u * len + e1[2] * c + e2[2] * sn };
        }, 30, 48, (u, v, nn) => Light(nn, false) * (0.7 + 0.4 * Sm(0.45, 0.7, u)), 2);
    }

    // ---------- palettes: per kind {dark, mid, bright} ----------
    static double[][][] Palette(string flower) => flower switch
    {
        "rose" => new[] {
            new[] { new[]{0.20,0.01,0.10}, new[]{0.92,0.28,0.58}, new[]{1.0,0.86,0.93} },
            new[] { new[]{0.30,0.08,0.17}, new[]{1.0,0.62,0.80}, new[]{1.0,0.97,0.98} } },
        "poppy" => new[] {
            new[] { new[]{0.20,0.0,0.0}, new[]{0.96,0.08,0.04}, new[]{1.0,0.72,0.58} },
            new[] { new[]{0.02,0.02,0.02}, new[]{0.26,0.32,0.22}, new[]{0.86,0.92,0.76} } },
        "daffodil" => new[] {
            new[] { new[]{0.32,0.22,0.0}, new[]{1.0,0.84,0.18}, new[]{1.0,1.0,0.86} },
            new[] { new[]{0.30,0.05,0.0}, new[]{1.0,0.40,0.0}, new[]{1.0,0.82,0.45} } },
        _ => new[] {
            new[] { new[]{0.03,0.06,0.32}, new[]{0.20,0.42,1.0}, new[]{0.72,0.84,1.0} },
            new[] { new[]{0.02,0.01,0.12}, new[]{0.12,0.08,0.48}, new[]{0.46,0.42,0.92} },
            new[] { new[]{0.30,0.28,0.18}, new[]{0.95,0.92,0.76}, new[]{1.0,1.0,0.95} } },
    };
}
