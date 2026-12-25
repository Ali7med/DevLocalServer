using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;

namespace DevServer.Tests.Support;

/// <summary>What a page asks for running work, over the real records of it.</summary>
internal static class LiveWorks
{
    public static LiveWork Quiet() => Over(new Downloads(), new PackageActivity());

    public static LiveWork Over(
        IDownloads downloads,
        IPackageActivity activity,
        FakePackageIndexSource? packages = null,
        FakeNavigationService? navigation = null,
        TimeProvider? time = null) =>
        new(downloads, activity, packages ?? new FakePackageIndexSource(), navigation ?? new FakeNavigationService(), null, time);
}
