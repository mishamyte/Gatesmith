namespace Gatesmith.App.Tests;

/// <summary>Rules for the C# test sources themselves.</summary>
public class TestSourceTests
{
    [Fact]
    public void No_test_file_imports_Shouldly_itself_which_would_hide_the_case_sensitive_string_checks()
    {
        var shared = Path.Combine(RepoFiles.Tests, "Shared", "CaseSensitiveStrings.cs");
        var offenders = RepoFiles.Sources(RepoFiles.Tests, "*.cs")
            .Where(f => f != shared)
            .Where(f => File.ReadLines(f).Select(l => l.Trim()).Any(l =>
                l.StartsWith("using ", StringComparison.Ordinal) && l.Contains("Shouldly", StringComparison.Ordinal)))
            .Select(Path.GetFileName);

        offenders.ShouldBeEmpty();
    }

    [Fact]
    public void A_string_check_given_only_the_text_minds_case()
    {
        Should.Throw<ShouldAssertException>(() => "Read again".ShouldStartWith("read"));
        Should.Throw<ShouldAssertException>(() => "Read again".ShouldEndWith("AGAIN"));
        Should.Throw<ShouldAssertException>(() => "Read again".ShouldContain("D A"));
    }
}
