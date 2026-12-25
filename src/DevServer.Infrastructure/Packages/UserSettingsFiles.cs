using System.IO;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Packages.Steps;

namespace DevServer.Infrastructure.Packages;

/// <summary>Recognises them by the line the templates mark the user's part with.</summary>
internal sealed class UserSettingsFiles : IUserSettingsFiles
{
    public IReadOnlyList<string> Among(IReadOnlyList<string> files) => [.. files.Where(file => UserPartOf(file) is not null)];

    public string? UserPartOf(string file)
    {
        try
        {
            return File.Exists(file) && UserSection.Read(file) is { } part ? Encoding.UTF8.GetString(part) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
