using System.Net.NetworkInformation;
using Glide.Core;
using Glide.Platform;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using static Glide.Core.Strings;
using Visibility = Microsoft.UI.Xaml.Visibility;

namespace Glide;

/// <summary>
/// The bar on each monitor, with what Settings › Top bar picks: workspaces, a map of the columns,
/// window icons, the layout, the app in front, and live figures (media, Claude Code, CPU…).
/// Columns tile beside it, unless it's in the taskbar's free space. It never takes focus.
/// </summary>
internal sealed class TopBars(GlideHost host)
{
    private sealed class Shown(Window window, nint handle)
    {
        public Window Window { get; } = window;
        public nint Handle { get; } = handle;
        public TopBar? Bar { get; set; }
        /// <summary>The backdrop in use: translucent, and dark or light.</summary>
        public (bool Translucent, bool Dark, bool Clear)? Backdrop { get; set; }
        /// <summary>The taskbar it's in, or 0.</summary>
        public nint Taskbar { get; set; }
        public bool Fitting { get; set; }
        /// <summary>The live items' text, updated in place every couple of seconds.</summary>
        public Dictionary<TopBarItem, (TextBlock Text, FontIcon? Icon, FrameworkElement Root)> Live { get; } = [];
        /// <summary>The Claude item's two limit bars (5-hour, weekly), when it's shown.</summary>
        public List<MiniBar> ClaudeBars { get; } = [];
    }

    /// <summary>A thin bar with its percentage, for a limit in the bar itself.</summary>
    private sealed record MiniBar(FrameworkElement Root, Border Fill, TextBlock Text, double Width);

    /// <summary>One theme's colors. Set by hand rather than from the app's theme resources, since a bar can be dark in a light app.</summary>
    private sealed record Palette(Color Background, Color Text, Color Secondary, Color Faint, bool Dark);

    private static readonly Palette darkPalette = new(Color.FromArgb(255, 0x20, 0x20, 0x20), Colors.White, Color.FromArgb(0xC8, 255, 255, 255), Color.FromArgb(0x30, 255, 255, 255), true);
    private static readonly Palette lightPalette = new(Color.FromArgb(255, 0xF3, 0xF3, 0xF3), Color.FromArgb(255, 0x1A, 0x1A, 0x1A), Color.FromArgb(0xA0, 0, 0, 0), Color.FromArgb(0x24, 0, 0, 0), false);

    private readonly List<Shown> windows = [];
    private readonly SystemStats stats = new();
    private readonly NowPlaying media = new();
    private readonly ClaudeUsage claude = new();
    private readonly DeviceUse deviceUse = new();
    private readonly BluetoothDevices bluetooth = new();
    private readonly Calendars calendars = new();
    private DeviceUse.InUse? inUse;
    private BluetoothDevices.State? bluetoothState;
    private bool bluetoothReading, calendarReading;
    /// <summary>How the devices were last shown, to show them again at once when the setting changes.</summary>
    private BluetoothLabel? bluetoothLabel;
    /// <summary>The calendar links last read, to read again at once when they change.</summary>
    private string calendarLinks = "";
    /// <summary>The event the bar shows, for its card and its click.</summary>
    private CalendarEvent? nextEvent;
    private IReadOnlyList<TopBar> current = [];
    private DispatcherQueueTimer? liveTimer;
    private int ticks;
    private bool claudeRefreshing;
    private bool? systemDark;
    private ClaudeUsage.Snapshot? claudeUsage;
    private ProcessUsage processes = new();
    /// <summary>The busiest apps, read while the CPU or memory hover card is open.</summary>
    private IReadOnlyList<(string App, double Percent)>? topCpu;
    private IReadOnlyList<(string App, long Bytes)>? topMemory;
    /// <summary>The bar's size against the usual one, for text and icons; set while drawing a bar.</summary>
    private double zoom = 1;
    /// <summary>The live items' latest text, tooltip and icon, so a bar drawn between ticks starts with them.</summary>
    private readonly Dictionary<TopBarItem, (string? Text, string? Tip, Color? Color, string? Glyph)> live = [];
    /// <summary>
    /// Windows 11 rounds the bar's corners by 8. Everything highlighted inside it (the workspace,
    /// a hovered button) keeps the same gap from every edge and the radius that's left, so the
    /// corners run parallel.
    /// </summary>
    private const double BarRadius = 8, Inset = 4, InnerRadius = BarRadius - Inset;
    /// <summary>Between the bar's groups (workspaces, the map, the icons…), the same everywhere.</summary>
    private const double GroupSpacing = 8;
    private static readonly Color amber = Color.FromArgb(255, 0xE8, 0x9B, 0x00), red = Color.FromArgb(255, 0xE8, 0x11, 0x23);

    public void Show(IReadOnlyList<TopBar> bars)
    {
        current = bars;
        // Explorer restarting takes the windows in its taskbar along: those are made again.
        foreach (var gone in windows.Where(w => !OverlayWindows.Exists(w.Handle)).ToList())
        {
            Log.Info("The bar's window went away with the taskbar; making another");
            windows.Remove(gone);
        }
        if (bluetoothLabel is { } label && label != BluetoothLabelSetting) ShowBluetooth(bluetoothState);
        while (windows.Count < bars.Count)
        {
            var window = new Window();
            var handle = Overlay.Prepare(window, topmost: false, activates: false);
            OverlayWindows.HideBorder(handle);
            windows.Add(new Shown(window, handle));
        }
        for (var i = 0; i < windows.Count; i++)
        {
            var shown = windows[i];
            if (i >= bars.Count)
            {
                shown.Window.AppWindow.Hide();
                shown.Bar = null;
                continue;
            }
            var bar = bars[i];
            if (shown.Bar is null || shown.Bar.Content != bar.Content) Render(shown, bar);
            if (bar.Style.InTaskbar)
            {
                shown.Bar = bar;
                Fit(shown);
                continue;
            }
            if (shown.Taskbar != 0)
            {
                OverlayWindows.SetOwner(shown.Handle, shown.Taskbar = 0);
                shown.Bar = null;
            }
            var frame = bar.Frame;
            if (shown.Bar?.Frame != frame || !shown.Window.AppWindow.IsVisible)
            {
                shown.Window.AppWindow.MoveAndResize(new RectInt32((int)frame.X, (int)frame.Y, (int)frame.Width, (int)frame.Height));
                shown.Window.AppWindow.Show(activateWindow: false);
                // WinUI puts the border back as it shows the window.
                OverlayWindows.HideBorder(shown.Handle);
            }
            shown.Bar = bar;
        }
        UpdateLiveTimer();
    }

    /// <summary>
    /// Sizes a bar in the taskbar to what it shows, so the rest of the taskbar still takes clicks.
    /// Without room for everything, the least important items give way.
    /// </summary>
    private static void Fit(Shown shown)
    {
        if (shown.Bar is not { Style.InTaskbar: true } bar || shown.Window.Content is not Grid content || !OverlayWindows.Exists(shown.Handle)) return;
        var space = bar.Frame;
        var parts = content.Children.OfType<FrameworkElement>().SelectMany(c => c is Panel row ? row.Children.OfType<FrameworkElement>() : [c])
            .Where(e => e.Tag is TopBarItem).ToDictionary(e => (TopBarItem)e.Tag);
        foreach (var part in parts.Values) part.Visibility = Visibility.Visible;
        double Width()
        {
            content.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(content.DesiredSize.Width * bar.Scale);
        }
        var width = Width();
        foreach (var item in TopBarItems.FirstToGo)
        {
            if (width <= space.Width) break;
            if (!parts.TryGetValue(item, out var part)) continue;
            part.Visibility = Visibility.Collapsed;
            width = Width();
        }
        width = Math.Min(width, space.Width);
        var x = bar.Centered ? space.X + (space.Width - width) / 2 : space.X;
        var frame = new RectInt32((int)x, (int)space.Y, (int)width, (int)space.Height);
        if (shown.Taskbar != bar.Taskbar) OverlayWindows.SetOwner(shown.Handle, shown.Taskbar = bar.Taskbar);
        var window = shown.Window.AppWindow;
        if (window.IsVisible && window.Position == new PointInt32(frame.X, frame.Y) && window.Size == new SizeInt32(frame.Width, frame.Height)) return;
        window.MoveAndResize(frame);
        window.Show(activateWindow: false);
        OverlayWindows.HideBorder(shown.Handle);
    }

    /// <summary>Fits the bar again once the figures changing now are all in.</summary>
    private static void FitSoon(Shown shown)
    {
        if (shown.Fitting || shown.Bar is not { Style.InTaskbar: true }) return;
        shown.Fitting = shown.Window.DispatcherQueue.TryEnqueue(() =>
        {
            shown.Fitting = false;
            Fit(shown);
        });
    }

    public void Close()
    {
        liveTimer?.Stop();
        foreach (var shown in windows) shown.Window.Close();
        windows.Clear();
        stats.Dispose();
    }

    // Drawing

    private bool IsDark(BarTheme theme) => theme switch
    {
        BarTheme.Dark => true,
        BarTheme.Light => false,
        _ => systemDark ??= SystemIsDark(),
    };

    /// <summary>Windows' mode: the taskbar's own for a bar in there, else the one for apps.</summary>
    private bool SystemIsDark()
    {
        var mode = current.Any(b => b.Style.InTaskbar) ? "SystemUsesLightTheme" : "AppsUseLightTheme";
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue(mode) is not int light || light == 0;
    }

    private void Render(Shown shown, TopBar bar)
    {
        var style = bar.Style;
        // On the taskbar's background only its own mode is readable.
        if (shown.Backdrop?.Clear != style.InTaskbar) systemDark = null;
        var dark = IsDark(style.InTaskbar ? BarTheme.System : style.Theme);
        var palette = dark ? darkPalette : lightPalette;
        if (shown.Backdrop != (style.Translucent, dark, style.InTaskbar))
        {
            if (style.InTaskbar) ClearBackdrop.Prepare(shown.Handle);
            shown.Window.SystemBackdrop = style.InTaskbar ? new ClearBackdrop() : style.Translucent ? new BarBackdrop(dark) : null;
            shown.Backdrop = (style.Translucent, dark, style.InTaskbar);
            OverlayWindows.SetRounded(shown.Handle, !style.InTaskbar);
        }
        zoom = style.Size.Height() / TopBarSize.Medium.Height();
        var accent = Accent(style);
        var onAccent = Luminance(accent) > 0.6 ? Color.FromArgb(255, 0, 0, 0) : Colors.White;

        var grid = new Grid
        {
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light,
            // In the taskbar, as tall as what Windows highlights in there.
            Padding = style.InTaskbar ? new Thickness(0, 8, 0, 8) : new Thickness(Inset),
            ColumnSpacing = GroupSpacing,
            Background = style.Translucent || style.InTaskbar ? new SolidColorBrush(Colors.Transparent) : new SolidColorBrush(palette.Background),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                // In the taskbar the window is as wide as its content (see Fit), with nothing left over to share out.
                new ColumnDefinition { Width = style.InTaskbar ? GridLength.Auto : new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = GroupSpacing, VerticalAlignment = VerticalAlignment.Stretch };
        foreach (var item in style.Shown(0))
        {
            switch (item)
            {
                case TopBarItem.Workspaces:
                    left.Children.Add(Reorderable(Workspaces(bar, palette, accent, onAccent), item, left));
                    break;
                case TopBarItem.Minimap when bar.Tiles.Count > 0:
                    left.Children.Add(Reorderable(TileMap(bar, palette, accent), item, left));
                    break;
                case TopBarItem.Minimap when bar.Columns.Count > 0:
                    left.Children.Add(Reorderable(Minimap(bar, palette, accent), item, left));
                    break;
                case TopBarItem.WindowIcons when bar.Windows.Count > 0:
                    left.Children.Add(Reorderable(WindowIcons(bar, palette), item, left));
                    break;
                case TopBarItem.Layout when bar.Layout.Length > 0:
                    // An icon of the layout, and the number of columns when tiled; the words are in the tooltip.
                    var layoutContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
                    layoutContent.Children.Add(LayoutIcon(bar.Mode, palette));
                    if (bar.Mode == LayoutMode.Tiled) layoutContent.Children.Add(Label(bar.TiledColumns.ToString(Culture), palette.Secondary));
                    var layout = FlatButton(layoutContent);
                    ToolTipService.SetToolTip(layout, $"{bar.Layout}\n{GlideAction.ToggleLayout.Title()}");
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(layout, bar.Layout);
                    var device = bar.Device;
                    layout.Click += (_, _) => host.ToggleLayoutOn(device);
                    left.Children.Add(Reorderable(layout, item, left));
                    break;
            }
        }
        grid.Children.Add(left);

        if (style.Shows(TopBarItem.FocusedApp))
        {
            var app = Label(bar.FocusedApp ?? "", bar.IsFocused ? palette.Text : palette.Secondary);
            app.TextTrimming = TextTrimming.CharacterEllipsis;
            app.Tag = TopBarItem.FocusedApp;
            if (style.InTaskbar) app.MaxWidth = 200;
            Grid.SetColumn(app, 1);
            grid.Children.Add(app);
        }

        // The live items are buttons with room of their own around their text: little more is needed between them.
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Stretch };
        shown.Live.Clear();
        foreach (var item in style.Shown(2))
        {
            var text = Label("", palette.Secondary);
            // The usual color, for going back to after a warning color.
            text.Tag = text.Foreground;
            text.MaxWidth = item switch
            {
                TopBarItem.NowPlaying => 280,
                TopBarItem.NextEvent => 300,
                TopBarItem.Bluetooth => 200,
                _ => double.PositiveInfinity,
            };
            // Room for the widest value, with digits all one width, so figures changing don't push the others around.
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
            text.MinWidth = WidestText(item).Select(t => Width(t, text)).DefaultIfEmpty(0).Max();
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            // Windows' own icon in front of the figure (Claude has its app's icon instead).
            FontIcon? icon = null;
            FrameworkElement content = text;
            if (item != TopBarItem.ClaudeUsage && item != TopBarItem.Clock)
            {
                icon = new FontIcon
                {
                    FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"),
                    FontSize = 14 * zoom,
                    Foreground = new SolidColorBrush(palette.Secondary),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                // The usual color, for going back to after a warning color.
                icon.Tag = icon.Foreground;
                var withIcon = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                withIcon.Children.Add(icon);
                withIcon.Children.Add(text);
                content = withIcon;
                rows.AddOrUpdate(text, withIcon);
            }
            FrameworkElement element = content;
            switch (item)
            {
                case TopBarItem.NowPlaying:
                    var play = FlatButton(content);
                    play.Click += async (_, _) =>
                    {
                        await media.TogglePlayPauseAsync();
                        await RefreshMediaAsync();
                    };
                    element = play;
                    break;
                case TopBarItem.ClaudeUsage:
                    // Claude's own icon, from the Claude app installed here, in place of the word.
                    var claudeContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                    if (ClaudeIcon(14 * zoom) is { } claudeIcon) claudeContent.Children.Add(claudeIcon);
                    else claudeContent.Children.Add(Label("Claude", palette.Secondary));
                    claudeContent.Children.Add(text);
                    shown.ClaudeBars.Clear();
                    for (var i = 0; i < 2; i++)
                    {
                        var limit = NewMiniBar(palette);
                        shown.ClaudeBars.Add(limit);
                        claudeContent.Children.Add(limit.Root);
                    }
                    var claudeButton = FlatButton(claudeContent);
                    claudeButton.Click += (_, _) => GlideHost.OpenLink("https://claude.ai/settings/usage");
                    element = claudeButton;
                    break;
                case TopBarItem.Volume:
                    var volume = FlatButton(content);
                    volume.Click += (_, _) =>
                    {
                        AudioVolume.ToggleMute();
                        RefreshVolume();
                    };
                    volume.PointerWheelChanged += (_, e) =>
                    {
                        var delta = e.GetCurrentPoint(volume).Properties.MouseWheelDelta;
                        AudioVolume.Nudge(delta > 0 ? 2 : -2);
                        RefreshVolume();
                        e.Handled = true;
                    };
                    // A right click opens Windows' sound settings.
                    volume.RightTapped += (_, _) => GlideHost.OpenLink("ms-settings:sound");
                    element = volume;
                    break;
                default:
                    // The rest open where Windows shows more: Task Manager, Settings, the calendar.
                    var opens = FlatButton(content);
                    opens.Click += (_, _) => Open(item);
                    element = opens;
                    break;
            }
            // One tooltip, filled as it opens: Claude's is a card of its own, and replacing a tooltip would close it.
            var tip = new ToolTip { RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light };
            tip.Opened += (_, _) => tip.Content = TipContent(item, palette);
            ToolTipService.SetToolTip(element, tip);
            shown.Live[item] = (text, icon, element);
            ShowLive(shown.Live[item], item);
            if (item == TopBarItem.ClaudeUsage) ShowClaudeBars(shown, palette);
            right.Children.Add(Reorderable(element, item, right));
        }
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        // Text measures as nothing until it's loaded, so the bar takes its real width then.
        if (style.InTaskbar) grid.Loaded += (_, _) => FitSoon(shown);
        shown.Window.Content = grid;
    }

    /// <summary>The item being moved with Ctrl + drag: its wrapper, where the pointer went down, and its row.</summary>
    private (TopBarItem Item, Border Wrapper, Panel Row, double StartX)? moving;

    /// <summary>
    /// An item in a wrapper that Ctrl + drag moves along its side of the bar, onto another item's
    /// place. Taking the pointer from the item keeps that click from doing what a click does.
    /// </summary>
    private Border Reorderable(UIElement element, TopBarItem item, Panel row)
    {
        var wrapper = new Border { Child = element, Tag = item, Background = new SolidColorBrush(Colors.Transparent) };
        wrapper.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            var point = e.GetCurrentPoint(row);
            // Ctrl's state from Windows itself: the bar never has the keyboard, so the event's own modifiers can miss it.
            if (!point.Properties.IsLeftButtonPressed || (GetAsyncKeyState(0x11) & 0x8000) == 0) return;
            // The button under the pointer has it already; it lets go first (and so won't click).
            for (var holder = e.OriginalSource as DependencyObject; holder is not null && holder != wrapper; holder = VisualTreeHelper.GetParent(holder))
                if (holder is UIElement inner) inner.ReleasePointerCapture(e.Pointer);
            if (!wrapper.CapturePointer(e.Pointer)) return;
            moving = (item, wrapper, row, point.Position.X);
            wrapper.RenderTransform = new TranslateTransform();
            wrapper.Opacity = 0.7;
            Canvas.SetZIndex(wrapper, 1);
            e.Handled = true;
        }), handledEventsToo: true);
        wrapper.AddHandler(UIElement.PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            if (moving?.Wrapper != wrapper || wrapper.RenderTransform is not TranslateTransform shift) return;
            shift.X = e.GetCurrentPoint(row).Position.X - moving.Value.StartX;
            e.Handled = true;
        }), handledEventsToo: true);
        wrapper.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            if (moving?.Wrapper != wrapper) return;
            e.Handled = true;
            // Where the item's middle was let go: on another item of the row, it takes that one's place.
            var middle = wrapper.TransformToVisual(row).TransformPoint(new Windows.Foundation.Point(wrapper.ActualWidth / 2, 0)).X;
            var target = row.Children.OfType<Border>().FirstOrDefault(other =>
            {
                if (other == wrapper || other.Tag is not TopBarItem) return false;
                var left = other.TransformToVisual(row).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
                return middle >= left && middle < left + other.ActualWidth;
            })?.Tag as TopBarItem?;
            EndMoving();
            // After this event: moving it draws the bars again, this one with them.
            if (target is { } place) wrapper.DispatcherQueue.TryEnqueue(() => host.MoveTopBarItem(item, place));
        }), handledEventsToo: true);
        wrapper.PointerCaptureLost += (_, _) => { if (moving?.Wrapper == wrapper) EndMoving(); };
        return wrapper;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private void EndMoving()
    {
        if (moving is not { } move) return;
        moving = null;
        move.Wrapper.RenderTransform = null;
        move.Wrapper.Opacity = 1;
        Canvas.SetZIndex(move.Wrapper, 0);
        move.Wrapper.ReleasePointerCaptures();
    }

    private StackPanel Workspaces(TopBar bar, Palette palette, Color accent, Color onAccent)
    {
        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        foreach (var (number, isActive, count) in bar.Workspaces)
        {
            var highlighted = isActive && bar.IsFocused;
            var color = highlighted ? onAccent : isActive ? palette.Text : palette.Secondary;
            var text = Label(number.ToString(), color);
            text.FontWeight = isActive ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
            // Empty workspaces are greyed out.
            if (count == 0 && !isActive) text.Opacity = 0.35;
            var badge = FlatButton(text);
            badge.MinWidth = 30 * zoom;
            badge.Background = new SolidColorBrush(highlighted ? accent : isActive ? palette.Faint : Colors.Transparent);
            var description = T("Workspace {0} — {1}", number, count == 1 ? T("1 window") : T("{0} windows", count));
            ToolTipService.SetToolTip(badge, description);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(badge, description);
            var device = bar.Device;
            badge.Click += (_, _) => host.ActivateWorkspace(device, number);
            badges.Children.Add(badge);
        }
        return badges;
    }

    /// <summary>A block per column: lit while on screen, in the highlight color when focused. A click goes there.</summary>
    private StackPanel Minimap(TopBar bar, Palette palette, Color accent)
    {
        var map = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (window, onScreen, focused) in bar.Columns)
        {
            var block = new Border
            {
                Width = 14 * zoom,
                Height = 10 * zoom,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(focused ? accent : onScreen ? palette.Secondary : palette.Faint),
            };
            block.Tapped += (_, _) => host.GoTo(window);
            map.Children.Add(block);
        }
        return map;
    }

    /// <summary>The tiled layout in small, in the screen's shape: each tile where it is, the focused one in the highlight color. A click goes there.</summary>
    private Canvas TileMap(TopBar bar, Palette palette, Color accent)
    {
        var height = 16 * zoom;
        var width = Math.Round(height * Math.Clamp(bar.Aspect, 1, 3.6));
        var map = new Canvas { Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center };
        // The focused tile last, so it's on top when tiles overlap (full screen).
        foreach (var (window, frame, focused) in bar.Tiles.OrderBy(t => t.Focused))
        {
            var tile = new Border
            {
                Width = Math.Max(frame.Width * width - 1.5, 2),
                Height = Math.Max(frame.Height * height - 1.5, 2),
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(focused ? accent : palette.Secondary),
                Opacity = focused ? 1 : 0.55,
            };
            Canvas.SetLeft(tile, frame.X * width);
            Canvas.SetTop(tile, frame.Y * height);
            tile.Tapped += (_, _) => host.GoTo(window);
            map.Children.Add(tile);
        }
        return map;
    }

    /// <summary>Scrolling: a strip of columns running off both sides. Tiled: a half and two quarters, as the spiral starts.</summary>
    private Canvas LayoutIcon(LayoutMode mode, Palette palette)
    {
        var size = 14 * zoom;
        var icon = new Canvas { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        void Block(double x, double y, double w, double h, double opacity = 1)
        {
            var block = new Border { Width = w * size, Height = h * size, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(palette.Secondary), Opacity = opacity };
            Canvas.SetLeft(block, x * size);
            Canvas.SetTop(block, y * size);
            icon.Children.Add(block);
        }
        if (mode == LayoutMode.Tiled)
        {
            Block(0, 0.1, 0.46, 0.8);
            Block(0.54, 0.1, 0.46, 0.36);
            Block(0.54, 0.54, 0.46, 0.36);
        }
        else
        {
            Block(0, 0.2, 0.2, 0.6, 0.5);
            Block(0.28, 0.1, 0.44, 0.8);
            Block(0.8, 0.2, 0.2, 0.6, 0.5);
        }
        return icon;
    }

    private StackPanel WindowIcons(TopBar bar, Palette palette)
    {
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (window, title, focused) in bar.Windows)
        {
            var icon = (UIElement?)IconImages.For(window, 16 * zoom) ?? Label(title.Length > 0 ? title[..1] : "?", palette.Text);
            var button = FlatButton(icon);
            button.Padding = new Thickness(5, 0, 5, 0);
            button.Background = new SolidColorBrush(focused ? palette.Faint : Colors.Transparent);
            ToolTipService.SetToolTip(button, title.Length > 0 ? title : T("Untitled"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, title);
            button.Click += (_, _) => host.GoTo(window);
            icons.Children.Add(button);
        }
        return icons;
    }

    /// <summary>The longest each live item's text gets, to keep its room; none for media, whose titles vary anyway.</summary>
    private static IEnumerable<string> WidestText(TopBarItem item)
    {
        switch (item)
        {
            case TopBarItem.Cpu or TopBarItem.Memory or TopBarItem.Gpu or TopBarItem.Disk or TopBarItem.Volume or TopBarItem.Battery:
                yield return T("{0}%", 100);
                break;
            case TopBarItem.Network:
                yield return $"↓{TopBarItems.Compact(888.8e6)} ↑{TopBarItems.Compact(888.8e6)}";
                break;
            case TopBarItem.ClaudeUsage:
                yield return T("{0} tokens", TopBarItems.Compact(888.8e6));
                break;
            case TopBarItem.Clock:
                // Today's date (the bars are drawn again when it changes) at the widest times.
                var today = DateTime.Today;
                yield return ClockText(today.AddHours(23).AddMinutes(58));
                yield return ClockText(today.AddHours(12).AddMinutes(58));
                break;
        }
    }

    /// <summary>How wide a text is in the given text block's font.</summary>
    private static double Width(string text, TextBlock like)
    {
        var probe = new TextBlock { Text = text, FontSize = like.FontSize, FontFamily = like.FontFamily, FontWeight = like.FontWeight };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(probe, FontNumeralAlignment.Tabular);
        probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(probe.DesiredSize.Width);
    }

    private TextBlock Label(string text, Color color) => new()
    {
        Text = text,
        FontSize = 12 * zoom,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = new SolidColorBrush(color),
    };

    private static Button FlatButton(UIElement content) => new()
    {
        Content = content,
        Padding = new Thickness(8, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Stretch,
        CornerRadius = new CornerRadius(InnerRadius),
        BorderThickness = new Thickness(0),
        Background = new SolidColorBrush(Colors.Transparent),
    };

    private static Color Accent(TopBarStyle style)
    {
        if (style.AccentRgb is { } rgb) return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return Application.Current.Resources.TryGetValue("SystemAccentColor", out var color) && color is Color accent ? accent : Color.FromArgb(255, 0, 0x78, 0xD4);
    }

    private static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;

    // Live items

    private bool Wanted(TopBarItem item) => current.Any(b => b.Style.Shows(item));

    /// <summary>Live figures every two seconds while a bar shows something live.</summary>
    private void UpdateLiveTimer()
    {
        if (!current.Any(b => b.Style.Items.Any(i => i.IsLive())))
        {
            liveTimer?.Stop();
            return;
        }
        if (liveTimer is null)
        {
            liveTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            liveTimer.Interval = TimeSpan.FromSeconds(2);
            liveTimer.IsRepeating = true;
            liveTimer.Tick += (_, _) => Tick();
        }
        if (!liveTimer.IsRunning)
        {
            ticks = 0;
            Tick();
            liveTimer.Start();
        }
    }

    private void Tick()
    {
        // Windows switched between light and dark: draw the bars that follow it again.
        if (systemDark is { } wasDark && SystemIsDark() != wasDark)
        {
            systemDark = null;
            foreach (var shown in windows) shown.Bar = null;
            Show(current);
        }

        var reading = stats.Sample(cpu: Wanted(TopBarItem.Cpu), memory: Wanted(TopBarItem.Memory), gpu: Wanted(TopBarItem.Gpu),
                                   disk: Wanted(TopBarItem.Disk) && (ticks % 15 == 0 || !live.ContainsKey(TopBarItem.Disk)), network: Wanted(TopBarItem.Network), battery: Wanted(TopBarItem.Battery));
        // The busiest apps, only while their hover card is open; setting the figures below redraws it.
        if (TipOpen(TopBarItem.Cpu))
        {
            if (processes.TopCpu(3) is { Count: > 0 } busiest) topCpu = busiest;
        }
        else if (topCpu is not null)
        {
            topCpu = null;
            processes = new ProcessUsage();
        }
        topMemory = TipOpen(TopBarItem.Memory) ? processes.TopMemory(3) : null;
        Percent(TopBarItem.Cpu, reading.Cpu, v => T("CPU {0}%", v), Glyphs.Cpu);
        Percent(TopBarItem.Memory, reading.Memory, v => T("Memory {0}%", v), Glyphs.Memory);
        Percent(TopBarItem.Gpu, reading.Gpu, v => T("GPU {0}%", v), Glyphs.Gpu);
        if (reading.Disk is { } disk) Percent(TopBarItem.Disk, disk, v => T("Disk {0}%", v), Glyphs.Disk);
        if (reading.Network is { } network) ShowNetwork(network);
        if (reading.Battery is { } battery)
            Set(TopBarItem.Battery, T("{0}%", battery.Percent),
                battery.Charging ? T("Battery {0}%, charging", battery.Percent) : T("Battery {0}%", battery.Percent),
                glyph: Glyphs.Battery(battery.Percent, battery.Charging));
        else Set(TopBarItem.Battery, null);
        if (Wanted(TopBarItem.Clock))
        {
            var now = DateTime.Now;
            // A new day may be wider or narrower ("lun 1 dic" after "dom 30 nov"): size the clock for it.
            if (clockDay != now.Date)
            {
                var redraw = clockDay is not null;
                clockDay = now.Date;
                if (redraw)
                {
                    foreach (var shown in windows) shown.Bar = null;
                    Show(current);
                }
            }
            Set(TopBarItem.Clock, ClockText(now));
        }
        if (Wanted(TopBarItem.MicCamera)) ShowDeviceUse();
        if (Wanted(TopBarItem.Bluetooth) && (ticks % 3 == 0 || !live.ContainsKey(TopBarItem.Bluetooth))) RefreshBluetooth();
        if (Wanted(TopBarItem.NextEvent) || Wanted(TopBarItem.Clock))
        {
            var links = current.FirstOrDefault()?.Style.CalendarLinks ?? [];
            var key = string.Join(" ", links);
            if (ticks % 30 == 0 || key != calendarLinks) RefreshCalendars(links);
            calendarLinks = key;
            ShowNextEvent();
        }
        if (Wanted(TopBarItem.Volume)) RefreshVolume();
        if (Wanted(TopBarItem.NowPlaying)) _ = RefreshMediaAsync();
        if (Wanted(TopBarItem.ClaudeUsage) && (ticks % 30 == 0 || !live.ContainsKey(TopBarItem.ClaudeUsage))) RefreshClaude();
        ticks++;
    }

    private DateTime? clockDay;

    private static string ClockText(DateTime when) => $"{when.ToString("ddd d MMM", Culture)}  {when.ToString("t", Culture)}";

    /// <summary>A percentage with its icon; the tooltip says what it is.</summary>
    private void Percent(TopBarItem item, double? value, Func<double, string> tip, string glyph) =>
        Set(item, value is { } percent ? T("{0}%", Math.Round(percent)) : null, value is { } shown ? tip(Math.Round(shown)) : null, glyph: glyph);

    private void ShowNetwork(SystemStats.Connection network)
    {
        var glyph = network.Kind switch
        {
            null => Glyphs.Offline,
            NetworkInterfaceType.Wireless80211 => Glyphs.WiFi,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit => Glyphs.Ethernet,
            _ => Glyphs.Network,
        };
        var rates = network.Kind is not null && network.DownloadRate is { } down && network.UploadRate is { } up
            ? $"↓{TopBarItems.Compact(down)} ↑{TopBarItems.Compact(up)}"
            : "";
        Set(TopBarItem.Network, rates, NetworkText(network), glyph: glyph);
    }

    private static string NetworkText(SystemStats.Connection network)
    {
        var name = network.Kind switch
        {
            null => T("Offline"),
            NetworkInterfaceType.Wireless80211 => T("Wi-Fi"),
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit => T("Ethernet"),
            _ => T("Network"),
        };
        if (network.Kind is null || network.DownloadRate is not { } down || network.UploadRate is not { } up) return name;
        return $"{name}  ↓{TopBarItems.Compact(down)}B/s  ↑{TopBarItems.Compact(up)}B/s";
    }

    private void RefreshVolume()
    {
        if (AudioVolume.Current() is not var (percent, muted))
            Set(TopBarItem.Volume, null);
        else if (muted)
            Set(TopBarItem.Volume, "", T("Muted"), glyph: Glyphs.Muted);
        else
            Set(TopBarItem.Volume, T("{0}%", percent), T("Volume {0}%", percent), glyph: Glyphs.Volume(percent));
    }

    private async Task RefreshMediaAsync()
    {
        var track = await media.CurrentAsync();
        Set(TopBarItem.NowPlaying, track is null ? null : $"{track.Title}{(track.Artist is { } artist ? " — " + artist : "")}",
            glyph: track is { Playing: false } ? Glyphs.Paused : Glyphs.Music);
    }

    private void RefreshClaude()
    {
        if (claudeRefreshing) return;
        claudeRefreshing = true;
        var queue = DispatcherQueue.GetForCurrentThread();
        Task.Run(async () =>
        {
            try
            {
                await claude.RefreshAsync();
            }
            catch (Exception e)
            {
                Log.Error("Couldn't read Claude usage", e);
            }
            queue.TryEnqueue(() =>
            {
                claudeRefreshing = false;
                ShowClaude(claude.Latest);
            });
        });
    }

    /// <summary>
    /// The plan's 5-hour and weekly use when Claude Code is signed in, else today's tokens; amber
    /// from 75% of a limit and red from 90%. Hovering shows <see cref="ClaudeCard"/>.
    /// </summary>
    private void ShowClaude(ClaudeUsage.Snapshot usage)
    {
        claudeUsage = usage;
        // With the plan's limits, two bars say it all ("" shows the item with no text); else today's tokens.
        string? text = usage.Plan is { } plan && (plan.FiveHour ?? plan.Week) is not null ? ""
            : usage.Today is { } today ? T("{0} tokens", TopBarItems.Compact(today.Total))
            : null;
        Set(TopBarItem.ClaudeUsage, text);
        foreach (var shown in windows)
            if (shown.Bar is { } bar) ShowClaudeBars(shown, IsDark(bar.Style.Theme) ? darkPalette : lightPalette);
    }

    /// <summary>The 5-hour and weekly limits as bars, amber from 75% and red from 90%.</summary>
    private void ShowClaudeBars(Shown shown, Palette palette)
    {
        if (shown.ClaudeBars.Count < 2) return;
        var plan = claudeUsage?.Plan;
        ClaudePlan.Limit?[] limits = [plan?.FiveHour, plan?.Week];
        for (var i = 0; i < 2; i++)
        {
            var bar = shown.ClaudeBars[i];
            if (limits[i] is not { } limit)
            {
                bar.Root.Visibility = Visibility.Collapsed;
                continue;
            }
            bar.Root.Visibility = Visibility.Visible;
            var color = Severity(limit.Used) ?? palette.Secondary;
            bar.Fill.Width = Math.Max(limit.Used / 100 * bar.Width, limit.Used > 0 ? 2 : 0);
            bar.Fill.Background = new SolidColorBrush(color);
            bar.Text.Text = T("{0}%", Math.Round(limit.Used));
            bar.Text.Foreground = new SolidColorBrush(Severity(limit.Used) ?? palette.Secondary);
        }
    }

    private MiniBar NewMiniBar(Palette palette)
    {
        var width = 26 * zoom;
        var fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Width = 0 };
        var track = new Grid
        {
            Width = width,
            Height = 4 * zoom,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(palette.Faint),
            VerticalAlignment = VerticalAlignment.Center,
        };
        track.Children.Add(fill);
        var text = Label("", palette.Secondary);
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.MinWidth = Width(T("{0}%", 100), text);
        var root = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        root.Children.Add(track);
        root.Children.Add(text);
        return new MiniBar(root, fill, text, width);
    }

    private static Color? Severity(double used) => used >= 90 ? red : used >= 75 ? amber : null;

    private static string LimitName(string window) => window switch
    {
        "five_hour" => T("5-hour limit"),
        "seven_day" => T("Weekly limit"),
        "seven_day_opus" => T("Weekly Opus limit"),
        "seven_day_sonnet" => T("Weekly Sonnet limit"),
        var other => char.ToUpperInvariant(other[0]) + other[1..].Replace('_', ' '),
    };

    /// <summary>What a live item's tooltip shows as it opens.</summary>
    private object TipContent(TopBarItem item, Palette palette)
    {
        switch (item)
        {
            case TopBarItem.ClaudeUsage when claudeUsage is { } usage:
                return ClaudeCard(usage, palette);
            case TopBarItem.Bluetooth when bluetoothState is { } state:
                return BluetoothCard(state, palette);
            case TopBarItem.NextEvent when nextEvent is { } next:
                return EventCard(next, palette);
            case TopBarItem.Clock:
                return ClockCard(palette);
            case TopBarItem.Cpu:
                // The first reading only starts the count; the next tick fills it in.
                if (topCpu is null) topCpu = processes.TopCpu(3) is { Count: > 0 } first ? first : null;
                return TopApps(item, Glyphs.Cpu, topCpu?.Select(a => (a.App, T("{0}%", Math.Round(a.Percent, a.Percent < 10 ? 1 : 0)), a.Percent / 100)), palette);
            case TopBarItem.Memory:
                topMemory ??= processes.TopMemory(3);
                var total = (double)Math.Max(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, 1);
                return TopApps(item, Glyphs.Memory, topMemory.Select(a => (a.App, TopBarItems.Compact(a.Bytes) + "B", a.Bytes / total)), palette);
            default:
                return Tip(item);
        }
    }

    /// <summary>A card like Claude's: the figure, then the apps using the most, each with its share as a bar.</summary>
    private StackPanel TopApps(TopBarItem item, string glyph, IEnumerable<(string App, string Amount, double Share)>? apps, Palette palette)
    {
        var card = Card();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(new FontIcon { FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), Glyph = glyph, FontSize = 16, Foreground = new SolidColorBrush(palette.Text) });
        header.Children.Add(CardLine(live.GetValueOrDefault(item).Tip ?? item.Title(), palette.Text, strong: true));
        card.Children.Add(header);
        card.Children.Add(CardLine(T("Using the most:"), palette.Secondary, top: 6));
        if (apps is null) card.Children.Add(CardLine(T("Measuring…"), palette.Secondary));
        else
        {
            foreach (var (app, amount, share) in apps)
            {
                card.Children.Add(Row(CardLine(app, palette.Text), CardLine(amount, palette.Secondary), top: 6));
                card.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = Math.Clamp(share, 0, 1), Height = 4, MinHeight = 4 });
            }
        }
        card.Children.Add(CardLine(T("Click to open Task Manager."), palette.Secondary, top: 10));
        return card;
    }

    private static StackPanel Card() => new() { Spacing = 4, MinWidth = 260, MaxWidth = 360, Padding = new Thickness(2, 4, 2, 4) };

    private static TextBlock CardLine(string text, Color color, bool strong = false, double top = 0) => new()
    {
        Text = text,
        Foreground = new SolidColorBrush(color),
        FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, top, 0, 0),
    };

    /// <summary>A name on the left and a figure on the right.</summary>
    private static Grid Row(TextBlock name, TextBlock figure, double top = 0)
    {
        var row = new Grid { Margin = new Thickness(0, top, 0, 0), ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.TextWrapping = TextWrapping.NoWrap;
        row.Children.Add(name);
        Grid.SetColumn(figure, 1);
        row.Children.Add(figure);
        return row;
    }

    // Microphone and camera

    /// <summary>An icon for each device in use, in amber, like Windows' own indicator; hidden while neither is.</summary>
    private void ShowDeviceUse()
    {
        var use = deviceUse.Current();
        inUse = use;
        if (!use.Any)
        {
            Set(TopBarItem.MicCamera, null);
            return;
        }
        var glyph = string.Join(" ", new[] { use.Camera.Count > 0 ? Glyphs.Camera : null, use.Microphone.Count > 0 ? Glyphs.Microphone : null }.OfType<string>());
        var lines = new List<string>();
        if (use.Microphone.Count > 0) lines.Add(T("Microphone in use by {0}", string.Join(", ", use.Microphone)));
        if (use.Camera.Count > 0) lines.Add(T("Camera in use by {0}", string.Join(", ", use.Camera)));
        Set(TopBarItem.MicCamera, "", string.Join("\n", lines), amber, glyph);
    }

    // Bluetooth

    private void RefreshBluetooth()
    {
        if (bluetoothReading) return;
        bluetoothReading = true;
        var queue = DispatcherQueue.GetForCurrentThread();
        Task.Run(async () =>
        {
            var state = await bluetooth.ReadAsync();
            queue.TryEnqueue(() =>
            {
                bluetoothReading = false;
                ShowBluetooth(state);
            });
        });
    }

    private BluetoothLabel BluetoothLabelSetting => current.FirstOrDefault()?.Style.Bluetooth ?? BluetoothLabel.Icons;

    /// <summary>
    /// Hidden with Bluetooth off (or none); the Bluetooth icon alone with nothing connected; each
    /// connected device as an icon of what it is, or by name (as picked in settings), with its
    /// battery when it reports it.
    /// </summary>
    private void ShowBluetooth(BluetoothDevices.State? state)
    {
        bluetoothState = state;
        var label = bluetoothLabel = BluetoothLabelSetting;
        if (state is not { On: true })
        {
            Set(TopBarItem.Bluetooth, null);
            return;
        }
        // The devices themselves are drawn by ShowBluetoothParts; this text is what the item says in words.
        var text = string.Join(" · ", state.Connected.Select(device =>
            device.Battery is { } level ? $"{device.Name} {T("{0}%", level)}" : device.Name));
        // The devices' own icons say it's Bluetooth; with none connected, or by name, Bluetooth's icon does.
        var icons = label == BluetoothLabel.Icons && state.Connected.Count > 0;
        Set(TopBarItem.Bluetooth, text, glyph: icons ? null : Glyphs.Bluetooth);
    }

    /// <summary>The row holding a live item's icon and text, for items that add parts beside them.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBlock, StackPanel> rows = new();

    /// <summary>Marks the elements ShowBluetoothParts adds, to take them out again.</summary>
    private static readonly object BluetoothPart = new();

    /// <summary>
    /// Each connected device after Bluetooth's place in the bar: its icon or name, and its battery,
    /// amber or red when that one runs low.
    /// </summary>
    private void ShowBluetoothParts(StackPanel panel, TextBlock block, FontIcon icon)
    {
        for (var i = panel.Children.Count - 1; i >= 0; i--)
            if (panel.Children[i] is FrameworkElement { Tag: var tag } && ReferenceEquals(tag, BluetoothPart)) panel.Children.RemoveAt(i);
        if (bluetoothState is not { On: true, Connected.Count: > 0 } state) return;
        block.Visibility = Visibility.Collapsed;
        var icons = bluetoothLabel == BluetoothLabel.Icons;
        var textBrush = block.Tag as Brush ?? block.Foreground;
        TextBlock Words(string words, Brush brush) =>
            new() { Text = words, FontSize = block.FontSize, Foreground = brush, VerticalAlignment = VerticalAlignment.Center, Tag = BluetoothPart };
        // Several names share the room, so each gets less of it.
        var room = state.Connected.Count > 1 ? 14 : 22;
        for (var i = 0; i < state.Connected.Count; i++)
        {
            var device = state.Connected[i];
            if (i > 0 && !icons) panel.Children.Add(Words("·", textBrush));
            var part = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Tag = BluetoothPart };
            if (i > 0 && icons) part.Margin = new Thickness(6, 0, 0, 0);
            if (icons)
                part.Children.Add(new FontIcon
                {
                    FontFamily = icon.FontFamily,
                    FontSize = icon.FontSize,
                    Glyph = Glyphs.Of(device.Kind),
                    Foreground = icon.Tag as Brush ?? icon.Foreground,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            else part.Children.Add(Words(Shorten(device.Name, room), textBrush));
            if (device.Battery is { } level)
            {
                var warning = level switch { <= 10 => red, <= 20 => amber, _ => (Color?)null };
                part.Children.Add(Words(T("{0}%", level), warning is { } color ? new SolidColorBrush(color) : textBrush));
            }
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(part, device.Battery is { } percent ? $"{device.Name} {T("{0}%", percent)}" : device.Name);
            panel.Children.Add(part);
        }
    }

    private StackPanel BluetoothCard(BluetoothDevices.State state, Palette palette)
    {
        var card = Card();
        card.Children.Add(CardHeader(Glyphs.Bluetooth, TopBarItem.Bluetooth.Title(), palette));
        if (state.Connected.Count == 0) card.Children.Add(CardLine(T("No devices connected."), palette.Secondary, top: 6));
        foreach (var device in state.Connected)
        {
            var battery = device.Battery is { } level ? T("{0}%", level) : T("Connected");
            var color = device.Battery switch { <= 10 => red, <= 20 => amber, _ => palette.Secondary };
            var name = CardLine("", palette.Text);
            WithIcons(name, $"{Glyphs.Of(device.Kind)}  {device.Name}");
            card.Children.Add(Row(name, CardLine(battery, color), top: 6));
            if (device.Battery is { } percent)
            {
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = percent, Height = 4, MinHeight = 4 };
                if (percent <= 20) bar.Foreground = new SolidColorBrush(color);
                card.Children.Add(bar);
            }
        }
        card.Children.Add(CardLine(T("Click to open Bluetooth settings."), palette.Secondary, top: 10));
        return card;
    }

    // Calendar

    private void RefreshCalendars(IReadOnlyList<string> links)
    {
        if (calendarReading) return;
        calendarReading = true;
        var queue = DispatcherQueue.GetForCurrentThread();
        Task.Run(async () =>
        {
            try
            {
                await calendars.RefreshAsync(links);
            }
            catch (Exception e)
            {
                Log.Error("Couldn't read the calendars", e);
            }
            queue.TryEnqueue(() =>
            {
                calendarReading = false;
                ShowNextEvent();
            });
        });
    }

    /// <summary>"Standup · in 12 min", amber from 5 minutes before; hidden with nothing coming up in the next 12 hours.</summary>
    private void ShowNextEvent()
    {
        var now = DateTimeOffset.Now;
        nextEvent = Agenda.Next(calendars.Latest.Events, now, TimeSpan.FromHours(12));
        if (nextEvent is not { } next)
        {
            Set(TopBarItem.NextEvent, null);
            return;
        }
        var soon = !next.IsOn(now) && next.Start - now <= TimeSpan.FromMinutes(5);
        Set(TopBarItem.NextEvent, $"{Shorten(next.Title, 32)} · {Agenda.When(next, now)}", color: soon ? amber : null, glyph: Glyphs.Calendar);
    }

    /// <summary>The event the bar shows, then the rest of today.</summary>
    private StackPanel EventCard(CalendarEvent next, Palette palette)
    {
        var now = DateTimeOffset.Now;
        var card = Card();
        card.Children.Add(CardHeader(Glyphs.Calendar, next.Title, palette));
        card.Children.Add(CardLine($"{Agenda.Times(next)} · {Agenda.When(next, now)}", palette.Secondary, top: 2));
        if (next.Location is { Length: > 0 } location && location != next.Link) card.Children.Add(CardLine(location, palette.Secondary));
        var later = calendars.Latest.Events.Where(e => e != next && !e.AllDay && e.Start > now && e.Start.LocalDateTime.Date == DateTime.Today).Take(5).ToList();
        if (later.Count > 0)
        {
            card.Children.Add(CardLine(T("Later today"), palette.Text, strong: true, top: 10));
            foreach (var e in later) card.Children.Add(Row(CardLine(e.Title, palette.Text), CardLine(e.Start.ToLocalTime().ToString("t", Culture), palette.Secondary)));
        }
        card.Children.Add(CardLine(next.Link is not null ? T("Click to join the meeting.") : T("Click to open the calendar."), palette.Secondary, top: 10));
        return card;
    }

    /// <summary>The date, this month with today marked, and today's and tomorrow's events.</summary>
    private StackPanel ClockCard(Palette palette)
    {
        var today = DateTime.Today;
        var card = Card();
        var date = today.ToString("D", Culture);
        card.Children.Add(CardLine(char.ToUpper(date[0], Culture) + date[1..], palette.Text, strong: true));
        card.Children.Add(MonthGrid(today, palette));

        var snapshot = calendars.Latest;
        if (snapshot.WindowsCalendars is > 0 || snapshot.Events.Count > 0 || calendarLinks.Length > 0)
        {
            var now = DateTimeOffset.Now;
            foreach (var (day, title) in new[] { (today, T("Today")), (today.AddDays(1), T("Tomorrow")) })
            {
                var events = snapshot.Events.Where(e => e.Start.LocalDateTime.Date <= day && e.End.LocalDateTime > day && (day != today || e.AllDay || e.End > now)).Take(6).ToList();
                card.Children.Add(CardLine(title, palette.Text, strong: true, top: 10));
                if (events.Count == 0) card.Children.Add(CardLine(T("Nothing on the calendar."), palette.Secondary));
                foreach (var e in events)
                    card.Children.Add(Row(CardLine(e.Title, palette.Text), CardLine(e.AllDay ? T("All day") : e.Start.ToLocalTime().ToString("t", Culture), palette.Secondary)));
            }
            if (snapshot.BrokenLinks.Count > 0)
                card.Children.Add(CardLine(snapshot.BrokenLinks.Count == 1 ? T("A calendar link couldn't be read.") : T("{0} calendar links couldn't be read.", snapshot.BrokenLinks.Count), amber, top: 8));
        }
        card.Children.Add(CardLine(T("Click to open the calendar."), palette.Secondary, top: 10));
        return card;
    }

    /// <summary>A month as Windows' calendar shows it: weeks from the language's first day, today in the highlight color.</summary>
    private Grid MonthGrid(DateTime today, Palette palette)
    {
        var accent = current.FirstOrDefault() is { } bar ? Accent(bar.Style) : Color.FromArgb(255, 0, 0x78, 0xD4);
        var onAccent = Luminance(accent) > 0.6 ? Color.FromArgb(255, 0, 0, 0) : Colors.White;
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0), RowSpacing = 2, ColumnSpacing = 2, HorizontalAlignment = HorizontalAlignment.Left };
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        var format = Culture.DateTimeFormat;
        var first = (int)format.FirstDayOfWeek;
        var start = new DateTime(today.Year, today.Month, 1);
        var offset = ((int)start.DayOfWeek - first + 7) % 7;
        var weeks = (offset + DateTime.DaysInMonth(today.Year, today.Month) + 6) / 7;
        for (var r = 0; r <= weeks; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r == 0 ? 20 : 26) });

        void Place(FrameworkElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }
        for (var c = 0; c < 7; c++)
        {
            var name = format.ShortestDayNames[(first + c) % 7];
            Place(new TextBlock { Text = name, FontSize = 11, Foreground = new SolidColorBrush(palette.Secondary), HorizontalAlignment = HorizontalAlignment.Center }, 0, c);
        }
        for (var day = 1; day <= DateTime.DaysInMonth(today.Year, today.Month); day++)
        {
            var index = offset + day - 1;
            var isToday = day == today.Day;
            var cell = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(isToday ? accent : Colors.Transparent),
                Child = new TextBlock
                {
                    Text = day.ToString(Culture),
                    FontSize = 12,
                    FontWeight = isToday ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                    Foreground = new SolidColorBrush(isToday ? onAccent : day < today.Day ? palette.Secondary : palette.Text),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Place(cell, index / 7 + 1, index % 7);
        }
        return grid;
    }

    /// <summary>A card's first line: its icon and title.</summary>
    private static StackPanel CardHeader(string glyph, string title, Palette palette)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(new FontIcon { FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), Glyph = glyph, FontSize = 16, Foreground = new SolidColorBrush(palette.Text) });
        var text = CardLine(title, palette.Text, strong: true);
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.MaxWidth = 300;
        header.Children.Add(text);
        return header;
    }

    /// <summary>A name cut to a length with "…", so what follows it in the bar still shows.</summary>
    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)].TrimEnd() + "…";

    /// <summary>Where a click on a figure goes.</summary>
    private void Open(TopBarItem item)
    {
        switch (item)
        {
            case TopBarItem.Bluetooth: GlideHost.OpenLink("ms-settings:bluetooth"); break;
            case TopBarItem.MicCamera:
                GlideHost.OpenLink(inUse is { Microphone.Count: 0, Camera.Count: > 0 } ? "ms-settings:privacy-webcam" : "ms-settings:privacy-microphone");
                break;
            case TopBarItem.NextEvent when nextEvent?.Link is { } link: GlideHost.OpenLink(link); break;
            case TopBarItem.NextEvent: GlideHost.OpenCalendar(); break;
            case TopBarItem.Cpu or TopBarItem.Memory or TopBarItem.Gpu: GlideHost.OpenLink("taskmgr.exe"); break;
            case TopBarItem.Disk: GlideHost.OpenLink("ms-settings:storagesense"); break;
            case TopBarItem.Network: GlideHost.OpenLink("ms-settings:network-status"); break;
            case TopBarItem.Battery: GlideHost.OpenLink("ms-settings:powersleep"); break;
            case TopBarItem.Clock: GlideHost.OpenCalendar(); break;
        }
    }

    /// <summary>Whether any bar has this item's hover card open.</summary>
    private bool TipOpen(TopBarItem item) =>
        windows.Any(w => w.Live.TryGetValue(item, out var shown) && ToolTipService.GetToolTip(shown.Root) is ToolTip { IsOpen: true });

    /// <summary>The figure in words ("CPU 12%"), then what the item is about.</summary>
    private string Tip(TopBarItem item) =>
        live.GetValueOrDefault(item).Tip is { } tip
            ? item.Description() is { } description ? tip + "\n" + description : tip
            : item.Description() ?? item.Title();

    /// <summary>
    /// The Claude hover card: each limit with a bar and when it resets, extra usage, and today in
    /// Claude Code (tokens, sessions, models).
    /// </summary>
    private StackPanel ClaudeCard(ClaudeUsage.Snapshot usage, Palette palette)
    {
        var card = Card();

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (ClaudeIcon(18) is { } icon) header.Children.Add(icon);
        var plan = usage.Subscription is { Length: > 0 } subscription
            ? T("Claude {0} plan", char.ToUpperInvariant(subscription[0]) + subscription[1..])
            : TopBarItem.ClaudeUsage.Title();
        header.Children.Add(CardLine(plan, palette.Text, strong: true));
        card.Children.Add(header);

        if (usage.Plan is { } limits)
        {
            foreach (var limit in limits.Limits)
            {
                card.Children.Add(Row(CardLine(LimitName(limit.Window), palette.Text),
                                      CardLine(T("{0}% used", Math.Round(limit.Used)), Severity(limit.Used) ?? palette.Secondary), top: 8));
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = limit.Used, Height = 4, MinHeight = 4 };
                if (Severity(limit.Used) is { } warning) bar.Foreground = new SolidColorBrush(warning);
                card.Children.Add(bar);
                if (limit.ResetsAt is { } resets)
                    card.Children.Add(CardLine(T("Resets in {0} · {1}", Remaining(resets), Resets(resets)), palette.Secondary));
            }
            if (limits.ExtraUsage is { Enabled: true } extra)
                card.Children.Add(CardLine(extra.Used is { } share ? T("Extra usage: {0}% of your monthly limit", Math.Round(share)) : T("Extra usage is on"),
                                       palette.Secondary, top: 8));
        }
        else
        {
            var why = usage.State switch
            {
                ClaudeUsage.PlanState.NotSignedIn => T("Sign in to Claude Code on this PC (run claude, then /login) to see your plan's limits here."),
                ClaudeUsage.PlanState.SignInExpired => T("Claude Code's sign-in has expired. Open Claude Code to renew it; Glide doesn't renew it itself."),
                ClaudeUsage.PlanState.Unavailable => T("Your plan's limits aren't available right now."),
                _ => null,
            };
            if (why is not null) card.Children.Add(CardLine(why, palette.Secondary, top: 6));
        }

        if (usage.Today is var (total, input, output, writes, reads) && total > 0)
        {
            card.Children.Add(CardLine(T("Today in Claude Code"), palette.Text, strong: true, top: 10));
            card.Children.Add(CardLine(T("{0} tokens in, {1} out", TopBarItems.Compact(input), TopBarItems.Compact(output)), palette.Secondary));
            card.Children.Add(CardLine(T("{0} cache written, {1} cache read", TopBarItems.Compact(writes), TopBarItems.Compact(reads)), palette.Secondary));
            if (usage.Sessions > 0)
                card.Children.Add(CardLine(usage.Sessions == 1 ? T("1 session") : T("{0} sessions", usage.Sessions), palette.Secondary));
            foreach (var (model, tokens) in (usage.Models ?? []).Take(3))
            {
                var row = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
                row.Children.Add(CardLine(ClaudeUsageTally.ModelName(model), palette.Secondary));
                var count = CardLine(T("{0} tokens", TopBarItems.Compact(tokens)), palette.Secondary);
                Grid.SetColumn(count, 1);
                row.Children.Add(count);
                card.Children.Add(row);
            }
        }

        var footer = usage.PlanReadAt is { } read ? T("Updated {0}", read.ToLocalTime().ToString("t", Culture)) + " · " : "";
        card.Children.Add(CardLine(footer + T("Click to open your usage page."), palette.Secondary, top: 10));
        return card;
    }

    /// <summary>How long until a limit resets: "2 d 5 h", "3 h 12 min", "8 min".</summary>
    private static string Remaining(DateTimeOffset when)
    {
        var left = when - DateTimeOffset.Now;
        if (left < TimeSpan.FromMinutes(1)) return T("{0} min", 1);
        return left.TotalDays >= 1 ? T("{0} d {1} h", (int)left.TotalDays, left.Hours)
            : left.TotalHours >= 1 ? T("{0} h {1} min", (int)left.TotalHours, left.Minutes)
            : T("{0} min", (int)Math.Ceiling(left.TotalMinutes));
    }

    private AppIcon? claudeIcon;
    private bool claudeIconLooked;

    /// <summary>Claude's icon at the bar's text size, from the Claude app or Claude Code installed here; null when neither is.</summary>
    private Microsoft.UI.Xaml.Controls.Image? ClaudeIcon(double size = 14)
    {
        if (!claudeIconLooked)
        {
            claudeIconLooked = true;
            claudeIcon = ClaudeUsage.AppPath() is { } path ? AppIcons.OfFile(path) : null;
        }
        return claudeIcon is null ? null : IconImages.From(claudeIcon, size);
    }

    /// <summary>When a limit resets: the time today, else the day and time.</summary>
    private static string Resets(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        return local.Date == DateTime.Today ? local.ToString("t", Culture) : local.ToString("ddd ", Culture) + local.ToString("t", Culture);
    }

    /// <summary>Updates a live item on every bar; null hides it (no battery, nothing playing…).</summary>
    /// <summary>Updates a live item on every bar; null text hides it (no battery, nothing playing…), empty shows just the icon.</summary>
    private void Set(TopBarItem item, string? text, string? tip = null, Color? color = null, string? glyph = null)
    {
        live[item] = (text, tip, color, glyph);
        foreach (var shown in windows)
            if (shown.Live.TryGetValue(item, out var shownItem))
            {
                ShowLive(shownItem, item);
                FitSoon(shown);
            }
    }

    private void ShowLive((TextBlock Text, FontIcon? Icon, FrameworkElement Root) shown, TopBarItem item)
    {
        var (block, icon, target) = shown;
        var (text, tip, color, glyph) = live.GetValueOrDefault(item);
        block.Text = text ?? "";
        block.Foreground = color is { } warning ? new SolidColorBrush(warning) : block.Tag as Brush ?? block.Foreground;
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        if (icon is not null)
        {
            icon.Glyph = glyph ?? "";
            icon.Visibility = glyph is null ? Visibility.Collapsed : Visibility.Visible;
            icon.Foreground = color is { } tint ? new SolidColorBrush(tint) : icon.Tag as Brush ?? icon.Foreground;
            if (item == TopBarItem.Bluetooth && rows.TryGetValue(block, out var row)) ShowBluetoothParts(row, block, icon);
        }
        // Empty text shows the item with just its icon (muted volume) or its own parts (Claude's bars); null hides it.
        target.Visibility = text is null || text.Length == 0 && glyph is null && item != TopBarItem.ClaudeUsage ? Visibility.Collapsed : Visibility.Visible;
        // An open tooltip follows along: text in place, Claude's card drawn again.
        if (ToolTipService.GetToolTip(target) is ToolTip { IsOpen: true } open)
            open.Content = TipContent(item, IsDarkElement(open) ? darkPalette : lightPalette);
    }

    /// <summary>A text block's text, with any of Segoe Fluent Icons' glyphs in it (the private use area) drawn in that font.</summary>
    private static void WithIcons(TextBlock block, string text)
    {
        static bool IsGlyph(char c) => c is >= '\uE000' and <= '\uF8FF';
        if (!text.Any(IsGlyph))
        {
            block.Text = text;
            return;
        }
        block.Inlines.Clear();
        for (var start = 0; start < text.Length;)
        {
            var glyph = IsGlyph(text[start]);
            var end = start;
            while (end < text.Length && IsGlyph(text[end]) == glyph) end++;
            var run = new Microsoft.UI.Xaml.Documents.Run { Text = text[start..end] };
            if (glyph)
            {
                run.FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets");
            }
            block.Inlines.Add(run);
            start = end;
        }
    }

    /// <summary>Segoe Fluent Icons, the icons Windows itself uses.</summary>
    private static class Glyphs
    {
        public const string Cpu = "\uE950", Memory = "\uEEA0", Gpu = "\uF211", Disk = "\uEDA2";
        public const string WiFi = "\uE701", Ethernet = "\uE839", Network = "\uE774", Offline = "\uF384";
        public const string Muted = "\uE74F", Music = "\uE8D6", Paused = "\uE769";
        public const string Microphone = "\uE720", Camera = "\uE714", Bluetooth = "\uE702", Calendar = "\uE787";

        /// <summary>A Bluetooth device's icon: headphones, a mouse… or Bluetooth's own when it doesn't say.</summary>
        public static string Of(BluetoothKind kind) => kind switch
        {
            BluetoothKind.Headphones => "\uE7F6",
            BluetoothKind.Headset => "\uE95B",
            BluetoothKind.Speaker => "\uE7F5",
            BluetoothKind.Keyboard => "\uE765",
            BluetoothKind.Mouse => "\uE962",
            BluetoothKind.Gamepad => "\uE7FC",
            BluetoothKind.Phone => "\uE8EA",
            BluetoothKind.Computer => "\uE7F8",
            BluetoothKind.Pen => "\uEDC6",
            _ => Bluetooth,
        };

        /// <summary>The speaker with as many waves as the volume.</summary>
        public static string Volume(int percent) => percent switch { < 34 => "\uE993", < 67 => "\uE994", _ => "\uE995" };

        /// <summary>The battery filled to the nearest tenth, with a plug while charging.</summary>
        public static string Battery(int percent, bool charging) =>
            ((char)((charging ? 0xEBAB : 0xEBA0) + Math.Clamp((int)Math.Round(percent / 10.0), 0, 10))).ToString();
    }

    private static bool IsDarkElement(FrameworkElement element) => element.RequestedTheme == ElementTheme.Dark;

    /// <summary>No backdrop at all: what's behind the window (the taskbar) shows through.</summary>
    private sealed class ClearBackdrop : SystemBackdrop
    {
        private static Windows.UI.Composition.Compositor? compositor;
        private static nint queue;
        private static readonly SubclassProcedure erase = Erase;

        /// <summary>Lets the window's own surface be see-through, and keeps Windows from painting it black.</summary>
        public static void Prepare(nint window)
        {
            var nowhere = CreateRectRgn(-2, -2, -1, -1);
            var blur = new BlurBehind { Flags = 3 /* DWM_BB_ENABLE | DWM_BB_BLURREGION */, Enable = 1, Region = nowhere };
            DwmEnableBlurBehindWindow(window, ref blur);
            DeleteObject(nowhere);
            SetWindowSubclass(window, erase, 1, 0);
        }

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(target, xamlRoot);
            if (compositor is null)
            {
                // Windows' own compositor needs Windows' own dispatcher queue on this thread, besides WinUI's.
                if (Windows.System.DispatcherQueue.GetForCurrentThread() is null)
                    CreateDispatcherQueueController(new QueueOptions { Size = 12, ThreadType = 2, Apartment = 2 }, out queue);
                compositor = new Windows.UI.Composition.Compositor();
            }
            target.SystemBackdrop = compositor.CreateColorBrush(Color.FromArgb(0, 0, 0, 0));
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            base.OnTargetDisconnected(target);
            target.SystemBackdrop = null;
        }

        private static nint Erase(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data)
        {
            if (message != 0x0014 /* WM_ERASEBKGND */) return DefSubclassProc(window, message, wParam, lParam);
            GetClientRect(window, out var area);
            FillRect(wParam, ref area, GetStockObject(4 /* BLACK_BRUSH: see-through here */));
            return 1;
        }

        private delegate nint SubclassProcedure(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);
        private struct BlurBehind { public uint Flags; public int Enable; public nint Region; public int Maximized; }
        private struct QueueOptions { public int Size, ThreadType, Apartment; }
        private struct Area { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(nint window, ref BlurBehind blur);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Area area);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int FillRect(nint context, ref Area area, nint brush);
        [System.Runtime.InteropServices.DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint window, SubclassProcedure procedure, nuint id, nuint data);
        [System.Runtime.InteropServices.DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);
        [System.Runtime.InteropServices.DllImport("coremessaging.dll")] private static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);
    }

    /// <summary>Acrylic that stays acrylic: the bar is never the active window, and the standard backdrop goes solid when inactive.</summary>
    private sealed class BarBackdrop(bool dark) : SystemBackdrop
    {
        private DesktopAcrylicController? controller;

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(target, xamlRoot);
            controller = new DesktopAcrylicController
            {
                TintColor = dark ? Color.FromArgb(255, 0x20, 0x20, 0x20) : Color.FromArgb(255, 0xF3, 0xF3, 0xF3),
                TintOpacity = 0.35f,
                LuminosityOpacity = 0.6f,
            };
            controller.AddSystemBackdropTarget(target);
            controller.SetSystemBackdropConfiguration(new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light,
            });
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            base.OnTargetDisconnected(target);
            controller?.RemoveSystemBackdropTarget(target);
            controller?.Dispose();
            controller = null;
        }
    }
}
