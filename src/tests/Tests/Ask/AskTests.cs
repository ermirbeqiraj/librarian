using Adapters.Postgres;
using Application.Handlers.Ask;
using Microsoft.Extensions.AI;

namespace Tests.Ask;

public sealed class AskTests
{
    [Fact]
    public void The_sql_is_wrapped_as_a_capped_subquery()
    {
        Assert.Equal(
            "SELECT * FROM (\nSELECT kind FROM documents\n) AS q LIMIT 201",
            PostgresSql.Wrapped("SELECT kind FROM documents"));
        Assert.Equal(
            "SELECT * FROM (\nSELECT kind FROM documents\n) AS q LIMIT 201",
            PostgresSql.Wrapped(" SELECT kind FROM documents; "));
    }

    [Fact]
    public void The_get_section_tool_names_its_argument_as_the_texts_say()
    {
        static Task<string> GetSection(long sectionId) => Task.FromResult("{}");
        var tool = AIFunctionFactory.Create(GetSection, new AIFunctionFactoryOptions
        {
            Name = "get_section",
            Description = "Reads one section whole.",
            SerializerOptions = AskJson.Options,
        });
        Assert.Equal("get_section", tool.Name);
        Assert.Contains("sectionId", tool.JsonSchema.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_query_fuel_builds_its_filters()
    {
        var filters = AskRun.Filters([1, 2], "2025-01-01", "2025-12-31");
        Assert.Equal(new DateOnly(2025, 1, 1), filters!.Period!.From);
        Assert.Equal(new DateOnly(2025, 12, 31), filters.Period.To);
        Assert.Equal([1L, 2L], filters.DocumentIds);

        Assert.Null(AskRun.Filters(null, null, null)!.Period);
    }

    [Fact]
    public void A_bad_day_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => AskRun.Filters(null, "2025-3-15", null));
        Assert.Throws<ArgumentException>(() => AskRun.Filters(null, "mare", null));
    }

    [Fact]
    public void The_status_names_are_the_wire_ones()
    {
        Assert.Equal(AskStatus.Found, AskStatuses.StatusOf("found"));
        Assert.Equal(AskStatus.Partial, AskStatuses.StatusOf("partial"));
        Assert.Equal(AskStatus.NotFound, AskStatuses.StatusOf("not_found"));
        Assert.Equal("found", AskStatuses.Wire(AskStatus.Found));
        Assert.Equal("not_found", AskStatuses.Wire(AskStatus.NotFound));
        Assert.Throws<ArgumentException>(() => AskStatuses.StatusOf("maybe"));
    }
}
