using System.Diagnostics;
using System.Globalization;

namespace GrowCam.Core.Sync;

/// <summary>
/// The outbox reached with the system's ssh and scp, so the user's SSH configuration and keys
/// are reused. Every remote command is passed as a single argument.
/// </summary>
public sealed class SshRemote : IRemote
{
    public const string DefaultHost = "growcam";
    public const string DefaultOutbox = "grow-cam-data/outbox";

    private const int HashChunk = 40;
    private static readonly TimeSpan SshTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ScpTimeout = TimeSpan.FromMinutes(10);

    private readonly string _host;
    private readonly string _outbox;
    private readonly ProcessRunner _run;

    public SshRemote(string host = DefaultHost, string outbox = DefaultOutbox, ProcessRunner? run = null)
    {
        // A host that starts with "-" would be read by ssh as an option.
        if (string.IsNullOrWhiteSpace(host) || host.StartsWith('-'))
        {
            throw new SyncException($"'{host}' is not a host name");
        }
        _host = host;
        _outbox = outbox;
        _run = run ?? Processes.Run;
    }

    public IReadOnlyDictionary<string, long> ListFiles()
    {
        var output = Ssh($"cd {_outbox} && find . -maxdepth 1 -type f -printf '%f\\t%s\\n'").OutputText;
        var files = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var line in Lines(output))
        {
            var tab = line.IndexOf('\t');
            if (tab > 0 && long.TryParse(line.AsSpan(tab + 1), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var size))
            {
                files[line[..tab]] = size;
            }
        }
        return files;
    }

    public IReadOnlyDictionary<string, string> Sha256(IReadOnlyList<string> names)
    {
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var chunk in names.Chunk(HashChunk))
        {
            var output = Ssh($"cd {_outbox} && sha256sum -- {Arguments(chunk)}").OutputText;
            foreach (var line in Lines(output))
            {
                var space = line.IndexOf("  ", StringComparison.Ordinal);
                if (space > 0)
                {
                    hashes[line[(space + 2)..].Trim()] = line[..space];
                }
            }
        }
        return hashes;
    }

    public byte[] Read(string name) => Ssh($"cat {_outbox}/{Checked(name)}").Output;

    public void Fetch(string name, string destinationPath)
    {
        // scp runs in the destination folder with a relative name, so a drive letter is never
        // taken for a host name. "./" keeps a name starting with "-" from looking like an option.
        var start = new ProcessStartInfo("scp")
        {
            WorkingDirectory = Path.GetDirectoryName(destinationPath)!,
        };
        foreach (var argument in new[]
                 {
                     "-q", "-o", "BatchMode=yes", $"{_host}:{_outbox}/{Checked(name)}",
                     "./" + Path.GetFileName(destinationPath),
                 })
        {
            start.ArgumentList.Add(argument);
        }
        var result = _run(start, ScpTimeout);
        if (result.ExitCode != 0)
        {
            throw new SyncException($"scp failed for {name}: {Short(result.Error)}");
        }
    }

    public void Delete(IReadOnlyList<string> names) => Ssh($"cd {_outbox} && rm -f -- {Arguments(names)}");

    private ProcessResult Ssh(string command)
    {
        var start = new ProcessStartInfo("ssh");
        foreach (var argument in new[] { "-o", "BatchMode=yes", _host, command })
        {
            start.ArgumentList.Add(argument);
        }
        var result = _run(start, SshTimeout);
        if (result.ExitCode != 0)
        {
            throw new SyncException($"ssh failed: {Short(result.Error)}");
        }
        return result;
    }

    // Only names made of letters, digits, "_", "." and "-" reach a command, so none needs quoting.
    private static string Checked(string name) => RemoteNames.IsSafeName(name)
        ? name
        : throw new SyncException($"refusing the odd file name '{name}'");

    private static string Arguments(IEnumerable<string> names) => string.Join(' ', names.Select(Checked));

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'));

    private static string Short(string error)
    {
        var text = error.Trim();
        return text.Length > 300 ? text[..300] : text;
    }
}
