namespace Gatesmith.Cli;

/// <summary>Command-line options. Every command is read-only.</summary>
public sealed class CliOptions
{
    public const string Usage = """
        usage:
          gatesmith ports                       list serial ports; FTDI converters are marked
          gatesmith read [options]              version + parameters (28, 2A), as V15's Read param
          gatesmith keys [options]              key table (5E), masked unless --reveal

        options:
          --port <name>        COM11, /dev/ttyUSB0 (default: the only FTDI converter)
          --any-port           allow a port that is not an FTDI converter
          --probe-filters      read: also read the filter block (2B) where V15 would not
          --reveal             keys: show key bytes on screen (never written to the log)
          --log <file>         traffic log path (default: logs folder, printed at the end)
          --no-log             do not write a traffic log
        """;

    public string Command { get; private init; } = "help";

    public string? Port { get; private init; }

    public bool AnyPort { get; private init; }

    public bool ProbeFilters { get; private init; }

    public bool Reveal { get; private init; }

    public string? LogPath { get; private init; }

    public bool NoLog { get; private init; }

    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] is "help" or "-h" or "--help")
        {
            return new CliOptions();
        }

        var command = args[0];
        if (command is not ("ports" or "read" or "keys"))
        {
            throw new ArgumentException($"unknown command '{command}'");
        }

        string? port = null, log = null;
        bool anyPort = false, probe = false, reveal = false, noLog = false;
        for (var i = 1; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--port":
                    port = Value(args, ref i);
                    break;
                case "--log":
                    log = Value(args, ref i);
                    break;
                case "--any-port":
                    anyPort = true;
                    break;
                case "--probe-filters" when command == "read":
                    probe = true;
                    break;
                case "--reveal" when command == "keys":
                    reveal = true;
                    break;
                case "--no-log":
                    noLog = true;
                    break;
                default:
                    throw new ArgumentException($"'{args[i]}' is not an option of '{command}'");
            }
        }

        if (noLog && log is not null)
        {
            throw new ArgumentException("--log and --no-log exclude each other");
        }

        return new CliOptions
        {
            Command = command,
            Port = port,
            AnyPort = anyPort,
            ProbeFilters = probe,
            Reveal = reveal,
            LogPath = log,
            NoLog = noLog,
        };
    }

    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count)
        {
            throw new ArgumentException($"{args[i]} needs a value");
        }

        return args[++i];
    }
}
