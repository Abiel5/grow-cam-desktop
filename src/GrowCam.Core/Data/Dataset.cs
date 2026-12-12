using GrowCam.Core.Settings;
using Microsoft.Data.Sqlite;

namespace GrowCam.Core.Data;

/// <summary>An open connection to dataset.db. Keep it short-lived, so other readers can get in.</summary>
public sealed class Dataset : IDisposable
{
    private const int BusySeconds = 5;

    private Dataset(SqliteConnection connection)
    {
        Connection = connection;
        Photos = new PhotoRepository(connection);
        Labels = new LabelRepository(connection);
    }

    internal SqliteConnection Connection { get; }
    public PhotoRepository Photos { get; }
    public LabelRepository Labels { get; }

    /// <summary>Opens an existing database and refuses one with a different schema version.</summary>
    public static Dataset Open(DataFolder folder)
    {
        if (!File.Exists(folder.DatabasePath))
        {
            throw new GrowCamException($"{folder.DatabasePath} does not exist; run `growcam init` first");
        }
        var connection = Connect(folder.DatabasePath, SqliteOpenMode.ReadWrite);
        try
        {
            var version = connection.Scalar("PRAGMA user_version");
            if (version != Schema.Version)
            {
                throw WrongVersion(folder, version);
            }
            return new Dataset(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Creates the database and the subfolders under an existing data folder. Safe to repeat.</summary>
    public static void Initialize(DataFolder folder)
    {
        folder.CreateSubfolders();
        using var connection = Connect(folder.DatabasePath, SqliteOpenMode.ReadWriteCreate);
        var version = connection.Scalar("PRAGMA user_version");
        if (version != 0 && version != Schema.Version)
        {
            throw WrongVersion(folder, version);
        }
        using var transaction = connection.BeginTransaction();
        connection.Execute(Schema.Ddl);
        connection.Execute($"PRAGMA user_version = {Schema.Version}");
        transaction.Commit();
    }

    internal static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            ForeignKeys = true,
            DefaultTimeout = BusySeconds,
            Pooling = false, // the file is released as soon as the connection closes
        };
        var connection = new SqliteConnection(builder.ConnectionString);
        connection.Open();
        connection.Execute($"PRAGMA busy_timeout = {BusySeconds * 1000}");
        return connection;
    }

    private static GrowCamException WrongVersion(DataFolder folder, long version) => new(
        $"{folder.DatabasePath} has schema version {version}, but this program works with version {Schema.Version}. "
        + "Nothing was changed.");

    public void Dispose() => Connection.Dispose();
}
