using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// The mail the projects send. Choosing it in the menu opens the page of the program that keeps it, in the browser, and
/// starts that program when it does not run.
/// </summary>
/// <remarks>
/// It is a page and not only a button in the menu, because a start can fail: then the reason and what can be done about
/// it need a place (CR-68). It also says where mail has to be sent to, for a project that has settings of its own.
/// </remarks>
public sealed partial class MailViewModel(
    MailCatcher catcher, IServiceOperations services, IWebTools tools, IDialogService dialogs, IFixes fixes, ILogger<MailViewModel> log) : ObservableObject
{
    public string Title { get; } = Strings.Nav_Mail;

    public string Description { get; } = Strings.Mail_Description;

    /// <summary>The program that catches the mail, or null before it was looked for and when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasService))]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    private HomeServiceItem? service;

    public bool HasService => Service is not null;

    /// <summary>Where a project has to send its mail.</summary>
    [ObservableProperty]
    private string sendTo = string.Empty;

    /// <summary>What happened last: that the page was opened, or that there is nothing to open.</summary>
    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    private bool isBusy;

    private bool CanOpen => !IsBusy;

    /// <summary>Opens the mail, and starts what keeps it first when it has to.</summary>
    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenAsync()
    {
        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            if (await catcher.FindAsync().ConfigureAwait(true) is not { } found)
            {
                Service = null;
                StatusMessage = Strings.Mail_Missing;
                return;
            }

            // A row that is still about the same program keeps what it says.
            var row = Service is { } shown && shown.Subject.Installation == found.Record ? shown : new HomeServiceItem(found.Subject, found.Name);
            row.Take(await services.StatusAsync(found.Subject).ConfigureAwait(true));
            Service = row;
            SendTo = catcher.PortOf(found) is { } port ? Strings.Format(nameof(Strings.Mail_SendTo), port) : string.Empty;

            if (!row.IsRunning)
            {
                await row.ControlAsync(
                    Strings.Services_Starting,
                    shouldRun: true,
                    () => services.StartAsync(new ServiceStartRequest { Subject = row.Subject, RequestedBy = ServiceRequester.Person }),
                    log).ConfigureAwait(true);
                await row.OfferAsync(fixes).ConfigureAwait(true);
            }

            if (row.IsRunning && (await tools.OpenAsync(found.Record.PackageId, row.Subject).ConfigureAwait(true)).Value is { } page)
            {
                dialogs.OpenPage(page);
                StatusMessage = Strings.Mail_Opened;
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "The mail could not be opened");
            StatusMessage = Strings.Services_ControlFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanFix(HomeServiceItem? item) => !IsBusy && item is not null;

    /// <summary>Does what the button beside the failure says, and then opens the mail (CR-68).</summary>
    [RelayCommand(CanExecute = nameof(CanFix))]
    private async Task FixAsync(HomeServiceItem item)
    {
        IsBusy = true;
        bool done;

        try
        {
            done = await item.ApplyFixAsync(fixes, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        if (done)
        {
            // Read again first: a fix can change the settings it is started with.
            Service = null;
            await OpenAsync().ConfigureAwait(true);
        }
    }
}
