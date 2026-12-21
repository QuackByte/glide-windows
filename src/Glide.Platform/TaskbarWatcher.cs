using System.Diagnostics;
using System.Runtime.InteropServices;
using Glide.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Glide.Platform;

/// <summary>The free space in a monitor's taskbar, and that taskbar's window.</summary>
public sealed record TaskbarPlace(TaskbarSpace Space, nint Taskbar);

/// <summary>
/// Finds the free space in the taskbars, for a bar in there, and follows it as icons come and go
/// and the taskbar hides, moves or starts over with Explorer. It only reads: where the icons are
/// comes from UI Automation, which can take a while, so this works on its own thread.
/// </summary>
internal sealed unsafe class TaskbarWatcher : IDisposable
{
    private const string MainClass = "Shell_TrayWnd", SecondaryClass = "Shell_SecondaryTrayWnd";
    private const uint WakeMessage = Win32.WM_APP + 1;
    /// <summary>How often to look, in milliseconds: just after something changed, otherwise, and after a failed look.</summary>
    private const uint BusyInterval = 40, IdleInterval = 2000, RetryInterval = 500;
    /// <summary>How long after a window opens or closes its icon may still be sliding, in seconds.</summary>
    private const double BusyTime = 1.2;
    /// <summary>The bar's distance from the icons and edges, and the least room worth using, at 100% scale.</summary>
    private const double Margin = 6, Minimum = 120;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Thread? thread;
    private uint threadId;
    private volatile IReadOnlySet<string> devices = new HashSet<string>();
    private volatile bool stopping;

    // The watcher's thread only.
    private IUIAutomation? automation;
    private IUIAutomationCondition? buttons;
    private IUIAutomationCacheRequest? request;
    private WINEVENTPROC? eventCallback;
    private nuint timer;
    private uint interval;
    private double busyUntil;
    private bool failureLogged;
    private Dictionary<string, TaskbarPlace> places = [];
    /// <summary>Each taskbar's window as last measured, and the space in it: it moves along without measuring again.</summary>
    private Dictionary<nint, (string Device, Rect Window, TaskbarSpace? Space)> measured = [];

    /// <summary>The space on each monitor that has any. Raised on the watcher's thread.</summary>
    public event Action<IReadOnlyDictionary<string, TaskbarPlace>>? Changed;

    /// <summary>Watches the taskbars of these monitors; none stops looking.</summary>
    public void Watch(IReadOnlySet<string> onDevices)
    {
        if (stopping || devices.SetEquals(onDevices)) return;
        devices = onDevices;
        if (thread is null)
        {
            if (onDevices.Count == 0) return;
            Start();
        }
        PInvoke.PostThreadMessage(threadId, WakeMessage, default, default);
    }

    public void Dispose()
    {
        if (stopping) return;
        stopping = true;
        if (thread is null) return;
        PInvoke.PostThreadMessage(threadId, Win32.WM_QUIT, default, default);
        // Explorer may be busy; its answer isn't worth holding Glide's exit for.
        thread.Join(TimeSpan.FromSeconds(1));
    }

    private void Start()
    {
        using var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            threadId = PInvoke.GetCurrentThreadId();
            // Makes the thread's message queue, for the messages sent from now on.
            PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
            ready.Set();
            try
            {
                Run();
            }
            catch (Exception e)
            {
                Log.Error("Watching the taskbar stopped", e);
            }
        })
        {
            IsBackground = true,
            Name = "Glide taskbar watcher",
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        ready.Wait();
    }

    private void Run()
    {
        automation = (IUIAutomation)new CUIAutomation();
        buttons = automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ControlTypePropertyId, (int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId);
        request = automation.CreateCacheRequest();
        request.AddProperty(UIA_PROPERTY_ID.UIA_BoundingRectanglePropertyId);
        request.AddProperty(UIA_PROPERTY_ID.UIA_ClassNamePropertyId);
        request.AddProperty(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId);
        request.AddProperty(UIA_PROPERTY_ID.UIA_ProcessIdPropertyId);

        eventCallback = (_, @event, hwnd, idObject, idChild, _, _) =>
        {
            if (idObject != 0 || idChild != 0 || hwnd == HWND.Null || devices.Count == 0) return;
            if (@event == Win32.EVENT_OBJECT_LOCATIONCHANGE)
            {
                // The taskbar sliding in or out (auto-hide): the bar goes along, frame by frame.
                if (measured.ContainsKey((nint)hwnd.Value)) Publish();
            }
            // A window opening or closing usually brings or takes an icon.
            else if (HasTaskbarButton(hwnd)) Wake();
        };
        const uint flags = Win32.WINEVENT_OUTOFCONTEXT;
        using var shown = PInvoke.SetWinEventHook(Win32.EVENT_OBJECT_SHOW, Win32.EVENT_OBJECT_HIDE, default, eventCallback, 0, 0, flags);
        using var front = PInvoke.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, default, eventCallback, 0, 0, flags);
        using var moved = PInvoke.SetWinEventHook(Win32.EVENT_OBJECT_LOCATIONCHANGE, Win32.EVENT_OBJECT_LOCATIONCHANGE, default, eventCallback, 0, 0, flags | Win32.WINEVENT_SKIPOWNPROCESS);
        while (PInvoke.GetMessage(out var message, HWND.Null, 0, 0) > 0)
        {
            if (message.hwnd != HWND.Null) PInvoke.DispatchMessage(message);
            else if (message.message == WakeMessage) Wake();
            else if (message.message == Win32.WM_TIMER) Tick();
        }
        PInvoke.KillTimer(HWND.Null, timer);
    }

    private double Now => clock.Elapsed.TotalSeconds;

    private static bool HasTaskbarButton(HWND hwnd)
    {
        if (PInvoke.GetAncestor(hwnd, GET_ANCESTOR_FLAGS.GA_ROOT) != hwnd) return false;
        var style = (WINDOW_EX_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        return style.HasFlag(WINDOW_EX_STYLE.WS_EX_APPWINDOW)
            || !style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_NOACTIVATE);
    }

    private void Wake()
    {
        busyUntil = Now + BusyTime;
        if (interval is 0 or > BusyInterval) Every(1);
    }

    private void Every(uint milliseconds)
    {
        if (interval == milliseconds) return;
        if (timer != 0) PInvoke.KillTimer(HWND.Null, timer);
        interval = milliseconds;
        timer = milliseconds == 0 ? 0 : PInvoke.SetTimer(HWND.Null, 0, milliseconds, null);
    }

    private void Tick()
    {
        if (stopping) return;
        try
        {
            measured = Measure();
            failureLogged = false;
            Publish();
            Every(devices.Count == 0 ? 0 : Now < busyUntil ? BusyInterval : IdleInterval);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or InvalidOperationException)
        {
            // Explorer restarting or busy: the next look finds it again.
            if (!failureLogged) Log.Info($"Couldn't read the taskbar, trying again: {e.Message}");
            failureLogged = true;
            Every(RetryInterval);
        }
    }

    private Dictionary<nint, (string, Rect, TaskbarSpace?)> Measure()
    {
        var result = new Dictionary<nint, (string, Rect, TaskbarSpace?)>();
        if (devices.Count == 0) return result;
        foreach (var taskbar in Native.TopLevelWindows().Where(w => Native.ClassName(w) is MainClass or SecondaryClass))
            if (Native.MonitorOf(taskbar) is { } device && devices.Contains(device) && WindowRect(taskbar) is { } window)
                result[(nint)taskbar.Value] = (device, window, Space(taskbar, window));
        return result;
    }

    private static Rect? WindowRect(HWND window) =>
        PInvoke.GetWindowRect(window, out var r) ? new Rect(r.left, r.top, r.right - r.left, r.bottom - r.top) : null;

    private TaskbarSpace? Space(HWND taskbar, Rect window)
    {
        var scale = PInvoke.GetDpiForWindow(taskbar) / 96.0;
        var found = automation!.ElementFromHandle(taskbar).FindAllBuildCache(TreeScope.TreeScope_Descendants, buttons!, request!);
        double start = window.MinX, tray = window.MaxX, left = double.PositiveInfinity, right = double.NegativeInfinity;
        for (var i = 0; i < found.Length; i++)
        {
            var element = found.GetElement(i);
            // Glide's own bar, which belongs to the taskbar while it's in there.
            if (element.CachedProcessId == Environment.ProcessId) continue;
            var bounds = element.CachedBoundingRectangle;
            if (bounds.right <= bounds.left || bounds.bottom <= bounds.top) continue;
            if (Text(element.CachedClassName).StartsWith("SystemTray.", StringComparison.Ordinal))
                tray = Math.Min(tray, bounds.left);
            else if (Text(element.CachedAutomationId) == "WidgetsButton")
            {
                // At the far left with centered icons, else beside the tray.
                if (bounds.left - window.MinX < window.Width / 4) start = Math.Max(start, bounds.right);
                else tray = Math.Min(tray, bounds.left);
            }
            else
            {
                left = Math.Min(left, bounds.left);
                right = Math.Max(right, bounds.right);
            }
        }
        return right > left ? TaskbarSpace.Find(window, start, left, right, tray, Margin * scale, Minimum * scale) : null;
    }

    private static string Text(BSTR text)
    {
        try
        {
            return text.ToString();
        }
        finally
        {
            Marshal.FreeBSTR((nint)text.Value);
        }
    }

    /// <summary>Tells where the spaces are now, if that changed: as measured, moved along with each taskbar.</summary>
    private void Publish()
    {
        var now = new Dictionary<string, TaskbarPlace>();
        foreach (var (handle, (device, window, space)) in measured)
        {
            var taskbar = new HWND((void*)handle);
            if (space is null || WindowRect(taskbar) is not { } current) continue;
            // Hidden, only its edge stays on screen, for the pointer to find: the bar mustn't be in the way.
            if (Native.BoundsOfMonitor(taskbar) is not { } screen || screen.Intersection(current) is not { } visible || visible.Height < current.Height / 2) continue;
            var frame = space.Frame with { X = space.Frame.X + current.X - window.X, Y = space.Frame.Y + current.Y - window.Y };
            now[device] = new TaskbarPlace(space with { Frame = frame }, handle);
        }
        if (now.Count == places.Count && now.All(p => places.TryGetValue(p.Key, out var before) && before == p.Value)) return;
        places = now;
        Changed?.Invoke(now);
    }
}
