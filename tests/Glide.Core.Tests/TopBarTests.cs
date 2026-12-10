namespace Glide.Core.Tests;

/// <summary>Compact numbers follow the language, so these run with the strings tests, alone.</summary>
[Collection(nameof(StringsTests))]
public class TopBarTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    private static string Reply(string id, string request, string time, int input = 10, int output = 20, int writes = 30, int reads = 40) =>
        $"{{\"type\":\"assistant\",\"timestamp\":\"{time}\",\"requestId\":\"{request}\",\"message\":{{\"id\":\"{id}\",\"usage\":{{" +
        $"\"input_tokens\":{input},\"output_tokens\":{output},\"cache_creation_input_tokens\":{writes},\"cache_read_input_tokens\":{reads}}}}}}}";

    [Fact]
    public void ClaudeUsageCountsEachReplyOnce()
    {
        var tally = new ClaudeUsageTally(Day);
        tally.Add(Reply("msg_1", "req_1", "2026-12-03T09:00:00Z"));
        // Claude Code logs a reply once per content block, with the same usage.
        tally.Add(Reply("msg_1", "req_1", "2026-12-03T09:00:01Z"));
        tally.Add(Reply("msg_2", "req_2", "2026-12-03T10:00:00Z", input: 1, output: 2, writes: 3, reads: 4));
        Assert.Equal(11, tally.Input);
        Assert.Equal(22, tally.Output);
        Assert.Equal(33, tally.CacheWrites);
        Assert.Equal(44, tally.CacheReads);
        Assert.Equal(110, tally.Total);
    }

    [Fact]
    public void ClaudeUsageCountsSessionsAndModels()
    {
        var tally = new ClaudeUsageTally(Day);
        tally.Add("""{"type":"assistant","timestamp":"2026-12-03T09:00:00Z","sessionId":"s1","requestId":"r1","message":{"id":"m1","model":"claude-opus-5-5","usage":{"input_tokens":1,"output_tokens":2}}}""");
        tally.Add("""{"type":"assistant","timestamp":"2026-12-03T09:01:00Z","sessionId":"s1","requestId":"r2","message":{"id":"m2","model":"claude-haiku-5-5","usage":{"input_tokens":10,"output_tokens":20}}}""");
        tally.Add("""{"type":"assistant","timestamp":"2026-12-03T09:02:00Z","sessionId":"s2","requestId":"r3","message":{"id":"m3","model":"<synthetic>","usage":{"input_tokens":0,"output_tokens":0}}}""");
        Assert.Equal(2, tally.Sessions);
        Assert.Equal([("claude-haiku-5-5", 30L), ("claude-opus-5-5", 3L)], tally.Models);
    }

    [Theory]
    [InlineData("claude-opus-5-5", "Opus 5.5")]
    [InlineData("claude-sonnet-4-5-20250929", "Sonnet 4.5")]
    [InlineData("claude-3-5-haiku-20241022", "3.5 Haiku")]
    [InlineData("claude-fable-5-2", "Fable 5.2")]
    public void ModelNamesReadLikeTheirNames(string id, string name) => Assert.Equal(name, ClaudeUsageTally.ModelName(id));

    [Fact]
    public void ClaudeUsageSkipsOtherDaysAndOtherLines()
    {
        var tally = new ClaudeUsageTally(Day);
        tally.Add(Reply("msg_1", "req_1", "2026-12-02T23:59:59Z"));
        tally.Add("""{"type":"user","timestamp":"2026-12-03T09:00:00Z","message":{"usage":{"input_tokens":5}}}""");
        tally.Add("""{"type":"assistant","timestamp":"2026-12-03T09:00:00Z","message":{"id":"x","usage":""");
        tally.Add("not json, but mentions \"usage\"");
        tally.Add("");
        Assert.Equal(0, tally.Total);
    }

    [Fact]
    public void ItemsParseLenientlyAndKeepTheBarsOrder()
    {
        var items = TopBarItems.Parse(["clock", "Cpu", "Nonsense", "3", "Workspaces"]);
        Assert.Equal([TopBarItem.Workspaces, TopBarItem.Cpu, TopBarItem.Clock], items.Order());
        Assert.Equal(["Workspaces", "Cpu", "Clock"], TopBarItems.Names([TopBarItem.Clock, TopBarItem.Workspaces, TopBarItem.Cpu, TopBarItem.Cpu]));
        Assert.Equal(TopBarItems.Defaults.ToHashSet(), TopBarItems.Parse(TopBarItems.Names(TopBarItems.Defaults)));
    }

    [Theory]
    [InlineData("Microsoft.WindowsCamera_8wekyb3d8bbwe", "WindowsCamera")]
    [InlineData("MSTeams_8wekyb3d8bbwe", "MSTeams")]
    public void PackagesHaveANameWhenWindowsGivesNone(string family, string name) => Assert.Equal(name, AppNames.FromPackageFamily(family));

    [Theory]
    [InlineData(@"C:\Program Files\Zoom\bin\Zoom.exe", "Zoom")]
    [InlineData(@"C:\Tools\obs64.EXE", "obs64")]
    public void DesktopAppsHaveANameFromTheirPath(string path, string name) => Assert.Equal(name, AppNames.FromPath(path));

    [Fact]
    public void TheNewItemsSitOnTheRightAndChangeByThemselves()
    {
        foreach (var item in new[] { TopBarItem.Bluetooth, TopBarItem.MicCamera, TopBarItem.NextEvent })
        {
            Assert.Equal(2, item.Group());
            Assert.True(item.IsLive());
        }
        // A bar saved with an order from before them puts each in its usual place.
        var right = TopBarItems.Ordered(["Clock", "Network", "Volume"]).Where(i => i.Group() == 2).ToList();
        Assert.Equal(right.IndexOf(TopBarItem.Network) + 1, right.IndexOf(TopBarItem.Bluetooth));
    }

    [Fact]
    public void LiveItemsAreTheOnesThatChangeByThemselves()
    {
        Assert.False(TopBarItem.Workspaces.IsLive());
        Assert.False(TopBarItem.FocusedApp.IsLive());
        Assert.True(TopBarItem.NowPlaying.IsLive());
        Assert.True(TopBarItem.Clock.IsLive());
    }

    [Fact]
    public void CompactCountsFitInAFewCharacters()
    {
        try
        {
            Strings.UseLanguage("en");
            Assert.Equal("950", TopBarItems.Compact(950));
            Assert.Equal("12.3k", TopBarItems.Compact(12_340));
            Assert.Equal("4.5M", TopBarItems.Compact(4_500_000));
            Assert.Equal("1.2G", TopBarItems.Compact(1_234_000_000));
            Strings.UseLanguage("es");
            Assert.Equal("12,3k", TopBarItems.Compact(12_340));
        }
        finally
        {
            Strings.UseLanguage(null);
        }
    }

    [Fact]
    public void ClaudePlanReadsEveryWindowWithAUtilization()
    {
        var plan = ClaudePlan.Parse("""
            {"five_hour":{"utilization":23.5,"resets_at":"2026-12-03T14:00:00+00:00"},
             "seven_day":{"utilization":41,"resets_at":null},
             "seven_day_opus":null,
             "extra_usage":{"is_enabled":true,"utilization":12.5},
             "something_new":{"utilization":120}}
            """);
        Assert.NotNull(plan);
        Assert.Equal(23.5, plan.FiveHour!.Used);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero), plan.FiveHour.ResetsAt);
        Assert.Equal(41, plan.Week!.Used);
        Assert.Null(plan.Week.ResetsAt);
        Assert.Equal(["five_hour", "seven_day", "something_new"], plan.Limits.Select(l => l.Window));
        Assert.Equal(100, plan.MostUsed);
        Assert.Equal(new ClaudePlan.Extra(true, 12.5), plan.ExtraUsage);
        Assert.Null(ClaudePlan.Parse("""{"error":{"type":"rate_limit_error"}}"""));
        Assert.Null(ClaudePlan.Parse("<html>"));
    }

    [Fact]
    public void ClaudeCredentialsGiveTheTokenAndWhenItExpires()
    {
        var read = ClaudePlan.ReadCredentials("""{"claudeAiOauth":{"accessToken":"abc","refreshToken":"r","expiresAt":1764770400000,"subscriptionType":"max"}}""");
        Assert.NotNull(read);
        var (token, expires, subscription) = read.Value;
        Assert.Equal("abc", token);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1764770400000), expires);
        Assert.Equal("max", subscription);
        Assert.Null(ClaudePlan.ReadCredentials("""{"claudeAiOauth":{"accessToken":""}}"""));
        Assert.Null(ClaudePlan.ReadCredentials("{}"));
        Assert.Null(ClaudePlan.ReadCredentials("not json"));
    }

    [Fact]
    public void ItemsKeepThePickedOrderAndNewOnesTheirUsualPlace()
    {
        var order = TopBarItems.Ordered(["Clock", "Cpu", "Workspaces"]);
        Assert.Equal(TopBarItems.All.Count, order.Count);
        // The left group first, then the middle, then the right; within a group, the picked order.
        Assert.Equal(TopBarItem.Workspaces, order[0]);
        Assert.Equal(TopBarItem.FocusedApp, order[4]);
        var right = order.Where(i => i.Group() == 2).ToList();
        Assert.True(right.IndexOf(TopBarItem.Clock) < right.IndexOf(TopBarItem.Cpu));
        // Memory usually follows CPU.
        Assert.Equal(right.IndexOf(TopBarItem.Cpu) + 1, right.IndexOf(TopBarItem.Memory));
        Assert.Equal(TopBarItems.All, TopBarItems.Ordered(null));
    }

    [Fact]
    public void MovingStaysWithinTheGroup()
    {
        var order = TopBarItems.Ordered(null);
        var moved = TopBarItems.Move(order, TopBarItem.Memory, -1);
        Assert.True(moved.ToList().IndexOf(TopBarItem.Memory) < moved.ToList().IndexOf(TopBarItem.Cpu));
        // The first live item can't move into the middle group, nor the last left one into it.
        Assert.Same(order, TopBarItems.Move(order, TopBarItem.NowPlaying, -1));
        Assert.Same(order, TopBarItems.Move(order, TopBarItem.Layout, 1));
    }

    [Fact]
    public void DroppingTakesTheTargetsPlace()
    {
        var order = TopBarItems.Ordered(null);
        int At(IReadOnlyList<TopBarItem> list, TopBarItem item) => list.ToList().IndexOf(item);
        // Later: lands after the target. Earlier: before it.
        var later = TopBarItems.MoveTo(order, TopBarItem.Cpu, TopBarItem.Disk);
        Assert.Equal(At(order, TopBarItem.Disk), At(later, TopBarItem.Cpu));
        Assert.Equal(At(later, TopBarItem.Disk) + 1, At(later, TopBarItem.Cpu));
        var earlier = TopBarItems.MoveTo(order, TopBarItem.Clock, TopBarItem.Cpu);
        Assert.Equal(At(order, TopBarItem.Cpu), At(earlier, TopBarItem.Clock));
        Assert.Equal(At(earlier, TopBarItem.Cpu) - 1, At(earlier, TopBarItem.Clock));
        Assert.Equal(order.Count, earlier.Count);
        // Not across groups, nor onto itself.
        Assert.Same(order, TopBarItems.MoveTo(order, TopBarItem.Workspaces, TopBarItem.Cpu));
        Assert.Same(order, TopBarItems.MoveTo(order, TopBarItem.Cpu, TopBarItem.Cpu));
    }
}
