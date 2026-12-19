namespace Gatesmith.App;

using System.Reflection;

/// <summary>
/// The app's version: MinVer's, from the git tags (Directory.Build.props), with the commit it was built from after a
/// <c>+</c>.
/// </summary>
public static class AppVersion
{
    /// <summary>Gets the whole version, as sessions and backups record it: 0.1.1-dev.3+ the commit's whole hash.</summary>
    public static string Full { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "?";

    /// <summary>Gets the version as Preferences shows it (<see cref="Show"/>).</summary>
    public static string Shown { get; } = Show(Full);

    /// <summary>
    /// The version with its commit's first 7 digits in brackets, "0.1.1-dev.3 (e80f028)": enough to name the build in
    /// a report. A version that names no commit (built without git) stays as it is.
    /// </summary>
    public static string Show(string version) =>
        version.Split('+', 2) is [var number, var commit and not ""]
            ? $"{number} ({commit[..Math.Min(7, commit.Length)]})"
            : version;
}
