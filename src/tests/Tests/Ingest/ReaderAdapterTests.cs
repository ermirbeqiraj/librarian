using System.Text;
using Adapters;
using Application.Handlers.Ingest;
using Application.Ports.Ingest;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Tests.Ingest;

public sealed class ReaderAdapterTests
{
    private static (ServiceProvider Provider, LibrarianOptions Paths) Build()
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(Path.Combine(FindSolutionRoot(), "librarian", "Ingest"))
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        var paths = config.GetSection("Librarian").Get<LibrarianOptions>() ?? new LibrarianOptions();
        var ingest = config.GetSection("Ingest").Get<IngestOptions>() ?? new IngestOptions();
        var mistral = config.GetSection("Mistral").Get<MistralOptions>() ?? new MistralOptions();
        paths.Validate();
        ingest.Validate();
        mistral.Validate();
 var services = new ServiceCollection();
        services.AddLogging();
        services.AddLibrarianAdapters(paths, ingest, mistral);
        return (services.BuildServiceProvider(), paths);
    }

    [Fact]
    public async Task Docling_reads_a_document_to_markdown_pages()
    {
        var (provider, paths) = Build();
        await using var _ = provider.ConfigureAwait(false);
        var reader = provider.GetRequiredKeyedService<IDocumentReader>("doclingReader");
        var pages = await reader.ReadAsync(Document(paths), CancellationToken.None);
        Assert.NotEmpty(pages);
        Assert.All(pages, p => Assert.True(p.Number >= 1));
        Assert.True(pages.Sum(p => p.Markdown.Length) > 0);
    }

    [Fact]
    public async Task Mistral_ocr_reads_a_document_to_markdown_pages()
    {
        var (provider, paths) = Build();
        await using var _ = provider.ConfigureAwait(false);
        var reader = provider.GetRequiredKeyedService<IDocumentReader>("ocrReader");
        var pages = await reader.ReadAsync(Document(paths), CancellationToken.None);
        Assert.NotEmpty(pages);
        Assert.True(pages.Sum(p => p.Markdown.Length) > 0);
    }

    [Fact]
    public async Task Docling_splits_a_two_page_pdf_on_the_placeholder()
    {
        var (provider, _) = Build();
        await using var _ = provider.ConfigureAwait(false);
        var reader = provider.GetRequiredKeyedService<IDocumentReader>("doclingReader");
        var path = Path.Combine(Path.GetTempPath(), $"docling-pages-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, TwoPagePdf("PAGE ONE MARKER A1", "PAGE TWO MARKER B2"));
        try
        {
            var pages = await reader.ReadAsync(path, CancellationToken.None);
            Assert.Equal([1, 2], pages.Select(p => p.Number));
            Assert.Contains("A1", pages[0].Markdown);
            Assert.Contains("B2", pages[1].Markdown);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] TwoPagePdf(string pageOne, string pageTwo)
    {
        var contents = new[]
        {
            $"BT /F1 24 Tf 72 700 Td ({pageOne}) Tj ET",
            $"BT /F1 24 Tf 72 700 Td ({pageTwo}) Tj ET"
        };
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 5 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 7 0 R >> >> /Contents 4 0 R >>",
            $"<< /Length {contents[0].Length} >>\nstream\n{contents[0]}\nendstream",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 7 0 R >> >> /Contents 6 0 R >>",
            $"<< /Length {contents[1].Length} >>\nstream\n{contents[1]}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new int[objects.Length];
        for (var index = 0; index < objects.Length; index++)
        {
            offsets[index] = Encoding.ASCII.GetByteCount(pdf.ToString());
            pdf.Append($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static string Document(LibrarianOptions paths)
        => Directory.GetFiles(paths.DocumentsPath, "*.pdf").OrderBy(p => p, StringComparer.Ordinal).First();

    private static string FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "librarian.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("librarian.slnx not found above the test output.");
    }
}
