using GrowCam.Core.Context;
using GrowCam.Core.Settings;
using GrowCam.Core.Sync;

namespace GrowCam.App.ViewModels;

public interface IDialogs
{
    bool Confirm(string message);
}

/// <summary>The outside world, replaced in tests.</summary>
/// <param name="Post">Runs an action on the thread the view-models live on.</param>
public sealed record AppServices(
    Func<IRemote> Remote,
    Func<IRemoteQuery> RemoteQuery,
    IDialogs Dialogs,
    string? SystemDrive,
    Action<Action> Post)
{
    public static AppServices Real(IDialogs dialogs, Action<Action> post) => new(
        () => new SshRemote(), () => new SshSqliteQuery(), dialogs, SystemDriveGuard.Current, post);
}
