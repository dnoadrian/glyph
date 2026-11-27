using System.Runtime.InteropServices;

namespace Glyph.Daemon;

static unsafe class N
{
    const string U = "user32", G = "gdi32", K = "kernel32";

    [DllImport(U, CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string w);
    [DllImport(U)] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport(U)] public static extern IntPtr GetParent(IntPtr h);
    [DllImport(U)] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport(U)] public static extern bool IsHungAppWindow(IntPtr h);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(uint a, uint p, System.Text.StringBuilder v, uint f);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string c, string w);
    [DllImport(U)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport(U)] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport(U)] public static extern IntPtr SetParent(IntPtr c, IntPtr p);
    [DllImport(U)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport(U)] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport(U)] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte a, uint f);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern IntPtr CreateWindowEx(int ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr pa);
    [DllImport(U)] public static extern bool DestroyWindow(IntPtr h);
    [DllImport(U)] public static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport(U)] public static extern bool PeekMessage(out MSG m, IntPtr h, uint a, uint b, uint r);
    [DllImport(U)] public static extern int GetMessage(out MSG m, IntPtr h, uint a, uint b);
    [DllImport(U)] public static extern bool TranslateMessage(ref MSG m);
    [DllImport(U)] public static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport(U)] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport(U)] public static extern void PostQuitMessage(int c);
    [DllImport(U)] public static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr* handles, uint ms, uint wake, uint flags);
    [DllImport(U)] public static extern IntPtr GetDC(IntPtr h);
    [DllImport(U)] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport(U)] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport(U)] public static extern bool IsWindow(IntPtr h);
    [DllImport(U)] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport(U)] public static extern bool IsIconic(IntPtr h);
    [DllImport(U)] public static extern bool IsZoomed(IntPtr h);
    [DllImport(U)] public static extern IntPtr GetForegroundWindow();
    [DllImport(U)] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport(U)] public static extern IntPtr GetAncestor(IntPtr h, uint f);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, char[] b, int n);
    [DllImport(U)] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport(U)] public static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
    [DllImport(U)] public static extern IntPtr MonitorFromPoint(POINT p, uint f);
    [DllImport(U)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport(U)] public static extern int MapWindowPoints(IntPtr from, IntPtr to, ref RECT r, int n);
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
    [DllImport(U)] public static extern IntPtr CreatePopupMenu();
    [DllImport(U, CharSet = CharSet.Unicode)] public static extern bool AppendMenu(IntPtr m, uint f, IntPtr id, string text);
    [DllImport(U)] public static extern bool DestroyMenu(IntPtr m);
    [DllImport(U)] public static extern int TrackPopupMenuEx(IntPtr m, uint f, int x, int y, IntPtr h, IntPtr p);
    [DllImport(U)] public static extern bool GetCursorPos(out POINT p);
    [DllImport(U)] public static extern IntPtr CreateIconIndirect(ref ICONINFO i);
    [DllImport(U)] public static extern bool DestroyIcon(IntPtr h);
    [DllImport(U)] public static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr f);
    [DllImport(U)] public static extern int GetSystemMetrics(int i);
    [DllImport("wtsapi32")] public static extern bool WTSRegisterSessionNotification(IntPtr h, int flags);
    [DllImport("shell32")] public static extern int SHQueryUserNotificationState(out int state);
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA d);
    [DllImport("uxtheme", EntryPoint = "#135")] public static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme", EntryPoint = "#136")] public static extern void FlushMenuThemes();

    [DllImport(G)] public static extern int ChoosePixelFormat(IntPtr dc, ref PFD p);
    [DllImport(G)] public static extern bool SetPixelFormat(IntPtr dc, int f, ref PFD p);
    [DllImport(G)] public static extern bool SwapBuffers(IntPtr dc);
    [DllImport(G)] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport(G)] public static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport(G)] public static extern bool DeleteDC(IntPtr dc);
    [DllImport(G)] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint usage, out IntPtr bits, IntPtr sec, uint off);
    [DllImport(G)] public static extern IntPtr CreateBitmap(int w, int h, uint planes, uint bpp, IntPtr bits);
    [DllImport(G)] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport(G)] public static extern bool DeleteObject(IntPtr o);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern IntPtr CreateFont(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport(G)] public static extern uint SetTextColor(IntPtr dc, uint c);
    [DllImport(G)] public static extern int SetBkMode(IntPtr dc, int m);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern bool TextOut(IntPtr dc, int x, int y, string s, int n);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern bool GetTextExtentPoint32(IntPtr dc, string s, int n, out SIZE sz);
    [DllImport(G, CharSet = CharSet.Unicode)] public static extern bool GetTextMetrics(IntPtr dc, out TEXTMETRIC tm);

    [DllImport(K)] public static extern IntPtr GetModuleHandle(IntPtr n);
    [DllImport(K)] public static extern IntPtr CreateEvent(IntPtr a, bool manual, bool init, IntPtr name);
    [DllImport(K)] public static extern bool SetEvent(IntPtr h);
    [DllImport(K)] public static extern bool SetProcessWorkingSetSizeEx(IntPtr p, IntPtr min, IntPtr max, uint f);
    [DllImport(K)] public static extern IntPtr GetCurrentProcess();

    [DllImport("opengl32")] public static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport("opengl32")] public static extern bool wglMakeCurrent(IntPtr dc, IntPtr rc);
    [DllImport("opengl32")] public static extern bool wglDeleteContext(IntPtr rc);
    [DllImport("opengl32", CharSet = CharSet.Ansi)] public static extern IntPtr wglGetProcAddress(string name);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEX { public int cbSize; public uint style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)]
    public struct PFD { public ushort nSize, nVersion; public uint dwFlags; public byte iPixelType, cColorBits, r, rs, g, gs, b, bs, a, @as, acc, accR, accG, accB, accA, cDepth, cStencil, cAux, iLayerType, bReserved; public uint dwLayerMask, dwVisibleMask, dwDamageMask; }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFO { public BITMAPINFOHEADER h; public int c0; }
    [StructLayout(LayoutKind.Sequential)] public struct ICONINFO { public bool fIcon; public int x, y; public IntPtr mask, color; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct TEXTMETRIC { public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading, tmAveCharWidth, tmMaxCharWidth, tmWeight, tmOverhang, tmDigitizedAspectX, tmDigitizedAspectY; public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar; public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public uint uID, uFlags, uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }

    public delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);

    public static string ClassOf(IntPtr h) { var b = new char[128]; int n = GetClassName(h, b, b.Length); return new string(b, 0, n); }
    public static bool HasExStyle(IntPtr h, int flag) => (GetWindowLong(h, -20) & flag) != 0;

    public static void TrimMemory()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
        SetProcessWorkingSetSizeEx(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1), 0);
    }
}
