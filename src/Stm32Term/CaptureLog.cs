using System.Globalization;
using System.Text;

namespace Stm32Term;

/// <summary>Writes the exact received bytes to a .bin file and a timestamped readable copy to a .log file.</summary>
public sealed class CaptureLog : IDisposable
{
    readonly FileStream _raw;
    readonly StreamWriter _text;
    readonly LineAssembler _lines;

    public string BasePath { get; }

    public CaptureLog(string dir, DateTime now)
    {
        Directory.CreateDirectory(dir);
        var stem = Path.Combine(Path.GetFullPath(dir), now.ToString("'capture-'yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        BasePath = stem;
        for (int i = 2; File.Exists(BasePath + ".bin") || File.Exists(BasePath + ".log"); i++) BasePath = $"{stem}-{i}";
        _raw = new FileStream(BasePath + ".bin", FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        try { _text = new StreamWriter(new FileStream(BasePath + ".log", FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)); }
        catch { _raw.Dispose(); throw; }
        _lines = new LineAssembler(ViewMode.Auto, WriteLine);
    }

    public void Write(LinkEvent e)
    {
        if (e.Kind == EventKind.Rx) _raw.Write(e.Data);
        _lines.Feed(e);
    }

    public void Tick(DateTime now) => _lines.Tick(now);

    public void Flush()
    {
        _raw.Flush();
        _text.Flush();
    }

    public void Dispose()
    {
        try
        {
            _lines.Finish();
            _text.Dispose();
        }
        finally { _raw.Dispose(); }
    }

    void WriteLine(Line l)
    {
        string kind = l.Kind switch { LineKind.Sent => "SENT", LineKind.Info => "--  ", _ => "RX  " };
        _text.WriteLine($"{l.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {kind} {l.Content}");
    }
}
