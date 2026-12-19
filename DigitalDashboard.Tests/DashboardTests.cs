using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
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

    [Test]
    public Task NightModeFollowsLocalTimeAcrossMidnight() => RunOnUiThread(() =>
    {
        // Arrange
        var start = new DateTime(2026, 12, 14, 23, 0, 0);
        var end = new DateTime(2026, 12, 15, 7, 0, 0);
        var clock = new TestClock { Now = start.AddSeconds(-1) };

        // Act
        using var viewModel = new ClockViewModel(clock);
        bool beforeStart = viewModel.IsNightMode;

        clock.Now = start;
        viewModel.UpdateClock();
        bool atStart = viewModel.IsNightMode;

        clock.Now = end.AddSeconds(-1);
        viewModel.UpdateClock();
        bool beforeEnd = viewModel.IsNightMode;
        using var restarted = new ClockViewModel(clock);
        bool afterRestart = restarted.IsNightMode;

        clock.Now = end;
        viewModel.UpdateClock();
        bool atEnd = viewModel.IsNightMode;

        // Assert
        Assert.That(beforeStart, Is.False);
        Assert.That(atStart, Is.True);
        Assert.That(beforeEnd, Is.True);
        Assert.That(afterRestart, Is.True);
        Assert.That(atEnd, Is.False);

        return Task.CompletedTask;
    });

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

    [TestCase(0)]
    [TestCase(1)]
    public Task HighlightedWeatherDotFitsAtEitherEdge(int index) =>
        WithDashboard(800, 480, (window, dashboard) =>
        {
            // Arrange
            ItemsControl row = Find<WeatherView>(window).LocationDots;

            // Act
            if (index == 1)
            {
                dashboard.Weather.NextWeatherLocationCommand.Execute(null);
            }

            window.UpdateLayout();
            Ellipse[] dots = row.GetVisualDescendants().OfType<Ellipse>().ToArray();
            Ellipse selected = dots[index];
            Point origin = selected.TranslatePoint(default, row)!.Value;
            Point corner = selected.TranslatePoint(new Point(selected.Bounds.Width, selected.Bounds.Height), row)!.Value;

            // Assert
            Assert.That(selected.Classes.Contains("active"), Is.True);
            Assert.That(selected.Bounds.Width, Is.GreaterThan(dots[1 - index].Bounds.Width));
            Assert.That(origin.X, Is.GreaterThanOrEqualTo(0));
            Assert.That(origin.Y, Is.GreaterThanOrEqualTo(0));
            Assert.That(corner.X, Is.LessThanOrEqualTo(row.Bounds.Width));
            Assert.That(corner.Y, Is.LessThanOrEqualTo(row.Bounds.Height));
            return Task.CompletedTask;
        });

    [TestCase(-90, 5, "B", "B")]
    [TestCase(90, -5, "C", "C")]
    [TestCase(20, 0, "A", "C")]
    [TestCase(0, 0, "A", null)]
    [TestCase(10, -35, "A", null, true)]
    public Task WeatherCardRespondsToHorizontalSwipes(int x, int y, string expectedLocation,
        string? expectedPreview, bool scrolls = false) => RunOnUiThread(async () =>
    {
        // Arrange
        AppSettings settings = Settings;
        settings.WeatherLocations.Add(new WeatherLocation { Name = "C", Latitude = 52, Longitude = 0 });
        using var weather = new WeatherViewModel(new TestData(), settings, new TestNetwork());
        var card = new WeatherView { DataContext = weather };
        var window = new Window { Content = card, Width = 400, Height = 90 };
        window.Show();

        try
        {
            window.UpdateLayout();
            Point start = Centre(window, card);
            Point end = start + new Vector(x, y);
            var current = (TranslateTransform)card.WeatherScroller.RenderTransform!;
            var preview = (TranslateTransform)card.PreviewScroller.RenderTransform!;
            bool horizontal = expectedPreview is not null;

            // Act
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);

            if (horizontal)
            {
                window.MouseMove(start - new Vector(x, 0), RawInputModifiers.LeftMouseButton);
            }

            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.UpdateLayout();
            double dragOffset = current.X;
            double previewOffset = preview.X;
            string? previewName = (card.PreviewLocation.Content as WeatherLocationViewModel)?.Name;
            window.MouseUp(end, MouseButton.Left);
            double releaseOffset = current.X;

            if (horizontal)
            {
                await Task.Delay(300); // Allow the 200 ms slide to finish.
            }

            // Assert
            Assert.That(previewName, Is.EqualTo(expectedPreview));
            Assert.That(dragOffset, Is.EqualTo(horizontal ? x : 0));

            if (horizontal)
            {
                Assert.That(previewOffset, Is.EqualTo(x - Math.Sign(x) * card.WeatherScroller.Bounds.Width));
                Assert.That(releaseOffset, Is.EqualTo(expectedLocation == "A" ? dragOffset : previewOffset));
            }

            Assert.That(current.X, Is.Zero);
            Assert.That(card.PreviewScroller.IsVisible, Is.False);
            Assert.That(weather.SelectedWeatherLocation?.Name, Is.EqualTo(expectedLocation));
            Assert.That(card.WeatherScroller.Offset.Y > 0, Is.EqualTo(scrolls));
        }
        finally
        {
            window.Close();
        }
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

    [TestCase(SpotifyCategory.Search)]
    [TestCase(SpotifyCategory.LikedSongs)]
    [TestCase(SpotifyCategory.TopTracks)]
    [TestCase(SpotifyCategory.Recent)]
    [TestCase(SpotifyCategory.Playlists)]
    public Task SelectionStartsPlaybackWithoutFetchingAnotherPage(SpotifyCategory category)
    {
        // Arrange
        bool playlist = category == SpotifyCategory.Playlists;
        var selection = new SpotifyLibraryItem("Selection", "Artist", playlist ? "spotify:playlist:2" : "spotify:track:2", playlist);
        var next = new SpotifyLibraryItem("Next", "Artist", "spotify:track:3");
        var service = new TestSpotify
        {
            FirstPage = new SpotifyLibraryPage([selection, next], 2)
        };

        return WithDashboard(1024, 600, async (_, dashboard) =>
        {
            SpotifyLibraryViewModel library = dashboard.Spotify.Library;

            await library.BrowseCommand.ExecuteAsync(category);

            if (category == SpotifyCategory.Search)
            {
                library.SearchQuery = "Selection";

                await library.SearchCommand.ExecuteAsync(null);
            }

            // Act
            await dashboard.Spotify.PlayItemCommand.ExecuteAsync(library.LibraryItems.First().Item);

            // Assert
            Assert.That(service.LibraryRequests, Is.EqualTo(1));
            Assert.That(service.PlayedItem, Is.EqualTo(selection));
            Assert.That(service.PlayedTracks, Is.EqualTo(playlist ? null : new[] { selection.Uri, next.Uri }));
        }, service);
    }

    [Test]
    public Task SongSelectionBypassesPendingPollAndIgnoresItsResult()
    {
        // Arrange
        var service = new TestSpotify();
        var pending = new TaskCompletionSource<SpotifyAPI.Web.CurrentlyPlayingContext?>();
        var song = new SpotifyLibraryItem("New song", "Artist", "spotify:track:new");

        return WithDashboard(1024, 600, async (_, dashboard) =>
        {
            SpotifyViewModel player = dashboard.Spotify;
            service.PendingPlayback = pending.Task;
            Task poll = player.RefreshCommand.ExecuteAsync(null);
            service.PendingPlayback = null;

            // Act
            Task selection = player.PlayItemCommand.ExecuteAsync(song);
            bool startedBeforePollCompleted = service.PlayedTracks != null;
            pending.SetResult(null);

            await Task.WhenAll(poll, selection);

            // Assert
            Assert.That(startedBeforePollCompleted, Is.True);
            Assert.That(player.TrackName, Is.EqualTo(song.Name));
            Assert.That(player.IsPlaying, Is.True);
        }, service);
    }

    [Test]
    public Task SongSelectionRechecksPlaybackWhenSpotifyStillReportsThePreviousSong()
    {
        // Arrange
        var service = new TestSpotify();
        var song = new SpotifyLibraryItem("New song", "Artist", "spotify:track:new");
        var previous = new SpotifyAPI.Web.CurrentlyPlayingContext
        {
            Item = new SpotifyAPI.Web.FullTrack { Name = "Previous song", Uri = "spotify:track:old" },
            IsPlaying = true
        };

        return WithDashboard(1024, 600, async (_, dashboard) =>
        {
            SpotifyViewModel player = dashboard.Spotify;
            var updated = new TaskCompletionSource();
            player.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(player.TrackName) && player.TrackName == song.Name)
                {
                    updated.TrySetResult();
                }
            };
            service.PendingPlayback = Task.FromResult<SpotifyAPI.Web.CurrentlyPlayingContext?>(previous);

            // Act
            await player.PlayItemCommand.ExecuteAsync(song);

            service.PendingPlayback = null;

            await updated.Task.WaitAsync(TimeSpan.FromSeconds(2));

            // Assert
            Assert.That(player.TrackName, Is.EqualTo(song.Name));
        }, service);
    }

    [Test]
    public Task DevicePickerOnlyEnablesAvailableInactiveDevices() =>
        WithSpotifyPlayer((window, player, _) =>
        {
            // Arrange
            Button volumeUp = MediaButton(window, player.VolumeUpCommand);

            // Act
            Tap(window, MediaButton(window, player.OpenDevicePickerCommand));

            // Assert
            Assert.That(volumeUp.IsEffectivelyEnabled, Is.False);
            Assert.That(player.IsDevicePickerOpen, Is.True);
            Assert.That(player.Devices.First().IsActive, Is.True);
            Assert.That(player.Devices.Single(device => device.CanSelect).Name, Is.EqualTo("Speaker"));
            Assert.That(SelectableDevice(window).Bounds.Height, Is.GreaterThanOrEqualTo(48));
        });

    [TestCase(true)]
    [TestCase(false)]
    public Task DeviceTransferPreservesPlaybackState(bool playing) =>
        WithSpotifyPlayer((window, player, _) =>
        {
            // Arrange
            Tap(window, MediaButton(window, player.OpenDevicePickerCommand));

            // Act
            Tap(window, SelectableDevice(window));

            // Assert
            Assert.That(player.IsDevicePickerOpen, Is.False);
            Assert.That(player.DeviceLabel, Does.EndWith("Speaker"));
            Assert.That(player.IsPlaying, Is.EqualTo(playing));
        }, playing);

    [Test]
    public Task VolumeUpStopsAtMaximumOnNewDevice() =>
        WithSpotifyPlayer((window, player, service) =>
        {
            // Arrange
            Tap(window, MediaButton(window, player.OpenDevicePickerCommand));
            Tap(window, SelectableDevice(window));

            // Act
            Tap(window, MediaButton(window, player.VolumeUpCommand));

            // Assert
            Assert.That(service.Playback!.Device.Name, Is.EqualTo("Speaker"));
            Assert.That(service.Playback.Device.VolumePercent, Is.EqualTo(100));
            Assert.That(player.VolumeLabel, Is.EqualTo("100%"));
        });

    [Test]
    public Task UnavailableDeviceKeepsPickerOpenAndCurrentDeviceSelected() =>
        WithSpotifyPlayer((window, player, service) =>
        {
            // Arrange
            Tap(window, MediaButton(window, player.OpenDevicePickerCommand));
            service.Devices.RemoveAll(device => !device.IsActive);

            // Act
            Tap(window, SelectableDevice(window));

            // Assert
            Assert.That(player.IsDevicePickerOpen, Is.True);
            Assert.That(player.DeviceStatus, Does.Contain("Could not switch"));
            Assert.That(player.DeviceLabel, Does.EndWith("Phone"));
        });

    [Test]
    public Task RefreshClearsDevicesThatAreNoLongerAvailable() =>
        WithSpotifyPlayer((window, player, service) =>
        {
            // Arrange
            Tap(window, MediaButton(window, player.OpenDevicePickerCommand));
            service.Devices.Clear();

            // Act
            Tap(window, MediaButton(window, player.RefreshDevicesCommand));

            // Assert
            Assert.That(player.Devices, Is.Empty);
            Assert.That(player.DeviceStatus, Does.Contain("No devices"));
        });

    [TestCase(800, 480)]
    [TestCase(1024, 600)]
    public Task TouchKeyboardSubmitsSongAndReopensForEditing(int width, int height) =>
        WithDashboard(width, height, async (window, dashboard) =>
        {
            // Arrange
            dashboard.NavigateCommand.Execute(DashboardSection.Media);
            window.UpdateLayout();
            var media = Find<MediaView>(window);
            var keyboard = Find<SearchKeyboard>(media);
            var input = Find<TextBox>(media);
            var tile = media.GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(b.CommandParameter, SpotifyCategory.Search));
            var submit = media.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Search"));
            void Press(string label) => Tap(window, keyboard.GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, label)));

            // Act
            Tap(window, tile);

            await Task.Yield();

            bool opened = keyboard.IsEffectivelyVisible && input.IsFocused;
            bool touchSized = keyboard.GetVisualDescendants().OfType<Button>()
                .All(b => b.Bounds.Width >= 48 && b.Bounds.Height >= 48);
            Press("Shift");
            Press("U");
            Press("Space");
            Press("123");
            Press("3");
            Press("Backspace");
            Press("2");
            Tap(window, submit);
            bool resultsShown = !keyboard.IsEffectivelyVisible && Find<ListBox>(media).IsEffectivelyVisible;
            Tap(window, input);
            bool reopened = keyboard.IsEffectivelyVisible;
            Press("Clear");
            Press("Hide");

            // Assert
            Assert.That(opened, Is.True);
            Assert.That(touchSized, Is.True);
            Assert.That(resultsShown, Is.True);
            Assert.That(dashboard.Spotify.Library.LibraryItems.Single().Name, Is.EqualTo("U 2"));
            Assert.That(reopened, Is.True);
            Assert.That(input.Text, Is.Null.Or.Empty);
            Assert.That(keyboard.IsEffectivelyVisible, Is.False);
        });

    [TestCase(800, 480, SpotifyCategory.Search)]
    [TestCase(1024, 600, SpotifyCategory.Search)]
    [TestCase(1024, 600, SpotifyCategory.LikedSongs)]
    [TestCase(1024, 600, SpotifyCategory.Playlists)]
    [TestCase(1024, 600, SpotifyCategory.TopTracks)]
    [TestCase(1024, 600, SpotifyCategory.Recent)]
    public Task LibraryResultsScrollWithoutVisibleBar(int width, int height, SpotifyCategory category) =>
        WithDashboard(width, height, async (window, dashboard) =>
        {
            // Arrange
            dashboard.NavigateCommand.Execute(DashboardSection.Media);
            SpotifyLibraryViewModel library = dashboard.Spotify.Library;

            await library.BrowseCommand.ExecuteAsync(category);

            if (category == SpotifyCategory.Search)
            {
                library.SearchQuery = "Song";
                await library.SearchCommand.ExecuteAsync(null);
            }
            for (int i = 1; i <= 10; i++)
            {
                library.LibraryItems.Add(new SpotifyLibraryItemViewModel(new SpotifyLibraryItem($"Song {i}", "Artist", $"spotify:track:{i}")));
            }

            window.UpdateLayout();
            ScrollViewer scroller = Find<ScrollViewer>(Find<ListBox>(Find<MediaView>(window)));
            Point centre = Centre(window, scroller);

            // Act
            window.MouseMove(centre);
            window.MouseDown(centre, MouseButton.Left);
            Point end = centre - new Vector(0, 48);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.UpdateLayout();

            // Assert
            Assert.That(scroller.VerticalScrollBarVisibility, Is.EqualTo(Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden));
            Assert.That(scroller.IsScrollInertiaEnabled, Is.True);
            Assert.That(scroller.Offset.Y, Is.Positive);
        });

    [TestCase(800, 480)]
    [TestCase(1024, 600)]
    public Task RecentActivitiesScrollWithoutVisibleBar(int width, int height) =>
        WithDashboard(width, height, (window, dashboard) =>
        {
            // Arrange
            dashboard.NavigateCommand.Execute(DashboardSection.Fitness);
            dashboard.Fitness.RecentActivities = Enumerable.Range(1, 20)
                .Select(n => new FitnessActivity($"Run {n}", "1 Dec", "5 km", "25:00")).ToArray();
            window.UpdateLayout();
            var scroller = Find<FitnessView>(window).GetVisualDescendants().OfType<ScrollViewer>()
                .Single(s => s.Name == "ActivitiesScroller");
            Point centre = Centre(window, scroller);

            // Act
            window.MouseMove(centre);
            window.MouseWheel(centre, new Vector(0, -1));
            window.UpdateLayout();
            double afterWheel = scroller.Offset.Y;
            window.MouseDown(centre, MouseButton.Left);
            Point end = centre - new Vector(0, 24);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);

            // Assert
            Assert.That(scroller.VerticalScrollBarVisibility, Is.EqualTo(Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden));
            Assert.That(scroller.IsScrollInertiaEnabled, Is.True);
            Assert.That(afterWheel, Is.Positive);
            Assert.That(scroller.Offset.Y, Is.GreaterThan(afterWheel));
            return Task.CompletedTask;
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

    private Task WithDashboard(int width, int height, Func<MainWindow, DashboardViewModel, Task> test,
        TestSpotify? spotify = null) =>
        RunOnUiThread(async () =>
        {
            var data = new TestData();
            using var services = new ServiceCollection().AddDashboardServices(Settings).AddDashboardViewModels()
                .AddSingleton<INetworkMonitor>(new TestNetwork()).AddSingleton<IClockService>(new TestClock())
                .AddSingleton<IWeatherService>(data).AddSingleton<ICalendarService>(data).AddSingleton<IGarminService>(data)
                .AddSingleton<ISmartDeviceService>(new TestDevices()).AddSingleton<ISpotifyService>(spotify ?? new TestSpotify())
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

    private Task WithSpotifyPlayer(Action<MainWindow, SpotifyViewModel, TestSpotify> test, bool playing = true)
    {
        var service = new TestSpotify();
        var phone = new SpotifyAPI.Web.Device
        {
            Id = "1",
            Name = "Phone",
            Type = "Smartphone",
            IsActive = true
        };
        var speaker = new SpotifyAPI.Web.Device
        {
            Id = "2",
            Name = "Speaker",
            Type = "Speaker",
            SupportsVolume = true,
            VolumePercent = 98
        };
        service.Devices.AddRange([speaker, phone]);
        service.Devices.Add(new() { Name = "Missing ID" });
        service.Devices.Add(new()
        {
            Id = "3",
            IsRestricted = true
        });
        service.Playback = new()
        {
            Device = phone,
            IsPlaying = playing,
            Item = new SpotifyAPI.Web.FullTrack { Name = "Test track" }
        };

        return WithDashboard(1024, 600, async (window, dashboard) =>
        {
            dashboard.NavigateCommand.Execute(DashboardSection.Media);
            SpotifyViewModel player = dashboard.Spotify;
            await player.RefreshCommand.ExecuteAsync(null);
            window.UpdateLayout();
            test(window, player, service);
        }, service);
    }

    private static Button MediaButton(Window window, object command)
    {
        return Find<MediaView>(window).GetVisualDescendants().OfType<Button>()
            .Single(button => button.Command == command);
    }

    private static Button SelectableDevice(Window window)
    {
        return Find<MediaView>(window).GetVisualDescendants().OfType<Button>()
            .Single(button => button.CommandParameter is SpotifyDeviceViewModel { CanSelect: true });
    }

    private static Point Centre(Window window, Control target) =>
        target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;

    private static void Tap(Window window, Control target)
    {
        Point point = Centre(window, target);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }
}
