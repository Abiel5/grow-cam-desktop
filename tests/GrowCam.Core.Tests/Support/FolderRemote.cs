using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using GrowCam.Core.Sync;

namespace GrowCam.Tests;

/// <summary>A folder standing in for the Pi's outbox, with switches for things going wrong.</summary>
public sealed class FolderRemote : IRemote
{
    public FolderRemote(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
    }

    public string Folder { get; }

    /// <summary>Names whose copy arrives damaged.</summary>
    public HashSet<string> Corrupt { get; } = [];

    /// <summary>The connection drops on this fetch, counted from 1.</summary>
    public int DieOnFetch { get; set; }

    public int Fetches { get; private set; }
    public List<string> Deleted { get; } = [];

    public void AddPair(string photoId, byte[]? photo = null, string tent = "big", string lightDay = TempData.Day1,
        double ts = TempData.BaseTs, string status = "ok")
    {
        var record = TempData.Record(photoId, tent, lightDay, ts, status);
        Write(photoId + ".json", record);
        if (status == "ok")
        {
            File.WriteAllBytes(Path(photoId + ".jpg"), photo ?? "jpeg-bytes"u8.ToArray());
        }
    }

    public void Write(string name, JsonObject record) => File.WriteAllText(Path(name), record.ToJsonString());

    public void Write(string name, string text) => File.WriteAllBytes(Path(name), Encoding.UTF8.GetBytes(text));

    public string Path(string name) => System.IO.Path.Combine(Folder, name);

    public IReadOnlyList<string> Names() =>
        [.. Directory.EnumerateFiles(Folder).Select(p => System.IO.Path.GetFileName(p)).Order(StringComparer.Ordinal)];

    public IReadOnlyDictionary<string, long> ListFiles() =>
        Names().ToDictionary(name => name, name => new FileInfo(Path(name)).Length);

    public IReadOnlyDictionary<string, string> Sha256(IReadOnlyList<string> names) =>
        names.ToDictionary(name => name, name => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path(name)))));

    public byte[] Read(string name) => File.ReadAllBytes(Path(name));

    public void Fetch(string name, string destinationPath)
    {
        Fetches++;
        if (DieOnFetch == Fetches)
        {
            File.WriteAllBytes(destinationPath, "half"u8.ToArray());
            throw new OperationCanceledException("connection dropped");
        }
        File.WriteAllBytes(destinationPath, Corrupt.Contains(name) ? "damaged"u8.ToArray() : Read(name));
    }

    public void Delete(IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            File.Delete(Path(name));
            Deleted.Add(name);
        }
    }
}
