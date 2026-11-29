using System.Globalization;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Widgets;

/// <summary>One day's opening hours, in minutes after local midnight (<see cref="Closes"/> may be 1440, end of day).</summary>
public sealed record BusinessDay(DayOfWeek Day, int Opens, int Closes)
{
    public string OpensText => WeeklyHours.FormatMinutes(Opens);

    public string ClosesText => WeeklyHours.FormatMinutes(Closes);
}

/// <summary>
/// When a widget's team answers (Phase 56): at most one interval per weekday in the widget's time
/// zone; days without an interval are closed. Stored compactly as <c>mon=09:00-17:00,tue=…</c>.
/// </summary>
public sealed class WeeklyHours
{
    private static readonly string[] Codes = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    private WeeklyHours(IReadOnlyList<BusinessDay> days) => Days = days;

    /// <summary>Open days, Monday first.</summary>
    public IReadOnlyList<BusinessDay> Days { get; }

    /// <summary>Builds the week from <c>HH:mm</c> times (<c>24:00</c> allowed as a closing time).</summary>
    public static WeeklyHours Create(IEnumerable<(DayOfWeek Day, string Opens, string Closes)> days)
    {
        var list = new List<BusinessDay>();
        foreach (var (day, opens, closes) in days ?? [])
        {
            if (!Enum.IsDefined(day) || list.Any(d => d.Day == day))
            {
                throw Invalid();
            }

            var from = ParseMinutes(opens);
            var to = ParseMinutes(closes);
            if (from >= to || from >= 1440)
            {
                throw Invalid();
            }

            list.Add(new BusinessDay(day, from, to));
        }

        if (list.Count == 0)
        {
            throw new DomainRuleException("widget_business_hours_empty", "Choose at least one open day.");
        }

        return new WeeklyHours(list.OrderBy(d => ((int)d.Day + 6) % 7).ToList());
    }

    public static WeeklyHours Parse(string stored)
    {
        var days = new List<(DayOfWeek, string, string)>();
        foreach (var part in (stored ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var (code, range) = (part.Split('=')[0], part.Split('=').ElementAtOrDefault(1) ?? string.Empty);
            var index = Array.IndexOf(Codes, code);
            var times = range.Split('-');
            if (index < 0 || times.Length != 2)
            {
                throw Invalid();
            }

            days.Add(((DayOfWeek)index, times[0], times[1]));
        }

        return Create(days);
    }

    public string Serialize() => string.Join(',', Days.Select(d => $"{Codes[(int)d.Day]}={d.OpensText}-{d.ClosesText}"));

    /// <summary>Whether <paramref name="nowUtc"/> falls inside the hours, read in <paramref name="zone"/>.</summary>
    public bool IsOpen(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(nowUtc, zone);
        var minute = (local.Hour * 60) + local.Minute;
        return Days.Any(d => d.Day == local.DayOfWeek && d.Opens <= minute && minute < d.Closes);
    }

    /// <summary>The next opening after <paramref name="nowUtc"/> (within a week), or null when open now.</summary>
    public DateTimeOffset? NextOpening(DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        if (IsOpen(nowUtc, zone))
        {
            return null;
        }

        var today = TimeZoneInfo.ConvertTime(nowUtc, zone).Date;
        for (var offset = 0; offset <= 7; offset++)
        {
            var date = today.AddDays(offset);
            if (Days.FirstOrDefault(d => d.Day == date.DayOfWeek) is not { } day)
            {
                continue;
            }

            var local = DateTime.SpecifyKind(date.AddMinutes(day.Opens), DateTimeKind.Unspecified);
            while (zone.IsInvalidTime(local))
            {
                local = local.AddMinutes(30); // opening falls in a daylight-saving gap
            }

            var opening = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
            if (opening > nowUtc)
            {
                return opening;
            }
        }

        return null;
    }

    public static string FormatMinutes(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    private static int ParseMinutes(string? text)
    {
        if (text is { Length: 5 } && text[2] == ':'
            && int.TryParse(text.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            && int.TryParse(text.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            && minutes < 60 && (hours < 24 || (hours == 24 && minutes == 0)))
        {
            return (hours * 60) + minutes;
        }

        throw Invalid();
    }

    private static DomainRuleException Invalid() =>
        new("widget_business_hours_invalid", "Enter opening hours like 09:00-17:00, closing after opening, once per day.");
}
