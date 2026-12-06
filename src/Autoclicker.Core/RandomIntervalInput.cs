using System.Globalization;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Autoclicker.Tests")]

namespace Autoclicker.Core;

public static class RandomIntervalInput
{
    public const long MaximumMilliseconds = 35_999_999_999;

    public static bool TryParse(
        string minimum,
        string maximum,
        out TimeSpan minimumInterval,
        out TimeSpan maximumInterval,
        out string error)
    {
        minimumInterval = TimeSpan.Zero;
        maximumInterval = TimeSpan.Zero;

        if (!TryParseMilliseconds(minimum, "Minimum", out var minimumMilliseconds, out error) ||
            !TryParseMilliseconds(maximum, "Maximum", out var maximumMilliseconds, out error))
        {
            return false;
        }

        if (!IsValid(minimumMilliseconds, maximumMilliseconds))
        {
            error = "Minimum milliseconds must not exceed maximum milliseconds.";
            return false;
        }

        minimumInterval = TimeSpan.FromTicks(minimumMilliseconds * TimeSpan.TicksPerMillisecond);
        maximumInterval = TimeSpan.FromTicks(maximumMilliseconds * TimeSpan.TicksPerMillisecond);
        error = string.Empty;
        return true;
    }

    public static bool IsValid(long minimumMilliseconds, long maximumMilliseconds) =>
        minimumMilliseconds >= 1 &&
        maximumMilliseconds <= MaximumMilliseconds &&
        minimumMilliseconds <= maximumMilliseconds;

    internal static long SampleMilliseconds(long minimumMilliseconds, long maximumMilliseconds)
    {
        if (!IsValid(minimumMilliseconds, maximumMilliseconds))
        {
            throw new ArgumentOutOfRangeException(nameof(minimumMilliseconds), "The random interval range is invalid.");
        }

        return Random.Shared.NextInt64(minimumMilliseconds, maximumMilliseconds + 1);
    }

    private static bool TryParseMilliseconds(
        string? value,
        string fieldName,
        out long milliseconds,
        out string error)
    {
        if (!long.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds) ||
            milliseconds < 1 ||
            milliseconds > MaximumMilliseconds)
        {
            error = $"{fieldName} milliseconds must be an integer from 1 to {MaximumMilliseconds.ToString(CultureInfo.InvariantCulture)}.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
