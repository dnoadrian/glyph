// A baked animation: the flower's character grid for every keyframe of the loop.
// Each frame is deflate-compressed on its own and only unpacked when it is about to be
// shown, so a whole 24 s loop costs a few MB of memory instead of tens.
using System.IO.Compression;

namespace Glyph.Core;

public sealed class Animation
{
    public const int FormatVersion = 5;          // bump when the engine output changes
    public const float DefaultLoop = 24f;
    public const float DefaultKfps = 12f;

    public string Flower;
    public int Cols, Rows, Frames;
    public float Kfps, Loop;
    byte[][] packed;

    public int CellBytes => Cols * Rows * 4;

    public void Decode(int frame, byte[] dst)
    {
        using var ms = new MemoryStream(packed[frame]);
        using var z = new DeflateStream(ms, CompressionMode.Decompress);
        int off = 0;
        while (off < dst.Length)
        {
            int n = z.Read(dst, off, dst.Length - off);
            if (n <= 0) break;
            off += n;
        }
    }

    public long PackedBytes { get { long s = 0; foreach (var p in packed) s += p.Length; return s; } }

    public static Animation TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path)) { LastError = "fehlt: " + Path.GetFileName(path); return null; }
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new BinaryReader(f);
            if (new string(r.ReadChars(4)) != "BLM1" || r.ReadInt32() != FormatVersion) { LastError = "alte version"; return null; }
            var a = new Animation
            {
                Cols = r.ReadInt32(), Rows = r.ReadInt32(), Frames = r.ReadInt32(),
                Kfps = r.ReadSingle(), Loop = r.ReadSingle(), Flower = r.ReadString()
            };
            a.packed = new byte[a.Frames][];
            for (int i = 0; i < a.Frames; i++) a.packed[i] = r.ReadBytes(r.ReadInt32());
            LastError = null;
            return a;
        }
        catch (Exception e) { LastError = e.GetType().Name + ": " + e.Message; return null; }
    }

    public static string LastError;

    // Renders every keyframe in parallel (one Scene per frame) and writes the cache file.
    public static Animation Bake(string flower, int cols, int rows, string path,
                                 Action<double> progress = null, CancellationToken ct = default)
    {
        var setup = Scene.Setup(flower, cols, rows);
        int frames = (int)Math.Round(DefaultLoop * DefaultKfps);
        var packed = new byte[frames][];
        int done = 0;
        var opt = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = ct };
        Parallel.For(0, frames, opt, i =>
        {
            var wind = new Wind { T = i / (double)DefaultKfps, Loop = DefaultLoop };
            var frame = new Scene(flower, wind).RenderFrame(setup);
            packed[i] = Pack(frame.Data);
            progress?.Invoke(Interlocked.Increment(ref done) / (double)frames);
        });
        return Write(flower, cols, rows, DefaultKfps, packed, path);
    }

    public static byte[] Pack(byte[] cells)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, true)) z.Write(cells, 0, cells.Length);
        return ms.ToArray();
    }

    // Writes already packed frames (used by the bake and by the wallpaper scanner).
    public static Animation Write(string flower, int cols, int rows, float kfps, byte[][] packed, string path)
    {
        int frames = packed.Length;
        var a = new Animation { Flower = flower, Cols = cols, Rows = rows, Frames = frames, Kfps = kfps, Loop = frames / kfps, packed = packed };
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp = path + ".tmp";
        using (var f = File.Create(tmp))
        using (var w = new BinaryWriter(f))
        {
            w.Write("BLM1".ToCharArray()); w.Write(FormatVersion);
            w.Write(cols); w.Write(rows); w.Write(frames); w.Write(a.Kfps); w.Write(a.Loop); w.Write(flower);
            foreach (var p in packed) { w.Write(p.Length); w.Write(p); }
        }
        File.Move(tmp, path, true);
        return a;
    }
}
