using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>One page that manages the chosen database, as a button.</summary>
public sealed class ServiceToolItem
{
    public ServiceToolItem(WebTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        Tool = tool;
        Text = Strings.Format(nameof(Strings.Services_OpenTool), tool.Name);
    }

    public WebTool Tool { get; }

    public string Text { get; }
}
