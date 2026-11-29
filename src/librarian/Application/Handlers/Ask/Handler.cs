using System.Diagnostics;
using System.Text.Json;
using Application.Domain;
using Application.Handlers.Retrieve;
using Application.Ports.Ask;
using Application.Ports.Retrieve;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Application.Handlers.Ask;

public static class AskTrace
{
    public const string SourceName = "Ask";
    public const string AskId = "librarian.ask_id";

    public static readonly ActivitySource Source = new(SourceName);
}

public sealed class AskHandler(
    ILogger<AskHandler> logger,
    LibrarianDbContext db,
    QueryRefiner refiner,
    ISql sql,
    IKeywordSearch keywordSearch,
    IVectorSearch vectorSearch,
    SectionSearch sectionSearch,
    [FromKeyedServices("askAgent")] AIAgent agent,
    IAskRunOptionsFactory runOptionsFactory,
    AskOptions options)
{
    public async Task<AskResult> AskAsync(string question, CancellationToken cancellationToken = default)
    {
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        var ct = bounded.Token;
        var id = Guid.NewGuid().ToString("N");
        using var activity = AskTrace.Source.StartActivity();
        activity?.SetTag(AskTrace.AskId, id);

        var refined = await refiner.RefineAsync(question, DateOnly.FromDateTime(DateTime.Now), ct);
        var run = new AskRun(db, sql, keywordSearch, vectorSearch, sectionSearch, agent, runOptionsFactory);
        var submitted = await run.RunAsync(refined, ct);
        var result = await CompleteAsync(id, question, refined, submitted, ct);
        logger.LogInformation("Ask {AskId} completed: {Status}, {Values} value(s), {Sources} source(s)",
            id, result.Status, result.Values.Count, result.Sources.Count);
        return result;
    }

    private async Task<AskResult> CompleteAsync(string id, string question, Refined refined, Submitted submitted, CancellationToken cancellationToken)
    {
        var sources = await SourcesAsync(submitted.Sources, cancellationToken);
        var result = new AskResult(
            id,
            question,
            AskStatuses.StatusOf(submitted.Status),
            submitted.Reasoning,
            [.. submitted.Values.Select(value => new AskedValue(value.Name, value.Value, value.Unit, value.Source))],
            sources,
            CompletedAt: null,
            Error: null);
        var row = Domain.Ask.Create(id, question, JsonSerializer.Serialize(refined, RefineJson.Options), DateTime.UtcNow);
        row.MarkCompleted(JsonSerializer.Serialize(result, AskJson.Options), DateTime.UtcNow);
        db.Asks.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return result with { CompletedAt = row.CompletedAt };
    }

    private async Task<List<AskedSource>> SourcesAsync(List<SubmittedSource> submitted, CancellationToken cancellationToken)
    {
        var documentIds = submitted.Select(source => source.DocumentId).Distinct().ToList();
        var sectionIds = submitted
            .Where(source => source.SectionId is not null)
            .Select(source => source.SectionId!.Value)
            .Distinct()
            .ToList();
        var sectionChars = await db.Set<Section>()
            .Where(s => sectionIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Text.Length, cancellationToken);
        var documentChars = await db.Set<Section>()
            .Where(s => documentIds.Contains(s.DocumentId))
            .GroupBy(s => s.DocumentId)
            .Select(g => new { DocumentId = g.Key, Chars = g.Sum(section => section.Text.Length) })
            .ToDictionaryAsync(x => x.DocumentId, x => x.Chars, cancellationToken);
        var sources = new List<AskedSource>();
        foreach (var source in submitted)
        {
            int? sectionSize = null, documentSize = null;
            if (source.SectionId is { } id)
            {
                sectionSize = sectionChars.GetValueOrDefault(id);
                documentSize = documentChars.GetValueOrDefault(source.DocumentId);
            }
            sources.Add(new AskedSource(
                source.Id,
                source.DocumentId,
                source.Kind,
                source.Section,
                source.SectionId,
                source.Quote,
                sectionSize,
                documentSize));
        }
        return sources;
    }
}
