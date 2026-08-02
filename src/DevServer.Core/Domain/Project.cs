namespace DevServer.Core.Domain;

/// <summary>
/// A local development application the system manages (`04`, Definition).
/// </summary>
/// <remarks>
/// <para>
/// L3 vocabulary, outside every module namespace (`14` §6.14 rule 3a). It has to be: the
/// Project Manager owns the Project, and the moment another module names one — a diagnostic
/// finding about a Project, a Development Profile that references one — a type inside the
/// Project Manager's namespace would register as a module edge the diagram does not have.
/// </para>
/// <para>
/// <b>It holds no status</b>, and the absence is the design rather than an omission. `04`
/// lists "Current Status" under Project Identity, which reads like a field; `05` says the
/// same thing about an Environment and `14` §21 (CR-24's answer) reads it as derived rather
/// than stored — for a reason that applies here word for word. A stored status is correct
/// until the moment something stops, and from then on it is a record asserting
/// <see cref="ProjectStatus.Running"/> about a Project that is not: wrong in a way nothing
/// corrects and nobody sees, because the row looks exactly as it did when it was true.
/// Status is reported by
/// <see cref="Modules.ProjectManager.IProjectOperations.StatusAsync"/>, computed each time
/// it is asked for.
/// </para>
/// <para>
/// <b>It holds no reference to a Package, and none to an Environment.</b> `04` says a
/// Project may depend on one or more Packages and that they are verified before it starts —
/// which is slice 3.7 and is not built here. A field added now would be a field every
/// caller has to populate with something, and "something" would be an empty list that reads
/// as "this Project requires nothing".
/// </para>
/// <para>
/// The location is stored as an absolute, normalized path, resolved once at registration.
/// A relative path kept here would resolve against whatever the process's current directory
/// happened to be the next time anybody used it — which is a different directory on the day
/// the application is launched from a shortcut.
/// </para>
/// </remarks>
public sealed record Project
{
    /// <summary>The identity everything else refers to. Never shown to the user.</summary>
    public required ProjectId Id { get; init; }

    /// <summary>The name the user gave it. Never an identifier.</summary>
    /// <remarks>
    /// Not unique, and not made unique. `04` requires a Unique Identifier and lists Name
    /// separately, so two Projects called "shop" are the user's business — and refusing the
    /// second would be this application deciding what the user may call their own things,
    /// exactly as it would for an Environment.
    /// </remarks>
    public required string Name { get; init; }

    /// <summary>Where the Project's own files live. Absolute, normalized, and never written to.</summary>
    /// <remarks>
    /// `04` requires that importing a Project not modify the project files, and that
    /// removing one not delete them. Both hold structurally rather than by care: the Project
    /// Manager holds one read-only contract over this directory
    /// (<see cref="Abstractions.IProjectInspector"/>), and the one contract that can delete
    /// anything under it is reached only from removal, only when the user explicitly asks,
    /// and only after approval.
    /// </remarks>
    public required string Location { get; init; }

    /// <summary>What kind of Project it is (`04`, Supported Project Types).</summary>
    /// <remarks>
    /// Always present, because `04` requires every Project to contain a Project Type — a
    /// registration saying "we never worked it out" would satisfy neither the automatic
    /// identification path nor the manual one. It is an opaque <see cref="ProjectType"/>
    /// rather than a member of an enumeration of tool names, so that <c>DevServer.Core</c>
    /// holds no knowledge of any specific development tool (Rule 3) and supporting another
    /// kind of Project stays a data addition rather than a Core change (`14` §2.2).
    /// </remarks>
    public required ProjectType Type { get; init; }

    /// <summary>Whether the user registered this Project or imported an existing one.</summary>
    /// <remarks>
    /// <para>
    /// `04` lists Register and Import as two operations and defines <b>no behavioural
    /// difference between them</b> — it says only that importing must not modify the
    /// project files, and nothing anywhere says registration creates any. So this build
    /// introduces no difference either: both record a Project over a directory that already
    /// exists and neither writes a byte into it (Rule 10).
    /// </para>
    /// <para>
    /// What is kept is which verb the user used, because that is a fact rather than an
    /// inference, and because two contract operations that were literally indistinguishable
    /// would be collapsed into one by the first person to notice — losing an operation `04`
    /// names.
    /// </para>
    /// </remarks>
    public required ProjectOrigin Origin { get; init; }

    /// <summary>When the Project became known to the application, from the injected clock.</summary>
    /// <remarks>
    /// From the clock contract rather than a static (Rule 12). Read from
    /// <c>DateTimeOffset.UtcNow</c>, two Projects registered inside one test would carry
    /// times that differ by whatever the machine was doing between the two calls.
    /// </remarks>
    public required DateTimeOffset RegisteredAt { get; init; }
}

/// <summary>How a Project came to be known to the application (`04`, Project Operations).</summary>
/// <remarks>
/// Provenance, not behaviour. See <see cref="Project.Origin"/> for why the distinction is
/// recorded at all when `04` attaches no different behaviour to it.
/// </remarks>
public enum ProjectOrigin
{
    /// <summary>The user registered it (`04`, Project Registration).</summary>
    Registered = 0,

    /// <summary>The user imported an existing local project (`04`, Project Discovery).</summary>
    Imported = 1,
}
