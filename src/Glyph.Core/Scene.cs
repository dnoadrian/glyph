// The flower engine: builds a 3D flower as petal surfaces, bends it in the wind for a
// given moment of the loop, rasterises it into a character grid and shades every cell.
// One Scene instance per thread (it keeps its mesh in instance lists).
namespace Glyph.Core;

public sealed class CellFrame
{
    // Per cell: R, G, B (the cell colour) and glyph code (atlas index | 128 for bold, 255 = empty).
    public byte[] Data;
    public int Cols, Rows;
}

public sealed partial class Scene
{
    // ---------- helpers ----------
    internal static double Hash(int a, int b)
    {
        unchecked
        {
            uint h = (uint)a * 374761393u + (uint)b * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216.0;
        }
    }
    static double Sm(double e0, double e1, double x) { double t = (x - e0) / (e1 - e0); t = t < 0 ? 0 : (t > 1 ? 1 : t); return t * t * (3 - 2 * t); }
    static double Rad(double d) => d * Math.PI / 180;
    static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
    static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
    static double[] Norm(double[] a)
    {
        double l = Math.Sqrt(Dot(a, a));
        return l < 1e-12 ? new[] { 0.0, 0.0, 1.0 } : new[] { a[0] / l, a[1] / l, a[2] / l };
    }

    // ---------- scene state ----------
    readonly List<double> VX = new(), VY = new(), VZ = new(), VL = new(), VM = new();
    readonly List<int> VK = new(), VK2 = new(), VS = new(), TRI = new();
    int surfId;
    double elev, rotZ;
    double[] Ld, Vd;
    bool legacy;            // the poppy keeps the earlier lighting/exposure the user picked
    readonly Wind wind;
    double headAx, headAy, headAz;   // head sway for this moment (radians)

    public readonly string Flower;

    public Scene(string flower, Wind w)
    {
        Flower = flower;
        wind = w;
    }

    // Rotation of the whole flower head: yaw, then the wind tilt about x and y.
    double[] Xf(double[] p)
    {
        double c = Math.Cos(rotZ + headAz), s = Math.Sin(rotZ + headAz);
        double x = p[0] * c - p[1] * s, y = p[0] * s + p[1] * c, z = p[2];
        // tilt toward the wind (about the y axis): the top of the flower leans downwind
        double cy = Math.Cos(headAy), sy = Math.Sin(headAy);
        double x2 = x * cy + z * sy, z2 = -x * sy + z * cy;
        double cx = Math.Cos(headAx), sx = Math.Sin(headAx);
        double y3 = y * cx - z2 * sx, z3 = y * sx + z2 * cx;
        return new[] { x2, y3, z3 };
    }

    double Light(double[] n, bool petal)
    {
        double nv = Dot(n, Vd);
        bool back = nv < 0;
        if (back) { n = new[] { -n[0], -n[1], -n[2] }; nv = -nv; }
        double diff = Math.Max(0, Dot(n, Ld));
        double rim = Math.Pow(1 - nv, 2.5);
        var h = Norm(new[] { Ld[0] + Vd[0], Ld[1] + Vd[1], Ld[2] + Vd[2] });
        double spec = Math.Pow(Math.Max(0, Dot(n, h)), legacy ? 20 : 24);
        double l = legacy ? 0.10 + 0.70 * diff + 0.40 * rim + 0.30 * spec
                          : 0.12 + 0.70 * diff + 0.35 * rim + 0.18 * spec;
        if (back && petal) l *= legacy ? 0.7 : 0.65;
        return l;
    }

    delegate double[] SurfFn(double u, double v);
    delegate double ShadeFn(double u, double v, double[] n);
    delegate double MixFn(double u, double v);

    void AddSurface(SurfFn f, int nu, int nv, ShadeFn sh, int kind, int kind2 = -1, MixFn mix = null)
    {
        var P = new double[nu + 1, nv + 1][];
        for (int i = 0; i <= nu; i++)
            for (int j = 0; j <= nv; j++)
                P[i, j] = Xf(f(i / (double)nu, -1 + 2.0 * j / nv));
        int b = VX.Count;
        for (int i = 0; i <= nu; i++)
            for (int j = 0; j <= nv; j++)
            {
                int i0 = Math.Max(0, i - 1), i1 = Math.Min(nu, i + 1), j0 = Math.Max(0, j - 1), j1 = Math.Min(nv, j + 1);
                var n = Norm(Cross(Sub(P[i1, j], P[i0, j]), Sub(P[i, j1], P[i, j0])));
                double u = i / (double)nu, v = -1 + 2.0 * j / nv;
                VX.Add(P[i, j][0]); VY.Add(P[i, j][1]); VZ.Add(P[i, j][2]);
                VL.Add(sh(u, v, n)); VK.Add(kind); VS.Add(surfId);
                VK2.Add(kind2 < 0 ? kind : kind2);
                VM.Add(mix == null ? 0 : Math.Clamp(mix(u, v), 0, 1));
            }
        surfId++;
        for (int i = 0; i < nu; i++)
            for (int j = 0; j < nv; j++)
            {
                int a = b + i * (nv + 1) + j, c = a + (nv + 1);
                TRI.Add(a); TRI.Add(c); TRI.Add(c + 1);
                TRI.Add(a); TRI.Add(c + 1); TRI.Add(a + 1);
            }
    }

    static double Width(int shape, double u)
    {
        if (shape == 0) return Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * u - 1, 2))) * (0.45 + 0.55 * u) / 0.62;
        if (shape == 4) return Math.Pow(u, 0.55) * Math.Pow(1 - u, 0.6) / 0.451;
        return Math.Pow(u, 0.35) * Math.Pow(1 - u, 0.5) / 0.56;
    }

    // A petal: the spine bends from a0 (0 = up) to a1 (90 = flat), cup lifts the side
    // edges, roll curls the margins back near the tip. The wind adds to a0/a1/phi/curl.
    SurfFn Petal(double phi, double r0, double z0, double L, double W, double a0, double a1,
                 double curl, double cup, int shape, double seed, double wave, double roll = 0)
    {
        int N = 64;
        var sr = new double[N + 1]; var sz = new double[N + 1]; var sa = new double[N + 1];
        sr[0] = r0; sz[0] = z0;
        for (int i = 0; i <= N; i++)
        {
            double u = i / (double)N;
            double a = a0 + (a1 - a0) * Math.Pow(u, 1.4) + curl * Sm(0.55, 1, u);
            sa[i] = a;
            if (i < N) { sr[i + 1] = sr[i] + L / N * Math.Sin(a); sz[i + 1] = sz[i] + L / N * Math.Cos(a); }
        }
        double cp = Math.Cos(phi), sp = Math.Sin(phi);
        return (u, v) =>
        {
            double fi = u * N; int i0 = Math.Min(N - 1, (int)fi); double t = fi - i0;
            double r = sr[i0] + (sr[i0 + 1] - sr[i0]) * t;
            double z = sz[i0] + (sz[i0 + 1] - sz[i0]) * t;
            double a = sa[i0] + (sa[i0 + 1] - sa[i0]) * t;
            double w = Width(shape, u) * W;
            double lat = v * w;
            double av = Math.Abs(v);
            double off = cup * w * v * v
                       + wave * Math.Sin(v * 7 + seed * 13 + u * 5) * u * w
                       + wave * 0.5 * Math.Sin(v * 19 + seed * 5) * Sm(0.6, 1, u) * w
                       - roll * w * Math.Pow(av, 2.5) * Sm(0.35, 1, u);
            double rr = r - Math.Cos(a) * off, zz = z + Math.Sin(a) * off;
            return new[] { rr * cp - lat * sp, rr * sp + lat * cp, zz };
        };
    }

    // Same as Petal(), but first lets the wind bend it. amp = how much this petal moves
    // (outer, thin petals more, the tight bud almost nothing).
    SurfFn WindPetal(double phi, double r0, double z0, double L, double W, double a0, double a1,
                     double curl, double cup, int shape, int seed, double wave, double roll, double amp)
    {
        wind.Petal(phi, amp, seed, out double dA0, out double dA1, out double dPhi, out double dCurl, out double dWave);
        return Petal(phi + dPhi, r0, z0, L, W, a0 + dA0, a1 + dA1, curl + dCurl, cup, shape, seed, wave + dWave, roll);
    }

    static SurfFn Disc(double r1, double r2, Func<double, double, double> zf)
    {
        return (u, v) =>
        {
            double r = r1 + (r2 - r1) * u, th = Math.PI * (v + 1);
            return new[] { r * Math.Cos(th), r * Math.Sin(th), zf(r, th) };
        };
    }
}
