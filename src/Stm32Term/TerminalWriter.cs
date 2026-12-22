using System.Runtime.InteropServices;
using System.Text;

namespace Stm32Term;

/// <summary>Draws rows on the real terminal, rewriting only the ones that changed.</summary>
public sealed class TerminalWriter : IDisposable
{
    readonly TextWriter _out;
    Row[] _shown = [];
    int _width;

    public TerminalWriter()
    {
        if (OperatingSystem.IsWindows()) EnableEscapeSequences();
        Console.OutputEncoding = new UTF8Encoding(false);
        Console.TreatControlCAsInput = true;
        _out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16) { AutoFlush = false };
        _out.Write("\x1b[?1049h\x1b[?25l\x1b[?7l");  // separate screen, no cursor, no auto wrap
    }

    public void Draw(IReadOnlyList<Row> rows, int width)
    {
        bool all = rows.Count != _shown.Length || width != _width;
        if (all) _out.Write("\x1b[0m\x1b[2J");
        for (int i = 0; i < rows.Count; i++)
        {
            if (!all && rows[i].Spans.SequenceEqual(_shown[i].Spans)) continue;
            // Clear first: clearing after a full-width row would erase its last character.
            _out.Write($"\x1b[{i + 1};1H\x1b[0m\x1b[K");
            foreach (var span in rows[i].Spans)
            {
                _out.Write(Sgr(span.Style));
                _out.Write(span.Text);
            }
            _out.Write("\x1b[0m");
        }
        _out.Flush();
        _shown = [.. rows];
        _width = width;
    }

    public void Dispose()
    {
        _out.Write("\x1b[0m\x1b[?7h\x1b[?25h\x1b[?1049l");
        _out.Flush();
        Console.TreatControlCAsInput = false;
    }

    static string Sgr(Style s) => s switch
    {
        Style.Dim => "\x1b[0;90m",
        Style.Good => "\x1b[0;32m",
        Style.Bad => "\x1b[0;31m",
        Style.Accent => "\x1b[0;36m",
        Style.Selected => "\x1b[0;7m",
        _ => "\x1b[0m",
    };

    static void EnableEscapeSequences()
    {
        const int StdOutput = -11;
        const uint VirtualTerminal = 4;
        var handle = GetStdHandle(StdOutput);
        if (GetConsoleMode(handle, out uint mode)) SetConsoleMode(handle, mode | VirtualTerminal);
    }

    [DllImport("kernel32.dll")] static extern nint GetStdHandle(int n);
    [DllImport("kernel32.dll")] static extern bool GetConsoleMode(nint h, out uint mode);
    [DllImport("kernel32.dll")] static extern bool SetConsoleMode(nint h, uint mode);
}
