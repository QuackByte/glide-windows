using System.Text.Json;
using Microsoft.Win32;
using System.Text.Json.Serialization;
using Glide.Core;

namespace Glide.Platform;

/// <summary>
/// %APPDATA%\Glide\settings.json. Until the settings window exists (milestone 3), this file is how
/// shortcuts are rebound: <c>"shortcuts": { "FocusColumnLeft": "Win+H", "CenterColumn": "none" }</c>.
/// </summary>
public sealed class Settings
{
    public static string Directory { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Glide");
    public static string FilePath { get; } = Path.Combine(Directory, "settings.json");

    private static readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
        // Keep "Win+←" readable in a file people edit by hand.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Space between columns and around the screen edge, in pixels at 100% scaling.</summary>
    public double Gap { get; set; } = 12;
    /// <summary>The layout of workspaces you haven't switched with Win+Ctrl+T: "Scrolling" or "Tiled".</summary>
    public LayoutMode DefaultLayout { get; set; } = LayoutMode.Scrolling;
    /// <summary>How many columns tiled workspaces you haven't switched with Win+Ctrl+G use: "auto" (3 on ultrawide monitors, else 2), 2 or 3.</summary>
    [JsonConverter(typeof(TiledColumnsConverter))]
    public string TiledColumns { get; set; } = "auto";
    /// <summary><see cref="TiledColumns"/> as a number; null for "auto" or anything unreadable.</summary>
    [JsonIgnore]
    public int? DefaultTiledColumns => TiledColumns?.Trim() switch { "2" => 2, "3" => 3, _ => null };
    /// <summary>Slide windows into place instead of jumping.</summary>
    public bool Animate { get; set; } = true;
    /// <summary>Colors the focused tiled window's border (Windows 11).</summary>
    public bool FocusRing { get; set; } = true;
    /// <summary>The ring's thickness around the focused window, in pixels at 100% scaling.</summary>
    public double FocusRingWidth { get; set; } = 4;
    /// <summary>"accent" for the Windows accent color, or "#RRGGBB".</summary>
    public string FocusRingColor { get; set; } = "accent";
    /// <summary>Darkens the windows behind the focused one on its monitor.</summary>
    public bool DimUnfocused { get; set; } = false;
    /// <summary>How dark the dimming is, from 0.1 to 0.7.</summary>
    public double DimAmount { get; set; } = 0.3;
    /// <summary>The brief display of the workspace numbers when you switch.</summary>
    public bool ShowWorkspaceDisplay { get; set; } = true;
    /// <summary>A bar on each monitor with its workspaces and whatever else <see cref="TopBarItems"/> lists; columns tile beside it.</summary>
    public bool TopBar { get; set; } = false;
    /// <summary>What the bar shows, by name: Workspaces, Minimap, WindowIcons, Layout, FocusedApp, NowPlaying, ClaudeUsage, Cpu, Memory, Gpu, Disk, Network, Bluetooth, Volume, Battery, MicCamera, NextEvent, Clock.</summary>
    public List<string> TopBarItems { get; set; } = Core.TopBarItems.Names(Core.TopBarItems.Defaults);
    /// <summary>"Top" or "Bottom" of each monitor's work area, or "Taskbar": in the free space of each monitor's taskbar.</summary>
    public TopBarPosition TopBarPosition { get; set; } = TopBarPosition.Top;
    /// <summary>"System" follows Windows' light or dark mode; "Light" or "Dark" choose.</summary>
    public BarTheme TopBarTheme { get; set; } = BarTheme.System;
    /// <summary>The desktop shows through the bar, blurred.</summary>
    public bool TopBarTranslucent { get; set; } = false;
    /// <summary>All nine workspaces in the bar; off, only those with windows and the one in view.</summary>
    public bool TopBarEmptyWorkspaces { get; set; } = true;
    /// <summary>The items' order in the bar, as names; ones left out keep their usual place.</summary>
    public List<string> TopBarOrder { get; set; } = [];
    public TopBarSize TopBarSize { get; set; } = TopBarSize.Medium;
    public TopBarMonitors TopBarMonitors { get; set; } = TopBarMonitors.All;
    /// <summary>Calendar addresses (.ics, webcal://) for the bar's next event and the clock's card, besides Windows' own calendars.</summary>
    public List<string> CalendarLinks { get; set; } = [];
    /// <summary>"Icons" shows each connected Bluetooth device as an icon of what it is; "Names" by its name. Both with the battery.</summary>
    public BluetoothLabel TopBarBluetooth { get; set; } = BluetoothLabel.Icons;
    [JsonIgnore]
    public IReadOnlyList<TopBarItem> TopBarOrdered => Core.TopBarItems.Ordered(TopBarOrder);
    /// <summary><see cref="TopBarItems"/> as items; unknown names are left out.</summary>
    [JsonIgnore]
    public IReadOnlySet<TopBarItem> TopBarShows => Core.TopBarItems.Parse(TopBarItems);
    /// <summary>
    /// Whether Glide's shortcuts may take over combos Windows uses (Snap, Task View, virtual
    /// desktops…). Off gives those back to Windows, like FancyZones' "Override Windows Snap".
    /// </summary>
    public bool OverrideWindowsShortcuts { get; set; } = true;
    /// <summary>When the horizontal wheel (tilt, or a thumb wheel) scrolls the strip. Win + the vertical wheel always does.</summary>
    public WheelMode HorizontalWheel { get; set; } = WheelMode.Always;
    /// <summary>Horizontal three-finger swipes on a precision touchpad glide along the strip.</summary>
    public bool TrackpadSwipe { get; set; } = true;
    /// <summary>New windows (and, after a restart, open ones) go back to their app's usual monitor, workspace, width and place.</summary>
    public bool RememberApps { get; set; } = true;
    /// <summary>Look for a newer Glide twice a day and offer it from the tray.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Install a newer version as soon as it's found, instead of waiting for a click on the tray icon.</summary>
    public bool InstallUpdatesAutomatically { get; set; } = false;
    /// <summary>The GitHub repository ("owner/name") whose releases carry Glide's installers.</summary>
    public string UpdateRepository { get; set; } = "QuackByte/glide-windows";
    /// <summary>"auto" follows Windows' display language; "en", "es", "fr", "de", "ja", "zh", "ko" or "pt" choose. Takes effect when Glide restarts.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>The version whose "What's new" was last shown; a newer Glide shows its own once.</summary>
    public string? LastSeenVersion { get; set; }
    /// <summary>Overrides of the default shortcuts, by action name. "none" removes one.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    public List<AppRule> Rules { get; set; } = [.. AppRule.Defaults];

    [JsonIgnore]
    public Keymap Keymap
    {
        get
        {
            var keymap = new Keymap();
            foreach (var (name, value) in Shortcuts)
            {
                if (int.TryParse(name, out _) || !Enum.TryParse<GlideAction>(name, ignoreCase: true, out var action) || !Enum.IsDefined(action))
                {
                    Log.Info($"Settings: unknown action \"{name}\"");
                    continue;
                }
                if (value.Equals("none", StringComparison.OrdinalIgnoreCase) || value.Length == 0)
                    keymap.Set(null, action);
                else if (KeyCombo.Parse(value) is not { } combo)
                    Log.Info($"Settings: can't read shortcut \"{value}\" for {name}");
                else if (ShortcutPolicy.Evaluate(combo) is ShortcutPolicy.Verdict.Rejected(var reason))
                    Log.Info($"Settings: {combo} can't be used for {name}: {reason}");
                else
                    keymap.Set(combo, action);
            }
            return keymap;
        }
    }

    /// <summary>Stores a keymap's overrides as readable shortcuts ("Win+J", "none").</summary>
    public void SetKeymap(Keymap keymap) =>
        Shortcuts = keymap.Overrides.ToDictionary(p => p.Key.ToString(), p => p.Value?.ToString() ?? "none");

    public string ToJson() => JsonSerializer.Serialize(this, json);

    /// <summary>
    /// The installer's "Check for updates" choice, which it leaves in HKCU\Software\Glide since it
    /// can't edit settings.json. Applied once, on the first start after a new install.
    /// </summary>
    public void ApplyInstallerChoices()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Glide", writable: true);
            if (key?.GetValue("CheckForUpdates") is not int check) return;
            CheckForUpdates = check != 0;
            Save();
            key.DeleteValue("CheckForUpdates");
        }
        catch (Exception e)
        {
            Log.Error("Couldn't apply the installer's choices", e);
        }
    }

    public Settings Clone() => JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this, json), json)!;

    public void Save()
    {
        System.IO.Directory.CreateDirectory(Directory);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, json));
        File.Move(temporary, FilePath, overwrite: true);
    }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), json) ?? new Settings();
        }
        catch (Exception e)
        {
            Log.Error($"Couldn't read {FilePath}; using defaults", e);
        }
        return new Settings();
    }

    /// <summary>Writes the defaults if there is no settings file yet, so there's something to edit.</summary>
    public static void EnsureFileExists()
    {
        if (File.Exists(FilePath)) return;
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new Settings(), json));
    }
}

/// <summary>Reads <c>"auto"</c>, <c>"2"</c> or <c>2</c>; writes a number when it is one.</summary>
public sealed class TiledColumnsConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number ? reader.GetInt32().ToString() : reader.TokenType == JsonTokenType.String ? reader.GetString() ?? "auto" : "auto";

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (int.TryParse(value, out var number)) writer.WriteNumberValue(number);
        else writer.WriteStringValue(value);
    }
}

/// <summary>A small log at %LOCALAPPDATA%\Glide\glide.log, for diagnosing problems on someone else's PC.</summary>
public static class Log
{
    private static readonly Lock gate = new();
    public static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glide", "glide.log");

    public static bool Verbose { get; set; } = Environment.GetEnvironmentVariable("GLIDE_VERBOSE") == "1";

    public static void Debug(string message)
    {
        if (Verbose) Write("debug", message);
    }

    public static void Info(string message) => Write("info", message);

    public static void Error(string message, Exception? error = null) => Write("error", error is null ? message : $"{message}: {error}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (gate)
            {
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 2_000_000) info.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
        }
    }
}
