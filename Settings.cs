using System.IO;
using System.Text.Json;

namespace T3Widget;

public sealed record Settings(double? Left = null, double? Top = null, bool OnTop = false,
    bool AutoUpdate = true, string? SkipVersion = null, string Theme = "Midnight", bool ShowCat = true)
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "T3Widget", "settings.json");

    public static Settings Current { get; private set; } = Load();

    public static void Save(Settings settings)
    {
        Current = settings;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }
}
