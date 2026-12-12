namespace GrowCam.Core.Settings;

/// <summary>Keeps the data folder off the disk Windows runs from.</summary>
public static class SystemDriveGuard
{
    /// <summary>The system drive such as "C:", or null where there is no such thing.</summary>
    public static string? Current =>
        OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("SystemDrive") ?? "C:" : null;

    public static void Check(string root, string? systemDrive)
    {
        if (systemDrive is null)
        {
            return;
        }
        var full = Path.GetFullPath(root);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            full = full[4..];
        }
        if (full.StartsWith(systemDrive, StringComparison.OrdinalIgnoreCase))
        {
            throw new GrowCamException(
                $"{root} is on the internal disk ({systemDrive}). Everything for this project belongs on the external drive.");
        }
    }
}
