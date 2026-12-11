namespace Gatesmith.Cli.Tests;

/// <summary>Option parsing: what each command accepts, and the combinations it refuses.</summary>
public class CliOptionsTests
{
    [Fact]
    public void No_arguments_is_help()
    {
        Assert.Equal("help", CliOptions.Parse([]).Command);
    }

    [Theory]
    [InlineData("flsh")]
    [InlineData("--port")]
    public void An_unknown_command_is_refused(string command)
    {
        Assert.Throws<ArgumentException>(() => CliOptions.Parse([command]));
    }

    [Fact]
    public void Write_collects_its_fields_in_order()
    {
        var o = CliOptions.Parse(["write", "--lock", "on", "--protocol", "2", "--port", "COM11"]);

        Assert.Equal([new OptionEdit("--lock", "on"), new OptionEdit("--protocol", "2")], o.Edits);
        Assert.Equal("COM11", o.Port);
    }

    [Theory]
    [InlineData("read", "--lock", "on")]
    [InlineData("write", "--zero", "on")]
    [InlineData("filters", "--lock", "on")]
    [InlineData("read", "--reveal")]
    [InlineData("keys", "--probe-filters")]
    [InlineData("read", "--yes")]
    public void An_option_of_another_command_is_refused(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(args));
    }

    [Theory]
    [InlineData("write", "--no-log")]
    [InlineData("restore", "b.json", "--no-log")]
    [InlineData("filters", "--auto", "--no-log")]
    [InlineData("flash", "a.rom", "--no-log")]
    public void Writes_are_always_logged(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(args));
    }

    [Theory]
    [InlineData("read", "--log", "x.jsonl", "--no-log")]
    [InlineData("write", "--dry-run", "--yes")]
    [InlineData("filters", "--auto", "--zero", "on")]
    [InlineData("filters", "--auto", "--from", "b.json")]
    [InlineData("filters", "--from", "b.json", "--zero", "on")]
    [InlineData("flash", "a.rom", "--dry-run", "--yes")]
    public void Options_that_exclude_each_other_are_refused(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(args));
    }

    [Fact]
    public void Restore_needs_a_backup_file()
    {
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["restore"]));
        Assert.Equal("b.json", CliOptions.Parse(["restore", "b.json", "--yes"]).BackupFile);
    }

    [Fact]
    public void Flash_needs_a_firmware_file_and_takes_the_users_word_and_a_backup_to_resume_from()
    {
        var plain = CliOptions.Parse(["flash", "a.rom", "--port", "COM11"]);
        var resumed = CliOptions.Parse(["flash", "a.rom", "--for-this-reader", "--resume", "b.json", "--yes"]);

        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["flash"]));
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["flash", "a.rom", "b.rom"]));
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(["read", "--for-this-reader"]));
        Assert.Equal(("a.rom", false, null), (plain.RomFile, plain.ForThisReader, plain.ResumeFrom));
        Assert.Equal(("a.rom", true, "b.json"), (resumed.RomFile, resumed.ForThisReader, resumed.ResumeFrom));
        Assert.Null(resumed.BackupFile);
    }

    [Fact]
    public void An_option_without_its_value_is_refused()
    {
        var e = Assert.Throws<ArgumentException>(() => CliOptions.Parse(["read", "--port"]));
        Assert.Contains("needs a value", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void No_log_is_allowed_for_reads()
    {
        Assert.True(CliOptions.Parse(["read", "--no-log", "--technical"]).NoLog);
    }

    [Fact]
    public void Archive_takes_an_optional_session_and_an_export_file()
    {
        var list = CliOptions.Parse(["archive"]);
        var export = CliOptions.Parse(["archive", "20261210-120000-000-write", "--export", "s.zip"]);

        Assert.Null(list.Session);
        Assert.Equal("20261210-120000-000-write", export.Session);
        Assert.Equal("s.zip", export.ExportPath);
    }

    [Theory]
    [InlineData("archive", "--export", "s.zip")]
    [InlineData("archive", "a", "b")]
    [InlineData("read", "--export", "s.zip")]
    public void Archive_options_that_do_not_fit_are_refused(params string[] args)
    {
        Assert.Throws<ArgumentException>(() => CliOptions.Parse(args));
    }
}
