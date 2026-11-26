// Double-buffered true-colour terminal canvas. Only cells that changed since the last
// frame are written, so an animated preview costs a few kilobytes per frame.
using System.Runtime.InteropServices;
using System.Text;

namespace Glyph.Tui;

sealed class Screen
{
    struct Cell { public char Ch; public int Fg, Bg; public bool Bold; }
    Cell[] front = Array.Empty<Cell>(), back = Array.Empty<Cell>();
    public int W, H;
    readonly StringBuilder sb = new(1 << 16);
    readonly Stream stdout = Console.OpenStandardOutput();

    [DllImport("kernel32")] static extern IntPtr GetStdHandle(int n);
    [DllImport("kernel32")] static extern bool GetConsoleMode(IntPtr h, out uint m);
    [DllImport("kernel32")] static extern bool SetConsoleMode(IntPtr h, uint m);

    public void Enter()
    {
        var h = GetStdHandle(-11);
        if (GetConsoleMode(h, out var m)) SetConsoleMode(h, m | 0x4 /*VT*/ | 0x8 /*no auto CR*/);
        Console.OutputEncoding = Encoding.UTF8;
        Write("\x1b]0;glyph\x07\x1b[?1049h\x1b[?25l\x1b[2J");
    }

    public void Raw(string s) => Write(s);

    public void Leave() => Write("\x1b[0m\x1b[2J\x1b[?25h\x1b[?1049l");

    void Write(string s) { var b = Encoding.UTF8.GetBytes(s); stdout.Write(b, 0, b.Length); stdout.Flush(); }

    public bool Resize()
    {
        int w = Math.Max(20, Console.WindowWidth), h = Math.Max(10, Console.WindowHeight);
        if (w == W && h == H) return false;
        W = w; H = h;
        front = new Cell[W * H]; back = new Cell[W * H];
        for (int i = 0; i < front.Length; i++) front[i].Fg = -2;   // force a full repaint
        Write("\x1b[0m\x1b[2J");
        return true;
    }

    public void Clear(int bg) { for (int i = 0; i < back.Length; i++) back[i] = new Cell { Ch = ' ', Fg = 0xe0e0e0, Bg = bg }; }

    public void Put(int x, int y, char c, int fg, int bg = -1, bool bold = false)
    {
        if (x < 0 || y < 0 || x >= W || y >= H) return;
        ref var cell = ref back[y * W + x];
        cell.Ch = c; cell.Fg = fg; cell.Bold = bold;
        if (bg >= 0) cell.Bg = bg;
    }

    public int Text(int x, int y, string s, int fg, int bg = -1, bool bold = false, int maxW = int.MaxValue)
    {
        int n = 0;
        foreach (var c in s) { if (n >= maxW) break; Put(x + n, y, c, fg, bg, bold); n++; }
        return n;
    }

    public void Fill(int x, int y, int w, int h, int bg)
    {
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
                Put(xx, yy, ' ', 0xe0e0e0, bg);
    }

    public void Box(int x, int y, int w, int h, int fg, int bg = -1, string title = null, int titleFg = 0)
    {
        Put(x, y, '╭', fg, bg); Put(x + w - 1, y, '╮', fg, bg);
        Put(x, y + h - 1, '╰', fg, bg); Put(x + w - 1, y + h - 1, '╯', fg, bg);
        for (int i = 1; i < w - 1; i++) { Put(x + i, y, '─', fg, bg); Put(x + i, y + h - 1, '─', fg, bg); }
        for (int j = 1; j < h - 1; j++) { Put(x, y + j, '│', fg, bg); Put(x + w - 1, y + j, '│', fg, bg); }
        if (title != null) Text(x + 2, y, $" {title} ", titleFg, bg);
    }

    public void Flush()
    {
        sb.Clear();
        int lastFg = -3, lastBg = -3; bool lastBold = false; int cx = -1, cy = -1;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x;
                var b = back[i];
                var f = front[i];
                if (f.Ch == b.Ch && f.Fg == b.Fg && f.Bg == b.Bg && f.Bold == b.Bold) continue;
                if (cy != y || cx != x) sb.Append("\x1b[").Append(y + 1).Append(';').Append(x + 1).Append('H');
                if (b.Bold != lastBold) { sb.Append(b.Bold ? "\x1b[1m" : "\x1b[22m"); lastBold = b.Bold; }
                if (b.Fg != lastFg) { sb.Append("\x1b[38;2;").Append((b.Fg >> 16) & 255).Append(';').Append((b.Fg >> 8) & 255).Append(';').Append(b.Fg & 255).Append('m'); lastFg = b.Fg; }
                if (b.Bg != lastBg) { sb.Append("\x1b[48;2;").Append((b.Bg >> 16) & 255).Append(';').Append((b.Bg >> 8) & 255).Append(';').Append(b.Bg & 255).Append('m'); lastBg = b.Bg; }
                sb.Append(b.Ch == '\0' ? ' ' : b.Ch);
                front[i] = b;
                cx = x + 1; cy = y;
                if (cx >= W) cx = -1;
            }
        if (sb.Length > 0) Write(sb.ToString());
    }

    public static int Rgb(int r, int g, int b) => (Math.Clamp(r, 0, 255) << 16) | (Math.Clamp(g, 0, 255) << 8) | Math.Clamp(b, 0, 255);
    public static int Mix(int a, int b, double t) =>
        Rgb((int)(((a >> 16) & 255) * (1 - t) + ((b >> 16) & 255) * t),
            (int)(((a >> 8) & 255) * (1 - t) + ((b >> 8) & 255) * t),
            (int)((a & 255) * (1 - t) + (b & 255) * t));
}
