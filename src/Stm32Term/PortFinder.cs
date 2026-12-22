using System.Globalization;
using System.IO.Ports;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Stm32Term;

/// <summary>Id stays the same when the same USB device comes back under another port name.</summary>
public sealed record PortInfo(string Name, string Description, string? Id, bool IsStLink);

public static class PortFinder
{
    const int StVendor = 0x0483;

    /// <summary>Available ports: ST-Link first, then other USB ports, then the rest.</summary>
    public static IReadOnlyList<PortInfo> Find()
    {
        string[] names;
        try { names = SerialPort.GetPortNames(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return []; }

        IEnumerable<PortInfo> ports;
        if (OperatingSystem.IsWindows()) ports = DescribeWindows(names);
        else if (OperatingSystem.IsLinux()) ports = names.Select(n => DescribeLinux("/sys", n));
        else ports = names.Where(n => !n.StartsWith("/dev/tty.")).Select(DescribeMac);

        return [.. ports.OrderByDescending(p => p.IsStLink).ThenByDescending(p => p.Id != null)
            .ThenBy(p => p.Name.Length).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public static PortInfo FromUsb(string name, int vid, int pid, string? product, string? serial)
    {
        // ST's debug probes all have product numbers 0x37xx; 0x5740 is ST's virtual COM port example.
        bool stLink = vid == StVendor && (pid & 0xFF00) == 0x3700;
        string description = stLink ? "ST-Link"
            : vid == StVendor && pid == 0x5740 ? "STM32 USB serial"
            : string.IsNullOrWhiteSpace(product) ? $"USB {vid:X4}:{pid:X4}" : product;
        return new(name, description, $"{vid:X4}:{pid:X4}:{serial}", stLink);
    }

    public static PortInfo DescribeLinux(string sysRoot, string name)
    {
        try
        {
            var link = Path.Combine(sysRoot, "class/tty", Path.GetFileName(name));
            var dir = Directory.ResolveLinkTarget(link, returnFinalTarget: true)?.FullName;
            for (; dir != null && dir != sysRoot; dir = Path.GetDirectoryName(dir))
            {
                if (ReadHex(dir, "idVendor") is { } vid && ReadHex(dir, "idProduct") is { } pid)
                    return FromUsb(name, vid, pid, ReadLine(dir, "product"), ReadLine(dir, "serial"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new(name, "", null, false);
    }

    static string? ReadLine(string dir, string file)
    {
        var path = Path.Combine(dir, file);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    static int? ReadHex(string dir, string file) =>
        int.TryParse(ReadLine(dir, file), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int v) ? v : null;

    static PortInfo DescribeMac(string name) =>
        new(name, name.Contains("usbmodem") ? "USB serial, ST-Link shows up like this" : "", null, name.Contains("usbmodem"));

    [SupportedOSPlatform("windows")]
    static IEnumerable<PortInfo> DescribeWindows(string[] names)
    {
        var usb = new Dictionary<string, PortInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            foreach (var device in root?.GetSubKeyNames() ?? [])
            {
                // Key names look like VID_0483&PID_374B&MI_02.
                if (device.Length < 17 || !TryHex(device, 4, out int vid) || !TryHex(device, 13, out int pid)) continue;
                using var deviceKey = root!.OpenSubKey(device);
                foreach (var instance in deviceKey?.GetSubKeyNames() ?? [])
                {
                    using var instanceKey = deviceKey!.OpenSubKey(instance);
                    using var parameters = instanceKey?.OpenSubKey("Device Parameters");
                    if (parameters?.GetValue("PortName") is string port && names.Contains(port, StringComparer.OrdinalIgnoreCase))
                        usb[port] = FromUsb(port, vid, pid, instanceKey!.GetValue("FriendlyName") as string, instance);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return names.Distinct().Select(n => usb.GetValueOrDefault(n) ?? new PortInfo(n, "", null, false));
    }

    static bool TryHex(string s, int start, out int value) =>
        int.TryParse(s.AsSpan(start, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
}
