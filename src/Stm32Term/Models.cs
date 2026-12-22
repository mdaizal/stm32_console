using System.Text;

namespace Stm32Term;

public enum ViewMode { Auto, Text, Hex }

public enum EventKind { Rx, Tx, Info }

/// <summary>Something that happened on the link: bytes in, bytes out, or a notice for the user.</summary>
public sealed record LinkEvent(DateTime Time, EventKind Kind, byte[] Data)
{
    public static LinkEvent Info(DateTime time, string message) =>
        new(time, EventKind.Info, Encoding.UTF8.GetBytes(message));
}

public enum LineKind { Text, Hex, Sent, Info }

/// <summary>One display line. Raw is exactly what arrived; Body leaves out a text line's line ending.</summary>
public sealed record Line(DateTime Time, LineKind Kind, byte[] Raw)
{
    public byte[] Body { get; } = Kind == LineKind.Text ? TrimEnding(Raw) : Raw;

    public string Content => Kind == LineKind.Hex ? ByteText.Hex(Body) : ByteText.Text(Body);

    static byte[] TrimEnding(byte[] raw)
    {
        int end = raw.Length;
        if (end > 0 && raw[end - 1] == '\n') end--;
        if (end > 0 && raw[end - 1] == '\r') end--;
        return raw[..end];
    }
}
