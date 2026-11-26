using Glyph.Core;

namespace Glyph.Tui;

static class Program
{
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "bake")
        {
            // glyph bake [flower|all] [cols rows]  — pre-compute animations into the cache
            var flowers = args.Length > 1 && args[1] != "all" ? new[] { args[1] } : FlowerInfo.Ids;
            var gr = Grid.For(2560, 1440); int cols = args.Length > 3 ? int.Parse(args[2]) : gr.cols, rows = args.Length > 3 ? int.Parse(args[3]) : gr.rows;
            bool machine = args.Contains("--progress");
            foreach (var f in flowers)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var path = Paths.CacheFile(f, cols, rows);
                int last = -1;
                var a = Animation.Bake(f, cols, rows, path, p =>
                {
                    int pct = (int)(p * 100);
                    if (pct == Interlocked.Exchange(ref last, pct)) return;
                    if (machine) Console.WriteLine("progress " + pct); else Console.Write($"\r  {f,-9} {pct,3}%");
                });
                Console.WriteLine($"\r  {f,-9} {a.Frames} frames  {a.PackedBytes / 1024} KB  {sw.Elapsed.TotalSeconds:0.0}s  -> {path}");
            }
            return 0;
        }
        if (args.Length > 0 && args[0] == "peek")
        {
            // glyph peek <flower> [frame] — print one baked frame in true colour (debug)
            var (cols, rows) = Grid.For(2560, 1440);
            var a = Animation.TryLoad(Paths.CacheFile(args[1], cols, rows));
            if (a == null) { Console.WriteLine("not baked"); return 1; }
            var buf = new byte[a.CellBytes];
            a.Decode(args.Length > 2 ? int.Parse(args[2]) : 0, buf);
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            var sb = new System.Text.StringBuilder();
            for (int r = 0; r < a.Rows; r += 2)
            {
                for (int c = 0; c < a.Cols; c++)
                {
                    int i = (r * a.Cols + c) * 4;
                    byte g = buf[i + 3];
                    char ch = g == Glyphs.Empty ? ' ' : Glyphs.Chars[g & 127];
                    sb.Append($"\x1b[38;2;{buf[i]};{buf[i + 1]};{buf[i + 2]}m{ch}");
                }
                sb.Append("\x1b[0m\n");
            }
            Console.Write(sb.ToString());
            return 0;
        }
        // internal: "glyph scan <id> <cols> <rows>" is started by glyphd; "glyph scan <name>" asks glyphd to do it
        if (args.Length > 0 && args[0] == "restore-icons") { Scanner.RestoreIconsIfNeeded(); return 0; }
        // internal, started by glyphd: the real Windows wallpaper + lock screen
        if (args.Length > 1 && args[0] == "apply-wallpaper") return WallpaperImage.Apply(args[1], args.Length > 2 ? args[2] : "");
        if (args.Length > 0 && args[0] == "restore-wallpaper") return WallpaperImage.Restore();
        if (args.Length > 0 && args[0] == "adopt-original") return WallpaperImage.AdoptOriginal();
        if (args.Length > 1 && args[0] == "scan-selftest") return Scanner.SelfTest(double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture));
        if (args.Length >= 4 && args[0] == "scan" && args[1].StartsWith("c-") && int.TryParse(args[2], out _)) return Scanner.Run(args);
        if (args.Length > 0 && (args[0] == "set" || args[0] == "scan" || args[0] == "delete" || args[0] == "status" || args[0] == "quit" || args[0] == "rebake" || args[0] == "open" || args[0] == "scanprep" || args[0] == "scancancel"))
        {
            // glyph set <key> <value> | glyph status | glyph quit: talk to the tray daemon
            string reply = Ipc.Send(string.Join(" ", args));
            Console.WriteLine(reply ?? "glyph is not running");
            return reply == null ? 1 : 0;
        }
        return Tui.Run(args);
    }
}
