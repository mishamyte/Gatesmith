namespace Gatesmith;

using Shouldly;

/// <summary>
/// Shouldly's ShouldContain, ShouldStartWith and ShouldEndWith given only the expected text, case-sensitive: Shouldly's
/// own ignore case unless given <see cref="Case.Sensitive"/>. In <c>Gatesmith</c>, which encloses every test namespace,
/// so these are found before Shouldly's global using; a test file's own <c>using Shouldly;</c>, inside its namespace,
/// would be searched first, so none may add one. A call that names a <see cref="Case"/> or a message still reaches
/// Shouldly's. Every C# test project compiles it (Directory.Build.props).
/// </summary>
[ShouldlyMethods]
public static class CaseSensitiveStrings
{
    public static void ShouldContain(this string actual, string expected) =>
        actual.ShouldContain(expected, Case.Sensitive);

    public static void ShouldStartWith(this string? actual, string expected) =>
        actual.ShouldStartWith(expected, Case.Sensitive);

    public static void ShouldEndWith(this string? actual, string expected) =>
        actual.ShouldEndWith(expected, Case.Sensitive);
}
