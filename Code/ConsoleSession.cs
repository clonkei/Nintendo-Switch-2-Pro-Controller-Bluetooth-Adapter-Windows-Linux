using static UiText;

internal static class ConsoleSession
{
    public static bool IsInteractive => !Console.IsInputRedirected;

    public static string? ChooseLanguage()
    {
        Console.WriteLine("1. Español");
        Console.WriteLine("2. English");
        return ReadChoice("Idioma / Language: ") switch
        {
            "1" => "es",
            "2" => "en",
            _ => null
        };
    }

    public static string? ChooseControllerMode()
    {
        Console.WriteLine("1. Xbox 360 (ViGEmBus)");
        Console.WriteLine("2. Nintendo Switch Pro (Vibepollo)");
        return ReadChoice(T("Controller mode: ", "Modo de mando: ")) switch
        {
            "1" => "xbox",
            "2" => "switch",
            _ => null
        };
    }

    private static string? ReadChoice(string prompt)
    {
        while (true)
        {
            Console.Write(prompt);
            string? choice = Console.ReadLine()?.Trim();
            if (choice is null or "1" or "2")
                return choice;
        }
    }

    public static async Task WatchResetAsync(Action reset, CancellationToken cancellationToken)
    {
        if (!IsInteractive)
            return;

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            while (Console.KeyAvailable)
            {
                if (IsResetKey(Console.ReadKey(intercept: true)))
                {
                    reset();
                    return;
                }
            }
        }
    }

    public static bool IsResetKey(ConsoleKeyInfo key) =>
        key.KeyChar == '\x12' || (key.Key == ConsoleKey.R && (key.Modifiers & ConsoleModifiers.Control) != 0);
}
