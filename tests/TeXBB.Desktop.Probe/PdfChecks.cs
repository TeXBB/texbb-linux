using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using AvaloniaEdit;
using TeXBB.Core.Documents;
using TeXBB.Core.Tools;
using TeXBB.Desktop;

internal static partial class Program
{
    private static void CheckPdfNavigation(string root)
    {
        if (ToolDiscovery.Find("pdfinfo") == null || ToolDiscovery.Find("pdftoppm") == null)
        {
            Console.WriteLine("SKIP: real PDF tab checks require Poppler pdfinfo and pdftoppm.");
            return;
        }
        string directory = Path.Combine(root, "pdf-workspace");
        var store = new WorkspaceStore(directory);
        var source = store.CreateDocument(DocumentKind.Markdown);
        string first = Path.Combine(directory, "first.pdf"), second = Path.Combine(directory, "second.pdf");
        WriteTwoPagePdf(first); File.Copy(first, second);

        var window = new MainWindow(directory);
        window.Show(); PumpUntil(() => Field<DocumentBuffer?>(window, "current") != null, "PDF fixture opens its source");
        void RunPdf(string method, string path)
        {
            var task = (Task)Invoke(window, method, path)!;
            PumpUntil(() => task.IsCompleted, method + " settles for " + Path.GetFileName(path));
            task.GetAwaiter().GetResult(); Pump();
        }
        void Action(string label)
        {
            Field<StackPanel>(window, "pdfNavigation").Children.OfType<Button>()
                .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        void TypePage(string page)
        {
            TextBox box = Named<TextBox>(window, "PdfPage");
            box.Focus(); box.Text = page;
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
        }
        RunPdf("OpenExternalPdfAsync", first);
        Check(Field<int>(window, "pdfPages") == 2 && Field<int>(window, "pdfPage") == 1,
            "opening a PDF displays its first page with the real Poppler page count");
        TypePage("3");
        Check(Named<TextBox>(window, "PdfPage").Text == "1", "invalid PDF page input is rejected without losing the displayed page");
        TypePage("2");
        PumpUntil(() => Field<int>(window, "pdfPage") == 2, "direct PDF page input navigates to the requested page");
        var pageImage = (Image)Named<ScrollViewer>(window, "PdfViewport").Content!;
        double fitted = pageImage.Width;
        Action("+");
        Check(pageImage.Width > fitted && Field<double>(window, "pdfZoom") > 1, "PDF zoom increases rendered page size");
        var editor = Field<TextEditor>(window, "editor");
        editor.Document.Insert(0, "Unsaved edit\n"); Pump();
        Check(Field<DocumentBuffer>(window, "current").IsDirty && Field<string>(window, "pdfPath") == first,
            "typing in the editor does not replace an independent PDF");
        RunPdf("OpenExternalPdfAsync", second);
        Check(Field<int>(window, "pdfPage") == 1 && Field<double>(window, "pdfZoom") == 1,
            "a second PDF has independent page and zoom");
        RunPdf("ClosePdfTabAsync", second);
        Check(Field<int>(window, "pdfPage") == 2 && Field<double>(window, "pdfZoom") > 1,
            "closing a PDF restores the adjacent tab's page and zoom");
        Capture(window, Path.Combine(root, "pdf-tabs.png"));
        RunPdf("ClosePdfTabAsync", first);
        Check(Field<string?>(window, "selectedPdfTab") == null && Field<string?>(window, "pdfPath") == null &&
            editor.Text.StartsWith("Unsaved edit\n", StringComparison.Ordinal) && File.ReadAllText(source.File.Path) == source.Text,
            "closing the last PDF returns to the unchanged unsaved editor without saving it");
        Check((bool)Invoke(window, "SaveCurrent")! && File.ReadAllText(source.File.Path) == editor.Text,
            "explicitly saving the editor clears its recovery draft before reopening");
        window.Close(); Pump();
        window = new MainWindow(directory);
        window.Show(); PumpUntil(() => Field<DocumentBuffer?>(window, "current") != null, "reopen PDF workspace");
        RunPdf("OpenExternalPdfAsync", first);
        Check(Field<int>(window, "pdfPage") == 2 && Field<double>(window, "pdfZoom") > 1,
            "PDF page and zoom survive a new window");
        Action("Fit");
        Check(Field<double>(window, "pdfZoom") == 1, "fit restores the full page");
        window.Close(); Pump();
    }

    private static void WriteTwoPagePdf(string path)
    {
        var pdf = new StringBuilder("%PDF-1.4\n");
        string[] objects = [
            "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 300] /Resources << >> >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 400] /Resources << >> >>"
        ];
        var table = new StringBuilder("xref\n0 5\n0000000000 65535 f \n");
        for (int index = 0; index < objects.Length; index++)
        {
            table.Append($"{pdf.Length:D10} 00000 n \n");
            pdf.Append($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append(table).Append($"trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllText(path, pdf.ToString(), Encoding.ASCII);
    }
}
