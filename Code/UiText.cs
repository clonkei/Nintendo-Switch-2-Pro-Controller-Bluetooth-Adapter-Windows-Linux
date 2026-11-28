using System.Globalization;

internal static class UiText
{
    public const string ApplicationName = "Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux";

    public static void SetLanguage(string? language)
    {
        var culture = CultureInfo.GetCultureInfo(language == "es" ? "es-ES" : "en-US");
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    public static string T(string english, string spanish) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? spanish : english;

    public static string RestartMessage => T(
        $"Preferences cleared. Restart {ApplicationName} to configure it again.",
        $"Preferencias borradas. Reinicia {ApplicationName} para volver a configurarlo.");
}
