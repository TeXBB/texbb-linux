using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using TeXBB.Core.Documents;

namespace TeXBB.Desktop;

public sealed partial class MainWindow
{
    private string workspaceSearchText = "";

    private async Task ShowWorkspaceSearchAsync()
    {
        WorkspaceStore store = workspace;
        var opened = buffers.Values.ToDictionary(buffer => buffer.File.Path, buffer => buffer.Text, FilePaths);
        NavigationItem? result = await ChooseNavigationAsync("Search All Documents", workspaceSearchText, null,
            (query, token) => WorkspaceNavigation.Search(store, opened, query, token));
        if (result == null || closed || workspace != store) return;
        if (current == null || !FilePaths.Equals(result.Path, current.File.Path)) await OpenDocumentAsync(result.Path);
        if (current == null || !FilePaths.Equals(result.Path, current.File.Path)) return;
        NavigateToSource(result, workspaceSearchText);
    }

    private async Task ShowContentsAsync()
    {
        if (current == null || current.File.Kind == DocumentKind.BibTeX)
        {
            await ChooseAsync("Contents", "Select a Markdown, LaTeX or Typst document to see its headings.", "OK");
            return;
        }
        var document = current;
        string source = document.Text;
        var outline = await Task.Run(() => WorkspaceNavigation.Contents(document.File, source));
        if (closed || current != document || current.Text != source) return;
        var selected = await ChooseNavigationAsync("Contents", "", document.File.Name,
            (query, _) => new NavigationResults(outline.Where(item => item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList()));
        if (selected != null && !closed && current == document && current.Text == source) NavigateToSource(selected, "");
    }

    private void NavigateToSource(NavigationItem item, string query)
    {
        var text = editor.Document;
        if (current == null || text == null) return;
        if (item.Line > text.LineCount) { stateStatus.Text = "Search again — the document changed"; return; }
        var line = text.GetLineByNumber(item.Line);
        int column = Math.Clamp(item.Column, 0, line.Length);
        if (query.Length > 0 && (column + query.Length > line.Length ||
            !string.Equals(text.GetText(line.Offset + column, query.Length), query, StringComparison.OrdinalIgnoreCase)))
        {
            stateStatus.Text = "Search again — the document changed"; return;
        }
        editor.TextArea.Focus();
        editor.Select(line.Offset + column, query.Length);
        editor.ScrollToLine(item.Line);
        editor.TextArea.Caret.BringCaretToView();
        if (current.File.Kind == DocumentKind.Markdown) JumpToMarkdownLine(item.Line);
    }

    private async Task<NavigationItem?> ChooseNavigationAsync(string title, string initial, string? document,
        Func<string, CancellationToken, NavigationResults> load)
    {
        bool search = document == null;
        var dialog = new Window
        {
            Title = title, Width = 680, Height = 490, MinWidth = 380, MinHeight = 270,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background,
            Foreground = Foreground, RequestedThemeVariant = RequestedThemeVariant, FontSize = 13
        };
        WindowPlacement.Configure(dialog);
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(18) };
        var heading = new TextBlock { Text = document ?? title, FontSize = 17, FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis };
        body.Children.Add(heading);
        var input = new TextBox { Name = "NavigationQuery", Text = initial, Margin = new Thickness(0, 12),
            PlaceholderText = search ? "Search workspace files and open documents…" : "Filter headings…",
            Background = ColorFor("#152B22", "#EAF4EF"), Foreground = Foreground };
        Grid.SetRow(input, 1); body.Children.Add(input);
        var list = new ListBox { Name = "NavigationResults", Background = ColorFor("#0F1F19", "#FFFFFF"), Foreground = Foreground };
        list.ItemTemplate = new FuncDataTemplate<NavigationItem>((item, _) =>
        {
            var row = new StackPanel { Spacing = 3, Margin = new Thickness(6 + Math.Max(0, Math.Min(6, (item?.Level ?? 0) - 1)) * 12, 4, 6, 4) };
            if (item == null) return row;
            var label = new TextBlock { Text = search ? $"{Path.GetFileName(item.Path)}  ·  Line {item.Line}" : $"{item.Line}    {item.Title}",
                FontWeight = search || item.Level == 1 ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            row.Children.Add(label);
            if (search) row.Children.Add(new TextBlock { Text = item.Title, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = .84 });
            ToolTip.SetTip(row, search ? item.Path : item.Title);
            row.Tapped += (_, args) => { args.Handled = true; dialog.Close(item); };
            return row;
        });
        Grid.SetRow(list, 2); body.Children.Add(list);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 12, 0, 0) };
        var message = new TextBlock { Name = "NavigationStatus", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        footer.Children.Add(message);
        var cancel = Button("Cancel", () => dialog.Close());
        var go = Button("Go to", () => { if (list.SelectedItem is NavigationItem item) dialog.Close(item); });
        go.Name = "NavigateToResult"; go.Margin = new Thickness(8, 0, 0, 0); go.MinWidth = 76; go.IsEnabled = false;
        Grid.SetColumn(cancel, 1); footer.Children.Add(cancel); Grid.SetColumn(go, 2); footer.Children.Add(go);
        Grid.SetRow(footer, 3); body.Children.Add(footer); dialog.Content = body;
        list.SelectionChanged += (_, _) => go.IsEnabled = list.SelectedItem is NavigationItem;
        dialog.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); }
            else if (e.Key == Key.Enter && (input.IsKeyboardFocusWithin || list.IsKeyboardFocusWithin)
                     && list.SelectedItem is NavigationItem item)
            { e.Handled = true; dialog.Close(item); }
            else if (input.IsKeyboardFocusWithin && e.Key is Key.Down or Key.Up && list.ItemCount > 0)
            {
                e.Handled = true;
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, list.ItemCount - 1);
                list.ScrollIntoView(list.SelectedIndex);
            }
        }, RoutingStrategies.Tunnel);
        CancellationTokenSource? pending = null;
        async Task RefreshAsync()
        {
            pending?.Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            string query = input.Text ?? "";
            list.ItemsSource = null; go.IsEnabled = false;
            try
            {
                if (search)
                {
                    workspaceSearchText = query;
                    if (string.IsNullOrWhiteSpace(query)) { message.Text = "Type to find matching lines."; return; }
                    message.Text = "Searching…";
                    await Task.Delay(180, request.Token);
                }
                NavigationResults found = await Task.Run(() => load(query, request.Token), request.Token);
                if (request.IsCancellationRequested || pending != request) return;
                list.ItemsSource = found.Items;
                if (found.Items.Count > 0) list.SelectedIndex = 0;
                string count = found.Limited ? $"First {found.Items.Count}" : found.Items.Count.ToString();
                string unit = search ? " matching line" : " heading";
                message.Text = count + unit + (found.Items.Count == 1 ? "" : "s")
                    + (found.Skipped > 0 ? $" · Skipped {found.Skipped}" : "");
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception error) { if (pending == request && !request.IsCancellationRequested) message.Text = error.Message; }
            finally { if (pending == request) pending = null; }
        }
        dialog.Opened += async (_, _) => { input.Focus(); input.SelectAll(); await RefreshAsync(); };
        input.TextChanged += async (_, _) => { if (dialog.IsVisible) await RefreshAsync(); };
        dialog.Closed += (_, _) => pending?.Cancel();
        return await dialog.ShowDialog<NavigationItem?>(this);
    }

    // A previously selected marker-only last line becomes empty when uncommented.
    // Remember it only for the same immutable selection, without retaining the editor on close.
    private WeakReference<AvaloniaEdit.Editing.Selection>? selectedThroughEmptyLine;

    private void ToggleLineComments()
    {
        if (current == null || editor.IsReadOnly || current.File.Kind == DocumentKind.BibTeX) return;
        var document = editor.Document;
        int start = editor.SelectionStart, length = editor.SelectionLength;
        var first = document.GetLineByOffset(start);
        int lastNumber = document.GetLineByOffset(start + Math.Max(0, length - 1)).LineNumber;
        if (length > 0 && start + length == document.TextLength &&
            selectedThroughEmptyLine?.TryGetTarget(out var previous) == true && ReferenceEquals(previous, editor.TextArea.Selection))
            lastNumber = document.LineCount;
        int offset = first.Offset, replaced = 0, caret = start - offset;
        var result = new StringBuilder();
        string prefix = current.File.Kind switch { DocumentKind.Markdown => "<!--", DocumentKind.Latex => "%", _ => "//" };
        for (var line = first; line != null && line.LineNumber <= lastNumber; line = line.NextLine)
        {
            string value = document.GetText(line.Offset, line.Length);
            int indent = value.Length - value.TrimStart().Length;
            int end = value.TrimEnd().Length;
            bool markdown = current.File.Kind == DocumentKind.Markdown;
            bool remove = value.AsSpan(indent).StartsWith(prefix, StringComparison.Ordinal) &&
                (!markdown || (end >= indent + 7 && value.AsSpan(0, end).EndsWith("-->", StringComparison.Ordinal)));
            if (remove)
            {
                int from = indent + prefix.Length, to = markdown ? end - 3 : value.Length;
                if (from < to && value[from] == ' ') from++;
                if (markdown && to > from && value[to - 1] == ' ') to--;
                result.Append(value.AsSpan(0, indent)).Append(value.AsSpan(from, to - from));
                if (markdown) result.Append(value.AsSpan(end));
                if (length == 0 && caret > indent)
                {
                    if (markdown && caret > to) caret = Math.Max(to, caret - (end - to));
                    caret = Math.Max(indent, caret - (from - indent));
                }
            }
            else
            {
                result.Append(value.AsSpan(0, indent)).Append(prefix).Append(' ').Append(value.AsSpan(indent));
                if (markdown) result.Append(" -->");
                if (length == 0 && caret >= indent) caret += prefix.Length + 1;
            }
            result.Append(document.GetText(line.EndOffset, line.DelimiterLength));
            replaced += line.TotalLength;
        }
        document.Replace(offset, replaced, result.ToString());
        if (length > 0) editor.Select(offset, result.Length);
        else editor.CaretOffset = offset + Math.Clamp(caret, 0, result.Length);
        selectedThroughEmptyLine = length > 0 && lastNumber == document.LineCount && document.GetLineByNumber(lastNumber).Length == 0
            ? new(editor.TextArea.Selection) : null;
        editor.TextArea.Focus();
    }
}
