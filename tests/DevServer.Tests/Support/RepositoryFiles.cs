namespace DevServer.Tests.Support;

/// <summary>Files of the repository these tests were built from.</summary>
internal static class RepositoryFiles
{
    public static string Path(params string[] parts)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(System.IO.Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        return System.IO.Path.Combine(
            [current?.FullName ?? throw new InvalidOperationException($"No DevServer.slnx above {AppContext.BaseDirectory}."), .. parts]);
    }
}
