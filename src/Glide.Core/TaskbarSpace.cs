namespace Glide.Core;

/// <summary>The free part of a taskbar, where the bar goes when it's in there. In screen pixels.</summary>
/// <param name="Frame">The free space, as tall as the taskbar.</param>
/// <param name="Centered">Whether the bar sits in the middle of it (between left-aligned icons and the tray) or at its left.</param>
public sealed record TaskbarSpace(Rect Frame, bool Centered)
{
    /// <summary>Left of the icons when they're centered, else between them and the tray. Null when neither has room.</summary>
    /// <param name="start">Where the free space on the left starts: the taskbar's edge, or after the widgets.</param>
    /// <param name="minimum">The least room worth using.</param>
    public static TaskbarSpace? Find(Rect taskbar, double start, double iconsLeft, double iconsRight, double trayLeft, double margin, double minimum)
    {
        var left = iconsLeft - start - 2 * margin;
        var right = trayLeft - iconsRight - 2 * margin;
        if (left >= minimum && (left >= right || left >= taskbar.Width / 4)) return new(taskbar with { X = start + margin, Width = left }, false);
        return right >= minimum ? new(taskbar with { X = iconsRight + margin, Width = right }, true) : null;
    }
}
