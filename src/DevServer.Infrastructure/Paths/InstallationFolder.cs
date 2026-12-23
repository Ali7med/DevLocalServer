namespace DevServer.Infrastructure.Paths;

/// <summary>
/// The folder the application was installed in.
/// </summary>
/// <remarks>
/// A program that ships with it in a folder of its own, such as the one AI tools talk to (CR-74), uses
/// the same declarations and the same service host. Which of the two folders this is, the declarations
/// beside it say.
/// </remarks>
public static class InstallationFolder
{
    private const string Content = "Content";

    public static string Path { get; } = Of(AppContext.BaseDirectory);

    internal static string Of(string own)
    {
        var parent = System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(own));

        return !Directory.Exists(System.IO.Path.Combine(own, Content)) &&
            parent is not null && Directory.Exists(System.IO.Path.Combine(parent, Content))
                ? parent
                : own;
    }
}
