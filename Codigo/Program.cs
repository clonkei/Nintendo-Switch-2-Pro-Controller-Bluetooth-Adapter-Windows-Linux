using System.Diagnostics;
using System.Reflection;

var version = typeof(ProbarMando).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
Console.WriteLine($"Mando Directo {version}");
if (args.Contains("--version"))
    return 0;

bool soloPrueba = args.Contains("--solo-prueba");
bool nintendo = args.Contains("--nintendo");
if (!soloPrueba && !nintendo && !args.Contains("--xbox") && !Console.IsInputRedirected)
{
    Console.WriteLine("1. Xbox 360 (ViGEmBus)");
    Console.WriteLine("2. Nintendo Switch Pro (Vibepollo)");
    Console.WriteLine("0. Salir");
    while (true)
    {
        Console.Write("Selecciona el mando virtual [1]: ");
        string? opcion = Console.ReadLine()?.Trim();
        if (opcion is null or "0")
            return 0;
        if (opcion is "" or "1" or "2")
        {
            nintendo = opcion == "2";
            break;
        }
    }
}

using var cancelar = new CancellationTokenSource();
Console.CancelKeyPress += (_, evento) =>
{
    evento.Cancel = true;
    cancelar.Cancel();
};

try
{
    var bluetooth = new BluetoothWindows();
    using IMandoVirtual? mandoVirtual = soloPrueba ? null
        : nintendo ? MandoVirtualVibepollo.Abrir(bluetooth.Vibrar)
        : MandoVirtualWindows.Abrir(bluetooth.Vibrar);
    string perfil = nintendo ? "Nintendo Switch Pro" : "Xbox 360";
    Console.WriteLine(mandoVirtual is null
        ? "Modo de prueba de Bluetooth."
        : $"Modo de mando virtual: {perfil}.");
    Console.WriteLine("Desenchufa el mando y pulsa HOME si ya está vinculado, o mantén pulsado SYNC.");
    Console.WriteLine("Pulsa Ctrl+C para salir.");

    Lectura? anterior = null;
    bool conectado = false;
    var reloj = Stopwatch.StartNew();
    await new ProbarMando(bluetooth).EjecutarAsync(lectura =>
    {
        mandoVirtual?.Enviar(lectura);
        if (!conectado)
        {
            conectado = true;
            Console.WriteLine(mandoVirtual is null
                ? "Mando conectado. Pulsa A o mueve las palancas."
                : $"Mando conectado. En Steam, abre Parámetros > Mando y prueba el {perfil} virtual.");
        }

        if (mandoVirtual is not null)
            return;

        if (anterior is { } previo &&
            (previo == lectura || reloj.ElapsedMilliseconds < 100 && previo.Botones == lectura.Botones))
            return;

        anterior = lectura;
        reloj.Restart();
        Console.Write($"\rA={(lectura.BotonA ? "pulsado" : "suelto ")}  Botones={lectura.Botones:X8}  Izq={lectura.IzquierdaX,4}/{lectura.IzquierdaY,4}  Der={lectura.DerechaX,4}/{lectura.DerechaY,4}");
    }, cancelar.Token);
    Console.WriteLine("\nEl mando se ha desconectado.");
}
catch (OperationCanceledException) when (cancelar.IsCancellationRequested)
{
    Console.WriteLine();
}
catch (Exception error)
{
    Console.WriteLine($"\n{error.Message}");
    if (!Console.IsInputRedirected)
    {
        Console.WriteLine("Pulsa Intro para cerrar.");
        Console.ReadLine();
    }
    return 1;
}

return 0;
