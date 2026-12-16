namespace GrowCam.Cli;

/// <summary>Bad arguments: the program exits with code 2.</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>A command, its options and the file arguments after it.</summary>
public sealed class CommandLine
{
    private static readonly string[] Flags = ["--dry-run", "--json", "--no-ingest", "--best", "--again"];
    private static readonly string[] Valued = ["--root", "--out", "--host", "--expected", "--day", "--crop"];

    // The options each command takes, and whether it takes file arguments.
    private static readonly Dictionary<string, (string[] Options, bool Files)> Commands = new()
    {
        ["init"] = (["--root"], false),
        ["ingest"] = (["--root"], false),
        ["rebuild"] = (["--root"], false),
        ["backup"] = (["--root"], false),
        ["stats"] = (["--root"], false),
        ["export"] = (["--root", "--out"], false),
        ["sync"] = (["--root", "--host", "--dry-run", "--no-ingest", "--expected", "--json"], false),
        ["context"] = (["--root", "--day"], false),
        ["measure"] = (["--root", "--again"], false),
        ["trends"] = (["--root"], false),
        ["sharpness"] = (["--crop", "--best"], true),
        ["color-stats"] = (["--crop"], true),
    };

    private readonly Dictionary<string, string> _options = [];

    private CommandLine()
    {
    }

    public string Command { get; private set; } = "";
    public List<string> Files { get; } = [];

    public bool Has(string flag) => _options.ContainsKey(flag);

    public string? Value(string option) => _options.GetValueOrDefault(option);

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var line = new CommandLine();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (line.Command.Length == 0)
                {
                    line.Command = arg;
                }
                else
                {
                    line.Files.Add(arg);
                }
                continue;
            }

            var equals = arg.IndexOf('=');
            var name = equals < 0 ? arg : arg[..equals];
            if (Flags.Contains(name) && equals < 0)
            {
                line._options[name] = "";
            }
            else if (Valued.Contains(name) && (equals >= 0 || i + 1 < args.Count))
            {
                line._options[name] = equals >= 0 ? arg[(equals + 1)..] : args[++i];
            }
            else
            {
                throw new UsageException(Valued.Contains(name) ? $"{name} needs a value" : $"unknown option {arg}");
            }
        }
        line.Check();
        return line;
    }

    private void Check()
    {
        if (!Commands.TryGetValue(Command, out var command))
        {
            throw new UsageException(Command.Length == 0 ? "no command given" : $"unknown command '{Command}'");
        }
        var extra = _options.Keys.FirstOrDefault(option => !command.Options.Contains(option));
        if (extra is not null)
        {
            throw new UsageException($"{Command} does not take {extra}");
        }
        if (command.Files && Files.Count == 0)
        {
            throw new UsageException($"{Command} needs at least one photo");
        }
        if (!command.Files && Files.Count > 0)
        {
            throw new UsageException($"unexpected argument '{Files[0]}'");
        }
    }
}
