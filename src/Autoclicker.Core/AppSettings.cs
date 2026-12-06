using System.Text.Json;
using System.Text.Json.Serialization;

namespace Autoclicker.Core;

public sealed record AppSettings
{
    public int Hours { get; init; }
    public int Minutes { get; init; }
    public int Seconds { get; init; } = 1;
    public int Milliseconds { get; init; }
    public bool RandomIntervalEnabled { get; init; }
    public long RandomMinimumMilliseconds { get; init; } = 10;
    public long RandomMaximumMilliseconds { get; init; } = 100;
    public ClickButton MouseButton { get; init; }
    public OutputMode OutputMode { get; init; } = Autoclicker.Core.OutputMode.Mouse;
    public ushort KeyboardVirtualKey { get; init; } = 0x57;
    public HotkeySettings Hotkeys { get; init; } = new();
    public bool AlwaysOnTop { get; init; }
    public string Theme { get; init; } = "Dark";

    [JsonIgnore]
    public bool IsValid => Hours is >= 0 and <= 9999 && Minutes is >= 0 and <= 59
        && Seconds is >= 0 and <= 59 && Milliseconds is >= 0 and <= 999
        && (Hours + Minutes + Seconds + Milliseconds) > 0
        && RandomIntervalInput.IsValid(RandomMinimumMilliseconds, RandomMaximumMilliseconds)
        && Enum.IsDefined(MouseButton) && Enum.IsDefined(OutputMode)
        && Hotkeys is { IsValid: true }
        && (OutputMode != Autoclicker.Core.OutputMode.Keyboard
            || (KeyboardKeys.IsSupported(KeyboardVirtualKey) && !Hotkeys.UsesKey(KeyboardVirtualKey)))
        && Theme == "Dark";
}

public sealed class SettingsStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public AppSettings Load(out string? warning)
    {
        warning = null;
        if (!File.Exists(filePath)) return new();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(filePath), Options);
            if (settings is not { IsValid: true }) throw new JsonException("Invalid settings values.");
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = $"Settings could not be loaded: {ex.Message}";
            try { File.Copy(filePath, filePath + $".invalid-{DateTime.UtcNow:yyyyMMddHHmmssfff}", false); }
            catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException)
            { warning += $" Backup failed: {backupError.Message}"; }
            return new();
        }
    }

    public void Save(AppSettings settings)
    {
        if (!settings.IsValid) throw new ArgumentException("Invalid settings values.", nameof(settings));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        var temporary = filePath + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
            File.Move(temporary, filePath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
