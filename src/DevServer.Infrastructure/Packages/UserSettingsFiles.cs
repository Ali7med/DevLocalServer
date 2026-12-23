using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Packages.Steps;

namespace DevServer.Infrastructure.Packages;

/// <summary>Recognises them by the line the templates mark the user's part with.</summary>
internal sealed class UserSettingsFiles : IUserSettingsFiles
{
    public IReadOnlyList<string> Among(IReadOnlyList<string> files) => [.. files.Where(HasUserPart)];

    private static bool HasUserPart(string file)
    {
        try
        {
            return File.Exists(file) && UserSection.Read(file) is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
