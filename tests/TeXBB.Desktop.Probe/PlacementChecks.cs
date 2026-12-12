using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using TeXBB.Desktop;

internal static partial class Program
{
    private static void CheckPlacement()
    {
        Type type = typeof(MainWindow).Assembly.GetType("TeXBB.Desktop.WindowPlacement")!;
        MethodInfo calculate = type.GetMethod("Calculate", BindingFlags.Static | BindingFlags.NonPublic)!;
        (PixelPoint Position, Size ClientSize, Size MinimumSize) Fit(PixelRect screen, PixelRect work, double scale,
            Size requested, Size minimum, Size extra, PixelPoint? position = null) =>
            ((PixelPoint, Size, Size))calculate.Invoke(null, [screen, work, scale, requested, minimum, extra, position])!;
        void Inside((PixelPoint Position, Size ClientSize, Size MinimumSize) result, PixelRect area, double scale, Size extra, string label)
        {
            double width = (result.ClientSize.Width + extra.Width) * scale;
            double height = (result.ClientSize.Height + extra.Height) * scale;
            Check(result.Position.X >= area.X && result.Position.Y >= area.Y &&
                result.Position.X + width <= area.Right + .001 && result.Position.Y + height <= area.Bottom + .001,
                label + " keeps the entire decorated frame inside the monitor work area");
            Check(result.MinimumSize.Width <= result.ClientSize.Width && result.MinimumSize.Height <= result.ClientSize.Height,
                label + " does not leave a minimum size larger than the fitted client");
        }

        var landscape = new PixelRect(0, 487, 2560, 1440);
        var desktop = new PixelRect(0, 0, 5120, 1927);
        var requested = new Size(1280, 820);
        var minimum = new Size(860, 560);
        var wslFrame = new Size(76, 97);
        var centered = Fit(landscape, desktop, 1, requested, minimum, wslFrame);
        Inside(centered, landscape, 1, wslFrame, "Offset WSLg monitor");
        Check(centered.ClientSize == requested && centered.Position.Y > landscape.Y,
            "offset-screen placement preserves a fitting preferred size and includes the screen's nonzero origin");

        var repaired = Fit(landscape, desktop, 1, new Size(1075, 820), minimum, wslFrame, new PixelPoint(1134, 408));
        Inside(repaired, landscape, 1, wslFrame, "Reported clipped title bar");
        Check(repaired.Position.X == 1134 && repaired.Position.Y >= 487,
            "clamping a clipped title bar changes only the overflowing coordinate");

        var negativeScreen = new PixelRect(-1920, -200, 1920, 1080);
        var negativeWork = new PixelRect(-1920, -160, 1920, 1040);
        var fractional = Fit(negativeScreen, negativeWork, 1.25, requested, minimum, new Size(16, 40));
        Inside(fractional, negativeWork, 1.25, new Size(16, 40), "Negative-origin fractional-DPI monitor");
        Check(fractional.Position.X < 0 && fractional.Position.Y >= -160,
            "negative monitor origins remain negative rather than being clamped to desktop zero");

        var smallScreen = new PixelRect(3640, 1199, 1480, 720);
        var small = Fit(smallScreen, smallScreen, 1.5, requested, minimum, wslFrame);
        Inside(small, smallScreen, 1.5, wslFrame, "Small scaled monitor");
        Check(small.ClientSize.Height < minimum.Height && small.MinimumSize.Height == small.ClientSize.Height,
            "small scaled screens lower the initial minimum instead of stranding title bars outside the monitor");

        var portrait = new PixelRect(2560, 0, 1080, 1920);
        var portraitResult = Fit(portrait, desktop, 2, requested, minimum, new Size(16, 40));
        Inside(portraitResult, portrait, 2, new Size(16, 40), "High-DPI portrait monitor");
        Check(portraitResult.ClientSize.Width < minimum.Width,
            "high-DPI portrait displays fit physical pixels rather than treating them as logical window units");

        var taskbarArea = new PixelRect(0, 487, 2560, 1400);
        Inside(Fit(landscape, taskbarArea, 1, requested, minimum, wslFrame), taskbarArea, 1, wslFrame, "Taskbar work area");
        var invalidWork = Fit(landscape, new PixelRect(-9000, -9000, 100, 100), 1, requested, minimum, wslFrame);
        Inside(invalidWork, landscape, 1, wslFrame, "Unavailable work area fallback");

        var unchanged = Fit(landscape, landscape, 1, new Size(960, 700), minimum, wslFrame, new PixelPoint(100, 600));
        Check(unchanged.Position == new PixelPoint(100, 600) && unchanged.ClientSize == new Size(960, 700),
            "post-show clamping preserves an already visible position and client size");
        var invalidScale = Fit(landscape, desktop, double.NaN, requested, minimum, wslFrame);
        Check(invalidScale == centered, "an unavailable display scale safely falls back to one");

        var headless = new Window { Width = 900, Height = 600, Position = new PixelPoint(-200, -300),
            WindowStartupLocation = WindowStartupLocation.Manual };
        type.GetMethod("Configure", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, [headless]);
        Pump();
        Check(headless.Width == 900 && headless.Height == 600 && headless.Position == new PixelPoint(-200, -300),
            "headless probes do not acquire native placement side effects");
        headless.Close();
    }
}