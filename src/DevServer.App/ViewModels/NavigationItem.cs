namespace DevServer.App.ViewModels;

/// <summary>
/// One destination in the shell's navigation rail.
/// </summary>
/// <param name="Title">
/// Already localized. Resolved when the shell is built, which is also when the shell is
/// rebuilt after a language change — so the rail follows the language with it.
/// </param>
/// <param name="ViewModelType">The view model the destination resolves to.</param>
public sealed record NavigationItem(string Title, Type ViewModelType);
