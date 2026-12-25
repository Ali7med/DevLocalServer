using System.Runtime.CompilerServices;
using System.Windows;

// The verification project resolves problem text through the same boundary the shell uses
// (14-SOLUTION_ARCHITECTURE.md §17.3 rule 5). ProblemText stays internal because nothing
// outside this assembly may choose wording; asserting that every code has text is the one
// thing that has to reach it, and a test that reimplemented its key mapping would agree
// with itself while the shell showed the generic fallback.
[assembly: InternalsVisibleTo("DevServer.Tests")]

// Opens the real window over a folder of its own, and uses it as a person does.
[assembly: InternalsVisibleTo("DevServer.EndToEnd")]

[assembly:ThemeInfo(
    ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                //(used if a resource is not found in the page,
                                                // or application resource dictionaries)
    ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                //(used if a resource is not found in the page,
                                                // app, or any theme specific resource dictionaries)
)]
