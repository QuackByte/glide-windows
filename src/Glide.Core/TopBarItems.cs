using static Glide.Core.Strings;

namespace Glide.Core;

/// <summary>What the top bar can show. Names are persisted in settings.json; do not rename them.</summary>
public enum TopBarItem
{
    // Left, in this order.
    Workspaces,
    Minimap,
    WindowIcons,
    Layout,
    // The middle.
    FocusedApp,
    // Right, in this order.
    NowPlaying,
    ClaudeUsage,
    Cpu,
    Memory,
    Gpu,
    Disk,
    Network,
    Bluetooth,
    Volume,
    Battery,
    MicCamera,
    NextEvent,
    Clock,
}

/// <summary>Where the bar goes on each monitor: along an edge, or in the taskbar's free space.</summary>
public enum TopBarPosition { Top, Bottom, Taskbar }

/// <summary>The bar's colors: Windows' light or dark mode, or one of them always.</summary>
public enum BarTheme { System, Light, Dark }

/// <summary>How tall the bar is, its text and icons with it.</summary>
public enum TopBarSize { Small, Medium, Large }

/// <summary>Which monitors have a bar.</summary>
public enum TopBarMonitors { All, Main, Others }

public static class TopBarItems
{
    public static IReadOnlyList<TopBarItem> All { get; } = Enum.GetValues<TopBarItem>();

    /// <summary>What a new bar shows.</summary>
    public static IReadOnlyList<TopBarItem> Defaults { get; } =
        [TopBarItem.Workspaces, TopBarItem.Minimap, TopBarItem.Layout, TopBarItem.FocusedApp, TopBarItem.Cpu, TopBarItem.Memory];

    /// <summary>In the taskbar, what gives way when there isn't room for everything, in this order. Workspaces always stay.</summary>
    public static IReadOnlyList<TopBarItem> FirstToGo { get; } =
    [
        // What other places show too, or takes the most room.
        TopBarItem.NowPlaying, TopBarItem.FocusedApp, TopBarItem.WindowIcons, TopBarItem.Clock, TopBarItem.Disk, TopBarItem.Gpu, TopBarItem.Network,
        TopBarItem.Volume, TopBarItem.Battery, TopBarItem.Bluetooth, TopBarItem.Memory, TopBarItem.Cpu, TopBarItem.NextEvent, TopBarItem.ClaudeUsage,
        TopBarItem.Layout, TopBarItem.Minimap, TopBarItem.MicCamera,
    ];

    /// <summary>Items by name, as settings.json stores them; unknown names are skipped, so older and newer Glides share a file.</summary>
    public static IReadOnlySet<TopBarItem> Parse(IEnumerable<string>? names)
    {
        var items = new HashSet<TopBarItem>();
        foreach (var name in names ?? [])
            if (!int.TryParse(name, out _) && Enum.TryParse<TopBarItem>(name, ignoreCase: true, out var item) && Enum.IsDefined(item))
                items.Add(item);
        return items;
    }

    /// <summary>Items in the bar's order, as names for settings.json.</summary>
    public static List<string> Names(IEnumerable<TopBarItem> items) => [.. items.Distinct().Order().Select(i => i.ToString())];

    /// <summary>The bar's height in pixels at 100% scale.</summary>
    public static double Height(this TopBarSize size) => size switch { TopBarSize.Small => 26, TopBarSize.Large => 38, _ => 30 };

    /// <summary>Where an item sits: the left (workspaces…), the middle (the app in front) or the right (live figures).</summary>
    public static int Group(this TopBarItem item) => item < TopBarItem.FocusedApp ? 0 : item == TopBarItem.FocusedApp ? 1 : 2;

    /// <summary>Every item in the order picked in settings (names, as settings.json stores them); items it doesn't name follow in their usual place.</summary>
    public static IReadOnlyList<TopBarItem> Ordered(IEnumerable<string>? names)
    {
        var order = new List<TopBarItem>();
        foreach (var name in names ?? [])
            if (!int.TryParse(name, out _) && Enum.TryParse<TopBarItem>(name, ignoreCase: true, out var item) && Enum.IsDefined(item) && !order.Contains(item))
                order.Add(item);
        foreach (var item in All)
        {
            if (order.Contains(item)) continue;
            // Right after the item that usually comes before it in its group, else first in the group.
            var before = order.Where(o => o.Group() == item.Group() && o < item).DefaultIfEmpty((TopBarItem)(-1)).Max();
            var at = Enum.IsDefined(before) ? order.IndexOf(before) + 1 : order.FindIndex(o => o.Group() == item.Group());
            order.Insert(at < 0 ? order.Count : at, item);
        }
        return [.. order.OrderBy(i => i.Group())];
    }

    /// <summary>The order with an item moved one place earlier (-1) or later (+1) within its group; unchanged at the group's edge.</summary>
    public static IReadOnlyList<TopBarItem> Move(IReadOnlyList<TopBarItem> order, TopBarItem item, int step)
    {
        var list = order.ToList();
        var index = list.IndexOf(item);
        var other = index + Math.Sign(step);
        if (index < 0 || step == 0 || other < 0 || other >= list.Count || list[other].Group() != item.Group()) return order;
        (list[index], list[other]) = (list[other], list[index]);
        return list;
    }

    /// <summary>
    /// The order with an item dropped on another of its group: in that one's place, the ones
    /// between shifting toward where it was. Unchanged across groups or onto itself.
    /// </summary>
    public static IReadOnlyList<TopBarItem> MoveTo(IReadOnlyList<TopBarItem> order, TopBarItem item, TopBarItem target)
    {
        var list = order.ToList();
        var from = list.IndexOf(item);
        var to = list.IndexOf(target);
        if (from < 0 || to < 0 || from == to || item.Group() != target.Group()) return order;
        list.RemoveAt(from);
        list.Insert(to, item);
        return list;
    }

    /// <summary>Items that change by themselves (CPU, the clock…), refreshed every couple of seconds rather than when windows change.</summary>
    public static bool IsLive(this TopBarItem item) => item >= TopBarItem.NowPlaying;

    public static string Title(this TopBarItem item) => item switch
    {
        TopBarItem.Workspaces => T("Workspaces"),
        TopBarItem.Minimap => T("Columns map"),
        TopBarItem.WindowIcons => T("Window icons"),
        TopBarItem.Layout => T("Layout"),
        TopBarItem.FocusedApp => T("App in front"),
        TopBarItem.NowPlaying => T("Now playing"),
        TopBarItem.ClaudeUsage => T("Claude usage"),
        TopBarItem.Cpu => T("CPU"),
        TopBarItem.Memory => T("Memory"),
        TopBarItem.Gpu => T("GPU"),
        TopBarItem.Disk => T("Disk"),
        TopBarItem.Network => T("Network"),
        TopBarItem.Bluetooth => T("Bluetooth"),
        TopBarItem.Volume => T("Volume"),
        TopBarItem.Battery => T("Battery"),
        TopBarItem.MicCamera => T("Microphone and camera in use"),
        TopBarItem.NextEvent => T("Next event"),
        TopBarItem.Clock => T("Clock"),
        _ => item.ToString(),
    };

    /// <summary>A line about what the item shows or does, where its name doesn't say.</summary>
    public static string? Description(this TopBarItem item) => item switch
    {
        TopBarItem.Workspaces => T("The workspaces on that monitor; empty ones are greyed out. Click a number to switch."),
        TopBarItem.Minimap => T("A block for each column on the workspace, the ones on screen lit. Click one to go there."),
        TopBarItem.WindowIcons => T("The workspace's windows in strip order. Click one to go there."),
        TopBarItem.Layout => T("Scrolling or tiled, and how many columns. Click to switch."),
        TopBarItem.NowPlaying => T("What's playing in any app that shows in Windows' media controls. Click to play or pause."),
        TopBarItem.ClaudeUsage => T("Your plan's 5-hour and weekly limits, using Claude Code's sign-in on this PC, and today's tokens from its logs. The sign-in is only sent to Anthropic; the logs never leave your computer."),
        TopBarItem.Disk => T("Space used on the Windows drive."),
        TopBarItem.Network => T("The connection, and how fast data is coming in and going out."),
        TopBarItem.Bluetooth => T("While Bluetooth is on: the devices connected, with their battery when they report it. Click for Bluetooth settings."),
        TopBarItem.Volume => T("Click to mute; scroll over it to change the volume."),
        TopBarItem.MicCamera => T("Shows only while an app is using your microphone or camera, and which one. Click for Windows' privacy settings."),
        TopBarItem.NextEvent => T("The event going on or coming up in the next 12 hours, from Windows' calendars and the calendar links below. Click to join an online meeting."),
        TopBarItem.Clock => T("Hover for this month's calendar and what's on today."),
        _ => null,
    };

    /// <summary>A token or byte count in a few characters: 950, 12.3k, 4.5M, 1.2G.</summary>
    public static string Compact(double value)
    {
        var culture = Culture;
        return Math.Abs(value) switch
        {
            >= 1e9 => (value / 1e9).ToString("0.0", culture) + "G",
            >= 1e6 => (value / 1e6).ToString("0.0", culture) + "M",
            >= 1e3 => (value / 1e3).ToString("0.#", culture) + "k",
            _ => Math.Round(value).ToString(culture),
        };
    }
}
