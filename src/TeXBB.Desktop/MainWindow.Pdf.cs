using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using TeXBB.Core.Tools;

namespace TeXBB.Desktop;

public sealed partial class MainWindow
{
    private readonly List<string> pdfTabs = [];
    private readonly StackPanel pdfTabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private Control? sourcePreviewHeader;
    private ScrollViewer? pdfTabScroll;
    private string? selectedPdfTab;
    private bool IsExternalPdfActive => selectedPdfTab != null;
    private double pdfZoom = 1;
    private ScrollViewer? pdfViewport;

    private Control CreatePreviewTabHeader(Control sourceHeader)
    {
        sourcePreviewHeader = sourceHeader;
        pdfTabScroll = new ScrollViewer
        {
            Content = pdfTabStrip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, IsVisible = false
        };
        return new Grid { Children = { sourceHeader, pdfTabScroll } };
    }

    private void RefreshPdfTabs()
    {
        if (sourcePreviewHeader == null || pdfTabScroll == null) return;
        sourcePreviewHeader.IsVisible = pdfTabs.Count == 0;
        pdfTabScroll.IsVisible = !sourcePreviewHeader.IsVisible;
        pdfTabStrip.Children.Clear();
        if (pdfTabs.Count == 0) return;
        void AddTab(string? path)
        {
            bool active = FilePaths.Equals(path, selectedPdfTab);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var tab = Button(path == null ? "Preview" : Path.GetFileName(path),
                () => path == null ? ShowSourcePreviewAsync() : OpenExternalPdfAsync(path));
            tab.Content = new TextBlock { Text = tab.Content as string, MaxWidth = 160,
                TextTrimming = TextTrimming.CharacterEllipsis };
            tab.Padding = new Thickness(8, 4);
            tab.Background = active ? ColorFor("#173D30", "#DDEFE6") : Brushes.Transparent;
            ToolTip.SetTip(tab, path ?? "Show the editor's preview");
            row.Children.Add(tab);
            if (path != null)
            {
                var close = Button("×", () => ClosePdfTabAsync(path));
                close.Padding = new Thickness(0); close.Width = 24; close.Background = tab.Background;
                ToolTip.SetTip(close, "Close " + Path.GetFileName(path)); row.Children.Add(close);
            }
            var border = new Border { Child = row, Margin = new Thickness(0, 3, 0, 2),
                BorderThickness = new Thickness(0, 0, 0, active ? 2 : 0), BorderBrush = ColorFor("#3AAE7A", "#0F6B4B") };
            pdfTabStrip.Children.Add(border);
            if (active) Dispatcher.UIThread.Post(() => border.BringIntoView(), DispatcherPriority.Loaded);
        }
        AddTab(null);
        foreach (string path in pdfTabs) AddTab(path);
    }

    private void SelectSourcePreview()
    {
        if (!IsExternalPdfActive) return;
        selectedPdfTab = null;
        RefreshPdfTabs();
    }

    private void ResetPdfTabs()
    {
        pdfTabs.Clear(); selectedPdfTab = null; RefreshPdfTabs();
        ReleasePdfView();
    }

    private void ReleasePdfView()
    {
        pdfViewport = null;
        pdfBitmap?.Dispose(); pdfBitmap = null;
    }

    private async Task ShowSourcePreviewAsync()
    {
        if (!IsExternalPdfActive) return;
        SelectSourcePreview(); InvalidatePreview();
        ShowPreview(current == null
            ? Message("Preview", "Open or create a document to preview it.")
            : Message("Preview", "Loading " + current.File.Name + "…"));
        ReleasePdfView();
        if (current != null) await UpdatePreviewAsync();
    }

    private async Task OpenExternalPdfAsync(string path)
    {
        if (closed) return;
        path = Path.GetFullPath(path);
        if (!pdfTabs.Contains(path, FilePaths)) pdfTabs.Add(path);
        selectedPdfTab = path;
        previewTimer.Stop(); InvalidatePreview();
        DetachMarkdownPreview();
        RefreshPdfTabs();
        ShowPreview(Message("PDF", "Opening " + Path.GetFileName(path) + "…"));
        ReleasePdfView();
        await OpenPdfAsync(path, previewGeneration);
    }

    private async Task ClosePdfTabAsync(string path)
    {
        int index = pdfTabs.FindIndex(candidate => FilePaths.Equals(candidate, path));
        if (index < 0) return;
        pdfTabs.RemoveAt(index);
        if (!FilePaths.Equals(path, selectedPdfTab)) { RefreshPdfTabs(); return; }
        if (pdfTabs.Count == 0) await ShowSourcePreviewAsync();
        else await OpenExternalPdfAsync(pdfTabs[Math.Min(index, pdfTabs.Count - 1)]);
    }

    private sealed record PdfPosition(int Page, double Zoom);

    // An external PDF and an inline preview of the same file share one position in this workspace.
    private string PdfPositionPath(string source)
    {
        string path = Path.GetFullPath(source);
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
        return Path.Combine(workspace.Root, "history", "pdf-" + id + ".json");
    }

    private PdfPosition ReadPdfPosition(string path, int pages)
    {
        try
        {
            var file = new FileInfo(PdfPositionPath(path));
            if (file.Exists && file.Length <= 1024 && file.LinkTarget == null &&
                JsonSerializer.Deserialize<PdfPosition>(File.ReadAllText(file.FullName)) is { } saved)
                return new(Math.Clamp(saved.Page, 1, pages), Math.Clamp(saved.Zoom, .5, 4));
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
        return new(1, 1);
    }

    private void RememberPdfPosition(string source)
    {
        string destination = PdfPositionPath(source);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(new PdfPosition(pdfPage, pdfZoom)));
                File.Move(temporary, destination, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A read-only workspace should not make the PDF unusable.
            log.Text = "Could not save the PDF reading position: " + error.Message;
        }
    }

    private async Task OpenPdfAsync(string path, int generation = -1)
    {
        if (closed) return;
        if (generation < 0)
        {
            // An explicit build result takes precedence over an earlier edit's debounce.
            previewTimer.Stop(); InvalidatePreview(); generation = previewGeneration;
        }
        if (generation != previewGeneration) return;
        pdfInfoCancellation?.Cancel();
        var cancellation = new CancellationTokenSource(); pdfInfoCancellation = cancellation;
        try
        {
            int pages = await PdfService.GetPageCountAsync(path, cancellation.Token);
            if (closed || generation != previewGeneration || cancellation.IsCancellationRequested) return;
            var position = ReadPdfPosition(path, pages);
            pdfPath = path; pdfPage = position.Page; pdfPages = pages; pdfZoom = position.Zoom;
            await RenderPdfAsync(pdfPage);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (closed || generation != previewGeneration) return;
            ShowPreview(Message("PDF unavailable", error.Message)); ReleasePdfView(); ShowError(error);
        }
        finally { if (pdfInfoCancellation == cancellation) pdfInfoCancellation = null; cancellation.Dispose(); }
    }

    private async Task RenderPdfAsync(int requestedPage)
    {
        if (pdfPath == null || requestedPage < 1 || requestedPage > pdfPages) return;
        int generation = ++renderGeneration, previewEpoch = previewGeneration;
        string source = pdfPath;
        renderCancellation?.Cancel();
        var cancellation = new CancellationTokenSource(); renderCancellation = cancellation;
        bool IsCurrent() => !closed && generation == renderGeneration &&
            previewEpoch == previewGeneration && !cancellation.IsCancellationRequested;
        try
        {
            // Keep only the visible page resident. Zoom and resizing reuse its 2048px raster.
            string png = await PdfService.RenderPageAsync(source, requestedPage,
                Path.Combine(workspace.Root, "history", "linux-cache", "pdf"), 2, cancellation.Token);
            Bitmap bitmap;
            try
            {
                if (!IsCurrent()) return;
                bitmap = new Bitmap(png);
            }
            finally { File.Delete(png); }
            var view = new ScrollViewer
            {
                Name = "PdfViewport", HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new Image { Source = bitmap, Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top }
            };
            view.SizeChanged += (_, _) => { if (view == pdfViewport) SizePdfPage(); };
            pdfPage = requestedPage;
            var controls = CreatePdfNavigation(source, previewEpoch, pdfPage, pdfPages);
            var toolbar = new ScrollViewer { Content = controls,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            DockPanel.SetDock(toolbar, Dock.Top);
            var old = pdfBitmap;
            pdfBitmap = bitmap; pdfViewport = view; pdfNavigation = controls;
            ShowPreview(new DockPanel { Children = { toolbar, view } });
            old?.Dispose();
            SizePdfPage(); RememberPdfPosition(source);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!IsCurrent()) return;
            ShowPreview(Message("PDF preview unavailable", error.Message)); ReleasePdfView(); ShowError(error);
        }
        finally { if (renderCancellation == cancellation) renderCancellation = null; cancellation.Dispose(); }
    }

    private void SizePdfPage()
    {
        if (pdfViewport?.Content is not Image image || pdfBitmap == null) return;
        var bounds = pdfViewport.Bounds;
        if (bounds.Width < 2 || bounds.Height < 2) return;
        var size = pdfBitmap.PixelSize;
        double fit = Math.Min((bounds.Width - 1) / size.Width, (bounds.Height - 1) / size.Height);
        image.Width = size.Width * fit * pdfZoom;
        image.Height = size.Height * fit * pdfZoom;
    }

    private StackPanel CreatePdfNavigation(string source, int previewEpoch, int page, int pages)
    {
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(4, 3) };
        bool IsCurrent() => !closed && previewEpoch == previewGeneration && FilePaths.Equals(pdfPath, source)
            && ReferenceEquals(controls, pdfNavigation);
        Button Compact(Button button, string hint)
        {
            button.Padding = new Thickness(5, 2); button.MinWidth = 24;
            ToolTip.SetTip(button, hint); return button;
        }
        async Task Navigate(int next)
        {
            if (IsCurrent() && next >= 1 && next <= pages && next != page) await RenderPdfAsync(next);
        }
        var previous = Compact(Button("‹", () => Navigate(page - 1)), "Previous page");
        previous.IsEnabled = page > 1;
        var next = Compact(Button("›", () => Navigate(page + 1)), "Next page");
        next.IsEnabled = page < pages;
        var input = new TextBox { Name = "PdfPage", Text = page.ToString(CultureInfo.InvariantCulture),
            MaxLength = 10, Width = Math.Max(37, 18 + pages.ToString(CultureInfo.InvariantCulture).Length * 8),
            MinWidth = 0, Padding = new Thickness(3), VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, FontSize = 12 };
        ToolTip.SetTip(input, "Enter a page number and press Enter");
        input.KeyDown += async (_, args) =>
        {
            if (args.Key is not (Key.Enter or Key.Escape)) return;
            args.Handled = true;
            if (!IsCurrent()) return;
            if (args.Key == Key.Enter && int.TryParse(input.Text?.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int requested) && requested >= 1 && requested <= pages)
                await Navigate(requested);
            input.Text = page.ToString(CultureInfo.InvariantCulture);
        };
        input.LostFocus += (_, _) => input.Text = page.ToString(CultureInfo.InvariantCulture);
        controls.Children.Add(previous); controls.Children.Add(input);
        controls.Children.Add(new TextBlock { Text = "/ " + pages, FontSize = 12,
            Margin = new Thickness(1, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
        controls.Children.Add(next);

        var percentage = new TextBlock { FontSize = 12, MinWidth = 33, VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center };
        var minus = Compact(CreateButton("−"), "Zoom out");
        var plus = Compact(CreateButton("+"), "Zoom in");
        minus.Click += (_, _) => Guard(() => Zoom(pdfZoom - .25));
        plus.Click += (_, _) => Guard(() => Zoom(pdfZoom + .25));
        var fit = Compact(Button("Fit", () => Zoom(1)), "Fit page to pane");
        void SetZoomLabel()
        {
            percentage.Text = $"{pdfZoom * 100:0}%";
            minus.IsEnabled = pdfZoom > .5; plus.IsEnabled = pdfZoom < 4;
        }
        void Zoom(double value)
        {
            if (!IsCurrent()) return;
            pdfZoom = Math.Clamp(value, .5, 4);
            SetZoomLabel(); SizePdfPage(); RememberPdfPosition(source);
        }
        SetZoomLabel();
        controls.Children.Add(minus); controls.Children.Add(percentage); controls.Children.Add(plus); controls.Children.Add(fit);
        controls.Children.Add(Compact(Button("↗", () => { if (IsCurrent()) DesktopServices.OpenUri(new Uri(source)); }), "Open PDF in the system viewer"));
        return controls;
    }
}
