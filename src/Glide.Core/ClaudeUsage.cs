using System.Text.Json;

namespace Glide.Core;

/// <summary>
/// Adds up Claude Code's token use for one day from its session logs (one JSON object per line,
/// under ~/.claude/projects). Each reply is logged once per content block with the same usage,
/// so replies are counted once, by message and request id.
/// </summary>
public sealed class ClaudeUsageTally(DateTimeOffset dayStart)
{
    private readonly HashSet<string> seen = [];
    private readonly HashSet<string> sessions = [];
    private readonly Dictionary<string, long> models = [];

    public DateTimeOffset DayStart { get; } = dayStart;
    public long Input { get; private set; }
    public long Output { get; private set; }
    public long CacheWrites { get; private set; }
    public long CacheReads { get; private set; }

    /// <summary>Every token, cache reads included, as Claude Code's own usage tools count them.</summary>
    public long Total => Input + Output + CacheWrites + CacheReads;

    /// <summary>How many Claude Code sessions replied today.</summary>
    public int Sessions => sessions.Count;

    /// <summary>Tokens per model (all kinds), busiest first.</summary>
    public IReadOnlyList<(string Model, long Tokens)> Models => [.. models.OrderByDescending(p => p.Value).Select(p => (p.Key, p.Value))];

    /// <summary>Counts one log line if it's a reply from <see cref="DayStart"/> onwards; anything else is ignored.</summary>
    public void Add(string line)
    {
        // Most lines aren't replies; skip them before parsing.
        if (!line.Contains("\"usage\"", StringComparison.Ordinal)) return;
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var type) || type.GetString() != "assistant"
                || !root.TryGetProperty("timestamp", out var timestamp) || !DateTimeOffset.TryParse(timestamp.GetString(), out var time) || time < DayStart
                || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                return;
            var id = message.TryGetProperty("id", out var messageId) ? messageId.GetString() : null;
            var request = root.TryGetProperty("requestId", out var requestId) ? requestId.GetString() : null;
            if ((id is not null || request is not null) && !seen.Add($"{id}:{request}")) return;
            long input = Count(usage, "input_tokens"), output = Count(usage, "output_tokens"),
                 writes = Count(usage, "cache_creation_input_tokens"), reads = Count(usage, "cache_read_input_tokens");
            Input += input;
            Output += output;
            CacheWrites += writes;
            CacheReads += reads;
            if (root.TryGetProperty("sessionId", out var session) && session.GetString() is { Length: > 0 } sessionId) sessions.Add(sessionId);
            // "<synthetic>" marks Claude Code's own placeholder replies, not a model.
            if (message.TryGetProperty("model", out var model) && model.GetString() is { Length: > 0 } name && !name.StartsWith('<'))
                models[name] = models.GetValueOrDefault(name) + input + output + writes + reads;
        }
        catch (JsonException)
        {
            // A line still being written, or not JSON.
        }
    }

    /// <summary>A model id as people say it: "claude-opus-5-5" is "Opus 5.5", "claude-sonnet-4-5-20250929" is "Sonnet 4.5".</summary>
    public static string ModelName(string id)
    {
        var words = new List<string>();
        var numbers = new List<string>();
        foreach (var part in id.Split('-', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Equals("claude", StringComparison.OrdinalIgnoreCase) || part.Length == 8 && part.All(char.IsAsciiDigit)) continue;
            if (part.All(char.IsAsciiDigit))
            {
                numbers.Add(part);
                continue;
            }
            if (numbers.Count > 0)
            {
                words.Add(string.Join('.', numbers));
                numbers.Clear();
            }
            words.Add(char.ToUpperInvariant(part[0]) + part[1..]);
        }
        if (numbers.Count > 0) words.Add(string.Join('.', numbers));
        return words.Count == 0 ? id : string.Join(' ', words);
    }

    private static long Count(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) ? count : 0;
}
