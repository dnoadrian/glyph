// glyph scan <id> <cols> <rows> [--progress]
//
// Turns the wallpaper the user has set up into a glyph ASCII wallpaper. The picture is read
// straight from its source, so the PC stays usable and windows in front do not matter:
//   * a live wallpaper (Wallpaper Engine, Lively, ...) is a window behind the desktop icons:
//     it is copied with PrintWindow 10x per second until the first picture comes back
//     (one loop); if nothing moves for 2 s it is a still image (1 frame)
//   * otherwise the Windows wallpaper image file is decoded (1 frame, exact)
//   * only if neither works: the screen itself is recorded, with icons hidden and windows
//     minimised (the old way)
// Every frame is averaged down to the character grid, converted to glyphs + colours and saved.
using System.Diagnostics;
using System.Runtime.InteropServices;
using Glyph.Core;
using Microsoft.Win32;

namespace Glyph.Tui;

static unsafe class Scanner
{
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, char* s, int n);
    [DllImport("user32")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern IntPtr MonitorFromPoint(POINT p, uint f);
    [DllImport("user32")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint a, uint p, char* v, uint f);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint u, out IntPtr bits, IntPtr s, uint o);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport("gdi32")] static extern bool GdiFlush();
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr parent, EnumProc p, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biX, biY, biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public BITMAPINFOHEADER h; public int c0; }

    const int Fps = 10, MaxFrames = 300;   // up to 30 s of recording

    static bool report;
    static void Report(string phase, int pct) { if (report) Console.WriteLine($"progress {phase}:{pct}"); else Console.Write($"\r  {phase} {pct,3}%   "); }

    public static int Run(string[] args)
    {
        string id = args[1];
        int cols = int.Parse(args[2]), rows = int.Parse(args[3]);
        report = args.Contains("--progress");
        string name = Environment.GetEnvironmentVariable("GLYPH_NAME") ?? id[2..];

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromPoint(new POINT(), 1), ref mi);
        int W = mi.rcMonitor.r - mi.rcMonitor.l, H = mi.rcMonitor.b - mi.rcMonitor.t;

        List<byte[]> frames = null;
        IntPtr live = FindLiveWallpaper(mi.rcMonitor);
        if (live != IntPtr.Zero) frames = RecordWindow(live, cols, rows);
        if (frames == null)
        {
            var img = WallpaperImage.Load(W, H);
            if (img != null)
                fixed (byte* p = img) frames = new List<byte[]> { Downsample(p, W, H, cols, rows, H).cells };
        }
        frames ??= RecordScreen(mi, cols, rows);

        // colour + glyph per cell
        var packed = new byte[frames.Count][];
        for (int f = 0; f < frames.Count; f++)
        {
            var src = frames[f];
            var cells = new byte[cols * rows * 4];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int i = r * cols + c;
                    float R = src[i * 3] / 255f, G = src[i * 3 + 1] / 255f, B = src[i * 3 + 2] / 255f;
                    float L = 0.2126f * R + 0.7152f * G + 0.0722f * B;
                    double v = Math.Pow(L, 0.85) * 1.1;
                    cells[i * 4] = (byte)(R * 230); cells[i * 4 + 1] = (byte)(G * 230); cells[i * 4 + 2] = (byte)(B * 230);
                    cells[i * 4 + 3] = Glyphs.Code(c, r, v);
                }
            packed[f] = Animation.Pack(cells);
            Report("convert", f * 100 / frames.Count);
        }
        Directory.CreateDirectory(Paths.CustomDir);
        Animation.Write(id, cols, rows, Fps, packed, Paths.CacheFile(id, cols, rows));
        File.WriteAllText(Path.Combine(Paths.CustomDir, id + ".name"), name);
        Report("done", 100);
        if (!report) Console.WriteLine($"\n  {name}: {frames.Count} frame(s) -> {id}");
        return 0;
    }

    // ---------- source 1: a live wallpaper window behind the icons ----------
    static readonly string[] notWallpaper = { "SHELLDLL_DefView", "WorkerW", "GlyphWallpaper", "SysListView32", "SysHeader32" };

    static IntPtr FindLiveWallpaper(RECT mon)
    {
        IntPtr best = IntPtr.Zero; long bestArea = 0;
        long monArea = (long)(mon.r - mon.l) * (mon.b - mon.t);
        void Consider(IntPtr h)
        {
            if (!IsWindowVisible(h)) return;
            char* buf = stackalloc char[64];
            int n = GetClassName(h, buf, 64);
            if (Array.IndexOf(notWallpaper, new string(buf, 0, n)) >= 0) return;
            GetWindowRect(h, out var r);
            long area = (long)(r.r - r.l) * (r.b - r.t);
            if (area >= monArea * 0.8 && area > bestArea) { best = h; bestArea = area; }
        }
        // Windows 11: live wallpapers are children of Progman; older: children of a WorkerW
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero) EnumChildWindows(progman, (h, _) => { Consider(h); return true; }, IntPtr.Zero);
        EnumWindows((top, _) =>
        {
            char* buf = stackalloc char[16];
            int n = GetClassName(top, buf, 16);
            if (new string(buf, 0, n) == "WorkerW") EnumChildWindows(top, (h, __) => { Consider(h); return true; }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        return best;
    }

    static List<byte[]> RecordWindow(IntPtr wnd, int cols, int rows)
    {
        GetWindowRect(wnd, out var wr);
        int W = wr.r - wr.l, H = wr.b - wr.t;
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
        var bi = new BITMAPINFO { h = new BITMAPINFOHEADER { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 } };
        IntPtr bmp = CreateDIBSection(mem, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = SelectObject(mem, bmp);
        try
        {
            var frames = Record(() =>
            {
                if (!PrintWindow(wnd, mem, 2 /*PW_RENDERFULLCONTENT*/)) return null;
                GdiFlush();
                return Downsample((byte*)bits, W, H, cols, rows, H);
            });
            // a window that cannot be copied comes back black: fall back to the next source
            if (frames == null || frames.All(f => f.Max() < 8)) return null;
            return frames;
        }
        finally { SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    // ---------- source 3: the screen (icons hidden, windows minimised) ----------
    static List<byte[]> RecordScreen(MONITORINFO mi, int cols, int rows)
    {
        int W = mi.rcMonitor.r - mi.rcMonitor.l, H = mi.rcMonitor.b - mi.rcMonitor.t;
        int workBottom = mi.rcWork.b - mi.rcMonitor.t;          // the taskbar is cut away
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
        var bi = new BITMAPINFO { h = new BITMAPINFOHEADER { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 } };
        IntPtr bmp = CreateDIBSection(mem, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = SelectObject(mem, bmp);
        IntPtr defView = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        bool iconsWereVisible = false;
        try
        {
            // Explorer's own "show desktop icons" toggle (hiding the list view directly makes
            // the icon layer paint a dark background over the wallpaper on Windows 11)
            iconsWereVisible = defView != IntPtr.Zero && IconsShown();
            // marker: if anything goes wrong, glyphd turns the icons back on at its next start
            if (iconsWereVisible) { Directory.CreateDirectory(Paths.Home); File.WriteAllText(IconMarker, "1"); SetIcons(defView, false); }
            PostMessage(tray, 0x0111, (IntPtr)419, IntPtr.Zero);       // minimise all
            Thread.Sleep(1600);
            return Record(() =>
            {
                BitBlt(mem, 0, 0, W, H, screen, mi.rcMonitor.l, mi.rcMonitor.t, 0x00CC0020 | 0x40000000);
                GdiFlush();
                return Downsample((byte*)bits, W, H, cols, rows, workBottom);
            });
        }
        finally
        {
            PostMessage(tray, 0x0111, (IntPtr)416, IntPtr.Zero);       // undo minimise all
            if (iconsWereVisible) { SetIcons(defView, true); if (IconsShown()) File.Delete(IconMarker); }
            SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
        }
    }

    // grabs frames until the picture loops (or stands still), returns one loop
    static List<byte[]> Record(Func<(byte[] cells, float[] sig)?> grab)
    {
        var frames = new List<byte[]>();
        var sigs = new List<float[]>();
        var sw = Stopwatch.StartNew();
        int loopLen = -1;
        bool still = false;
        for (int n = 0; n < MaxFrames; n++)
        {
            double due = n / (double)Fps;
            while (sw.Elapsed.TotalSeconds < due) Thread.Sleep(2);
            var g = grab();
            if (g == null) return null;
            frames.Add(g.Value.cells); sigs.Add(g.Value.sig);
            Report("scan", n * 100 / MaxFrames);

            if (n == 19)
            {
                float maxd = 0;
                for (int i = 1; i < 20; i++) maxd = Math.Max(maxd, Diff(sigs[i], sigs[0]));
                if (maxd < 1.2f) { still = true; break; }
            }
            if (n >= 17)
            {
                // a match must be much closer than two neighbouring frames usually are
                var steps = new List<float>();
                for (int i = 1; i < n; i += Math.Max(1, n / 24)) steps.Add(Diff(sigs[i], sigs[i - 1]));
                steps.Sort();
                float thr = Math.Max(1.4f, steps[steps.Count / 2] * 0.55f);
                if (Diff(sigs[n - 1], sigs[0]) < thr && Diff(sigs[n], sigs[1]) < thr) { loopLen = n - 1; break; }
            }
        }

        if (still) frames.RemoveRange(1, frames.Count - 1);
        else if (loopLen > 0) frames.RemoveRange(loopLen, frames.Count - loopLen);
        else
        {
            // never repeated within 30 s: blend the end into the start so the loop is soft
            int k = Math.Min(10, frames.Count / 3);
            for (int j = 0; j < k; j++)
            {
                var a = frames[frames.Count - k + j]; var b = frames[j];
                float t = (j + 1) / (float)(k + 1);
                for (int i = 0; i < a.Length; i++) a[i] = (byte)(a[i] * (1 - t) + b[i] * t);
            }
        }
        return frames;
    }

    // BGRA picture (W x H) -> RGB per cell. Rows below usableH (the taskbar) repeat the last free row.
    static (byte[] cells, float[] sig) Downsample(byte* p, int W, int H, int cols, int rows, int usableH)
    {
        var cells = new byte[cols * rows * 3];
        var sig = new float[cols * rows];
        double cw = (double)W / cols, ch = (double)H / rows;
        int lastRow = Math.Clamp((int)(usableH / ch) - 1, 0, rows - 1);
        for (int r = 0; r < rows; r++)
        {
            int sr = Math.Min(r, lastRow);
            int y0 = (int)(sr * ch), y1 = Math.Max(y0 + 1, (int)((sr + 1) * ch));
            for (int c = 0; c < cols; c++)
            {
                int x0 = (int)(c * cw), x1 = Math.Max(x0 + 1, (int)((c + 1) * cw));
                int R = 0, G = 0, B = 0, n = 0;
                for (int y = y0; y < y1; y += 2)
                {
                    byte* row = p + (long)y * W * 4;
                    for (int x = x0; x < x1; x += 2) { B += row[x * 4]; G += row[x * 4 + 1]; R += row[x * 4 + 2]; n++; }
                }
                n = Math.Max(1, n);
                int i = r * cols + c;
                cells[i * 3] = (byte)(R / n); cells[i * 3 + 1] = (byte)(G / n); cells[i * 3 + 2] = (byte)(B / n);
                sig[i] = 0.2126f * R / n + 0.7152f * G / n + 0.0722f * B / n;
            }
        }
        return (cells, sig);
    }

    // Explorer's "show desktop icons" is a toggle; send it and wait until the state really
    // changed (Explorer sometimes drops a toggle that arrives too soon), retrying a few times.
    static void SetIcons(IntPtr defView, bool show)
    {
        for (int attempt = 0; attempt < 4 && IconsShown() != show; attempt++)
        {
            IntPtr dv = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
            SendMessage(dv != IntPtr.Zero ? dv : defView, 0x0111, (IntPtr)0x7402, IntPtr.Zero);
            for (int i = 0; i < 20 && IconsShown() != show; i++) Thread.Sleep(100);
        }
    }

    public static string IconMarker => Path.Combine(Paths.Home, "icons-hidden-by-scan");

    // Called by glyphd at start-up and after a cancelled scan: undo hidden icons.
    public static void RestoreIconsIfNeeded()
    {
        if (!File.Exists(IconMarker)) return;
        if (!IconsShown()) SetIcons(FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null), true);
        try { File.Delete(IconMarker); } catch { }
    }

    static bool IconsShown()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return !(k?.GetValue("HideIcons") is int v && v != 0);
        }
        catch { return true; }
    }

    static float Diff(float[] a, float[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) s += Math.Abs(a[i] - b[i]);
        return (float)(s / a.Length);
    }
}
