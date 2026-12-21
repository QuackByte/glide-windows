using System.Diagnostics;
using Glide.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using static Glide.Core.Strings;

namespace Glide.Platform;

/// <summary>
/// Glide without its UI framework: the tray icon, the keyboard hook and the window manager.
/// Create it on the UI thread, which must run a message loop. The settings window talks to Glide
/// through this class.
/// </summary>
public sealed class GlideHost : IDisposable
{
    /// <summary>Actions that need an app UI that doesn't exist yet; Windows keeps those shortcuts.</summary>
    public static IReadOnlySet<GlideAction> Unavailable { get; } = new HashSet<GlideAction>();

    private readonly Action<Action> post;
    private readonly Action quit;
    private readonly MessageWindow window;
    private readonly TrayIcon tray;
    private readonly KeyboardHook keyboard;
    private readonly WindowManager manager;
    private Settings settings;
    private readonly FileSystemWatcher? settingsWatcher;
    private readonly Process? watchdog;
    private readonly Touchpad touchpad;
    private readonly TaskbarWatcher taskbars = new();
    private readonly Updater updater = new();
    private Updater.Update? availableUpdate;
    // Timer ids share the message window with the window manager's (1–7).
    private const nuint UpdateTimer = 16, ReloadTimer = 17;
    private SwipeTracker swipeTracker = new(fingerCount: 3);
    private bool touchpadRegistered;
    private bool reloadPending;
    private bool disposed;

    /// <param name="post">Runs an action on the UI thread; called from the keyboard hook's thread.</param>
    /// <param name="quit">Ends the app after Glide has restored every window.</param>
    public GlideHost(Action<Action> post, Action quit)
    {
        this.post = post;
        this.quit = quit;
        settings = Settings.Load();
        settings.ApplyInstallerChoices();
        Strings.UseLanguage(settings.Language);
        Log.Info($"Glide starting (pid {Environment.ProcessId}, {(IsElevated ? "elevated" : "not elevated")})");

        window = new MessageWindow();
        manager = new WindowManager(window, settings);
        tray = new TrayIcon(window);
        keyboard = new KeyboardHook(action => this.post(() => Run(action)), notches => this.post(() => Scroll(notches)));

        touchpad = new Touchpad(OnTouches);
        window.MessageReceived = (message, wParam, lParam) =>
        {
            switch (message)
            {
                case Touchpad.WM_INPUT:
                    touchpad.Handle(lParam.Value);
                    // Windows frees the input in DefWindowProc.
                    return false;
                case MessageWindow.QuitMessage:
                    Log.Info("Asked to quit by another copy of Glide (--quit)");
                    Quit();
                    return true;
                case MessageWindow.ShowSettingsMessage:
                    SettingsRequested?.Invoke();
                    return true;
            }
            if (IsDisplayChange(message, wParam))
                manager.OnDisplayChanged();
            else if (message == 0x0219 /* WM_DEVICECHANGE */ && wParam.Value == 0x0007 /* DBT_DEVNODES_CHANGED */)
                manager.OnDevicesChanged();
            return tray.Handle(message, wParam, lParam);
        };
        tray.ToggleRequested += manager.Toggle;
        tray.SettingsRequested += () => SettingsRequested?.Invoke();
        tray.WhatsNewRequested += () => WhatsNewRequested?.Invoke();
        tray.ShortcutSheetRequested += () => ShortcutSheetRequested?.Invoke();
        tray.ReportProblemRequested += ReportProblem;
        tray.ActionRequested += Run;
        tray.Contents = MenuContents;
        tray.UpdateRequested += () => _ = InstallUpdateAsync();
        tray.QuitRequested += () =>
        {
            Log.Info("Quit from the tray menu");
            Quit();
        };
        manager.TabBarsChanged += bars => TabBarsChanged?.Invoke(bars);
        manager.WorkspaceAnnounced += announcement => WorkspaceAnnounced?.Invoke(announcement);
        manager.WorkspacesInUseChanged += UpdateTray;
        manager.BarsInTaskbar += taskbars.Watch;
        taskbars.Changed += places => this.post(() =>
        {
            if (!disposed) manager.SetTaskbarPlaces(places);
        });
        manager.TopBarsChanged += bars => TopBarsChanged?.Invoke(bars);
        manager.StateChanged += () =>
        {
            keyboard.ScrollEnabled = manager.IsEnabled;
            UpdateTray();
            StateChanged?.Invoke();
        };

        keyboard.Start();
        ApplyKeymap();
        manager.Enable();
        keyboard.ScrollEnabled = manager.IsEnabled;
        settingsWatcher = WatchSettingsFile();
        ApplyTouchpad();
        // First look shortly after starting, then twice a day.
        window.StartTimer(UpdateTimer, 30_000, () =>
        {
            window.StopTimer(UpdateTimer);
            window.StartTimer(UpdateTimer, 12 * 60 * 60 * 1000, () => _ = CheckForUpdateAsync());
            _ = CheckForUpdateAsync();
        });
        watchdog = Watchdog.Launch();
    }

    /// <summary>
    /// Messages that mean the monitors may have changed: a monitor plugged in or out or its resolution
    /// changed, the taskbar moved (the work area), or the PC woke up. A device arriving or leaving (a dock,
    /// which can come before or without WM_DISPLAYCHANGE) is checked separately: it's usually a mouse.
    /// </summary>
    private static bool IsDisplayChange(uint message, WPARAM wParam) => message switch
    {
        Win32.WM_DISPLAYCHANGE => true,
        Win32.WM_SETTINGCHANGE => wParam.Value == 0x2F /* SPI_SETWORKAREA */,
        0x0218 /* WM_POWERBROADCAST */ => wParam.Value is 0x12 /* PBT_APMRESUMEAUTOMATIC */ or 0x7 /* PBT_APMRESUMESUSPEND */,
        _ => false,
    };

    /// <summary>
    /// Everything a restart would do, without one: the keyboard and mouse hooks, the touchpad and
    /// the tray icon go in again, and tiling turns off (putting every window back on screen) and on
    /// (re-reading the monitors and adopting windows, in the layout they had).
    /// </summary>
    public void Reset()
    {
        if (disposed) return;
        Log.Info("Resetting Glide");
        try
        {
            keyboard.Restart();
            ApplyKeymap();
        }
        catch (Exception e)
        {
            Log.Error("Couldn't reinstall the keyboard hook", e);
        }
        touchpadRegistered = false;
        swipeTracker = new SwipeTracker(fingerCount: 3);
        ApplyTouchpad();
        tray.Recreate();
        if (manager.IsEnabled)
        {
            manager.Disable();
            manager.Enable();
        }
        keyboard.ScrollEnabled = manager.IsEnabled;
        UpdateTray();
        ResetDone?.Invoke();
    }

    private void UpdateTray() => tray.Update(manager.ActiveWorkspaceNumber, manager.IsEnabled, manager.WorkspacesInUse);

    /// <summary>The tray menu's workspaces, every action with its shortcut, and the shortcuts left to Windows.</summary>
    private TrayIcon.MenuContents MenuContents()
    {
        var keymap = settings.Keymap;
        string? Shortcut(GlideAction action) => keymap.Combo(action) is { } combo && IsActive(combo, action) ? KeyLabels.Describe(combo) : null;
        var (windows, columns) = manager.ActiveWorkspaceCounts;
        var summary = T("{0} in {1}", windows == 1 ? T("1 window") : T("{0} windows", windows), columns == 1 ? T("1 column") : T("{0} columns", columns));
        var groups = GlideActions.All
            .GroupBy(a => a.Group())
            .OrderBy(g => g.Key)
            .Select(g => (g.Key.Title(), (IReadOnlyList<(GlideAction, string, string?)>)[.. g.Select(a => (a, a.Title(), Shortcut(a)))]))
            .ToList();
        var givenBack = keymap.Bindings
            .Where(b => !IsActive(b.Combo, b.Action))
            .Select(b => $"{b.Action.Title()} ({KeyLabels.Describe(b.Combo)}): {ShortcutPolicy.ReplacedWindowsFeature(b.Combo)}")
            .ToList();
        return new TrayIcon.MenuContents(summary, [.. manager.WorkspaceSummary.Select(w => (w.Number, w.Windows, w.IsActive, Shortcut(GlideAction.FocusWorkspace1 + w.Number - 1)))],
                                         groups, Shortcut(GlideAction.ShowShortcuts), givenBack);
    }

    /// <summary>Every action by group, with its shortcut when Glide gets it, for the shortcut sheet.</summary>
    public IReadOnlyList<(string Group, IReadOnlyList<(GlideAction Action, string Title, string? Shortcut)> Actions)> ShortcutList() =>
        MenuContents().Shortcuts;

    /// <summary>Gathers the log and settings into a zip and opens a GitHub issue to attach it to.</summary>
    public void ReportProblem()
    {
        try
        {
            ProblemReport.Open("QuackByte/glide-windows");
        }
        catch (Exception e)
        {
            Log.Error("Couldn't prepare a problem report", e);
        }
    }

    /// <summary>Whether Glide gets this shortcut: not when it's been left to Windows (Settings › General).</summary>
    private bool IsActive(KeyCombo combo, GlideAction action) =>
        !Unavailable.Contains(action) && (settings.OverrideWindowsShortcuts || ShortcutPolicy.ReplacedWindowsFeature(combo) is null);

    /// <summary>Picks up edits to settings.json made by hand, a moment after they're saved.</summary>
    private FileSystemWatcher? WatchSettingsFile()
    {
        try
        {
            Directory.CreateDirectory(Settings.Directory);
            var watcher = new FileSystemWatcher(Settings.Directory, Path.GetFileName(Settings.FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            FileSystemEventHandler changed = (_, _) => post(ScheduleReload);
            watcher.Changed += changed;
            watcher.Created += changed;
            watcher.Renamed += (_, _) => post(ScheduleReload);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception e)
        {
            Log.Error("Can't watch the settings file", e);
            return null;
        }
    }

    private void ScheduleReload()
    {
        if (reloadPending || disposed) return;
        reloadPending = true;
        // Editors write in several steps; read once they're done.
        window.StartTimer(ReloadTimer, 300, () =>
        {
            window.StopTimer(ReloadTimer);
            reloadPending = false;
            if (disposed || !File.Exists(Settings.FilePath)) return;
            var loaded = Settings.Load();
            // Our own saves come back here too; only act on real changes.
            if (loaded.ToJson() == settings.ToJson()) return;
            Log.Info("Settings file changed; applying it");
            settings = loaded;
            ApplyKeymap();
            manager.ApplySettings(settings);
            SettingsChanged?.Invoke();
        });
    }

    /// <summary>The user asked for the settings window (tray menu, or launching Glide again).</summary>
    public event Action? SettingsRequested;
    public event Action? WhatsNewRequested;

    /// <summary>The sheet listing every shortcut was asked for (its shortcut, or the tray menu).</summary>
    public event Action? ShortcutSheetRequested;


    /// <summary>The overview shortcut was pressed: open the overview, or close it if it's open.</summary>
    public event Action? OverviewToggleRequested;

    /// <summary>Where the top bars go now; an empty list hides them.</summary>
    public event Action<IReadOnlyList<TopBar>>? TopBarsChanged;

    /// <summary>Glide was reset: the app's overlays should start afresh too.</summary>
    public event Action? ResetDone;

    /// <summary>Sends the top bars again, for a listener that just subscribed.</summary>
    public void ResendTopBars() => manager.ResendTopBars();

    /// <summary>Switches a monitor's workspace between scrolling and tiled (a click on its bar).</summary>
    public void ToggleLayoutOn(string device)
    {
        if (disposed || OverviewOpen) return;
        manager.ToggleLayoutOn(device);
    }

    /// <summary>Shows the bars if they're hidden, hides them if they show, and remembers it.</summary>
    public void ToggleTopBar()
    {
        var changed = Settings;
        changed.TopBar = !changed.TopBar;
        Log.Info(changed.TopBar ? "Showing the top bar" : "Hiding the top bar");
        ApplySettings(changed);
        SettingsChanged?.Invoke();
    }

    /// <summary>Puts a bar item in another's place (Ctrl + dragging it in the bar), and remembers it.</summary>
    public void MoveTopBarItem(TopBarItem item, TopBarItem target)
    {
        var changed = Settings;
        var order = changed.TopBarOrdered;
        var moved = TopBarItems.MoveTo(order, item, target);
        if (ReferenceEquals(moved, order)) return;
        changed.TopBarOrder = [.. moved.Select(i => i.ToString())];
        Log.Info($"Moving {item} to {target}'s place in the top bar");
        ApplySettings(changed);
        SettingsChanged?.Invoke();
    }

    /// <summary>Switches a monitor to a workspace (a click on its top bar).</summary>
    public void ActivateWorkspace(string device, int number)
    {
        if (disposed || OverviewOpen) return;
        manager.ActivateWorkspace(device, number);
    }

    /// <summary>Where tab bars go now; an empty list hides them.</summary>
    public event Action<IReadOnlyList<TabBar>>? TabBarsChanged;

    /// <summary>For the on-screen display: the workspace changed, or a column moved to another.</summary>
    public event Action<WorkspaceAnnouncement>? WorkspaceAnnounced;

    /// <summary>While the overview is open, Glide's other shortcuts do nothing.</summary>
    public bool OverviewOpen { get; set; }

    public OverviewData? MakeOverview() => manager.MakeOverview();

    /// <summary>This copy's version.</summary>
    public static Version Version => Updater.Current;

    /// <summary>A newer version found by the last check, if any.</summary>
    public string? AvailableUpdate => availableUpdate?.Version.ToString(3);

    /// <summary>Looks for a newer release now; returns its version, or null.</summary>
    public async Task<string?> CheckForUpdateAsync(bool evenIfOff = false)
    {
        if (disposed || (!settings.CheckForUpdates && !evenIfOff)) return null;
        var update = await updater.CheckAsync(settings.UpdateRepository);
        if (disposed) return null;
        availableUpdate = update;
        if (update is not null) tray.OfferUpdate(update.Version.ToString(3));
        if (update is not null && settings.InstallUpdatesAutomatically) _ = InstallUpdateAsync();
        return update?.Version.ToString(3);
    }

    /// <summary>Downloads, verifies and runs the installer for the available update.</summary>
    public async Task<bool> InstallUpdateAsync()
    {
        if (availableUpdate is not { } update) return false;
        return await updater.InstallAsync(update);
    }

    /// <summary>Forgets where every app goes.</summary>
    public void ForgetAppPlacements() => manager.ForgetPlacements();

    /// <summary>Goes to a tiled window, switching workspace if needed.</summary>
    public void GoTo(WindowId window) => manager.GoTo(window);

    /// <summary>The window in front, so the overview can give focus back when closed without a choice.</summary>
    public static WindowId ForegroundWindow => Native.Id(Native.Foreground);

    public static void Focus(WindowId window) => Native.Focus(Native.Hwnd(window));

    /// <summary>The settings file was edited outside the settings window.</summary>
    public event Action? SettingsChanged;

    /// <summary>Tiling was turned on or off, or the workspace changed.</summary>
    public event Action? StateChanged;

    public bool IsElevated => Native.IsSelfElevated;

    public bool TilingEnabled
    {
        get => manager.IsEnabled;
        set
        {
            if (value) manager.Enable();
            else manager.Disable();
        }
    }

    /// <summary>A copy of the current settings, to edit and pass to <see cref="ApplySettings"/>.</summary>
    public Settings Settings => settings.Clone();

    /// <summary>Saves the settings and applies them at once.</summary>
    public void ApplySettings(Settings newSettings)
    {
        settings = newSettings.Clone();
        try
        {
            settings.Save();
        }
        catch (Exception e)
        {
            Log.Error("Couldn't save settings", e);
        }
        ApplyKeymap();
        ApplyTouchpad();
        manager.ApplySettings(settings);
    }

    /// <summary>
    /// Captures the next key combo for the shortcut recorder; Glide's own shortcuts are off until
    /// it arrives. <paramref name="onCombo"/> runs on the UI thread.
    /// </summary>
    public void RecordShortcut(Action<KeyCombo> onCombo)
    {
        keyboard.SetBindings([]);
        keyboard.Record(combo => post(() =>
        {
            ApplyKeymap();
            onCombo(combo);
        }));
    }

    public void CancelRecording()
    {
        keyboard.CancelRecording();
        ApplyKeymap();
    }

    /// <summary>Apps with windows open now, for adding rules: executable name and a window title.</summary>
    public IReadOnlyList<(string AppId, string Title)> RunningApps() =>
        [.. Native.TopLevelWindows()
            .Select(Native.Inspect)
            .Where(f => f.IsCandidate && f.AppId is not null)
            .GroupBy(f => f.AppId!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.First().Title))
            .OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Relaunches Glide as administrator, so it can tile elevated apps' windows and see keys while
    /// they're focused. Returns false if the user declined the UAC prompt.
    /// </summary>
    public bool RestartAsAdministrator()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--replace") { UseShellExecute = true, Verb = "runas" });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
        Log.Info("Restarting as administrator");
        Quit();
        return true;
    }

    /// <summary>Focuses one of Glide's windows, or when Windows won't allow that, at least shows it above the rest.</summary>
    public static unsafe void BringToFront(nint hwnd)
    {
        var window = new HWND((void*)hwnd);
        if (!Native.Focus(window)) Native.Raise(window);
    }

    /// <summary>Opens a web page in the default browser.</summary>
    /// <summary>Windows' calendar and notifications, as Win+N opens them.</summary>
    public static void OpenCalendar() => KeyboardHook.PressWith('N');

    public static void OpenLink(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Log.Error($"Couldn't open {url}", e);
        }
    }

    public static void OpenInEditor(string path)
    {
        if (path == Settings.FilePath) Settings.EnsureFileExists();
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void Run(GlideAction action)
    {
        if (disposed) return;
        if (action == GlideAction.ToggleOverview)
        {
            if (manager.IsEnabled || OverviewOpen) OverviewToggleRequested?.Invoke();
            return;
        }
        if (action == GlideAction.ResetGlide)
        {
            Reset();
            return;
        }
        if (action == GlideAction.ToggleTopBar)
        {
            ToggleTopBar();
            return;
        }
        if (action == GlideAction.ShowShortcuts)
        {
            ShortcutSheetRequested?.Invoke();
            return;
        }
        if (OverviewOpen && action != GlideAction.ToggleTiling) return;
        try
        {
            manager.Perform(action);
        }
        catch (Exception e)
        {
            Log.Error($"{action} failed", e);
        }
    }

    private void Scroll(double notches)
    {
        if (disposed || OverviewOpen) return;
        try
        {
            manager.ScrollStrip(notches);
        }
        catch (Exception e)
        {
            Log.Error("Scrolling failed", e);
        }
    }

    /// <summary>Listens to the touchpad only while swipes are on.</summary>
    private void ApplyTouchpad()
    {
        if (settings.TrackpadSwipe == touchpadRegistered) return;
        touchpadRegistered = Touchpad.Register(window.Pointer, settings.TrackpadSwipe) && settings.TrackpadSwipe;
        swipeTracker = new SwipeTracker(fingerCount: 3);
    }

    private void OnTouches(IReadOnlyList<Touch> touches, double time)
    {
        if (disposed || OverviewOpen || !manager.IsEnabled) return;
        // A full-screen app keeps its gestures; a swipe in progress is let go.
        if (Native.ForegroundIsFullscreen()) touches = [];
        foreach (var swipe in swipeTracker.Update(touches, time))
        {
            switch (swipe)
            {
                case SwipeTracker.Event.Began: manager.BeginSwipe(); break;
                case SwipeTracker.Event.Changed(var delta): manager.Swipe(delta); break;
                case SwipeTracker.Event.Ended(var velocity): manager.EndSwipe(velocity); break;
            }
        }
    }

    private void ApplyKeymap()
    {
        keyboard.HorizontalWheel = settings.HorizontalWheel;
        var keymap = settings.Keymap;
        // Given back to Windows: combos that replace a Windows feature stay Windows'.
        keyboard.SetBindings(keymap.Bindings.Where(b => IsActive(b.Combo, b.Action)).Select(b => (b.Combo, b.Action)));
        tray.ToggleShortcut = keymap.Combo(GlideAction.ToggleTiling) is { } toggle ? KeyLabels.Describe(toggle) : "";
    }

    // Other instances

    /// <summary>Asks an already running Glide to restore its windows and quit. Returns false if none runs.</summary>
    public static bool QuitRunningInstance() => Signal(MessageWindow.QuitMessage);

    /// <summary>Asks an already running Glide to show its settings. Returns false if none runs.</summary>
    public static bool ShowSettingsInRunningInstance() => Signal(MessageWindow.ShowSettingsMessage);

    private static bool Signal(uint message)
    {
        var other = PInvoke.FindWindow(MessageWindow.ClassName, null);
        if (other == HWND.Null) return false;
        // The running copy brings its settings window forward; let it.
        PInvoke.AllowSetForegroundWindow(Native.ProcessId(other));
        return PInvoke.PostMessage(other, message, default, default);
    }

    /// <summary>A clean exit: the watchdog has nothing to recover.</summary>
    private void StopWatchdog()
    {
        try
        {
            if (watchdog is { HasExited: false }) watchdog.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        watchdog?.Dispose();
    }

    public void Quit()
    {
        Dispose();
        quit();
    }

    /// <summary>Restores every window, then removes the hooks and the tray icon. Safe to call twice.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        settingsWatcher?.Dispose();
        StopWatchdog();
        try
        {
            taskbars.Dispose();
            manager.Dispose();
        }
        finally
        {
            keyboard.Dispose();
            tray.Dispose();
            window.Dispose();
            Log.Info("Glide stopped");
        }
    }
}
