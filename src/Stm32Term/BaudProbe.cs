namespace Stm32Term;

public sealed record ProbeSample(int Baud, byte[] Data)
{
    public const int MinBytes = 24;

    public double Readable => Data.Length == 0 ? 0 : 1 - (double)ByteText.CountUnreadable(Data) / Data.Length;

    public bool IsConvincing => Data.Length >= MinBytes && Readable >= 0.9;
}

public sealed record ProbeOutcome(ProbeSample? Best, int BytesSeen);

/// <summary>Guesses the speed: at the right one, a board that prints text produces readable bytes.</summary>
public static class BaudProbe
{
    public static readonly int[] CommonRates =
        [115200, 9600, 57600, 38400, 19200, 230400, 460800, 921600, 1000000, 2000000, 4800, 2400];

    public static ProbeSample? Best(IEnumerable<ProbeSample> samples) =>
        samples.Where(s => s.IsConvincing).MaxBy(s => s.Readable);
}
