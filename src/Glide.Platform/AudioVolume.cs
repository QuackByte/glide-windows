using System.Runtime.InteropServices;

namespace Glide.Platform;

/// <summary>The default speakers' volume and mute, through Core Audio. Every call looks the device up again, so switching output just works.</summary>
public static class AudioVolume
{
    /// <summary>The volume, 0…100, and whether it's muted; null when there's no output device.</summary>
    public static (int Percent, bool Muted)? Current()
    {
        try
        {
            if (Endpoint() is not { } endpoint) return null;
            try
            {
                endpoint.GetMasterVolumeLevelScalar(out var level);
                endpoint.GetMute(out var muted);
                return ((int)Math.Round(level * 100), muted);
            }
            finally
            {
                Marshal.ReleaseComObject(endpoint);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            return null;
        }
    }

    public static void ToggleMute() => Change(endpoint =>
    {
        endpoint.GetMute(out var muted);
        endpoint.SetMute(!muted, 0);
    });

    /// <summary>Moves the volume by <paramref name="points"/> (out of 100), and unmutes when turning it up.</summary>
    public static void Nudge(int points) => Change(endpoint =>
    {
        endpoint.GetMasterVolumeLevelScalar(out var level);
        endpoint.SetMasterVolumeLevelScalar(Math.Clamp(level + points / 100f, 0, 1), 0);
        if (points > 0) endpoint.SetMute(false, 0);
    });

    private static void Change(Action<IAudioEndpointVolume> change)
    {
        try
        {
            if (Endpoint() is not { } endpoint) return;
            try
            {
                change(endpoint);
            }
            finally
            {
                Marshal.ReleaseComObject(endpoint);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            Log.Error("Couldn't change the volume", e);
        }
    }

    private static IAudioEndpointVolume? Endpoint()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            // eRender, eMultimedia.
            enumerator.GetDefaultAudioEndpoint(0, 1, out var device);
            try
            {
                var iid = typeof(IAudioEndpointVolume).GUID;
                device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, 0, out var volume);
                return (IAudioEndpointVolume)volume;
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        catch (COMException)
        {
            // No output device (E_NOTFOUND).
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    // Methods are declared in vtable order; the ones Glide doesn't call only hold their places.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int context, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float level, nint eventContext);
        void GetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, nint eventContext);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
