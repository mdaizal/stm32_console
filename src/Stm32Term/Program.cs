using Stm32Term;

var (options, error) = Options.Parse(args);
if (options is null)
{
    Console.Error.WriteLine(error);
    Console.Error.WriteLine("Use --help to see the options.");
    return 2;
}
if (options.Help)
{
    Console.WriteLine(Options.Usage);
    return 0;
}
if (options.List)
{
    var found = PortFinder.Find();
    if (found.Count == 0) Console.WriteLine("No serial ports found.");
    foreach (var p in found) Console.WriteLine($"{p.Name}  {p.Description}");
    return 0;
}
if (Console.IsInputRedirected || Console.IsOutputRedirected)
{
    Console.Error.WriteLine("stm32term needs an interactive terminal.");
    return 2;
}

string? port = options.Demo ? "DEMO" : options.Port;
if (port is null)
{
    // Connect on its own only when there is no doubt about which port is meant.
    var ports = PortFinder.Find();
    var stLinks = ports.Where(p => p.IsStLink).ToList();
    port = stLinks.Count == 1 ? stLinks[0].Name : ports.Count == 1 ? ports[0].Name : null;
}

App.Run(options, port);
return 0;
