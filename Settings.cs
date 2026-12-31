using System.IO;
using System.Text.Json;

namespace T3Widget;

public sealed record Settings(double? Left = null, double? Top = null, bool OnTop = false,
    bool AutoUpdate = true, string? SkipVersion = null, string Theme = "Midnight", bool ShowDog = true, bool TrayIcon = true,
    double? UsageLeft = null, double? UsageTop = null)
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "T3Widget", "settings.json");

    public static Settings Current { get; private set; } = Load();
    public static event Action? Changed;

    public static void Save(Settings settings)
    {
        Current = settings;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Written beside the real file and swapped in, so a crash partway can't lose the settings.
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(settings));
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke();
    }

    private static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }
}
