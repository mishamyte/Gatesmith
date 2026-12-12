namespace Gatesmith.App.Diagnostics;

using System.Globalization;
using Gatesmith.Device;

/// <summary>
/// Where a head leaves a trace of a crash and of the warnings and errors logged through Avalonia's logger: there is no
/// console, and app.log keeps only those, not crashes.
/// </summary>
public static class CrashFile
{
    /// <summary>
    /// The file for the warnings and errors logged through Avalonia's logger, in the sessions folder, which Preferences
    /// opens on a desktop. No session's export includes it, so on Android it stays on the device, as crash files do.
    /// </summary>
    public static string AppLog => Path.Combine(new SessionStore(SessionStore.DefaultRoot).Folder, "app.log");

    /// <summary>Writes the crash a head's AppDomain.UnhandledException reports.</summary>
    public static void OnUnhandled(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception crash)
        {
            Write(crash);
        }
    }

    /// <summary>
    /// Writes crash-&lt;time&gt;.txt into Gatesmith's data folder, or into a Gatesmith folder in the temp folder when
    /// the data folder is what failed. The crash goes on either way.
    /// </summary>
    public static void Write(Exception crash)
    {
        var name = $"crash-{DateTime.Now.ToString(SessionFiles.Stamp, CultureInfo.InvariantCulture)}.txt";
        var folders = new Func<string>[]
        {
            () => SessionStore.DefaultRoot,
            () => Path.Combine(Path.GetTempPath(), "Gatesmith"),
        };
        foreach (var folder in folders)
        {
            try
            {
                var path = folder();
                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, name), ErrorText.Whole("Gatesmith crashed", crash));
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
