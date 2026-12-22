using System.Globalization;

namespace Stm32Term;

public static class HexInput
{
    /// <summary>Parses "AA 55 0D", "aa550d" or "0xAA,0x55".</summary>
    public static bool TryParse(string text, out byte[] bytes)
    {
        bytes = [];
        var result = new List<byte>();
        foreach (var token in text.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var t = token;
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                t = t[2..];
                if (t.Length == 1) t = "0" + t;
            }
            if (t.Length == 0 || t.Length % 2 != 0) return false;
            for (int i = 0; i < t.Length; i += 2)
            {
                if (!byte.TryParse(t.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte b))
                    return false;
                result.Add(b);
            }
        }
        bytes = [.. result];
        return bytes.Length > 0;
    }
}
