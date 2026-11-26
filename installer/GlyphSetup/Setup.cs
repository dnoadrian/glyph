using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace GlyphSetup;

/// <summary>
/// Per-user install of glyph. The app files are a zip appended to this exe:
/// [setup exe][payload zip][8-byte payload length][8-byte magic "GLYPHPKG"].
/// The same exe without the payload is copied into the install folder as the uninstaller.
/// When the setup can reach GitHub it installs the newest release instead of its own copy.
/// </summary>
static class Setup
{
    public const string AppName = "glyph";
    const string Magic = "GLYPHPKG";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\glyph";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ZipAsset = "glyph-win-x64.zip";

    static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "glyph");
    /// <summary>The tray program (keeps the wallpaper running); the terminal UI is glyph.exe next to it.</summary>
    public static string AppExe => Path.Combine(InstallDir, "glyphd.exe");
    static string UiExe => Path.Combine(InstallDir, "glyph.exe");
    static string UninstallerExe => Path.Combine(InstallDir, "Uninstall.exe");
    static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
    static string UserData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".glyph");
    static string Fragments => Path.Combine(LocalAppData, "Microsoft", "Windows Terminal", "Fragments");
    public static string SelfPath => Process.GetCurrentProcess().MainModule!.FileName;

    /// <summary>Appends a line to %TEMP%\GlyphSetup.log (what the setup did, for when something goes wrong).</summary>
    public static void Log(string s) { try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "GlyphSetup.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine); } catch { } }

    /// <summary>Offset and length of the appended payload, or null when this exe carries none (the uninstaller).</summary>
    public static (long Offset, long Length)? FindPayload()
    {
        using var fs = File.OpenRead(SelfPath);
        if (fs.Length < 16) return null;
        fs.Seek(-16, SeekOrigin.End);
        var trailer = new byte[16];
        fs.Read(trailer, 0, 16);
        if (Encoding.ASCII.GetString(trailer, 8, 8) != Magic) return null;
        long len = BitConverter.ToInt64(trailer, 0);
        long offset = fs.Length - 16 - len;
        return offset > 0 ? (offset, len) : null;
    }

    // ---- earlier versions of the same program (tylos, and tylos run straight from a build folder) ----
    static string OldInstallDir => Path.Combine(LocalAppData, "Programs", "Tylos");
    static readonly string[] OldProcesses = { "tylosd", "tylos" };

    /// <summary>A tylosd.exe the old autostart entry points at, outside any install folder (a build folder).</summary>
    static string? OldBuildExe
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(RunKey);
                var v = (k?.GetValue("Tylos") as string)?.Trim('"');
                if (string.IsNullOrEmpty(v) || !File.Exists(v) || !Path.GetFileName(v).Equals("tylosd.exe", StringComparison.OrdinalIgnoreCase)) return null;
                return Path.GetDirectoryName(v)!.Equals(OldInstallDir, StringComparison.OrdinalIgnoreCase) ? null : v;
            }
            catch { return null; }
        }
    }

    static bool OldVersionPresent => Directory.Exists(OldInstallDir) || OldBuildExe != null;

    public static bool IsInstalled => File.Exists(AppExe) || OldVersionPresent;

    // ---- newest version from GitHub ----
    /// <summary>"owner/repo" whose GitHub releases carry glyph-win-x64.zip (update-repo.txt at build time).</summary>
    static string? Repo
    {
        get
        {
            try
            {
                using var s = typeof(Setup).Assembly.GetManifestResourceStream("update-repo.txt");
                if (s == null) return null;
                using var r = new StreamReader(s);
                var repo = r.ReadToEnd().Trim();
                return repo.Contains("/") ? repo : null;
            }
            catch { return null; }
        }
    }

    /// <summary>Version of the app inside this setup (version.txt in the payload).</summary>
    public static Version BundledVersion
    {
        get
        {
            try
            {
                var payload = FindPayload();
                if (payload == null) return new Version(0, 0);
                using var fs = File.OpenRead(SelfPath);
                using var zip = new ZipArchive(new SubStream(fs, payload.Value.Offset, payload.Value.Length), ZipArchiveMode.Read);
                using var r = new StreamReader(zip.GetEntry("version.txt")!.Open());
                return Version.Parse(r.ReadToEnd().Trim());
            }
            catch { return new Version(0, 0); }
        }
    }

    /// <summary>
    /// Looks for a newer glyph on GitHub and downloads it (progress 0..1). Returns the zip, or null when this
    /// setup already has the newest version, no update source is set, or there is no internet.
    /// </summary>
    static string? DownloadNewest(Action<double, string> progress)
    {
        // GLYPH_SETUP_FEED: a test server standing in for GitHub's "latest release" API
        var feed = Environment.GetEnvironmentVariable("GLYPH_SETUP_FEED");
        var repo = Repo;
        if (repo == null && feed == null) return null;
        try
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            progress(0, "Looking for the newest version…");
            var api = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(feed ?? $"https://api.github.com/repos/{repo}/releases/latest");
            api.UserAgent = "GlyphSetup";
            api.Accept = "application/vnd.github+json";
            api.Timeout = 8000;
            string json;
            using (var res = api.GetResponse())
            using (var r = new StreamReader(res.GetResponseStream()!)) json = r.ReadToEnd();
            var tag = System.Text.RegularExpressions.Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([0-9.]+)\"").Groups[1].Value;
            var url = System.Text.RegularExpressions.Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+" + ZipAsset.Replace(".", "\\.") + ")\"").Groups[1].Value;
            if (!Version.TryParse(tag, out var latest) || url.Length == 0 || latest <= BundledVersion) return null;

            var file = Path.Combine(Path.GetTempPath(), $"glyph-{latest}.zip");
            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            req.UserAgent = "GlyphSetup";
            req.Timeout = 15000;
            using (var res = req.GetResponse())
            using (var src = res.GetResponseStream()!)
            using (var dst = File.Create(file))
            {
                long total = Math.Max(1, res.ContentLength), done = 0;
                var buffer = new byte[1 << 16];
                int n;
                while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                {
                    dst.Write(buffer, 0, n);
                    done += n;
                    progress((double)done / total, $"Downloading glyph {latest}… {done * 100 / total} %");
                }
            }
            Log("downloaded " + latest);
            return file;
        }
        catch (Exception e) { Log("update check: " + e.Message); return null; } // offline: the copy inside this setup is installed
    }

    /// <summary>Asks the tray program to quit (it removes its wallpaper window), then makes sure nothing is left running.</summary>
    static void StopRunningApp()
    {
        Log("stopping glyph");
        foreach (var pipeName in new[] { "glyph.ipc", "tylos.ipc" })
            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
                pipe.Connect(800);
                var b = Encoding.UTF8.GetBytes("quit\n");
                pipe.Write(b, 0, b.Length);
                pipe.Flush();
                new StreamReader(pipe, Encoding.UTF8).ReadLine();   // the reply; the daemon quits right after
            }
            catch { } // not running
        foreach (var name in new[] { "glyphd", "glyph" }.Concat(OldProcesses))
            foreach (var p in Process.GetProcessesByName(name))
                try { if (!p.WaitForExit(name.EndsWith("d") ? 4000 : 0)) p.Kill(); p.WaitForExit(3000); } catch { }
    }

    static void RunUi(string exe, string args, int waitMs)
    {
        if (!File.Exists(exe)) return;
        try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(waitMs); } catch { }
    }

    public static void Install(bool desktopShortcut, Action<double, string> progress)
    {
        var report = progress;
        string last = "";
        progress = (p, t) => { if (t != last) Log(last = t); report(p, t); };
        var payload = FindPayload() ?? throw new InvalidOperationException("This setup file is damaged. Please download it again.");

        // the newest release first (the first ~40 % of the bar), the copy inside this setup when there is none
        var downloaded = DownloadNewest((p, text) => progress(0.4 * p, text));
        double from = downloaded != null ? 0.44 : 0.05, span = downloaded != null ? 0.44 : 0.80;
        progress(Math.Max(0.02, from - 0.03), "Closing glyph…");
        StopRunningApp();
        RemoveOldVersion();

        progress(from, "Removing the previous version…");
        if (Directory.Exists(InstallDir))
            foreach (var entry in Directory.EnumerateFileSystemEntries(InstallDir))
                try { if (Directory.Exists(entry)) Directory.Delete(entry, true); else File.Delete(entry); } catch { }
        Directory.CreateDirectory(InstallDir);

        string version = "1.0.0";
        using (var fs = File.OpenRead(downloaded ?? SelfPath))
        using (var zip = new ZipArchive(downloaded != null ? fs : new SubStream(fs, payload.Offset, payload.Length), ZipArchiveMode.Read))
        {
            try { using var vr = new StreamReader(zip.GetEntry("version.txt")!.Open()); version = vr.ReadToEnd().Trim(); } catch { }
            var files = zip.Entries.Where(e => e.Name.Length > 0).ToList();
            long total = Math.Max(1, files.Sum(e => e.Length)), done = 0;
            foreach (var e in files)
            {
                var target = Path.GetFullPath(Path.Combine(InstallDir, e.FullName));
                if (!target.StartsWith(InstallDir, StringComparison.OrdinalIgnoreCase)) continue; // never write outside the install folder
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, true);
                done += e.Length;
                progress(from + 0.03 + span * done / total, "Copying files…");
            }
        }
        if (downloaded != null) try { File.Delete(downloaded); } catch { }

        progress(0.92, "Adding the uninstaller…");
        using (var src = File.OpenRead(SelfPath))
        using (var dst = File.Create(UninstallerExe))
        {
            var buffer = new byte[81920];
            long left = payload.Offset;
            while (left > 0)
            {
                int n = src.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (n <= 0) break;
                dst.Write(buffer, 0, n); left -= n;
            }
        }

        progress(0.95, "Creating shortcuts…");
        CreateShortcut(StartMenuLink);
        if (desktopShortcut) CreateShortcut(DesktopLink); else TryDelete(DesktopLink);

        progress(0.98, "Registering glyph with Windows…");
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayIcon", AppExe + ",0");
            key.SetValue("DisplayVersion", version);
            key.SetValue("Publisher", AppName);
            key.SetValue("InstallLocation", InstallDir);
            key.SetValue("UninstallString", $"\"{UninstallerExe}\" /uninstall");
            key.SetValue("EstimatedSize", (int)(DirSize(InstallDir) / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        // (starting with Windows is set up by glyph itself, as a logon task, on its first start)
        progress(1, $"glyph {version} is installed.");
    }

    public static void Uninstall(bool removeUserData, Action<double, string> progress)
    {
        var report = progress;
        string last = "";
        progress = (p, t) => { if (t != last) Log(last = t); report(p, t); };
        progress(0.1, "Closing glyph…");
        StopRunningApp();
        // put back the user's own wallpaper + lock screen and any desktop icons a scan left hidden,
        // while the program that knows how is still here
        progress(0.2, "Bringing your wallpaper back…");
        RunUi(UiExe, "restore-icons", 8000);
        RunUi(UiExe, "restore-wallpaper", 15000);

        progress(0.35, "Removing autostart and shortcuts…");
        RunSchtasks("/delete /tn glyph /f");
        TryDelete(StartMenuLink);
        TryDelete(DesktopLink);
        try { var f = Path.Combine(Fragments, "glyph"); if (Directory.Exists(f)) Directory.Delete(f, true); } catch { }
        RemoveOldVersion();

        progress(0.5, "Removing files…");
        for (int i = 0; i < 20 && Directory.Exists(InstallDir); i++)
        {
            try { Directory.Delete(InstallDir, true); } catch { System.Threading.Thread.Sleep(500); }
        }
        if (Directory.Exists(InstallDir)) throw new IOException("Some files are still in use. Close glyph and try again.");

        if (removeUserData)
        {
            progress(0.8, "Removing settings and scans…");
            try { if (Directory.Exists(UserData)) Directory.Delete(UserData, true); } catch { }
        }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        progress(1, "glyph has been removed.");
    }

    /// <summary>Everything an earlier version (tylos, meteor, bloom) left: program folders, autostart, shortcuts, registration.</summary>
    static void RemoveOldVersion()
    {
        var build = OldBuildExe;
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, true);
            foreach (var n in new[] { "Tylos", "Meteor", "Bloom", "Glyph" }) run?.DeleteValue(n, false);
        }
        catch { }
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Tylos.lnk"));
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Tylos.lnk"));
        foreach (var f in new[] { "tylos", "meteor" })
            try { var d = Path.Combine(Fragments, f); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Tylos", false); } catch { }
        for (int i = 0; i < 10 && Directory.Exists(OldInstallDir); i++)
            try { Directory.Delete(OldInstallDir, true); } catch { System.Threading.Thread.Sleep(400); }
        if (build != null) RemoveBuildFolder(build);
    }

    /// <summary>
    /// Deletes the build folder an older version ran from, but only when it holds nothing except that program's
    /// own files, then its parent folder when that is left empty.
    /// </summary>
    static void RemoveBuildFolder(string exe)
    {
        try
        {
            var dir = Path.GetDirectoryName(exe)!;
            bool ours = Directory.EnumerateFiles(dir).All(f =>
            {
                var n = Path.GetFileName(f).ToLowerInvariant();
                return n.StartsWith("tylos") || n.StartsWith("bloom.core") || n.StartsWith("glyph");
            }) && !Directory.EnumerateDirectories(dir).Any();
            if (!ours) { Log("left old build folder (other files inside): " + dir); return; }
            for (int i = 0; i < 10 && Directory.Exists(dir); i++)
                try { Directory.Delete(dir, true); } catch { System.Threading.Thread.Sleep(400); }
            var parent = Path.GetDirectoryName(dir);
            if (parent != null && Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
        }
        catch (Exception e) { Log("old build folder: " + e.Message); }
    }

    static void RunSchtasks(string args)
    {
        try { Process.Start(new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(10000); } catch { }
    }

    /// <summary>The uninstaller lives in the folder it deletes, so it hands over to a copy in %TEMP%.</summary>
    public static bool RelaunchFromTempIfNeeded(string[] args)
    {
        var self = SelfPath;
        if (!Path.GetDirectoryName(self)!.Equals(InstallDir, StringComparison.OrdinalIgnoreCase)) return false;
        var temp = Path.Combine(Path.GetTempPath(), "GlyphUninstall.exe");
        File.Copy(self, temp, true);
        // the copy waits for this process to exit, otherwise Uninstall.exe is still locked when the folder is deleted
        Process.Start(new ProcessStartInfo(temp, string.Join(" ", args) + " /parent:" + Process.GetCurrentProcess().Id) { UseShellExecute = false });
        return true;
    }

    public static void WaitForParent(string[] args)
    {
        var arg = args.FirstOrDefault(a => a.StartsWith("/parent:", StringComparison.OrdinalIgnoreCase));
        if (arg == null || !int.TryParse(arg.Substring(8), out int pid)) return;
        try { Process.GetProcessById(pid).WaitForExit(15000); } catch { } // already gone
    }

    /// <summary>Starts the tray program and opens the terminal UI.</summary>
    public static void Launch() { try { Process.Start(new ProcessStartInfo(AppExe, "--open") { UseShellExecute = true, WorkingDirectory = InstallDir }); } catch { } }

    static void CreateShortcut(string path)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = AppExe;
        link.Arguments = "--open";
        link.WorkingDirectory = InstallDir;
        link.IconLocation = AppExe + ",0";
        link.Description = "glyph – animated ASCII wallpapers";
        link.Save();
    }

    static long DirSize(string dir) => new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
    static void TryDelete(string file) { try { if (File.Exists(file)) File.Delete(file); } catch { } }
}

/// <summary>Read-only window onto part of another stream (the zip inside this exe).</summary>
class SubStream : Stream
{
    readonly Stream inner; readonly long start, length; long pos;
    public SubStream(Stream inner, long start, long length) { this.inner = inner; this.start = start; this.length = length; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => pos; set => pos = value; }
    public override int Read(byte[] buffer, int offset, int count)
    {
        count = (int)Math.Min(count, length - pos);
        if (count <= 0) return 0;
        inner.Position = start + pos;
        int n = inner.Read(buffer, offset, count);
        pos += n;
        return n;
    }
    public override long Seek(long offset, SeekOrigin origin)
    {
        pos = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => pos + offset, _ => length + offset };
        return pos;
    }
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
