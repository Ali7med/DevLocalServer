using System.Runtime.CompilerServices;

// The verification project exercises the storage bootstrap, the schema-migration
// mechanism and the configuration store directly. Those types stay internal so the
// project's public surface remains "implementations of Core contracts"
// (14-SOLUTION_ARCHITECTURE.md §3.4).
[assembly: InternalsVisibleTo("DevServer.Tests")]
