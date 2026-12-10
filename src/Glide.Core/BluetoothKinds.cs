using System.Text.RegularExpressions;

namespace Glide.Core;

/// <summary>What a Bluetooth device is, for the icon the top bar shows for it.</summary>
public enum BluetoothKind { Other, Headphones, Headset, Speaker, Keyboard, Mouse, Gamepad, Phone, Computer, Pen }

/// <summary>How the top bar shows the Bluetooth devices connected. Names are persisted in settings.json; do not rename them.</summary>
public enum BluetoothLabel { Icons, Names }

public static class BluetoothKinds
{
    /// <summary>
    /// The kind from what the device says it is: its class of device over classic Bluetooth
    /// (major class, and the minor class's six bits), else its appearance over Bluetooth LE
    /// (category and subcategory), else a guess from its name.
    /// </summary>
    public static BluetoothKind From(int? major, int? minor, int? appearanceCategory, int? appearanceSubcategory, string name)
    {
        var kind = FromClass(major, minor ?? 0);
        if (kind == BluetoothKind.Other) kind = FromAppearance(appearanceCategory, appearanceSubcategory ?? 0);
        if (kind == BluetoothKind.Other) kind = FromName(name);
        return kind;
    }

    private static BluetoothKind FromClass(int? major, int minor) => major switch
    {
        1 => BluetoothKind.Computer,
        2 => BluetoothKind.Phone,
        // Audio/video: headset, hands-free, loudspeaker, headphones, portable, car, hi-fi.
        4 => minor switch
        {
            1 or 2 => BluetoothKind.Headset,
            6 => BluetoothKind.Headphones,
            5 or 7 or 8 or 10 => BluetoothKind.Speaker,
            _ => BluetoothKind.Other,
        },
        // Peripherals: the top two bits say keyboard and/or pointer, the low four joystick, gamepad, pen…
        5 when (minor & 0x10) != 0 => BluetoothKind.Keyboard,
        5 when (minor & 0x20) != 0 => BluetoothKind.Mouse,
        5 => (minor & 0x0F) switch
        {
            1 or 2 => BluetoothKind.Gamepad,
            5 => BluetoothKind.Pen,
            _ => BluetoothKind.Other,
        },
        _ => BluetoothKind.Other,
    };

    private static BluetoothKind FromAppearance(int? category, int subcategory) => category switch
    {
        0x01 => BluetoothKind.Phone,
        0x02 => BluetoothKind.Computer,
        // Human interface devices: keyboard, mouse, joystick, gamepad, digitizer tablet, pen.
        0x0F => subcategory switch
        {
            1 => BluetoothKind.Keyboard,
            2 => BluetoothKind.Mouse,
            3 or 4 => BluetoothKind.Gamepad,
            5 or 9 => BluetoothKind.Pen,
            _ => BluetoothKind.Other,
        },
        // Audio sink (speakers, soundbars), wearable audio (earbuds, headsets, headphones), hearing aids.
        0x21 => BluetoothKind.Speaker,
        0x25 => subcategory == 2 ? BluetoothKind.Headset : BluetoothKind.Headphones,
        0x29 => BluetoothKind.Headphones,
        _ => BluetoothKind.Other,
    };

    private static readonly (string Word, BluetoothKind Kind)[] Words =
    [
        ("keyboard", BluetoothKind.Keyboard), ("keys", BluetoothKind.Keyboard),
        ("mouse", BluetoothKind.Mouse), ("trackpad", BluetoothKind.Mouse), ("trackball", BluetoothKind.Mouse), ("mx master", BluetoothKind.Mouse), ("mx anywhere", BluetoothKind.Mouse),
        ("controller", BluetoothKind.Gamepad), ("gamepad", BluetoothKind.Gamepad), ("joy-con", BluetoothKind.Gamepad), ("dualsense", BluetoothKind.Gamepad),
        ("headset", BluetoothKind.Headset),
        ("airpods", BluetoothKind.Headphones), ("buds", BluetoothKind.Headphones), ("headphone", BluetoothKind.Headphones), ("earphone", BluetoothKind.Headphones), ("beats", BluetoothKind.Headphones), ("wh-", BluetoothKind.Headphones), ("wf-", BluetoothKind.Headphones),
        ("speaker", BluetoothKind.Speaker), ("soundbar", BluetoothKind.Speaker), ("jbl", BluetoothKind.Speaker),
        ("pen", BluetoothKind.Pen), ("stylus", BluetoothKind.Pen),
        ("iphone", BluetoothKind.Phone), ("pixel", BluetoothKind.Phone), ("galaxy s", BluetoothKind.Phone),
    ];

    private static BluetoothKind FromName(string name)
    {
        // At a word's start, so "OpenRun" isn't a pen.
        foreach (var (word, kind) in Words)
            if (Regex.IsMatch(name, $@"\b{Regex.Escape(word)}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return kind;
        return BluetoothKind.Other;
    }
}
