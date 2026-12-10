namespace Glide.Core;

/// <summary>Readable names for apps Windows only gives by package or path, for when it has nothing better.</summary>
public static class AppNames
{
    /// <summary>"Microsoft.WindowsCamera_8wekyb3d8bbwe" → "WindowsCamera"; "MSTeams_8wekyb3d8bbwe" → "MSTeams".</summary>
    public static string FromPackageFamily(string family)
    {
        var name = family.Split('_')[0];
        var last = name.Split('.').LastOrDefault(p => p.Length > 0);
        return string.IsNullOrEmpty(last) ? family : last;
    }

    /// <summary>"C:\Program Files\Zoom\bin\Zoom.exe" → "Zoom".</summary>
    public static string FromPath(string path)
    {
        var file = path.Replace('/', '\\').Split('\\').LastOrDefault(p => p.Length > 0) ?? path;
        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }
}
