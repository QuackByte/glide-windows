namespace Glide.Core.Tests;

/// <summary>Event times read with the language's formats, so these run with the strings tests, alone.</summary>
[Collection(nameof(StringsTests))]
public class CalendarTests
{
    private static readonly TimeZoneInfo Madrid = ICalendar.FindZone("Europe/Madrid")!;

    private static string Calendar(params string[] events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + string.Join("", events.Select(e => "BEGIN:VEVENT\r\n" + e.Trim().Replace("\n", "\r\n") + "\r\nEND:VEVENT\r\n")) + "END:VCALENDAR\r\n";

    private static DateTimeOffset At(int month, int day, int hour = 0, int minute = 0) =>
        ICalendar.ToInstant(new DateTime(2026, month, day, hour, minute, 0), Madrid);

    private static IReadOnlyList<CalendarEvent> Read(string ics, DateTimeOffset from, DateTimeOffset to) => ICalendar.Parse(ics, from, to, Madrid);

    [Fact]
    public void ReadsAOneOffEventWithItsZoneLinkAndFoldedLines()
    {
        var ics = Calendar("""
            UID:1
            SUMMARY:Design review\, round 2
            DTSTART;TZID=Europe/Madrid:20261210T093000
            DTEND;TZID=Europe/Madrid:20261210T103000
            LOCATION:Room 4
            DESCRIPTION:Join: https://teams.microsoft.com/l/meetup-join/19%3ameeting_abc
             def/0?context=x
            BEGIN:VALARM
            TRIGGER:-PT15M
            DESCRIPTION:Reminder
            END:VALARM
            """);
        var e = Assert.Single(Read(ics, At(12, 10), At(12, 11)));
        Assert.Equal("Design review, round 2", e.Title);
        Assert.Equal(At(12, 10, 9, 30), e.Start);
        Assert.Equal(At(12, 10, 10, 30), e.End);
        Assert.False(e.AllDay);
        Assert.Equal("Room 4", e.Location);
        Assert.Equal("https://teams.microsoft.com/l/meetup-join/19%3ameeting_abcdef/0?context=x", e.Link);
    }

    [Fact]
    public void ReadsUtcWindowsZoneNamesAndAllDayEvents()
    {
        var ics = Calendar(
            "UID:a\nSUMMARY:UTC\nDTSTART:20261210T080000Z\nDURATION:PT45M",
            "UID:b\nSUMMARY:Outlook\nDTSTART;TZID=Romance Standard Time:20261210T120000\nDTEND;TZID=Romance Standard Time:20261210T130000",
            "UID:c\nSUMMARY:Holiday\nDTSTART;VALUE=DATE:20261210\nDTEND;VALUE=DATE:20261211");
        var events = Read(ics, At(12, 10), At(12, 11));
        Assert.Equal(["Holiday", "UTC", "Outlook"], events.Select(e => e.Title));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero), events[1].Start);
        Assert.Equal(TimeSpan.FromMinutes(45), events[1].End - events[1].Start);
        Assert.Equal(At(12, 10, 12), events[2].Start);
        Assert.True(events[0].AllDay);
        Assert.Equal(At(12, 10), events[0].Start);
        Assert.Equal(At(12, 11), events[0].End);
    }

    [Fact]
    public void WeeklyMeetingsRepeatInTheirZoneAcrossClockChanges()
    {
        // Every Monday and Wednesday at 9:00 in Madrid since September, except one moved and one skipped.
        var ics = Calendar("""
            UID:standup
            SUMMARY:Standup
            DTSTART;TZID=Europe/Madrid:20260907T090000
            DTEND;TZID=Europe/Madrid:20260907T091500
            RRULE:FREQ=WEEKLY;BYDAY=MO,WE
            EXDATE;TZID=Europe/Madrid:20261102T090000
            """, """
            UID:standup
            RECURRENCE-ID;TZID=Europe/Madrid:20261104T090000
            SUMMARY:Standup (moved)
            DTSTART;TZID=Europe/Madrid:20261104T110000
            DTEND;TZID=Europe/Madrid:20261104T111500
            """);
        var events = Read(ics, At(10, 19), At(11, 9));
        Assert.Equal([At(10, 19, 9), At(10, 21, 9), At(10, 26, 9), At(10, 28, 9), At(11, 4, 11)], events.Select(e => e.Start));
        Assert.Equal("Standup (moved)", events[4].Title);
        // Summer time until 25 October, winter time after: still 9:00 on the wall.
        Assert.Equal(TimeSpan.FromHours(2), events[0].Start.Offset);
        Assert.Equal(TimeSpan.FromHours(1), events[2].Start.Offset);
    }

    [Theory]
    // Every other week, from a Tuesday, three times.
    [InlineData("FREQ=WEEKLY;INTERVAL=2;COUNT=3", "2026-12-01,2026-12-15,2026-12-29")]
    // Weekdays only.
    [InlineData("FREQ=DAILY;BYDAY=MO,TU,WE,TH,FR;UNTIL=20261207T235959Z", "2026-12-01,2026-12-02,2026-12-03,2026-12-04,2026-12-07")]
    // The last weekday of each month, as Outlook writes it.
    [InlineData("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=3", "2026-12-01,2026-12-31,2027-01-29")]
    // The second Tuesday of each month.
    [InlineData("FREQ=MONTHLY;BYDAY=2TU;COUNT=3", "2026-12-01,2026-12-08,2027-01-12")]
    // The 31st: months without one are skipped.
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=31;COUNT=3", "2026-12-01,2026-12-31,2027-01-31")]
    // Every year on the first of December.
    [InlineData("FREQ=YEARLY;COUNT=2", "2026-12-01,2027-12-01")]
    public void RulesGiveTheRightDays(string rule, string days)
    {
        var ics = Calendar($"UID:r\nSUMMARY:R\nDTSTART;TZID=Europe/Madrid:20261201T100000\nDTEND;TZID=Europe/Madrid:20261201T110000\nRRULE:{rule}");
        var events = Read(ics, At(11, 1), At(12, 31).AddYears(1));
        Assert.Equal(days.Split(','), events.Select(e => e.Start.ToString("yyyy-MM-dd")));
    }

    [Fact]
    public void LongSeriesOnlyGiveTheWindowAndCancelledOnesNone()
    {
        var ics = Calendar(
            "UID:d\nSUMMARY:Daily\nDTSTART;TZID=Europe/Madrid:20150101T080000\nDURATION:PT30M\nRRULE:FREQ=DAILY",
            "UID:x\nSUMMARY:Cancelled\nSTATUS:CANCELLED\nDTSTART;TZID=Europe/Madrid:20261210T080000\nDURATION:PT30M",
            "UID:y\nSUMMARY:Broken\nDTSTART:not a date");
        var events = Read(ics, At(12, 10), At(12, 12));
        Assert.Equal([At(12, 10, 8), At(12, 11, 8)], events.Select(e => e.Start));
    }

    [Fact]
    public void EventsOverlappingTheWindowCount()
    {
        var ics = Calendar("UID:o\nSUMMARY:Offsite\nDTSTART;VALUE=DATE:20261208\nDTEND;VALUE=DATE:20261212");
        var e = Assert.Single(Read(ics, At(12, 10, 12), At(12, 10, 13)));
        Assert.Equal(At(12, 8), e.Start);
        Assert.Equal(At(12, 12), e.End);
    }

    [Fact]
    public void TheBarShowsWhatsSoonestOrGoingOn()
    {
        var now = At(12, 10, 10);
        var going = new CalendarEvent("Going", now.AddMinutes(-30), now.AddMinutes(30), false);
        var soon = new CalendarEvent("Soon", now.AddMinutes(10), now.AddMinutes(40), false);
        var later = new CalendarEvent("Later", now.AddHours(3), now.AddHours(4), false);
        var allDay = new CalendarEvent("All day", At(12, 10), At(12, 11), true);
        var within = TimeSpan.FromHours(12);
        Assert.Equal("Soon", Agenda.Next([going, soon, later, allDay], now, within)?.Title);
        Assert.Equal("Going", Agenda.Next([going, later, allDay], now, within)?.Title);
        Assert.Equal("Later", Agenda.Next([later, allDay], now, within)?.Title);
        Assert.Null(Agenda.Next([later], now, TimeSpan.FromHours(1)));
        Assert.Null(Agenda.Next([allDay], now, within));
    }

    [Fact]
    public void WhenReadsNaturally()
    {
        try
        {
            Strings.UseLanguage("en");
            var now = At(12, 10, 10);
            Assert.Equal("in 12 min", Agenda.When(new CalendarEvent("A", now.AddMinutes(11.5), now.AddHours(1), false), now));
            Assert.Equal("now", Agenda.When(new CalendarEvent("A", now.AddSeconds(30), now.AddHours(1), false), now));
            Assert.Equal("20 min left", Agenda.When(new CalendarEvent("A", now.AddMinutes(-10), now.AddMinutes(20), false), now));
            Assert.StartsWith("at ", Agenda.When(new CalendarEvent("A", now.AddHours(2), now.AddHours(3), false), now));
        }
        finally
        {
            Strings.UseLanguage(null);
        }
    }

    [Theory]
    [InlineData("Join at https://us02web.zoom.us/j/123?pwd=abc.", "https://us02web.zoom.us/j/123?pwd=abc")]
    [InlineData("<https://meet.google.com/abc-defg-hij>", "https://meet.google.com/abc-defg-hij")]
    [InlineData("Room 4, see https://example.com", null)]
    public void FindsMeetingLinks(string text, string? link) => Assert.Equal(link, Agenda.MeetingLink(text));

    [Theory]
    [InlineData("PT1H30M", 90)]
    [InlineData("P1D", 1440)]
    [InlineData("-PT15M", -15)]
    [InlineData("P1W", 10080)]
    [InlineData("nonsense", 0)]
    public void DurationsParse(string text, double minutes) => Assert.Equal(TimeSpan.FromMinutes(minutes), ICalendar.ParseDuration(text));

    [Fact]
    public void MergingDropsTheSameEventFromTwoCalendars()
    {
        var a = new CalendarEvent("A", At(12, 10, 9), At(12, 10, 10), false);
        var b = new CalendarEvent("B", At(12, 10, 8), At(12, 10, 9), false);
        Assert.Equal(["B", "A"], Agenda.Merge([[a], [a with { Location = "x" }, b]]).Select(e => e.Title));
    }
}
