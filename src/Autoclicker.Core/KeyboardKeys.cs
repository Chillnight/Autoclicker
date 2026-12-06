namespace Autoclicker.Core;

public static class KeyboardKeys
{
    private static readonly ushort[] SupportedKeys =
    [
        .. Enumerable.Range(0x41, 26).Select(value => (ushort)value),
        .. Enumerable.Range(0x30, 10).Select(value => (ushort)value),
        0x25, 0x26, 0x27, 0x28,
        0x20, // Space
        0x0D, // Enter
        0x1B, // Escape
        0x09, // Tab
        0x08, // Backspace
        0x2E, // Delete
        0x24, // Home
        0x23, // End
        0x21, // Page Up
        0x22, // Page Down
        .. Enumerable.Range(0x70, 24).Where(value => value != 0x7B).Select(value => (ushort)value)
    ];

    private static readonly HashSet<ushort> SupportedKeySet = [.. SupportedKeys];

    public static IReadOnlyList<ushort> Supported { get; } = Array.AsReadOnly(SupportedKeys);

    public static bool IsSupported(ushort virtualKey) => SupportedKeySet.Contains(virtualKey);
}
