using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Tests.Support;

internal sealed class FakePublicNames : IPublicNames
{
    private readonly Dictionary<ProjectId, string> _names = [];

    /// <summary>When true, no name can be told to the other processes.</summary>
    public bool Refuses { get; set; }

    public string? NameOf(ProjectId project) => _names.GetValueOrDefault(project);

    public bool Set(ProjectId project, string name)
    {
        if (!Refuses)
        {
            _names[project] = name;
        }

        return !Refuses;
    }

    public void Remove(ProjectId project) => _names.Remove(project);
}
