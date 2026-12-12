namespace Gatesmith.Cli.Tests;

/// <summary>Option parsing: what each command accepts, and the combinations it refuses.</summary>
public class CliOptionsTests
{
    /// <summary>tests/Shared/CaseSensitiveStrings.cs reaches this project: a check given only the text minds case.
    /// </summary>
    [Fact]
    public void A_string_check_given_only_the_text_minds_case() =>
        Should.Throw<ShouldAssertException>(() => "Read again".ShouldStartWith("read"));

    [Fact]
    public void No_arguments_is_help()
    {
        CliOptions.Parse([]).Command.ShouldBe("help");
    }

    [Theory]
    [InlineData("flsh")]
    [InlineData("--port")]
    public void An_unknown_command_is_refused(string command)
    {
        Should.Throw<ArgumentException>(() => CliOptions.Parse([command]));
    }

    [Fact]
    public void Write_collects_its_fields_in_order()
    {
        var o = CliOptions.Parse(["write", "--lock", "on", "--protocol", "2", "--port", "COM11"]);

        o.Edits.ShouldBe([new OptionEdit("--lock", "on"), new OptionEdit("--protocol", "2")]);
        o.Port.ShouldBe("COM11");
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
        Should.Throw<ArgumentException>(() => CliOptions.Parse(args));
    }

    [Theory]
    [InlineData("write", "--no-log")]
    [InlineData("restore", "b.json", "--no-log")]
    [InlineData("filters", "--auto", "--no-log")]
    [InlineData("flash", "a.rom", "--no-log")]
    public void Writes_are_always_logged(params string[] args)
    {
        Should.Throw<ArgumentException>(() => CliOptions.Parse(args));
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
        Should.Throw<ArgumentException>(() => CliOptions.Parse(args));
    }

    [Fact]
    public void Restore_needs_a_backup_file()
    {
        Should.Throw<ArgumentException>(() => CliOptions.Parse(["restore"]));
        CliOptions.Parse(["restore", "b.json", "--yes"]).BackupFile.ShouldBe("b.json");
    }

    [Fact]
    public void Flash_needs_a_firmware_file_and_takes_a_backup_to_resume_from()
    {
        var plain = CliOptions.Parse(["flash", "a.rom", "--port", "COM11"]);
        var resumed = CliOptions.Parse(["flash", "a.rom", "--resume", "b.json", "--yes"]);

        Should.Throw<ArgumentException>(() => CliOptions.Parse(["flash"]));
        Should.Throw<ArgumentException>(() => CliOptions.Parse(["flash", "a.rom", "b.rom"]));
        Should.Throw<ArgumentException>(() => CliOptions.Parse(["read", "--resume", "b.json"]));
        (plain.RomFile, plain.ResumeFrom).ShouldBe(("a.rom", null));
        (resumed.RomFile, resumed.ResumeFrom).ShouldBe(("a.rom", "b.json"));
        resumed.BackupFile.ShouldBeNull();
    }

    [Fact]
    public void An_option_without_its_value_is_refused()
    {
        var e = Should.Throw<ArgumentException>(() => CliOptions.Parse(["read", "--port"]));
        e.Message.ShouldContain("needs a value");
    }

    [Fact]
    public void No_log_is_allowed_for_reads()
    {
        CliOptions.Parse(["read", "--no-log", "--technical"]).NoLog.ShouldBeTrue();
    }

    [Fact]
    public void Archive_takes_an_optional_session_and_an_export_file()
    {
        var list = CliOptions.Parse(["archive"]);
        var export = CliOptions.Parse(["archive", "20261210-120000-000-write", "--export", "s.zip"]);

        list.Session.ShouldBeNull();
        export.Session.ShouldBe("20261210-120000-000-write");
        export.ExportPath.ShouldBe("s.zip");
    }

    [Theory]
    [InlineData("archive", "--export", "s.zip")]
    [InlineData("archive", "a", "b")]
    [InlineData("read", "--export", "s.zip")]
    public void Archive_options_that_do_not_fit_are_refused(params string[] args)
    {
        Should.Throw<ArgumentException>(() => CliOptions.Parse(args));
    }
}
