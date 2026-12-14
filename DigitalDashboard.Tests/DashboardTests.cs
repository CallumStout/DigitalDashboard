using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using DigitalDashboard.Configuration;
using DigitalDashboard.Models;
using DigitalDashboard.Services;
using DigitalDashboard.ViewModels;
using DigitalDashboard.Views;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace DigitalDashboard.Tests;

[TestFixture]
[NonParallelizable]
public class DashboardTests
{
    private HeadlessUnitTestSession _session = null!;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseHeadless(new());

    [OneTimeSetUp]
    public void StartSession() => _session = HeadlessUnitTestSession.StartNew(typeof(DashboardTests));

    [OneTimeTearDown]
    public void StopSession() => _session.Dispose();

    private Task RunOnUiThread(Func<Task> test) => _session.Dispatch(async () =>
    {
        await test();
        return true;
    }, default);

    private static AppSettings Settings => new()
    {
        WeatherLocations = new[] { "A", "B" }.Select(name =>
            new WeatherLocation { Name = name, Latitude = 51, Longitude = 0 }).ToList()
    };

    [Test]
    public Task SchedulerRejectsOverlap() => RunOnUiThread(async () =>
    {
        // Arrange
        var network = new TestNetwork();
        var first = new TaskCompletionSource<bool>();
        int calls = 0;
        using var scheduler = new RefreshScheduler(network, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30),
            _ => ++calls == 1 ? first.Task : Task.FromResult(true));
        Task pending = scheduler.RefreshCommand.ExecuteAsync(null);

        // Act
        network.Restore();
        bool canRefresh = scheduler.RefreshCommand.CanExecute(null);
        first.SetResult(true);
        await pending;

        // Assert
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(canRefresh, Is.False);
    });

    [Test]
    public Task SchedulerRestoresNormalIntervalAfterSuccessfulRetry() => RunOnUiThread(async () =>
    {
        // Arrange
        using var scheduler = new RefreshScheduler(new TestNetwork(), TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30),
            reason => Task.FromResult(reason == RefreshReason.Retry));

        // Act
        await scheduler.RefreshCommand.ExecuteAsync(null);
        TimeSpan afterFailure = scheduler.NextInterval;
        await scheduler.RefreshAsync(RefreshReason.Retry);

        // Assert
        Assert.That(afterFailure, Is.EqualTo(TimeSpan.FromSeconds(30)));
        Assert.That(scheduler.NextInterval, Is.EqualTo(TimeSpan.FromMinutes(10)));
    });

    [Test]
    public Task DisposedSchedulerIgnoresReconnect() => RunOnUiThread(() =>
    {
        // Arrange
        var network = new TestNetwork();
        int calls = 0;
        var scheduler = new RefreshScheduler(network, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30),
            _ =>
            {
                calls++;
                return Task.FromResult(true);
            });
        scheduler.Dispose();

        // Act
        network.Restore();

        // Assert
        Assert.That(calls, Is.Zero);
        return Task.CompletedTask;
    });

    [TestCase("A")]
    [TestCase("B")]
    public Task WeatherRetriesOnlyFailedLocation(string failed) => RunOnUiThread(async () =>
    {
        // Arrange
        var data = new TestData { FailedLocation = failed };
        using var weather = new WeatherViewModel(data, Settings, new TestNetwork());
        data.FailedLocation = null;

        // Act
        bool success = await weather.RefreshAsync(RefreshReason.Retry);

        // Assert
        Assert.That(success, Is.True);
        Assert.That(data.Requests, Is.EqualTo(new[] { "A", "B", failed }));
    });

    [Test]
    public Task ReconnectRefreshesAllWeatherLocations() => RunOnUiThread(() =>
    {
        // Arrange
        var data = new TestData { FailedLocation = "B" };
        var network = new TestNetwork();
        using var weather = new WeatherViewModel(data, Settings, network);
        data.FailedLocation = null;
        data.Requests.Clear();

        // Act
        network.Restore();

        // Assert
        Assert.That(data.Requests, Is.EqualTo(new[] { "A", "B" }));
        return Task.CompletedTask;
    });

    [Test]
    public Task PreviousLocationWrapsToLastLocation() => RunOnUiThread(() =>
    {
        // Arrange
        using var weather = new WeatherViewModel(new TestData(), Settings, new TestNetwork());

        // Act
        weather.PreviousWeatherLocationCommand.Execute(null);

        // Assert
        Assert.That(weather.SelectedWeatherLocation?.Name, Is.EqualTo("B"));
        return Task.CompletedTask;
    });

    [Test]
    public Task OlderListCannotUndoPowerCommand() => RunOnUiThread(async () =>
    {
        // Arrange
        var devices = new TestDevices();
        using var vm = new SmartDevicesViewModel(devices, new TestNetwork());
        var light = vm.OverviewLights.Single();
        devices.PendingList = new();
        Task pending = vm.RefreshDevicesCommand.ExecuteAsync(null);

        // Act
        bool canToggle = light.ToggleCommand.CanExecute(null);
        await light.ToggleCommand.ExecuteAsync(null);
        devices.PendingList.SetResult([new TestDevices().Device]);
        await pending;

        // Assert
        Assert.That(canToggle, Is.True);
        Assert.That(light.HasConfirmedPowerOn, Is.True);
    });

    [Test]
    public Task ChangingCapabilitiesRemovesLightButKeepsDevice() => RunOnUiThread(async () =>
    {
        // Arrange
        var devices = new TestDevices();
        using var vm = new SmartDevicesViewModel(devices, new TestNetwork());
        var light = vm.OverviewLights.Single();
        devices.Device.Capabilities = new() { Power = true };

        // Act
        await vm.RefreshDevicesCommand.ExecuteAsync(null);

        // Assert
        Assert.That(vm.OverviewLights, Is.Empty);
        Assert.That(vm.SmartDevices.Single(), Is.SameAs(light));
    });

    [TestCase("relax", 30)]
    [TestCase("bright", 100)]
    public Task PresetUpdatesTargetWithoutAnotherWrite(string preset, int brightness) => RunOnUiThread(async () =>
    {
        // Arrange
        var service = new TestDevices();
        using var device = new SmartDeviceViewModel(service.Device, service);

        // Act
        await device.ApplyPresetCommand.ExecuteAsync(preset);
        await Task.Delay(650); // Allow the 500 ms brightness debounce to fire.

        // Assert
        Assert.That(device.Brightness, Is.EqualTo(brightness));
        Assert.That(service.BrightnessWrites, Is.Zero);
    });

    private Task WithDashboard(int width, int height, Func<MainWindow, DashboardViewModel, Task> test) =>
        RunOnUiThread(async () =>
        {
            var data = new TestData();
            using var services = new ServiceCollection().AddDashboardServices(Settings).AddDashboardViewModels()
                .AddSingleton<INetworkMonitor>(new TestNetwork()).AddSingleton<IClockService>(new TestClock())
                .AddSingleton<IWeatherService>(data).AddSingleton<ICalendarService>(data).AddSingleton<IGarminService>(data)
                .AddSingleton<ISmartDeviceService>(new TestDevices()).AddSingleton<ISpotifyService>(new TestSpotify())
                .BuildServiceProvider();
            var dashboard = services.GetRequiredService<DashboardViewModel>();
            var window = new MainWindow { DataContext = dashboard };
            window.ApplyPreviewArguments([$"--preview={width}x{height}"]);
            window.Show();
            try
            {
                window.UpdateLayout();
                await test(window, dashboard);
            }
            finally
            {
                window.Close();
            }
        });

    private static T Find<T>(Control parent) where T : Control => parent.GetVisualDescendants().OfType<T>().Single();

    [TestCase(800, 480)]
    [TestCase(1024, 600)]
    public Task OverviewShowsSharedCards(int width, int height) => WithDashboard(width, height, (window, dashboard) =>
    {
        // Arrange
        var overview = Find<OverviewView>(window);

        // Act
        var lights = Find<LightsView>(overview);
        var player = Find<NowPlayingView>(overview);

        // Assert
        Assert.That(overview.IsVisible, Is.True);
        Assert.That(window.ClientSize, Is.EqualTo(new Size(width, height)));
        Assert.That(Find<WeatherView>(overview).Bounds.Width, Is.Positive);
        Assert.That(Find<CalendarView>(overview).Bounds.Height, Is.Positive);
        Assert.That(lights.Bounds.Height, Is.EqualTo(player.Bounds.Height));
        Assert.That(player.DataContext, Is.SameAs(dashboard.Spotify));
        Assert.That(lights.DataContext, Is.SameAs(dashboard.Devices));
        Assert.That(overview.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text), Does.Contain("12:34"));
        return Task.CompletedTask;
    });

    [TestCase(800, 480)]
    [TestCase(1024, 600)]
    public Task LightsShortcutOpensPlugs(int width, int height) => WithDashboard(width, height, (window, _) =>
    {
        // Arrange
        var shortcut = Find<LightsView>(window).GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("skyControl"));

        // Act
        shortcut.Command?.Execute(shortcut.CommandParameter);

        // Assert
        Assert.That(shortcut.Command, Is.Not.Null);
        Assert.That(Find<PlugsView>(window).IsVisible, Is.True);
        Assert.That(Find<OverviewView>(window).IsVisible, Is.False);
        return Task.CompletedTask;
    });

    [TestCase(800, 480)]
    [TestCase(1024, 600)]
    public Task MediaOpensSharedLibrary(int width, int height) => WithDashboard(width, height, async (window, dashboard) =>
    {
        // Arrange
        var media = Find<NavigationView>(window).GetVisualDescendants().OfType<Button>()
            .Single(b => Equals(b.CommandParameter, DashboardSection.Media));
        var view = Find<MediaView>(window);

        // Act
        media.Command!.Execute(media.CommandParameter);
        window.UpdateLayout();
        var liked = view.GetVisualDescendants().OfType<Button>()
            .Single(b => Equals(b.CommandParameter, SpotifyCategory.LikedSongs));
        await dashboard.Spotify.Library.BrowseCommand.ExecuteAsync(liked.CommandParameter);
        window.UpdateLayout();

        // Assert
        Assert.That(media.Classes, Does.Contain("active"));
        Assert.That(view.IsVisible, Is.True);
        Assert.That(view.DataContext, Is.SameAs(dashboard.Spotify));
        Assert.That(liked.Command, Is.SameAs(dashboard.Spotify.Library.BrowseCommand));
        Assert.That(Find<ListBox>(view).IsEffectivelyVisible, Is.True);
        Assert.That(dashboard.Spotify.Library.LibraryItems, Has.Count.EqualTo(1));
    });

    [TestCase(DashboardSection.Fitness, DashboardSection.Overview)]
    [TestCase(DashboardSection.Security, DashboardSection.Fitness)]
    [TestCase(DashboardSection.Overview, DashboardSection.Security)]
    [TestCase(DashboardSection.Security, DashboardSection.Climate)]
    public Task NavigationShowsSelectedSection(DashboardSection from, DashboardSection to) =>
        WithDashboard(800, 480, (window, dashboard) =>
        {
            // Arrange
            dashboard.NavigateCommand.Execute(from);

            // Act
            dashboard.NavigateCommand.Execute(to);

            // Assert
            Assert.That(Find<OverviewView>(window).IsVisible, Is.EqualTo(to == DashboardSection.Overview));
            Assert.That(Find<FitnessView>(window).IsVisible, Is.EqualTo(to == DashboardSection.Fitness));
            Assert.That(dashboard.IsPlaceholder, Is.EqualTo(to is DashboardSection.Security or DashboardSection.Climate));
            return Task.CompletedTask;
        });
}
