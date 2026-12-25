using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Resources;

namespace DevServer.App.ViewModels;

/// <summary>
/// One application on the overview, with every installed version of it (CR-83).
/// </summary>
/// <remarks>
/// A version that runs has something to say: its port, whom it serves, what is wrong with it. One
/// that rests can only be started. So the first is a line and the second a button, and four versions
/// of one application are one card instead of four rows with the same name.
/// </remarks>
public sealed partial class HomeServiceGroup : ObservableObject
{
    private const int UsualLine = 2;

    private readonly IReadOnlyList<HomeServiceItem> _versions;

    /// <param name="versions">The installed versions, newest first.</param>
    /// <param name="line">How many numbers of a version make a release line.</param>
    public HomeServiceGroup(IReadOnlyList<HomeServiceItem> versions, int? line)
    {
        ArgumentNullException.ThrowIfNull(versions);

        _versions = versions;
        Name = versions[0].PackageName;
        IconKey = versions[0].IconKey;
        VersionsText = versions.Count > 1 ? Strings.Format(nameof(Strings.Home_Services_Versions), versions.Count) : string.Empty;

        var lines = new HashSet<string>(StringComparer.Ordinal);

        foreach (var version in versions)
        {
            version.IsOlder = !lines.Add(string.Join('.', version.Version.Split('.').Take(line ?? UsualLine)));
        }
    }

    public string Name { get; }

    public string IconKey { get; }

    /// <summary>How many versions there are. Empty for one, where the number says nothing.</summary>
    public string VersionsText { get; }

    /// <summary>What runs, is on its way, or went wrong.</summary>
    public ObservableCollection<HomeServiceItem> Active { get; } = [];

    /// <summary>What can be started.</summary>
    public ObservableCollection<HomeServiceItem> Resting { get; } = [];

    [ObservableProperty]
    private bool hasActive;

    [ObservableProperty]
    private bool hasResting;

    internal bool Contains(HomeServiceItem item) => _versions.Contains(item);

    /// <summary>Puts every version where its state belongs. One that stays is not touched.</summary>
    internal void Arrange()
    {
        Show(Active, [.. _versions.Where(version => version.IsActive)]);
        Show(Resting, [.. _versions.Where(version => !version.IsActive)]);
        HasActive = Active.Count > 0;
        HasResting = Resting.Count > 0;
    }

    internal static void Show(ObservableCollection<HomeServiceItem> shown, List<HomeServiceItem> wanted)
    {
        foreach (var gone in shown.Except(wanted).ToArray())
        {
            shown.Remove(gone);
        }

        for (var index = 0; index < wanted.Count; index++)
        {
            if (index >= shown.Count || !ReferenceEquals(shown[index], wanted[index]))
            {
                shown.Insert(index, wanted[index]);
            }
        }
    }
}
