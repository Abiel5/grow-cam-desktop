using System.Text.Json;

namespace GrowCam.Core.Settings;

/// <summary>The desktop app's two settings. The defaults need no file at all.</summary>
public sealed record AppSettings(
    string DataRoot = DataFolder.DefaultRoot,
    string GuidePath = AppSettings.DefaultGuidePath)
{
    public const string DefaultGuidePath = @"C:\code\grow-cam\docs\labeling-guide.md";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Preferences live in the user's profile; nothing belonging to the project does.</summary>
    public static string DefaultFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "grow-cam-desktop", "settings.json");

    public static AppSettings Load(string file)
    {
        try
        {
            return File.Exists(file)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, Json));
    }
}
