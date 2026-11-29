namespace Application.Handlers.Store;

internal static class MarkdownTable
{
    public static bool IsTable(string block)
    {
        var lines = block.Split('\n');
        return lines.Length >= 2
            && lines[0].TrimStart().StartsWith('|')
            && lines[1].Contains("---");
    }
}
