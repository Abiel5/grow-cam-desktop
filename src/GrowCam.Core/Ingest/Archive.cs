using GrowCam.Core.Settings;

namespace GrowCam.Core.Ingest;

/// <summary>A file at archive\&lt;tent&gt;\&lt;light day&gt;\&lt;name&gt;.</summary>
public sealed record ArchiveEntry(string Tent, string LightDay, string Name, string FullPath)
{
    public string RelativePath => $"{Tent}/{LightDay}/{Name}";
}

public static class Archive
{
    /// <summary>Files exactly two folders below the archive with the given ending, in name order.</summary>
    public static IEnumerable<ArchiveEntry> Files(DataFolder folder, string ending)
    {
        foreach (var tent in Sorted(folder.Archive, Directory.EnumerateDirectories))
        {
            foreach (var day in Sorted(tent, Directory.EnumerateDirectories))
            {
                foreach (var file in Sorted(day, Directory.EnumerateFiles))
                {
                    if (file.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return new ArchiveEntry(Path.GetFileName(tent), Path.GetFileName(day),
                            Path.GetFileName(file), file);
                    }
                }
            }
        }
    }

    private static IEnumerable<string> Sorted(string path, Func<string, IEnumerable<string>> list) =>
        Directory.Exists(path) ? list(path).Order(StringComparer.OrdinalIgnoreCase) : [];
}
