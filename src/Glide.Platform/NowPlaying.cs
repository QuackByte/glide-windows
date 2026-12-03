using Windows.Media.Control;

namespace Glide.Platform;

/// <summary>What's playing, from Windows' media controls (the same source as the volume flyout): any app that shows there, browsers included.</summary>
public sealed class NowPlaying
{
    public sealed record Track(string Title, string? Artist, bool Playing);

    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private bool unavailable;

    /// <summary>The current session's track, or null when nothing is playing or paused.</summary>
    public async Task<Track?> CurrentAsync()
    {
        try
        {
            if (await Manager() is not { } sessions || sessions.GetCurrentSession() is not { } session) return null;
            var properties = await session.TryGetMediaPropertiesAsync();
            if (properties is null || string.IsNullOrWhiteSpace(properties.Title)) return null;
            var playing = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return new Track(properties.Title.Trim(), string.IsNullOrWhiteSpace(properties.Artist) ? null : properties.Artist.Trim(), playing);
        }
        catch (Exception e)
        {
            Log.Debug($"Couldn't read what's playing: {e.Message}");
            return null;
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            if (await Manager() is { } sessions && sessions.GetCurrentSession() is { } session)
                await session.TryTogglePlayPauseAsync();
        }
        catch (Exception e)
        {
            Log.Error("Couldn't play or pause", e);
        }
    }

    private async Task<GlobalSystemMediaTransportControlsSessionManager?> Manager()
    {
        if (manager is not null || unavailable) return manager;
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception e)
        {
            unavailable = true;
            Log.Error("Windows' media controls aren't available", e);
        }
        return manager;
    }
}
