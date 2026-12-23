using CommunityToolkit.Mvvm.ComponentModel;

namespace DevServer.App.ViewModels;

/// <summary>Something whose text can be copied, and that says so for a moment.</summary>
public abstract partial class CopyableItem : ObservableObject
{
    private static readonly TimeSpan Shown = TimeSpan.FromSeconds(1.5);

    /// <summary>What copying it copies.</summary>
    public abstract string CopyText { get; }

    [ObservableProperty]
    private bool isCopied;

    internal async Task ShowCopiedAsync()
    {
        IsCopied = true;
        await Task.Delay(Shown).ConfigureAwait(true);
        IsCopied = false;
    }
}
