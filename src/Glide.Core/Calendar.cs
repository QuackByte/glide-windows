using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static Glide.Core.Strings;

namespace Glide.Core;

/// <summary>One occurrence of an event. All-day events start at midnight, local time, and end at a later midnight.</summary>
/// <param name="Link">Where to join it online (Teams, Zoom, Meet…), when it says.</param>
public sealed record CalendarEvent(string Title, DateTimeOffset Start, DateTimeOffset End, bool AllDay, string? Location = null, string? Link = null)
{
    public bool IsOn(DateTimeOffset now) => Start <= now && now < End;
}

/// <summary>What the bar and its cards show of the events: the next one, and when.</summary>
public static class Agenda
{
    /// <summary>
    /// The event for the bar: one starting within the next 15 minutes, else one going on, else the
    /// next to start within <paramref name="within"/>. All-day events don't count.
    /// </summary>
    public static CalendarEvent? Next(IEnumerable<CalendarEvent> events, DateTimeOffset now, TimeSpan within)
    {
        var timed = events.Where(e => !e.AllDay && e.End > now).OrderBy(e => e.Start).ThenBy(e => e.End).ToList();
        var upcoming = timed.FirstOrDefault(e => e.Start > now);
        if (upcoming is not null && upcoming.Start - now <= TimeSpan.FromMinutes(15)) return upcoming;
        if (timed.FirstOrDefault(e => e.IsOn(now)) is { } going) return going;
        return upcoming is not null && upcoming.Start - now <= within ? upcoming : null;
    }

    /// <summary>"in 12 min", "at 14:00", "12 min left".</summary>
    public static string When(CalendarEvent e, DateTimeOffset now)
    {
        if (e.IsOn(now)) return T("{0} min left", Math.Max(1, (int)Math.Ceiling((e.End - now).TotalMinutes)));
        var until = e.Start - now;
        if (until <= TimeSpan.FromMinutes(1)) return T("now");
        if (until < TimeSpan.FromHours(1)) return T("in {0} min", (int)Math.Ceiling(until.TotalMinutes));
        return T("at {0}", e.Start.ToLocalTime().ToString("t", Culture));
    }

    /// <summary>"09:00 – 09:30", or "All day".</summary>
    public static string Times(CalendarEvent e)
    {
        if (e.AllDay) return T("All day");
        var start = e.Start.ToLocalTime();
        var end = e.End.ToLocalTime();
        var to = end.Date == start.Date ? end.ToString("t", Culture) : end.ToString("ddd ", Culture) + end.ToString("t", Culture);
        return $"{start.ToString("t", Culture)} – {to}";
    }

    /// <summary>Events from several calendars, once each (the same event can come from two), in order.</summary>
    public static IReadOnlyList<CalendarEvent> Merge(IEnumerable<IEnumerable<CalendarEvent>> calendars) =>
        [.. calendars.SelectMany(c => c).DistinctBy(e => (e.Title, e.Start, e.End, e.AllDay)).OrderBy(e => e.Start).ThenBy(e => e.Title, StringComparer.CurrentCulture)];

    private static readonly Regex meeting = new(
        @"https://[^\s""'<>]*(teams\.microsoft\.com|teams\.live\.com|zoom\.us|zoomgov\.com|meet\.google\.com|webex\.com|whereby\.com|gotomeeting\.com|meet\.jit\.si|chime\.aws|slack\.com/huddle)[^\s""'<>]*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The first link to an online meeting in some text (a location, a description), or null.</summary>
    public static string? MeetingLink(string? text) => text is null ? null : meeting.Match(text) is { Success: true } m ? m.Value.TrimEnd('.', ',', ')', ']', '>') : null;
}

/// <summary>
/// iCalendar (.ics) files, as calendar apps publish them (Google's secret address, Outlook's
/// published calendars): the events in a stretch of time, recurring ones expanded. Covers what
/// those apps write: daily, weekly, monthly and yearly rules with their usual parts, exceptions
/// and moved occurrences, in any time zone Windows or ICU knows.
/// </summary>
public static class ICalendar
{
    private sealed class Property(string name, Dictionary<string, string> parameters, string value)
    {
        public string Name { get; } = name;
        public Dictionary<string, string> Parameters { get; } = parameters;
        public string Value { get; } = value;
        public string? Param(string key) => Parameters.GetValueOrDefault(key);
    }

    private sealed class Event
    {
        public List<Property> Properties { get; } = [];
        public Property? Get(string name) => Properties.FirstOrDefault(p => p.Name == name);
        public IEnumerable<Property> All(string name) => Properties.Where(p => p.Name == name);
    }

    /// <summary>A moment as the file gives it: a wall-clock time in a zone (or floating), a UTC time, or a date.</summary>
    private readonly record struct Moment(DateTime Wall, TimeZoneInfo Zone, bool IsDate)
    {
        public DateTimeOffset Instant => ToInstant(Wall, Zone);
    }

    /// <summary>
    /// The events overlapping [<paramref name="from"/>, <paramref name="to"/>), sorted by start.
    /// Times without a zone, and dates, are read in <paramref name="local"/> (the PC's zone by default).
    /// </summary>
    public static IReadOnlyList<CalendarEvent> Parse(string text, DateTimeOffset from, DateTimeOffset to, TimeZoneInfo? local = null)
    {
        local ??= TimeZoneInfo.Local;
        var events = ReadEvents(text);
        var result = new List<CalendarEvent>();
        // Occurrences moved or cancelled on their own, by UID and their original start.
        var overrides = new HashSet<(string Uid, DateTimeOffset Original)>();
        foreach (var e in events)
        {
            if (e.Get("UID")?.Value is { } uid && e.Get("RECURRENCE-ID") is { } recurrence && ReadMoment(recurrence, local) is { } original)
                overrides.Add((uid, original.IsDate ? DateDay(original.Wall, local) : original.Instant));
        }
        foreach (var e in events)
        {
            try
            {
                result.AddRange(Expand(e, from, to, local, overrides));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException or InvalidTimeZoneException)
            {
                // One broken event doesn't lose the rest.
            }
        }
        return [.. result.OrderBy(e => e.Start).ThenBy(e => e.Title, StringComparer.Ordinal)];
    }

    private static IEnumerable<CalendarEvent> Expand(Event e, DateTimeOffset from, DateTimeOffset to, TimeZoneInfo local,
                                                     HashSet<(string Uid, DateTimeOffset Original)> overrides)
    {
        if (string.Equals(e.Get("STATUS")?.Value, "CANCELLED", StringComparison.OrdinalIgnoreCase)) yield break;
        if (e.Get("DTSTART") is not { } startProperty || ReadMoment(startProperty, local) is not { } start) yield break;
        var title = e.Get("SUMMARY")?.Value is { Length: > 0 } summary ? Unescape(summary).Trim() : T("Untitled");
        var location = e.Get("LOCATION")?.Value is { Length: > 0 } place ? Unescape(place).Trim() : null;
        var link = Agenda.MeetingLink(e.Get("X-GOOGLE-CONFERENCE")?.Value)
                   ?? Agenda.MeetingLink(e.Get("URL")?.Value)
                   ?? Agenda.MeetingLink(location)
                   ?? Agenda.MeetingLink(e.Get("X-MICROSOFT-SKYPETEAMSMEETINGURL")?.Value)
                   ?? Agenda.MeetingLink(e.Get("DESCRIPTION") is { } description ? Unescape(description.Value) : null);

        // How long each occurrence lasts: dates count in days, times in absolute time.
        var allDay = start.IsDate;
        TimeSpan length;
        if (e.Get("DTEND") is { } endProperty && ReadMoment(endProperty, local) is { } end)
            length = allDay ? end.Wall.Date - start.Wall.Date : end.Instant - start.Instant;
        else if (e.Get("DURATION")?.Value is { } duration)
            length = ParseDuration(duration);
        else
            length = allDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        if (length < TimeSpan.Zero) length = TimeSpan.Zero;
        if (allDay && length < TimeSpan.FromDays(1)) length = TimeSpan.FromDays(1);

        // Starts before the window ends, and ends after it starts (or starts in it, for events with no length).
        bool InWindow(CalendarEvent c) => c.Start < to && (c.End > from || c.Start >= from);

        CalendarEvent Occurrence(DateTime wall)
        {
            if (allDay)
            {
                var day = DateDay(wall, local);
                return new CalendarEvent(title, day, DateDay(wall.Date + length, local), true, location, link);
            }
            var instant = ToInstant(wall, start.Zone);
            return new CalendarEvent(title, instant, instant + length, false, location, link);
        }

        // A moved occurrence, or a one-off event.
        var uid = e.Get("UID")?.Value;
        var rule = e.Get("RRULE")?.Value;
        if (e.Get("RECURRENCE-ID") is not null || rule is null)
        {
            var single = Occurrence(start.Wall);
            if (InWindow(single)) yield return single;
            if (rule is null && e.Get("RDATE") is null) yield break;
            if (e.Get("RECURRENCE-ID") is not null) yield break;
        }

        // Exceptions: by instant for times, by day for dates.
        var skipped = new HashSet<DateTimeOffset>();
        foreach (var exdate in e.All("EXDATE"))
            foreach (var moment in ReadMoments(exdate, local, start.Zone))
                skipped.Add(allDay ? DateDay(moment.Wall, local) : moment.IsDate ? DateDay(moment.Wall, start.Zone) : moment.Instant);
        bool Skipped(DateTime wall)
        {
            var key = allDay ? DateDay(wall, local) : ToInstant(wall, start.Zone);
            if (skipped.Contains(key)) return true;
            // An EXDATE given as a date skips that day's occurrence.
            if (!allDay && skipped.Contains(DateDay(wall, start.Zone))) return true;
            return uid is not null && overrides.Contains((uid, key));
        }

        var walls = new SortedSet<DateTime>();
        if (rule is not null)
        {
            var until = TimeZoneInfo.ConvertTime(to, start.Zone).DateTime.AddDays(1);
            foreach (var wall in Recurrence.Expand(start.Wall, rule, start.Zone, until, from - length - TimeSpan.FromDays(1)))
                walls.Add(wall);
        }
        foreach (var rdate in e.All("RDATE"))
            foreach (var moment in ReadMoments(rdate, local, start.Zone))
                walls.Add(allDay ? moment.Wall.Date
                          : moment.IsDate ? moment.Wall.Date + start.Wall.TimeOfDay
                          : TimeZoneInfo.ConvertTime(moment.Instant, start.Zone).DateTime);
        foreach (var wall in walls)
        {
            if (Skipped(wall)) continue;
            var occurrence = Occurrence(wall);
            if (occurrence.Start >= to) break;
            if (InWindow(occurrence)) yield return occurrence;
        }
    }

    /// <summary>Midnight starting a date, in a zone.</summary>
    private static DateTimeOffset DateDay(DateTime date, TimeZoneInfo zone) => ToInstant(date.Date, zone);

    /// <summary>A wall-clock time in a zone as an instant; a time skipped by a clock change moves forward by the change.</summary>
    internal static DateTimeOffset ToInstant(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
    }

    private static List<Event> ReadEvents(string text)
    {
        var events = new List<Event>();
        Event? current = null;
        var depth = 0;
        foreach (var line in Unfold(text))
        {
            if (Split(line) is not { } property) continue;
            if (property.Name == "BEGIN")
            {
                if (current is not null) depth++;
                else if (property.Value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) current = new Event();
                continue;
            }
            if (property.Name == "END")
            {
                if (current is null) continue;
                if (depth > 0) depth--;
                else if (property.Value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    events.Add(current);
                    current = null;
                }
                continue;
            }
            // Alarms and other parts inside an event have properties of their own.
            if (current is not null && depth == 0) current.Properties.Add(property);
        }
        return events;
    }

    /// <summary>Lines with their continuations (a line starting with a space or tab) joined back on.</summary>
    private static IEnumerable<string> Unfold(string text)
    {
        var line = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t'))
            {
                line.Append(raw, 1, raw.Length - 1);
                continue;
            }
            if (line.Length > 0) yield return line.ToString();
            line.Clear().Append(raw);
        }
        if (line.Length > 0) yield return line.ToString();
    }

    /// <summary>NAME;PARAM=value;PARAM="quoted:value":the value.</summary>
    private static Property? Split(string line)
    {
        var quoted = false;
        var colon = -1;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') quoted = !quoted;
            else if (line[i] == ':' && !quoted)
            {
                colon = i;
                break;
            }
        }
        if (colon <= 0) return null;
        var head = line[..colon];
        var parts = new List<string>();
        var part = new StringBuilder();
        quoted = false;
        foreach (var c in head)
        {
            if (c == '"') quoted = !quoted;
            if (c == ';' && !quoted)
            {
                parts.Add(part.ToString());
                part.Clear();
            }
            else part.Append(c);
        }
        parts.Add(part.ToString());
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in parts.Skip(1))
        {
            var equals = p.IndexOf('=');
            if (equals > 0) parameters[p[..equals].Trim()] = p[(equals + 1)..].Trim().Trim('"');
        }
        return new Property(parts[0].Trim().ToUpperInvariant(), parameters, line[(colon + 1)..]);
    }

    private static string Unescape(string value)
    {
        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                var next = value[++i];
                text.Append(next is 'n' or 'N' ? '\n' : next);
            }
            else text.Append(value[i]);
        }
        return text.ToString();
    }

    private static Moment? ReadMoment(Property property, TimeZoneInfo local) =>
        ReadMoments(property, local, local).Select(m => (Moment?)m).FirstOrDefault();

    /// <summary>Every moment in a property (EXDATE and RDATE can list several, comma-separated).</summary>
    private static IEnumerable<Moment> ReadMoments(Property property, TimeZoneInfo local, TimeZoneInfo fallback)
    {
        var zone = property.Param("TZID") is { } id ? FindZone(id) ?? fallback : local;
        var isDate = string.Equals(property.Param("VALUE"), "DATE", StringComparison.OrdinalIgnoreCase);
        foreach (var raw in property.Value.Split(','))
        {
            var value = raw.Trim();
            if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                yield return new Moment(date, local, true);
                continue;
            }
            if (isDate) continue;
            var utc = value.EndsWith('Z');
            if (DateTime.TryParseExact(utc ? value[..^1] : value, ["yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                yield return new Moment(time, utc ? TimeZoneInfo.Utc : zone, false);
        }
    }

    private static readonly Dictionary<string, TimeZoneInfo?> zones = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A zone by its IANA ("Europe/Madrid") or Windows ("Romance Standard Time") name; null when unknown.</summary>
    internal static TimeZoneInfo? FindZone(string id)
    {
        lock (zones)
        {
            if (zones.TryGetValue(id, out var known)) return known;
            TimeZoneInfo? found = null;
            // Some apps prefix the name ("/mozilla.org/20050126_1/Europe/Madrid") or quote it.
            var name = id.Trim().Trim('"');
            foreach (var candidate in new[] { name, string.Join('/', name.Split('/').TakeLast(2)), name.Split('/').Last() })
            {
                if (candidate.Length == 0) continue;
                try
                {
                    found = TimeZoneInfo.FindSystemTimeZoneById(candidate);
                    break;
                }
                catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
                {
                }
            }
            return zones[id] = found;
        }
    }

    /// <summary>P1D, PT1H30M, -PT15M, P2W.</summary>
    internal static TimeSpan ParseDuration(string value)
    {
        var match = Regex.Match(value.Trim(), @"^(?<sign>[+-])?P(?:(?<w>\d+)W)?(?:(?<d>\d+)D)?(?:T(?:(?<h>\d+)H)?(?:(?<m>\d+)M)?(?:(?<s>\d+)S)?)?$");
        if (!match.Success) return TimeSpan.Zero;
        int Part(string name) => match.Groups[name].Success ? int.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        var span = new TimeSpan(Part("w") * 7 + Part("d"), Part("h"), Part("m"), Part("s"));
        return match.Groups["sign"].Value == "-" ? -span : span;
    }
}

/// <summary>An RRULE's occurrences, as wall-clock times in the event's zone.</summary>
internal static class Recurrence
{
    private static readonly string[] dayNames = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    /// <summary>
    /// The start and each repeat after it, from the first to start on or after
    /// <paramref name="notBefore"/> until <paramref name="until"/>; COUNT still counts the ones skipped.
    /// </summary>
    public static IEnumerable<DateTime> Expand(DateTime start, string rule, TimeZoneInfo zone, DateTime until, DateTimeOffset notBefore)
    {
        var parts = rule.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.First()[1].Trim());
        var frequency = parts.GetValueOrDefault("FREQ")?.ToUpperInvariant();
        if (frequency is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY"))
        {
            yield return start;
            yield break;
        }
        var interval = Math.Max(1, Int(parts.GetValueOrDefault("INTERVAL")) ?? 1);
        var count = Int(parts.GetValueOrDefault("COUNT"));
        var end = parts.GetValueOrDefault("UNTIL") is { } untilText ? Until(untilText, zone) : null;
        var byMonth = Ints(parts.GetValueOrDefault("BYMONTH"));
        var byMonthDay = Ints(parts.GetValueOrDefault("BYMONTHDAY"));
        var byDay = Days(parts.GetValueOrDefault("BYDAY"));
        var bySetPos = Ints(parts.GetValueOrDefault("BYSETPOS"));
        var weekStart = Array.IndexOf(dayNames, parts.GetValueOrDefault("WKST")?.ToUpperInvariant() ?? "MO") is var ws and >= 0 ? (DayOfWeek)ws : DayOfWeek.Monday;
        var time = start.TimeOfDay;
        var emitted = 0;

        bool Done(DateTime wall) => wall > until || end is { } last && wall > last || count is { } c && emitted >= c;

        // The start always counts first, as the standard says, even when the rule wouldn't pick it.
        yield return start;
        emitted++;

        var period = frequency switch
        {
            "WEEKLY" => start.Date.AddDays(-(((int)start.DayOfWeek - (int)weekStart + 7) % 7)),
            "MONTHLY" => new DateTime(start.Year, start.Month, 1),
            "YEARLY" => new DateTime(start.Year, 1, 1),
            _ => start.Date,
        };
        // Long-running series: skip the periods long before the window without losing COUNT.
        var skipBefore = notBefore.UtcDateTime.AddDays(-2);
        for (var guard = 0; guard < 200_000; guard++)
        {
            var days = Candidates(frequency, period, start, byMonth, byMonthDay, byDay);
            if (bySetPos.Count > 0)
            {
                var sorted = days.Order().ToList();
                days = [.. bySetPos.Select(p => p > 0 ? p - 1 : sorted.Count + p).Where(i => i >= 0 && i < sorted.Count).Select(i => sorted[i]).Distinct().Order()];
            }
            foreach (var day in days.Order())
            {
                var wall = day + time;
                if (wall <= start) continue;
                if (Done(wall)) yield break;
                emitted++;
                if (count is null && wall < skipBefore) continue;
                yield return wall;
            }
            period = frequency switch
            {
                "DAILY" => period.AddDays(interval),
                "WEEKLY" => period.AddDays(7 * interval),
                "MONTHLY" => period.AddMonths(interval),
                _ => period.AddYears(interval),
            };
            if (period > until || end is { } stop && period > stop) yield break;
        }
    }

    /// <summary>The days a period (a day, a week from its first day, a month or a year) gives.</summary>
    private static List<DateTime> Candidates(string frequency, DateTime period, DateTime start, List<int> byMonth, List<int> byMonthDay, List<(int Ordinal, DayOfWeek Day)> byDay)
    {
        var days = new List<DateTime>();
        switch (frequency)
        {
            case "DAILY":
                if ((byMonth.Count == 0 || byMonth.Contains(period.Month))
                    && (byMonthDay.Count == 0 || byMonthDay.Any(d => MonthDay(period.Year, period.Month, d) == period.Day))
                    && (byDay.Count == 0 || byDay.Any(d => d.Day == period.DayOfWeek)))
                    days.Add(period);
                break;
            case "WEEKLY":
                for (var i = 0; i < 7; i++)
                {
                    var day = period.AddDays(i);
                    if (byDay.Count > 0 ? byDay.Any(d => d.Day == day.DayOfWeek) : day.DayOfWeek == start.DayOfWeek)
                        if (byMonth.Count == 0 || byMonth.Contains(day.Month)) days.Add(day);
                }
                break;
            case "MONTHLY":
                if (byMonth.Count == 0 || byMonth.Contains(period.Month)) days.AddRange(InMonth(period.Year, period.Month, start, byMonthDay, byDay));
                break;
            case "YEARLY":
                if (byMonth.Count > 0 || byMonthDay.Count > 0 || byDay.Count == 0)
                {
                    foreach (var month in byMonth.Count > 0 ? byMonth : [start.Month])
                        if (month is >= 1 and <= 12)
                            days.AddRange(byMonth.Count == 0 && byMonthDay.Count == 0 && byDay.Count == 0
                                ? MonthDay(period.Year, month, start.Day) is { } d ? [new DateTime(period.Year, month, d)] : []
                                : InMonth(period.Year, month, start, byMonthDay, byDay));
                }
                else
                {
                    // BYDAY alone in a yearly rule: the weekdays of the whole year ("the 20th Monday").
                    var all = Enumerable.Range(0, DateTime.IsLeapYear(period.Year) ? 366 : 365).Select(i => period.AddDays(i)).ToList();
                    foreach (var (ordinal, weekday) in byDay)
                    {
                        var matching = all.Where(d => d.DayOfWeek == weekday).ToList();
                        if (ordinal == 0) days.AddRange(matching);
                        else if (Pick(matching, ordinal) is { } pick) days.Add(pick);
                    }
                }
                break;
        }
        return [.. days.Distinct()];
    }

    private static IEnumerable<DateTime> InMonth(int year, int month, DateTime start, List<int> byMonthDay, List<(int Ordinal, DayOfWeek Day)> byDay)
    {
        var length = DateTime.DaysInMonth(year, month);
        var all = Enumerable.Range(1, length).Select(d => new DateTime(year, month, d)).ToList();
        IEnumerable<DateTime> days;
        if (byDay.Count > 0)
        {
            var picked = new List<DateTime>();
            foreach (var (ordinal, weekday) in byDay)
            {
                var matching = all.Where(d => d.DayOfWeek == weekday).ToList();
                if (ordinal == 0) picked.AddRange(matching);
                else if (Pick(matching, ordinal) is { } pick) picked.Add(pick);
            }
            days = picked;
            if (byMonthDay.Count > 0) days = days.Where(d => byMonthDay.Any(m => MonthDay(year, month, m) == d.Day));
        }
        else if (byMonthDay.Count > 0)
            days = byMonthDay.Select(m => MonthDay(year, month, m)).OfType<int>().Select(d => new DateTime(year, month, d));
        else
            // A month without the start's day (the 31st) is skipped, as the standard says.
            days = MonthDay(year, month, start.Day) is { } d && start.Day <= length ? [new DateTime(year, month, d)] : [];
        return days.Distinct();
    }

    private static DateTime? Pick(List<DateTime> days, int ordinal)
    {
        var index = ordinal > 0 ? ordinal - 1 : days.Count + ordinal;
        return index >= 0 && index < days.Count ? days[index] : null;
    }

    /// <summary>A BYMONTHDAY in a month: 1…31 from the start, -1… from the end; null when the month is too short.</summary>
    private static int? MonthDay(int year, int month, int day)
    {
        var length = DateTime.DaysInMonth(year, month);
        var d = day > 0 ? day : length + day + 1;
        return d >= 1 && d <= length ? d : null;
    }

    /// <summary>UNTIL as a wall-clock time in the event's zone.</summary>
    private static DateTime? Until(string value, TimeZoneInfo zone)
    {
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.Date + TimeSpan.FromDays(1) - TimeSpan.FromTicks(1);
        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(utc ? value[..^1] : value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        return utc ? TimeZoneInfo.ConvertTime(new DateTimeOffset(time, TimeSpan.Zero), zone).DateTime : time;
    }

    private static int? Int(string? value) => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static List<int> Ints(string? value) =>
        value is null ? [] : [.. value.Split(',').Select(v => Int(v.Trim())).OfType<int>().Where(n => n != 0)];

    /// <summary>BYDAY=MO,TU or 1MO,-1FR.</summary>
    private static List<(int Ordinal, DayOfWeek Day)> Days(string? value)
    {
        var days = new List<(int, DayOfWeek)>();
        foreach (var raw in value?.Split(',') ?? [])
        {
            var part = raw.Trim().ToUpperInvariant();
            if (part.Length < 2) continue;
            var index = Array.IndexOf(dayNames, part[^2..]);
            if (index < 0) continue;
            var ordinal = part.Length > 2 ? Int(part[..^2]) ?? 0 : 0;
            days.Add((ordinal, (DayOfWeek)index));
        }
        return days;
    }
}
