using System.Buffers;
using System.Globalization;
using System.Text;

namespace Stm32Term;

/// <summary>Turns arbitrary bytes into strings that are safe to print: no control character survives.</summary>
public static class ByteText
{
    public const int HexRow = 16;

    /// <summary>UTF-8 text, with control bytes as symbols (␛) and undecodable bytes as &lt;B0&gt;.</summary>
    public static string Text(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length);
        while (!bytes.IsEmpty)
        {
            var status = Rune.DecodeFromUtf8(bytes, out var rune, out int len);
            if (status != OperationStatus.Done) AppendHex(sb, bytes[..len]);
            else if (rune.Value == '\t') sb.Append("    ");
            else if (rune.Value < 0x20) sb.Append((char)(0x2400 + rune.Value));
            else if (rune.Value == 0x7F) sb.Append('\u2421');
            else if (IsPrintable(rune)) sb.Append(rune);
            else AppendHex(sb, bytes[..len]);
            bytes = bytes[len..];
        }
        return sb.ToString();
    }

    /// <summary>One hex row with its printable ASCII beside it.</summary>
    public static string Hex(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(HexRow * 4 + 2);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(bytes[i].ToString("X2"));
        }
        sb.Append(' ', Math.Max(0, HexRow * 3 - 1 - sb.Length)).Append(" |");
        foreach (byte b in bytes) sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
        return sb.Append('|').ToString();
    }

    /// <summary>Number of bytes that would not occur in ordinary firmware text output.</summary>
    public static int CountUnreadable(ReadOnlySpan<byte> bytes)
    {
        int bad = 0;
        while (!bytes.IsEmpty)
        {
            if (!NextIsReadable(bytes, out int len)) bad += len;
            bytes = bytes[len..];
        }
        return bad;
    }

    /// <summary>Index just past the last unreadable byte, or 0 if all are readable.</summary>
    public static int EndOfUnreadable(ReadOnlySpan<byte> bytes)
    {
        int end = 0;
        for (int i = 0; i < bytes.Length;)
        {
            bool ok = NextIsReadable(bytes[i..], out int len);
            i += len;
            if (!ok) end = i;
        }
        return end;
    }

    /// <summary>True when the last bytes are the start of a UTF-8 character that has not fully arrived.</summary>
    public static bool HasIncompleteTail(ReadOnlySpan<byte> bytes)
    {
        for (int n = 1; n <= Math.Min(3, bytes.Length); n++)
        {
            if ((bytes[^n] & 0xC0) == 0x80) continue;
            return Rune.DecodeFromUtf8(bytes[^n..], out _, out _) == OperationStatus.NeedMoreData;
        }
        return false;
    }

    /// <summary>Splits printable text into rows that fit in <paramref name="width"/> terminal columns.</summary>
    public static IEnumerable<string> Wrap(string s, int width)
    {
        int start = 0, used = 0, i = 0;
        while (i < s.Length)
        {
            Rune.DecodeFromUtf16(s.AsSpan(i), out var rune, out int len);
            int w = Width(rune);
            if (used + w > width && i > start)
            {
                yield return s[start..i];
                start = i;
                used = 0;
            }
            used += w;
            i += len;
        }
        yield return s[start..];
    }

    public static int Width(string s)
    {
        int w = 0;
        foreach (var r in s.EnumerateRunes()) w += Width(r);
        return w;
    }

    static int Width(Rune r)
    {
        if (Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark) return 0;
        return r.Value is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3
            or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE6F or >= 0xFF00 and <= 0xFF60
            or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD ? 2 : 1;
    }

    static bool NextIsReadable(ReadOnlySpan<byte> bytes, out int len)
    {
        if (Rune.DecodeFromUtf8(bytes, out var r, out len) != OperationStatus.Done) return false;
        return r.Value is '\t' or '\r' or '\n' or 0x1B or 0x07 or 0x08 or 0x0C || IsPrintable(r);
    }

    static bool IsPrintable(Rune r) => Rune.GetUnicodeCategory(r) is not (
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or
        UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or
        UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    static void AppendHex(StringBuilder sb, ReadOnlySpan<byte> bytes)
    {
        sb.Append('<');
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(bytes[i].ToString("X2"));
        }
        sb.Append('>');
    }
}
