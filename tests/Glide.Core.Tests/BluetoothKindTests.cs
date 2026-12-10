namespace Glide.Core.Tests;

public class BluetoothKindTests
{
    [Theory]
    // Classic: class of device.
    [InlineData(4, 6, null, null, "WH-1000XM4", BluetoothKind.Headphones)]
    [InlineData(4, 1, null, null, "Jabra Evolve", BluetoothKind.Headset)]
    [InlineData(4, 5, null, null, "Living room", BluetoothKind.Speaker)]
    [InlineData(5, 0x10, null, null, "K380", BluetoothKind.Keyboard)]
    [InlineData(5, 0x30, null, null, "Combo", BluetoothKind.Keyboard)]
    [InlineData(5, 0x20, null, null, "M720", BluetoothKind.Mouse)]
    [InlineData(5, 0x02, null, null, "Wireless Controller", BluetoothKind.Gamepad)]
    [InlineData(2, 3, null, null, "Phone", BluetoothKind.Phone)]
    // LE: appearance.
    [InlineData(null, null, 0x0F, 1, "MX Keys", BluetoothKind.Keyboard)]
    [InlineData(null, null, 0x0F, 2, "Something", BluetoothKind.Mouse)]
    [InlineData(null, null, 0x25, 1, "Earbuds", BluetoothKind.Headphones)]
    [InlineData(null, null, 0x21, 1, "Soundbar", BluetoothKind.Speaker)]
    // Neither: the name.
    [InlineData(null, null, null, null, "Pixel Buds Pro", BluetoothKind.Headphones)]
    [InlineData(null, null, null, null, "MX Master 3S", BluetoothKind.Mouse)]
    [InlineData(0, 0, 0, 0, "Xbox Wireless Controller", BluetoothKind.Gamepad)]
    [InlineData(null, null, null, null, "OpenRun Pro", BluetoothKind.Other)]
    [InlineData(null, null, null, null, "Surface Pen", BluetoothKind.Pen)]
    [InlineData(null, null, null, null, "Thermostat", BluetoothKind.Other)]
    public void KindComesFromClassThenAppearanceThenName(int? major, int? minor, int? category, int? subcategory, string name, BluetoothKind expected) =>
        Assert.Equal(expected, BluetoothKinds.From(major, minor, category, subcategory, name));
}
