using DevServer.App.Resources;

namespace DevServer.App.Presentation;

/// <summary>What the commands that come with a kind of Project are called (CR-78).</summary>
internal static class ProcessText
{
    /// <summary>The words for a declared identifier, or the name itself where the user gave one.</summary>
    public static string Name(string idOrName)
    {
        if (idOrName.Length == 0)
        {
            return idOrName;
        }

        var key = $"Process_{char.ToUpperInvariant(idOrName[0])}{idOrName[1..]}";
        var text = Strings.Get(key);

        return string.Equals(text, key, StringComparison.Ordinal) ? idOrName : text;
    }
}
