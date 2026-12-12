using System.Text.Json.Nodes;
using GrowCam.Core.Data;
using GrowCam.Core.Settings;

namespace GrowCam.Tests;

/// <summary>A throwaway data folder with synthetic records.</summary>
public sealed class TempData : IDisposable
{
    public const string Day1 = "2026-12-02";
    public const string Day2 = "2026-12-03";
    public const double BaseTs = 1796263204.2;

    public TempData(bool initialize = true)
    {
        Base = Path.Combine(Path.GetTempPath(), "growcam-test-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(Base, "grow-cam");
        Directory.CreateDirectory(Root);
        Folder = DataFolder.Open(Root);
        if (initialize)
        {
            Dataset.Initialize(Folder);
        }
    }

    public string Base { get; }
    public string Root { get; }
    public DataFolder Folder { get; }

    public static JsonObject Record(string photoId, string tent = "big", string lightDay = Day1,
        double ts = BaseTs, string status = "ok", int lightSeen = 1) => new()
        {
            ["v"] = 1,
            ["photo_id"] = photoId,
            ["tent_id"] = tent,
            ["camera_id"] = "growcam-imx519-1",
            ["ts"] = ts,
            ["light_day"] = lightDay,
            ["file"] = status == "ok" ? photoId + ".jpg" : null,
            ["status"] = status,
            ["error"] = status == "ok" ? null : "boom",
            ["focus"] = 1000,
            ["exposure_us"] = 9000,
            ["gain"] = 1.2,
            ["awb"] = "auto",
            ["width"] = 4656,
            ["height"] = 3496,
            ["brightness"] = lightSeen == 1 ? 110.0 : 5.0,
            ["light_seen"] = lightSeen,
            ["config_hash"] = "abc",
            ["software_version"] = "test",
        };

    /// <summary>Writes a record, and its photo when it was taken, the way the sync files them.</summary>
    public string Put(JsonObject record, byte[]? photo = null)
    {
        var folder = Path.Combine(Root, "archive", (string)record["tent_id"]!, (string)record["light_day"]!);
        Directory.CreateDirectory(folder);
        var id = (string)record["photo_id"]!;
        File.WriteAllText(Path.Combine(folder, id + ".json"), record.ToJsonString());
        if ((string)record["status"]! == "ok")
        {
            File.WriteAllBytes(Path.Combine(folder, id + ".jpg"), photo ?? "jpegdata"u8.ToArray());
        }
        return folder;
    }

    public string Add(string photoId, string tent = "big", string lightDay = Day1, double ts = BaseTs,
        string status = "ok", int lightSeen = 1, byte[]? photo = null) =>
        Put(Record(photoId, tent, lightDay, ts, status, lightSeen), photo);

    public Dataset Open() => Dataset.Open(Folder);

    public IReadOnlyList<string> ArchivedFiles()
    {
        var archive = Path.Combine(Root, "archive");
        return !Directory.Exists(archive)
            ? []
            : [.. Directory.EnumerateFiles(archive, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(archive, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)];
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Base, recursive: true);
        }
        catch (IOException)
        {
            // A scanner may still hold a file; the temp folder is cleaned up eventually.
        }
    }
}
