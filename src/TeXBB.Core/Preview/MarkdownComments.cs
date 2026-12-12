using Markdig;
using Markdig.Syntax;

namespace TeXBB.Core.Preview;

internal static class MarkdownComments
{
    private static readonly MarkdownPipeline LiteralPipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    // Mask whole-line comments without changing the offsets used for source navigation.
    // Use the Markdown parser to distinguish literal examples, including nested fenced blocks.
    public static string Mask(string source)
    {
        if (!source.Contains("<!--", StringComparison.Ordinal)) return source;
        var literals = Markdown.Parse(source, LiteralPipeline).Descendants<CodeBlock>()
            .Select(block => block.Span).ToArray();
        int nextLiteral = 0;
        char[]? masked = null;
        for (int start = 0; start < source.Length;)
        {
            int end = source.AsSpan(start).IndexOfAny('\r', '\n');
            end = end < 0 ? source.Length : start + end;
            var line = source.AsSpan(start, end - start).Trim();
            while (nextLiteral < literals.Length && literals[nextLiteral].End < start) nextLiteral++;
            if ((nextLiteral == literals.Length || literals[nextLiteral].Start >= end)
                && line.Length >= 7 && line.StartsWith("<!--") && line.EndsWith("-->"))
            {
                masked ??= source.ToCharArray();
                masked.AsSpan(start, end - start).Fill(' ');
            }
            start = end + 1;
            if (start < source.Length && source[end] == '\r' && source[start] == '\n') start++;
        }
        return masked == null ? source : new string(masked);
    }
}
