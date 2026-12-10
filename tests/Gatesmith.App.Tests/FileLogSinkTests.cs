namespace Gatesmith.App.Tests;

using Avalonia.Logging;
using Gatesmith.App.Diagnostics;

/// <summary>Avalonia's log in a file: warnings and errors only, values in place, never a throw.</summary>
public sealed class FileLogSinkTests : IDisposable
{
    private readonly TempFolder temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Warnings_are_written_with_their_values_and_information_is_not()
    {
        var path = temp.File(Path.Combine("sessions", "app.log"));
        var sink = new FileLogSink(path);

        sink.Log(LogEventLevel.Information, "Binding", null, "ignored");
        sink.Log(LogEventLevel.Warning, "Platform", this, "Could not open {Path}: {Reason}", "C:\\x", 5);

        var line = Assert.Single(File.ReadAllLines(path));
        Assert.EndsWith("Warning [Platform] Could not open C:\\x: 5 (FileLogSinkTests)", line);
    }

    [Fact]
    public void A_full_file_is_kept_as_old_and_a_new_one_starts()
    {
        var path = temp.File("app.log");
        File.WriteAllText(path, new string('x', (1 << 20) + 1));

        new FileLogSink(path).Log(LogEventLevel.Error, "Visual", null, "boom");

        Assert.Single(File.ReadAllLines(path));
        Assert.True(new FileInfo(path + ".old").Length > 1 << 20);
    }

    [Fact]
    public void A_file_that_cannot_be_written_stops_the_log_without_a_throw()
    {
        var blocker = temp.File("not-a-folder");
        File.WriteAllText(blocker, string.Empty);
        var sink = new FileLogSink(Path.Combine(blocker, "app.log"));

        sink.Log(LogEventLevel.Error, "Visual", null, "boom");

        Assert.False(sink.IsEnabled(LogEventLevel.Error, "Visual"));
    }

    [Fact]
    public void A_template_with_fewer_values_than_placeholders_still_formats()
    {
        Assert.Equal("a 1 b ?", FileLogSink.Fill("a {X} b {Y}", [1]));
        Assert.Equal("no braces", FileLogSink.Fill("no braces", []));
    }
}
