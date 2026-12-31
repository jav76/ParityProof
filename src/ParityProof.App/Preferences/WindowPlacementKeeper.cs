using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace ParityProof.App.Preferences;

/// <summary>
/// Restores the placement of a window and follows its changes. Create it before the window is shown.
/// </summary>
internal sealed class WindowPlacementKeeper : IDisposable
{
    private const double TITLE_BAR_HEIGHT = 32;
    private const double MIN_VISIBLE_TITLE_BAR_WIDTH = 100;

    private readonly Window _window;
    private WindowPlacement _current;

    // Some systems, such as Wayland, never tell an app where its window is.
    private bool _isPositionKnown;

    public WindowPlacementKeeper(Window window)
    {
        _window = window;
        Default = new WindowPlacement(
            window.ClientSize.Width,
            window.ClientSize.Height,
            X: null,
            Y: null,
            IsMaximized: false);
        _current = Default;
        _window.PositionChanged += OnPositionChanged;
        _window.Resized += OnResized;
        _window.PropertyChanged += OnPropertyChanged;
        _window.Closing += OnClosing;
    }

    public event EventHandler? Changed;

    /// <summary>
    /// What the system chose for the window. It has no position, so the window stays where it is when this is restored.
    /// </summary>
    public WindowPlacement Default { get; }

    public WindowPlacement Current
    {
        get
        {
            Update();
            return _current;
        }
    }

    /// <summary>
    /// Returns the width that the window gets.
    /// </summary>
    public double Restore(WindowPlacement placement)
    {
        Screen? screen = FindScreenWithTitleBar(placement);
        double windowWidth = Default.Width!.Value;
        if (screen is not null)
        {
            _window.Position = new PixelPoint(placement.X!.Value, placement.Y!.Value);
        }
        else
        {
            placement = placement with { X = null, Y = null };
        }

        if (placement.IsMaximized == false)
        {
            _window.WindowState = WindowState.Normal;
        }

        if (placement is { Width: > 0, Height: > 0 })
        {
            Size size = LimitToScreen(
                new Size(placement.Width.Value, placement.Height.Value),
                screen ?? _window.Screens.Primary);
            _window.Width = size.Width;
            _window.Height = size.Height;
            windowWidth = size.Width;
        }
        else
        {
            placement = placement with { Width = Default.Width, Height = Default.Height };
        }

        if (placement.IsMaximized == true)
        {
            _window.WindowState = WindowState.Maximized;
            windowWidth = (screen ?? _window.Screens.Primary) is { } maximizedOn
                ? maximizedOn.WorkingArea.Width / maximizedOn.Scaling
                : windowWidth;
        }

        _current = placement;
        return windowWidth;
    }

    public void Dispose()
    {
        _window.PositionChanged -= OnPositionChanged;
        _window.Resized -= OnResized;
        _window.PropertyChanged -= OnPropertyChanged;
        _window.Closing -= OnClosing;
    }

    // A window whose title bar is out of reach cannot be moved back with the mouse.
    private Screen? FindScreenWithTitleBar(WindowPlacement placement)
    {
        if (placement is not { X: { } x, Y: { } y, Width: { } width })
        {
            return null;
        }

        return _window.Screens.All.FirstOrDefault(screen =>
        {
            Rect titleBar = new(x, y, width * screen.Scaling, TITLE_BAR_HEIGHT * screen.Scaling);
            Rect visible = titleBar.Intersect(screen.WorkingArea.ToRect(1));
            return visible.Width >= MIN_VISIBLE_TITLE_BAR_WIDTH * screen.Scaling &&
                visible.Height >= titleBar.Height / 2;
        });
    }

    private Size LimitToScreen(Size size, Screen? screen)
    {
        Size largest = screen?.WorkingArea.Size.ToSize(screen.Scaling) ?? Size.Infinity;
        return new Size(
            Math.Max(_window.MinWidth, Math.Min(size.Width, largest.Width)),
            Math.Max(_window.MinHeight, Math.Min(size.Height, largest.Height)));
    }

    // The size and position of a maximized or minimized window are not the ones to return to, so they are left out.
    private void Update()
    {
        if (!_window.IsVisible)
        {
            return;
        }

        if (_window.WindowState == WindowState.Normal)
        {
            _current = new WindowPlacement(
                _window.ClientSize.Width,
                _window.ClientSize.Height,
                _isPositionKnown ? _window.Position.X : _current.X,
                _isPositionKnown ? _window.Position.Y : _current.Y,
                IsMaximized: false);
        }
        else if (_window.WindowState == WindowState.Maximized)
        {
            _current = _current with { IsMaximized = true };
        }
    }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e)
    {
        _isPositionKnown = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnResized(object? sender, WindowResizedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // A closed window has no placement anymore, and the app saves after that.
    private void OnClosing(object? sender, WindowClosingEventArgs e) => Update();
}
