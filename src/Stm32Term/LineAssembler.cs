namespace Stm32Term;

/// <summary>
/// Groups a byte stream into display lines. The result depends only on the events and their
/// timestamps, so feeding the same history again with another mode re-renders it.
/// </summary>
/// <remarks>
/// Auto mode collects bytes up to a line ending and then decides: readable lines become text,
/// anything else joins the current hex block. A pause on the wire ends a hex block, because
/// firmware normally sends a binary frame in one go.
/// </remarks>
public sealed class LineAssembler(ViewMode mode, Action<Line> emit)
{
    public static readonly TimeSpan BurstGap = TimeSpan.FromMilliseconds(50);
    const int MaxPending = 256;
    const int MinTextAfterBinary = 4;

    readonly List<byte> _pending = [];  // not yet decided
    readonly List<byte> _hex = [];      // decided: the hex row being filled
    DateTime _pendingTime, _hexTime, _lastRx, _afterPauseTime;
    int _beforePause;                   // how much of _pending arrived before the last pause
    bool _inBinary;                     // the current burst already contained binary data

    public void Feed(LinkEvent e)
    {
        if (e.Kind != EventKind.Rx)
        {
            Finish();
            emit(new Line(e.Time, e.Kind == EventKind.Tx ? LineKind.Sent : LineKind.Info, e.Data));
            return;
        }

        if (e.Time - _lastRx > BurstGap) Pause();
        _lastRx = e.Time;
        foreach (byte b in e.Data)
        {
            if (mode == ViewMode.Hex) AddHex(b, e.Time);
            else AddPending(b, e.Time);
        }
    }

    /// <summary>Call regularly so that data followed by silence gets finished.</summary>
    public void Tick(DateTime now)
    {
        if (now - _lastRx > BurstGap) Pause();
    }

    /// <summary>Emits everything still being collected.</summary>
    public void Finish()
    {
        Pause();
        if (_pending.Count > 0) Decide(endOfLine: false);
        FlushHex();
        _inBinary = false;
    }

    /// <summary>What has arrived but is not a finished line yet.</summary>
    public IReadOnlyList<Line> Preview
    {
        get
        {
            var lines = new List<Line>();
            bool asText = mode == ViewMode.Text || (!_inBinary && IsMostlyText(_pending.ToArray()));
            if (asText)
            {
                if (_hex.Count > 0) lines.Add(new Line(_hexTime, LineKind.Hex, [.. _hex]));
                if (_pending.Count > 0) lines.Add(new Line(_pendingTime, LineKind.Text, [.. _pending]));
                return lines;
            }
            var time = _hex.Count > 0 ? _hexTime : _pendingTime;
            foreach (var row in _hex.Concat(_pending).Chunk(ByteText.HexRow))
                lines.Add(new Line(time, LineKind.Hex, row));
            return lines;
        }
    }

    void AddPending(byte b, DateTime time)
    {
        // A carriage return on its own also ends a line, but only the next byte tells.
        if (_pending.Count > 0 && _pending[^1] == '\r' && b != '\n') Decide(endOfLine: true);

        if (_pending.Count == 0) _pendingTime = time;
        if (_pending.Count == _beforePause) _afterPauseTime = time;
        _pending.Add(b);

        if (b == '\n') Decide(endOfLine: true);
        else if (_pending.Count >= MaxPending + 4 ||
                 (_pending.Count >= MaxPending && !ByteText.HasIncompleteTail(_pending.ToArray())))
            Decide(endOfLine: false);
    }

    void Pause()
    {
        if (_pending.Count > 0)
        {
            if (_pending[^1] == '\r') Decide(endOfLine: true);
            else if (mode == ViewMode.Auto && (_inBinary || !IsMostlyText(_pending.ToArray()))) Decide(endOfLine: false);
        }
        FlushHex();
        _inBinary = false;
        _beforePause = _pending.Count;
    }

    void Decide(bool endOfLine)
    {
        byte[] seg = [.. _pending];
        int beforePause = _beforePause;
        _pending.Clear();
        _beforePause = 0;
        Classify(seg, _pendingTime, beforePause, endOfLine);
    }

    void Classify(byte[] seg, DateTime time, int beforePause, bool endOfLine)
    {
        if (mode == ViewMode.Text)
        {
            EmitText(seg, time);
            return;
        }

        int unreadableEnd = ByteText.EndOfUnreadable(seg);
        if (_inBinary)
        {
            // Inside a binary frame a few readable bytes are most likely coincidence.
            bool realText = endOfLine && unreadableEnd == 0 && TextLength(seg) >= MinTextAfterBinary;
            if (realText) EmitText(seg, time);
            else SplitBinary(seg, time, unreadableEnd, endOfLine);
        }
        else if (IsMostlyText(seg)) EmitText(seg, time);
        else if (beforePause > 0 && beforePause < seg.Length)
        {
            // Text without a line ending (a prompt), then a pause, then binary: keep them apart.
            EmitText(seg[..beforePause], time);
            Classify(seg[beforePause..], _afterPauseTime, 0, endOfLine);
        }
        else SplitBinary(seg, time, unreadableEnd, endOfLine);
    }

    void SplitBinary(byte[] seg, DateTime time, int unreadableEnd, bool endOfLine)
    {
        var tail = seg[unreadableEnd..];
        bool textTail = endOfLine && unreadableEnd > 0 && TextLength(tail) >= MinTextAfterBinary;
        _inBinary = true;
        foreach (byte b in textTail ? seg[..unreadableEnd] : seg) AddHex(b, time);
        if (textTail) EmitText(tail, time);
    }

    void EmitText(byte[] seg, DateTime time)
    {
        FlushHex();
        _inBinary = false;
        emit(new Line(time, LineKind.Text, seg));
    }

    void AddHex(byte b, DateTime time)
    {
        if (_hex.Count == 0) _hexTime = time;
        _hex.Add(b);
        if (_hex.Count == ByteText.HexRow) FlushHex();
    }

    void FlushHex()
    {
        if (_hex.Count == 0) return;
        emit(new Line(_hexTime, LineKind.Hex, [.. _hex]));
        _hex.Clear();
    }

    static int TextLength(byte[] seg) => seg.AsSpan().TrimEnd("\r\n"u8).Length;

    static bool IsMostlyText(byte[] seg) => ByteText.CountUnreadable(seg) * 8 <= seg.Length;
}
