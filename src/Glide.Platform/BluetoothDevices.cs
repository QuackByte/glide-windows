using Glide.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Glide.Platform;

/// <summary>
/// Whether Bluetooth is on, and the paired devices connected now, with the battery level Windows
/// shows in Settings for those that report one. Only paired devices are asked about, so reading
/// never makes the PC search for new ones.
/// </summary>
public sealed class BluetoothDevices
{
    /// <param name="Battery">0…100, when the device reports it.</param>
    /// <param name="Kind">What it is (headphones, a mouse…), for its icon.</param>
    public sealed record Device(string Name, int? Battery, BluetoothKind Kind = BluetoothKind.Other);

    /// <summary>Null from <see cref="ReadAsync"/>: no Bluetooth on this PC.</summary>
    public sealed record State(bool On, IReadOnlyList<Device> Connected);

    // Classic Bluetooth and Bluetooth LE.
    private const string Classic = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", LowEnergy = "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}";
    private const string ContainerId = "System.Devices.Aep.ContainerId";
    // What the device says it is: its class of device (classic) or appearance (LE).
    private const string Major = "System.Devices.Aep.Bluetooth.Cod.Major", Minor = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string Category = "System.Devices.Aep.Bluetooth.Le.Appearance.Category", Subcategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";
    /// <summary>DEVPKEY_Bluetooth_BatteryLevel: what Settings › Bluetooth & devices shows, on the device's nodes.</summary>
    private const string BatteryLevel = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    private BluetoothAdapter? adapter;
    /// <summary>When Glide last looked for an adapter, so one plugged in later is found within a minute.</summary>
    private long? looked;
    /// <summary>Battery levels by device, read once a minute rather than each time.</summary>
    private readonly Dictionary<Guid, (int? Level, long Read)> batteries = [];

    public async Task<State?> ReadAsync()
    {
        try
        {
            if (adapter is null && (looked is null || Environment.TickCount64 - looked > 60_000))
            {
                looked = Environment.TickCount64;
                adapter = await BluetoothAdapter.GetDefaultAsync();
            }
            if (adapter is null) return null;
            var radio = await adapter.GetRadioAsync();
            if (radio is not null && radio.State != RadioState.On) return new State(false, []);

            var query = $"System.Devices.Aep.ProtocolId:=\"{Classic}\" OR System.Devices.Aep.ProtocolId:=\"{LowEnergy}\"";
            var found = await DeviceInformation.FindAllAsync(
                $"({query}) AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True AND System.Devices.Aep.IsConnected:=System.StructuredQueryType.Boolean#True",
                [ContainerId, Major, Minor, Category, Subcategory], DeviceInformationKind.AssociationEndpoint);
            var devices = new List<Device>();
            var seen = new HashSet<Guid>();
            foreach (var endpoint in found)
            {
                // A device paired over both kinds of Bluetooth shows twice, in one container.
                var container = endpoint.Properties.TryGetValue(ContainerId, out var id) && id is Guid guid ? guid : Guid.Empty;
                if (container != Guid.Empty && !seen.Add(container)) continue;
                if (string.IsNullOrWhiteSpace(endpoint.Name)) continue;
                var name = endpoint.Name.Trim();
                var kind = BluetoothKinds.From(Number(endpoint, Major), Number(endpoint, Minor), Number(endpoint, Category), Number(endpoint, Subcategory), name);
                devices.Add(new Device(name, container == Guid.Empty ? null : await Battery(container), kind));
            }
            return new State(true, [.. devices.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)]);
        }
        catch (Exception e)
        {
            Log.Debug($"Couldn't read Bluetooth: {e.Message}");
            return null;
        }
    }

    /// <summary>A whole-number property, whichever integer type Windows hands back; null when missing.</summary>
    private static int? Number(DeviceInformation endpoint, string property) =>
        endpoint.Properties.TryGetValue(property, out var value) && value is byte or ushort or uint or int or short or sbyte
            ? Convert.ToInt32(value) : null;

    /// <summary>The level on any of the device's nodes (for headsets, its hands-free one).</summary>
    private async Task<int?> Battery(Guid container)
    {
        var now = Environment.TickCount64;
        if (batteries.TryGetValue(container, out var known) && now - known.Read < 60_000) return known.Level;
        int? level = null;
        try
        {
            var nodes = await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{{{container}}}\"", [BatteryLevel], DeviceInformationKind.Device);
            foreach (var node in nodes)
            {
                if (node.Properties.TryGetValue(BatteryLevel, out var value) && value is byte b and <= 100)
                {
                    level = b;
                    break;
                }
            }
        }
        catch (Exception e)
        {
            Log.Debug($"Couldn't read a Bluetooth battery: {e.Message}");
        }
        batteries[container] = (level, now);
        return level;
    }
}
