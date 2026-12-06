using System.Text.Json.Serialization;

namespace Autoclicker.Core;

public enum HotkeyAction { Start, Stop, Trigger, Toggle }

public sealed record HotkeyBinding(uint Modifiers, uint VirtualKey)
{
    [JsonIgnore]
    public bool IsEmpty => VirtualKey == 0;

    [JsonIgnore]
    public bool IsValid => IsEmpty ? Modifiers == 0
        : (Modifiers & ~7u) == 0 && VirtualKey is >= 0x08 and <= 0xFE
          && VirtualKey is not (0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0x7B or >= 0xA0 and <= 0xA5)
          && (Modifiers != 0 || VirtualKey is >= 0x70 and <= 0x87);
}

public sealed record HotkeySettings
{
    public HotkeyBinding Start { get; init; } = new(0, 0x76);
    public HotkeyBinding Stop { get; init; } = new(0, 0x77);
    public HotkeyBinding Trigger { get; init; } = new(0, 0x78);
    public HotkeyBinding Toggle { get; init; } = new(0, 0x75);

    public IEnumerable<(HotkeyAction Action, HotkeyBinding Binding)> Entries()
    {
        yield return (HotkeyAction.Start, Start);
        yield return (HotkeyAction.Stop, Stop);
        yield return (HotkeyAction.Trigger, Trigger);
        yield return (HotkeyAction.Toggle, Toggle);
    }

    public bool UsesKey(ushort virtualKey) => Entries()
        .Any(entry => !entry.Binding.IsEmpty && entry.Binding.VirtualKey == virtualKey);

    [JsonIgnore]
    public bool IsValid => Entries().All(x => x.Binding is { IsValid: true })
        && Entries().Where(x => !x.Binding.IsEmpty).Select(x => x.Binding).Distinct().Count()
           == Entries().Count(x => !x.Binding.IsEmpty);
}
