using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Application.Domain;
using Application.Handlers.Retrieve;
using Application.Ports.Ask;
using Application.Ports.Retrieve;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.EntityFrameworkCore;

namespace Application.Handlers.Ask;

public sealed class AskRun(
    LibrarianDbContext db,
    ISql sql,
    IKeywordSearch keywordSearch,
    IVectorSearch vectorSearch,
    SectionSearch sectionSearch,
    AIAgent agent,
    IAskRunOptionsFactory runOptionsFactory)
{
    public const int Limit = 10;
    public const int MaxLimit = 50;
    public const string Submit = "submit";
    public const string Nudge = "This is the last round: call `submit` now with what you have found.";

    private CancellationToken token;
    private string question = null!;
    private readonly HashSet<long> seen = [];
    private readonly HashSet<long> fullSeen = [];
    private Submitted? submitted;

    public async Task<Submitted> RunAsync(Refined refined, CancellationToken cancellationToken)
    {
        token = cancellationToken;
        question = refined.UserQuery;
        var submit = AIFunctionFactory.Create(SubmitResult, new AIFunctionFactoryOptions { Name = Submit, Description = ToolText.Submit(), SerializerOptions = AskJson.Options });
        var tools = new List<AITool>
        {
            AIFunctionFactory.Create(RunSqlAsync, new AIFunctionFactoryOptions { Name = "sql", Description = ToolText.Sql(), SerializerOptions = AskJson.Options }),
            AIFunctionFactory.Create(GetSectionAsync, new AIFunctionFactoryOptions { Name = "get_section", Description = ToolText.GetSection(), SerializerOptions = AskJson.Options }),
            AIFunctionFactory.Create(KeywordAsync, new AIFunctionFactoryOptions { Name = "keyword_search", Description = ToolText.KeywordSearch(), SerializerOptions = AskJson.Options }),
            AIFunctionFactory.Create(VectorAsync, new AIFunctionFactoryOptions { Name = "vector_search", Description = ToolText.VectorSearch(), SerializerOptions = AskJson.Options }),
            submit,
        };
        var runOptions = await runOptionsFactory.CreateAsync(tools, token);
        var session = await agent.CreateSessionAsync(token);
        var run = await agent.RunAsync(new ChatMessage(ChatRole.User, JsonSerializer.Serialize(refined, RefineJson.Options)), session, runOptions, token);
        if (submitted is not null)
            return submitted;
        // The rounds are gone without a submit: one raw call forces it, and we invoke submit
        // ourselves — there is no loop behind the call to force it a second time.
        var history = new List<ChatMessage>(run.Messages) { new(ChatRole.User, Nudge) };
        var forced = await runOptionsFactory.ForceSubmitAsync(history, submit, token);
        if (!forced)
            throw new InvalidOperationException("The ask agent ended without calling submit.");
        return submitted!;
    }

    private async Task<string> RunSqlAsync(string query)
    {
        // FICC runs the loop silently; the tools speak for it in the trace instead.
        using var tool = AskTrace.Source.StartActivity("execute_tool sql");
        tool?.SetTag("arguments", query);
        return JsonSerializer.Serialize(await sql.RunAsync(query, token), AskJson.Options);
    }

    private async Task<string> GetSectionAsync(long sectionId)
    {
        using var tool = AskTrace.Source.StartActivity("execute_tool get_section");
        tool?.SetTag("section_id", sectionId);
        if (fullSeen.Contains(sectionId))
            return JsonSerializer.Serialize(new AskedSeen(sectionId, AlreadyReturned: true), AskJson.Options);
        var section = await (from s in db.Set<Section>()
            join d in db.Documents on s.DocumentId equals d.Id
            where s.Id == sectionId
            select new
            {
                s.Id,
                s.DocumentId,
                s.Heading,
                s.Text,
                d.Kind,
                d.ValidityStart,
                d.ValidityEnd,
                Issuer = db.Set<Field>()
                    .Where(f => f.Name == "issuer" && f.DocumentId == d.Id)
                    .Select(f => f.Value)
                    .FirstOrDefault(),
            })
            .FirstOrDefaultAsync(token);
        if (section is null)
            return JsonSerializer.Serialize(new AskedSectionError($"no section {sectionId}: the ids come from sql or search"), AskJson.Options);
        fullSeen.Add(sectionId);
        seen.Add(sectionId);
        return JsonSerializer.Serialize(new AskedHit(
            section.Id,
            section.DocumentId,
            section.Kind,
            string.IsNullOrEmpty(section.Issuer) ? null : section.Issuer,
            new Validity(section.ValidityStart, section.ValidityEnd),
            section.Heading,
            section.Text), AskJson.Options);
    }

    private async Task<string> KeywordAsync(string query, List<long>? documentIds = null, string? from = null, string? to = null, int limit = Limit)
    {
        using var tool = AskTrace.Source.StartActivity("execute_tool keyword_search");
        ToolTags(tool, query, documentIds, from, to, limit);
        var hits = await keywordSearch.SearchAsync(query, Filters(documentIds, from, to), Math.Clamp(limit, 1, MaxLimit), cancellationToken: token);
        return JsonArray.Of(await sectionSearch.HitsAsync(hits, query, seen, cancellationToken: token));
    }

    private async Task<string> VectorAsync(string query, List<long>? documentIds = null, string? from = null, string? to = null, int limit = Limit)
    {
        using var tool = AskTrace.Source.StartActivity("execute_tool vector_search");
        ToolTags(tool, query, documentIds, from, to, limit);
        var hits = await vectorSearch.SearchAsync(query, Filters(documentIds, from, to), Math.Clamp(limit, 1, MaxLimit), cancellationToken: token);
        return JsonArray.Of(await sectionSearch.HitsAsync(hits, query, seen, cancellationToken: token));
    }

    private string SubmitResult(string status, List<SubmittedValue> values, List<SubmittedSource> sources, string reasoning)
    {
        using var tool = AskTrace.Source.StartActivity("execute_tool submit");
        AskStatuses.StatusOf(status);
        if (string.IsNullOrWhiteSpace(reasoning))
            throw new ArgumentException("The reasoning is required: say how you reached the verdict.");
        submitted = new Submitted(question, status, reasoning, values, sources);
        return "ok";
    }

    private static void ToolTags(Activity? tool, string query, List<long>? documentIds, string? from, string? to, int limit)
    {
        if (tool is null)
            return;
        tool.SetTag("arguments", query);
        if (documentIds is not null)
            tool.SetTag("document_ids", string.Join(',', documentIds));
        if (from is not null)
            tool.SetTag("from", from);
        if (to is not null)
            tool.SetTag("to", to);
        tool.SetTag("limit", limit);
    }

    public static SearchFilters? Filters(List<long>? documentIds, string? from, string? to)
    {
        Period? period = null;
        if (from is not null || to is not null)
        {
            DateOnly? start = from is null ? null : Day(from, "from");
            DateOnly? end = to is null ? null : Day(to, "to");
            period = new Period(start, end);
        }
        return new SearchFilters(period, null, documentIds);
    }

    public static DateOnly Day(string value, string name)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : throw new ArgumentException($"The {name} '{value}' is not an ISO day (yyyy-MM-dd).");
}
