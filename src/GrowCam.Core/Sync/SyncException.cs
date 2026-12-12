namespace GrowCam.Core.Sync;

public class SyncException : GrowCamException
{
    public SyncException(string message) : base(message)
    {
    }

    public SyncException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>A file in the archive differs from the Pi's file of the same name.</summary>
public sealed class SyncConflictException(string message) : SyncException(message);
