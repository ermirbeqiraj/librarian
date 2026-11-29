using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Application.Ports.Ingest;

namespace Adapters.Docling;

public sealed class DoclingReader(IHttpClientFactory httpClientFactory) : IDocumentReader
{
    private const string PageBreak = "<!-- page-break -->";

    public async Task<IReadOnlyList<Page>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient("doclingReader");
        using var content = new MultipartFormDataContent();
        await using var stream = File.OpenRead(path);
        using var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(fileContent, "files", Path.GetFileName(path));
        content.Add(new StringContent("md"), "to_formats");
        content.Add(new StringContent("false"), "do_ocr");
        content.Add(new StringContent(PageBreak), "md_page_break_placeholder");

        using var response = await client.PostAsync("v1/convert/file", content, cancellationToken);
        response.EnsureSuccessStatusCode();
        var payload = await JsonNode.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("docling-serve returned an empty response.");
        var markdown = payload["document"]?["md_content"]?.GetValue<string>()
            ?? throw new InvalidOperationException("docling-serve returned no md_content.");
        return ToPages(markdown);
    }

    public static IReadOnlyList<Page> ToPages(string markdown)
        => markdown.Trim().Length == 0
            ? []
            : markdown.Split(PageBreak).Select((page, index) => new Page(index + 1, page.Trim())).ToList();
}
