using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GrowCam.Core.Settings;

/// <summary>
/// The desktop app's settings. The defaults need no file at all. CompareDays is how far back the
/// photos under the current one are taken from; null means the default.
/// </summary>
public sealed record AppSettings(
    string DataRoot = DataFolder.DefaultRoot,
    string GuidePath = AppSettings.DefaultGuidePath,
    IReadOnlyList<int>? CompareDays = null)
{
    public const string DefaultGuidePath = @"C:\code\grow-cam\docs\labeling-guide.md";

    public static readonly IReadOnlyList<int> DefaultCompareDays = [1, 2, 3, 7];

    /// <summary>What the settings window offers: days back.</summary>
    public static readonly IReadOnlyList<int> CompareChoices = [1, 2, 3, 7, 14, 30, 60];

    /// <summary>The days back to compare with, in order.</summary>
    [JsonIgnore]
    public IReadOnlyList<int> Comparisons => CompareDays ?? DefaultCompareDays;

    /// <summary>"1 day", "2 weeks", "1 month" and so on.</summary>
    public static string Describe(int days) => days switch
    {
        _ when days >= 30 && days % 30 == 0 => Count(days / 30, "month"),
        _ when days >= 7 && days % 7 == 0 => Count(days / 7, "week"),
        _ => Count(days, "day"),
    };

    private static string Count(int n, string unit) =>
        n.ToString(CultureInfo.InvariantCulture) + " " + unit + (n == 1 ? "" : "s");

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
