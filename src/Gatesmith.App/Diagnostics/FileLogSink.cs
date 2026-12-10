namespace Gatesmith.App.Diagnostics;

using System.Globalization;
using System.Text;
using Avalonia.Logging;

/// <summary>
/// Avalonia's own log in a text file, so a reason it gives (a folder that did not open, a binding that failed) reaches
/// the diagnostic log for support. Only warnings and errors are kept. The file starts again once it passes 1 MB, the
/// last one kept as <c>.old</c>. Logging never throws: once the file cannot be written, logging stops.
/// </summary>
public sealed class FileLogSink : ILogSink
{
    private const long MaxBytes = 1 << 20;
    private readonly string path;
    private readonly LogEventLevel minimum;
    private readonly Lock gate = new();
    private bool started;
    private bool failed;

    public FileLogSink(string path, LogEventLevel minimum = LogEventLevel.Warning)
    {
        this.path = path;
        this.minimum = minimum;
    }

    public bool IsEnabled(LogEventLevel level, string area) => level >= minimum && !failed;

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
        Log(level, area, source, messageTemplate, []);

    public void Log(
        LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (!IsEnabled(level, area))
        {
            return;
        }

        var from = source is null ? string.Empty : $" ({source.GetType().Name})";
        var when = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
        var line = $"{when} {level} [{area}] {Fill(messageTemplate, propertyValues)}{from}";
        lock (gate)
        {
            try
            {
                Start();
                File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed = true;
            }
        }
    }

    /// <summary>Puts the values in the template's placeholders ({Name}), in order.</summary>
    internal static string Fill(string template, object?[] values)
    {
        var text = new StringBuilder();
        var next = 0;
        var i = 0;
        while (i < template.Length)
        {
            var close = template[i] == '{' ? template.IndexOf('}', i) : -1;
            if (close > i)
            {
                text.Append(next < values.Length ? Convert.ToString(values[next], CultureInfo.InvariantCulture) : "?");
                next++;
                i = close + 1;
            }
            else
            {
                text.Append(template[i]);
                i++;
            }
        }

        return text.ToString();
    }

    /// <summary>Makes the folder and moves a full file aside, once per run.</summary>
    private void Start()
    {
        if (started)
        {
            return;
        }

        started = true;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
        {
            File.Move(path, path + ".old", true);
        }
    }
}
