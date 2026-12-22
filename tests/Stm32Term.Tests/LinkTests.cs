using System.Diagnostics;
using System.Text;

namespace Stm32Term.Tests;

public class BaudProbeTests
{
    static readonly byte[] Sample = Encoding.UTF8.GetBytes(string.Concat(
        Enumerable.Range(0, 8).Select(i => $"[{i * 250}] Temp={20 + i}.5 Hum=51 state=RUN\r\n")));

    public static TheoryData<int> Rates => new(BaudProbe.CommonRates);

    [Fact]
    public void Simulated_uart_at_the_right_rate_is_lossless()
        => Assert.Equal(Sample, UartSim.Receive(Sample, 115200, 115200));

    [Theory, MemberData(nameof(Rates))]
    public void Finds_the_true_rate(int actual)
    {
        var best = BaudProbe.Best(BaudProbe.CommonRates.Select(r => new ProbeSample(r, UartSim.Receive(Sample, actual, r))));
        Assert.Equal(actual, best?.Baud);
    }

    [Theory, MemberData(nameof(Rates))]
    public void No_wrong_rate_is_ever_convincing(int actual)
    {
        foreach (int r in BaudProbe.CommonRates.Where(r => r != actual))
            Assert.False(new ProbeSample(r, UartSim.Receive(Sample, actual, r)).IsConvincing, $"{actual} read at {r}");
    }

    [Fact]
    public void Binary_or_silent_boards_get_no_suggestion()
    {
        var noise = new byte[400];
        new Random(1).NextBytes(noise);
        Assert.Null(BaudProbe.Best(BaudProbe.CommonRates.Select(r => new ProbeSample(r, noise))));
        Assert.Null(BaudProbe.Best([new(9600, []), new(115200, [])]));
    }
}

public class LinkWorkerTests
{
    sealed class FakeLink : ILink
    {
        public readonly Queue<byte[]> Incoming = new();
        public readonly List<byte[]> Written = [];
        public volatile bool Unplugged;
        public int BaudRate { get; set; } = 115200;
        public int Read(byte[] buffer)
        {
            if (Unplugged) throw new IOException("gone");
            lock (Incoming)
                if (Incoming.TryDequeue(out var d)) { d.CopyTo(buffer, 0); return d.Length; }
            Thread.Sleep(1);
            return 0;
        }
        public void Write(byte[] data) => Written.Add(data);
        public void DiscardInput() { }
        public void Dispose() { }
    }

    static readonly LinkSettings Settings = new("COM5", 115200, SerialFormat.Default);

    static List<LinkEvent> ReadUntil(LinkWorker w, Func<LinkEvent, bool> stop)
    {
        var seen = new List<LinkEvent>();
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 5000)
        {
            while (w.TryRead(out var e)) { seen.Add(e); if (stop(e)) return seen; }
            Thread.Sleep(2);
        }
        throw new TimeoutException("Got: " + string.Join(" / ", seen.Select(Msg)));
    }

    static string Msg(LinkEvent e) => Encoding.UTF8.GetString(e.Data);

    [Fact]
    public void Survives_unplug_and_follows_the_board_to_its_new_port_name()
    {
        var first = new FakeLink();
        var second = new FakeLink();
        var opened = new List<string>();
        PortInfo[] ports = [new("COM5", "ST-Link", "board-1", true)];
        using var w = new LinkWorker(Settings, s =>
        {
            opened.Add(s.Port);
            return s.Port == "COM5" && !first.Unplugged ? first : s.Port == "COM7" ? second : throw new IOException("no such port");
        }, () => ports, retry: TimeSpan.FromMilliseconds(20));

        ReadUntil(w, e => Msg(e).StartsWith("Connected"));
        first.Unplugged = true;
        ReadUntil(w, e => Msg(e).StartsWith("Disconnected"));
        Assert.False(w.IsConnected);

        ports = [new("COM7", "ST-Link", "board-1", true)];
        ReadUntil(w, e => Msg(e).StartsWith("Connected to COM7"));
        lock (second.Incoming) second.Incoming.Enqueue("back"u8.ToArray());
        ReadUntil(w, e => e.Kind == EventKind.Rx && Msg(e) == "back");
        Assert.Equal("COM7", w.Settings.Port);
    }

    [Fact]
    public void Repeated_open_failures_are_reported_once()
    {
        int tries = 0;
        using var w = new LinkWorker(Settings, _ => { tries++; throw new UnauthorizedAccessException("denied"); }, () => [],
            retry: TimeSpan.FromMilliseconds(5));
        SpinWait.SpinUntil(() => tries > 5, 5000);
        var notices = 0;
        while (w.TryRead(out _)) notices++;
        Assert.True(tries > 5);
        Assert.Equal(1, notices);
    }

    [Fact]
    public void Sending_while_disconnected_says_so()
    {
        using var w = new LinkWorker(Settings, _ => throw new IOException("x"), () => [], TimeSpan.FromMilliseconds(5));
        w.Send([1]);
        ReadUntil(w, e => Msg(e).Contains("not sent"));
    }

    [Fact]
    public void Probe_finds_the_demo_boards_rate_and_restores_the_old_one()
    {
        using var w = new LinkWorker(Settings with { Baud = 9600 }, s => new DemoLink(s.Baud, intervalMs: 20), () => [],
            TimeSpan.FromMilliseconds(5), probeTime: TimeSpan.FromMilliseconds(400));
        ReadUntil(w, e => Msg(e).StartsWith("Connected"));
        w.StartProbe();
        Assert.True(SpinWait.SpinUntil(() => w.ProbeOutcome != null, 30000));
        Assert.Equal(DemoLink.BoardBaud, w.ProbeOutcome!.Best?.Baud);
        Assert.Equal(9600, w.Settings.Baud);
    }
}

public class PortFinderTests
{
    [Theory]
    [InlineData(0x0483, 0x374B, true, "ST-Link")]
    [InlineData(0x0483, 0x3754, true, "ST-Link")]
    [InlineData(0x0483, 0x5740, false, "STM32 USB serial")]
    [InlineData(0x10C4, 0xEA60, false, "CP2102")]
    public void Describes_usb_devices(int vid, int pid, bool stLink, string text)
    {
        var p = PortFinder.FromUsb("COM5", vid, pid, "CP2102", "S1");
        Assert.Equal(stLink, p.IsStLink);
        Assert.Contains(text, p.Description);
    }

    [Fact]
    public void Linux_reads_usb_details_from_sysfs()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var dev = Path.Combine(root, "devices/usb1/1-1");
            var tty = Path.Combine(dev, "1-1:1.2/tty/ttyACM0");
            Directory.CreateDirectory(tty);
            Directory.CreateDirectory(Path.Combine(root, "class/tty"));
            Directory.CreateSymbolicLink(Path.Combine(root, "class/tty/ttyACM0"), tty);
            File.WriteAllText(Path.Combine(dev, "idVendor"), "0483\n");
            File.WriteAllText(Path.Combine(dev, "idProduct"), "374b\n");
            File.WriteAllText(Path.Combine(dev, "serial"), "066DFF\n");
            var p = PortFinder.DescribeLinux(root, "/dev/ttyACM0");
            Assert.True(p.IsStLink);
            Assert.Contains("066DFF", p.Id);
            Assert.Null(PortFinder.DescribeLinux(root, "/dev/ttyS0").Id);
        }
        finally { Directory.Delete(root, true); }
    }
}

public class SerialFormatTests
{
    [Theory]
    [InlineData("8N1")]
    [InlineData("8E1")]
    [InlineData("7O2")]
    public void Round_trips(string s) => Assert.Equal(s, SerialFormat.Parse(s)!.ToString());

    [Theory]
    [InlineData("9N1")]
    [InlineData("8X1")]
    [InlineData("")]
    public void Rejects_invalid(string s) => Assert.Null(SerialFormat.Parse(s));
}
