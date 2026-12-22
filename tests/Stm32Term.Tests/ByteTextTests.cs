using System.Text;

namespace Stm32Term.Tests;

public class ByteTextTests
{
    [Fact]
    public void Every_possible_byte_is_visible_and_harmless()
    {
        for (int b = 0; b < 256; b++)
        {
            foreach (var s in new[] { ByteText.Text([(byte)b]), ByteText.Hex([(byte)b]) })
            {
                Assert.NotEmpty(s);
                Assert.DoesNotContain(s, char.IsControl);
            }
        }
    }

    [Fact]
    public void Escape_sequences_are_shown_not_executed()
        => Assert.Equal("␛[31mERR␛[0m", ByteText.Text("\x1b[31mERR\x1b[0m"u8));

    [Fact]
    public void Direction_overrides_are_escaped()
        => Assert.Equal("a<E2 80 AE>b", ByteText.Text(Encoding.UTF8.GetBytes("a\u202Eb")));

    [Fact]
    public void Hex_row_layout()
    {
        Assert.Equal("AA 55 41 0A" + new string(' ', 36) + " |.UA.|", ByteText.Hex([0xAA, 0x55, 0x41, 0x0A]));
        Assert.True(13 + ByteText.Hex(new byte[16]).Length <= 80);
    }

    [Fact]
    public void Wrap_respects_wide_characters_and_loses_nothing()
    {
        var parts = ByteText.Wrap("温度ab温", 5).ToList();
        Assert.Equal(["温度a", "b温"], parts);
        Assert.Equal([""], ByteText.Wrap("", 5));
    }
}

public class HexInputTests
{
    [Theory]
    [InlineData("AA 55 0d", new byte[] { 0xAA, 0x55, 0x0D })]
    [InlineData("aa550D", new byte[] { 0xAA, 0x55, 0x0D })]
    [InlineData("0xAA,0x5", new byte[] { 0xAA, 0x05 })]
    public void Accepts_common_spellings(string s, byte[] expected)
    {
        Assert.True(HexInput.TryParse(s, out var b));
        Assert.Equal(expected, b);
    }

    [Theory]
    [InlineData("")]
    [InlineData("GG")]
    [InlineData("AA5")]
    [InlineData("0x")]
    public void Rejects_everything_else(string s) => Assert.False(HexInput.TryParse(s, out _));
}
