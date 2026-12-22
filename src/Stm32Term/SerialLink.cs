using System.Diagnostics;
using System.IO.Ports;

namespace Stm32Term;

public sealed class SerialLink : ILink
{
    readonly SerialPort _port;
    readonly Stopwatch _sinceCheck = Stopwatch.StartNew();

    public SerialLink(LinkSettings s)
    {
        _port = new SerialPort(s.Port, s.Baud, s.Format.Parity, s.Format.DataBits, s.Format.StopBits)
        {
            ReadBufferSize = 1 << 20,
            WriteTimeout = 2000,
            Handshake = Handshake.None,
            // Otherwise a byte with a parity error would silently be replaced by '?'.
            ParityReplace = 0,
        };
        try { _port.Open(); }
        catch { _port.Dispose(); throw; }

        // Firmware using the chip's own USB port often waits for DTR before it prints.
        // Virtual ports may not have these lines, which is fine.
        try
        {
            _port.DtrEnable = true;
            _port.RtsEnable = true;
        }
        catch (IOException) { }
    }

    public int BaudRate { get => _port.BaudRate; set => _port.BaudRate = value; }

    public int Read(byte[] buffer)
    {
        int available = _port.BytesToRead;
        if (available > 0) return _port.Read(buffer, 0, Math.Min(available, buffer.Length));

        // Not every driver reports an unplugged device as an error, so also look for the port itself.
        if (_sinceCheck.ElapsedMilliseconds > 500)
        {
            _sinceCheck.Restart();
            bool present = OperatingSystem.IsWindows()
                ? SerialPort.GetPortNames().Contains(_port.PortName, StringComparer.OrdinalIgnoreCase)
                : File.Exists(_port.PortName);
            if (!present) throw new IOException("the port disappeared");
        }
        Thread.Sleep(5);
        return 0;
    }

    public void Write(byte[] data) => _port.Write(data, 0, data.Length);

    public void DiscardInput() => _port.DiscardInBuffer();

    public void Dispose() => _port.Dispose();
}
