using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The settings of one Package (CR-29b, CR-59, CR-62). What the page does with them is asked of the page.</summary>
public sealed class PackageSettingsFormTests
{
    private static readonly PackageId Php = PackageId.TryCreate("php", out var id) ? id.Value : default;
    private static readonly InstallationRecord Record = FakeVersionManager.Record(Php, "8.3.14");

    private readonly FakeDeclaredRuntimeAddressSource _nothingOffered = new();
    private FakePortProbe _probe = new();

    private PackageSettingsForm Form(
        DeclaredValue[] values, IDeclaredRuntimeAddressSource? offered = null, IReadOnlyList<RuntimeAddress>? runtimes = null, params PackageModule[] modules)
    {
        var installed = new InstalledServices(
            new FakePackageIndexSource(),
            new FakeVersionManager { Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>> { [Php] = [Record] } },
            new FakePackageConfigurationStore().With(Using(("port", "9090")), Record.InstallRoot));

        return new PackageSettingsForm(
            new FakePackageOperationPlanner { Requires = new DeclaredValues { Values = values, RequiresDataDirectory = false } },
            offered ?? _nothingOffered,
            new Runtimes(runtimes ?? []),
            new FreePorts(installed, new FakeDeclaredValueSource(), _probe),
            new Modules(modules),
            new FakeDialogService(),
            NullLogger<PackageSettingsForm>.Instance);
    }

    private static PackageConfiguration Using(params (string Name, string Value)[] values) => new()
    {
        PackageId = Php, Version = "8.3.14", DeclarationRevision = "1", Values = values.ToDictionary(value => value.Name, value => value.Value),
    };

    /// <summary>A form that shows an installation, as the page fills it.</summary>
    private static async Task ShowAsync(PackageSettingsForm form, params (string Name, string Value)[] values)
    {
        form.Show(Php, [Php]);
        form.Record = Record;
        form.ShowInstalled(Using(values));
        await form.ShowModulesAsync(Record);
    }

    private static DeclaredValue Value(string name, string? suggestion = null) => FakeDeclaredValueSource.Value(name, suggestion);

    [Fact]
    public void A_package_that_needs_a_value_offers_it_with_whatever_the_declaration_suggests()
    {
        // The field exists at all, and it arrives filled in. A suggestion the user sees and
        // can change before they approve anything is the difference between a default and a
        // value nobody chose (CR-13).
        var form = Form([Value("port", "3307")]);
        form.Show(Php, []);

        var value = Assert.Single(form.RequiredValues);

        Assert.Equal(("port", "3307", true), (value.Name, value.Text, value.HasDefault));
        Assert.True(form.HasRequiredValues);
        Assert.True(form.AreValuesSupplied);
    }

    [Fact]
    public void A_package_that_needs_nothing_offers_no_form_at_all()
    {
        // Empty is the answer for most of the shipped catalog, and an empty heading over no
        // controls would invite the user to look for something that is not there.
        var form = Form([]);
        form.Show(Php, []);

        Assert.Empty(form.RequiredValues);
        Assert.False(form.HasRequiredValues);
        Assert.True(form.AreValuesSupplied);
    }

    [Fact]
    public void The_runtime_address_is_offered_from_the_installed_dependency_and_can_be_replaced()
    {
        // CR-39. A web server does not ask the developer for a fact the catalog states: the
        // form offers 127.0.0.1:{the runtime's port} for {runtimeAddress}, taken from the
        // installed dependency's declared service. The declaration itself now suggests none,
        // so the field arrives filled only because the projection offered the address.
        var offered = new FakeDeclaredRuntimeAddressSource
        {
            Offer = new Dictionary<string, string>(StringComparer.Ordinal) { ["runtimeAddress"] = "127.0.0.1:9000" },
        };
        var form = Form([Value("runtimeAddress")], offered);
        form.Show(Php, [Php]);

        var value = Assert.Single(form.RequiredValues);

        Assert.Equal(("runtimeAddress", "127.0.0.1:9000", true), (value.Name, value.Text, value.HasDefault));
        Assert.True(form.AreValuesSupplied);

        // Offered against what is installed rather than an empty set.
        Assert.Contains(Php, offered.LastInstalled!);

        // Offered, not imposed: a developer may run the runtime somewhere this
        // application did not put it.
        value.Text = "127.0.0.1:9100";

        Assert.True(value.IsSupplied);
        Assert.True(form.AreValuesSupplied);
        Assert.Equal("127.0.0.1:9100", PackageSettingsForm.Supplied(form.RequiredValues)["runtimeAddress"]);
    }

    [Fact]
    public void The_runtime_address_field_is_empty_when_the_dependency_offers_nothing()
    {
        // CR-39, the other half: with nothing offered — the runtime not installed, or
        // declaring no service — the field stays empty rather than filled with a fabricated
        // address, and the CR-29b gate holds every operation closed until the developer
        // supplies one.
        var form = Form([Value("runtimeAddress")]);
        form.Show(Php, [Php]);

        var value = Assert.Single(form.RequiredValues);

        Assert.Equal((string.Empty, false, false), (value.Text, value.HasDefault, value.IsSupplied));
        Assert.False(form.AreValuesSupplied);
    }

    [Fact]
    public async Task An_installed_runtime_is_offered_to_choose()
    {
        var form = Form([Value("runtimeAddress")], runtimes: [new RuntimeAddress("PHP 8.5.9", "127.0.0.1:9005")]);
        form.Show(Php, []);
        await form.ShowingChoices;

        var field = Assert.Single(form.RequiredValues);
        var choice = Assert.Single(field.Choices);

        Assert.Same(field, choice.Field);
        Assert.Equal("127.0.0.1:9005", choice.Value);
    }

    [Fact]
    public async Task Undo_goes_back_to_what_is_in_use_and_not_to_the_suggestion()
    {
        var form = Form([Value("port", "8080")]);
        await ShowAsync(form, ("port", "9090"));
        Assert.False(form.HasChanges);
        var told = 0;
        form.Changed += (_, _) => told++;

        Assert.Single(form.RequiredValues).Text = "1";
        Assert.True(form.HasChanges);
        Assert.True(told > 0);

        form.Undo();
        Assert.Equal("9090", Assert.Single(form.RequiredValues).Text);
        Assert.False(form.HasChanges);
    }

    [Fact]
    public async Task A_port_somebody_has_is_warned_about_and_can_still_be_chosen()
    {
        _probe = new FakePortProbe { InUse = [9191, 9090], Listener = "somebody" };
        var form = Form([Value("port", "8080")]);
        await ShowAsync(form, ("port", "9090"));
        var field = Assert.Single(form.RequiredValues);

        // Its own port is in use by itself.
        Assert.False(field.HasWarning);

        field.Text = "9191";
        await form.CheckingPort;

        Assert.Contains("somebody", field.Warning, StringComparison.Ordinal);
        Assert.True(form.AreValuesUsable);

        field.Text = "9192";
        await form.CheckingPort;

        Assert.False(field.HasWarning);
    }

    [Fact]
    public async Task Off_and_on_again_is_no_change()
    {
        var form = Form([Value("extensions", "curl,gd")], modules: [Module("curl"), Module("gd"), Module("zip")]);
        await ShowAsync(form, ("extensions", "curl,gd,zip"));

        form.Modules[0].IsOn = false;
        form.Modules[1].IsOn = false;
        Assert.True(form.HasChanges);

        form.Modules[1].IsOn = true;
        form.Modules[0].IsOn = true;
        Assert.False(form.HasChanges);
    }

    [Fact]
    public async Task An_installation_from_before_the_switches_has_nothing_to_save()
    {
        var form = Form([Value("extensions", "curl,gd")], modules: [Module("curl"), Module("gd"), Module("zip")]);
        await ShowAsync(form, ("port", "9000"));

        Assert.Equal([true, true, false], form.Modules.Select(module => module.IsOn));
        Assert.False(form.HasChanges);
    }

    [Fact]
    public async Task One_the_user_turned_on_in_the_file_is_shown_on_and_cannot_be_switched()
    {
        var form = Form([Value("extensions", "curl,gd")], modules: [Module("redis", byUser: true)]);
        await ShowAsync(form, ("extensions", "curl"));

        var module = Assert.Single(form.Modules);
        Assert.True(module.IsOn);
        Assert.False(module.CanSwitch);
        Assert.NotEmpty(module.Note);
        Assert.False(form.HasChanges);
    }

    [Fact]
    public async Task Switches_that_are_read_late_are_not_put_into_another_package()
    {
        var gate = new TaskCompletionSource();
        var form = Form([Value("extensions", "curl")], modules: [Module("curl")]);
        Modules.Until = gate.Task;

        try
        {
            form.Show(Php, []);
            var reading = form.ShowModulesAsync(Record);

            // The user has chosen a Package with nothing installed meanwhile.
            form.Show(PackageId.TryCreate("node", out var node) ? node.Value : default, []);
            gate.SetResult();
            await reading;

            Assert.False(form.HasModules);
        }
        finally
        {
            Modules.Until = Task.CompletedTask;
        }
    }

    private static PackageModule Module(string name, bool byUser = false) => new() { Name = name, IsPresent = true, IsSetByUser = byUser };

    private sealed class Runtimes(IReadOnlyList<RuntimeAddress> found) : IRuntimeAddresses
    {
        public Task<IReadOnlyList<RuntimeAddress>> ForAsync(PackageId package, CancellationToken cancellationToken = default) => Task.FromResult(found);
    }

    private sealed class Modules(IReadOnlyList<PackageModule> modules) : IPackageModules
    {
        /// <summary>What reading waits for. xUnit runs the tests of one class one after another.</summary>
        public static Task Until { get; set; } = Task.CompletedTask;

        public async Task<PackageModules?> ReadAsync(InstallationRecord record, CancellationToken cancellationToken = default)
        {
            await Until;
            return modules.Count == 0 ? null : new PackageModules("extensions", modules);
        }
    }
}
