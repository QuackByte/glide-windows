using System.Net.Http.Headers;
using Glide.Core;
using Windows.ApplicationModel.Appointments;

namespace Glide.Platform;

/// <summary>
/// Today's and tomorrow's events for the top bar: from the calendars of the accounts added to
/// Windows (as its calendar flyout reads them), and from calendar links (.ics addresses that
/// Google Calendar, Outlook and others publish). The links are read from this PC every 10
/// minutes; nothing else is sent anywhere.
/// </summary>
public sealed class Calendars
{
    /// <param name="WindowsCalendars">How many calendars Windows gave; null when it didn't let Glide read them.</param>
    /// <param name="BrokenLinks">The links that couldn't be read or weren't calendars, last time.</param>
    public sealed record Snapshot(IReadOnlyList<CalendarEvent> Events, int? WindowsCalendars, IReadOnlyList<string> BrokenLinks, DateTimeOffset? ReadAt);

    public Snapshot Latest { get; private set; } = new([], null, [], null);

    private static readonly HttpClient http = CreateClient();
    private static readonly TimeSpan linkEvery = TimeSpan.FromMinutes(10);

    private AppointmentStore? store;
    private DateTimeOffset storeTried = DateTimeOffset.MinValue;
    /// <summary>Each link's last download, kept between reads so the events can be found again for a new day.</summary>
    private readonly Dictionary<string, (string? Text, DateTimeOffset Read)> links = new(StringComparer.Ordinal);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Glide", Updater.Current.ToString(3)));
        return client;
    }

    /// <summary>Reads Windows' calendars, and the links when they're due or new. Call off the UI thread.</summary>
    public async Task RefreshAsync(IReadOnlyList<string> calendarLinks)
    {
        var from = new DateTimeOffset(DateTime.Today);
        var to = from.AddDays(2);
        var sources = new List<IReadOnlyList<CalendarEvent>>();

        var (windowsEvents, calendars) = await ReadWindowsAsync(from, to);
        sources.Add(windowsEvents);

        var wanted = calendarLinks.Select(Normalize).Where(l => l is not null).Cast<string>().Distinct().ToList();
        foreach (var gone in links.Keys.Except(wanted).ToList()) links.Remove(gone);
        var broken = new List<string>();
        foreach (var link in wanted)
        {
            if (!links.TryGetValue(link, out var cached) || DateTimeOffset.Now - cached.Read > linkEvery)
                links[link] = cached = (await DownloadAsync(link) ?? cached.Text, DateTimeOffset.Now);
            if (cached.Text is not { } text || !text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            {
                broken.Add(link);
                continue;
            }
            sources.Add(ICalendar.Parse(text, from, to));
        }
        Latest = new Snapshot(Agenda.Merge(sources), calendars, broken, DateTimeOffset.Now);
    }

    /// <summary>webcal:// is https://; anything else that isn't a web address is left out.</summary>
    private static string? Normalize(string link)
    {
        var text = link.Trim();
        if (text.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text["webcal://".Length..];
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri.AbsoluteUri : null;
    }

    private static async Task<string?> DownloadAsync(string link)
    {
        try
        {
            using var response = await http.GetAsync(link);
            if (!response.IsSuccessStatusCode)
            {
                Log.Info($"A calendar link answered {(int)response.StatusCode}");
                return null;
            }
            return await response.Content.ReadAsStringAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            Log.Info($"Couldn't read a calendar link: {e.Message}");
            return null;
        }
    }

    private async Task<(IReadOnlyList<CalendarEvent> Events, int? Calendars)> ReadWindowsAsync(DateTimeOffset from, DateTimeOffset to)
    {
        if (store is null && DateTimeOffset.Now - storeTried > linkEvery)
        {
            storeTried = DateTimeOffset.Now;
            try
            {
                store = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AllCalendarsReadOnly);
            }
            catch (Exception e)
            {
                // Settings › Privacy & security › Calendar can turn it off for desktop apps.
                Log.Info($"Windows' calendars aren't available: {e.Message}");
            }
        }
        if (store is null) return ([], null);
        try
        {
            var calendars = await store.FindAppointmentCalendarsAsync();
            var options = new FindAppointmentsOptions { IncludeHidden = false, MaxCount = 200 };
            foreach (var property in new[]
                     {
                         AppointmentProperties.Subject, AppointmentProperties.StartTime, AppointmentProperties.Duration, AppointmentProperties.AllDay,
                         AppointmentProperties.Location, AppointmentProperties.OnlineMeetingLink, AppointmentProperties.IsCanceledMeeting,
                         AppointmentProperties.UserResponse, AppointmentProperties.Details,
                     })
                options.FetchProperties.Add(property);
            var appointments = await store.FindAppointmentsAsync(from, to - from, options);
            var events = new List<CalendarEvent>();
            foreach (var a in appointments)
            {
                if (a.IsCanceledMeeting || a.UserResponse == AppointmentParticipantResponse.Declined) continue;
                var title = string.IsNullOrWhiteSpace(a.Subject) ? Strings.T("Untitled") : a.Subject.Trim();
                var location = string.IsNullOrWhiteSpace(a.Location) ? null : a.Location.Trim();
                var link = Agenda.MeetingLink(a.OnlineMeetingLink) ?? Agenda.MeetingLink(location) ?? Agenda.MeetingLink(a.Details);
                if (a.AllDay)
                {
                    var day = new DateTimeOffset(a.StartTime.Date);
                    var days = Math.Max(1, (int)Math.Round(a.Duration.TotalDays));
                    events.Add(new CalendarEvent(title, day, new DateTimeOffset(a.StartTime.Date.AddDays(days)), true, location, link));
                }
                else events.Add(new CalendarEvent(title, a.StartTime, a.StartTime + a.Duration, false, location, link));
            }
            return (events, calendars.Count);
        }
        catch (Exception e)
        {
            Log.Info($"Couldn't read Windows' calendars: {e.Message}");
            store = null;
            return ([], null);
        }
    }
}
