namespace Gatesmith;

using Shouldly;

/// <summary>
/// Shouldly's string checks, case-sensitive: its own ignore case unless given <see cref="Case.Sensitive"/>. In the
/// root namespace, so the tests' namespaces find these before Shouldly's (a global using); a call that names its
/// <see cref="Case"/> or a message still reaches Shouldly's. Linked into each C# test project.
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
