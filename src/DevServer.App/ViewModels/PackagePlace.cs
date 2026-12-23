namespace DevServer.App.ViewModels;

/// <summary>What opening a place does.</summary>
public enum PackagePlaceKind
{
    /// <summary>Nothing: it is only worth copying.</summary>
    Text,

    /// <summary>The page this Package is.</summary>
    Page,

    /// <summary>The web server's own address, which has to be running first.</summary>
    Server,

    Folder,

    /// <summary>A settings file, in a text editor.</summary>
    File,
}

/// <summary>An address, a folder or a file that belongs to an installation.</summary>
public sealed class PackagePlace : CopyableItem
{
    public required string Label { get; init; }

    public required string Value { get; init; }

    public required PackagePlaceKind Kind { get; init; }

    /// <summary>One sentence about it, or empty.</summary>
    public string Hint { get; init; } = string.Empty;

    public bool HasHint => Hint.Length > 0;

    public bool CanOpen => Kind != PackagePlaceKind.Text;

    public override string CopyText => Value;
}
