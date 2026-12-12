namespace GrowCam.Core;

/// <summary>A failure the user can act on. Its message is meant to be shown as it is.</summary>
public class GrowCamException : Exception
{
    public GrowCamException(string message) : base(message)
    {
    }

    public GrowCamException(string message, Exception inner) : base(message, inner)
    {
    }
}
