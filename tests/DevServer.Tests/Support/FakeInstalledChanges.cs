using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

/// <summary>Says that something was written when a test says so.</summary>
internal sealed class FakeInstalledChanges : IInstalledChanges
{
    private int _written;

    /// <summary>Whether it cannot be told.</summary>
    public bool Unknown { get; set; }

    public void Write() => _written++;

    public InstalledStamp Stamp(IReadOnlyList<InstallationRecord> records) =>
        new(Unknown ? null : $"{_written}", string.Join(';', records.Select(record => record.InstallRoot)));
}
