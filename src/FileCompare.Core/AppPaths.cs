namespace FileCompare.Core;

/// <summary>
/// Percorsi dei dati del programma. Modalità portable: tutto accanto all'eseguibile (data\, logs\).
/// Se la cartella non è scrivibile (es. Program Files) si ripiega su %LOCALAPPDATA%\FileCompare.
/// </summary>
public static class AppPaths
{
    public static string BaseDirectory { get; }
    public static bool IsPortable { get; }
    public static string DataDirectory { get; }
    public static string LogDirectory { get; }
    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    static AppPaths()
    {
        BaseDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        IsPortable = CanWrite(BaseDirectory);
        string root = IsPortable ? BaseDirectory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FileCompare");
        DataDirectory = Path.Combine(root, "data");
        LogDirectory = Path.Combine(root, "logs");
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            string data = Path.Combine(dir, "data");
            Directory.CreateDirectory(data);
            string probe = Path.Combine(data, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
