using System.Globalization;
using System.Text;

namespace Stm32Term;

/// <summary>What the keyboard can trigger outside the screen itself.</summary>
public sealed record UiActions(
    Action<byte[]> Send, Action<string> SetPort, Action<int> SetBaud, Action StartProbe, Func<IReadOnlyList<PortInfo>> FindPorts);

/// <summary>Keyboard handling and the state it changes.</summary>
public sealed class Ui(Session session, UiActions actions, string logDir, string port, int baud)
{
    static readonly (string Name, string Value)[] Endings = [("CR LF", "\r\n"), ("LF", "\n"), ("CR", "\r"), ("none", "")];
    static readonly int[] Rates = [.. BaudProbe.CommonRates.Order()];

    enum PickerKind { Port, Baud, UseSuggestion }

    PickerKind _kind;
    IReadOnlyList<PortInfo> _ports = [];
    int _ending;
    int _suggested;

    public string Input { get; private set; } = "";
    public bool HexInput { get; private set; }
    public string LineEnding => Endings[_ending].Name;
    public string? Message { get; private set; }
    public Picker? Picker { get; private set; }
    public long? Anchor { get; private set; }
    public bool Quit { get; private set; }

    /// <summary>Current connection, kept up to date by the app for preselecting picker entries.</summary>
    public string Port { get; set; } = port;
    public int Baud { get; set; } = baud;

    public void OpenPortPicker()
    {
        _kind = PickerKind.Port;
        _ports = actions.FindPorts();
        int current = _ports.ToList().FindIndex(p => p.Name == Port);
        Picker = new Picker(
            _ports.Count == 0 ? "No serial ports found. Plug in the board, then press F2 to look again" : "Choose a port",
            [.. _ports.Select(p => $"{p.Name}  {p.Description}")], Math.Max(0, current));
    }

    public void ShowProbeOutcome(ProbeOutcome outcome)
    {
        if (outcome.Best is not { } best)
        {
            Message = outcome.BytesSeen == 0
                ? "Nothing received at any speed. Is the board sending? (any key)"
                : "No speed gave readable text. The board may send binary data. (any key)";
            return;
        }
        if (best.Baud == Baud)
        {
            Message = $"{best.Baud} is right: {best.Readable * 100:F0}% readable. (any key)";
            return;
        }
        _kind = PickerKind.UseSuggestion;
        _suggested = best.Baud;
        Picker = new Picker($"{best.Baud} looks right: {best.Readable * 100:F0}% of the data is readable",
            [$"Use {best.Baud}", $"Keep {Baud}"], 0);
    }

    public void HandleKey(ConsoleKeyInfo key, int width, int height)
    {
        Message = null;
        bool ctrl = key.Modifiers.HasFlag(ConsoleModifiers.Control);
        if (key.Key == ConsoleKey.F10 || (ctrl && key.Key is ConsoleKey.C or ConsoleKey.Q))
        {
            Quit = true;
            return;
        }
        if (Picker != null)
        {
            HandlePickerKey(key);
            return;
        }

        int page = Math.Max(1, Screen.BodyHeight(height) - 1);
        switch (key.Key)
        {
            case ConsoleKey.F2: OpenPortPicker(); break;
            case ConsoleKey.F3:
                _kind = PickerKind.Baud;
                Picker = new Picker("Choose a speed, or type one",
                    ["Find it for me (the board must be sending text)", .. Rates.Select(r => r.ToString(CultureInfo.InvariantCulture))],
                    Array.IndexOf(Rates, Baud) + 1, "");
                break;
            case ConsoleKey.F4:
                session.SetMode((ViewMode)(((int)session.Mode + 1) % 3));
                Anchor = null;
                break;
            case ConsoleKey.F5: Anchor = Anchor is null && session.Lines.Count > 0 ? session.LastLine : null; break;
            case ConsoleKey.F6:
                if (session.IsLogging) session.StopLog();
                else session.StartLog(logDir, DateTime.Now);
                break;
            case ConsoleKey.F7: _ending = (_ending + 1) % Endings.Length; break;
            case ConsoleKey.F8:
                session.SetLocalEcho(!session.LocalEcho);
                Anchor = null;
                break;
            case ConsoleKey.Tab: HexInput = !HexInput; break;
            case ConsoleKey.PageUp: Scroll(-page); break;
            case ConsoleKey.PageDown: Scroll(page); break;
            case ConsoleKey.UpArrow: Scroll(-1); break;
            case ConsoleKey.DownArrow: Scroll(1); break;
            case ConsoleKey.Home: if (session.Lines.Count > 0) Anchor = session.FirstLine; break;
            case ConsoleKey.End: Anchor = null; break;
            case ConsoleKey.L when ctrl:
                session.Clear();
                Anchor = null;
                break;
            case ConsoleKey.Escape: Input = ""; break;
            case ConsoleKey.Backspace: Input = RemoveLast(Input); break;
            case ConsoleKey.Enter: SendInput(); break;
            default:
                if (!char.IsControl(key.KeyChar)) Input += key.KeyChar;
                break;
        }
    }

    void Scroll(int lines)
    {
        if (session.Lines.Count == 0) return;
        long target = (Anchor ?? session.LastLine) + lines;
        Anchor = target >= session.LastLine ? null : Math.Max(session.FirstLine, target);
    }

    void SendInput()
    {
        if (HexInput)
        {
            if (Input.Length == 0) return;
            if (!Stm32Term.HexInput.TryParse(Input, out var bytes))
            {
                Message = "Not valid hex. Write bytes like: AA 55 0D (any key)";
                return;
            }
            actions.Send(bytes);
        }
        else
        {
            var data = Encoding.UTF8.GetBytes(Input + Endings[_ending].Value);
            if (data.Length == 0) return;
            actions.Send(data);
        }
        Input = "";
    }

    void HandlePickerKey(ConsoleKeyInfo key)
    {
        var p = Picker!;
        switch (key.Key)
        {
            case ConsoleKey.Escape: Picker = null; break;
            case ConsoleKey.F2 when _kind == PickerKind.Port: OpenPortPicker(); break;
            case ConsoleKey.UpArrow: Picker = p with { Selected = Math.Max(0, p.Selected - 1) }; break;
            case ConsoleKey.DownArrow: Picker = p with { Selected = Math.Max(0, Math.Min(p.Items.Count - 1, p.Selected + 1)) }; break;
            case ConsoleKey.Backspace when p.Typed != null: Picker = p with { Typed = RemoveLast(p.Typed) }; break;
            case ConsoleKey.Enter: Choose(p); break;
            default:
                if (p.Typed is { Length: < 8 } && char.IsAsciiDigit(key.KeyChar)) Picker = p with { Typed = p.Typed + key.KeyChar };
                break;
        }
    }

    void Choose(Picker p)
    {
        Picker = null;
        switch (_kind)
        {
            case PickerKind.Port:
                if (p.Selected < _ports.Count) actions.SetPort(_ports[p.Selected].Name);
                break;
            case PickerKind.UseSuggestion:
                if (p.Selected == 0) actions.SetBaud(_suggested);
                break;
            case PickerKind.Baud:
                if (p.Typed is { Length: > 0 })
                {
                    if (int.TryParse(p.Typed, out int typed) && typed > 0) actions.SetBaud(typed);
                }
                else if (p.Selected == 0) actions.StartProbe();
                else actions.SetBaud(Rates[p.Selected - 1]);
                break;
        }
    }

    static string RemoveLast(string s) =>
        s.Length == 0 ? s : s[..^(s.Length > 1 && char.IsLowSurrogate(s[^1]) ? 2 : 1)];
}
