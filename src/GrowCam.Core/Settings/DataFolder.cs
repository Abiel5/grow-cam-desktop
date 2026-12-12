namespace GrowCam.Core.Settings;

/// <summary>
/// The folder on the external drive that holds everything. It must already exist: nothing here
/// ever creates it, so no data can land on another disk because a drive is unplugged.
/// </summary>
public sealed class DataFolder
{
    public const string DefaultRoot = @"D:\grow-cam";

    public static readonly IReadOnlyList<string> Subfolders = ["archive", "backups", "cache", "models", "logs"];

    private DataFolder(string root) => Root = root;

    public string Root { get; }
    public string DatabasePath => Path.Combine(Root, "dataset.db");
    public string Archive => Path.Combine(Root, "archive");
    public string Backups => Path.Combine(Root, "backups");
    public string Cache => Path.Combine(Root, "cache");

    public static DataFolder Open(string root)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(full))
        {
            throw new GrowCamException(
                $"{full} does not exist. Is the external drive connected? Nothing is created on another disk.");
        }
        return new DataFolder(full);
    }

    public void CreateSubfolders()
    {
        foreach (var name in Subfolders)
        {
            Directory.CreateDirectory(Path.Combine(Root, name));
        }
    }

    /// <summary>The path of an archive file given the relative, slash-separated form kept in the database.</summary>
    public string ArchivePath(string relative) =>
        Path.Combine(Archive, relative.Replace('/', Path.DirectorySeparatorChar));
}
