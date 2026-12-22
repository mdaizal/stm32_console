using System.IO.Ports;

namespace Stm32Term;

/// <summary>An open connection. Only the link worker's thread touches it.</summary>
public interface ILink : IDisposable
{
    int BaudRate { get; set; }

    /// <summary>Returns the bytes available, or 0 after a few milliseconds of silence. Throws when the link is gone.</summary>
    int Read(byte[] buffer);

    void Write(byte[] data);

    void DiscardInput();
}

public sealed record LinkSettings(string Port, int Baud, SerialFormat Format);

/// <summary>Data bits, parity and stop bits, written like "8N1".</summary>
public sealed record SerialFormat(int DataBits, Parity Parity, StopBits StopBits)
{
    public static readonly SerialFormat Default = new(8, Parity.None, StopBits.One);

    public static SerialFormat? Parse(string s)
    {
        if (s.Length != 3 || s[0] is not ('7' or '8') || s[2] is not ('1' or '2')) return null;
        Parity? parity = char.ToUpperInvariant(s[1]) switch
        {
            'N' => Parity.None, 'E' => Parity.Even, 'O' => Parity.Odd, _ => null,
        };
        return parity is null ? null : new(s[0] - '0', parity.Value, s[2] == '1' ? StopBits.One : StopBits.Two);
    }

    public override string ToString() => $"{DataBits}{Parity.ToString()[0]}{(StopBits == StopBits.One ? 1 : 2)}";
}
