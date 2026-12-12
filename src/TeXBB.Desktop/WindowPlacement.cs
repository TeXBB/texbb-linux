using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;

namespace TeXBB.Desktop;

/// <summary>Fits the initial Linux window frame to one monitor, including offset/mixed-DPI layouts.</summary>
internal static class WindowPlacement
{
    private static readonly ConditionalWeakTable<Window, object> Configured = new();
    // X11 does not report decoration extents until mapping. Leave room for a title bar and shadows.
    private static readonly Size UnmappedFrameAllowance = new(80, 100);

    public static void Configure(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsLinux() || App.Headless || Configured.TryGetValue(window, out _)) return;
        Configured.Add(window, new object());

        var startup = window.WindowStartupLocation;
        var requested = new Size(Positive(window.Width, 960), Positive(window.Height, 700));
        var minimum = new Size(Math.Max(0, window.MinWidth), Math.Max(0, window.MinHeight));
        IDisposable? pending = null;
        bool stopped = false;

        // Main windows can be positioned before mapping. Owned windows acquire their owner in Show(owner),
        // so retain CenterOwner until Opened, when its screen and scaling are available.
        if (startup != WindowStartupLocation.CenterOwner && window.Screens.Primary is { } primary)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            Place(window, primary, requested, minimum, UnmappedFrameAllowance, primary.Scaling, null);
        }

        window.Opened += OnOpened;
        window.Closed += OnClosed;

        void OnOpened(object? sender, EventArgs args)
        {
            window.Opened -= OnOpened;
            if (stopped || window.WindowState != WindowState.Normal) { Stop(); return; }
            // Let Avalonia measure message dialogs from their text, then fit the
            // actual frame below instead of assigning them the fallback height.
            bool autoSize = window.SizeToContent != SizeToContent.Manual;
            var owner = window.Owner as Window;
            var screen = (owner is null ? null : window.Screens.ScreenFromWindow(owner))
                ?? window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
            if (screen is null) { Stop(); return; }

            PixelPoint? desired = null;
            double scale = Positive(window.DesktopScaling, screen.Scaling);
            Size extra = FrameAllowance(window);
            if (!autoSize && startup == WindowStartupLocation.CenterOwner && owner is not null)
            {
                var ownerFrame = owner.FrameSize ?? owner.ClientSize;
                double ownerScale = Positive(owner.DesktopScaling, scale);
                var fitted = Calculate(screen.Bounds, screen.WorkingArea, scale, requested, minimum, extra, null);
                desired = new PixelPoint(
                    owner.Position.X + (int)Math.Round((ownerFrame.Width * ownerScale - (fitted.ClientSize.Width + extra.Width) * scale) / 2),
                    owner.Position.Y + (int)Math.Round((ownerFrame.Height * ownerScale - (fitted.ClientSize.Height + extra.Height) * scale) / 2));
            }
            if (!autoSize) Place(window, screen, requested, minimum, extra, scale, desired);

            // One bounded correction after X11 has reported real frame extents. There is deliberately
            // no ongoing position/resize subscription that would fight the user's later window moves.
            window.AddHandler(InputElement.PointerPressedEvent, OnPointer, RoutingStrategies.Tunnel);
            window.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            pending = DispatcherTimer.RunOnce(() =>
            {
                if (!stopped && window.IsVisible && window.WindowState == WindowState.Normal)
                {
                    var actualScreen = window.Screens.ScreenFromWindow(window) ?? screen;
                    Place(window, actualScreen, window.ClientSize, minimum, FrameAllowance(window),
                        Positive(window.DesktopScaling, actualScreen.Scaling), window.Position);
                }
                Stop();
            }, TimeSpan.FromMilliseconds(250), DispatcherPriority.Background);
        }

        void OnPointer(object? sender, PointerPressedEventArgs args) => Stop();
        void OnKey(object? sender, KeyEventArgs args) => Stop();
        void OnClosed(object? sender, EventArgs args) => Stop();
        void Stop()
        {
            stopped = true;
            pending?.Dispose(); pending = null;
            window.Opened -= OnOpened;
            window.Closed -= OnClosed;
            window.RemoveHandler(InputElement.PointerPressedEvent, OnPointer);
            window.RemoveHandler(InputElement.KeyDownEvent, OnKey);
        }
    }

    private static Size FrameAllowance(Window window)
    {
        if (window.FrameSize is not { } frame) return UnmappedFrameAllowance;
        return new Size(Math.Max(0, frame.Width - window.ClientSize.Width), Math.Max(0, frame.Height - window.ClientSize.Height));
    }

    private static void Place(Window window, Screen screen, Size requested, Size minimum, Size extra, double scale, PixelPoint? desired)
    {
        if (screen.Bounds.Width <= 0 || screen.Bounds.Height <= 0) return;
        var placement = Calculate(screen.Bounds, screen.WorkingArea, scale, requested, minimum, extra, desired);
        // A monitor may be smaller than the application's usual minimum (for example a scaled 720p display).
        // Reduce only the initial minimum required to fit; leave later user movement and resizing alone.
        window.MinWidth = placement.MinimumSize.Width;
        window.MinHeight = placement.MinimumSize.Height;
        window.Position = placement.Position;
        window.Width = placement.ClientSize.Width;
        window.Height = placement.ClientSize.Height;
    }

    internal static (PixelPoint Position, Size ClientSize, Size MinimumSize) Calculate(
        PixelRect screenBounds, PixelRect workingArea, double scaling, Size requested, Size minimum,
        Size frameAllowance, PixelPoint? desiredPosition)
    {
        if (screenBounds.Width <= 0 || screenBounds.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(screenBounds));
        double scale = Positive(scaling, 1);
        // Some X11 environments report a desktop-wide working area; constrain to this monitor's pixels.
        var area = screenBounds.Intersect(workingArea);
        if (area.Width <= 0 || area.Height <= 0) area = screenBounds;
        int gapX = Math.Min((int)Math.Ceiling(12 * scale), Math.Max(0, (area.Width - 1) / 4));
        int gapY = Math.Min((int)Math.Ceiling(12 * scale), Math.Max(0, (area.Height - 1) / 4));
        int availableWidth = Math.Max(1, area.Width - gapX * 2);
        int availableHeight = Math.Max(1, area.Height - gapY * 2);
        int frameWidth = (int)Math.Ceiling(Math.Max(0, frameAllowance.Width) * scale);
        int frameHeight = (int)Math.Ceiling(Math.Max(0, frameAllowance.Height) * scale);
        double requestedWidth = Math.Max(Positive(requested.Width, 1), Math.Max(0, minimum.Width));
        double requestedHeight = Math.Max(Positive(requested.Height, 1), Math.Max(0, minimum.Height));
        int clientWidth = (int)Math.Min(Math.Ceiling(requestedWidth * scale), Math.Max(1, availableWidth - frameWidth));
        int clientHeight = (int)Math.Min(Math.Ceiling(requestedHeight * scale), Math.Max(1, availableHeight - frameHeight));
        int outerWidth = clientWidth + frameWidth, outerHeight = clientHeight + frameHeight;
        int left = area.X + gapX, top = area.Y + gapY;
        int right = Math.Max(left, area.Right - gapX - outerWidth);
        int bottom = Math.Max(top, area.Bottom - gapY - outerHeight);
        int x = desiredPosition?.X ?? area.X + (area.Width - outerWidth) / 2;
        int y = desiredPosition?.Y ?? area.Y + (area.Height - outerHeight) / 2;
        var size = new Size(clientWidth / scale, clientHeight / scale);
        return (new PixelPoint(Math.Clamp(x, left, right), Math.Clamp(y, top, bottom)), size,
            new Size(Math.Min(Math.Max(0, minimum.Width), size.Width), Math.Min(Math.Max(0, minimum.Height), size.Height)));
    }

    private static double Positive(double value, double fallback) => double.IsFinite(value) && value > 0 ? value : fallback;
}