using System.Diagnostics;
using GrowCam.Core.Sync;

namespace GrowCam.Core.Context;

/// <summary>Read-only queries against the hydroponics history database.</summary>
public interface IRemoteQuery
{
    /// <summary>Runs one SELECT and returns sqlite3's JSON array, or "" when there are no rows.</summary>
    string Query(string sql);
}

/// <summary>sqlite3 -readonly on the hydroponics Pi, reached with ssh.</summary>
public sealed class SshSqliteQuery : IRemoteQuery
{
    public const string DefaultHost = "doser";
    public const string DefaultDatabase = "/opt/Mycodo/mycodo/databases/grow_history.db";

    private readonly string _host;
    private readonly string _database;
    private readonly ProcessRunner _run;

    public SshSqliteQuery(string host = DefaultHost, string database = DefaultDatabase, ProcessRunner? run = null)
    {
        if (string.IsNullOrWhiteSpace(host) || host.StartsWith('-'))
        {
            throw new GrowCamException($"'{host}' is not a host name");
        }
        _host = host;
        _database = database;
        _run = run ?? Processes.Run;
    }

    public string Query(string sql)
    {
        // The statement travels inside double quotes through the Pi's shell, so it may hold
        // nothing the shell would act on, and only reading statements are accepted.
        if (!sql.StartsWith("SELECT ", StringComparison.Ordinal) || sql.AsSpan().IndexOfAny(";\"$`\\\n") >= 0)
        {
            throw new GrowCamException("only a single plain SELECT can be sent to the hydroponics Pi");
        }
        var start = new ProcessStartInfo("ssh");
        foreach (var argument in new[]
                 {
                     "-o", "BatchMode=yes", _host, $"sqlite3 -readonly -json {_database} \"{sql}\"",
                 })
        {
            start.ArgumentList.Add(argument);
        }
        var result = _run(start, TimeSpan.FromMinutes(1));
        if (result.ExitCode != 0)
        {
            var error = result.Error.Trim();
            throw new GrowCamException($"could not read the Pi: {(error.Length > 200 ? error[..200] : error)}");
        }
        return result.OutputText.Trim();
    }
}
