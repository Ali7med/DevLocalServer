using System.Windows;
using System.Windows.Controls;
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

        // The system material, asked for once the window has a handle and applied only if
        // the answer is yes. Windows 10, Windows 11 before 22H2, and a machine with
        // transparency effects switched off all decline — the last of those being a user's
        // accessibility choice — so the rail keeps its opaque brush unless this succeeds.
        SourceInitialized += (_, _) =>
        {
            if (WindowBackdrop.TryApply(this))
            {
                // A resource reference rather than a brush, so the veil still follows a
                // theme change like every other colour in the window.
                NavSurface.SetResourceReference(Border.BackgroundProperty, "NavVeilBrush");
            }
        };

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
