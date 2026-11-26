using System.Runtime.InteropServices;
using System.Text;

namespace Glyph.Daemon;

// Minimal OpenGL 3.3 loader: GL 1.1 comes from opengl32.dll, the rest via wglGetProcAddress.
static unsafe class GL
{
    const string L = "opengl32";
    [DllImport(L)] public static extern void glViewport(int x, int y, int w, int h);
    [DllImport(L)] public static extern void glClearColor(float r, float g, float b, float a);
    [DllImport(L)] public static extern void glClear(uint m);
    [DllImport(L)] public static extern void glGenTextures(int n, uint* t);
    [DllImport(L)] public static extern void glDeleteTextures(int n, uint* t);
    [DllImport(L)] public static extern void glBindTexture(uint target, uint t);
    [DllImport(L)] public static extern void glTexParameteri(uint target, uint p, int v);
    [DllImport(L)] public static extern void glTexImage2D(uint target, int level, int ifmt, int w, int h, int border, uint fmt, uint type, void* data);
    [DllImport(L)] public static extern void glTexSubImage2D(uint target, int level, int x, int y, int w, int h, uint fmt, uint type, void* data);
    [DllImport(L)] public static extern void glPixelStorei(uint p, int v);
    [DllImport(L)] public static extern void glDrawArrays(uint mode, int first, int count);
    [DllImport(L)] public static extern void glFinish();
    [DllImport(L)] public static extern void glReadPixels(int x, int y, int w, int h, uint fmt, uint type, void* data);
    [DllImport(L)] public static extern void glReadBuffer(uint mode);

    public const uint TEXTURE_2D = 0x0DE1, TEXTURE0 = 0x84C0, RGBA = 0x1908, RGBA8 = 0x8058, RED = 0x1903, R8 = 0x8229,
        UNSIGNED_BYTE = 0x1401, NEAREST = 0x2600, LINEAR = 0x2601, LINEAR_MIPMAP_LINEAR = 0x2703,
        TEXTURE_MIN_FILTER = 0x2801, TEXTURE_MAG_FILTER = 0x2800, TEXTURE_WRAP_S = 0x2802, TEXTURE_WRAP_T = 0x2803,
        CLAMP_TO_EDGE = 0x812F, CLAMP_TO_BORDER = 0x812D, UNPACK_ALIGNMENT = 0x0CF5, PACK_ALIGNMENT = 0x0D05, TRIANGLES = 4, BGR = 0x80E0, BACK = 0x0405,
        FRAGMENT_SHADER = 0x8B30, VERTEX_SHADER = 0x8B31, COMPILE_STATUS = 0x8B81, LINK_STATUS = 0x8B82, COLOR_BUFFER_BIT = 0x4000;

    public static delegate* unmanaged<uint, void> ActiveTexture;
    public static delegate* unmanaged<uint, void> GenerateMipmap;
    public static delegate* unmanaged<uint, uint> CreateShader;
    public static delegate* unmanaged<uint, int, byte**, int*, void> ShaderSource;
    public static delegate* unmanaged<uint, void> CompileShader;
    public static delegate* unmanaged<uint, uint, int*, void> GetShaderiv;
    public static delegate* unmanaged<uint, int, int*, byte*, void> GetShaderInfoLog;
    public static delegate* unmanaged<uint> CreateProgram;
    public static delegate* unmanaged<uint, uint, void> AttachShader;
    public static delegate* unmanaged<uint, void> LinkProgram;
    public static delegate* unmanaged<uint, uint, int*, void> GetProgramiv;
    public static delegate* unmanaged<uint, int, int*, byte*, void> GetProgramInfoLog;
    public static delegate* unmanaged<uint, void> UseProgram;
    public static delegate* unmanaged<uint, byte*, int> GetUniformLocation;
    public static delegate* unmanaged<int, int, void> Uniform1i;
    public static delegate* unmanaged<int, float, void> Uniform1f;
    public static delegate* unmanaged<int, float, float, void> Uniform2f;
    public static delegate* unmanaged<int, float, float, float, void> Uniform3f;
    public static delegate* unmanaged<int, int, int*, void> Uniform1iv;
    public static delegate* unmanaged<int, uint*, void> GenVertexArrays;
    public static delegate* unmanaged<uint, void> BindVertexArray;
    public static delegate* unmanaged<int, uint*, void> GenSamplers;
    public static delegate* unmanaged<uint, uint, int, void> SamplerParameteri;
    public static delegate* unmanaged<uint, uint, void> BindSampler;
    public static delegate* unmanaged<int, int> SwapIntervalEXT;

    static void* P(string name)
    {
        var p = N.wglGetProcAddress(name);
        if (p == IntPtr.Zero || (long)p is 1 or 2 or 3 or -1) throw new Exception("OpenGL function missing: " + name);
        return (void*)p;
    }

    public static void Load()
    {
        ActiveTexture = (delegate* unmanaged<uint, void>)P("glActiveTexture");
        GenerateMipmap = (delegate* unmanaged<uint, void>)P("glGenerateMipmap");
        CreateShader = (delegate* unmanaged<uint, uint>)P("glCreateShader");
        ShaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)P("glShaderSource");
        CompileShader = (delegate* unmanaged<uint, void>)P("glCompileShader");
        GetShaderiv = (delegate* unmanaged<uint, uint, int*, void>)P("glGetShaderiv");
        GetShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)P("glGetShaderInfoLog");
        CreateProgram = (delegate* unmanaged<uint>)P("glCreateProgram");
        AttachShader = (delegate* unmanaged<uint, uint, void>)P("glAttachShader");
        LinkProgram = (delegate* unmanaged<uint, void>)P("glLinkProgram");
        GetProgramiv = (delegate* unmanaged<uint, uint, int*, void>)P("glGetProgramiv");
        GetProgramInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)P("glGetProgramInfoLog");
        UseProgram = (delegate* unmanaged<uint, void>)P("glUseProgram");
        GetUniformLocation = (delegate* unmanaged<uint, byte*, int>)P("glGetUniformLocation");
        Uniform1i = (delegate* unmanaged<int, int, void>)P("glUniform1i");
        Uniform1f = (delegate* unmanaged<int, float, void>)P("glUniform1f");
        Uniform2f = (delegate* unmanaged<int, float, float, void>)P("glUniform2f");
        Uniform3f = (delegate* unmanaged<int, float, float, float, void>)P("glUniform3f");
        Uniform1iv = (delegate* unmanaged<int, int, int*, void>)P("glUniform1iv");
        GenVertexArrays = (delegate* unmanaged<int, uint*, void>)P("glGenVertexArrays");
        BindVertexArray = (delegate* unmanaged<uint, void>)P("glBindVertexArray");
        GenSamplers = (delegate* unmanaged<int, uint*, void>)P("glGenSamplers");
        SamplerParameteri = (delegate* unmanaged<uint, uint, int, void>)P("glSamplerParameteri");
        BindSampler = (delegate* unmanaged<uint, uint, void>)P("glBindSampler");
        try { SwapIntervalEXT = (delegate* unmanaged<int, int>)P("wglSwapIntervalEXT"); } catch { SwapIntervalEXT = null; }
    }

    public static uint Compile(string vs, string fs)
    {
        uint Sh(uint type, string src)
        {
            uint s = CreateShader(type);
            var bytes = Encoding.ASCII.GetBytes(src + "\0");
            fixed (byte* b = bytes) { byte* pb = b; int len = bytes.Length - 1; ShaderSource(s, 1, &pb, &len); }
            CompileShader(s);
            int ok; GetShaderiv(s, COMPILE_STATUS, &ok);
            if (ok == 0)
            {
                var log = new byte[4096]; int n;
                fixed (byte* l = log) GetShaderInfoLog(s, log.Length, &n, l);
                throw new Exception("shader: " + Encoding.ASCII.GetString(log, 0, n));
            }
            return s;
        }
        uint p = CreateProgram();
        AttachShader(p, Sh(VERTEX_SHADER, vs));
        AttachShader(p, Sh(FRAGMENT_SHADER, fs));
        LinkProgram(p);
        int lk; GetProgramiv(p, LINK_STATUS, &lk);
        if (lk == 0)
        {
            var log = new byte[4096]; int n;
            fixed (byte* l = log) GetProgramInfoLog(p, log.Length, &n, l);
            throw new Exception("link: " + Encoding.ASCII.GetString(log, 0, n));
        }
        return p;
    }

    public static int Loc(uint prog, string name)
    {
        var b = Encoding.ASCII.GetBytes(name + "\0");
        fixed (byte* p = b) return GetUniformLocation(prog, p);
    }
}
