namespace Stm32Term;

public static class App
{
    /// <summary>Runs until the user quits. Without a port it starts by asking for one.</summary>
    public static void Run(Options options, string? port)
    {
        using var session = new Session(options.Mode);
        session.SetLocalEcho(!options.NoEcho);
        LinkWorker? worker = null;
        LinkSettings Settings() => worker?.Settings ?? new LinkSettings(port ?? "no port", options.Baud, options.Format);

        void Connect(string name)
        {
            if (worker != null) worker.SetPort(name);
            else worker = new LinkWorker(new LinkSettings(name, options.Baud, options.Format),
                options.Demo ? s => new DemoLink(s.Baud) : s => new SerialLink(s),
                options.Demo ? () => [] : PortFinder.Find);
        }

        void NeedsPort(Action<LinkWorker> action)
        {
            if (worker != null) action(worker);
            else session.Add(LinkEvent.Info(DateTime.Now, "Choose a port first (F2)"));
        }

        var ui = new Ui(session, new UiActions(
            data => NeedsPort(w => w.Send(data)),
            Connect,
            baud => { if (worker != null) worker.SetBaud(baud); else options = options with { Baud = baud }; },
            () => NeedsPort(w => w.StartProbe()),
            () => options.Demo ? [new PortInfo("DEMO", "simulated board", null, false)] : PortFinder.Find()),
            options.LogDir ?? ".", port ?? "", options.Baud);

        if (options.LogDir != null) session.StartLog(options.LogDir, DateTime.Now);
        if (port != null) Connect(port);
        else ui.OpenPortPicker();

        using (var terminal = new TerminalWriter())
        {
            try
            {
                while (!ui.Quit)
                {
                    // Bounded, so that a flood of data cannot lock out the keyboard.
                    for (int i = 0; i < 2000 && worker != null && worker.TryRead(out var e); i++) session.Add(e);
                    session.Tick(DateTime.Now);

                    var link = Settings();
                    (ui.Port, ui.Baud) = (link.Port, link.Baud);
                    if (worker?.ProbeOutcome is { } outcome)
                    {
                        worker.ClearProbeOutcome();
                        ui.ShowProbeOutcome(outcome);
                    }

                    int width = Console.WindowWidth, height = Console.WindowHeight;
                    while (Console.KeyAvailable && !ui.Quit) ui.HandleKey(Console.ReadKey(intercept: true), width, height);

                    terminal.Draw(Screen.Build(new ScreenState(session, link, worker?.IsConnected ?? false, worker?.BytesReceived ?? 0)
                    {
                        Input = ui.Input,
                        HexInput = ui.HexInput,
                        LineEnding = ui.LineEnding,
                        Message = worker?.ProbeStatus ?? ui.Message,
                        Picker = ui.Picker,
                        Anchor = ui.Anchor,
                    }, width, height), width);
                    Thread.Sleep(25);
                }
            }
            finally { worker?.Dispose(); }
        }

        // Data that arrived while closing still belongs in the log.
        while (worker != null && worker.TryRead(out var e)) session.Add(e);
        if (!session.IsLogging) return;
        session.StopLog();
        Console.WriteLine(session.Lines[^1].Content);
    }
}
