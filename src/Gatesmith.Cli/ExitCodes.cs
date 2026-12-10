namespace Gatesmith.Cli;

using Gatesmith.Device;

/// <summary>How an exception ends a command: its exit code and the lines for stderr.</summary>
internal static class ExitCodes
{
    /// <summary>The exit code and message for an exception the CLI expects; null for anything else (a bug).</summary>
    /// <param name="ex">The exception that ended the command.</param>
    /// <returns>The code and the lines to print, or null.</returns>
    internal static (int Code, string[] Lines)? Describe(Exception ex) => ex switch
    {
        DeviceException { Code: ErrorCode.WriteUnconfirmed } d => (3, new[]
        {
            $"error ({d.Code}): {d.Message}",
            "The reader may or may not have stored it, and the write is not repeated. Run 'gatesmith read' (add "
            + "--probe-filters after a filter write) to see what it holds; the backup saved just before the write has "
            + "what it held before.",
        }),
        DeviceException d => (1, new[] { $"error ({d.Code}): {d.Message}" }),

        // Bad options or files, and no converter: nothing reached the reader.
        ArgumentException or FormatException or IOException or UnauthorizedAccessException
            => (2, new[] { $"gatesmith: {ex.Message}" }),

        // Refusals the device layer raises before anything is sent (an operation this model does not have).
        InvalidOperationException => (1, new[] { $"gatesmith: {ex.Message}" }),
        OperationCanceledException => (130, new[] { "cancelled" }),
        _ => null,
    };
}
