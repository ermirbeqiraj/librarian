using Application.Handlers.Ingest;
using Application.Ports.Ingest;

namespace Tests.Ingest;

public sealed class ReaderFailureTests
{
    [Fact]
    public void Null_or_empty_read_is_a_failure()
    {
        Assert.True(ReaderFailure.IsFailure(null));
        Assert.True(ReaderFailure.IsFailure([]));
        Assert.True(ReaderFailure.IsFailure([new Page(1, "")]));
    }

    [Fact]
    public void A_read_of_only_picture_placeholders_is_a_failure()
    {
        Assert.True(ReaderFailure.IsFailure([new Page(1, "<!-- image -->"), new Page(2, " <!-- image --> ")]));
        Assert.True(ReaderFailure.IsFailure([new Page(1, "<!-- image -->\n\n<!-- image -->")]));
    }

    [Fact]
    public void A_short_read_with_text_is_not_a_failure()
    {
        var receipt = new List<Page> { new(1, "Total: 12,00 €") };
        Assert.False(ReaderFailure.IsFailure(receipt));

        var partlyScanned = new List<Page> { new(1, "<!-- image -->"), new(2, "Paid: 12,00 €") };
        Assert.False(ReaderFailure.IsFailure(partlyScanned));
    }
}
