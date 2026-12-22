namespace Stm32Term;

/// <summary>Simulates an 8N1 receiver listening at the wrong speed. Used by demo mode and the tests.</summary>
public static class UartSim
{
    public static byte[] Receive(byte[] sent, int senderBaud, int receiverBaud)
    {
        // Time is measured in sender bits. The line idles high; a start bit is low, a stop bit high.
        bool Level(double t)
        {
            int bit = (int)Math.Floor(t);
            if (bit < 0 || bit >= sent.Length * 10) return true;
            int pos = bit % 10;
            return pos == 9 || (pos != 0 && (sent[bit / 10] >> (pos - 1) & 1) != 0);
        }

        double rxBit = (double)senderBaud / receiverBaud;
        double step = Math.Min(rxBit, 1) / 16;
        double end = sent.Length * 10;
        var received = new List<byte>();
        double t = -1;
        while (t < end)
        {
            while (t < end && !Level(t)) t += step;   // wait for idle
            while (t < end && Level(t)) t += step;    // wait for a start bit
            if (t >= end) break;
            int value = 0;
            for (int i = 0; i < 8; i++)
                if (Level(t + rxBit * (1.5 + i))) value |= 1 << i;
            received.Add((byte)value);
            t += rxBit * 9.5;
        }
        return [.. received];
    }
}
