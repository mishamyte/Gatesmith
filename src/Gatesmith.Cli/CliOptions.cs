namespace Gatesmith.Cli;

/// <summary>
/// Command-line options. Only <c>write</c>, <c>restore</c>, <c>filters</c> and <c>flash</c> change a reader.
/// </summary>
public sealed class CliOptions
{
    public const string Usage = """
        usage:
          gatesmith ports                       list serial ports; FTDI converters are marked
          gatesmith read [options]              model, firmware, parameters and filters
          gatesmith keys [options]              key table (5E), masked unless --reveal
          gatesmith write [fields] [options]    change parameters: backup, diff, confirm, write once,
                                                read back and verify
          gatesmith restore <backup.json>       write a backup's parameters back (same model only)
          gatesmith filters [switches] [options]  change filter switches (Matrix3-NFC / CPZ3NFC in protected
                                                mode), or run automatic setup with --auto (CP-Z-2, NFC models)
          gatesmith flash <file.rom> [options]  install firmware (CP-Z-2, Matrix-II MF-I): check the file, backup,
                                                confirm, update, read again
          gatesmith archive [<session>]         earlier sessions, newest first; with a session, its steps
                                                (--export <file.zip> saves its folder as one file)

        Each command that opens a port is a session: its steps, backups and traffic log go to one folder
        (printed at the end); 'gatesmith archive' lists them.

        fields (write; only those the connected reader has):
          --protocol <n>       Wiegand protocol index (0 = factory settings)
          --interface <x>      auto, tm, wiegand (uart on CPZ2EH only)
          --code-type <n>      0 direct, 1 RdAll, 2 7UID->6UID, 3 7UID reverse
          --reverse-code, --restrict-tm, --wiegand-no-parity, --z5000, --hid-analysis,
          --lock, --lock-polarity <on|off>
          --open-time <ms>     0..6553500 in steps of 100 (NFC models)

        switches (filters; models 15/16): --mode <1|2>, and <on|off> for
          --zero --otp1 --otp2 --otp2-plus --mf3 --smk --smk-plus --filter2-exc --counter --counter-make
          --counter-delete --ilogic --mplus --local-filter --allow-all-local
          --auto               automatic setup (2C 00): sends no switches; its effect is only partly known
          --from <backup>      write the filter block saved in a backup

        flash:
          --for-this-reader    the file's banner is shared by images for other readers: install it anyway
          --resume <backup>    start again on a reader an unfinished update left in update mode (it may answer
                               no read): the backup saved before that update names the reader

        options:
          --port <name>        COM11, /dev/ttyUSB0 (default: the only FTDI converter)
          --any-port           allow a port that is not an FTDI converter
          --probe-params       read: ask for parameters where they are not read normally (Z-2 desktop readers)
          --probe-filters      read: ask for the filter block where it is not read normally
          --technical          show raw bytes, frames and status codes
          --reveal             keys: show key bytes on screen (never written to the log)
          --log <file>         traffic log path (default: the session folder, printed at the end)
          --no-log             do not write a traffic log
          --dry-run            write, restore, filters, flash: show the changes, send nothing
          --yes                write, restore, filters, flash: do not ask for confirmation

        exit codes: 0 done (writes: verified), 1 reader error or refusal (nothing written), 2 usage, a bad file
        or no converter, 3 written but not verified, maybe written (read the reader again), a restore that
        could not set every field, or an update that did not finish, 130 cancelled before sending
        """;

    public string Command { get; private init; } = "help";

    public string? Port { get; private init; }

    public bool AnyPort { get; private init; }

    public bool ProbeFilters { get; private init; }

    public bool ProbeParams { get; private init; }

    public bool Reveal { get; private init; }

    public bool Technical { get; private init; }

    public string? LogPath { get; private init; }

    public bool NoLog { get; private init; }

    public bool DryRun { get; private init; }

    public bool Yes { get; private init; }

    /// <summary>Gets the field edits for <c>write</c>, in the order given.</summary>
    public IReadOnlyList<OptionEdit> Edits { get; private init; } = [];

    /// <summary>Gets a value indicating whether <c>filters</c> sends 2C 00.</summary>
    public bool Auto { get; private init; }

    /// <summary>Gets the firmware file for <c>flash</c>.</summary>
    public string? RomFile { get; private init; }

    /// <summary>Gets a value indicating whether <c>flash</c> installs a file other readers' banners share.</summary>
    public bool ForThisReader { get; private init; }

    /// <summary>Gets the backup file whose data <c>restore</c> and <c>filters --from</c> write.</summary>
    public string? BackupFile { get; private init; }

    /// <summary>
    /// Gets the backup <c>flash --resume</c> takes the reader from: the one saved before an unfinished update.
    /// </summary>
    public string? ResumeFrom { get; private init; }

    /// <summary>Gets the session <c>archive</c> shows.</summary>
    public string? Session { get; private init; }

    /// <summary>Gets the zip file <c>archive --export</c> writes.</summary>
    public string? ExportPath { get; private init; }

    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] is "help" or "-h" or "--help")
        {
            return new CliOptions();
        }

        var command = args[0];
        if (command is not ("ports" or "read" or "keys" or "write" or "restore" or "filters" or "flash" or "archive"))
        {
            throw new ArgumentException($"unknown command '{command}'");
        }

        string? port = null, log = null, backup = null, session = null, export = null, rom = null, resume = null;
        var forThisReader = false;
        bool anyPort = false, probe = false, probeParams = false, reveal = false, technical = false, noLog = false, dryRun = false, yes = false, auto = false;
        var edits = new List<OptionEdit>();
        var writes = command is "write" or "restore" or "filters" or "flash";
        for (var i = 1; i < args.Count; i++)
        {
            switch (args[i])
            {
                case var field when command == "write" && ParamOptions.Fields.ContainsKey(field):
                    edits.Add(new OptionEdit(field, Value(args, ref i)));
                    break;
                case var field when command == "filters" && FilterEdits.IsOption(field):
                    edits.Add(new OptionEdit(field, Value(args, ref i)));
                    break;
                case "--auto" when command == "filters":
                    auto = true;
                    break;
                case "--from" when command == "filters":
                    backup = Value(args, ref i);
                    break;
                case "--dry-run" when writes:
                    dryRun = true;
                    break;
                case "--yes" when writes:
                    yes = true;
                    break;
                case var file when command == "flash" && rom is null && !file.StartsWith('-'):
                    rom = file;
                    break;
                case "--for-this-reader" when command == "flash":
                    forThisReader = true;
                    break;
                case "--resume" when command == "flash":
                    resume = Value(args, ref i);
                    break;
                case var file when command == "restore" && backup is null && !file.StartsWith('-'):
                    backup = file;
                    break;
                case var id when command == "archive" && session is null && !id.StartsWith('-'):
                    session = id;
                    break;
                case "--export" when command == "archive":
                    export = Value(args, ref i);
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
                case "--technical":
                    technical = true;
                    break;
                case "--probe-filters" when command == "read":
                    probe = true;
                    break;
                case "--probe-params" when command == "read":
                    probeParams = true;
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

        if (command == "flash" && rom is null)
        {
            throw new ArgumentException("flash needs a firmware file: gatesmith flash <file.rom>");
        }

        if (command == "restore" && backup is null)
        {
            throw new ArgumentException("restore needs a backup file");
        }

        if (auto && (edits.Count > 0 || backup is not null))
        {
            throw new ArgumentException("--auto sends 2C 00, which carries no switches: drop the switches and --from");
        }

        if (command == "filters" && backup is not null && edits.Count > 0)
        {
            throw new ArgumentException("--from writes the backup's switches: drop the other switches");
        }

        if (export is not null && session is null)
        {
            throw new ArgumentException("--export needs a session: gatesmith archive <session> --export <file.zip>");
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
            ProbeParams = probeParams,
            Reveal = reveal,
            Technical = technical,
            LogPath = log,
            NoLog = noLog,
            DryRun = dryRun,
            Yes = yes,
            Auto = auto,
            Edits = edits,
            BackupFile = backup,
            ResumeFrom = resume,
            RomFile = rom,
            ForThisReader = forThisReader,
            Session = session,
            ExportPath = export,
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
