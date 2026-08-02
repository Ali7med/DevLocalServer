using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// Answers how much disk an area uses with whatever a test decided, and records being asked.
/// </summary>
/// <remarks>
/// <para>
/// The real reporter walks a directory tree, so a screen test driving it would be asserting
/// what happens to be on the machine running the suite. What this screen decides is a
/// different question from what the file system holds: which of the three things it may say
/// about a figure it says, and whether an area it could not measure ever appears as zero.
/// </para>
/// <para>
/// <see cref="WhenAsked"/> exists for the ordering claim. The measurement is deliberately
/// started after the overview is on screen, and the only way to assert that from outside is
/// to look at the screen at the moment the question is put.
/// </para>
/// </remarks>
internal sealed class FakeDiskUsageReporter : IDiskUsageReporter
{
    private readonly Dictionary<DiskArea, OperationResult<long>> _answers = [];

    /// <summary>Every area asked about, in the order it was asked.</summary>
    public List<DiskArea> Asked { get; } = [];

    /// <summary>Run at the moment an area is asked about, before it is answered.</summary>
    public Action? WhenAsked { get; set; }

    /// <summary>Decides what one area answers with.</summary>
    public FakeDiskUsageReporter Answer(DiskArea area, OperationResult<long> result)
    {
        _answers[area] = result;
        return this;
    }

    public Task<OperationResult<long>> MeasureAsync(
        DiskArea area,
        CancellationToken cancellationToken = default)
    {
        Asked.Add(area);
        WhenAsked?.Invoke();

        // An area no test spoke about answers with a measured zero, which is the ordinary
        // state of a machine with nothing installed — and is deliberately distinguishable
        // from the unmeasurable zero this screen must never show.
        return Task.FromResult(
            _answers.TryGetValue(area, out var answer) ? answer : OperationResult<long>.Success(0));
    }
}
