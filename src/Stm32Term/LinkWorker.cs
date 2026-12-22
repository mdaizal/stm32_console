using System.Collections.Concurrent;
using System.Diagnostics;

namespace Stm32Term;

/// <summary>
/// Owns the connection on its own thread: opens it, reads it, and reopens it after it is lost.
/// Everything that happens comes out as events, read with <see cref="TryRead"/>.
/// </summary>
public sealed class LinkWorker : IDisposable
{
    readonly Func<LinkSettings, ILink> _open;
    readonly Func<IReadOnlyList<PortInfo>> _findPorts;
    readonly TimeSpan _retry;
    readonly TimeSpan _probeTime;
    readonly ConcurrentQueue<LinkEvent> _events = new();
    readonly BlockingCollection<Action> _commands = [];
    readonly Thread _thread;
    readonly byte[] _buffer = new byte[4096];
    volatile bool _stop;

    // Used by the worker thread only.
    ILink? _link;
    string? _deviceId;
    string? _lastError;
    bool _waitingAfterLoss;

    // Written by the worker thread, read by the UI.
    volatile LinkSettings _settings;
    volatile bool _connected;
    volatile string? _probeStatus;
    volatile ProbeOutcome? _probeOutcome;
    long _received;

    public LinkWorker(LinkSettings settings, Func<LinkSettings, ILink> open, Func<IReadOnlyList<PortInfo>> findPorts, TimeSpan? retry = null, TimeSpan? probeTime = null)
    {
        _settings = settings;
        _open = open;
        _findPorts = findPorts;
        _retry = retry ?? TimeSpan.FromSeconds(1);
        _probeTime = probeTime ?? TimeSpan.FromSeconds(1.5);
        _thread = new Thread(Run) { IsBackground = true, Name = "serial link" };
        _thread.Start();
    }

    public LinkSettings Settings => _settings;
    public bool IsConnected => _connected;
    public long BytesReceived => Interlocked.Read(ref _received);

    /// <summary>Set while a speed check runs.</summary>
    public string? ProbeStatus => _probeStatus;

    /// <summary>Result of the last speed check, until cleared.</summary>
    public ProbeOutcome? ProbeOutcome => _probeOutcome;

    public void ClearProbeOutcome() => _probeOutcome = null;

    public bool TryRead(out LinkEvent e) => _events.TryDequeue(out e!);

    public void Send(byte[] data) => _commands.Add(() =>
    {
        if (_link is null)
        {
            Info("Not connected, so this was not sent");
            return;
        }
        try
        {
            _link.Write(data);
            Post(EventKind.Tx, data);
        }
        catch (TimeoutException) { Info("Sending timed out"); }
    });

    public void SetPort(string port) => _commands.Add(() =>
    {
        CloseLink();
        _settings = _settings with { Port = port };
        _deviceId = null;
        _lastError = null;
        _waitingAfterLoss = false;
    });

    public void SetBaud(int baud) => _commands.Add(() =>
    {
        int old = _settings.Baud;
        try
        {
            if (_link != null) _link.BaudRate = baud;
            _settings = _settings with { Baud = baud };
            Info($"Speed is now {baud}");
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IOException && _link != null)
        {
            Info($"This port does not support {baud}, staying at {old}");
            _link.BaudRate = old;
        }
    });

    public void StartProbe() => _commands.Add(Probe);

    public void Dispose()
    {
        _stop = true;
        _commands.Add(() => { });
        // A stuck driver must not keep the app from closing.
        _thread.Join(TimeSpan.FromSeconds(3));
    }

    void Run()
    {
        while (!_stop)
        {
            try
            {
                // While disconnected, wait on the command queue so that a port change acts at once.
                if (_link is null && !TryOpen())
                {
                    if (_commands.TryTake(out var command, _retry)) command();
                    continue;
                }
                while (!_stop && _commands.TryTake(out var command)) command();
                if (_link is null) continue;

                int n = _link.Read(_buffer);
                if (n > 0)
                {
                    Interlocked.Add(ref _received, n);
                    Post(EventKind.Rx, _buffer[..n]);
                }
            }
            catch (Exception e) when (IsLinkFailure(e))
            {
                CloseLink();
                Info($"Disconnected ({e.Message.TrimEnd('.')}). Waiting for {_settings.Port} to come back");
                _lastError = null;
                _waitingAfterLoss = true;
            }
        }
        CloseLink();
    }

    bool TryOpen()
    {
        try
        {
            var ports = _findPorts();
            var current = ports.FirstOrDefault(p => p.Name == _settings.Port);
            if (current is null && _deviceId != null && ports.FirstOrDefault(p => p.Id == _deviceId) is { } moved)
            {
                current = moved;
                _settings = _settings with { Port = moved.Name };
            }
            _link = _open(_settings);
            _deviceId = current?.Id ?? _deviceId;
            _connected = true;
            _lastError = null;
            _waitingAfterLoss = false;
            Info($"Connected to {_settings.Port} at {_settings.Baud} {_settings.Format}");
            return true;
        }
        catch (Exception e) when (IsLinkFailure(e) || e is ArgumentException)
        {
            // After a loss the port being absent is expected and has already been reported.
            if (!_waitingAfterLoss && e.Message != _lastError)
                Info($"Cannot open {_settings.Port}: {Explain(e, _settings.Port)}. Retrying");
            _lastError = e.Message;
            return false;
        }
    }

    static string Explain(Exception e, string port) => e switch
    {
        FileNotFoundException => "the port does not exist. Is the board plugged in?",
        _ when port.StartsWith('/') && !File.Exists(port) => "the port does not exist. Is the board plugged in?",
        UnauthorizedAccessException when OperatingSystem.IsLinux() =>
            "access denied. Another program may be using it, or your user is not in the 'dialout' group",
        UnauthorizedAccessException => "access denied. Another program is probably using it",
        _ => e.Message.TrimEnd('.'),
    };

    static bool IsLinkFailure(Exception e) =>
        e is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException;

    void Probe()
    {
        _probeOutcome = null;
        if (_link is null)
        {
            Info("Not connected, so the speed cannot be checked");
            return;
        }
        int original = _settings.Baud;
        var samples = new List<ProbeSample>();
        try
        {
            foreach (int rate in BaudProbe.CommonRates.Prepend(original).Distinct())
            {
                if (_stop) return;
                _probeStatus = $"Checking {rate} baud...";
                try { _link.BaudRate = rate; }
                catch (Exception e) when (e is ArgumentOutOfRangeException or IOException) { continue; }
                var sample = Listen(rate);
                samples.Add(sample);
                if (sample is { IsConvincing: true, Data.Length: >= 64 }) break;
            }
            _link.BaudRate = original;
        }
        finally { _probeStatus = null; }

        int seen = samples.Sum(s => s.Data.Length);
        Info($"Speed check finished. {seen} bytes received during the check are not shown or logged");
        _probeOutcome = new ProbeOutcome(BaudProbe.Best(samples), seen);
    }

    ProbeSample Listen(int rate)
    {
        // Drop what was received around the speed change.
        Thread.Sleep(30);
        _link!.DiscardInput();
        var data = new List<byte>();
        var time = Stopwatch.StartNew();
        while (!_stop && time.Elapsed < _probeTime && data.Count < 200)
        {
            int n = _link.Read(_buffer);
            data.AddRange(_buffer.AsSpan(0, n));
        }
        return new ProbeSample(rate, [.. data]);
    }

    void CloseLink()
    {
        _connected = false;
        try { _link?.Dispose(); }
        catch (Exception e) when (IsLinkFailure(e)) { }  // closing an unplugged port may fail
        _link = null;
    }

    void Info(string message) => _events.Enqueue(LinkEvent.Info(DateTime.Now, message));

    void Post(EventKind kind, byte[] data) => _events.Enqueue(new LinkEvent(DateTime.Now, kind, data));
}
