using System.Windows;
using System.Windows.Controls;

namespace DevServer.App.Presentation;

/// <summary>Tells which entries of a list are on the screen, at least in part.</summary>
internal static class SeenItems
{
    /// <param name="list">A list that draws all of its entries, somewhere inside <paramref name="scroll"/>.</param>
    public static IReadOnlyList<T> Of<T>(ItemsControl list, ScrollViewer scroll) =>
    [
        .. list.Items.OfType<T>().Where(item =>
            list.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement { ActualHeight: > 0 } entry &&
            entry.TransformToAncestor(scroll).TransformBounds(new Rect(entry.RenderSize)) is var place &&
            place.Bottom > 0 && place.Top < scroll.ActualHeight),
    ];
}
