namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;

/// <summary>A problem to show: the string that says it, and the system's message about its cause, if any.</summary>
/// <param name="Key">The string table key.</param>
/// <param name="Cause">The cause in the system's words (English), shown only with technical details on.</param>
public sealed record Problem(string Key, string? Cause)
{
    public string Key { get; } = Key;

    public string? Cause { get; } = Cause;

    /// <summary>The problem in the current language, with its cause when <paramref name="technical"/>.</summary>
    public string Text(bool technical) =>
        Cause is { } cause && technical ? $"{Localizer.Instance[Key]} ({cause})" : Localizer.Instance[Key];
}
