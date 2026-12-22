using System.Globalization;

namespace Stm32Term;

public enum Style { Normal, Dim, Good, Bad, Accent, Selected }

public readonly record struct Span(string Text, Style Style);

public sealed record Row(params Span[] Spans)
{
    public static readonly Row Empty = new();
    public string PlainText => string.Concat(Spans.Select(s => s.Text));
}

public sealed record Picker(string Title, IReadOnlyList<string> Items, int Selected, string? Typed = null);

public sealed record ScreenState(Session Session, LinkSettings Link, bool Connected, long Received)
{
    public string Input { get; init; } = "";
    public bool HexInput { get; init; }
    public string LineEnding { get; init; } = "CR LF";
    public string? Message { get; init; }
    public Picker? Picker { get; init; }

    /// <summary>Line at the bottom of the view, or null to follow the newest.</summary>
    public long? Anchor { get; init; }
}

/// <summary>Builds the whole screen as rows. Has no side effects, so it can be tested without a terminal.</summary>
public static class Screen
{
    const int FixedRows = 5;
    const int TimeColumn = 13;

    public static int BodyHeight(int height) => Math.Max(1, height - FixedRows);

    public static IReadOnlyList<Row> Build(ScreenState s, int width, int height)
    {
        var rows = new List<Row>();
        if (width < 30 || height < FixedRows + 2)
        {
            rows.Add(new Row(new Span("Window too small", Style.Bad)));
        }
        else
        {
            rows.Add(Header(s));
            rows.Add(Rule(width, ""));
            var body = s.Picker is { } p ? PickerRows(p, BodyHeight(height)) : DataRows(s, width, BodyHeight(height));
            rows.AddRange(body);
            while (rows.Count < 2 + BodyHeight(height)) rows.Add(Row.Empty);
            rows.Add(Rule(width, s.Anchor is { } a ? $" PAUSED, {s.Session.LastLine - a:N0} newer lines, End to resume " : ""));
            rows.Add(InputRow(s, width));
            rows.Add(new Row(new Span(s.Picker != null
                ? " Up/Down choose  Enter OK  Esc cancel"
                : "F10 Quit  F2 Port  F3 Baud  F4 View  F5 Pause  F6 Log  F7 EOL  F8 Echo  Tab Hex", Style.Dim)));
        }
        while (rows.Count < height) rows.Add(Row.Empty);
        return [.. rows.Take(height).Select(r => Clip(r, width))];
    }

    static Row Header(ScreenState s) => new(
        new($" {s.Link.Port}  {s.Link.Baud} {s.Link.Format}  ", Style.Normal),
        s.Connected ? new("● connected", Style.Good) : new("○ waiting", Style.Bad),
        new($"  {s.Session.Mode} view  RX {s.Received.ToString("N0", CultureInfo.InvariantCulture)} B", Style.Normal),
        new(s.Session.LocalEcho ? "" : "  Echo off", Style.Accent),
        new(s.Session.IsLogging ? "  ● LOG" : "", Style.Bad));

    static Row Rule(int width, string label) => label.Length == 0 || label.Length + 4 > width
        ? new(new Span(new string('─', width), Style.Dim))
        : new(new Span("──", Style.Dim), new Span(label, Style.Accent), new Span(new string('─', width - 2 - label.Length), Style.Dim));

    static Row InputRow(ScreenState s, int width)
    {
        string label = s.HexInput ? " hex> " : $" text+{s.LineEnding}> ";
        if (s.Message != null) return new(new Span(" " + s.Message, Style.Accent));

        // Show the end of long input, where the cursor is.
        var input = ByteText.Text(System.Text.Encoding.UTF8.GetBytes(s.Input));
        var last = ByteText.Wrap(input, Math.Max(2, width - label.Length - 1)).Last();
        return new(new(label, Style.Dim), new(last, Style.Normal), new("_", Style.Accent));
    }

    static List<Row> PickerRows(Picker p, int height)
    {
        var rows = new List<Row> { new(new Span(" " + p.Title, Style.Accent)) };
        if (p.Typed != null) rows.Add(new(new Span($" Other: {p.Typed}_", Style.Normal)));
        int room = Math.Max(1, height - rows.Count);
        int first = Math.Max(0, p.Selected - room + 1);
        for (int i = first; i < Math.Min(p.Items.Count, first + room); i++)
            rows.Add(i == p.Selected
                ? new(new Span($" > {p.Items[i]} ", Style.Selected))
                : new(new Span($"   {p.Items[i]}", Style.Normal)));
        return [.. rows.Take(height)];
    }

    static List<Row> DataRows(ScreenState s, int width, int height)
    {
        var session = s.Session;
        var rows = new List<Row>();
        if (session.Lines.Count == 0 && session.Preview.Count == 0) return rows;

        int bottom = session.Lines.Count - 1;
        if (s.Anchor is { } anchor) bottom = (int)Math.Clamp(anchor - session.FirstLine, 0, Math.Max(0, bottom));
        else foreach (var line in session.Preview) rows.AddRange(LineRows(line, width));

        // Fill upwards from the bottom line, then downwards if the history starts within the window.
        var above = new Stack<List<Row>>();
        int count = rows.Count;
        for (int i = bottom; i >= 0 && count < height; i--)
        {
            var r = LineRows(session.Lines[i], width);
            above.Push(r);
            count += r.Count;
        }
        var all = above.SelectMany(r => r).Concat(rows).ToList();
        if (all.Count > height) all.RemoveRange(0, all.Count - height);
        for (int i = bottom + 1; i < session.Lines.Count && all.Count < height; i++)
            all.AddRange(LineRows(session.Lines[i], width));
        return [.. all.Take(height)];
    }

    static List<Row> LineRows(Line line, int width)
    {
        var (style, prefix) = line.Kind switch
        {
            LineKind.Hex => (Style.Accent, ""),
            LineKind.Sent => (Style.Good, "<< "),
            LineKind.Info => (Style.Dim, "-- "),
            _ => (Style.Normal, ""),
        };
        var rows = new List<Row>();
        foreach (var part in ByteText.Wrap(prefix + line.Content, width - TimeColumn))
        {
            string time = rows.Count == 0 ? line.Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "";
            rows.Add(new Row(new Span(time.PadRight(TimeColumn), Style.Dim), new Span(part, style)));
        }
        return rows;
    }

    static Row Clip(Row row, int width)
    {
        var spans = new List<Span>();
        int left = width;
        foreach (var span in row.Spans)
        {
            if (left <= 0) break;
            string text = ByteText.Wrap(span.Text, left).First();
            if (ByteText.Width(text) > left) break;
            spans.Add(span with { Text = text });
            left -= ByteText.Width(text);
            if (text.Length < span.Text.Length) break;
        }
        return new Row([.. spans]);
    }
}
