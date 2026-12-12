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

        var line = File.ReadAllLines(path).ShouldHaveSingleItem();
        line.ShouldEndWith("Warning [Platform] Could not open C:\\x: 5 (FileLogSinkTests)", Case.Sensitive);
    }

    [Fact]
    public void A_full_file_is_kept_as_old_and_a_new_one_starts()
    {
        var path = temp.File("app.log");
        File.WriteAllText(path, new string('x', (1 << 20) + 1));

        new FileLogSink(path).Log(LogEventLevel.Error, "Visual", null, "boom");

        File.ReadAllLines(path).ShouldHaveSingleItem();
        new FileInfo(path + ".old").Length.ShouldBeGreaterThan(1 << 20);
    }

    [Fact]
    public void A_file_that_fills_during_a_run_starts_again()
    {
        var path = temp.File("app.log");
        var sink = new FileLogSink(path, LogEventLevel.Warning, 300);

        for (var i = 0; i < 20; i++)
        {
            sink.Log(LogEventLevel.Warning, "Binding", null, "line {Number}", i);
        }

        new FileInfo(path).Length.ShouldBeInRange(1, 300);
        new FileInfo(path + ".old").Length.ShouldBeInRange(1, 300);
        File.ReadAllLines(path)[^1].ShouldEndWith("line 19", Case.Sensitive);
    }

    [Fact]
    public void A_value_that_cannot_be_formatted_leaves_the_template()
    {
        var path = temp.File("app.log");

        new FileLogSink(path).Log(LogEventLevel.Error, "Visual", null, "bad {Value}", new Unprintable());

        File.ReadAllLines(path).ShouldHaveSingleItem().ShouldEndWith("Error [Visual] bad {Value}", Case.Sensitive);
    }

    [Fact]
    public void A_file_that_cannot_be_written_stops_the_log_without_a_throw()
    {
        var blocker = temp.File("not-a-folder");
        File.WriteAllText(blocker, string.Empty);
        var sink = new FileLogSink(Path.Combine(blocker, "app.log"));

        sink.Log(LogEventLevel.Error, "Visual", null, "boom");

        sink.IsEnabled(LogEventLevel.Error, "Visual").ShouldBeFalse();
    }

    [Fact]
    public void A_template_with_fewer_values_than_placeholders_still_formats()
    {
        FileLogSink.Fill("a {X} b {Y}", [1]).ShouldBe("a 1 b ?");
        FileLogSink.Fill("no braces", []).ShouldBe("no braces");
    }

    /// <summary>A log value whose text cannot be had.</summary>
    private sealed class Unprintable
    {
        public override string ToString() => throw new InvalidOperationException("no text");
    }
}
