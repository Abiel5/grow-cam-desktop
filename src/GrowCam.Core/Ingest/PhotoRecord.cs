using System.Text;
using System.Text.Json;

namespace GrowCam.Core.Ingest;

/// <summary>The JSON file the camera writes beside each photo, checked for what the dataset needs.</summary>
internal sealed record PhotoRecord(string PhotoId, string Status, string? FileName,
    IReadOnlyDictionary<string, object> Fields, string RawJson)
{
    private static readonly string[] Stored =
    [
        "photo_id", "tent_id", "camera_id", "ts", "light_day", "status", "error",
        "focus", "exposure_us", "gain", "width", "height", "brightness", "light_seen",
    ];

    private static readonly string[] Required = ["photo_id", "tent_id", "ts", "light_day", "status"];

    /// <summary>Reads a record; throws <see cref="GrowCamException"/> saying what is wrong with it.</summary>
    public static PhotoRecord Read(string path)
    {
        // Decoded this way so that the stored text is the file's text, byte order mark and all.
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(path));
        try
        {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new GrowCamException("not a JSON object");
            }
            var missing = Required.Where(key => !HasValue(root, key)).ToList();
            if (missing.Count > 0)
            {
                throw new GrowCamException("missing " + string.Join(", ", missing));
            }
            var fields = Stored.ToDictionary(key => key, key => DatabaseValue(root, key));
            var status = fields["status"] as string;
            if (status is not ("ok" or "failed"))
            {
                throw new GrowCamException($"unknown status '{fields["status"]}'");
            }
            var file = HasValue(root, "file") ? root.GetProperty("file").ToString() : null;
            return new PhotoRecord(Convert.ToString(fields["photo_id"], System.Globalization.CultureInfo.InvariantCulture)!,
                status, string.IsNullOrEmpty(file) ? null : file, fields, raw);
        }
        catch (JsonException error)
        {
            throw new GrowCamException($"not valid JSON ({error.Message})", error);
        }
    }

    private static bool HasValue(JsonElement record, string key) =>
        record.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null;

    private static object DatabaseValue(JsonElement record, string key)
    {
        if (!record.TryGetProperty(key, out var value))
        {
            return DBNull.Value;
        }
        return value.ValueKind switch
        {
            JsonValueKind.Null => DBNull.Value,
            JsonValueKind.String => value.GetString()!,
            JsonValueKind.True => 1L,
            JsonValueKind.False => 0L,
            JsonValueKind.Number => value.TryGetInt64(out var whole) ? whole : value.GetDouble(),
            _ => throw new GrowCamException($"{key} is not a simple value"),
        };
    }
}
