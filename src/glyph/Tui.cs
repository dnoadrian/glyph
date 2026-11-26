// glyph — terminal UI. Black, greys and white only; the one colour on screen is each
// wallpaper's own. Everything can be clicked; the keyboard works too. The layout adapts
// down to 60 x 16 cells (the preview is dropped first when there is no room).
//
//   (planet) glyph                                   ● live
//                                       284×90 · cpu 0.1 % · ram 21 mb
//   Wallpapers   Settings
//   wallpaper list          ┌ preview: the real screen, scaled down, 16:9 ┐
//   + scan wallpaper        └──────────────────────────────────────────────┘
//                           colour (own wallpapers)   animation [on][off]
//   key hints · status
using System.Diagnostics;
using Glyph.Core;

namespace Glyph.Tui;

static class Tui
{
    const int BG = 0x0b0b0b, PANEL = 0x131313, ELEMENT = 0x1d1d1d, HOVER = 0x272727, LINE = 0x2a2a2a,
              TEXT = 0xe6e6e6, DIM = 0x8c8c8c, MUTED = 0x5c5c5c, WHITE = 0xffffff, ERROR = 0xd08080;
    const int MinW = 60, MinH = 16;

    static readonly (string name, string hex)[] swatches =
    {
        ("original", "original"), ("white", "#e8e8e8"), ("pink", "#f06eaa"), ("red", "#ef4434"), ("orange", "#f7913c"),
        ("yellow", "#f5d13c"), ("green", "#62d08a"), ("teal", "#4cc4cf"), ("blue", "#5a8cff"), ("purple", "#a07ce0"),
    };
    // animation speed: how fast the wind moves (the frame rate itself is fixed)
    static readonly (string name, double value)[] speeds = { ("slow", 0.4), ("medium", 0.7), ("fast", 1.0) };

    static readonly Screen scr = new();
    static Dictionary<string, string> st = new();
    static bool daemonUp;
    static int tab;                      // 0 = wallpapers, 1 = settings
    static int selWall, selSet;
    static List<string> walls = new();
    static bool scanMode;                // step 1 of a scan: glyph hidden, waiting for the user
    static bool scanRunning;
    static string scanName = "";
    static string toast = ""; static bool toastErr; static DateTime toastUntil;
    static string confirmDelete;
    static int mouseX = -1, mouseY = -1;
    static readonly Stopwatch clock = Stopwatch.StartNew();

    record Hit(int X, int Y, int W, string Id, Action Act);
    static List<Hit> hits = new();
    static string hoverId;

    // preview
    static float[] glyphCover;
    static Animation anim; static string animKey; static byte[] frame; static float[] light; static int[] img;
    static int shownFrame = -1; static string shownTint;

    public static int Run(string[] args)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            Console.WriteLine("glyph needs a terminal. commands: glyph status | set <key> <value> | scan <name> | open | quit");
            return 2;
        }
        EnsureDaemon();
        Poll();
        walls = Library.All();
        selWall = Math.Max(0, walls.IndexOf(Get("flower", "rose")));
        glyphCover = GlyphCover.Measure();

        scr.Enter();
        Input.Start();
        new Thread(() => { while (true) { try { Poll(); } catch { } Thread.Sleep(500); } }) { IsBackground = true }.Start();
        try
        {
            while (true)
            {
                while (Input.Queue.TryDequeue(out var e)) if (!OnEvent(e)) return 0;
                try { Draw(); } catch (Exception ex) { Toast("display error: " + ex.Message, true); }
                Thread.Sleep(30);
            }
        }
        finally
        {
            if (scanMode) Ipc.Send("scancancel");
            Input.Stop(); scr.Leave();
        }
    }

    // ---------- daemon ----------
    static void EnsureDaemon()
    {
        if (Ipc.Send("status") != null) return;
        var d = Path.Combine(Paths.ExeDir, "glyphd.exe");
        if (!File.Exists(d)) return;
        Process.Start(new ProcessStartInfo(d) { UseShellExecute = true });
        for (int i = 0; i < 30 && Ipc.Send("status") == null; i++) Thread.Sleep(100);
    }

    static void Poll()
    {
        var r = Ipc.Send("status", 400);
        daemonUp = r != null;
        if (r == null) return;
        st = Ipc.Parse(r);
        // a running scan finished: show the new wallpaper
        if (scanRunning && Get("scan") == "")
        {
            scanRunning = false; scanMode = false;
            walls = Library.All();
            selWall = Math.Max(0, walls.IndexOf(Get("flower")));
            Toast("done — your new wallpaper is on", false);
        }
    }

    static string Get(string k, string def = "") => st.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v : def;
    static bool On(string k, bool def = false) => st.TryGetValue(k, out var v) ? v == "1" : def;
    static string Flower => Get("flower", "rose");
    static bool AnimOf(string id) => On("anim." + id, true);
    static string ColorOf(string id) => Library.IsCustom(id) ? Get("color." + id, "original") : "original";

    static void Send(string command, string ok)
    {
        var r = Ipc.Send(command);
        if (r == null) { Toast("glyph is not running", true); return; }
        var d = Ipc.Parse(r);
        if (d.TryGetValue("error", out var err)) { Toast(err, true); return; }
        st = d;
        if (ok != null) Toast(ok, false);
    }
    static void Set(string key, string value, string ok = null) => Send($"set {key} {value}", ok);
    static void Toast(string s, bool err) { toast = s; toastErr = err; toastUntil = DateTime.Now.AddSeconds(3); }

    // ---------- actions ----------
    static void Activate(string id)
    {
        selWall = Math.Max(0, walls.IndexOf(id));
        if (id != Flower) Set("flower", id, $"{Library.Name(id).ToLowerInvariant()} is your wallpaper now");
    }

    static void BeginScan()
    {
        if (scanMode) return;
        scanMode = true; scanName = ""; tab = 0; selWall = walls.Count;
        Send("scanprep", null);
    }

    static void ConfirmScan()
    {
        string name = scanName.Trim();
        if (name.Length == 0) { Toast("enter a name first", true); return; }
        scanRunning = true;
        Send("scan " + name, null);
    }

    // works before and while recording: a running scan is stopped and nothing is saved
    static void CancelScan()
    {
        bool wasRunning = scanRunning;
        scanRunning = false; scanMode = false;
        Send("scancancel", wasRunning ? "scan cancelled" : "cancelled");
        selWall = Math.Max(0, walls.IndexOf(Flower));
    }

    static void Delete(string id)
    {
        if (confirmDelete != id) { confirmDelete = id; Toast($"click × again to delete “{Library.Name(id)}”", false); return; }
        confirmDelete = null;
        Send("delete " + id, "deleted");
        walls = Library.All();
        selWall = Math.Clamp(selWall, 0, walls.Count);
    }

    // ---------- events ----------
    static bool OnEvent(Ev e)
    {
        switch (e.Kind)
        {
            case EvKind.Move: mouseX = e.X; mouseY = e.Y; return true;
            case EvKind.Wheel:
                if (tab == 0 && !scanMode) selWall = Math.Clamp(selWall + e.Delta, 0, walls.Count);
                return true;
            case EvKind.Click:
                mouseX = e.X; mouseY = e.Y;
                var hit = hits.FirstOrDefault(h => e.Y == h.Y && e.X >= h.X && e.X < h.X + h.W);
                if (hit == null || !hit.Id.StartsWith("del:")) confirmDelete = null;
                hit?.Act();
                return true;
        }
        return OnKey(e);
    }

    static bool OnKey(Ev k)
    {
        if (k.Ctrl && k.Key == ConsoleKey.C) return false;
        if (scanMode)
        {
            switch (k.Key)
            {
                case ConsoleKey.Escape: CancelScan(); break;
                case ConsoleKey.Enter: if (!scanRunning) ConfirmScan(); break;
                case ConsoleKey.Backspace: if (!scanRunning && scanName.Length > 0) scanName = scanName[..^1]; break;
                default: if (!scanRunning && k.Ch >= ' ' && scanName.Length < 30) scanName += k.Ch; break;
            }
            return true;
        }
        switch (k.Key)
        {
            case ConsoleKey.Q: case ConsoleKey.Escape: return false;
            case ConsoleKey.Tab: tab = 1 - tab; break;
            case ConsoleKey.UpArrow: if (tab == 0) selWall = Math.Max(0, selWall - 1); else selSet = Math.Max(0, selSet - 1); break;
            case ConsoleKey.DownArrow: if (tab == 0) selWall = Math.Min(walls.Count, selWall + 1); else selSet = Math.Min(3, selSet + 1); break;
            case ConsoleKey.LeftArrow: case ConsoleKey.RightArrow:
                int dir = k.Key == ConsoleKey.RightArrow ? 1 : -1;
                if (tab == 0) StepColor(dir); else StepSetting(dir);
                break;
            case ConsoleKey.Enter: case ConsoleKey.Spacebar:
                if (tab == 0) { if (selWall >= walls.Count) BeginScan(); else Activate(walls[selWall]); }
                else StepSetting(0);
                break;
            case ConsoleKey.A: if (tab == 0 && selWall < walls.Count) ToggleAnim(walls[selWall]); break;
        }
        return true;
    }

    static void ToggleAnim(string id) => Set("anim." + id, AnimOf(id) ? "0" : "1", AnimOf(id) ? "animation off" : "animation on");

    static void StepColor(int dir)
    {
        if (selWall >= walls.Count || !Library.IsCustom(walls[selWall])) return;
        string id = walls[selWall];
        int i = Array.FindIndex(swatches, s => s.hex == ColorOf(id)); if (i < 0) i = 0;
        i = (i + dir + swatches.Length) % swatches.Length;
        Set("color." + id, swatches[i].hex);
    }

    static int SpeedIndex()
    {
        double cur = double.TryParse(Get("speed", "0.7"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0.7;
        int best = 1;
        for (int i = 0; i < speeds.Length; i++) if (Math.Abs(speeds[i].value - cur) < Math.Abs(speeds[best].value - cur)) best = i;
        return best;
    }
    static void SetSpeed(int i) => Set("speed", speeds[i].value.ToString(System.Globalization.CultureInfo.InvariantCulture), "speed: " + speeds[i].name);

    static void StepSetting(int dir)
    {
        string Flip(string key) => dir > 0 ? "0" : dir < 0 ? "1" : On(key, true) ? "0" : "1";
        switch (selSet)
        {
            case 0: Set("enabled", Flip("enabled")); break;
            case 1:
            {
                int i = SpeedIndex();
                i = dir == 0 ? (i + 1) % speeds.Length : Math.Clamp(i + dir, 0, speeds.Length - 1);
                SetSpeed(i);
                break;
            }
            case 2: Set("pausecovered", Flip("pausecovered")); break;
            case 3: Set("autostart", Flip("autostart")); break;
        }
    }

    // ---------- drawing helpers ----------
    static void AddHit(int x, int y, int w, string id, Action a) => hits.Add(new Hit(x, y, w, id, a));
    static bool Hovered(string id) => hoverId == id;

    static int Button(int x, int y, string label, bool active, string id, Action act)
    {
        bool hov = Hovered(id);
        int b = active ? TEXT : hov ? HOVER : ELEMENT;
        int f = active ? BG : hov ? TEXT : DIM;
        string s = $" {label} ";
        scr.Text(x, y, s, f, b, active);
        AddHit(x, y, s.Length, id, act);
        return s.Length;
    }

    // word-wraps text into width w; returns the number of rows used
    static int Wrapped(int x, int y, string text, int w, int fg, int bg, int maxRows = 9)
    {
        int row = 0;
        var line = new System.Text.StringBuilder();
        foreach (var word in text.Split(' '))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > w)
            {
                if (row < maxRows) scr.Text(x, y + row, line.ToString(), fg, bg, false, w);
                row++; line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) { if (row < maxRows) scr.Text(x, y + row, line.ToString(), fg, bg, false, w); row++; }
        return Math.Min(row, maxRows);
    }

    static string Spin => "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏"[(int)(clock.Elapsed.TotalSeconds * 10) % 10].ToString();

    // ---------- drawing ----------
    static void Draw()
    {
        if (scr.Resize()) iconShown = false;
        int W = scr.W, H = scr.H;
        hoverId = hits.FirstOrDefault(h => mouseY == h.Y && mouseX >= h.X && mouseX < h.X + h.W)?.Id;
        hits = new List<Hit>();
        scr.Clear(BG);
        if (W < MinW || H < MinH)
        {
            scr.Text(2, 1, "glyph", WHITE, BG, true);
            Wrapped(2, 3, $"the window is too small ({W}×{H}). make it at least {MinW}×{MinH}.", W - 4, DIM, BG);
            scr.Flush();
            iconShown = false;
            return;
        }
        walls = Library.All();
        int mx = W >= 80 ? 3 : 2;   // margin
        bool compact = H < 24;      // short windows: tabs move up, no warning row
        DrawHeader(W, mx, compact);
        DrawTabs(mx, compact ? 4 : 5);
        int top = compact ? 6 : 8, bottom = H - 3;
        if (tab == 0) DrawWallpapers(mx, top, W - 2 * mx, bottom - top);
        else DrawSettings(mx, top, W - 2 * mx, bottom - top);
        DrawFooter(W, H - 1, mx);
        scr.Flush();
        // the sixel icon sits on cells the screen buffer keeps blank; it is sent again only
        // after a full repaint has cleared it
        if (!iconShown) { scr.Raw($"\x1b[2;{mx + 1}H" + iconSixel); iconShown = true; }
    }

    // header: planet icon (4 x 3 cells, sixel, centred on row 2) and the name beside it
    static readonly string iconSixel = Logo.IconSixel(BG);
    static bool iconShown;

    static void DrawHeader(int W, int mx, bool compact)
    {
        int nameX = mx + Logo.IconCols + 2;
        scr.Text(nameX, 2, "glyph", WHITE, BG, true);

        string state = daemonUp ? Get("state", "?") : "stopped";
        string scan = Get("scan"), bake = Get("bake");
        string chip;
        if (scan != "") { var s = scan.Split(':'); string v = s.Length > 1 ? s[1] : "0"; chip = s[0] == "scan" ? $"{Spin} recording {v} s" : $"{Spin} {s[0]} {v}%"; }
        else if (scanMode) chip = "○ hidden";
        else if (bake != "") chip = $"{Spin} preparing {bake.Split(':').Last()}%";
        else chip = state switch
        {
            "live" => "● live", "paused" => "❚❚ paused", "still" => "■ still", "off" => "○ off",
            "waiting" => $"{Spin} waiting for desktop", "baking" => $"{Spin} preparing", "stopped" => "○ not running", _ => "● " + state
        };
        bool lit = state == "live" || scan != "" || bake != "";
        scr.Text(W - mx - chip.Length, 2, chip, lit ? WHITE : DIM, BG, lit);

        int room = W - mx - (nameX + 8);
        if (daemonUp)
        {
            string grid = Get("grid").Replace('x', '×'), cpu = $"cpu {Get("cpu", "0")} %", ram = $"ram {Get("ram", "0")} mb";
            string info = $"{grid}  ·  {cpu}  ·  {ram}";
            if (info.Length > room) info = $"{cpu} · {ram}";
            if (info.Length <= room) scr.Text(W - mx - info.Length, 3, info, DIM, BG);
        }
        if (Get("conflict") == "1" && !scanMode && !compact)
        {
            string warn = "wallpaper engine is running — pause it there";
            if (warn.Length > room) warn = "wallpaper engine is running";
            if (warn.Length <= room) scr.Text(W - mx - warn.Length, 4, warn, MUTED, BG);
        }
    }

    static void DrawTabs(int x, int y)
    {
        string[] names = { "Wallpapers", "Settings" };
        for (int i = 0; i < 2; i++)
        {
            string id = "tab" + i;
            bool active = tab == i, hov = Hovered(id);
            scr.Text(x, y, names[i], active ? WHITE : hov ? TEXT : DIM, BG, active);
            if (active) for (int k = 0; k < names[i].Length; k++) scr.Put(x + k, y + 1, '▔', WHITE, BG);
            int ti = i;
            AddHit(x, y, names[i].Length, id, () => { if (!scanMode) tab = ti; });
            x += names[i].Length + 4;
        }
    }

    static void DrawWallpapers(int x, int y, int w, int h)
    {
        // very narrow windows: the list takes the whole width and the preview is left out
        bool withPreview = w >= 56;
        int listW = withPreview ? Math.Clamp(w / 3, 22, 38) : Math.Min(w, 40);
        if (scanMode && !withPreview) { DrawScanPanel(x, y, w, h); return; }

        scr.Fill(x, y, listW, h, PANEL);
        int cy = y + 1;
        string active = Flower;
        bool hasCustom = walls.Any(Library.IsCustom);
        int optionsRows = withPreview ? 0 : 3;
        // when the entries do not all fit, the list scrolls to keep the selection in view
        int listEnd = y + h - 3 - optionsRows;
        int fit = Math.Max(1, listEnd - cy - (hasCustom ? 2 : 0));
        int first = selWall < walls.Count && selWall >= fit ? selWall - fit + 1 : 0;
        for (int i = first; i < walls.Count && cy < listEnd; i++)
        {
            if (i == FlowerInfo.Ids.Length && hasCustom && i > first)
            {
                if (cy + 2 >= listEnd) break;
                cy++; scr.Text(x + 2, cy++, "your own", MUTED, PANEL);
            }
            string id = walls[i];
            bool isSel = i == selWall && !scanMode, isAct = id == active, hov = Hovered("w:" + id);
            int bg = isSel ? ELEMENT : hov ? HOVER : PANEL;
            scr.Fill(x, cy, listW, 1, bg);
            if (isSel) scr.Put(x, cy, '▌', WHITE, bg);
            scr.Put(x + 2, cy, isAct ? '●' : '○', DotColor(id), bg);
            string name = Library.Name(id);
            int room = listW - 14;
            if (name.Length > room) name = name[..Math.Max(1, room - 1)] + "…";
            scr.Text(x + 4, cy, name, isAct || isSel ? WHITE : TEXT, bg, isAct);
            int ii = i;
            bool custom = Library.IsCustom(id);
            AddHit(x, cy, listW - (custom ? 4 : 0), "w:" + id, () => { if (scanMode) return; selWall = ii; Activate(walls[ii]); });
            if (isAct) scr.Text(x + listW - 10, cy, "active", DIM, bg);
            if (custom && !scanMode && (isSel || hov || confirmDelete == id))
            {
                bool conf = confirmDelete == id;
                scr.Text(x + listW - 3, cy, "×", conf ? ERROR : DIM, bg, conf);
                AddHit(x + listW - 4, cy, 3, "del:" + id, () => Delete(id));
            }
            cy++;
        }
        int sy = y + h - 2 - optionsRows;
        bool selScan = selWall >= walls.Count || scanMode, hovScan = Hovered("scan");
        int sbg = selScan ? ELEMENT : hovScan ? HOVER : PANEL;
        scr.Fill(x, sy, listW, 1, sbg);
        if (selScan) scr.Put(x, sy, '▌', WHITE, sbg);
        scr.Text(x + 2, sy, "+ scan wallpaper", selScan || hovScan ? WHITE : DIM, sbg);
        AddHit(x, sy, listW, "scan", BeginScan);

        string shown = selWall < walls.Count ? walls[selWall] : active;
        if (!withPreview)
        {
            if (optionsRows > 0) DrawOptions(x + 1, y + h - optionsRows + 1, w - 1, shown, true);
            return;
        }
        int px = x + listW + 2, pw = w - listW - 2;
        if (scanMode) { DrawScanPanel(px, y, pw, h); return; }
        int boxH = DrawPreview(px, y, pw, h - (Library.IsCustom(shown) ? 5 : 3), shown);
        DrawOptions(px + 1, y + boxH + 1, pw - 1, shown, false);
    }

    // The dot in front of a wallpaper: the flower's own colour, or for a scan the colour picked for it
    // ("auto" = the scan's main colour). It only marks the wallpaper; the wallpaper itself keeps its colours.
    static readonly Dictionary<string, int> mainColors = new();
    static int DotColor(string id)
    {
        if (!Library.IsCustom(id)) { var a = FlowerInfo.Accent(id); return Screen.Rgb(a.r, a.g, a.b); }
        if (Look.ParseHex(ColorOf(id), out float r, out float g, out float b)) return Screen.Rgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
        if (!mainColors.TryGetValue(id, out int c))
            mainColors[id] = c = Look.ParseHex(Library.MainColor(id) ?? "", out r, out g, out b) ? Screen.Rgb((int)(r * 255), (int)(g * 255), (int)(b * 255)) : DIM;
        return c;
    }

    // The real screen, scaled down: the frame has exactly the screen's 16:9 shape, so the
    // wallpaper fills it edge to edge. Returns the height of the frame in rows.
    static int DrawPreview(int x, int y, int w, int h, string id)
    {
        int pw = w - 2, ph = (h - 2) * 2;                       // pixels inside the frame (half blocks)
        if (pw * 9 / 16 <= ph) ph = pw * 9 / 16; else pw = ph * 16 / 9;
        ph &= ~1;
        if (pw < 8 || ph < 4) return 0;
        int bw = pw + 2, bh = ph / 2 + 2;
        scr.Box(x, y, bw, bh, LINE, BG, Library.Name(id).ToLowerInvariant(), DIM);
        EnsurePreviewAnim(id);
        if (anim == null)
        {
            string msg = $"{Spin} preparing …";
            scr.Text(x + Math.Max(1, (bw - msg.Length) / 2), y + bh / 2, msg, DIM, BG, false, bw - 2);
            return bh;
        }
        int fi = (int)(clock.Elapsed.TotalSeconds * anim.Kfps * SpeedValue()) % anim.Frames;   // always animated, at the chosen speed
        const string tint = "original";   // the colour setting only marks the dot; the wallpaper keeps its colours
        if (img == null || img.Length != pw * ph) { img = new int[pw * ph]; shownFrame = -1; }
        if (fi != shownFrame || tint != shownTint)
        {
            anim.Decode(fi, frame);
            light = Look.Cells(frame, anim.Cols, anim.Rows, tint, light, glyphCover);
            Look.Image(light, anim.Cols, anim.Rows, pw, ph, img);
            shownFrame = fi; shownTint = tint;
        }
        // a still picture with animation on: the same drifting band of light as the wallpaper shader
        bool wave = anim.Frames <= 1 && AnimOf(id);
        double t = clock.Elapsed.TotalSeconds * SpeedValue() / 0.7;
        int Px(int i, int px, int py)
        {
            int v = img[i];
            if (!wave) return v;
            double s = 0.5 + 0.5 * Math.Sin(((double)px / pw * 1.6 + (double)py / ph * 0.9) * 2 * Math.PI - t * 0.45);
            double k = 0.90 + 0.20 * s * s * s;
            return Screen.Rgb((int)(((v >> 16) & 255) * k), (int)(((v >> 8) & 255) * k), (int)((v & 255) * k));
        }
        for (int r = 0; r < ph / 2; r++)
            for (int c = 0; c < pw; c++)
                scr.Put(x + 1 + c, y + 1 + r, '▀', Px((2 * r) * pw + c, c, 2 * r), Px((2 * r + 1) * pw + c, c, 2 * r + 1));
        return bh;
    }

    static double SpeedValue() => speeds[SpeedIndex()].value;

    static void EnsurePreviewAnim(string id)
    {
        var grid = Get("grid").Split('x');
        if (grid.Length != 2 || !int.TryParse(grid[0], out int cols) || !int.TryParse(grid[1], out int rows)) return;
        string key = $"{id}-{cols}x{rows}";
        if (key == animKey) return;
        anim = Animation.TryLoad(Paths.CacheFile(id, cols, rows));
        animKey = anim != null ? key : null;
        frame = anim != null ? new byte[anim.CellBytes] : null;
        shownFrame = -1;
    }

    static void DrawOptions(int x, int y, int w, string id, bool compact)
    {
        int row = y;
        const int labelW = 11;
        if (Library.IsCustom(id))
        {
            scr.Text(x, row, "dot colour", DIM, BG);
            int cx = x + labelW, end = x + w;
            string cur = ColorOf(id);
            foreach (var (name, hex) in swatches)
            {
                string sid = "c:" + hex;
                bool sel = cur == hex, hov = Hovered(sid);
                if (hex == "original")
                {
                    cx += Button(cx, row, "auto", sel, sid, () => Set("color." + id, "original", "dot colour: auto")) + 2;
                    continue;
                }
                if (cx + 3 > end) break;   // narrow: fewer swatches
                Look.ParseHex(hex, out float r, out float g, out float b);
                int col = Screen.Rgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
                scr.Text(cx, row, "██", col, BG);
                if (sel || hov) { scr.Put(cx - 1, row, '[', sel ? WHITE : MUTED, BG); scr.Put(cx + 2, row, ']', sel ? WHITE : MUTED, BG); }
                string hx = hex, nm = name;
                AddHit(cx - 1, row, 4, sid, () => Set("color." + id, hx, "dot colour: " + nm));
                cx += 4;
            }
            row += compact ? 1 : 2;
        }
        scr.Text(x, row, "animation", DIM, BG);
        if (anim == null || animKey == null || !animKey.StartsWith(id + "-")) EnsurePreviewAnim(id);
        bool ours = anim != null && animKey != null && animKey.StartsWith(id + "-");
        bool own = ours && anim.Frames > 1;   // a recorded animation; a still picture gets glyph's own
        bool on = AnimOf(id);
        int ax = x + labelW;
        ax += Button(ax, row, "on", on, "a:on", () => Set("anim." + id, "1", "animation on")) + 1;
        ax += Button(ax, row, "off", !on, "a:off", () => Set("anim." + id, "0", "animation off — still picture")) + 2;
        if (ours && ax + 18 < x + w) scr.Text(ax, row, own ? "its own motion" : "glyph's light + shimmer", MUTED, BG, false, x + w - ax);
    }

    // Step 1 of a scan: glyph is hidden, the user sets up the wallpaper they want, names it
    // and confirms. Step 2 (after the click) is the actual recording, which can be cancelled.
    static void DrawScanPanel(int x, int y, int w, int h)
    {
        scr.Box(x, y, w, h, LINE, BG, "scan wallpaper", WHITE);
        int ix = x + 3, iw = w - 6, cy = y + 2, end = y + h - 1;
        string scan = Get("scan");
        if (scanRunning || scan != "")
        {
            var s = scan.Split(':');
            string phase = s[0] switch { "scan" => "recording", "convert" => "converting", "done" => "done", _ => "starting" };
            int val = s.Length > 1 && int.TryParse(s[1], out var p) ? p : 0;
            // while recording the value is seconds (how long the loop is shows only at its end), else percent
            bool rec = s[0] == "scan";
            int pct = rec ? val * 100 / 120 : val;
            scr.Text(ix, cy, rec ? $"{Spin} recording … {val} s" : $"{Spin} {phase} … {val} %", WHITE, BG, true);
            int barW = Math.Min(50, iw);
            for (int i = 0; i < barW; i++) scr.Put(ix + i, cy + 2, i < barW * pct / 100 ? '█' : '░', i < barW * pct / 100 ? TEXT : LINE, BG);
            cy += 4;
            cy += Wrapped(ix, cy, "your wallpaper is read directly, so you can keep using your pc. it records until the animation is back at its first picture — one whole loop (2 min at most).", iw, DIM, BG, Math.Max(1, end - cy - 3)) + 1;
            if (cy < end - 1) Button(ix, cy, "cancel", false, "scancancel", CancelScan);
            return;
        }
        string[] steps =
        {
            "glyph is hidden now — your normal wallpaper shows.",
            "set up the picture or animation you want, e.g. in wallpaper engine.",
            "name it and click scan.",
        };
        for (int i = 0; i < steps.Length && cy < end - 4; i++)
        {
            scr.Text(ix, cy, (i + 1).ToString(), WHITE, BG, true);
            cy += Wrapped(ix + 3, cy, steps[i], iw - 3, TEXT, BG, 2) + (h >= 18 ? 1 : 0);
        }
        if (h >= 18) cy++;
        scr.Text(ix, cy, "name", DIM, BG);
        int fw = Math.Max(8, Math.Min(34, iw - 6));
        scr.Fill(ix + 6, cy, fw, 1, ELEMENT);
        scr.Text(ix + 7, cy, scanName, WHITE, ELEMENT, false, fw - 2);
        bool blink = (int)(clock.Elapsed.TotalSeconds * 2) % 2 == 0;
        if (scanName.Length < fw - 2) scr.Put(ix + 7 + scanName.Length, cy, blink ? '█' : ' ', WHITE, ELEMENT);
        cy += 2;
        if (cy >= end) cy = end - 1;
        int bx = ix + 6;
        bx += Button(bx, cy, "scan", scanName.Trim().Length > 0, "scanok", ConfirmScan) + 2;
        Button(bx, cy, "cancel", false, "scancancel", CancelScan);
    }

    static void DrawSettings(int x, int y, int w, int h)
    {
        scr.Fill(x, y, w, h, PANEL);
        string[] labels = { "wallpaper", "speed", "pause when covered", "start with windows" };
        string[] notes = { "also sets the lock screen", "how fast the wind moves", "saves power behind full-screen windows", "starts in the tray" };
        int labelW = Math.Min(24, Math.Max(20, w / 4));
        int gap = h >= 12 ? 2 : 1;
        int cy = y + (h >= 12 ? 2 : 1);
        for (int i = 0; i < labels.Length; i++)
        {
            bool sel = selSet == i;
            int bg = sel ? ELEMENT : PANEL;
            scr.Fill(x, cy, w, 1, bg);
            if (sel) scr.Put(x, cy, '▌', WHITE, bg);
            scr.Text(x + 2, cy, labels[i], sel ? WHITE : TEXT, bg);
            int bx = x + labelW, ii = i;
            switch (i)
            {
                case 0:
                    bx += Button(bx, cy, "on", On("enabled", true), "s0on", () => { selSet = ii; Set("enabled", "1", "wallpaper on"); }) + 1;
                    bx += Button(bx, cy, "off", !On("enabled", true), "s0off", () => { selSet = ii; Set("enabled", "0", "wallpaper off — your windows wallpaper is back"); }) + 3;
                    break;
                case 1:
                    int cur = SpeedIndex();
                    for (int s = 0; s < speeds.Length; s++)
                    {
                        int ss = s;
                        bx += Button(bx, cy, speeds[s].name, cur == s, "sp" + s, () => { selSet = ii; SetSpeed(ss); }) + 1;
                    }
                    bx += 2;
                    break;
                case 2:
                    bx += Button(bx, cy, "on", On("pausecovered", true), "s2on", () => { selSet = ii; Set("pausecovered", "1"); }) + 1;
                    bx += Button(bx, cy, "off", !On("pausecovered", true), "s2off", () => { selSet = ii; Set("pausecovered", "0"); }) + 3;
                    break;
                case 3:
                    bx += Button(bx, cy, "on", On("autostart", true), "s3on", () => { selSet = ii; Set("autostart", "1", "starts with windows"); }) + 1;
                    bx += Button(bx, cy, "off", !On("autostart", true), "s3off", () => { selSet = ii; Set("autostart", "0", "no longer starts with windows"); }) + 3;
                    break;
            }
            if (bx + notes[i].Length < x + w - 1) scr.Text(bx, cy, notes[i], MUTED, bg);
            cy += gap;
        }
        cy += 1;
        if (cy >= y + h) return;
        int ax = x + 2;
        ax += Button(ax, cy, "rebuild animations", false, "rebake", () => Send("rebake", "animations are being rebuilt")) + 2;
        if (ax + 14 < x + w) Button(ax, cy, "quit glyph", false, "quit", () => { Ipc.Send("quit"); Toast("glyph quit — the still picture stays as your wallpaper", false); });
    }

    static void DrawFooter(int W, int y, int mx)
    {
        if (DateTime.Now < toastUntil)
        {
            scr.Text(mx, y, toast, toastErr ? ERROR : TEXT, BG, false, W - 2 * mx);
            return;
        }
        int x = mx;
        var hints = scanMode
            ? (scanRunning ? new[] { ("esc", "cancel") } : new[] { ("enter", "scan"), ("esc", "cancel") })
            : tab == 0
                ? new[] { ("click", "select"), ("↑↓", "move"), ("a", "animation"), ("tab", "settings"), ("q", "close") }
                : new[] { ("click", "change"), ("↑↓", "move"), ("←→", "change"), ("tab", "wallpapers"), ("q", "close") };
        foreach (var (k, label) in hints)
        {
            if (x + k.Length + label.Length + 1 > W - mx) break;
            x += scr.Text(x, y, k, TEXT, BG) + 1;
            x += scr.Text(x, y, label, MUTED, BG) + 3;
        }
    }
}
