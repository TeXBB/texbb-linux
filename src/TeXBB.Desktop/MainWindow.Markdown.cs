using System.Globalization;
using TeXBB.Core.Documents;
using TeXBB.Core.Preview;

namespace TeXBB.Desktop;

public sealed partial class MainWindow
{
    private DocumentBuffer? displayedMarkdown;

    private void DetachMarkdownPreview() => displayedMarkdown = null;

    private void RecordMarkdownPosition(string? message)
    {
        // WebKit can still post scroll events from the page it just replaced.
        if (displayedMarkdown == null || current != displayedMarkdown || previewUri == null ||
            message is not { Length: > 0 and < 128 }) return;
        var fields = message.Split('|');
        if (fields.Length != 3 || fields[0] != Path.GetFileName(previewUri.LocalPath) ||
            !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int line) ||
            !int.TryParse(fields[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int offset) ||
            !editorStates.TryGetValue(current.File.Path, out var state) || line > state.Document.LineCount) return;
        state.ReadingPosition = new MarkdownReadingPosition(line, offset);
    }

    private void JumpToMarkdownLine(int oneBasedLine)
    {
        if (current?.File.Kind != DocumentKind.Markdown || !editorStates.TryGetValue(current.File.Path, out var state)) return;
        SelectSourcePreview();
        DetachMarkdownPreview();
        state.ReadingPosition = new MarkdownReadingPosition(oneBasedLine, -12);
        previewTimer.Stop();
        _ = UpdatePreviewAsync();
    }
}
