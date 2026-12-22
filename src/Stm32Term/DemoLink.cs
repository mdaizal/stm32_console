using System.Diagnostics;
using System.Text;

namespace Stm32Term;

/// <summary>A pretend board that mixes text, binary frames and awkward bytes. It runs at 115200 baud.</summary>
public sealed class DemoLink(int baud, int intervalMs = 250) : ILink
{
    public const int BoardBaud = 115200;

    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly Queue<byte[]> _replies = new();
    readonly Random _random = new();
    long _next = 200;
    int _count;

    public int BaudRate { get; set; } = baud;

    public int Read(byte[] buffer)
    {
        byte[]? data = null;
        if (_replies.Count > 0) data = _replies.Dequeue();
        else if (_clock.ElapsedMilliseconds >= _next)
        {
            _next = _clock.ElapsedMilliseconds + intervalMs;
            data = NextMessage();
        }
        if (data is null)
        {
            Thread.Sleep(5);
            return 0;
        }
        if (BaudRate != BoardBaud) data = UartSim.Receive(data, BoardBaud, BaudRate);
        int n = Math.Min(data.Length, buffer.Length);
        Array.Copy(data, buffer, n);
        return n;
    }

    public void Write(byte[] data)
    {
        if (BaudRate == BoardBaud) _replies.Enqueue([.. "echo: "u8, .. data, .. "\r\n"u8]);
    }

    public void DiscardInput() { }

    public void Dispose() { }

    byte[] NextMessage()
    {
        double temp = 24 + _random.NextDouble();
        return (_count++ % 8) switch
        {
            1 => Encoding.UTF8.GetBytes(FormattableString.Invariant($"Temp={temp:F1}°C Hum=51\r\n")),
            3 => BinaryFrame(),
            4 => "\x1b[33mWARN\x1b[0m battery low\r\n"u8.ToArray(),
            6 => [.. "Temp=24.6"u8, 0xB0, .. "C (Latin-1 degree sign)\r\n"u8],
            _ => Encoding.UTF8.GetBytes($"[{_clock.ElapsedMilliseconds,6}] ADC ch{_count % 4} = {_random.Next(4096)}\r\n"),
        };
    }

    byte[] BinaryFrame()
    {
        var frame = new byte[12];
        _random.NextBytes(frame);
        (frame[0], frame[1], frame[2]) = (0xAA, 0x55, 0x09);
        return frame;
    }
}
