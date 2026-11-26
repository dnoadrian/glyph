// The real Windows wallpaper and lock screen.
//
//   glyph apply-wallpaper <file>   make a still of the glyph wallpaper the Windows wallpaper (on every
//                                  virtual desktop) and the lock screen picture, like Wallpaper Engine
//                                  does: the picture is there before glyph starts and behind the lock
//   glyph restore-wallpaper        put back what the user had before glyph (saved the first time)
//
// Load() decodes the user's Windows wallpaper for the scanner, laid out the way Windows shows it.
using System.Runtime.InteropServices;
using Glyph.Core;
using Microsoft.Win32;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.System.UserProfile;

namespace Glyph.Tui;

static unsafe class WallpaperImage
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SystemParametersInfo(uint a, uint p, char* v, uint f);
    const uint SPI_SETDESKWALLPAPER = 0x14, SPI_GETDESKWALLPAPER = 0x73;

    static string OriginalDir => Path.Combine(Paths.Home, "original");
    static string OriginalIni => Path.Combine(OriginalDir, "original.ini");
    const string DesktopKey = @"Control Panel\Desktop";
    const string VirtualDesktopsKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops";

    public static string CurrentDesktopWallpaper()
    {
        char* buf = stackalloc char[520];
        return SystemParametersInfo(SPI_GETDESKWALLPAPER, 520, buf, 0) ? new string(buf) : "";
    }

    // a still glyph made (not the copy of the user's own picture that is kept in .glyphoriginal)
    static bool IsOurs(string path) => path.StartsWith(Paths.Home, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path).StartsWith("wallpaper-", StringComparison.OrdinalIgnoreCase);

    // ---------- apply / restore ----------
    // --lock     only what nobody sees change: the lock screen and the saved wallpaper of every virtual desktop
    // --desktop  the visible desktop wallpaper too. Windows fades from the old picture to the new one, so
    //            glyphd asks for this only when the desktop is not on screen (locking, logging off, quitting).
    public static int Apply(string file, string mode)
    {
        file = Path.GetFullPath(file);
        if (!File.Exists(file)) { Console.WriteLine("error=file not found"); return 1; }
        SaveOriginals();
        bool lockScreen = mode != "--desktop", desktop = mode != "--lock";

        SetVirtualDesktops(file);
        if (desktop)
        {
            // the still has exactly the screen's size: "fill" shows it 1:1
            using (var k = Registry.CurrentUser.OpenSubKey(DesktopKey, true)) { k?.SetValue("WallpaperStyle", "10"); k?.SetValue("TileWallpaper", "0"); }
            fixed (char* p = file) SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, p, 3 /*UPDATEINIFILE | SENDCHANGE*/);
        }
        if (lockScreen)
            try { LockScreen.SetImageFileAsync(StorageFile.GetFileFromPathAsync(file).AsTask().GetAwaiter().GetResult()).AsTask().GetAwaiter().GetResult(); }
            catch (Exception e) { Console.WriteLine("lockscreen: " + e.Message); }

        // older stills are no longer needed (keep the one the desktop still shows)
        string shown = CurrentDesktopWallpaper();
        foreach (var f in Directory.GetFiles(Paths.Home, "wallpaper-*.bmp"))
            if (!f.Equals(file, StringComparison.OrdinalIgnoreCase) && !f.Equals(shown, StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch { }
        return 0;
    }

    public static int Restore()
    {
        var ini = ReadIni();
        if (ini == null) return 0;
        using (var k = Registry.CurrentUser.OpenSubKey(DesktopKey, true))
        {
            if (ini.TryGetValue("style", out var st)) k?.SetValue("WallpaperStyle", st);
            if (ini.TryGetValue("tile", out var ti)) k?.SetValue("TileWallpaper", ti);
        }
        ini.TryGetValue("desktop", out var desk);
        SetDesktop(desk != null && File.Exists(desk) ? desk : "");
        if (ini.TryGetValue("lock", out var lk) && File.Exists(lk))
            try { LockScreen.SetImageFileAsync(StorageFile.GetFileFromPathAsync(lk).AsTask().GetAwaiter().GetResult()).AsTask().GetAwaiter().GetResult(); } catch { }
        foreach (var f in Directory.GetFiles(Paths.Home, "wallpaper-*.bmp")) try { File.Delete(f); } catch { }
        try { File.Delete(Path.Combine(Paths.Home, "wallpaper.key")); } catch { }
        return 0;
    }

    static void SetDesktop(string file)
    {
        SetVirtualDesktops(file);
        fixed (char* p = file) SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, p, 3 /*UPDATEINIFILE | SENDCHANGE*/);
    }

    // every virtual desktop keeps its own wallpaper: without this, switching desktops shows an old one
    static void SetVirtualDesktops(string file)
    {
        try
        {
            using var vd = Registry.CurrentUser.OpenSubKey(VirtualDesktopsKey, true);
            if (vd != null)
                foreach (var sub in vd.GetSubKeyNames())
                    using (var k = vd.OpenSubKey(sub, true)) k?.SetValue("Wallpaper", file);
        }
        catch { }
    }

    // The user's own wallpaper and lock screen, copied once before glyph replaces them.
    static void SaveOriginals()
    {
        if (File.Exists(OriginalIni)) return;
        Directory.CreateDirectory(OriginalDir);
        var lines = new List<string>();
        string desk = CurrentDesktopWallpaper();
        if (desk.Length > 0 && File.Exists(desk) && !IsOurs(desk))
        {
            string copy = Path.Combine(OriginalDir, "desktop" + Path.GetExtension(desk));
            try { File.Copy(desk, copy, true); lines.Add("desktop=" + copy); } catch { lines.Add("desktop=" + desk); }
        }
        using (var k = Registry.CurrentUser.OpenSubKey(DesktopKey))
        {
            lines.Add("style=" + (k?.GetValue("WallpaperStyle") as string ?? "10"));
            lines.Add("tile=" + (k?.GetValue("TileWallpaper") as string ?? "0"));
        }
        try
        {
            using var s = LockScreen.GetImageStream();
            var uri = LockScreen.OriginalImageFile;
            string ext = uri != null ? Path.GetExtension(uri.LocalPath) : ".jpg";
            string copy = Path.Combine(OriginalDir, "lock" + (ext.Length > 0 ? ext : ".jpg"));
            using (var fs = File.Create(copy)) s.AsStreamForRead().CopyTo(fs);
            lines.Add("lock=" + copy);
        }
        catch { }
        File.WriteAllLines(OriginalIni, lines);
    }

    // glyph adopt-original: the user picked a wallpaper (or a solid colour) in Windows' settings while
    // glyph runs. That becomes "their own" wallpaper, the one that comes back when glyph is turned off.
    public static int AdoptOriginal()
    {
        string desk = CurrentDesktopWallpaper();
        // ours, or Windows' internal cached copy (reported for a moment while a wallpaper changes)
        if (IsOurs(desk) || Path.GetFileName(desk).StartsWith("TranscodedWallpaper", StringComparison.OrdinalIgnoreCase)) return 0;
        SaveOriginals();   // first time: also keeps the lock screen
        var ini = ReadIni() ?? new Dictionary<string, string>();
        ini.Remove("desktop");
        if (desk.Length > 0 && File.Exists(desk))
        {
            string copy = Path.Combine(OriginalDir, "desktop" + Path.GetExtension(desk));
            if (!desk.Equals(copy, StringComparison.OrdinalIgnoreCase))
                try { File.Copy(desk, copy, true); desk = copy; } catch { }
            ini["desktop"] = desk;
        }
        using (var k = Registry.CurrentUser.OpenSubKey(DesktopKey))
        {
            ini["style"] = k?.GetValue("WallpaperStyle") as string ?? "10";
            ini["tile"] = k?.GetValue("TileWallpaper") as string ?? "0";
        }
        File.WriteAllLines(OriginalIni, ini.Select(p => p.Key + "=" + p.Value));
        return 0;
    }

    static Dictionary<string, string> ReadIni()
    {
        try
        {
            return File.ReadAllLines(OriginalIni).Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                       .ToDictionary(p => p[0], p => p[1]);
        }
        catch { return null; }
    }

    // ---------- the user's wallpaper as pixels, for the scanner ----------
    /// <summary>The Windows wallpaper as BGRA pixels (W x H), laid out like Windows shows it; null if there is none.</summary>
    public static byte[] Load(int W, int H)
    {
        try
        {
            string path = CurrentDesktopWallpaper();
            if (path.Length == 0 || IsOurs(path))   // glyph's own still is set: use what the user had
                path = ReadIni() is { } ini && ini.TryGetValue("desktop", out var d) ? d : "";
            if (path.Length == 0 || !File.Exists(path)) return null;
            string style = "10";
            using (var k = Registry.CurrentUser.OpenSubKey(DesktopKey)) style = k?.GetValue("WallpaperStyle") as string ?? "10";

            var file = StorageFile.GetFileFromPathAsync(path).AsTask().GetAwaiter().GetResult();
            using var stream = file.OpenReadAsync().AsTask().GetAwaiter().GetResult();
            var dec = BitmapDecoder.CreateAsync(stream).AsTask().GetAwaiter().GetResult();
            double iw = dec.OrientedPixelWidth, ih = dec.OrientedPixelHeight;
            // fill (10, default) and span (22) crop to cover, fit (6) letterboxes, stretch (2) distorts,
            // center (0) keeps the size
            double sx, sy;
            switch (style)
            {
                case "6": sx = sy = Math.Min(W / iw, H / ih); break;
                case "2": sx = W / iw; sy = H / ih; break;
                case "0": sx = sy = 1; break;
                default: sx = sy = Math.Max(W / iw, H / ih); break;
            }
            uint sw = (uint)Math.Max(1, Math.Round(iw * sx)), sh = (uint)Math.Max(1, Math.Round(ih * sy));
            var t = new BitmapTransform { ScaledWidth = sw, ScaledHeight = sh, InterpolationMode = BitmapInterpolationMode.Fant };
            uint cw = Math.Min(sw, (uint)W), chh = Math.Min(sh, (uint)H);
            t.Bounds = new BitmapBounds { X = (sw - cw) / 2, Y = (sh - chh) / 2, Width = cw, Height = chh };
            var data = dec.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, t,
                ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask().GetAwaiter().GetResult();
            var src = data.DetachPixelData();

            // place the visible part in the middle of a black screen
            var dst = new byte[W * H * 4];
            int ox = (W - (int)cw) / 2, oy = (H - (int)chh) / 2;
            for (int y = 0; y < chh; y++)
                Buffer.BlockCopy(src, (int)(y * cw * 4), dst, ((oy + y) * W + ox) * 4, (int)cw * 4);
            return dst;
        }
        catch (Exception e) { Console.Error.WriteLine("wallpaper image: " + e.Message); return null; }
    }
}
