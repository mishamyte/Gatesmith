using Gatesmith.Cli;
using Gatesmith.Device;

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancel.Cancel();
};

CliOptions options;
try
{
    options = CliOptions.Parse(args);
    Commands.Technical = options.Technical;
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"gatesmith: {ex.Message}");
    Console.Error.WriteLine(CliOptions.Usage);
    return 2;
}

int code;
string? error = null;
try
{
    code = options.Command switch
    {
        "ports" => Commands.Ports(),
        "read" => await Commands.ReadAsync(options, cancel.Token),
        "keys" => await Commands.KeysAsync(options, cancel.Token),
        "write" => await Commands.WriteAsync(options, cancel.Token),
        "restore" => await Commands.RestoreAsync(options, cancel.Token),
        "filters" => await FilterCommands.FiltersAsync(options, cancel.Token),
        "archive" => ArchiveCommands.Archive(options),
        _ => Commands.Help(),
    };
}
catch (Exception ex) when (ExitCodes.Describe(ex) is { } outcome)
{
    foreach (var line in outcome.Lines)
    {
        Console.Error.WriteLine(line);
    }

    code = outcome.Code;
    error = ex.Message;
    if (ex is DeviceException { Code: ErrorCode.WriteUnconfirmed })
    {
        Commands.Journal?.Unconfirmed(ex.Message);
    }
}

// The session's last step: how it ended.
if (Commands.Journal is { } journal)
{
    journal.Closed(code, error);
    if (journal.Failure is { } failure)
    {
        Console.Error.WriteLine($"The session record stopped early ({failure.Message}): the archive may miss steps of this run.");
    }
}

return code;
