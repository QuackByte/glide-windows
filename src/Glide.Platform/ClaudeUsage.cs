using System.Net;
using System.Net.Http.Headers;
using Glide.Core;

namespace Glide.Platform;

/// <summary>
/// Claude usage for the top bar, from two places on this PC:
/// <list type="bullet">
/// <item>Your plan's limits (5-hour, weekly), using the sign-in Claude Code saved in
/// %USERPROFILE%\.claude\.credentials.json. Glide sends that token only to Anthropic, the same request
/// Claude Code's /usage makes, and never renews or changes it: renewing would sign Claude Code out.</item>
/// <item>Today's tokens, from Claude Code's logs in %USERPROFILE%\.claude\projects, read only where
/// they grew since the last look. These never leave the PC.</item>
/// </list>
/// The folder is CLAUDE_CONFIG_DIR instead when that's set.
/// </summary>
public sealed class ClaudeUsage
{
    /// <summary>Why the plan's limits aren't showing.</summary>
    public enum PlanState { Unknown, Ok, NotSignedIn, SignInExpired, Unavailable }

    public sealed record Snapshot(ClaudePlan? Plan, PlanState State, string? Subscription, DateTimeOffset? PlanReadAt,
                                  (long Total, long Input, long Output, long CacheWrites, long CacheReads)? Today,
                                  int Sessions = 0, IReadOnlyList<(string Model, long Tokens)>? Models = null);

    private const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    /// <summary>The limits change slowly and the endpoint is rate limited: ask every five minutes at most.</summary>
    private static readonly TimeSpan PlanInterval = TimeSpan.FromMinutes(5);
    private static readonly HttpClient http = CreateClient();

    private readonly object gate = new();
    private ClaudeUsageTally tally = new(Today());
    private readonly Dictionary<string, long> offsets = new(StringComparer.OrdinalIgnoreCase);
    private ClaudePlan? plan;
    private PlanState state;
    private string? subscription;
    private DateTimeOffset? planReadAt;
    private DateTimeOffset nextPlanRead = DateTimeOffset.MinValue;

    public Snapshot Latest { get; private set; } = new(null, PlanState.Unknown, null, null, null);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Glide", Updater.Current.ToString(3)));
        return client;
    }

    private static DateTimeOffset Today() => new(DateTime.Today);

    /// <summary>
    /// Where a Claude app is installed, for its icon: the Claude desktop app, else Claude Code's
    /// claude.exe (native installer, WinGet or anywhere on PATH). Null when there's neither.
    /// </summary>
    public static string? AppPath()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] known =
        [
            Path.Combine(local, "AnthropicClaude", "claude.exe"),
            Path.Combine(local, "Programs", "Claude", "Claude.exe"),
            Path.Combine(home, ".local", "bin", "claude.exe"),
        ];
        foreach (var path in known)
            if (File.Exists(path)) return path;
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var path = Path.Combine(directory.Trim('"'), "claude.exe");
                if (File.Exists(path)) return path;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    private static string ConfigDirectory()
    {
        var config = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        return string.IsNullOrWhiteSpace(config)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude")
            : config.Split(',')[0].Trim();
    }

    /// <summary>Reads new log lines, and the plan's limits when they're due. Slow; run it off the UI thread.</summary>
    public async Task RefreshAsync()
    {
        var root = ConfigDirectory();
        bool planDue;
        lock (gate)
        {
            ReadLogs(Path.Combine(root, "projects"));
            planDue = DateTimeOffset.Now >= nextPlanRead;
        }
        if (planDue) await ReadPlanAsync(Path.Combine(root, ".credentials.json"));
        lock (gate)
        {
            var hasLogs = Directory.Exists(Path.Combine(root, "projects"));
            Latest = new Snapshot(plan, state, subscription, planReadAt,
                hasLogs ? (tally.Total, tally.Input, tally.Output, tally.CacheWrites, tally.CacheReads) : null,
                tally.Sessions, tally.Models);
        }
    }

    private async Task ReadPlanAsync(string credentialsPath)
    {
        (PlanState State, ClaudePlan? Plan, TimeSpan Retry) result;
        string? kind = null;
        try
        {
            var credentials = File.Exists(credentialsPath) ? ClaudePlan.ReadCredentials(await File.ReadAllTextAsync(credentialsPath)) : null;
            if (credentials is not var (token, expires, type))
            {
                result = (PlanState.NotSignedIn, null, TimeSpan.FromMinutes(1));
            }
            else if (expires is { } until && until <= DateTimeOffset.UtcNow)
            {
                // Claude Code renews it the next time it runs; look again soon.
                kind = type;
                result = (PlanState.SignInExpired, null, TimeSpan.FromMinutes(1));
            }
            else
            {
                kind = type;
                using var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("anthropic-beta", "oauth-2025-04-20");
                using var response = await http.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                result = response.StatusCode switch
                {
                    HttpStatusCode.OK when ClaudePlan.Parse(body) is { } parsed => (PlanState.Ok, parsed, PlanInterval),
                    HttpStatusCode.OK => (PlanState.Unavailable, null, TimeSpan.FromMinutes(30)),
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => (PlanState.SignInExpired, null, TimeSpan.FromMinutes(2)),
                    HttpStatusCode.TooManyRequests => (state, plan, TimeSpan.FromMinutes(15)),
                    _ => (PlanState.Unavailable, plan, TimeSpan.FromMinutes(10)),
                };
                if (result.State != PlanState.Ok)
                    Log.Info($"Claude plan usage: HTTP {(int)response.StatusCode}{(response.StatusCode == HttpStatusCode.OK ? " with no limits in it" : "")}");
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            Log.Debug($"Couldn't read the Claude plan's usage: {e.Message}");
            result = (PlanState.Unavailable, plan, TimeSpan.FromMinutes(5));
        }
        lock (gate)
        {
            if (result.State != state) Log.Info($"Claude plan usage: {result.State}{(kind is null ? "" : $" ({kind})")}");
            state = result.State;
            plan = result.Plan;
            subscription = kind;
            if (result.State == PlanState.Ok) planReadAt = DateTimeOffset.Now;
            nextPlanRead = DateTimeOffset.Now + result.Retry;
        }
    }

    private void ReadLogs(string directory)
    {
        if (!Directory.Exists(directory)) return;
        if (tally.DayStart != Today())
        {
            tally = new ClaudeUsageTally(Today());
            offsets.Clear();
        }
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.jsonl", SearchOption.AllDirectories))
            {
                try
                {
                    // Logs untouched since before today hold nothing from today.
                    if (File.GetLastWriteTime(file) < tally.DayStart.LocalDateTime) continue;
                    ReadNew(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Debug($"Couldn't read Claude Code's logs: {e.Message}");
        }
    }

    private void ReadNew(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = offsets.GetValueOrDefault(file);
        if (start > stream.Length) start = 0;
        if (start == stream.Length) return;
        stream.Position = start;
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        var text = reader.ReadToEnd();
        // A line still being written is read next time.
        var end = text.LastIndexOf('\n');
        if (end < 0) return;
        foreach (var line in text[..end].Split('\n'))
            tally.Add(line);
        offsets[file] = start + System.Text.Encoding.UTF8.GetByteCount(text.AsSpan(0, end + 1));
    }
}
