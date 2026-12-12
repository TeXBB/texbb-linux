using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using AvaloniaEdit;
using TeXBB.Core.Documents;
using TeXBB.Core.Preview;
using TeXBB.Desktop;

internal static partial class Program
{
    private static void CheckNavigation(string root)
    {
        var store = new WorkspaceStore(Path.Combine(root, "navigation-workspace"));
        var markdown = store.CreateDocument(DocumentKind.Markdown);
        markdown.Text = "# 시작\r\n<!-- HiddenText -->\r\n\r\n    <!-- CodeText -->\r\n\r\n~~~\r\n# Example\r\n<!-- FenceText -->\r\n~~~\r\n\r\n## **마지막**\r\n";
        store.SaveDocument(markdown);
        var latex = store.CreateDocument(DocumentKind.Latex);
        latex.Text = "\\begin{document}\n% \\section{ignored}\n\\section*[Short]{실험 {A}}\n" +
            "\\begin{verbatim}\n\\section{example}\n\\end{verbatim}\n  \\subsection{분석}\n🌱 검색Abc\n\\end{document}\n";
        store.SaveDocument(latex);
        var typst = store.CreateDocument(DocumentKind.Typst);
        typst.Text = "= 시작\n/*\n= hidden\n*/\n```\n= sample\n```\n== 결론 // note\nfirst\n// ";
        store.SaveDocument(typst);
        File.WriteAllText(Path.Combine(store.Root, "history", "prior.md"), "검색Abc");

        string html = MarkdownRenderer.Render(markdown.Text, markdown.File.Path, true);
        Check(!html.Contains("HiddenText") && html.Contains("CodeText") && html.Contains("FenceText")
            && html.Contains("data-source-line=\"11\""), "Markdown masks standalone comments but keeps code examples and source lines");

        var window = new MainWindow(store.Root);
        window.Show();
        PumpUntil(() => Field<DocumentBuffer?>(window, "current") != null, "navigation workspace opens");
        var editor = Field<TextEditor>(window, "editor");
        editor.TextArea.Focus();
        editor.Select(0, editor.Document.GetLineByNumber(3).Offset);
        window.KeyPress(Key.OemQuestion, RawInputModifiers.Control, PhysicalKey.Slash, "/");
        window.KeyRelease(Key.OemQuestion, RawInputModifiers.Control, PhysicalKey.Slash, "/");
        Pump();
        Check(editor.Text.StartsWith("<!-- # 시작 -->\r\nHiddenText\r\n\r\n", StringComparison.Ordinal),
            "Ctrl+/ toggles mixed Markdown lines and excludes next line at column zero");
        editor.Undo();
        Check(editor.Text == markdown.Text, "one undo restores the full selection edit with CRLF");
        CheckOutline("마지막", 11);
        editor.Document.Insert(editor.Document.TextLength, "미저장 검색ABC\r\n");
        var unsaved = Field<DocumentBuffer>(window, "current");

        editor.TextArea.Focus();
        var modifiers = RawInputModifiers.Control | RawInputModifiers.Shift;
        window.KeyPress(Key.F, modifiers, PhysicalKey.F, "f");
        window.KeyRelease(Key.F, modifiers, PhysicalKey.F, "f");
        PumpUntil(() => window.OwnedWindows.Any(w => w.Title == "Search All Documents"), "Ctrl+Shift+F opens workspace search");
        var search = window.OwnedWindows.Single(w => w.Title == "Search All Documents");
        var prompt = Named<TextBox>(search, "NavigationQuery");
        var results = Named<ListBox>(search, "NavigationResults");
        prompt.Text = "obsolete";
        Pump();
        prompt.Text = "검색abc";
        PumpUntil(() => results.ItemCount == 2, "search uses unsaved buffers and disk, excludes history and cancels stale queries");
        Check(Property<string>(results.Items[0]!, "Path") == markdown.File.Path && Property<string>(results.Items[1]!, "Path") == latex.File.Path,
            "workspace results identify the matching source documents");
        results.SelectedIndex = 1;
        Capture(search, Path.Combine(root, "search-workspace.png"));
        Named<Button>(search, "NavigateToResult").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(() => editor.SelectedText == "검색Abc", "cross-document result selects exact Korean hit after emoji");
        Check(unsaved.IsDirty && unsaved.Text.Contains("미저장") && File.ReadAllText(markdown.File.Path) == markdown.Text,
            "navigation preserves unsaved edits without writing them to disk");
        CheckOutline("분석", 7);
        CheckCommentPrefix("  % \\subsection");
        Invoke(window, "OpenBuffer", typst);
        CheckOutline("결론", 8);
        CheckCommentPrefix("// == 결론");
        int tail = editor.Document.GetLineByNumber(9).Offset;
        editor.Select(tail, editor.Document.TextLength - tail);
        Invoke(window, "ToggleLineComments");
        Check(editor.Text.EndsWith("// first\n", StringComparison.Ordinal), "selected final comment-only line becomes empty");
        Invoke(window, "ToggleLineComments");
        Check(editor.Text == typst.Text, "repeat toggle preserves the selected final line after removing its marker");
        Invoke(window, "OpenBuffer", unsaved);
        Check((bool)Invoke(window, "SaveCurrent")!, "unsaved search source is still editable");
        var longNote = store.CreateDocument(DocumentKind.Markdown);
        longNote.Text = string.Concat(Enumerable.Range(1, 150).Select(i => $"## Chapter {i}\n\n"));
        store.SaveDocument(longNote);
        Invoke(window, "OpenBuffer", longNote); Pump();
        editor.ScrollToLine(199); Pump();
        var scroll = editor.TextArea.TextView.ScrollOffset;
        Check(scroll.Y > 0, "long Markdown source scrolls away from the top");
        Invoke(window, "OpenBuffer", unsaved); Pump();
        Invoke(window, "OpenBuffer", longNote); Pump();
        Check(Math.Abs(editor.TextArea.TextView.ScrollOffset.Y - scroll.Y) < 1,
            "switching back to a long note restores the actual editor viewport");
        Invoke(window, "JumpToMarkdownLine", 199);
        var states = Field<System.Collections.IDictionary>(window, "editorStates");
        MarkdownReadingPosition Position() => Property<MarkdownReadingPosition>(states[longNote.File.Path]!, "ReadingPosition");
        Check(Position().Line == 199, "Markdown jump anchors the requested source line");
        editor.Document.Insert(0, "First line\n\n");
        Check(Position().Line == 201, "inserting lines above the preview preserves the reading block");
        editor.Undo();
        Check(Position().Line == 199, "undo restores the original reading block");
        window.Close();
        Pump();

        void CheckOutline(string title, int line)
        {
            string kind = Field<DocumentBuffer>(window, "current").File.Kind.ToString();
            var operation = (Task)Invoke(window, "ShowContentsAsync")!;
            PumpUntil(() => window.OwnedWindows.Any(w => w.Title == "Contents"), kind + " contents opens");
            var dialog = window.OwnedWindows.Single(w => w.Title == "Contents");
            var list = Named<ListBox>(dialog, "NavigationResults");
            PumpUntil(() => list.ItemCount == 2, kind + " outline ignores examples and comments");
            Check(Property<int>(list.Items[1]!, "Line") == line && Property<string>(list.Items[1]!, "Title") == title,
                kind + " outline has the correct title and source line");
            Named<TextBox>(dialog, "NavigationQuery").Text = title;
            PumpUntil(() => list.ItemCount == 1, kind + " contents filters headings");
            Named<Button>(dialog, "NavigateToResult").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => operation.IsCompleted, kind + " outline jump completes");
            operation.GetAwaiter().GetResult();
            Check(editor.Document.GetLineByOffset(editor.CaretOffset).LineNumber == line, kind + " jump reaches the editor line");
        }

        void CheckCommentPrefix(string prefix)
        {
            string original = editor.Text;
            Invoke(window, "ToggleLineComments");
            Check(editor.Text.Contains(prefix, StringComparison.Ordinal), "line comment uses " + prefix);
            Invoke(window, "ToggleLineComments");
            Check(editor.Text == original, "second line toggle restores indentation and text");
        }
    }
}
