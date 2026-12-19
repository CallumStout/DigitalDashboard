using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using DigitalDashboard.ViewModels;

namespace DigitalDashboard.Views;

public partial class WeatherView : UserControl
{
    private const double DirectionThreshold = 12;
    private const double SwipeThreshold = 48;
    private readonly TranslateTransform _current = new();
    private readonly TranslateTransform _preview = new();
    private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _elapsed = new();
    private double _releaseOffset;
    private IPointer? _pointer;
    private Point _start;

    public WeatherView()
    {
        InitializeComponent();
        WeatherScroller.EnableMouseDragScrolling();
        WeatherScroller.RenderTransform = _current;
        PreviewScroller.RenderTransform = _preview;
        _animation.Tick += AnimateSlide;
        AddHandler(PointerPressedEvent, BeginSwipe, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, TrackSwipe, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, EndSwipe, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer == _pointer)
            {
                ResetSlide();
            }
        };
        DetachedFromVisualTree += (_, _) => ResetSlide();
    }

    private void BeginSwipe(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is WeatherViewModel { HasMultipleWeatherLocations: true }
            && e.Pointer.IsPrimary
            && (e.Pointer.Type == PointerType.Touch || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed))
        {
            ResetSlide();
            _pointer = e.Pointer;
            _start = e.GetPosition(this);
        }
    }

    private void TrackSwipe(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _pointer)
        {
            return;
        }

        Vector delta = e.GetPosition(this) - _start;

        if (e.Pointer.Captured != this)
        {
            if (Math.Abs(delta.Y) >= DirectionThreshold && Math.Abs(delta.Y) >= Math.Abs(delta.X))
            {
                _pointer = null;
                return;
            }

            if (Math.Abs(delta.X) < DirectionThreshold)
            {
                return;
            }

            e.Pointer.Capture(this);
        }

        ShowSlide(delta.X);
        e.Handled = true;
    }

    private void EndSwipe(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _pointer)
        {
            return;
        }

        _pointer = null;
        Vector delta = e.GetPosition(this) - _start;

        if (e.Pointer.Captured == this)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        double width = WeatherScroller.Bounds.Width;
        double offset = Math.Clamp(delta.X, -width, width);

        if (Math.Abs(delta.X) >= SwipeThreshold && Math.Abs(delta.X) > Math.Abs(delta.Y)
            && DataContext is WeatherViewModel weather)
        {
            var command = delta.X < 0 ? weather.NextWeatherLocationCommand : weather.PreviousWeatherLocationCommand;
            command.Execute(null);
            PreviewScroller.Offset = WeatherScroller.Offset;
            WeatherScroller.Offset = default;
            offset -= Math.Sign(delta.X) * width;
        }
        else if (!PreviewScroller.IsVisible)
        {
            return;
        }

        _releaseOffset = offset;
        ShowSlide(offset);
        _elapsed.Restart();
        _animation.Start();
    }

    private void ShowSlide(double offset)
    {
        double width = WeatherScroller.Bounds.Width;
        _current.X = Math.Clamp(offset, -width, width);
        int direction = -Math.Sign(offset);
        _preview.X = _current.X + direction * width;
        PreviewScroller.IsVisible = direction != 0;

        if (direction != 0 && DataContext is WeatherViewModel weather)
        {
            PreviewLocation.Content = weather.GetAdjacentLocation(direction);
        }
    }

    private void AnimateSlide(object? sender, EventArgs e)
    {
        double remaining = 1 - _elapsed.Elapsed.TotalMilliseconds / 200;

        if (remaining <= 0)
        {
            ResetSlide();
            return;
        }

        ShowSlide(_releaseOffset * remaining * remaining * remaining);
    }

    private void ResetSlide()
    {
        _pointer = null;
        _animation.Stop();
        _elapsed.Reset();
        _current.X = 0;
        PreviewScroller.IsVisible = false;
        PreviewLocation.Content = null;
        PreviewScroller.Offset = default;
    }
}
