namespace GrowCam.Core.Data;

/// <summary>One row of the photos table, without the original JSON text.</summary>
public sealed record Photo(
    string PhotoId,
    string TentId,
    double Ts,
    string LightDay,
    string? File,
    string Status,
    long? LightSeen,
    double? Brightness,
    string? Usable);

public enum LabelKind
{
    Health,
    StressType,
    OldDamage,
    Note,
}

public enum LabelSource
{
    Single,
    BulkDay,

    /// <summary>Given to several photos picked by hand.</summary>
    Selected,
}

/// <summary>A label row as stored, so that a removed label can be put back.</summary>
public sealed record LabelRow(long Id, string PhotoId, string Kind, string Value, double LabeledTs, string Source);

/// <summary>What a box on a photo marks.</summary>
public enum BoxKind
{
    Stressed,
    OldDamage,
}

/// <summary>A rectangle in pixels of the full photo.</summary>
public readonly record struct BoxArea(int X, int Y, int Width, int Height);

/// <summary>A box as stored.</summary>
public sealed record PhotoBox(long Id, string PhotoId, BoxKind Kind, BoxArea Area, double CreatedTs);

/// <summary>
/// The part of the frame one plant fills, in pixels of the full photo. The areas of a tent that share
/// a start time form one set, which applies to the photos taken from then until the next set starts:
/// a new set is drawn after the camera moves.
/// </summary>
public sealed record PlantArea(long Id, string TentId, string Name, BoxArea Area, double FromTs, double CreatedTs);

/// <summary>
/// What was measured in one plant area of one photo. Canopy is the share of the area's pixels that
/// are leaf green; yellow is the share of the leaf pixels (green or yellow) that are yellow.
/// </summary>
public sealed record Measurement(string PhotoId, long AreaId, double Canopy, double Yellow, int Method, double MeasuredTs);

/// <summary>The words stored in the labels, boxes and photos tables.</summary>
public static class LabelText
{
    public const string Healthy = "healthy";
    public const string Stressed = "stressed";
    public const string Unsure = "unsure";
    public const string Bad = "bad";
    public const string Yes = "yes";
    public const string No = "no";

    public static readonly IReadOnlyList<string> HealthValues = [Healthy, Stressed, Unsure];
    public static readonly IReadOnlyList<string> StressTypes = ["nutrient", "light", "heat", "pest", "other"];

    public static string ToText(this LabelKind kind) => kind switch
    {
        LabelKind.Health => "health",
        LabelKind.StressType => "stress_type",
        LabelKind.OldDamage => "old_damage",
        LabelKind.Note => "note",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string ToText(this BoxKind kind) => kind switch
    {
        BoxKind.Stressed => "stressed",
        BoxKind.OldDamage => "old_damage",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static BoxKind ParseBoxKind(string text) => text switch
    {
        "stressed" => BoxKind.Stressed,
        "old_damage" => BoxKind.OldDamage,
        _ => throw new GrowCamException($"unknown box kind '{text}'"),
    };

    public static string ToText(this LabelSource source) => source switch
    {
        LabelSource.Single => "single",
        LabelSource.BulkDay => "bulk_day",
        LabelSource.Selected => "selected",
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    public static LabelKind ParseKind(string text) => text switch
    {
        "health" => LabelKind.Health,
        "stress_type" => LabelKind.StressType,
        "old_damage" => LabelKind.OldDamage,
        "note" => LabelKind.Note,
        _ => throw new GrowCamException($"unknown label kind '{text}'"),
    };

    public static void CheckValue(LabelKind kind, string value)
    {
        if (kind == LabelKind.Health && !HealthValues.Contains(value))
        {
            throw new GrowCamException($"unknown health value '{value}'");
        }
        if (kind == LabelKind.StressType && !StressTypes.Contains(value))
        {
            throw new GrowCamException($"unknown stress type '{value}'");
        }
    }
}
