namespace Gatesmith.App.Tests;

/// <summary>Source files of the repository, found from the test's output folder.</summary>
public static class RepoFiles
{
    public static string Root { get; } = FindRoot();

    public static string AppSource => Path.Combine(Root, "src", "Gatesmith.App");

    public static string Tests => Path.Combine(Root, "tests");

    /// <summary>The files under <paramref name="folder"/> named by <paramref name="pattern"/>, build output left out.
    /// </summary>
    public static IEnumerable<string> Sources(string folder, string pattern)
    {
        var sep = Path.DirectorySeparatorChar;
        string[] skip = [$"{sep}obj{sep}", $"{sep}bin{sep}"];
        return Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories).Where(f => !skip.Any(f.Contains));
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Gatesmith.slnx")))
            {
                return d.FullName;
            }
        }

        throw new InvalidOperationException("Gatesmith.slnx not found above " + AppContext.BaseDirectory);
    }
}
