// glyphd: lives in the tray, keeps the wallpaper running, answers the terminal UI.
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Glyph.Core;
using Microsoft.Win32;

namespace Glyph.Daemon;

static class Daemon
{
    const uint WM_TRAY = 0x8001, WM_RUN = 0x8002, WM_TIMER = 0x0113, WM_COMMAND = 0x0111, WM_WTSSESSION_CHANGE = 0x02B1;
    static readonly object gate = new();
    static Settings cfg;
    static WallpaperHost host;
    static IntPtr trayWnd, icon;
    static uint taskbarCreated;
    static bool locked;
    static readonly Dictionary<string, Animation> anims = new();
    static readonly HashSet<string> baking = new();
    static volatile string bakeName = "";
    static volatile int bakePct = -1;
    static double cpu; static long ramMb;
    static bool conflict;
    static readonly System.Collections.Concurrent.ConcurrentQueue<Action> uiQueue = new();
    static N.WndProc trayProc = TrayProc;

    [STAThread]
    static int Main(string[] args)
    {
        using var mutex = new Mutex(true, "Local\\glyph.daemon", out bool first);
        if (!first)
        {
            // already running: a second start just opens the terminal UI
            if (args.Contains("--open")) Ipc.Send("open");
            return 0;
        }
        try { N.SetPreferredAppMode(2); N.FlushMenuThemes(); } catch { }   // dark tray menu

        try
        {
            var old = Paths.OldHomes.FirstOrDefault(Directory.Exists);
            if (old != null && !Directory.Exists(Paths.Home)) Directory.Move(old, Paths.Home);
        }
        catch { }
        bool firstRun = !File.Exists(Paths.SettingsFile);
        cfg = Settings.Load();
        if (firstRun) cfg.Save();
        SyncAutostart();
        Log("start " + Environment.ProcessPath);
        // an interrupted wallpaper scan may have left the desktop icons hidden
        if (File.Exists(Path.Combine(Paths.Home, "icons-hidden-by-scan")))
            try { Process.Start(new ProcessStartInfo(Path.Combine(Paths.ExeDir, "glyph.exe"), "restore-icons") { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(5000); } catch { }

        host = new WallpaperHost(cfg, GetAnimation) { OnSnapshot = QueueStill };
        host.Start();
        CreateTray();
        new Thread(PipeServer) { IsBackground = true, Name = "glyph-ipc" }.Start();
        StartBaker();
        if (args.Contains("--open")) OpenTerminal();

        while (N.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            N.TranslateMessage(ref msg);
            N.DispatchMessage(ref msg);
        }
        host.Stop();
        RemoveTray();
        return 0;
    }

    // ---------- animations / baking ----------
    static Animation GetAnimation(string flower, int cols, int rows)
    {
        lock (gate)
        {
            if (anims.TryGetValue(flower, out var a) && a.Cols == cols && a.Rows == rows) return a;
            a = Animation.TryLoad(Paths.CacheFile(flower, cols, rows));
            if (a != null) { anims.Clear(); anims[flower] = a; return a; }   // keep only the one on screen
            if (!Library.IsCustom(flower) && baking.Add(flower)) bakeQueue.Add(flower);
            return null;
        }
    }

    static readonly System.Collections.Concurrent.BlockingCollection<string> bakeQueue = new();
    static void StartBaker()
    {
        // the current flower first, then the others so the terminal UI can preview them
        lock (gate) foreach (var f in FlowerInfo.Ids) if (f != cfg.Flower && baking.Add(f)) bakeQueue.Add(f);
        new Thread(() =>
        {
            foreach (var f in bakeQueue.GetConsumingEnumerable())
            {
                string path = Paths.CacheFile(f, host.Cols, host.Rows);
                try
                {
                    if (!File.Exists(path))
                    {
                        // Bake in a separate short-lived process: the heavy 3D work and its
                        // memory never touch the tray daemon, which stays small all day.
                        bakeName = f; bakePct = 0;
                        var sw = Stopwatch.StartNew();
                        var psi = new ProcessStartInfo(Path.Combine(Paths.ExeDir, "glyph.exe"), $"bake {f} {host.Cols} {host.Rows} --progress")
                        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                        using var p = Process.Start(psi);
                        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                        string line;
                        while ((line = p.StandardOutput.ReadLine()) != null)
                            if (line.StartsWith("progress ") && int.TryParse(line[9..], out var pct)) bakePct = pct;
                        p.WaitForExit();
                        Log($"baked {f} in {sw.Elapsed.TotalSeconds:0.0}s (exit {p.ExitCode})");
                    }
                }
                catch (Exception e) { Log("bake " + f + ": " + e.Message); }
                finally
                {
                    lock (gate) baking.Remove(f);
                    bakePct = -1; bakeName = "";
                    host.AnimationReady();
                    RunOnUi(() => N.TrimMemory());
                }
            }
        }) { IsBackground = true, Name = "glyph-bake", Priority = ThreadPriority.Lowest }.Start();
    }

    // ---------- settings ----------
    static string Apply(string key, string value)
    {
        lock (gate)
        {
            bool wasEnabled = cfg.Enabled;
            if (!cfg.Set(key, value)) return "error=unknown setting";
            cfg.Save();
            if (key == "autostart") SyncAutostart();
            // turned off: the user's own wallpaper and lock screen come back; on again: a new still
            if (key == "enabled" && wasEnabled && !cfg.Enabled) { SetPendingStill(null); RunHelper("restore-wallpaper", ""); host.ResetSnapshot(); }
            if (key == "enabled" && !wasEnabled && cfg.Enabled) host.ResetSnapshot();
            host.Apply(cfg);
        }
        RunOnUi(UpdateTip);
        return Status();
    }

    // Start with Windows through a scheduled task "at logon": it runs right away, unlike the Run
    // key, which Windows delays and on some PCs skips. No admin rights needed for one's own logon.
    const string TaskName = "glyph";
    static void SyncAutostart()
    {
        bool on; lock (gate) on = cfg.Autostart;
        string exe = Environment.ProcessPath;
        new Thread(() =>
        {
            try
            {
                // entries of earlier versions
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    foreach (var n in new[] { "Glyph", "Tylos", "Meteor", "Bloom" }) k?.DeleteValue(n, false);
                if (!on) { Schtasks($"/delete /tn {TaskName} /f"); return; }
                // already there for this exe: nothing to do
                string current = Schtasks($"/query /tn {TaskName} /xml");
                if (current.Contains(System.Security.SecurityElement.Escape(exe), StringComparison.OrdinalIgnoreCase)) return;
                string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
                string E(string s) => System.Security.SecurityElement.Escape(s);
                string xml = $"""
                    <?xml version="1.0" encoding="UTF-16"?>
                    <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                      <RegistrationInfo><Description>glyph – animated ASCII wallpaper</Description></RegistrationInfo>
                      <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{E(user)}</UserId></LogonTrigger></Triggers>
                      <Principals><Principal id="Author"><UserId>{E(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
                      <Settings>
                        <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                        <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                        <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                        <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                        <Priority>5</Priority>
                      </Settings>
                      <Actions Context="Author"><Exec><Command>{E(exe)}</Command></Exec></Actions>
                    </Task>
                    """;
                string tmp = Path.Combine(Path.GetTempPath(), "glyph-task.xml");
                File.WriteAllText(tmp, xml, Encoding.Unicode);
                Log("autostart: " + Schtasks($"/create /tn {TaskName} /xml \"{tmp}\" /f").Trim());
                try { File.Delete(tmp); } catch { }
            }
            catch (Exception e) { Log("autostart: " + e.Message); }
        }) { IsBackground = true, Name = "glyph-autostart" }.Start();
    }

    static string Schtasks(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi);
        string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(10000);
        return o;
    }

    // ---------- the still as real Windows wallpaper ----------
    // Like Wallpaper Engine: the real Windows wallpaper is always a still of what glyph shows. Task view,
    // the lock screen, the moment before glyph starts and the desktop after quitting all show the same
    // picture. It is set a second after the last switch, so fast clicking does not queue work. Windows
    // briefly lays the new picture over glyph while it changes; it is the same picture, so nothing shows.
    static string pendingStill;
    static Timer stillTimer;

    static void QueueStill(string path)
    {
        SetPendingStill(path);
        stillTimer ??= new Timer(_ =>
        {
            string p; lock (gate) { p = pendingStill; pendingStill = null; }
            if (p != null && File.Exists(p)) { ownChangeUntil = DateTime.UtcNow.AddSeconds(5); host.Guard(4); RunHelper("apply-wallpaper", $"\"{p}\""); }
        });
        stillTimer.Change(1000, Timeout.Infinite);
    }

    static void SetPendingStill(string path) { lock (gate) pendingStill = path; }

    // The user picked a wallpaper in Windows' own settings while glyph runs: glyph does not fight it.
    // The picture becomes "the user's own" that comes back when glyph is turned off.
    static DateTime ownChangeUntil;
    static void OnWallpaperChangedBySomeone()
    {
        if (DateTime.UtcNow < ownChangeUntil) return;   // that was glyph itself
        var sb = new StringBuilder(520);
        N.SystemParametersInfo(0x73 /*SPI_GETDESKWALLPAPER*/, 520, sb, 0);
        string now = sb.ToString();
        if (now.StartsWith(Paths.Home, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(now).StartsWith("wallpaper-")) return;   // one of glyph's stills
        if (Path.GetFileName(now).StartsWith("TranscodedWallpaper", StringComparison.OrdinalIgnoreCase)) return;   // windows' cached copy, mid-change
        Log("wallpaper chosen in windows settings: " + (now.Length > 0 ? now : "(solid colour)"));
        RunHelper("adopt-original", "");
    }

    // glyph.exe does the jobs that need more than the daemon should carry (WinRT for the lock screen)
    static void RunHelper(string command, string args, bool wait = false)
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo(Path.Combine(Paths.ExeDir, "glyph.exe"), $"{command} {args}".Trim()) { UseShellExecute = false, CreateNoWindow = true });
            if (wait) p?.WaitForExit(15000);
        }
        catch (Exception e) { Log(command + ": " + e.Message); }
    }

    static string Status()
    {
        var kv = new List<KeyValuePair<string, string>>();
        lock (gate) kv.AddRange(cfg.Pairs());
        kv.Add(new("state", host.State));
        kv.Add(new("cpu", cpu.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
        kv.Add(new("ram", ramMb.ToString()));
        kv.Add(new("grid", $"{host.Cols}x{host.Rows}"));
        kv.Add(new("bake", bakePct >= 0 ? $"{bakeName}:{bakePct}" : ""));
        kv.Add(new("frames", host.FramesDrawn.ToString()));
        kv.Add(new("conflict", conflict ? "1" : "0"));
        kv.Add(new("pid", Environment.ProcessId.ToString()));
        kv.Add(new("scan", scanState));
        kv.Add(new("scanprep", scanPrep ? "1" : "0"));
        return Ipc.Format(kv);
    }

    // ---------- IPC ----------
    static void PipeServer()
    {
        while (true)
        {
            try
            {
                using var s = new NamedPipeServerStream(Paths.PipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte);
                s.WaitForConnection();
                var r = new StreamReader(s, Encoding.UTF8);
                string line = r.ReadLine() ?? "";
                string reply = Handle(line.Trim());
                var b = Encoding.UTF8.GetBytes(reply + "\n");
                s.Write(b, 0, b.Length);
                s.Flush();
                s.WaitForPipeDrain();
            }
            catch (Exception e) { Log("ipc: " + e.Message); Thread.Sleep(200); }
        }
    }

    static string Handle(string line)
    {
        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return Status();
        switch (parts[0])
        {
            case "status": return Status();
            case "set" when parts.Length == 3: return Apply(parts[1], parts[2]);
            case "open": RunOnUi(OpenTerminal); return Status();
            case "quit": RunOnUi(() => N.PostQuitMessage(0)); return "ok=1";
            case "scanprep": scanPrep = true; host.SetHidden(true); return Status();
            case "scancancel":
                scanPrep = false;
                if (scanState != "") { scanCancelled = true; try { scanProc?.Kill(true); } catch { } }
                else host.SetHidden(false);
                return Status();
            case "scan" when parts.Length >= 2: return StartScan(line[5..].Trim());
            case "delete" when parts.Length == 2:
                if (!Library.IsCustom(parts[1])) return "error=only your own wallpapers can be deleted";
                lock (gate)
                {
                    anims.Remove(parts[1]);
                    Library.Delete(parts[1]);
                    cfg.Colors.Remove(parts[1]); cfg.Anim.Remove(parts[1]);
                    if (cfg.Flower == parts[1]) cfg.Flower = "rose";
                    cfg.Save(); host.Apply(cfg);
                }
                return Status();
            case "rebake":
                lock (gate)
                {
                    anims.Clear();
                    foreach (var f in FlowerInfo.Ids) { try { File.Delete(Paths.CacheFile(f, host.Cols, host.Rows)); } catch { } if (baking.Add(f)) bakeQueue.Add(f); }
                }
                host.AnimationReady();
                return Status();
        }
        return "error=unknown command";
    }

    // ---------- wallpaper scanner ----------
    // Hides the glyph wallpaper, lets "glyph scan" record the desktop until the picture
    // repeats, then switches to the new wallpaper.
    static volatile string scanState = "";
    static volatile bool scanPrep, scanCancelled;
    static volatile Process scanProc;
    static string StartScan(string name)
    {
        name = new string(name.Where(c => !char.IsControl(c) && c != ';' && c != '=').ToArray()).Trim();
        if (name.Length == 0) return "error=please enter a name";
        if (scanState != "") return "error=a scan is already running";
        scanState = "start:0"; scanCancelled = false;
        string id = Library.NewId(name);
        new Thread(() =>
        {
            try
            {
                host.SetHidden(true);
                Thread.Sleep(700);
                var psi = new ProcessStartInfo(Path.Combine(Paths.ExeDir, "glyph.exe"), $"scan {id} {host.Cols} {host.Rows} --progress")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                psi.Environment["GLYPH_NAME"] = name;
                using var p = Process.Start(psi);
                scanProc = p;
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                    if (line.StartsWith("progress ")) scanState = line[9..];
                p.WaitForExit();
                Log($"scan {id} exit {p.ExitCode}{(scanCancelled ? " (cancelled)" : "")}");
                if (scanCancelled)
                {
                    // a killed scan may have left icons hidden or half a file behind
                    RunHelper("restore-icons", "", wait: true);
                    lock (gate) Library.Delete(id);
                }
                else if (p.ExitCode == 0 && Library.Exists(id)) Apply("flower", id);
            }
            catch (Exception e) { Log("scan: " + e.Message); }
            finally { scanProc = null; scanPrep = false; host.SetHidden(false); scanState = ""; }
        }) { IsBackground = true, Name = "glyph-scan" }.Start();
        return Status();
    }

    static void RunOnUi(Action a) { uiQueue.Enqueue(a); N.PostMessage(trayWnd, WM_RUN, IntPtr.Zero, IntPtr.Zero); }

    // ---------- tray ----------
    static void CreateTray()
    {
        var hinst = N.GetModuleHandle(IntPtr.Zero);
        var wc = new N.WNDCLASSEX { cbSize = Marshal.SizeOf<N.WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(trayProc), hInstance = hinst, lpszClassName = "GlyphTray" };
        N.RegisterClassEx(ref wc);
        trayWnd = N.CreateWindowEx(0, "GlyphTray", "glyph", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hinst, IntPtr.Zero);
        taskbarCreated = N.RegisterWindowMessage("TaskbarCreated");
        N.WTSRegisterSessionNotification(trayWnd, 0);
        N.SetTimer(trayWnd, (IntPtr)1, 1000, IntPtr.Zero);
        icon = LoadTrayIcon();
        AddTray();
    }

    static IntPtr LoadTrayIcon()
    {
        string ico = Path.Combine(Paths.ExeDir, "glyph.ico");
        int sz = N.GetSystemMetrics(49 /*SM_CXSMICON*/);
        return LoadImage(IntPtr.Zero, ico, 1, sz, sz, 0x10 /*LOADFROMFILE*/);
    }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr h, string name, uint type, int cx, int cy, uint f);

    static N.NOTIFYICONDATA Nid() => new()
    {
        cbSize = Marshal.SizeOf<N.NOTIFYICONDATA>(), hWnd = trayWnd, uID = 1, uFlags = 0x1 | 0x2 | 0x4,
        uCallbackMessage = WM_TRAY, hIcon = icon, szTip = TipText()
    };
    static string TipText() { lock (gate) return $"glyph · {Library.Name(cfg.Flower)} · {(cfg.Enabled ? (cfg.AnimFor(cfg.Flower) ? "animated" : "still") : "off")}"; }
    // right after logon the taskbar may not be there yet: Tick() keeps trying until it is
    static bool trayShown;
    static void AddTray() { var d = Nid(); trayShown = N.Shell_NotifyIcon(0, ref d); if (!trayShown) { N.Shell_NotifyIcon(2, ref d); trayShown = N.Shell_NotifyIcon(0, ref d); } }
    static void UpdateTip() { var d = Nid(); N.Shell_NotifyIcon(1, ref d); }
    static void RemoveTray() { var d = Nid(); N.Shell_NotifyIcon(2, ref d); }

    static IntPtr TrayProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        if (m == taskbarCreated && taskbarCreated != 0) { AddTray(); host.Recreate(); return IntPtr.Zero; }
        switch (m)
        {
            case WM_TRAY:
                int ev = (int)l & 0xFFFF;
                if (ev == 0x0202 /*LBUTTONUP*/) OpenTerminal();
                else if (ev == 0x0205 /*RBUTTONUP*/) ShowMenu();
                return IntPtr.Zero;
            case WM_RUN:
                while (uiQueue.TryDequeue(out var a)) { try { a(); } catch (Exception e) { Log("ui: " + e); } }
                return IntPtr.Zero;
            case WM_TIMER: Tick(); return IntPtr.Zero;
            case WM_WTSSESSION_CHANGE:
                if ((int)w == 7) locked = true;
                else if ((int)w == 8) locked = false;
                Tick();
                return IntPtr.Zero;
            case 0x0011: /*WM_QUERYENDSESSION*/ return (IntPtr)1;
            case 0x001A: /*WM_SETTINGCHANGE*/ if ((int)w == 0x14 /*SPI_SETDESKWALLPAPER*/) OnWallpaperChangedBySomeone(); break;
            case 0x007E: /*WM_DISPLAYCHANGE*/ host.Recreate(); return IntPtr.Zero;
        }
        return N.DefWindowProc(h, m, w, l);
    }

    static void ShowMenu()
    {
        // everything else lives in the app; the tray only opens it or quits
        IntPtr menu = N.CreatePopupMenu();
        const uint STR = 0, SEP = 0x800;
        N.AppendMenu(menu, STR, 1, "Open glyph");
        N.AppendMenu(menu, SEP, IntPtr.Zero, null);
        N.AppendMenu(menu, STR, 99, "Quit");
        N.GetCursorPos(out var pt);
        N.SetForegroundWindow(trayWnd);
        int cmd = N.TrackPopupMenuEx(menu, 0x100 /*RETURNCMD*/ | 0x8 /*BOTTOMALIGN*/, pt.x, pt.y, trayWnd, IntPtr.Zero);
        N.DestroyMenu(menu);
        switch (cmd)
        {
            case 1: OpenTerminal(); break;
            case 99: N.PostQuitMessage(0); break;
        }
    }

    static void OpenTerminal()
    {
        string tui = Path.Combine(Paths.ExeDir, "glyph.exe");
        try
        {
            var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
            if (File.Exists(wt))
            {
                bool profile = EnsureTerminalProfile();
                // the command line is passed too: if Windows Terminal was already running it has
                // not loaded the profile yet, and must still start glyph (not a plain shell)
                string args = profile ? $"-w new new-tab -p \"glyph\" --title glyph \"{tui}\"" : $"-w new new-tab --title glyph \"{tui}\"";
                Process.Start(new ProcessStartInfo(wt, args) { UseShellExecute = true });
            }
            else
                Process.Start(new ProcessStartInfo(tui) { UseShellExecute = true });
        }
        catch (Exception e) { Log("open: " + e.Message); }
    }

    // A Windows Terminal profile for the UI (larger font, glyph's background, icon, title),
    // installed as a settings fragment so the user's own settings stay untouched.
    static bool EnsureTerminalProfile()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows Terminal", "Fragments", "glyph");
            Directory.CreateDirectory(dir);
            try { var old = Path.Combine(Path.GetDirectoryName(dir)!, "meteor"); if (Directory.Exists(old)) Directory.Delete(old, true); } catch { }
            string J(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string exe = Path.Combine(Paths.ExeDir, "glyph.exe"), ico = Path.Combine(Paths.ExeDir, "glyph.ico");
            string json = $$"""
                {
                  "profiles": [
                    {
                      "guid": "{9b2e7d41-58c3-4a0f-b6d2-7e3f1c8a4d27}",
                      "name": "glyph",
                      "commandline": "\"{{J(exe)}}\"",
                      "startingDirectory": "{{J(Paths.ExeDir.TrimEnd('\\'))}}",
                      "icon": "{{J(ico)}}",
                      "font": { "face": "Cascadia Mono" },
                      "background": "#0B0B0B",
                      "padding": "14",
                      "tabTitle": "glyph",
                      "suppressApplicationTitle": true,
                      "closeOnExit": "always",
                      "scrollbarState": "hidden"
                    }
                  ]
                }
                """;
            string file = Path.Combine(dir, "glyph.json");
            if (!File.Exists(file) || File.ReadAllText(file) != json) File.WriteAllText(file, json);
            return true;
        }
        catch (Exception e) { Log("terminal profile: " + e.Message); return false; }
    }

    // ---------- once a second: pause logic + stats ----------
    static TimeSpan lastCpu; static DateTime lastWall = DateTime.UtcNow; static int tickN;
    static void Tick()
    {
        bool pauseCovered; lock (gate) pauseCovered = cfg.PauseCovered;
        host.SetCovered(locked || (pauseCovered && DesktopCovered()));
        if (!trayShown) AddTray();

        var p = Process.GetCurrentProcess();
        var now = DateTime.UtcNow;
        double wall = (now - lastWall).TotalSeconds;
        if (wall > 0.2) cpu = (p.TotalProcessorTime - lastCpu).TotalSeconds / wall / Environment.ProcessorCount * 100;
        lastCpu = p.TotalProcessorTime; lastWall = now;
        ramMb = p.WorkingSet64 / (1024 * 1024);
        if (++tickN % 5 == 1)
            conflict = Process.GetProcessesByName("wallpaper64").Length + Process.GetProcessesByName("wallpaper32").Length + Process.GetProcessesByName("Lively").Length > 0;
        if (tickN == 5 || tickN % 600 == 0) N.TrimMemory();
    }

    static readonly string[] desktopClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "GlyphTray", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland" };
    static bool DesktopCovered()
    {
        IntPtr fg = N.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        IntPtr root = N.GetAncestor(fg, 2);
        // the desktop itself is in front: never covered. (Windows reports "D3D fullscreen"
        // for our own full-screen OpenGL window, so that flag alone is not trusted.)
        if (Array.IndexOf(desktopClasses, N.ClassOf(root)) >= 0) return false;
        if (N.SHQueryUserNotificationState(out int st) == 0 && st == 4) return true;   // presentation mode
        if (!N.IsWindowVisible(root) || N.IsIconic(root)) return false;
        var mon = WallpaperHost.PrimaryMonitor();
        if (N.MonitorFromWindow(root, 2) != N.MonitorFromPoint(new N.POINT(), 1)) return false;
        if (N.IsZoomed(root)) return true;
        N.GetWindowRect(root, out var r);
        return r.l <= mon.l && r.t <= mon.t && r.r >= mon.r && r.b >= mon.b;
    }

    // ---------- log ----------
    static readonly object logGate = new();
    public static void Log(string s)
    {
        try
        {
            lock (logGate)
            {
                Directory.CreateDirectory(Paths.Local);
                var fi = new FileInfo(Paths.LogFile);
                if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
                File.AppendAllText(Paths.LogFile, $"{DateTime.Now:HH:mm:ss} {s}\n");
            }
        }
        catch { }
    }
}
