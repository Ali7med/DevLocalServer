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

        // A small screen, or a large one at 200 %, can be smaller than what this window asks for.
        // It then gets the screen, rather than edges nobody can reach.
        var screen = SystemParameters.WorkArea;
        (MinWidth, MinHeight) = (Math.Min(MinWidth, screen.Width), Math.Min(MinHeight, screen.Height));
        (Width, Height) = (Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));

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

        // English in both languages, and not a mistake. This is what WPF orders digits by, and in Arabic
        // text it takes a version for a number of its own: "PHP 8.5.9" is drawn as "8.5.9 PHP". No other
        // setting changes that. Nothing is formatted by it: dates arrive as text in the user's culture.
        Language = XmlLanguage.GetLanguage("en-US");

        // The shell subscribes to the navigation service, which outlives this window.
        Closed += (_, _) => viewModel.Dispose();
    }
}
