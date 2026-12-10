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

try
{
    return options.Command switch
    {
        "ports" => Commands.Ports(),
        "read" => await Commands.ReadAsync(options, cancel.Token),
        "keys" => await Commands.KeysAsync(options, cancel.Token),
        "write" => await Commands.WriteAsync(options, cancel.Token),
        "restore" => await Commands.RestoreAsync(options, cancel.Token),
        "filters" => await FilterCommands.FiltersAsync(options, cancel.Token),
        _ => Commands.Help(),
    };
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"gatesmith: {ex.Message}");
    return 2;
}
catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"gatesmith: {ex.Message}");
    return 2;
}
catch (DeviceException ex)
{
    Console.Error.WriteLine($"error ({ex.Code}): {ex.Message}");
    return 1;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("cancelled");
    return 130;
}
