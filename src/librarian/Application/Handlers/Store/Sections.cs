using System.Text.RegularExpressions;

namespace Application.Handlers.Store;

public static partial class Sections
{
    public const int ProseLimit = 2000;

    [GeneratedRegex(@"^#+\s+(.+)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^!\[[^\]]*\]\([^)]*\)$")]
    private static partial Regex Image();

    public static List<(string Heading, string Text)> FromMarkdown(string markdown)
    {
        var sections = new List<(string Heading, string Text)>();
        var seen = new HashSet<string>();
        var heading = "";
        var lines = new List<string>();
        foreach (var line in markdown.Split('\n'))
        {
            var trimmed = line.Trim();
            var match = Heading().Match(trimmed);
            if (match.Success && !seen.Contains(match.Groups[1].Value.Trim()))
            {
                Flush(sections, heading, lines);
                heading = match.Groups[1].Value.Trim();
                seen.Add(heading);
                lines = [];
            }
            else if (!Image().Match(trimmed).Success)
            {
                lines.Add(line);
            }
        }
        Flush(sections, heading, lines);
        return sections;
    }

    private static void Flush(List<(string Heading, string Text)> sections, string heading, List<string> lines)
    {
        var text = string.Join("\n", lines).Trim();
        if (text.Length == 0)
            return;
        var prose = new List<string>();
        var size = 0;
        foreach (var block in text.Split("\n\n"))
        {
            var piece = block.Trim();
            if (piece.Length == 0)
                continue;
            if (MarkdownTable.IsTable(piece))
            {
                if (prose.Count > 0)
                {
                    sections.Add((heading, string.Join("\n\n", prose)));
                    prose.Clear();
                    size = 0;
                }
                sections.Add((heading, piece));
                continue;
            }
            if (size > 0 && size + 2 + piece.Length > ProseLimit)
            {
                sections.Add((heading, string.Join("\n\n", prose)));
                prose.Clear();
                size = 0;
            }
            size = size == 0 ? piece.Length : size + 2 + piece.Length;
            prose.Add(piece);
        }
        if (prose.Count > 0)
            sections.Add((heading, string.Join("\n\n", prose)));
    }
}
