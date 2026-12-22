using System.Text;

namespace Stm32Term.Tests;

public sealed class SessionTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory().FullName;
    static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);

    public void Dispose() => Directory.Delete(_dir, true);

    static LinkEvent Rx(byte[] d, int ms = 0) => new(T0.AddMilliseconds(ms), EventKind.Rx, d);

    [Fact]
    public void Raw_log_is_byte_for_byte_and_readable_log_has_everything()
    {
        var data = new byte[5000];
        new Random(3).NextBytes(data);
        using var s = new Session(ViewMode.Auto);
        s.StartLog(_dir, T0);
        s.Add(Rx(data));
        s.Add(Rx("Temp=1\r\n"u8.ToArray(), 500));
        s.Add(new(T0.AddSeconds(1), EventKind.Tx, "help\r\n"u8.ToArray()));
        s.Add(Rx("no newline"u8.ToArray(), 2000));
        s.StopLog();
        Assert.Equal([.. data, .. "Temp=1\r\nno newline"u8], File.ReadAllBytes(Directory.GetFiles(_dir, "*.bin").Single()));
        var log = File.ReadAllText(Directory.GetFiles(_dir, "*.log").Single());
        Assert.Contains("2026-01-01 12:00:00.500 RX   Temp=1", log);
        Assert.Contains("SENT help", log);
        Assert.Contains("no newline", log);
    }

    [Fact]
    public void Local_echo_off_hides_only_sent_lines_and_on_brings_them_back()
    {
        using var s = new Session(ViewMode.Auto);
        s.StartLog(_dir, T0);
        s.SetLocalEcho(false);
        s.Add(new(T0, EventKind.Tx, "makan\r\n"u8.ToArray()));
        s.Add(LinkEvent.Info(T0, "notice"));
        s.Add(Rx("makan\r\n"u8.ToArray()));
        Assert.Equal([LineKind.Info, LineKind.Info, LineKind.Text], s.Lines.Select(l => l.Kind));
        s.SetMode(ViewMode.Text);
        Assert.DoesNotContain(s.Lines, l => l.Kind == LineKind.Sent);
        s.SetLocalEcho(true);
        Assert.Equal([LineKind.Info, LineKind.Sent, LineKind.Info, LineKind.Text], s.Lines.Select(l => l.Kind));
        s.StopLog();
        Assert.Contains("SENT makan", File.ReadAllText(Directory.GetFiles(_dir, "*.log").Single()));
    }

    [Fact]
    public void Two_logs_in_the_same_second_do_not_overwrite()
    {
        using var s = new Session(ViewMode.Auto);
        s.StartLog(_dir, T0); s.StopLog();
        s.StartLog(_dir, T0); s.StopLog();
        Assert.Equal(2, Directory.GetFiles(_dir, "*.bin").Length);
    }

    [Fact]
    public void Unusable_log_folder_gives_a_notice_and_capture_continues()
    {
        var file = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(file, "");
        using var s = new Session(ViewMode.Auto);
        s.StartLog(file, T0);
        Assert.False(s.IsLogging);
        Assert.Contains("Cannot write", s.Lines[^1].Content);
        s.Add(Rx("still here\n"u8.ToArray()));
        Assert.Equal("still here", s.Lines[^1].Content);
    }

    [Fact]
    public void Changing_view_re_renders_what_was_received()
    {
        using var s = new Session(ViewMode.Text);
        s.Add(Rx([0xAA, 0x55, 0x00, 0xFF, 0x0A]));
        Assert.Equal(LineKind.Text, s.Lines[0].Kind);
        s.SetMode(ViewMode.Hex);
        s.Tick(T0.AddSeconds(1));
        Assert.StartsWith("AA 55 00 FF 0A", s.Lines.Single().Content);
    }

    [Fact]
    public void Switching_view_with_a_full_history_is_quick()
    {
        using var s = new Session(ViewMode.Auto);
        var chunk = new byte[400];
        var random = new Random(5);
        for (int i = 0; i < Session.MaxHistoryBytes / chunk.Length; i++)
        {
            random.NextBytes(chunk);
            s.Add(Rx([.. chunk], i * 4));
        }
        var time = System.Diagnostics.Stopwatch.StartNew();
        s.SetMode(ViewMode.Hex);
        s.SetMode(ViewMode.Auto);
        Console.WriteLine($"two view switches over 4 MB: {time.ElapsedMilliseconds} ms");
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Memory_is_bounded_and_line_numbers_stay_stable()
    {
        using var s = new Session(ViewMode.Auto);
        for (int i = 0; i < Session.MaxLines + 10_000; i++) s.Add(Rx(Encoding.ASCII.GetBytes($"line {i}\n")));
        Assert.True(s.Lines.Count <= Session.MaxLines);
        Assert.Equal($"line {s.FirstLine}", s.Lines[0].Content);
        for (int i = 0; i < 100; i++) s.Add(Rx(new byte[100_000]));
        Assert.True(s.HistoryBytes <= Session.MaxHistoryBytes);
    }
}

public class ScreenTests
{
    static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);

    static ScreenState State(Session s) => new(s, new LinkSettings("COM5", 115200, SerialFormat.Default), true, 12480);

    static Session Filled(int n)
    {
        var s = new Session(ViewMode.Auto);
        for (int i = 0; i < n; i++) s.Add(new(T0, EventKind.Rx, Encoding.UTF8.GetBytes($"line {i}\n")));
        return s;
    }

    static string[] Render(ScreenState st, int w = 80, int h = 24) => [.. Screen.Build(st, w, h).Select(r => r.PlainText)];

    [Theory]
    [InlineData(80, 24)]
    [InlineData(200, 60)]
    [InlineData(40, 8)]
    [InlineData(10, 3)]
    [InlineData(1, 1)]
    public void Frame_always_fits_the_window(int w, int h)
    {
        using var s = Filled(100);
        s.Add(new(T0, EventKind.Rx, Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("温度 wide ", 20)) + "\n")));
        foreach (var st in new[] { State(s), State(s) with { Input = new string('x', 300) },
            State(s) with { Picker = new Picker("Port", ["COM5  ST-Link", "COM6"], 1) } })
        {
            var rows = Render(st, w, h);
            Assert.Equal(h, rows.Length);
            Assert.All(rows, r => Assert.True(ByteText.Width(r) <= w, r));
        }
    }

    [Fact]
    public void Header_shows_the_connection()
    {
        using var s = Filled(1);
        var head = Render(State(s))[0];
        Assert.Contains("COM5", head);
        Assert.Contains("115200 8N1", head);
        Assert.Contains("connected", head);
        Assert.Contains("12,480 B", head);
    }

    [Fact]
    public void Follows_the_newest_line_or_stays_where_paused()
    {
        using var s = Filled(100);
        Assert.Contains(Render(State(s)), r => r.EndsWith("line 99"));
        var paused = Render(State(s) with { Anchor = 50 });
        Assert.Contains(paused, r => r.EndsWith("line 50"));
        Assert.DoesNotContain(paused, r => r.EndsWith("line 51"));
        Assert.Contains(paused, r => r.Contains("49 newer"));
        Assert.Contains(Render(State(s) with { Anchor = 0 }), r => r.EndsWith("line 5"));
    }

    [Fact]
    public void Header_says_when_local_echo_is_off_and_all_keys_fit_80_columns()
    {
        using var s = Filled(1);
        Assert.DoesNotContain("Echo off", Render(State(s))[0]);
        s.SetLocalEcho(false);
        var rows = Render(State(s));
        Assert.Contains("Echo off", rows[0]);
        Assert.Contains("F8 Echo", rows[^1]);
        Assert.Contains("Tab Hex", rows[^1]);
    }

    [Fact]
    public void Long_lines_wrap_instead_of_being_cut()
    {
        using var s = new Session(ViewMode.Auto);
        s.Add(new(T0, EventKind.Rx, Encoding.UTF8.GetBytes(new string('a', 100) + "END\n")));
        Assert.Contains(Render(State(s)), r => r.TrimEnd().EndsWith("aEND"));
    }

    [Fact]
    public void Unfinished_line_is_visible()
    {
        using var s = new Session(ViewMode.Auto);
        s.Add(new(T0, EventKind.Rx, "cmd> "u8.ToArray()));
        Assert.Contains(Render(State(s)), r => r.Contains("cmd> "));
    }
}

public class OptionsTests
{
    [Fact]
    public void Defaults()
    {
        var o = Options.Parse([]).Options!;
        Assert.Equal((null, 115200, "8N1", ViewMode.Auto, null, false), (o.Port, o.Baud, o.Format.ToString(), o.Mode, o.LogDir, o.Demo));
    }

    [Fact]
    public void Local_echo_option()
    {
        Assert.False(Options.Parse([]).Options!.NoEcho);
        Assert.True(Options.Parse(["--no-echo"]).Options!.NoEcho);
    }

    [Fact]
    public void All_options()
    {
        var o = Options.Parse(["COM7", "-b", "9600", "--format", "8e1", "--view", "hex", "--log", "out"]).Options!;
        Assert.Equal(("COM7", 9600, "8E1", ViewMode.Hex, "out"), (o.Port, o.Baud, o.Format.ToString(), o.Mode, o.LogDir));
    }

    [Theory]
    [InlineData("--baud", "fast")]
    [InlineData("--baud", "0")]
    [InlineData("--baud")]
    [InlineData("--format", "9N1")]
    [InlineData("--view", "7")]
    [InlineData("--nope")]
    [InlineData("COM1", "COM2")]
    public void Bad_input_gives_a_message(params string[] args) => Assert.NotNull(Options.Parse(args).Error);
}

public class UiTests
{
    static ConsoleKeyInfo Key(ConsoleKey k, char c = '\0', bool ctrl = false) => new(c, k, false, false, ctrl);

    sealed class Rig : IDisposable
    {
        public readonly List<byte[]> Sent = [];
        public readonly Session Session = new(ViewMode.Auto);
        public readonly Ui Ui;
        public int? Baud;
        public string? Port;
        public Rig() => Ui = new Ui(Session, new UiActions(Sent.Add, p => Port = p, b => Baud = b, () => { },
            () => [new("COM5", "ST-Link", "x", true), new("COM6", "", null, false)]), ".", "COM5", 115200);
        public void Type(string s) { foreach (char c in s) Ui.HandleKey(Key(ConsoleKey.NoName, c), 80, 24); }
        public void Press(ConsoleKey k) => Ui.HandleKey(Key(k), 80, 24);
        public void Dispose() => Session.Dispose();
    }

    [Fact]
    public void Sends_text_with_the_chosen_line_ending()
    {
        using var r = new Rig();
        r.Type("hi°"); r.Press(ConsoleKey.Enter);
        r.Press(ConsoleKey.F7); r.Type("x"); r.Press(ConsoleKey.Enter);
        Assert.Equal("hi°\r\n"u8.ToArray(), r.Sent[0]);
        Assert.Equal("x\n"u8.ToArray(), r.Sent[1]);
    }

    [Fact]
    public void Sends_hex_and_keeps_bad_hex_for_correction()
    {
        using var r = new Rig();
        r.Press(ConsoleKey.Tab);
        r.Type("AA 5"); r.Press(ConsoleKey.Enter);
        Assert.Empty(r.Sent);
        Assert.Equal("AA 5", r.Ui.Input);
        r.Type("5"); r.Press(ConsoleKey.Enter);
        Assert.Equal([0xAA, 0x55], r.Sent.Single());
        Assert.Equal("", r.Ui.Input);
    }

    [Fact]
    public void Chooses_port_and_speed()
    {
        using var r = new Rig();
        r.Press(ConsoleKey.F2); r.Press(ConsoleKey.DownArrow); r.Press(ConsoleKey.Enter);
        Assert.Equal("COM6", r.Port);
        r.Press(ConsoleKey.F3); r.Type("250000"); r.Press(ConsoleKey.Enter);
        Assert.Equal(250000, r.Baud);
        Assert.Null(r.Ui.Picker);
    }

    [Fact]
    public void F8_switches_local_echo()
    {
        using var r = new Rig();
        r.Press(ConsoleKey.F8);
        Assert.False(r.Session.LocalEcho);
        r.Press(ConsoleKey.F8);
        Assert.True(r.Session.LocalEcho);
    }

    [Fact]
    public void Pause_and_scroll()
    {
        using var r = new Rig();
        for (int i = 0; i < 100; i++) r.Session.Add(new(DateTime.Now, EventKind.Rx, "x\n"u8.ToArray()));
        r.Press(ConsoleKey.F5);
        Assert.Equal(99, r.Ui.Anchor);
        r.Press(ConsoleKey.F5);
        Assert.Null(r.Ui.Anchor);
        r.Press(ConsoleKey.PageUp);
        Assert.True(r.Ui.Anchor < 99);
        r.Press(ConsoleKey.PageDown);
        Assert.Null(r.Ui.Anchor);
    }
}
