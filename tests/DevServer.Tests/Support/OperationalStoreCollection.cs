using Xunit;

namespace DevServer.Tests.Support;

/// <summary>
/// The one collection every test that opens the operational database belongs to.
/// </summary>
/// <remarks>
/// <para>
/// <b>It exists because of a flake with a global cause.</b> Each of those fixtures ends with
/// <c>SqliteConnection.ClearAllPools()</c>, and it has to: the provider pools connections, so
/// the database file stays open after the last one is disposed and Windows will not delete an
/// open file — a temporary directory that cannot be removed fails the teardown of the test
/// that created it.
/// </para>
/// <para>
/// But <c>ClearAllPools</c> is <b>process-global</b>. xUnit runs test classes in parallel by
/// default, so one class's teardown was closing pooled connections belonging to a different
/// class that was still running against a different database. The symptom is a storage test
/// failing perhaps one run in ten, passing on its own, and having nothing to do with whatever
/// change was being verified at the time.
/// </para>
/// <para>
/// <b>That is worse than an ordinary defect in this repository.</b> Every rule here about
/// finishing work — `13` §5.3, and this project's own habit of reading `dotnet test` rather
/// than predicting it — rests on a suite whose result means something. A suite that fails at
/// random teaches the person reading it to re-run instead of to investigate, and the first
/// real regression after that lesson is the one nobody looks at.
/// </para>
/// <para>
/// Naming one collection makes those classes run one after another, which is what makes the
/// global call safe. It costs their parallelism and nothing else: they contend on one file
/// kind anyway, so running them together bought little. The alternative — clearing one pool
/// by connection — needs a connection each fixture no longer holds, and turning pooling off
/// would test a configuration the application never uses.
/// </para>
/// <para>
/// <b>Anything that opens the operational store joins this collection.</b> A new storage
/// fixture that calls <c>ClearAllPools</c> without it reintroduces the flake, and it will look
/// like a fault in whatever test happens to lose the race rather than in the one that caused
/// it.
/// </para>
/// </remarks>
[CollectionDefinition(Name)]
public sealed class OperationalStoreCollection
{
    /// <summary>The collection name, referenced from every fixture that joins it.</summary>
    public const string Name = "operational-store";
}
