using System.Text.Json;

internal sealed record Preferences(string? Language, string? ControllerMode);

/// <summary>
/// Stores the user's language and virtual profile in a JSON file in the local app-data directory.
/// </summary>
internal static class PreferenceStore
{
    private static string SettingsRoot
    {
        get
        {
            string? root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (root is null || !Path.IsPathFullyQualified(root))
                root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return root;
        }
    }

    private static string FilePath => Path.Combine(SettingsRoot, UiText.ApplicationName, "preferences.json");
    private static string LegacyPath => Path.Combine(SettingsRoot, "MandoDirecto", "preferences.json");

    /// <summary>
    /// Look for older settings before reading the current file. Missing or invalid settings prompt the user again.
    /// </summary>
    public static Preferences Load()
    {
        Migrate();
        try
        {
            var preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath));
            return new Preferences(
                preferences?.Language is "en" or "es" ? preferences.Language : null,
                preferences?.ControllerMode is "xbox" or "switch" ? preferences.ControllerMode : null);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return new Preferences(null, null);
        }
    }

    /// <summary>
    /// Write a temporary file first so an interrupted write cannot leave partial JSON at the active path.
    /// </summary>
    public static void Save(Preferences preferences)
    {
        string path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(preferences));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public static void Clear()
    {
        Delete(LegacyPath);
        Delete(FilePath);
    }

    /// <summary>
    /// Move settings from the previous application name when the current file is absent.
    /// </summary>
    private static void Migrate()
    {
        string path = FilePath;
        if (File.Exists(path) || !File.Exists(LegacyPath))
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try { File.Move(LegacyPath, path); }
        catch (FileNotFoundException) { }
        catch (IOException) when (File.Exists(path)) { }
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { }
    }
}
