namespace Stm32Term;

/// <summary>Everything received so far, as raw events and as lines in the current view, plus the log.</summary>
public sealed class Session : IDisposable
{
    public const int MaxLines = 50_000;
    public const int MaxHistoryBytes = 4 << 20;
    const int MaxHistoryEvents = 200_000;

    readonly Queue<LinkEvent> _history = new();
    readonly List<Line> _lines = [];
    LineAssembler _assembler;
    CaptureLog? _log;
    DateTime _lastFlush;

    public Session(ViewMode mode)
    {
        Mode = mode;
        _assembler = new LineAssembler(mode, AddLine);
    }

    public ViewMode Mode { get; private set; }

    /// <summary>Whether sent data is shown. The log records it either way.</summary>
    public bool LocalEcho { get; private set; } = true;

    public IReadOnlyList<Line> Lines => _lines;
    public IReadOnlyList<Line> Preview => _assembler.Preview;
    public int HistoryBytes { get; private set; }
    public bool IsLogging => _log != null;

    /// <summary>Running number of <c>Lines[0]</c>; grows as old lines are dropped.</summary>
    public long FirstLine { get; private set; }
    public long LastLine => FirstLine + _lines.Count - 1;

    public void Add(LinkEvent e)
    {
        _history.Enqueue(e);
        HistoryBytes += e.Data.Length;
        while (HistoryBytes > MaxHistoryBytes || _history.Count > MaxHistoryEvents)
            HistoryBytes -= _history.Dequeue().Data.Length;
        _assembler.Feed(e);
        TryLog(log => log.Write(e));
    }

    public void Tick(DateTime now)
    {
        _assembler.Tick(now);
        TryLog(log =>
        {
            log.Tick(now);
            if (now - _lastFlush < TimeSpan.FromSeconds(1)) return;
            _lastFlush = now;
            log.Flush();
        });
    }

    /// <summary>Switches the view and re-renders the history with it.</summary>
    public void SetMode(ViewMode mode)
    {
        Mode = mode;
        _lines.Clear();
        FirstLine = 0;
        _assembler = new LineAssembler(mode, AddLine);
        foreach (var e in _history) _assembler.Feed(e);
    }

    public void SetLocalEcho(bool on)
    {
        LocalEcho = on;
        SetMode(Mode);
    }

    public void Clear()
    {
        _history.Clear();
        HistoryBytes = 0;
        SetMode(Mode);
    }

    public void StartLog(string dir, DateTime now)
    {
        try
        {
            _log = new CaptureLog(dir, now);
            Add(LinkEvent.Info(now, $"Logging to {_log.BasePath}.bin and .log"));
        }
        catch (Exception e) when (IsFileProblem(e)) { Add(LinkEvent.Info(now, $"Cannot write a log in {dir}: {e.Message}")); }
    }

    public void StopLog()
    {
        if (_log is null) return;
        var path = _log.BasePath;
        string message = $"Log saved: {path}.bin and .log";
        try { _log.Dispose(); }
        catch (Exception e) when (IsFileProblem(e)) { message = $"The log may be incomplete: {e.Message}"; }
        _log = null;
        Add(LinkEvent.Info(DateTime.Now, message));
    }

    public void Dispose() => StopLog();

    void TryLog(Action<CaptureLog> action)
    {
        if (_log is null) return;
        try { action(_log); }
        catch (Exception e) when (IsFileProblem(e))
        {
            var failed = _log;
            _log = null;
            try { failed.Dispose(); } catch (Exception x) when (IsFileProblem(x)) { }
            Add(LinkEvent.Info(DateTime.Now, $"Logging stopped: {e.Message}"));
        }
    }

    static bool IsFileProblem(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    void AddLine(Line line)
    {
        if (line.Kind == LineKind.Sent && !LocalEcho) return;
        _lines.Add(line);
        if (_lines.Count <= MaxLines) return;
        int drop = MaxLines / 10;
        _lines.RemoveRange(0, drop);
        FirstLine += drop;
    }
}
