namespace Gatesmith.App.Diagnostics;

using System.Globalization;
using System.Security;
using System.Text;
using Avalonia.Logging;

/// <summary>
/// Avalonia's log in a text file, so a reason it gives (a folder that did not open, a binding that failed), and what
/// the app logs through it, reach the diagnostic log for support. Only warnings and errors are kept. A line that would
/// take the file past 1 MB starts a new one, the full one kept as <c>.old</c> (while another program holds either file,
/// the line is appended and the next one tries again). Logging never throws: once the file cannot be written, logging
/// stops for the rest of the run.
/// </summary>
public sealed class FileLogSink : ILogSink
{
    private readonly string path;
    private readonly LogEventLevel minimum;
    private readonly long maxBytes;
    private readonly Lock gate = new();
    private long? size;
    private bool failed;

    public FileLogSink(string path, LogEventLevel minimum = LogEventLevel.Warning)
        : this(path, minimum, 1 << 20)
    {
    }

    internal FileLogSink(string path, LogEventLevel minimum, long maxBytes)
    {
        this.path = path;
        this.minimum = minimum;
        this.maxBytes = maxBytes;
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

        string message;
        try
        {
            message = Fill(messageTemplate, propertyValues);
        }
        catch (Exception)
        {
            // A value whose ToString throws: the template alone still says what happened.
            message = messageTemplate;
        }

        var from = source is null ? string.Empty : $" ({source.GetType().Name})";
        var when = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
        var line = Encoding.UTF8.GetBytes($"{when} {level} [{area}] {message}{from}{Environment.NewLine}");
        lock (gate)
        {
            try
            {
                Append(line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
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

    /// <summary>Appends a line, first moving the file aside when the line would take it past the limit.</summary>
    private void Append(byte[] line)
    {
        if (size is not { } now)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            now = File.Exists(path) ? new FileInfo(path).Length : 0;
        }

        if (now > 0 && now + line.Length > maxBytes)
        {
            try
            {
                File.Move(path, path + ".old", true);
                now = 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Held open elsewhere (an editor, a second instance): keep appending, and try again with the next line.
            }
        }

        using (var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            file.Write(line);
        }

        size = now + line.Length;
    }
}
