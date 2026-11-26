// Keyboard + mouse from the Windows console (ReadConsoleInput), so the UI can be clicked.
// Works in Windows Terminal and the classic console.
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Glyph.Tui;

enum EvKind { Key, Click, Move, Wheel }
record struct Ev(EvKind Kind, ConsoleKey Key = 0, char Ch = '\0', int X = 0, int Y = 0, int Delta = 0, bool Ctrl = false);

static unsafe class Input
{
    [DllImport("kernel32")] static extern IntPtr GetStdHandle(int n);
    [DllImport("kernel32")] static extern bool GetConsoleMode(IntPtr h, out uint m);
    [DllImport("kernel32")] static extern bool SetConsoleMode(IntPtr h, uint m);
    [DllImport("kernel32")] static extern bool ReadConsoleInputW(IntPtr h, INPUT_RECORD* buf, uint len, out uint read);

    [StructLayout(LayoutKind.Explicit, Size = 20)]
    struct INPUT_RECORD
    {
        [FieldOffset(0)] public ushort EventType;
        // KEY_EVENT_RECORD
        [FieldOffset(4)] public int KeyDown;
        [FieldOffset(10)] public ushort VirtualKey;
        [FieldOffset(14)] public char Char;
        [FieldOffset(16)] public uint KeyCtrl;
        // MOUSE_EVENT_RECORD
        [FieldOffset(4)] public short MouseX;
        [FieldOffset(6)] public short MouseY;
        [FieldOffset(8)] public uint Buttons;
        [FieldOffset(12)] public uint MouseCtrl;
        [FieldOffset(16)] public uint Flags;
    }

    public static readonly ConcurrentQueue<Ev> Queue = new();
    static uint oldMode;
    static IntPtr hin;

    public static void Start()
    {
        hin = GetStdHandle(-10);
        GetConsoleMode(hin, out oldMode);
        // extended flags (quick-edit off) + mouse + window events; no processed input so
        // Ctrl+C arrives as a key, no VT input so mouse comes as records
        SetConsoleMode(hin, 0x80 | 0x10 | 0x8);
        new Thread(Loop) { IsBackground = true, Name = "input" }.Start();
    }

    public static void Stop() => SetConsoleMode(hin, oldMode);

    static void Loop()
    {
        var buf = new INPUT_RECORD[32];
        uint lastButtons = 0;
        while (true)
        {
            uint n;
            fixed (INPUT_RECORD* p = buf) if (!ReadConsoleInputW(hin, p, (uint)buf.Length, out n)) { Thread.Sleep(50); continue; }
            for (int i = 0; i < n; i++)
            {
                var r = buf[i];
                if (r.EventType == 1 && r.KeyDown != 0)
                {
                    bool ctrl = (r.KeyCtrl & 0x0C) != 0;
                    Queue.Enqueue(new Ev(EvKind.Key, (ConsoleKey)r.VirtualKey, r.Char, Ctrl: ctrl));
                }
                else if (r.EventType == 2)
                {
                    if (r.Flags == 0x4) Queue.Enqueue(new Ev(EvKind.Wheel, X: r.MouseX, Y: r.MouseY, Delta: (int)r.Buttons > 0 ? -1 : 1));
                    else if (r.Flags == 0x1) Queue.Enqueue(new Ev(EvKind.Move, X: r.MouseX, Y: r.MouseY));
                    else if (r.Flags == 0 || r.Flags == 0x2)
                    {
                        bool down = (r.Buttons & 1) != 0 && (lastButtons & 1) == 0;
                        if (down) Queue.Enqueue(new Ev(EvKind.Click, X: r.MouseX, Y: r.MouseY));
                        Queue.Enqueue(new Ev(EvKind.Move, X: r.MouseX, Y: r.MouseY));
                    }
                    lastButtons = r.Buttons;
                }
            }
        }
    }
}
