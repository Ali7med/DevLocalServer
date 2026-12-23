using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DevServer.App.Presentation;

/// <summary>
/// Makes a panel's own scroll viewer own the mouse wheel, wherever the pointer is inside it.
/// </summary>
/// <remarks>
/// <para>
/// The defect this fixes is one users report as "the wheel does nothing": WPF routes
/// <see cref="UIElement.MouseWheelEvent"/> as a bubbling event, so a control under the
/// pointer that handles it — a list, a combo box, a focusable button inside a nested
/// scroller — consumes the notch before the panel behind it ever sees it. The pointer
/// happens to be over a button, and the page stops scrolling. Nothing looks broken, which
/// is why it reads as the application ignoring input.
/// </para>
/// <para>
/// Handled on <see cref="UIElement.PreviewMouseWheelEvent"/> rather than the bubbling one,
/// because preview <em>tunnels</em>: it reaches this scroll viewer on the way down, before
/// any descendant can claim it. That ordering is the whole mechanism — the same handler on
/// the bubbling event would arrive after the control that swallowed it, which is to say
/// never.
/// </para>
/// <para>
/// The panel scrolls and nothing else does, deliberately. A nested list that kept its own
/// wheel would give the panel two scrolling behaviours depending on a pixel of pointer
/// position, and "it scrolls unless you happen to be over the list" is the same complaint
/// in a smaller form.
/// </para>
/// <para>
/// Two things are left their own wheel. A list marked <see cref="KeepsWheelProperty"/> has a short
/// height and a scroll bar of its own, and keeps the wheel until it reaches its end. An open
/// drop-down is a window over the page, and the page must not move behind it.
/// </para>
/// </remarks>
public static class PanelScrolling
{
    /// <summary>
    /// One text line, in device-independent pixels — the unit Windows' wheel setting counts.
    /// </summary>
    /// <remarks>
    /// A constant rather than a measurement, because the thing being converted is the
    /// operating system's "scroll N lines per notch" preference, and that N is about text
    /// lines in general, not about whichever control the pointer is over. Measuring the
    /// content instead would make the same notch travel different distances on two panels,
    /// which reads as the wheel being inconsistent.
    ///
    /// Scales with the display: a device-independent pixel is already DPI-relative, so this
    /// travels the same physical distance on a 150% monitor as on a 100% one (T-109).
    /// </remarks>
    private const double LineHeight = 16d;

    /// <summary>
    /// Set on a <see cref="ScrollViewer"/> to make it scroll from anywhere within it.
    /// </summary>
    public static readonly DependencyProperty OwnsWheelProperty =
        DependencyProperty.RegisterAttached(
            "OwnsWheel",
            typeof(bool),
            typeof(PanelScrolling),
            new PropertyMetadata(false, OnOwnsWheelChanged));

    public static void SetOwnsWheel(DependencyObject element, bool value) =>
        element.SetValue(OwnsWheelProperty, value);

    public static bool GetOwnsWheel(DependencyObject element) =>
        (bool)element.GetValue(OwnsWheelProperty);

    /// <summary>Set on a list with a scroll bar of its own, inside a page that owns the wheel.</summary>
    public static readonly DependencyProperty KeepsWheelProperty =
        DependencyProperty.RegisterAttached(
            "KeepsWheel",
            typeof(bool),
            typeof(PanelScrolling),
            new PropertyMetadata(false));

    public static void SetKeepsWheel(DependencyObject element, bool value) =>
        element.SetValue(KeepsWheelProperty, value);

    public static bool GetKeepsWheel(DependencyObject element) =>
        (bool)element.GetValue(KeepsWheelProperty);

    private static void OnOwnsWheelChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not ScrollViewer viewer)
        {
            return;
        }

        // Unsubscribed on the way to false as well as subscribed on the way to true. A
        // one-way attachment leaks the handler when a view is navigated away from and back,
        // and the second subscription would scroll two notches per notch.
        viewer.PreviewMouseWheel -= OnPreviewMouseWheel;

        if (e.NewValue is true)
        {
            viewer.PreviewMouseWheel += OnPreviewMouseWheel;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer || e.Handled)
        {
            return;
        }

        // Nothing to scroll: leave the event alone so an ancestor can still act on it.
        // Claiming it here would make a panel that fits its content swallow the wheel for
        // whatever contains it.
        if (viewer.ScrollableHeight <= 0)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject source && BelongsToSomethingInside(viewer, source, e.Delta))
        {
            return;
        }

        // How far one notch travels. The unit here is device-independent pixels, not
        // lines: this scroll viewer scrolls its content physically, so ScrollToVerticalOffset
        // is measured in the same units as Height. Multiplying the user's line count without
        // converting it to pixels is what made the panel crawl.
        var notches = e.Delta / 120d;
        var lines = SystemParameters.WheelScrollLines;

        var distance = lines < 0

            // The user has asked Windows for one screen per notch. Slightly less than the
            // full viewport, so a line of context carries across the jump — a page that
            // scrolls by exactly its own height gives the reader nothing to re-anchor on.
            ? notches * Math.Max(viewer.ViewportHeight - LineHeight, LineHeight)
            : notches * lines * LineHeight;

        viewer.ScrollToVerticalOffset(viewer.VerticalOffset - distance);

        e.Handled = true;
    }

    private static bool BelongsToSomethingInside(ScrollViewer page, DependencyObject source, int delta)
    {
        // A drop-down's events still pass through the page, although it is drawn in its own window.
        if (PresentationSource.FromDependencyObject(source) != PresentationSource.FromDependencyObject(page))
        {
            return true;
        }

        ScrollViewer? inner = null;

        for (var element = source; element is not null && element != page; element = ParentOf(element))
        {
            if (element is ScrollViewer found)
            {
                inner = found;
            }

            if (GetKeepsWheel(element))
            {
                return inner is not null && CanMove(inner, delta);
            }
        }

        return false;
    }

    private static bool CanMove(ScrollViewer viewer, int delta) =>
        delta > 0 ? viewer.VerticalOffset > 0 : viewer.VerticalOffset < viewer.ScrollableHeight;

    // The words inside a TextBlock are not visuals, and the pointer can be over one.
    private static DependencyObject? ParentOf(DependencyObject element) =>
        element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
}
