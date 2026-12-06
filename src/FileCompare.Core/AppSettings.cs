using System.Text.Json;

namespace FileCompare.Core;

/// <summary>Impostazioni salvate in <c>data\settings.json</c> (condivise da interfaccia grafica e riga di comando).</summary>
public sealed class AppSettings
{
    public string? Language { get; set; }
    public string? FolderA { get; set; }
    public string? FolderB { get; set; }
    public CompareMode Mode { get; set; } = CompareMode.Fast;
    public bool HashAll { get; set; }
    public double DateToleranceSeconds { get; set; } = 2;
    public List<string> Excludes { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load(string? path = null)
    {
        try
        {
            path ??= AppPaths.SettingsFile;
            if (File.Exists(path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch { /* file non valido: valori predefiniti */ }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        try
        {
            path ??= AppPaths.SettingsFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
        }
        catch { /* impostazioni non salvate: non blocca il programma */ }
    }
}
