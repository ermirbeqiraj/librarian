using Adapters.Docling;
using Application.Ports.Ingest;

namespace Tests.Ingest;

public sealed class DoclingReaderTests
{
    [Fact]
    public void The_placeholder_splits_the_markdown_into_numbered_pages()
    {
        var pages = DoclingReader.ToPages(
            "alpha\n<!-- page-break -->\n| a | b |\n| --- | --- |\n| 1 | 2 |\n<!-- page-break -->\ngamma");
        Assert.Equal([1, 2, 3], pages.Select(p => p.Number));
        Assert.Equal("alpha", pages[0].Markdown);
        Assert.Equal("| a | b |\n| --- | --- |\n| 1 | 2 |", pages[1].Markdown);
        Assert.Equal("gamma", pages[2].Markdown);
    }

    [Fact]
    public void Markdown_without_placeholders_is_one_page()
    {
        var pages = DoclingReader.ToPages("just text\nand more text");
        var page = Assert.Single(pages);
        Assert.Equal(1, page.Number);
        Assert.Equal("just text\nand more text", page.Markdown);
    }

    [Fact]
    public void Empty_markdown_is_no_pages_so_the_read_falls_back_to_ocr()
        => Assert.Empty(DoclingReader.ToPages(" \n "));

    [Fact]
    public void Page_content_is_kept_as_it_came_placeholders_and_tables_and_all()
    {
        var pages = DoclingReader.ToPages(
            "<!-- image -->\n<!-- page-break -->\n<!-- image -->\n\n| sconto (31 giorni) | -15,81 € |");
        Assert.Equal(2, pages.Count);
        Assert.Equal("<!-- image -->", pages[0].Markdown);
        Assert.Equal("<!-- image -->\n\n| sconto (31 giorni) | -15,81 € |", pages[1].Markdown);
    }
}
