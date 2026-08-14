using System.Windows;
using System.Windows.Markup;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.Core.Configuration;

namespace DevServer.App.Views;

/// <summary>The application shell window.</summary>
public partial class ShellWindow : Window
{
    public ShellWindow(
        ShellViewModel viewModel,
        ILocalizationService localization,
        IThemeService theme)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(theme);

        InitializeComponent();

        DataContext = viewModel;

        // The theme was applied before this window existed — it is applied during startup,
        // so the user's stored choice is the first one ever rendered — and the caption bar
        // is outside the resource dictionaries that carried it. So the window asks for its
        // own; every later change comes from ThemeService, which walks the open windows.
        WindowTitleBar.Apply(this, theme.Current);

        // Mirrors the whole visual tree for Arabic. Grid column order, docking, stack
        // order, alignment and margins all follow from this one value — which is why the
        // layout uses Grid and alignment rather than fixed coordinates.
        //
        // The translation from the neutral TextDirection to WPF's FlowDirection happens
        // here, at the one place that is already a view: the contract stays free of
        // framework types so the ViewModel layer can consume it (C48).
        FlowDirection = localization.TextDirection == TextDirection.RightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;

        // Makes bindings that format dates and numbers use the active culture. Set per
        // window rather than through FrameworkElement metadata, because a metadata
        // override can only be applied once per process and would pin the first language
        // chosen for the rest of the session.
        Language = XmlLanguage.GetLanguage(localization.CurrentCulture.IetfLanguageTag);

        // The shell subscribes to the navigation service, which outlives this window.
        Closed += (_, _) => viewModel.Dispose();
    }
}
