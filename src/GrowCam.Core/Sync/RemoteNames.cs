using System.Text.RegularExpressions;

namespace GrowCam.Core.Sync;

/// <summary>Which names from the Pi may be used in a command or in a path.</summary>
public static partial class RemoteNames
{
    [GeneratedRegex(@"^[A-Za-z0-9_.-]+\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\z")]
    private static partial Regex PathPart();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}\z")]
    private static partial Regex Day();

    public static bool IsSafeName(string name) => Name().IsMatch(name) && name is not ("." or "..");

    public static bool IsSafePathPart(string part) => PathPart().IsMatch(part);

    public static bool IsDay(string text) => Day().IsMatch(text);
}
