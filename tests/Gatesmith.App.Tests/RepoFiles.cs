namespace Gatesmith.App.Tests;

/// <summary>Source files of the repository, found from the test's output folder.</summary>
public static class RepoFiles
{
    public static string Root { get; } = FindRoot();

    public static string AppSource => Path.Combine(Root, "src", "Gatesmith.App");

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
