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
using Xunit;

namespace DigitalDashboard.Tests;

public sealed class UiSession : IDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(UiSession));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseHeadless(new());

    public Task Run(Func<Task> test) => _session.Dispatch(async () =>
    {
        await test();
        return true;
    }, default);

    public void Dispose() => _session.Dispose();
}

public class DashboardTests(UiSession ui) : IClassFixture<UiSession>
{
    private static AppSettings Settings => new()
    {
        WeatherLocations = new[] { "A", "B" }.Select(name =>
            new WeatherLocation { Name = name, Latitude = 51, Longitude = 0 }).ToList()
    };

    [Fact]
    public Task SchedulerRejectsOverlapAndRecoversAfterFailure() => ui.Run(async () =>
    {
        var network = new TestNetwork();
        var first = new TaskCompletionSource<bool>();
        int calls = 0;
        using var scheduler = new RefreshScheduler(network, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30),
            _ => ++calls == 1 ? first.Task : Task.FromResult(true));
        var pending = scheduler.RefreshCommand.ExecuteAsync(null);
        network.Restore();
        Assert.Equal(1, calls);
        Assert.False(scheduler.RefreshCommand.CanExecute(null));
        first.SetResult(false);
        await pending;
        Assert.Equal(TimeSpan.FromSeconds(30), scheduler.NextInterval);
        await scheduler.RefreshAsync(RefreshReason.Retry);
        Assert.Equal(TimeSpan.FromMinutes(10), scheduler.NextInterval);
        scheduler.Dispose();
        network.Restore();
        Assert.Equal(2, calls);
    });

    [Fact]
    public Task WeatherRetriesOnlyFailuresAndReconnectsAll() => ui.Run(async () =>
    {
        var data = new TestData { FailedLocation = "B" };
        var network = new TestNetwork();
        using var weather = new WeatherViewModel(data, Settings, network);
        data.FailedLocation = null;
        Assert.True(await weather.RefreshAsync(RefreshReason.Retry));
        Assert.Equal(["A", "B", "B"], data.Requests);
        network.Restore();
        Assert.Equal(["A", "B", "B", "A", "B"], data.Requests);
        weather.PreviousWeatherLocationCommand.Execute(null);
        Assert.Equal("B", weather.SelectedWeatherLocation?.Name);
    });

    [Fact]
    public Task OlderListCannotUndoPowerCommand() => ui.Run(async () =>
    {
        var devices = new TestDevices();
        using var vm = new SmartDevicesViewModel(devices, new TestNetwork());
        var light = Assert.Single(vm.OverviewLights);
        devices.PendingList = new();
        var pending = vm.RefreshDevicesCommand.ExecuteAsync(null);
        Assert.True(light.ToggleCommand.CanExecute(null));
        await light.ToggleCommand.ExecuteAsync(null);
        devices.PendingList.SetResult([new TestDevices().Device]);
        await pending;
        Assert.True(light.HasConfirmedPowerOn);
    });

    [Fact]
    public Task ChangingCapabilitiesRemovesLightButKeepsDevice() => ui.Run(async () =>
    {
        var devices = new TestDevices();
        using var vm = new SmartDevicesViewModel(devices, new TestNetwork());
        var light = Assert.Single(vm.OverviewLights);
        devices.Device.Capabilities = new() { Power = true };
        await vm.RefreshDevicesCommand.ExecuteAsync(null);
        Assert.Empty(vm.OverviewLights);
        Assert.Same(light, Assert.Single(vm.SmartDevices));
    });

    [Fact]
    public Task PresetUpdatesTargetWithoutAnotherWrite() => ui.Run(async () =>
    {
        var service = new TestDevices();
        using var device = new SmartDeviceViewModel(service.Device, service);
        await device.ApplyPresetCommand.ExecuteAsync("relax");
        Assert.Equal(30, device.Brightness);
        await Task.Delay(650);
        Assert.Equal(0, service.BrightnessWrites);
    });

    [Theory]
    [InlineData(800, 480)]
    [InlineData(1024, 600)]
    public Task DashboardSharesCardsAndNavigates(int width, int height) => ui.Run(async () =>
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
            T Find<T>() where T : Control => window.GetVisualDescendants().OfType<T>().Single();
            var overview = Find<OverviewView>();
            window.UpdateLayout();
            Assert.True(overview.IsVisible);
            Assert.Equal(width, window.ClientSize.Width);
            Assert.Equal(height, window.ClientSize.Height);
            Assert.True(Find<WeatherView>().Bounds.Width > 0);
            Assert.True(Find<CalendarView>().Bounds.Height > 0);
            Assert.Equal(Find<LightsView>().Bounds.Height, Find<NowPlayingView>().Bounds.Height);
            Assert.Same(dashboard.Spotify, Find<NowPlayingView>().DataContext);
            Assert.Same(dashboard.Devices, Find<LightsView>().DataContext);
            Assert.Contains(overview.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "12:34");
            var shortcut = Find<LightsView>().GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("skyControl"));
            Assert.NotNull(shortcut.Command);
            shortcut.Command.Execute(shortcut.CommandParameter);
            Assert.True(Find<PlugsView>().IsVisible);
            Assert.False(overview.IsVisible);
            var media = Find<NavigationView>().GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(b.CommandParameter, DashboardSection.Media));
            media.Command!.Execute(media.CommandParameter);
            Assert.Contains("active", media.Classes);
            Assert.True(Find<MediaView>().IsVisible);
            Assert.Same(dashboard.Spotify, Find<MediaView>().DataContext);
            window.UpdateLayout();
            var liked = Find<MediaView>().GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(b.CommandParameter, SpotifyCategory.LikedSongs));
            Assert.Same(dashboard.Spotify.Library.BrowseCommand, liked.Command);
            await dashboard.Spotify.Library.BrowseCommand.ExecuteAsync(liked.CommandParameter);
            window.UpdateLayout();
            Assert.True(Find<MediaView>().GetVisualDescendants().OfType<ListBox>().Single().IsEffectivelyVisible);
            Assert.Single(dashboard.Spotify.Library.LibraryItems);
            dashboard.NavigateCommand.Execute(DashboardSection.Fitness);
            Assert.True(Find<FitnessView>().IsVisible);
            dashboard.NavigateCommand.Execute(DashboardSection.Security);
            Assert.True(dashboard.IsPlaceholder);
            dashboard.NavigateCommand.Execute(DashboardSection.Overview);
            Assert.True(overview.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });
}
