using System.Text;

namespace Stm32Term.Tests;

public class LineAssemblerTests
{
    static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);

    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    static LinkEvent Rx(byte[] data, int ms = 0) => new(T0.AddMilliseconds(ms), EventKind.Rx, data);

    static (LineAssembler, List<Line>) Make(ViewMode mode)
    {
        var lines = new List<Line>();
        return (new LineAssembler(mode, lines.Add), lines);
    }

    static List<Line> Run(ViewMode mode, params (int ms, byte[] data)[] chunks)
    {
        var (a, lines) = Make(mode);
        foreach (var (ms, data) in chunks) a.Feed(Rx(data, ms));
        a.Tick(T0.AddMilliseconds(chunks[^1].ms + 1000));
        return lines;
    }

    [Fact]
    public void Text_lines_split_on_newline()
    {
        var l = Run(ViewMode.Auto, (0, B("one\r\ntwo\n\nthree\r\n")));
        Assert.Equal(["one", "two", "", "three"], l.Select(x => ByteText.Text(x.Body)));
        Assert.All(l, x => Assert.Equal(LineKind.Text, x.Kind));
    }

    [Fact]
    public void Binary_frame_becomes_one_hex_line()
    {
        byte[] frame = [0xAA, 0x55, 0x01, 0x0C, 0xFF, 0x3E];
        var l = Assert.Single(Run(ViewMode.Auto, (0, frame)));
        Assert.Equal(LineKind.Hex, l.Kind);
        Assert.Equal(frame, l.Body);
    }

    [Fact]
    public void Binary_frame_containing_newline_byte_stays_together()
    {
        byte[] frame = [0xAA, 0x55, 0x0A, 0x01, 0x0A, 0xFE];
        Assert.Equal(frame, Assert.Single(Run(ViewMode.Auto, (0, frame))).Body);
    }

    [Fact]
    public void Text_binary_text_are_separated()
    {
        var l = Run(ViewMode.Auto, (0, B("Temp=24.6\r\n")), (100, [0xAA, 0x55, 1, 0xFF]), (300, B("ADC ready\r\n")));
        Assert.Equal([LineKind.Text, LineKind.Hex, LineKind.Text], l.Select(x => x.Kind));
        Assert.Equal(T0.AddMilliseconds(300), l[2].Time);
    }

    [Fact]
    public void Text_right_after_binary_without_a_gap_is_still_readable()
    {
        var l = Run(ViewMode.Auto, (0, [0xAA, 0x55, 1, 0xFF, .. B("ADC ready\r\n")]));
        Assert.Equal("ADC ready", ByteText.Text(l[^1].Body));
        Assert.Equal(LineKind.Text, l[^1].Kind);
    }

    [Fact]
    public void Prompt_without_newline_is_visible_and_not_swallowed_by_later_binary()
    {
        var (a, lines) = Make(ViewMode.Auto);
        a.Feed(Rx(B("cmd> ")));
        a.Tick(T0.AddSeconds(5));
        Assert.Empty(lines);
        Assert.Equal("cmd> ", ByteText.Text(a.Preview.Single().Body));
        a.Feed(Rx([0xAA, 0x55, 0, 0xFF], 6000));
        a.Tick(T0.AddSeconds(8));
        Assert.Equal([LineKind.Text, LineKind.Hex], lines.Select(x => x.Kind));
    }

    [Fact]
    public void Slow_text_is_one_line()
        => Assert.Equal("Temp=24", ByteText.Text(Assert.Single(Run(ViewMode.Auto, (0, B("Temp=")), (500, B("24\r\n")))).Body));

    [Theory]
    [InlineData("caf\u00e9 24\u00b0C\r\nnext\r\n")]
    public void Any_split_across_reads_gives_the_same_lines(string s)
    {
        var data = B(s);
        for (int cut = 1; cut < data.Length; cut++)
        {
            var l = Run(ViewMode.Auto, (0, data[..cut]), (1, data[cut..]));
            Assert.Equal(["café 24°C", "next"], l.Select(x => ByteText.Text(x.Body)));
        }
    }

    [Fact]
    public void One_bad_byte_keeps_the_line_as_text()
    {
        var l = Assert.Single(Run(ViewMode.Auto, (0, [.. B("Temp=24.6"), 0xB0, .. B("C\r\n")])));
        Assert.Equal(LineKind.Text, l.Kind);
        Assert.Equal("Temp=24.6<B0>C", ByteText.Text(l.Body));
    }

    [Fact]
    public void Bare_carriage_return_ends_a_line()
        => Assert.Equal(["10%", "20%"], Run(ViewMode.Auto, (0, B("10%\r20%\r"))).Select(x => ByteText.Text(x.Body)));

    [Fact]
    public void Text_without_newline_is_cut_without_splitting_a_character()
    {
        var l = Run(ViewMode.Auto, (0, B(new string('°', 300) + "\n")));
        Assert.True(l.Count > 1);
        Assert.Equal(new string('°', 300), string.Concat(l.Select(x => ByteText.Text(x.Body))));
    }

    [Fact]
    public void Hex_mode_rows_are_16_bytes_and_a_gap_starts_a_new_row()
    {
        var l = Run(ViewMode.Hex, (0, new byte[20]), (200, B("hi\n")));
        Assert.Equal([16, 4, 3], l.Select(x => x.Body.Length));
    }

    [Fact]
    public void Text_mode_never_uses_hex_rows()
        => Assert.All(Run(ViewMode.Text, (0, [0xAA, 0x55, 0, 0x0A, 0xFF, 0x0A])), x => Assert.Equal(LineKind.Text, x.Kind));

    [Theory]
    [InlineData(ViewMode.Auto)]
    [InlineData(ViewMode.Text)]
    [InlineData(ViewMode.Hex)]
    public void No_byte_is_lost_or_reordered(ViewMode mode)
    {
        var rnd = new Random(42);
        for (int run = 0; run < 200; run++)
        {
            var (a, lines) = Make(mode);
            var sent = new List<byte>();
            int ms = 0;
            for (int i = 0; i < 40; i++)
            {
                byte[] c = rnd.Next(3) switch
                {
                    0 => B("value=" + rnd.Next(1000) + (rnd.Next(2) == 0 ? "\r\n" : "")),
                    1 => B("\r"),
                    _ => RandomBytes(rnd),
                };
                sent.AddRange(c);
                ms += rnd.Next(120);
                a.Feed(Rx(c, ms));
            }
            a.Finish();
            Assert.Equal(sent, lines.SelectMany(l => l.Raw));
        }
    }

    static byte[] RandomBytes(Random r) { var b = new byte[r.Next(1, 40)]; r.NextBytes(b); return b; }

    [Fact]
    public void Sent_data_and_notices_appear_in_order()
    {
        var (a, lines) = Make(ViewMode.Auto);
        a.Feed(Rx(B("> ")));
        a.Feed(new(T0, EventKind.Tx, B("help\r\n")));
        a.Feed(LinkEvent.Info(T0, "Disconnected"));
        Assert.Equal([LineKind.Text, LineKind.Sent, LineKind.Info], lines.Select(x => x.Kind));
    }
}
