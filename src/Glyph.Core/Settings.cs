using System.Globalization;

namespace Glyph.Core;

public static class Paths
{
    // Everything lives in %USERPROFILE%\.glyph (wallpaper files keep the old .bloom extension).
    // Not AppData: Windows Terminal is a packaged (Store) app and the terminal UI it hosts would see a virtualised AppData folder.
    public static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".glyph");
    // folders of earlier names (bloom, meteor, tylos); the newest one that exists is moved over once
    public static string[] OldHomes => new[] { ".tylos", ".meteor", ".bloom" }.Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), n)).ToArray();
    public static string Roaming => Home;
    public static string Local => Home;
    public static string CacheDir => Path.Combine(Local, "cache");
    public static string CustomDir => Path.Combine(Home, "custom");
    public static string SettingsFile => Path.Combine(Roaming, "settings.ini");
    public static string LogFile => Path.Combine(Local, "glyphd.log");
    public static string CacheFile(string flower, int cols, int rows) =>
        Library.IsCustom(flower) ? Path.Combine(CustomDir, flower + ".bloom")
                                 : Path.Combine(CacheDir, $"{flower}-{cols}x{rows}-v{Animation.FormatVersion}.bloom");
    public static string ExeDir => AppContext.BaseDirectory;
    public const string PipeName = "glyph.ipc";
}

// Grid size for a screen. The flower takes about a third of the screen height; with
// 9 x 16 px cells it still gets ~33 rows of characters, the detail of the reference shot.
public static class Grid
{
    public const int CellW = 9, CellH = 16;
    public static (int cols, int rows) For(int w, int h) => (Math.Max(40, w / CellW), Math.Max(20, h / CellH));
}

// Built-in flowers plus the user's scanned wallpapers (~/.glyph/custom/c-*.bloom + .name).
public static class Library
{
    public static bool IsCustom(string id) => id != null && id.StartsWith("c-");

    public static List<(string id, string name)> Customs()
    {
        var list = new List<(string, string)>();
        try
        {
            if (!Directory.Exists(Paths.CustomDir)) return list;
            foreach (var f in Directory.GetFiles(Paths.CustomDir, "c-*.bloom").OrderBy(File.GetCreationTimeUtc))
            {
                string id = Path.GetFileNameWithoutExtension(f);
                list.Add((id, Name(id)));
            }
        }
        catch { }
        return list;
    }

    public static List<string> All() => FlowerInfo.Ids.Concat(Customs().Select(c => c.id)).ToList();
    public static bool Exists(string id) => FlowerInfo.Ids.Contains(id) || (IsCustom(id) && File.Exists(Path.Combine(Paths.CustomDir, id + ".bloom")));

    public static string Name(string id)
    {
        if (!IsCustom(id)) return FlowerInfo.Name(id);
        try { var n = Path.Combine(Paths.CustomDir, id + ".name"); if (File.Exists(n)) return File.ReadAllText(n).Trim(); } catch { }
        return id[2..];
    }

    public static string NewId(string name)
    {
        var slug = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (slug.Length == 0) slug = "wallpaper";
        if (slug.Length > 24) slug = slug[..24];
        string id = "c-" + slug; int n = 2;
        while (File.Exists(Path.Combine(Paths.CustomDir, id + ".bloom"))) id = $"c-{slug}-{n++}";
        return id;
    }

    public static void Delete(string id)
    {
        if (!IsCustom(id)) return;
        foreach (var ext in new[] { ".bloom", ".name", ".color" })
            try { File.Delete(Path.Combine(Paths.CustomDir, id + ext)); } catch { }
    }

    /// <summary>
    /// The main colour of a scanned wallpaper ("#rrggbb"), shown as its dot in the list like the pink of
    /// the rose: the most saturated, bright colours of the first frame, made a little more vivid.
    /// Worked out once and kept in custom/&lt;id&gt;.color.
    /// </summary>
    public static string MainColor(string id)
    {
        if (!IsCustom(id)) return null;
        string file = Path.Combine(Paths.CustomDir, id + ".color");
        try { if (File.Exists(file)) return File.ReadAllText(file).Trim(); } catch { }
        var a = Animation.TryLoad(Path.Combine(Paths.CustomDir, id + ".bloom"));
        if (a == null) return null;
        var buf = new byte[a.CellBytes];
        a.Decode(0, buf);
        double r = 0, g = 0, b = 0, wsum = 0;
        for (int i = 0; i < buf.Length; i += 4)
        {
            if (buf[i + 3] == Glyphs.Empty) continue;
            double R = buf[i] / 255.0, G = buf[i + 1] / 255.0, B = buf[i + 2] / 255.0;
            double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
            double sat = max > 0 ? (max - min) / max : 0;
            double w = sat * sat * max + 0.002;   // colourful and bright cells count most
            r += R * w; g += G * w; b += B * w; wsum += w;
        }
        if (wsum <= 0) return null;
        r /= wsum; g /= wsum; b /= wsum;
        // lift to a clear dot colour: bright, and at least a little saturated
        double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
        string hex = "#8c8c8c";
        if (mx > 0.001)
        {
            double s = (mx - mn) / mx, k = 0.92 / mx;
            double boost = s > 0.08 ? Math.Max(1, 0.6 / s) : 1;   // pale colours get stronger
            int C(double c) => (int)Math.Clamp((0.92 - (0.92 - c * k) * boost) * 255, 0, 255);
            hex = $"#{C(r):x2}{C(g):x2}{C(b):x2}";
        }
        try { File.WriteAllText(file, hex); } catch { }
        return hex;
    }
}

public sealed class Settings
{
    public string Flower = "rose";
    public bool Enabled = true;        // wallpaper on/off
    public double Speed = 0.7;         // how fast the wind plays: 0.4 slow, 0.7 medium, 1.0 fast
    public int Fps = 30;
    public bool PauseCovered = true;   // pause while a maximised / fullscreen app covers the desktop
    public bool Autostart = true;
    public Dictionary<string, string> Colors = new();   // per wallpaper: "#rrggbb" (missing = original)
    public Dictionary<string, bool> Anim = new();       // per wallpaper: animation on/off (missing = on)

    public bool AnimFor(string id) => !Anim.TryGetValue(id, out var a) || a;
    public string ColorFor(string id) => Colors.TryGetValue(id, out var c) ? c : "original";

    public Settings Clone()
    {
        var s = (Settings)MemberwiseClone();
        s.Colors = new(Colors); s.Anim = new(Anim);
        return s;
    }

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (!File.Exists(Paths.SettingsFile)) return s;
            foreach (var line in File.ReadAllLines(Paths.SettingsFile))
            {
                int i = line.IndexOf('=');
                if (i > 0) s.Set(line[..i].Trim(), line[(i + 1)..].Trim(), loading: true);
            }
        }
        catch { }
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Paths.Roaming);
            File.WriteAllText(Paths.SettingsFile, string.Join("\n", Pairs().Select(p => $"{p.Key}={p.Value}")) + "\n");
        }
        catch { }
    }

    static bool B(string v) => v is "1" or "true" or "on" or "an" or "yes" or "ja";

    public static bool IsHex(string v) => v.Length == 7 && v[0] == '#' && v.Skip(1).All(Uri.IsHexDigit);

    // Returns false when the key or value is unknown.
    public bool Set(string key, string v, bool loading = false)
    {
        v = v.Trim().ToLowerInvariant();
        key = key.ToLowerInvariant();
        if (key.StartsWith("color."))
        {
            string id = key[6..];
            if (!Library.IsCustom(id)) return false;   // the flowers keep their own colours
            if (v is "original" or "") { Colors.Remove(id); return true; }
            if (!IsHex(v)) return false;
            Colors[id] = v; return true;
        }
        if (key.StartsWith("anim.")) { Anim[key[5..]] = B(v); return true; }
        switch (key)
        {
            case "flower":
                if (!loading && !Library.Exists(v)) return false;
                Flower = v; return true;
            case "enabled": Enabled = B(v); return true;
            case "animated": if (!loading) Anim[Flower] = B(v); return true;   // older command: current wallpaper
            case "speed":
                if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var sp)) return false;
                Speed = Math.Clamp(sp, 0.25, 3); return true;
            case "fps":
                if (!int.TryParse(v, out var f)) return false;
                Fps = Math.Clamp(f, 5, 144); return true;
            case "pausecovered": PauseCovered = B(v); return true;
            case "autostart": Autostart = B(v); return true;
        }
        return false;
    }

    public IEnumerable<KeyValuePair<string, string>> Pairs()
    {
        yield return new("flower", Flower);
        yield return new("enabled", Enabled ? "1" : "0");
        yield return new("speed", Speed.ToString("0.##", CultureInfo.InvariantCulture));
        yield return new("fps", Fps.ToString());
        yield return new("pausecovered", PauseCovered ? "1" : "0");
        yield return new("autostart", Autostart ? "1" : "0");
        foreach (var c in Colors) yield return new("color." + c.Key, c.Value);
        foreach (var a in Anim) yield return new("anim." + a.Key, a.Value ? "1" : "0");
    }
}
