using System.Diagnostics;
using System.Reflection;
using static UiText;

string version = typeof(ControllerSession).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
Console.WriteLine($"{ApplicationName} {version}");
if (args.Contains("--version"))
    return 0;

SetLanguage("en");
bool testOnly = args.Contains("--test-only") || args.Contains("--solo-prueba");
string? modeOverride = args.Contains("--nintendo") ? "switch" : args.Contains("--xbox") ? "xbox" : null;
bool reset = false;
int exitCode = 0;

try
{
    var saved = PreferenceStore.Load();
    string? language = saved.Language;
    string? preferredMode = saved.ControllerMode;

    if (language is null && ConsoleSession.IsInteractive)
    {
        language = ConsoleSession.ChooseLanguage();
        if (language is null)
            return 0;
    }
    SetLanguage(language);

    if (!testOnly && modeOverride is null && preferredMode is null && ConsoleSession.IsInteractive)
    {
        preferredMode = ConsoleSession.ChooseControllerMode();
        if (preferredMode is null)
            return 0;
    }

    var preferences = new Preferences(language, preferredMode);
    if (preferences != saved)
        PreferenceStore.Save(preferences);

    string mode = modeOverride ?? preferredMode ?? "xbox";
    using var stop = new CancellationTokenSource();
    ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        stop.Cancel();
    };
    Console.CancelKeyPress += onCancel;
    Task keyboard = ConsoleSession.WatchResetAsync(() =>
    {
        reset = true;
        stop.Cancel();
    }, stop.Token);

    try
    {
        await RunControllerAsync(testOnly, mode == "switch", stop.Token);
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    finally
    {
        stop.Cancel();
        Console.CancelKeyPress -= onCancel;
        try { await keyboard; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
catch (Exception error) when (!reset)
{
    Console.Error.WriteLine(error.Message);
    exitCode = 1;
    if (ConsoleSession.IsInteractive)
    {
        Console.WriteLine(T("Press Enter to close or Ctrl+R to reset preferences.",
            "Pulsa Intro para cerrar o Ctrl+R para restablecer las preferencias."));
        ConsoleKeyInfo key;
        do { key = Console.ReadKey(intercept: true); }
        while (key.Key != ConsoleKey.Enter && !ConsoleSession.IsResetKey(key));
        reset = ConsoleSession.IsResetKey(key);
    }
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
}

if (reset)
{
    try
    {
        PreferenceStore.Clear();
        Console.WriteLine(RestartMessage);
        return 0;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(T("Could not clear preferences: ", "No se pudieron borrar las preferencias: ") + error.Message);
        return 1;
    }
}
return exitCode;

static async Task RunControllerAsync(bool testOnly, bool switchMode, CancellationToken cancellationToken)
{
    var bluetooth = new BluetoothWindows(paceButtons: !testOnly);
    using IVirtualController? controller = testOnly ? null
        : switchMode ? VibepolloVirtualController.Open(bluetooth.SetRumble)
        : XboxVirtualController.Open(bluetooth.SetRumble);
    string profile = switchMode ? "Nintendo Switch Pro" : "Xbox 360";
    Console.WriteLine(controller is null
        ? T("Bluetooth test mode.", "Modo de prueba de Bluetooth.")
        : T($"Virtual controller mode: {profile}.", $"Modo de mando virtual: {profile}."));
    Console.WriteLine(T("Unplug the controller. Press HOME if already paired, or hold SYNC.",
        "Desenchufa el mando y pulsa HOME si ya está vinculado, o mantén pulsado SYNC."));
    Console.WriteLine(T("Ctrl+C to quit. Ctrl+R to clear preferences and quit.",
        "Ctrl+C para salir. Ctrl+R para borrar las preferencias y salir."));

    ControllerReport? previous = null;
    int bPresses = 0;
    bool connected = false;
    var timer = Stopwatch.StartNew();

    void ReportInput(ControllerReport report)
    {
        controller?.Submit(report);
        if (!connected)
        {
            connected = true;
            string message = controller is null
                ? T("Controller connected. Tap B twice to check both presses.", "Mando conectado. Pulsa B dos veces para comprobar ambas pulsaciones.")
                : T($"Controller connected. Open Steam > Settings > Controller and test the virtual {profile}.",
                    $"Mando conectado. En Steam, abre Parámetros > Mando y prueba el {profile} virtual.");
            Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] {message}");
        }

        if (controller is not null)
            return;
        if (previous is { } last && (last == report || timer.ElapsedMilliseconds < 100 && last.Buttons == report.Buttons))
            return;

        if (report.ButtonB && previous?.ButtonB != true)
            bPresses++;
        previous = report;
        timer.Restart();
        string button = report.ButtonA ? T("pressed ", "pulsado") : T("released", "suelto ");
        string buttons = T("Buttons", "Botones");
        string left = T("Left", "Izq");
        string right = T("Right", "Der");
        string b = report.ButtonB ? T("pressed ", "pulsado") : T("released", "suelto ");
        Console.Write($"\rB={b} ({bPresses})  A={button}  {buttons}={report.Buttons:X8}  {left}={report.LeftX,4}/{report.LeftY,4}  {right}={report.RightX,4}/{report.RightY,4}");
    }

    void InputInterrupted()
    {
        controller?.Submit(ControllerReport.Neutral);
        connected = false;
        previous = null;
        bPresses = 0;
        string message = controller is null
            ? T("Input from the controller stopped.", "El mando ha dejado de enviar datos.")
            : T("Input from the controller stopped. Virtual controls released.",
                "El mando ha dejado de enviar datos. Se han soltado los controles virtuales.");
        Console.WriteLine($"\n[{DateTimeOffset.Now:HH:mm:ss}] {message}");
    }

    void Reconnecting()
    {
        string message = T("Retrying Bluetooth. Press HOME if the controller does not reconnect.",
            "Reintentando la conexión Bluetooth. Pulsa HOME si el mando no se vuelve a conectar.");
        Console.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss}] {message}");
    }

    await new ControllerSession(bluetooth).RunAsync(ReportInput, InputInterrupted, Reconnecting, cancellationToken);
}
