using DevServer.Infrastructure.Storage;
using DevServer.Tests.Support;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DevServer.Tests.Storage;

/// <summary>
/// The schema-versioning mechanism Phase 1 delivers.
/// </summary>
/// <remarks>
/// Rule 16 requires a store created by an earlier build to open in a later one, and
/// 14-SOLUTION_ARCHITECTURE.md §10.6 requires that a failed step cannot leave a
/// half-migrated store. The production migration list is empty in Phase 1, so these
/// exercise the mechanism with their own steps — which is the point: the mechanism has to
/// be right before Phase 2 starts relying on it.
/// </remarks>
public sealed class SqliteSchemaMigratorTests
{
    private static SqliteConnection OpenConnection(TemporaryDirectory directory)
    {
        var connection = new SqliteConnection($"Data Source={directory.File("test.db")}");
        connection.Open();
        return connection;
    }

    [Fact]
    public void A_new_store_starts_at_version_zero()
    {
        using var directory = new TemporaryDirectory();
        using var connection = OpenConnection(directory);

        Assert.Equal(0, SqliteSchemaMigrator.ReadVersion(connection));
    }

    [Fact]
    public void Migrations_are_applied_in_order_and_the_version_follows()
    {
        using var directory = new TemporaryDirectory();
        using var connection = OpenConnection(directory);

        SchemaMigration[] migrations =
        [
            new(1, "CREATE TABLE Example (Id INTEGER PRIMARY KEY);"),
            new(2, "ALTER TABLE Example ADD COLUMN Name TEXT;"),
        ];

        var version = SqliteSchemaMigrator.Apply(connection, migrations);

        Assert.Equal(2, version);
        Assert.Equal(2, SqliteSchemaMigrator.ReadVersion(connection));
    }

    [Fact]
    public void Applying_twice_changes_nothing()
    {
        using var directory = new TemporaryDirectory();
        using var connection = OpenConnection(directory);

        SchemaMigration[] migrations = [new(1, "CREATE TABLE Example (Id INTEGER PRIMARY KEY);")];

        SqliteSchemaMigrator.Apply(connection, migrations);

        // Re-running must not attempt CREATE TABLE again — that would throw.
        var version = SqliteSchemaMigrator.Apply(connection, migrations);

        Assert.Equal(1, version);
    }

    [Fact]
    public void Only_newer_steps_run_when_a_store_is_partially_migrated()
    {
        using var directory = new TemporaryDirectory();
        using var connection = OpenConnection(directory);

        SqliteSchemaMigrator.Apply(connection, [new(1, "CREATE TABLE Example (Id INTEGER PRIMARY KEY);")]);

        var version = SqliteSchemaMigrator.Apply(connection,
        [
            new(1, "CREATE TABLE Example (Id INTEGER PRIMARY KEY);"),
            new(2, "CREATE TABLE Another (Id INTEGER PRIMARY KEY);"),
        ]);

        Assert.Equal(2, version);
    }

    [Fact]
    public void A_failing_step_leaves_the_store_at_its_previous_version()
    {
        using var directory = new TemporaryDirectory();
        using var connection = OpenConnection(directory);

        SchemaMigration[] migrations =
        [
            new(1, "CREATE TABLE Example (Id INTEGER PRIMARY KEY);"),
            new(2, "THIS IS NOT VALID SQL;"),
        ];

        Assert.Throws<SqliteException>(() => SqliteSchemaMigrator.Apply(connection, migrations));

        // Step 1 committed; step 2 rolled back with its version bump. The store is
        // consistently at 1 — never at 2 with step 2 unapplied.
        Assert.Equal(1, SqliteSchemaMigrator.ReadVersion(connection));
    }

    [Fact]
    public void A_step_another_program_took_meanwhile_is_not_taken_again()
    {
        // The window and the program that AI tools use start at the same time after an update. Both have read the
        // old version when one of them is first.
        using var directory = new TemporaryDirectory();
        using var window = OpenConnection(directory);
        using var tools = OpenConnection(directory);

        SchemaMigration[] migrations =
        [
            new(1, "CREATE TABLE Example (Id INTEGER PRIMARY KEY);"),
            new(2, "CREATE TABLE Another (Id INTEGER PRIMARY KEY);"),
        ];

        var version = SqliteSchemaMigrator.Apply(
            window, new ReadAfter(migrations, () => SqliteSchemaMigrator.Apply(tools, [migrations[0]])));

        Assert.Equal(2, version);
        Assert.Equal(2, SqliteSchemaMigrator.ReadVersion(tools));
    }

    /// <summary>Steps that are looked at only after something else happened, which is after the version was read.</summary>
    private sealed class ReadAfter(IReadOnlyList<SchemaMigration> steps, Action before) : IReadOnlyList<SchemaMigration>
    {
        public int Count => steps.Count;

        public SchemaMigration this[int index] => steps[index];

        public IEnumerator<SchemaMigration> GetEnumerator()
        {
            before();
            return steps.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void Steps_supplied_out_of_order_are_still_applied_in_order()
    {
        using var directory = new TemporaryDirectory();
        using var connection = OpenConnection(directory);

        SchemaMigration[] migrations =
        [
            new(2, "ALTER TABLE Example ADD COLUMN Name TEXT;"),
            new(1, "CREATE TABLE Example (Id INTEGER PRIMARY KEY);"),
        ];

        // The ALTER would fail if the list were taken at face value.
        var version = SqliteSchemaMigrator.Apply(connection, migrations);

        Assert.Equal(2, version);
    }
}
