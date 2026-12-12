namespace GrowCam.Core.Sync;

/// <summary>The camera Pi's outbox. File names are plain names inside that folder.</summary>
public interface IRemote
{
    /// <summary>Name and size of every regular file in the outbox.</summary>
    IReadOnlyDictionary<string, long> ListFiles();

    /// <summary>Name and lowercase hex SHA-256, computed on the Pi.</summary>
    IReadOnlyDictionary<string, string> Sha256(IReadOnlyList<string> names);

    byte[] Read(string name);

    /// <summary>Copies one file to a local path whose folder exists.</summary>
    void Fetch(string name, string destinationPath);

    /// <summary>Removes files from the outbox, in the order given.</summary>
    void Delete(IReadOnlyList<string> names);
}
