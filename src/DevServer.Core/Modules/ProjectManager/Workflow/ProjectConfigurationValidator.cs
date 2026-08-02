using DevServer.Core.Results;

namespace DevServer.Core.Modules.ProjectManager.Workflow;

/// <summary>
/// Checks a Project's configuration before any of it is applied (`05`).
/// </summary>
/// <remarks>
/// <para>
/// `05` requires the application to validate configuration before applying changes and to
/// reject invalid values, and `14` §11.5 rule 3 requires a set to be accepted whole or
/// rejected whole. This is where the first happens; the second is why it returns every
/// problem it finds rather than the first — a caller told about one bad key at a time fixes
/// them one round trip at a time.
/// </para>
/// <para>
/// <b>What it deliberately does not check.</b> `05` names <em>no key</em> a Project's
/// configuration holds, no type for any value and no default for anything. So there is
/// nothing here about ports, paths, or entry points: a rule about a key nobody has defined
/// would be this application inventing the schema and then enforcing it against the user
/// (Rule 10). The only rule that survives that constraint is the one below, and it holds
/// whatever the keys eventually turn out to mean.
/// </para>
/// <para>
/// That limit is real and is reported rather than hidden: until `05` — or a clarification
/// answering it — says what a Project's configuration contains, "validate before applying"
/// can only mean "check that this is a well-formed set of values".
/// </para>
/// </remarks>
internal static class ProjectConfigurationValidator
{
    /// <summary>Names this module in a <see cref="Problem"/>, per `07`.</summary>
    private const string Component = "ProjectManager";

    /// <summary>Every reason the set may not be applied. Empty means it may.</summary>
    /// <remarks>
    /// A blank key is refused because it cannot be found again, cannot be removed through
    /// the same contract, and would take the place of the next blank one written — three
    /// failures the user would meet later, separately, without a way to connect them to the
    /// value they typed.
    /// </remarks>
    public static IReadOnlyList<Problem> Validate(IReadOnlyDictionary<string, string> values)
    {
        var problems = new List<Problem>();

        foreach (var key in values.Keys)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                problems.Add(Problem.Error(ProblemCodes.ProjectConfigurationKeyBlank, component: Component));
            }
        }

        return problems;
    }
}
