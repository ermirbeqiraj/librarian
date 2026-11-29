using Application.Ports.Ingest;

namespace Application.Handlers.Ingest;

public static class ReaderFailure
{
    private const string ImagePlaceholder = "<!-- image -->";

    public static bool IsFailure(IReadOnlyList<Page>? pages)
    {
        if (pages is null || pages.Count == 0)
            return true;
        return pages.Sum(p => p.Markdown.Replace(ImagePlaceholder, "").Trim().Length) == 0;
    }
}
