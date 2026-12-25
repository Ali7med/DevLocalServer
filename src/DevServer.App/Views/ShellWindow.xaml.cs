using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using DevServer.App.Presentation;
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

        // Before the control that has the focus, or Ctrl+Enter would press the card it is on.
        PreviewKeyDown += (_, e) => e.Handled |= Press(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement, e.IsRepeat);

        // Folders from File Explorer, on whichever page is open. Handled on the way down, because a text field would take
        // the path for itself. Not while a question is open: Windows drops nothing on a window that is waiting for one.
        AllowDrop = true;
        var dragged = new DraggedFolders();
        PreviewDragOver += (_, e) =>
        {
            if (dragged.In(e.Data).Count > 0)
            {
                (e.Effects, e.Handled) = (DragDropEffects.Link, true);
            }
        };
        PreviewDrop += (_, e) =>
        {
            var folders = dragged.In(e.Data);
            dragged.Forget();

            if (folders.Count > 0)
            {
                e.Handled = true;

                // Afterwards: File Explorer waits for this to return, and a question would keep it waiting.
                Dispatcher.InvokeAsync(() => viewModel.OpenFolders(folders));
            }
        };

        // The shell subscribes to the navigation service, which outlives this window.
        Closed += (_, _) => viewModel.Dispose();
    }

    /// <summary>Does what the keys stand for. False when they stand for nothing here, and go on to the control.</summary>
    /// <param name="isHeld">
    /// Whether the keys were held down and Windows says so again. They are ours all the same, and nothing is done a
    /// second time: a site would open in as many tabs as the finger was slow.
    /// </param>
    internal bool Press(Key key, ModifierKeys modifiers, object? focused, bool isHeld = false)
    {
        if (Shortcut.IsTyping(focused) || DataContext is not ShellViewModel shell)
        {
            return false;
        }

        if (isHeld)
        {
            return Shortcut.PlaceOf(key, modifiers) is not null || Shortcut.ActionOf(key, modifiers) != ShortcutAction.None;
        }

        if (Shortcut.PlaceOf(key, modifiers) is { } place)
        {
            return shell.GoTo(place);
        }

        switch (Shortcut.ActionOf(key, modifiers))
        {
            case ShortcutAction.NewProject:
                shell.NewProject();
                return true;

            case ShortcutAction.OpenFolder:
                shell.OpenFolder();
                return true;

            case ShortcutAction.Find:
                var field = Marked(ShortcutAction.Find).OfType<TextBox>().FirstOrDefault(found => found.IsVisible);
                field?.Focus();
                field?.SelectAll();
                return field is not null;

            case ShortcutAction.Refresh:
                // The list of projects is read again also while one of them is shown instead of it.
                var buttons = Marked(ShortcutAction.Refresh).OfType<ButtonBase>().ToArray();
                return Run(buttons.FirstOrDefault(button => button.IsVisible) ?? buttons.FirstOrDefault());

            case ShortcutAction.OpenSite:
                var project = (focused as FrameworkElement)?.DataContext as ProjectListItem;
                var sites = Marked(ShortcutAction.OpenSite).OfType<ButtonBase>().Where(button => button.IsVisible).ToArray();

                // On a project whose site is not there to open nothing happens, rather than something else.
                return Run(project is null
                    ? sites is [var only] ? only : null
                    : sites.FirstOrDefault(button => button.DataContext == project)) || project is not null;

            default:
                return false;
        }
    }

    private static bool Run(ButtonBase? button)
    {
        if (button?.Command is not { } command || !command.CanExecute(button.CommandParameter))
        {
            return button is not null;
        }

        command.Execute(button.CommandParameter);
        return true;
    }

    /// <summary>The controls of the open page that say they stand for this, visible or not.</summary>
    private IEnumerable<DependencyObject> Marked(ShortcutAction action)
    {
        var open = new Stack<DependencyObject>([this]);

        while (open.TryPop(out var element))
        {
            if (Shortcut.GetAction(element) == action)
            {
                yield return element;
            }

            for (var index = VisualTreeHelper.GetChildrenCount(element) - 1; index >= 0; index--)
            {
                open.Push(VisualTreeHelper.GetChild(element, index));
            }
        }
    }
}
