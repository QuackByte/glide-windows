using Microsoft.Win32;

namespace Glide.Platform;

/// <summary>
/// The apps using the microphone or camera now, as Windows records them for its own privacy
/// indicator: under CapabilityAccessManager\ConsentStore, each app's LastUsedTimeStop is 0 while it
/// uses the device. Read every couple of seconds; nothing leaves the PC.
/// </summary>
public sealed class DeviceUse
{
    public sealed record InUse(IReadOnlyList<string> Microphone, IReadOnlyList<string> Camera)
    {
        public bool Any => Microphone.Count > 0 || Camera.Count > 0;
    }

    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    private readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);

    public InUse Current() => new(Using("microphone"), Using("webcam"));

    private List<string> Using(string capability)
    {
        var apps = new List<string>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Store + capability);
            if (root is null) return apps;
            foreach (var name in root.GetSubKeyNames())
            {
                if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
                {
                    using var desktop = root.OpenSubKey(name);
                    foreach (var app in desktop?.GetSubKeyNames() ?? [])
                        if (InUseNow(desktop!, app)) apps.Add(Name(app, packaged: false));
                }
                else if (InUseNow(root, name)) apps.Add(Name(name, packaged: true));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }
        return [.. apps.Distinct(StringComparer.CurrentCultureIgnoreCase)];
    }

    private static bool InUseNow(RegistryKey parent, string name)
    {
        using var key = parent.OpenSubKey(name);
        return key?.GetValue("LastUsedTimeStart") is long start && start > 0 && key.GetValue("LastUsedTimeStop") is long stop && stop == 0;
    }

    /// <summary>
    /// The app's name: a Store app's display name from its package family name
    /// ("Microsoft.WindowsCamera_8wekyb3d8bbwe" → "Camera"); a desktop app's from its executable,
    /// whose path the key spells with # for \.
    /// </summary>
    private string Name(string key, bool packaged)
    {
        if (names.TryGetValue(key, out var known)) return known;
        if (names.Count > 200) names.Clear();
        string name;
        if (packaged)
        {
            name = Core.AppNames.FromPackageFamily(key);
            try
            {
                var package = new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", key).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(package?.DisplayName)) name = package.DisplayName;
            }
            catch (Exception e)
            {
                Log.Debug($"No package name for {key}: {e.Message}");
            }
        }
        else
        {
            var path = key.Replace('#', '\\');
            name = Core.AppNames.FromPath(path);
            try
            {
                var description = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
                if (!string.IsNullOrWhiteSpace(description))
                    name = description.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? description[..^4] : description;
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
            {
            }
        }
        return names[key] = name;
    }
}
