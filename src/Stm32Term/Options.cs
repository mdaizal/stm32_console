using System.Globalization;

namespace Stm32Term;

public sealed record Options
{
    public string? Port { get; init; }
    public int Baud { get; init; } = 115200;
    public SerialFormat Format { get; init; } = SerialFormat.Default;
    public ViewMode Mode { get; init; } = ViewMode.Auto;
    public string? LogDir { get; init; }
    public bool Demo { get; init; }
    public bool NoEcho { get; init; }
    public bool List { get; init; }
    public bool Help { get; init; }

    public const string Usage = """
        Shows whatever an STM32 sends over a serial port.

        Usage: stm32term [port] [options]

          port                 e.g. COM5 or /dev/ttyACM0 (default: the ST-Link, or ask)
          -b, --baud <rate>    speed, must match the firmware (default 115200)
          --format <8N1>       data bits, parity (N, E, O), stop bits
          --view <mode>        auto, text or hex (default auto)
          --log <folder>       start logging to this folder right away
          --no-echo            hide the data you send (local echo off)
          --demo               use a simulated board
          --list               list the serial ports and exit
          -h, --help           show this help
        """;

    public static (Options? Options, string? Error) Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string? value = null;
            if (arg is "-b" or "--baud" or "--format" or "--view" or "--log")
            {
                if (++i >= args.Length) return (null, $"{arg} needs a value");
                value = args[i];
            }
            switch (arg)
            {
                case "-b" or "--baud":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int baud) || baud == 0)
                        return (null, $"'{value}' is not a valid speed");
                    o = o with { Baud = baud };
                    break;
                case "--format":
                    if (SerialFormat.Parse(value!) is not { } format) return (null, $"'{value}' is not a valid format, use one like 8N1 or 8E1");
                    o = o with { Format = format };
                    break;
                case "--view":
                    ViewMode? mode = value!.ToLowerInvariant() switch { "auto" => ViewMode.Auto, "text" => ViewMode.Text, "hex" => ViewMode.Hex, _ => null };
                    if (mode is null) return (null, $"'{value}' is not a view, use auto, text or hex");
                    o = o with { Mode = mode.Value };
                    break;
                case "--log": o = o with { LogDir = value }; break;
                case "--demo": o = o with { Demo = true }; break;
                case "--no-echo": o = o with { NoEcho = true }; break;
                case "--list": o = o with { List = true }; break;
                case "-h" or "--help": o = o with { Help = true }; break;
                default:
                    if (arg.StartsWith('-')) return (null, $"Unknown option {arg}");
                    if (o.Port != null) return (null, $"Only one port can be given, got {o.Port} and {arg}");
                    o = o with { Port = arg };
                    break;
            }
        }
        return (o, null);
    }
}
