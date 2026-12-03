using System.Text.Json;

namespace Glide.Core;

/// <summary>
/// A Claude subscription's usage limits as Claude Code's /usage shows them: how much of each window
/// is used and when it resets. Read from the response of the endpoint Claude Code itself calls, which
/// isn't a documented API, so every field is optional and unknown ones are ignored.
/// </summary>
public sealed record ClaudePlan(IReadOnlyList<ClaudePlan.Limit> Limits, ClaudePlan.Extra? ExtraUsage = null)
{
    /// <summary>Paying for use past the plan's limits, when it's on: how much of the monthly cap is used, 0…100, if the response says.</summary>
    public sealed record Extra(bool Enabled, double? Used);

    /// <param name="Window">"five_hour", "seven_day", "seven_day_opus", "seven_day_sonnet"…, as the response names it.</param>
    /// <param name="Used">Percent used, 0…100.</param>
    public sealed record Limit(string Window, double Used, DateTimeOffset? ResetsAt);

    public Limit? FiveHour => Limits.FirstOrDefault(l => l.Window == "five_hour");
    public Limit? Week => Limits.FirstOrDefault(l => l.Window == "seven_day");

    /// <summary>The fullest window, for warning colors.</summary>
    public double MostUsed => Limits.Count == 0 ? 0 : Limits.Max(l => l.Used);

    /// <summary>Every top-level object with a numeric "utilization" is a window; null when the response has none.</summary>
    public static ClaudePlan? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            var limits = new List<Limit>();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                // Extra usage has a utilization too, of a monthly cap rather than a window.
                if (property.Name == "extra_usage" || property.Value.ValueKind != JsonValueKind.Object
                    || !property.Value.TryGetProperty("utilization", out var utilization) || utilization.ValueKind != JsonValueKind.Number)
                    continue;
                DateTimeOffset? resets = property.Value.TryGetProperty("resets_at", out var at) && at.ValueKind == JsonValueKind.String
                                         && DateTimeOffset.TryParse(at.GetString(), out var time) ? time : null;
                limits.Add(new Limit(property.Name, Math.Clamp(utilization.GetDouble(), 0, 100), resets));
            }
            Extra? extra = null;
            if (document.RootElement.TryGetProperty("extra_usage", out var extraUsage) && extraUsage.ValueKind == JsonValueKind.Object)
            {
                var enabled = extraUsage.TryGetProperty("is_enabled", out var on) && on.ValueKind == JsonValueKind.True;
                double? used = extraUsage.TryGetProperty("utilization", out var share) && share.ValueKind == JsonValueKind.Number ? Math.Clamp(share.GetDouble(), 0, 100) : null;
                extra = new Extra(enabled, used);
            }
            return limits.Count == 0 ? null : new ClaudePlan(limits, extra);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The access token Claude Code saved when you signed in, and when it expires; null when it's not signed in with a Claude account.</summary>
    public static (string Token, DateTimeOffset? Expires, string? Subscription)? ReadCredentials(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("claudeAiOauth", out var oauth) || oauth.ValueKind != JsonValueKind.Object
                || !oauth.TryGetProperty("accessToken", out var token) || token.GetString() is not { Length: > 0 } accessToken)
                return null;
            DateTimeOffset? expires = oauth.TryGetProperty("expiresAt", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var ms)
                ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
            var subscription = oauth.TryGetProperty("subscriptionType", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null;
            return (accessToken, expires, subscription);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
