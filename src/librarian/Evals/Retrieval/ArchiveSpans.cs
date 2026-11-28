using System.Text;
using System.Text.Json;
using ZstdSharp;

namespace Evals.Retrieval;

internal static class ArchiveSpans
{
    private static readonly TimeSpan Cap = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BetweenReads = TimeSpan.FromSeconds(2);

    public static async Task<Dictionary<string, List<string>>> ReadAsync(string archive, IReadOnlyCollection<string> askIds)
    {
        var wanted = askIds.ToHashSet();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Dictionary<string, List<string>> byAsk;

        do
        {
            byAsk = Read(archive, wanted);
            if (byAsk.Count == wanted.Count)
                return byAsk;
            await Task.Delay(BetweenReads);
        }
        while (watch.Elapsed < Cap);
        Console.Error.WriteLine(
            $"no spans in the archive for {wanted.Count - byAsk.Count} ask(s) after {(int)Cap.TotalSeconds}s");

        return byAsk;
    }

    private static Dictionary<string, List<string>> Read(string archive, HashSet<string> wanted)
    {
        var lines = new List<string>();

        foreach (var file in Directory.EnumerateFiles(archive, "otel.json*").Order(StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);

            while (TryFrame(stream, out var frame))
                lines.AddRange(Decompressed(frame).Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }

        var traceToAsk = new Dictionary<string, string>();
        foreach (var line in lines)
        {
            if (!line.Contains("librarian.ask_id", StringComparison.Ordinal))
                continue;
            using var doc = JsonDocument.Parse(line);

            foreach (var span in Spans(doc.RootElement))
            {
                var askId = AskId(span);
                if (askId is not null && wanted.Contains(askId))
                    traceToAsk[span.GetProperty("traceId").GetString()!] = askId;
            }
        }
        if (traceToAsk.Count == 0)
            return [];

        var collected = new Dictionary<string, List<(long Start, string Json)>>();
        foreach (var line in lines)
        {
            if (!HasTrace(line, traceToAsk.Keys))
                continue;
            using var doc = JsonDocument.Parse(line);

            foreach (var span in Spans(doc.RootElement))
                if (traceToAsk.TryGetValue(span.GetProperty("traceId").GetString()!, out var askId))
                {
                    if (!collected.TryGetValue(askId, out var spans))
                        collected[askId] = spans = [];
                    spans.Add((Nanos(span, "startTimeUnixNano"), Project(span)));
                }
        }

        return collected.ToDictionary(pair => pair.Key, pair => pair.Value
            .OrderBy(span => span.Start)
            .Select(span => span.Json)
            .ToList());
    }

    private static bool HasTrace(string line, IEnumerable<string> traceIds)
        => traceIds.Any(id => line.Contains(id, StringComparison.Ordinal));

    private static IEnumerable<JsonElement> Spans(JsonElement record)
    {
        foreach (var resource in Array(record, "resourceSpans"))
            foreach (var scope in Array(resource, "scopeSpans"))
                foreach (var span in Array(scope, "spans"))
                    yield return span;
    }

    private static IEnumerable<JsonElement> Array(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Array
            ? value.EnumerateArray()
            : [];

    private static bool TryFrame(FileStream stream, out byte[] frame)
    {
        var header = new byte[4];
        var read = 0;

        while (read < 4)
        {
            var got = stream.Read(header, read, 4 - read);
            if (got == 0)
                break;
            read += got;
        }
        frame = [];
        if (read < 4)
            return false;
        var size = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header);
        if (size <= 0 || stream.Length - stream.Position < size)
            return false;

        frame = new byte[size];
        stream.ReadExactly(frame);

        return true;
    }

    private static string Decompressed(byte[] frame)
    {
        using var input = new MemoryStream(frame);
        using var zstd = new DecompressionStream(input);
        using var output = new MemoryStream();

        zstd.CopyTo(output);

        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static string? AskId(JsonElement span)
    {
        if (!span.TryGetProperty("attributes", out var attributes))
            return null;
        foreach (var attribute in attributes.EnumerateArray())
            if (attribute.TryGetProperty("key", out var key) && key.GetString() == "librarian.ask_id"
                && attribute.TryGetProperty("value", out var value)
                && value.TryGetProperty("stringValue", out var text))
                return text.GetString();

        return null;
    }

    private static long Nanos(JsonElement span, string name)
        => span.TryGetProperty(name, out var value) && long.TryParse(value.GetString(), out var nanos)
            ? nanos
            : 0;

    private static string Project(JsonElement span)
    {
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);

        writer.WriteStartObject();
        writer.WriteString("name", span.GetProperty("name").GetString());
        writer.WriteString("kind", Kind(span.TryGetProperty("kind", out var kind) ? kind.GetInt32() : 0));
        writer.WriteString("spanId", span.GetProperty("spanId").GetString());
        if (span.TryGetProperty("parentSpanId", out var parent))
            writer.WriteString("parentId", parent.GetString());
        else
            writer.WriteNull("parentId");
        writer.WriteString("startedAt", FromNanos(Nanos(span, "startTimeUnixNano")));
        writer.WriteNumber("ms", (Nanos(span, "endTimeUnixNano") - Nanos(span, "startTimeUnixNano")) / 1_000_000);
        WriteAttributes(writer, span, "attributes");
        writer.WriteStartArray("events");

        foreach (var anEvent in Array(span, "events"))
        {
            writer.WriteStartObject();
            writer.WriteString("name", anEvent.GetProperty("name").GetString());
            WriteAttributes(writer, anEvent, "attributes");
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteAttributes(Utf8JsonWriter writer, JsonElement element, string name)
    {
        writer.WritePropertyName(name);
        writer.WriteStartObject();

        foreach (var attribute in Array(element, name))
        {
            if (!attribute.TryGetProperty("key", out var key))
                continue;
            writer.WritePropertyName(key.GetString()!);
            if (attribute.TryGetProperty("value", out var value))
                WriteValue(writer, value);
            else
                writer.WriteNullValue();
        }
        writer.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter writer, JsonElement value)
    {
        foreach (var typed in value.EnumerateObject())
        {
            switch (typed.Name)
            {
                case "stringValue":
                    writer.WriteStringValue(typed.Value.GetString());
                    return;
                case "intValue" when typed.Value.ValueKind is JsonValueKind.String:
                    writer.WriteNumberValue(long.Parse(typed.Value.GetString()!));
                    return;
                case "doubleValue":
                    writer.WriteNumberValue(typed.Value.GetDouble());
                    return;
                case "boolValue":
                    writer.WriteBooleanValue(typed.Value.GetBoolean());
                    return;
            }
        }
        writer.WriteNullValue();
    }

    private static string Kind(int kind) => kind switch
    {
        1 => "Internal",
        2 => "Server",
        3 => "Client",
        4 => "Producer",
        5 => "Consumer",
        _ => "Unspecified",
    };

    private static string FromNanos(long nanos)
        => DateTime.UnixEpoch.AddTicks(nanos / 100).ToString("O");
}
