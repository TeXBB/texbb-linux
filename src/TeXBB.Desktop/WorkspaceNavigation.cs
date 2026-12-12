using System.Text;
using System.Text.RegularExpressions;
using Markdig.Syntax;
using TeXBB.Core.Documents;
using TeXBB.Core.Preview;

namespace TeXBB.Desktop;

internal sealed record NavigationItem(string Path, int Line, int Column, string Title, int Level = 0);
internal sealed record NavigationResults(List<NavigationItem> Items, int Skipped = 0, bool Limited = false);

internal static class WorkspaceNavigation
{
    private const int MaximumHits = 1000;
    private const int MaximumSearchBytes = 16 * 1024 * 1024;

    public static NavigationResults Search(WorkspaceStore store, IReadOnlyDictionary<string, string> open,
        string query, CancellationToken cancellation)
    {
        var matches = new List<NavigationItem>();
        if (string.IsNullOrWhiteSpace(query)) return new(matches);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string history = Path.Combine(store.Root, "history") + Path.DirectorySeparatorChar;
        int skipped = 0;
        var files = store.ListDocuments().Select(file => file.Path).Concat(open.Keys)
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string path in files)
        {
            cancellation.ThrowIfCancellationRequested();
            if (path.StartsWith(history, comparison)) continue;
            if (!open.TryGetValue(path, out var source))
            {
                try
                {
                    if (new FileInfo(path).Length > MaximumSearchBytes) { skipped++; continue; }
                    source = store.OpenDocument(path).Text;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    skipped++; continue;
                }
            }
            using var reader = new StringReader(source);
            int number = 0;
            while (reader.ReadLine() is string line)
            {
                cancellation.ThrowIfCancellationRequested();
                number++;
                int column = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (column < 0) continue;
                if (matches.Count == MaximumHits) return new(matches, skipped, true);
                int start = Math.Max(0, column - 40);
                int end = Math.Min(line.Length, start + 180);
                if (start > 0 && char.IsLowSurrogate(line[start])) start--;
                if (end < line.Length && char.IsHighSurrogate(line[end - 1])) end++;
                string excerpt = (start > 0 ? "…" : "") + line[start..end].Trim() + (end < line.Length ? "…" : "");
                matches.Add(new(path, number, column, excerpt));
            }
        }
        return new(matches, skipped);
    }

    public static List<NavigationItem> Contents(DocumentFile file, string source)
    {
        if (file.Kind == DocumentKind.Markdown)
        {
            var headings = MarkdownRenderer.ParseSource(source).Descendants<HeadingBlock>();
            return headings.Select(heading =>
            {
                string title = source.Substring(heading.Span.Start, heading.Span.Length);
                title = Markdig.Markdown.ToPlainText(title).Trim();
                return new NavigationItem(file.Path, heading.Line + 1, 0, title, heading.Level);
            }).ToList();
        }
        var items = new List<NavigationItem>();
        if (file.Kind == DocumentKind.Latex) LatexContents(file.Path, source, items);
        else if (file.Kind == DocumentKind.Typst) TypstContents(file.Path, source, items);
        return items;
    }

    private static readonly string[] Sections = ["part", "chapter", "section", "subsection", "subsubsection", "paragraph", "subparagraph"];

    // Scan source, not expanded macros. Skip commented/literal examples and accept nested or multiline titles.
    private static void LatexContents(string path, string source, List<NavigationItem> items)
    {
        int line = 1, lineStart = 0, disabled = 0;
        for (int at = 0; at < source.Length;)
        {
            char token = source[at++];
            if (token == '\r' || token == '\n')
            {
                if (token == '\r' && at < source.Length && source[at] == '\n') at++;
                line++; lineStart = at; continue;
            }
            if (token == '%')
            {
                while (at < source.Length && source[at] is not ('\r' or '\n')) at++;
                continue;
            }
            if (token != '\\' || at == source.Length) continue;
            int commandStart = at - 1;
            if (!char.IsAsciiLetter(source[at])) { if (source[at] is not ('\r' or '\n')) at++; continue; }
            while (at < source.Length && char.IsAsciiLetter(source[at])) at++;
            string command = source[(commandStart + 1)..at];
            if (command == "iffalse" || (disabled > 0 && command.StartsWith("if", StringComparison.Ordinal))) { disabled++; continue; }
            if (disabled > 0) { if (command == "fi") disabled--; continue; }
            if (command is "verb" or "Verb")
            {
                if (at < source.Length && source[at] == '*') at++;
                if (at < source.Length && source[at] is not ('\r' or '\n'))
                {
                    char delimiter = source[at++];
                    while (at < source.Length && source[at] is not ('\r' or '\n') && source[at] != delimiter) at++;
                    if (at < source.Length && source[at] == delimiter) at++;
                }
                continue;
            }
            int cursor = at;
            if (command is "begin" or "end")
            {
                if (!ReadArgument(source, ref cursor, '{', '}', out string environment)) continue;
                if (environment == "document")
                {
                    if (command == "end") break;
                    items.Clear();
                }
                if (command == "begin" && environment is "verbatim" or "verbatim*" or "Verbatim" or "lstlisting" or "minted" or "comment")
                {
                    string close = "\\end{" + environment + "}";
                    int finish = source.IndexOf(close, cursor, StringComparison.Ordinal);
                    if (finish < 0) break;
                    cursor = finish + close.Length;
                }
            }
            else
            {
                int level = Array.IndexOf(Sections, command) + 1;
                if (level == 0) continue;
                SkipSpace(source, ref cursor);
                if (cursor < source.Length && source[cursor] == '*') cursor++;
                SkipSpace(source, ref cursor);
                if (cursor < source.Length && source[cursor] == '[' && !ReadArgument(source, ref cursor, '[', ']', out _)) continue;
                if (!ReadArgument(source, ref cursor, '{', '}', out string title)) continue;
                title = Regex.Replace(title, @"\s+", " ").Trim();
                if (title.Length > 0) items.Add(new(path, line, commandStart - lineStart, title, level));
            }
            while (at < cursor)
            {
                char c = source[at++];
                if (c is not ('\r' or '\n')) continue;
                if (c == '\r' && at < cursor && source[at] == '\n') at++;
                line++; lineStart = at;
            }
        }
    }

    private static void SkipSpace(string source, ref int at)
    {
        while (at < source.Length && char.IsWhiteSpace(source[at])) at++;
    }

    private static bool ReadArgument(string source, ref int at, char open, char close, out string value)
    {
        SkipSpace(source, ref at);
        value = "";
        if (at == source.Length || source[at] != open) return false;
        int start = ++at, depth = 1;
        while (at < source.Length)
        {
            char c = source[at++];
            if (c == '\\' && at < source.Length) { at++; continue; }
            if (c == '%') { while (at < source.Length && source[at] is not ('\r' or '\n')) at++; continue; }
            if (c == open) depth++;
            if (c != close || --depth != 0) continue;
            value = source[start..(at - 1)]; return true;
        }
        return false;
    }

    private static void TypstContents(string path, string source, List<NavigationItem> items)
    {
        using var reader = new StringReader(source);
        int lineNumber = 0, raw = 0, depth = 0;
        while (reader.ReadLine() is string line)
        {
            lineNumber++;
            var visible = new StringBuilder();
            for (int i = 0; i < line.Length;)
            {
                if (depth == 0 && line[i] == '`')
                {
                    int start = i++;
                    while (i < line.Length && line[i] == '`') i++;
                    if (raw == 0) raw = i - start;
                    else if (raw == i - start) raw = 0;
                    continue;
                }
                if (raw > 0) { i++; continue; }
                if (line.AsSpan(i).StartsWith("/*")) { depth++; i += 2; continue; }
                if (depth > 0 && line.AsSpan(i).StartsWith("*/")) { depth--; i += 2; continue; }
                if (depth > 0) { i++; continue; }
                if (line.AsSpan(i).StartsWith("//")) break;
                visible.Append(line[i++]);
            }
            string text = visible.ToString().Trim();
            int level = 0;
            while (level < text.Length && text[level] == '=') level++;
            if (level > 0 && level < text.Length && char.IsWhiteSpace(text[level]))
                items.Add(new(path, lineNumber, 0, text[level..].Trim(), level));
        }
    }
}
