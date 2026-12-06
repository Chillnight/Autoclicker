using System.Globalization;

namespace Autoclicker.Core;

public static class IntervalInput
{
    public const int MaximumHours = 9999;
    public const int MaximumMinutes = 59;
    public const int MaximumSeconds = 59;
    public const int MaximumMilliseconds = 999;

    public static bool TryParse(
        string hours,
        string minutes,
        string seconds,
        string milliseconds,
        out TimeSpan interval,
        out string error)
    {
        interval = TimeSpan.Zero;

        if (!TryParseComponent(hours, "Hours", MaximumHours, out var parsedHours, out error) ||
            !TryParseComponent(minutes, "Minutes", MaximumMinutes, out var parsedMinutes, out error) ||
            !TryParseComponent(seconds, "Seconds", MaximumSeconds, out var parsedSeconds, out error) ||
            !TryParseComponent(milliseconds, "Milliseconds", MaximumMilliseconds, out var parsedMilliseconds, out error))
        {
            return false;
        }

        var totalMilliseconds =
            parsedHours * 3_600_000L +
            parsedMinutes * 60_000L +
            parsedSeconds * 1_000L +
            parsedMilliseconds;

        if (totalMilliseconds == 0)
        {
            error = "The interval must be greater than zero.";
            return false;
        }

        interval = TimeSpan.FromTicks(totalMilliseconds * TimeSpan.TicksPerMillisecond);
        error = string.Empty;
        return true;
    }

    private static bool TryParseComponent(
        string? value,
        string componentName,
        int maximum,
        out int component,
        out string error)
    {
        if (!int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out component) ||
            component < 0 ||
            component > maximum)
        {
            error = $"{componentName} must be an integer from 0 to {maximum.ToString(CultureInfo.InvariantCulture)}.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
