namespace Gatesmith.App.Tests;

/// <summary>Rules for the C# test sources themselves.</summary>
public class TestSourceTests
{
    [Fact]
    public void No_test_file_imports_Shouldly_itself_which_would_hide_the_case_sensitive_string_checks()
    {
        var skip = new[] { "obj", "bin" }.Select(d => $"{Path.DirectorySeparatorChar}{d}{Path.DirectorySeparatorChar}");
        var shared = Path.Combine(RepoFiles.Root, "tests", "Shared", "CaseSensitiveStrings.cs");
        var tests = Path.Combine(RepoFiles.Root, "tests");
        var offenders = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(f => !skip.Any(f.Contains) && f != shared)
            .Where(f => File.ReadLines(f).Any(l => l.Trim() == "using Shouldly;"))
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
