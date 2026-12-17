using System;

namespace Jellyfin.Plugin.ReleaseDateAdded;

/// <summary>
/// Pure logic (no Jellyfin dependencies) that computes the new "Date added".
/// </summary>
public static class DateAddedCalculator
{
    /// <summary>Differences smaller than this count as "already correct".</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(1);

    private static readonly DateTime MinimumSaneDate = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Computes the new DateCreated from the release date.
    /// </summary>
    /// <param name="currentDateAdded">Current DateCreated.</param>
    /// <param name="releaseDate">Air/release date (PremiereDate, looked up, estimated or fallback).</param>
    /// <param name="utcNow">Current time (UTC).</param>
    /// <param name="keepTimeOfDay">Keep the time of day from the current DateCreated if the release date has no time.</param>
    /// <returns>The new date, or <c>null</c> if nothing should change.</returns>
    public static DateTime? CalculateNewDateAdded(DateTime currentDateAdded, DateTime? releaseDate, DateTime utcNow, bool keepTimeOfDay)
    {
        if (!releaseDate.HasValue)
        {
            return null;
        }

        var release = AsUtc(releaseDate.Value);
        var now = AsUtc(utcNow);

        if (release < MinimumSaneDate)
        {
            return null;
        }

        if (release > now)
        {
            // Not released yet according to the metadata (time zones / early releases).
            // Keep Jellyfin's date (= just added) until the release date has passed.
            return null;
        }

        var current = AsUtc(currentDateAdded);
        var target = release;

        if (keepTimeOfDay && release.TimeOfDay == TimeSpan.Zero && current >= MinimumSaneDate)
        {
            target = release.Date + current.TimeOfDay;
            if (target > now)
            {
                target = now;
            }
        }

        target = DateTime.SpecifyKind(target, DateTimeKind.Utc);

        if ((target - current).Duration() < Tolerance)
        {
            return null;
        }

        return target;
    }

    /// <summary>Start of the range that added times are mapped from (anything earlier is clamped).</summary>
    private static readonly DateTime MapEpoch = new(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>End of the range that added times are mapped from. Fixed, so the mapping never changes over time.</summary>
    private static readonly DateTime MapHorizon = new(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// "Same year, newest added first": the release <b>year</b> decides the order between years, and the time the item
    /// was really added decides the order within a year.
    /// <list type="bullet">
    /// <item>Released this year: Date added = the real time it was added (never before January 1st, never in the future).</item>
    /// <item>Released in an earlier year: the real added time is mapped, in order, into that year, so items added more
    /// recently come first among items from the same year, and all of them stay below newer years.</item>
    /// </list>
    /// </summary>
    /// <param name="currentDateAdded">Current DateCreated.</param>
    /// <param name="addedTime">When the item was really added (Jellyfin's own date, from the backup if the plugin changed it).</param>
    /// <param name="releaseDate">Air/release date (only its year is used).</param>
    /// <param name="utcNow">Current time (UTC).</param>
    /// <returns>The new date, or <c>null</c> if nothing should change.</returns>
    public static DateTime? CalculateYearOrdered(DateTime currentDateAdded, DateTime addedTime, DateTime? releaseDate, DateTime utcNow)
    {
        if (!releaseDate.HasValue)
        {
            return null;
        }

        var release = AsUtc(releaseDate.Value);
        var now = AsUtc(utcNow);
        if (release < MinimumSaneDate || release.Year > now.Year)
        {
            // Unknown or a future year: keep Jellyfin's date.
            return null;
        }

        var added = AsUtc(addedTime);
        DateTime target;
        if (release.Year == now.Year)
        {
            var startOfYear = new DateTime(now.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            target = added < startOfYear ? startOfYear : added > now ? now : added;
        }
        else
        {
            target = YearSlot(release.Year, added);
        }

        if ((target - AsUtc(currentDateAdded)).Duration() < Tolerance)
        {
            return null;
        }

        return target;
    }

    /// <summary>Maps an added time, keeping the order, to a moment inside <paramref name="year"/>.</summary>
    public static DateTime YearSlot(int year, DateTime addedTime)
    {
        var start = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var span = start.AddYears(1) - start - TimeSpan.FromSeconds(1);
        var t = AsUtc(addedTime);
        if (t < MapEpoch)
        {
            t = MapEpoch;
        }
        else if (t > MapHorizon)
        {
            t = MapHorizon;
        }

        var fraction = (t - MapEpoch).Ticks / (double)(MapHorizon - MapEpoch).Ticks;
        return DateTime.SpecifyKind(start + TimeSpan.FromTicks((long)(span.Ticks * fraction)), DateTimeKind.Utc);
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
