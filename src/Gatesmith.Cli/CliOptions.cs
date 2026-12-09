namespace Gatesmith.Cli;

/// <summary>Command-line options. Only <c>write</c> and <c>restore</c> change a reader.</summary>
public sealed class CliOptions
{
    public const string Usage = """
        usage:
          gatesmith ports                       list serial ports; FTDI converters are marked
          gatesmith read [options]              version + parameters (28, 2A), as V15's Read param
          gatesmith keys [options]              key table (5E), masked unless --reveal
          gatesmith write [fields] [options]    Write param (1C) with V15's exact bytes: backup, diff, confirm,
                                                write once, read back and verify
          gatesmith restore <backup.json>       write a backup's parameters back (same model only)

        fields (write; only what V15 offers on the connected reader):
          --protocol <n>       Wiegand protocol index (0 = factory settings)
          --interface <x>      avto, tm, wiegand (uart on CPZ2EH only)
          --code-type <n>      0 direct, 1 RdAll, 2 7UID->6UID, 3 7UID reverse
          --reverse-code, --restrict-tm, --wiegand-no-parity, --z5000, --hid-analysis,
          --lock, --lock-polarity <on|off>
          --open-time <ms>     0..6553500 in steps of 100 (NFC models)

        options:
          --port <name>        COM11, /dev/ttyUSB0 (default: the only FTDI converter)
          --any-port           allow a port that is not an FTDI converter
          --probe-filters      read: also read the filter block (2B) where V15 would not
          --reveal             keys: show key bytes on screen (never written to the log)
          --log <file>         traffic log path (default: logs folder, printed at the end)
          --no-log             do not write a traffic log
          --dry-run            write, restore: show the diff and the frame, send nothing
          --yes                write, restore: do not ask for confirmation

        exit codes: 0 done (writes: verified), 1 reader error or refusal, 2 usage, 3 written but not verified,
        130 cancelled
        """;

    public string Command { get; private init; } = "help";

    public string? Port { get; private init; }

    public bool AnyPort { get; private init; }

    public bool ProbeFilters { get; private init; }

    public bool Reveal { get; private init; }

    public string? LogPath { get; private init; }

    public bool NoLog { get; private init; }

    public bool DryRun { get; private init; }

    public bool Yes { get; private init; }

    /// <summary>Gets the field edits for <c>write</c>, in the order given.</summary>
    public IReadOnlyList<ParamEdit> Edits { get; private init; } = [];

    /// <summary>Gets the backup file for <c>restore</c>.</summary>
    public string? BackupFile { get; private init; }

    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] is "help" or "-h" or "--help")
        {
            return new CliOptions();
        }

        var command = args[0];
        if (command is not ("ports" or "read" or "keys" or "write" or "restore"))
        {
            throw new ArgumentException($"unknown command '{command}'");
        }

        string? port = null, log = null, backup = null;
        bool anyPort = false, probe = false, reveal = false, noLog = false, dryRun = false, yes = false;
        var edits = new List<ParamEdit>();
        var writes = command is "write" or "restore";
        for (var i = 1; i < args.Count; i++)
        {
            switch (args[i])
            {
                case var field when command == "write" && ParamEdits.Fields.ContainsKey(field):
                    edits.Add(new ParamEdit(field, Value(args, ref i)));
                    break;
                case "--dry-run" when writes:
                    dryRun = true;
                    break;
                case "--yes" when writes:
                    yes = true;
                    break;
                case var file when command == "restore" && backup is null && !file.StartsWith('-'):
                    backup = file;
                    break;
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

        if (writes && noLog)
        {
            throw new ArgumentException("writes are always logged: drop --no-log");
        }

        if (command == "restore" && backup is null)
        {
            throw new ArgumentException("restore needs a backup file");
        }

        if (dryRun && yes)
        {
            throw new ArgumentException("--dry-run and --yes exclude each other");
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
            DryRun = dryRun,
            Yes = yes,
            Edits = edits,
            BackupFile = backup,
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
