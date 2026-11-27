// The live wallpaper: owns a render thread with its own window behind the desktop icons
// and an OpenGL context. Per frame the CPU only sets two uniforms; a new keyframe (12 per
// second) is unpacked and uploaded as a tiny cols x rows texture.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Glyph.Core;

namespace Glyph.Daemon;

sealed unsafe class WallpaperHost
{
    const uint INFINITE = 0xFFFFFFFF;
    readonly ConcurrentQueue<Action> queue = new();
    readonly IntPtr wake = N.CreateEvent(IntPtr.Zero, false, false, IntPtr.Zero);
    readonly Func<string, int, int, Animation> getAnimation;
    Thread thread;
    volatile bool quit;

    Settings cfg;
    volatile bool covered;
    public volatile bool Hidden;    // true while the wallpaper scanner records the desktop
    // a still picture (1 frame) plays the app's own gentle animation (uStill in the shader)
    bool AnimOn => cfg.AnimFor(cfg.Flower) && anim != null;
    public volatile string State = "start";
    public int Cols, Rows;
    public long FramesDrawn;
    const int Fps = 30;   // keyframes are 12/s and blended; more frames only cost power

    // a still of the wallpaper, written once per look (flower + colour + screen size) and
    // handed to the daemon, which makes it the real Windows wallpaper and lock screen
    public Action<string> OnSnapshot;
    string snapshotKey = ReadSnapshotKey();
    double lastCheck;

    // window + GL
    IntPtr hwnd, dc, rc;
    int W, H;
    uint prog, vao, atlas, texA, texB, sampNear, sampLin;
    int curA = -1, curB = -1;
    byte[] buf;
    Animation anim;
    string animFlower;
    readonly Dictionary<string, int> loc = new();

    // time
    readonly Stopwatch clock = Stopwatch.StartNew();
    double animTime, fxTime, lastTick, nextFrame;
    bool needsDraw;

    static readonly N.WndProc proc = (h, m, w, l) => m == 0x14 /*ERASEBKGND*/ ? (IntPtr)1 : N.DefWindowProc(h, m, w, l);
    static bool classRegistered;

    public WallpaperHost(Settings s, Func<string, int, int, Animation> getAnimation)
    {
        cfg = s.Clone();
        this.getAnimation = getAnimation;
        var mon = PrimaryMonitor();
        (Cols, Rows) = Grid.For(mon.r - mon.l, mon.b - mon.t);
    }

    public void Start()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "glyph-render", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    void Post(Action a) { queue.Enqueue(a); N.SetEvent(wake); }
    public void Apply(Settings s) { var c = s.Clone(); Post(() => { cfg = c; needsDraw = true; }); }
    public void SetHidden(bool h) { Hidden = h; Post(() => { needsDraw = true; animFlower = null; }); }
    public void SetCovered(bool c) { if (covered != c) { covered = c; Post(() => { }); } }
    public void Recreate() => Post(() => { DestroyWindow(); });

    // While glyph sets the Windows wallpaper, explorer lays its cross-fade from the old picture to the new
    // one over our window. For these seconds the window is put back on top at once (checked every 8 ms),
    // so the fade plays underneath, unseen.
    volatile float guardUntilF;
    double guardUntil => guardUntilF;
    public void Guard(double seconds) { guardUntilF = (float)(clock.Elapsed.TotalSeconds + seconds); N.SetEvent(wake); }
    public void AnimationReady() => Post(() => { animFlower = null; });
    public void Stop() { quit = true; N.SetEvent(wake); thread?.Join(2000); }

    public static N.RECT PrimaryMonitor()
    {
        var m = N.MonitorFromPoint(new N.POINT(), 1 /*PRIMARY*/);
        var mi = new N.MONITORINFO { cbSize = Marshal.SizeOf<N.MONITORINFO>() };
        N.GetMonitorInfo(m, ref mi);
        return mi.rcMonitor;
    }

    void Loop()
    {
        while (!quit)
        {
            while (queue.TryDequeue(out var a)) { try { a(); } catch (Exception e) { Daemon.Log("host: " + e); } }

            try { Step(); }
            catch (Exception e) { Daemon.Log("render: " + e); State = "error"; DestroyWindow(); Thread.Sleep(2000); }

            uint timeout = INFINITE;
            bool playing = hwnd != IntPtr.Zero && AnimOn && !covered && !Hidden;
            if (playing) timeout = (uint)Math.Clamp((nextFrame - clock.Elapsed.TotalSeconds) * 1000, 0, 1000);
            else if (cfg.Enabled) timeout = 500;    // keep an eye on the desktop window
            if (guardUntil > clock.Elapsed.TotalSeconds) timeout = Math.Min(timeout, 8u);   // glyph is changing the Windows wallpaper right now
            IntPtr w = wake;
            N.MsgWaitForMultipleObjectsEx(1, &w, timeout, 0x04FF /*QS_ALLINPUT*/, 0x4 /*INPUTAVAILABLE*/);
            while (N.PeekMessage(out var msg, IntPtr.Zero, 0, 0, 1)) { N.TranslateMessage(ref msg); N.DispatchMessage(ref msg); }
        }
        DestroyWindow();
    }

    void Step()
    {
        if (Hidden) { if (hwnd != IntPtr.Zero) DestroyWindow(); State = "scanning"; return; }
        if (!cfg.Enabled) { if (hwnd != IntPtr.Zero) DestroyWindow(); State = "off"; return; }

        if (animFlower != cfg.Flower || anim == null)
        {
            var a = getAnimation(cfg.Flower, Cols, Rows);
            if (a == null) { State = Library.IsCustom(cfg.Flower) ? "missing" : "baking"; return; }   // still baking; the old wallpaper stays
            anim = a; animFlower = cfg.Flower; curA = curB = -1;
            buf = new byte[anim.CellBytes];
            needsDraw = true;
        }

        if (hwnd != IntPtr.Zero && !N.IsWindow(hwnd)) { hwnd = IntPtr.Zero; rc = IntPtr.Zero; }   // explorer restarted
        if (hwnd == IntPtr.Zero)
        {
            // right after logon the desktop may not exist yet: try again in a moment
            if (!CreateWindow()) { State = "waiting"; return; }
            needsDraw = true;
        }

        double now = clock.Elapsed.TotalSeconds;
        bool guarding = now < guardUntil;
        if (guarding || now - lastCheck > 0.25) { lastCheck = now; KeepAttached(now, guarding); }
        Watch(now);
        double dt = Math.Clamp(now - lastTick, 0, 0.25);
        lastTick = now;

        bool playing = AnimOn && !covered;
        if (playing)
        {
            animTime += dt * cfg.Speed;
            fxTime += anim.Frames <= 1 ? dt * cfg.Speed / 0.7 : dt;   // the speed setting also paces the still-picture animation
            if (now >= nextFrame)
            {
                Draw();
                nextFrame = Math.Max(nextFrame + 1.0 / Fps, now + 0.25 / Fps);
            }
            State = "live";
        }
        else
        {
            if (!AnimOn) { animTime = 0; }
            if (needsDraw) Draw();
            State = covered ? "paused" : "still";
            nextFrame = now;
        }
    }

    // Switching virtual desktops, changing the wallpaper or restarting explorer can put a new wallpaper
    // layer above our window for a moment. glyph only ever moves its OWN window, never explorer's: when
    // it is out of place for a little while (explorer finished what it was doing), it goes back under
    // the icons, asynchronously so neither side waits for the other. While explorer does not respond,
    // glyph does nothing at all.
    double misplacedSince = -1;
    void KeepAttached(double now, bool immediate)
    {
        if (hwnd == IntPtr.Zero) return;
        IntPtr progman = N.FindWindow("Progman", null);
        if (progman == IntPtr.Zero || N.IsHungAppWindow(progman)) return;
        if (!N.HasExStyle(progman, 0x200000)) return;   // classic desktop: nothing to re-order
        IntPtr defView = N.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero) return;               // explorer is rebuilding the desktop: wait
        if (N.GetParent(hwnd) != progman)
        {
            Daemon.Log("wallpaper window lost its parent, rebuilding");
            DestroyWindow();
            return;   // the next step creates it again
        }
        if (N.GetWindow(defView, 2 /*GW_HWNDNEXT*/) == hwnd) { misplacedSince = -1; return; }
        if (misplacedSince < 0) { misplacedSince = now; if (!immediate) return; }
        if (!immediate && now - misplacedSince < 0.4) return;
        N.SetWindowPos(hwnd, defView, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x4000 /*NOSIZE NOMOVE NOACTIVATE ASYNC*/);
        misplacedSince = -1;
        needsDraw = true;
    }

    // ---------- still image for the real Windows wallpaper ----------
    static string SnapshotKeyFile => Path.Combine(Paths.Home, "wallpaper.key");
    static string ReadSnapshotKey() { try { return File.ReadAllText(SnapshotKeyFile); } catch { return ""; } }
    public void ResetSnapshot() => Post(() => { snapshotKey = ""; try { File.Delete(SnapshotKeyFile); } catch { } needsDraw = true; });

    string CurrentLook => $"{cfg.Flower}|{W}x{H}|{anim?.Frames}";

    // Reads the frame just drawn (before it is shown) into a 24-bit BMP: GL rows run bottom-up like BMP
    // rows. Only the read happens here; the 11 MB file is written on a worker thread, so the render thread
    // keeps answering explorer (our window is a child of explorer's desktop window).
    void WriteSnapshot()
    {
        int w = W, h = H, stride = (w * 3 + 3) & ~3, size = stride * h;
        string path = Path.Combine(Paths.Home, $"wallpaper-{DateTime.UtcNow.Ticks}.bmp");
        IntPtr px = (IntPtr)NativeMemory.Alloc((nuint)size);
        GL.glReadBuffer(GL.BACK);
        GL.glPixelStorei(GL.PACK_ALIGNMENT, 4);
        GL.glReadPixels(0, 1, w, h, GL.BGR, GL.UNSIGNED_BYTE, (void*)px);
        snapshotKey = CurrentLook;
        string key = snapshotKey;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                using (var fs = File.Create(path))
                {
                    var head = new byte[54];
                    void Put(int at, int v) => BitConverter.TryWriteBytes(head.AsSpan(at), v);
                    head[0] = (byte)'B'; head[1] = (byte)'M';
                    Put(2, 54 + size); Put(10, 54); Put(14, 40); Put(18, w); Put(22, h);
                    head[26] = 1; head[28] = 24; Put(34, size);
                    fs.Write(head);
                    fs.Write(new ReadOnlySpan<byte>((void*)px, size));
                }
                try { File.WriteAllText(SnapshotKeyFile, key); } catch { }
                Daemon.Log("wallpaper still " + path);
                OnSnapshot?.Invoke(path);
            }
            catch (Exception e) { Daemon.Log("still: " + e.Message); }
            finally { NativeMemory.Free((void*)px); }
        });
    }

    // ---------- window + GL setup ----------
    bool CreateWindow()
    {
        var mon = PrimaryMonitor();
        W = mon.r - mon.l; H = mon.b - mon.t;
        var hinst = N.GetModuleHandle(IntPtr.Zero);
        IntPtr progman0 = N.FindWindow("Progman", null);
        if (progman0 == IntPtr.Zero || W <= 0 || H <= 0) return false;
        if (N.HasExStyle(progman0, 0x200000) && N.FindWindowEx(progman0, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return false;
        if (!classRegistered)
        {
            var wc = new N.WNDCLASSEX { cbSize = Marshal.SizeOf<N.WNDCLASSEX>(), style = 0x20 /*OWNDC*/, lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc), hInstance = hinst, lpszClassName = "GlyphWallpaper" };
            N.RegisterClassEx(ref wc);
            classRegistered = true;
        }

        IntPtr progman = N.FindWindow("Progman", null);
        // The message every live wallpaper sends first (0x052C): explorer prepares the desktop for a
        // window behind the icons. On Windows 11 it is also what makes explorer show such a window live;
        // without it the window is only redrawn now and then (e.g. in task view). Sent once per window.
        N.SendMessageTimeout(progman, 0x052C, (IntPtr)0xD, (IntPtr)1, 0x2 /*ABORTIFHUNG*/, 1000, out _);
        N.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0x2, 1000, out _);

        if (N.HasExStyle(progman, 0x200000 /*NOREDIRECTIONBITMAP*/))
        {
            // Windows 11 "raised desktop": our own layered child of Progman, right under the icons
            // (SHELLDLL_DefView) and so above explorer's wallpaper layers, which glyph never touches.
            IntPtr defView = N.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            var r = mon; N.MapWindowPoints(IntPtr.Zero, progman, ref r, 2);
            hwnd = N.CreateWindowEx(0x80000 | 0x8000000, "GlyphWallpaper", "glyph", 0x40000000 | 0x10000000 | 0x04000000 | 0x02000000,
                r.l, r.t, W, H + 1, progman, IntPtr.Zero, hinst, IntPtr.Zero);
            N.SetLayeredWindowAttributes(hwnd, 0, 255, 2);
            N.SetWindowPos(hwnd, defView, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
        }
        else
        {
            // classic desktop: the WorkerW sibling behind the window that holds the icons
            IntPtr worker = IntPtr.Zero;
            N.EnumWindows((top, l) =>
            {
                if (N.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    worker = N.FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                return true;
            }, IntPtr.Zero);
            IntPtr parent = worker != IntPtr.Zero ? worker : progman;
            hwnd = N.CreateWindowEx(0x80 | 0x8000000, "GlyphWallpaper", "glyph", 0x80000000 | 0x10000000, mon.l, mon.t, W, H + 1, IntPtr.Zero, IntPtr.Zero, hinst, IntPtr.Zero);
            N.SetParent(hwnd, parent);
            var r = mon; N.MapWindowPoints(IntPtr.Zero, parent, ref r, 2);
            N.SetWindowPos(hwnd, IntPtr.Zero, r.l, r.t, W, H + 1, 0x4 | 0x10 | 0x40);
        }

        dc = N.GetDC(hwnd);
        var pfd = new N.PFD { nSize = (ushort)Marshal.SizeOf<N.PFD>(), nVersion = 1, dwFlags = 0x4 | 0x20 | 0x1 | 0x8000 /*SUPPORT_COMPOSITION: drawn through the desktop compositor*/, cColorBits = 32 };
        N.SetPixelFormat(dc, N.ChoosePixelFormat(dc, ref pfd), ref pfd);
        rc = N.wglCreateContext(dc);
        N.wglMakeCurrent(dc, rc);
        GL.Load();
        if (GL.SwapIntervalEXT != null) GL.SwapIntervalEXT(0);   // we pace frames ourselves
        InitGl();
        Daemon.Log($"wallpaper window {hwnd} {W}x{H} grid {Cols}x{Rows}");
        return true;
    }

    void DestroyWindow()
    {
        if (rc != IntPtr.Zero) { N.wglMakeCurrent(IntPtr.Zero, IntPtr.Zero); N.wglDeleteContext(rc); rc = IntPtr.Zero; }
        if (hwnd != IntPtr.Zero) { if (dc != IntPtr.Zero) N.ReleaseDC(hwnd, dc); N.DestroyWindow(hwnd); }
        hwnd = IntPtr.Zero; dc = IntPtr.Zero; curA = curB = -1; loc.Clear(); framesInWindow = 0;
    }

    int U(string n) { if (!loc.TryGetValue(n, out var l)) loc[n] = l = GL.Loc(prog, n); return l; }

    void InitGl()
    {
        prog = GL.Compile(Shader.Vertex, Shader.Fragment);
        GL.UseProgram(prog);
        uint v; GL.GenVertexArrays(1, &v); vao = v; GL.BindVertexArray(vao);

        int cw = Math.Max(4, W / Cols), ch = Math.Max(8, H / Rows);
        atlas = BuildAtlas(cw, ch);
        uint t; GL.glGenTextures(1, &t); texA = t; GL.glGenTextures(1, &t); texB = t;
        foreach (var tex in new[] { texA, texB })
        {
            GL.glBindTexture(GL.TEXTURE_2D, tex);
            GL.glTexImage2D(GL.TEXTURE_2D, 0, (int)GL.RGBA8, Cols, Rows, 0, GL.RGBA, GL.UNSIGNED_BYTE, null);
        }
        uint s; GL.GenSamplers(1, &s); sampNear = s; GL.GenSamplers(1, &s); sampLin = s;
        GL.SamplerParameteri(sampNear, GL.TEXTURE_MIN_FILTER, (int)GL.NEAREST);
        GL.SamplerParameteri(sampNear, GL.TEXTURE_MAG_FILTER, (int)GL.NEAREST);
        GL.SamplerParameteri(sampLin, GL.TEXTURE_MIN_FILTER, (int)GL.LINEAR_MIPMAP_LINEAR);
        GL.SamplerParameteri(sampLin, GL.TEXTURE_MAG_FILTER, (int)GL.LINEAR);
        foreach (var sm in new[] { sampNear, sampLin })
        {
            GL.SamplerParameteri(sm, GL.TEXTURE_WRAP_S, (int)GL.CLAMP_TO_BORDER);
            GL.SamplerParameteri(sm, GL.TEXTURE_WRAP_T, (int)GL.CLAMP_TO_BORDER);
        }

        GL.Uniform1i(U("uAtlas"), 0); GL.Uniform1i(U("uCellA"), 1); GL.Uniform1i(U("uCellB"), 2);
        GL.Uniform1i(U("uColA"), 3); GL.Uniform1i(U("uColB"), 4);
        GL.Uniform2f(U("uScreen"), W, H + 1);
        GL.Uniform2f(U("uCell"), cw, ch);
        GL.Uniform2f(U("uGrid"), Cols, Rows);
        GL.Uniform2f(U("uOrigin"), (W - Cols * cw) / 2, (H - Rows * ch) / 2);
        GL.Uniform1i(U("uNG"), Glyphs.Chars.Length);
        GL.Uniform1f(U("uGlow"), 1f);

        // brightness bins for the twinkle effect
        var binOf = new int[48]; var start = new int[8]; var count = new int[8]; var list = new int[48];
        Array.Fill(binOf, -1);
        int n = 0;
        for (int b = 0; b < Glyphs.Bins.Length; b++)
        {
            start[b] = n;
            foreach (var c in Glyphs.Bins[b]) { list[n++] = Glyphs.Index(c); count[b]++; }
        }
        for (int i = 0; i < Glyphs.Chars.Length; i++) binOf[i] = Glyphs.BinOfChar[i];
        fixed (int* p = binOf) GL.Uniform1iv(U("uBinOf"), 48, p);
        fixed (int* p = start) GL.Uniform1iv(U("uBinStart"), 8, p);
        fixed (int* p = count) GL.Uniform1iv(U("uBinCount"), 8, p);
        fixed (int* p = list) GL.Uniform1iv(U("uBinList"), 48, p);

        // The window is one pixel taller than the monitor (that extra row is off screen):
        // a GL window exactly the size of the monitor gets promoted by the driver to
        // exclusive fullscreen and covers the taskbar. Draw into the visible part only.
        GL.glViewport(0, 1, W, H);
    }

    // Renders every glyph (regular + bold Consolas) with GDI into one strip texture.
    uint BuildAtlas(int cw, int ch)
    {
        int ng = Glyphs.Chars.Length, aw = cw * ng * 2;
        var bi = new N.BITMAPINFO { h = new N.BITMAPINFOHEADER { biSize = 40, biWidth = aw, biHeight = -ch, biPlanes = 1, biBitCount = 32 } };
        IntPtr mdc = N.CreateCompatibleDC(IntPtr.Zero);
        IntPtr bmp = N.CreateDIBSection(mdc, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr oldBmp = N.SelectObject(mdc, bmp);
        N.SetBkMode(mdc, 1);
        N.SetTextColor(mdc, 0xFFFFFF);
        int fontPx = (int)Math.Round(ch * 0.92);
        for (int bold = 0; bold < 2; bold++)
        {
            IntPtr font = N.CreateFont(-fontPx, 0, 0, 0, bold == 1 ? 700 : 400, 0, 0, 0, 0, 0, 0, 4 /*ANTIALIASED*/, 1 /*FIXED_PITCH*/, "Consolas");
            IntPtr oldFont = N.SelectObject(mdc, font);
            N.GetTextMetrics(mdc, out var tm);
            for (int i = 0; i < ng; i++)
            {
                string s = Glyphs.Chars[i].ToString();
                N.GetTextExtentPoint32(mdc, s, 1, out var sz);
                N.TextOut(mdc, (bold * ng + i) * cw + (cw - sz.cx) / 2, (ch - tm.tmHeight) / 2, s, 1);
            }
            N.SelectObject(mdc, oldFont); N.DeleteObject(font);
        }
        var mask = new byte[aw * ch];
        byte* p = (byte*)bits;
        for (int i = 0; i < mask.Length; i++) mask[i] = Math.Max(p[i * 4], Math.Max(p[i * 4 + 1], p[i * 4 + 2]));
        N.SelectObject(mdc, oldBmp); N.DeleteObject(bmp); N.DeleteDC(mdc);

        uint t; GL.glGenTextures(1, &t);
        GL.glBindTexture(GL.TEXTURE_2D, t);
        GL.glPixelStorei(GL.UNPACK_ALIGNMENT, 1);
        fixed (byte* m = mask) GL.glTexImage2D(GL.TEXTURE_2D, 0, (int)GL.R8, aw, ch, 0, GL.RED, GL.UNSIGNED_BYTE, m);
        GL.glTexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MIN_FILTER, (int)GL.NEAREST);
        GL.glTexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MAG_FILTER, (int)GL.NEAREST);
        GL.glPixelStorei(GL.UNPACK_ALIGNMENT, 4);
        return t;
    }

    void Upload(uint tex, int frame)
    {
        anim.Decode(frame, buf);
        GL.glBindTexture(GL.TEXTURE_2D, tex);
        fixed (byte* p = buf) GL.glTexSubImage2D(GL.TEXTURE_2D, 0, 0, 0, Cols, Rows, GL.RGBA, GL.UNSIGNED_BYTE, p);
        GL.GenerateMipmap(GL.TEXTURE_2D);
    }

    void Draw()
    {
        if (hwnd == IntPtr.Zero || anim == null || anim.Cols != Cols || anim.Rows != Rows) return;
        double kp = animTime * anim.Kfps;
        kp -= Math.Floor(kp / anim.Frames) * anim.Frames;
        int i0 = (int)kp % anim.Frames, i1 = (i0 + 1) % anim.Frames;
        float mix = (float)(kp - Math.Floor(kp));
        if (!AnimOn) mix = 0;

        if (i0 != curA || i1 != curB)
        {
            if (i0 == curB) { (texA, texB) = (texB, texA); curA = curB; }
            else { Upload(texA, i0); curA = i0; }
            Upload(texB, i1); curB = i1;
        }

        GL.UseProgram(prog);
        GL.ActiveTexture(GL.TEXTURE0); GL.glBindTexture(GL.TEXTURE_2D, atlas);
        GL.ActiveTexture(GL.TEXTURE0 + 1); GL.glBindTexture(GL.TEXTURE_2D, texA); GL.BindSampler(1, sampNear);
        GL.ActiveTexture(GL.TEXTURE0 + 2); GL.glBindTexture(GL.TEXTURE_2D, texB); GL.BindSampler(2, sampNear);
        GL.ActiveTexture(GL.TEXTURE0 + 3); GL.glBindTexture(GL.TEXTURE_2D, texA); GL.BindSampler(3, sampLin);
        GL.ActiveTexture(GL.TEXTURE0 + 4); GL.glBindTexture(GL.TEXTURE_2D, texB); GL.BindSampler(4, sampLin);

        // the colour picked for a scanned wallpaper only marks its dot in the app; the wallpaper keeps its colours
        bool tint = false; float tr = 1, tg = 1, tb = 1;
        GL.Uniform1f(U("uTintOn"), tint ? 1f : 0f);
        GL.Uniform3f(U("uTint"), tr, tg, tb);
        GL.Uniform1f(U("uMix"), mix);
        GL.Uniform1f(U("uStill"), anim.Frames <= 1 ? 1f : 0f);
        GL.Uniform1f(U("uTime"), (float)fxTime);
        GL.glDrawArrays(GL.TRIANGLES, 0, 3);
        if (!Hidden && CurrentLook != snapshotKey)
            try { WriteSnapshot(); } catch (Exception e) { Daemon.Log("still: " + e.Message); snapshotKey = CurrentLook; }
        if (watchGl < 0 && clock.Elapsed.TotalSeconds >= nextWatch) { watchGl = SampleGl(); watchAt = clock.Elapsed.TotalSeconds + 0.3; }
        N.SwapBuffers(dc);
        needsDraw = false;
        FramesDrawn++;
        // right after the window came up: make the compositor take a fresh look at it once (what
        // task view does by accident), so the very first frames already show
        if (++framesInWindow == 3) N.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x4 | 0x10 | 0x20 | 0x4000 /*NOSIZE NOMOVE NOZORDER NOACTIVATE FRAMECHANGED ASYNC*/);
    }

    // ---------- watchdog: does Windows really show what glyph draws? ----------
    // Now and then the driver hands the frames past the desktop compositor and the screen keeps showing an
    // empty window (until something forces a redraw, like task view). Every 3 s a 32 x 32 patch in the
    // middle is read twice: as drawn (before the swap) and as the window holds it (after). Drawn bright but
    // shown black twice in a row: the window is built again.
    const int Patch = 32;
    double nextWatch = 3, watchAt;
    float watchGl = -1;
    int watchMisses, watchLogged, framesInWindow;

    float SampleGl()
    {
        var px = stackalloc byte[Patch * Patch * 4];
        GL.glPixelStorei(GL.PACK_ALIGNMENT, 4);
        GL.glReadBuffer(GL.BACK);
        GL.glReadPixels(W / 2 - Patch / 2, 1 + H / 2 - Patch / 2, Patch, Patch, GL.RGBA, GL.UNSIGNED_BYTE, px);
        return Average(px, 4);
    }

    float SampleWindow()
    {
        var bi = new N.BITMAPINFO { h = new N.BITMAPINFOHEADER { biSize = 40, biWidth = Patch, biHeight = -Patch, biPlanes = 1, biBitCount = 32 } };
        IntPtr wdc = N.GetDC(hwnd), mem = N.CreateCompatibleDC(wdc);
        IntPtr bmp = N.CreateDIBSection(mem, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0), old = N.SelectObject(mem, bmp);
        // window rows run top-down and the window is one row taller than the screen
        N.BitBlt(mem, 0, 0, Patch, Patch, wdc, W / 2 - Patch / 2, H / 2 - Patch / 2, 0x00CC0020);
        float v = Average((byte*)bits, 4);
        N.SelectObject(mem, old); N.DeleteObject(bmp); N.DeleteDC(mem); N.ReleaseDC(hwnd, wdc);
        return v;
    }

    static float Average(byte* p, int step)
    {
        long s = 0;
        for (int i = 0; i < Patch * Patch; i++) s += p[i * step] + p[i * step + 1] + p[i * step + 2];
        return s / (Patch * Patch * 3f);
    }

    void Watch(double now)
    {
        if (watchGl < 0 || now < watchAt || hwnd == IntPtr.Zero) return;
        float shown = SampleWindow(), drawn = watchGl;
        watchGl = -1; nextWatch = now + 3;
        if (watchLogged++ < 3) Daemon.Log($"watch: drawn {drawn:0.0}, shown {shown:0.0}");
        if (drawn > 12 && shown < 2) watchMisses++; else watchMisses = 0;
        if (watchMisses >= 2)
        {
            Daemon.Log($"window shows nothing (drawn {drawn:0}, shown {shown:0}): building it again");
            watchMisses = 0;
            DestroyWindow();
        }
    }
}
