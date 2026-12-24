namespace DevServer.Core.Abstractions;

/// <summary>What a copy of a folder does not hold, as paths inside that folder.</summary>
/// <param name="Folders">Those Windows refused to open.</param>
/// <param name="Links">What a link points to is not in the folder, and may be the folder itself.</param>
public sealed record LeftOutOfCopy(IReadOnlyList<string> Folders, IReadOnlyList<string> Links);
