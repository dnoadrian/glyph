// Tiny line protocol between the terminal UI (glyph.exe) and the tray daemon (glyphd.exe).
//   request : one line, e.g. "status", "set flower poppy", "quit"
//   response: key=value pairs separated by ';'
using System.IO.Pipes;
using System.Text;

namespace Glyph.Core;

public static class Ipc
{
    public static Dictionary<string, string> Parse(string line)
    {
        var d = new Dictionary<string, string>();
        if (string.IsNullOrEmpty(line)) return d;
        foreach (var part in line.Split(';'))
        {
            int i = part.IndexOf('=');
            if (i > 0) d[part[..i]] = part[(i + 1)..];
        }
        return d;
    }

    public static string Format(IEnumerable<KeyValuePair<string, string>> kv) =>
        string.Join(";", kv.Select(p => $"{p.Key}={p.Value}"));

    // Sends one command; returns null when the daemon is not running.
    public static string Send(string command, int timeoutMs = 600)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", Paths.PipeName, PipeDirection.InOut);
            c.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(command + "\n");
            c.Write(bytes, 0, bytes.Length);
            c.Flush();
            using var r = new StreamReader(c, Encoding.UTF8);
            return r.ReadLine();
        }
        catch { return null; }
    }
}
