using System.Globalization;

namespace VeloMediator.EntityFrameworkCore;

/// <summary>
/// The five fields of a cron expression in one time zone: minute, hour, day of the month, month, day of the week. Written for this package,
/// so that the outbox brings no further dependency (ADR 0026).
/// </summary>
internal sealed class CronSchedule
{
    private static readonly string[] s_months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];
    private static readonly string[] s_days = ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"];

    // 29 February is up to 8 years away, around a year such as 2100.
    private const int MaxDays = (366 * 8) + 1;

    private readonly bool[] _minutes;
    private readonly bool[] _hours;
    private readonly bool[] _days;
    private readonly bool[] _months;
    private readonly bool[] _weekdays;
    private readonly bool _eitherDay;
    private readonly bool _everyHour;
    private readonly TimeZoneInfo _zone;

    /// <exception cref="ArgumentException">The expression is not valid, or no day fulfills it.</exception>
    public CronSchedule(string expression, TimeZoneInfo zone)
    {
        _zone = zone;
        var fields = expression.Trim().ToUpperInvariant() switch
        {
            "@HOURLY" => ["0", "*", "*", "*", "*"],
            "@DAILY" => ["0", "0", "*", "*", "*"],
            "@WEEKLY" => ["0", "0", "*", "*", "0"],
            "@MONTHLY" => ["0", "0", "1", "*", "*"],
            "@YEARLY" => ["0", "0", "1", "1", "*"],
            var text => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
        };
        if (fields.Length != 5)
        {
            throw Invalid(expression, "it needs five fields: minute, hour, day of the month, month, day of the week");
        }

        _minutes = Parse(expression, fields[0], 0, 59, []);
        _hours = Parse(expression, fields[1], 0, 23, []);
        _days = Parse(expression, fields[2], 1, 31, []);
        _months = Parse(expression, fields[3], 1, 12, s_months);
        _weekdays = Parse(expression, fields[4], 0, 7, s_days);
        _weekdays[0] |= _weekdays[7]; // both are Sunday

        // The old rule of cron: with a condition on both, one of them is enough.
        _eitherDay = fields[2][0] != '*' && fields[4][0] != '*';
        _everyHour = Array.TrueForAll(_hours, static h => h);
        if (Next(DateTimeOffset.UnixEpoch) is null)
        {
            throw Invalid(expression, "there is no such day");
        }
    }

    /// <summary>
    /// The first time after the given one, in UTC. When the clock moves forward over a time, that run is as much later as the clock was
    /// moved. When an hour comes twice, a run belongs to the first one, except for schedules of every hour, which simply go on.
    /// </summary>
    public DateTimeOffset? Next(DateTimeOffset after)
    {
        // A day earlier, because a time that does not exist can move over midnight.
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, _zone).DateTime).AddDays(-1);
        for (var i = 0; i < MaxDays; i++, day = day.AddDays(1))
        {
            if (Matches(day) && Times(day).Where(t => t > after).Order().Select(static t => (DateTimeOffset?)t).FirstOrDefault() is { } next)
            {
                return next;
            }
        }

        return null;
    }

    private bool Matches(DateOnly day)
    {
        var (date, weekday) = (_days[day.Day], _weekdays[(int)day.DayOfWeek]);
        return _months[day.Month] && (_eitherDay ? date || weekday : date && weekday);
    }

    private IEnumerable<DateTimeOffset> Times(DateOnly day)
    {
        for (var minute = 0; minute < 24 * 60; minute++)
        {
            if (!_hours[minute / 60] || !_minutes[minute % 60])
            {
                continue;
            }

            var local = day.ToDateTime(new TimeOnly(minute / 60, minute % 60));
            if (_zone.IsAmbiguousTime(local))
            {
                var offsets = _zone.GetAmbiguousTimeOffsets(local);
                yield return Utc(local, offsets.Max());
                if (_everyHour)
                {
                    yield return Utc(local, offsets.Min());
                }
            }
            else if (!_everyHour || !_zone.IsInvalidTime(local))
            {
                yield return Utc(local, _zone.GetUtcOffset(local)); // for a time that does not exist, the offset before the change
            }
        }

        static DateTimeOffset Utc(DateTime local, TimeSpan offset) => new(local - offset, TimeSpan.Zero);
    }

    private static bool[] Parse(string expression, string field, int min, int max, string[] names)
    {
        var result = new bool[max + 1];
        foreach (var part in field.Split(','))
        {
            var step = part.Split('/');
            var range = step[0].Split('-');
            var every = step.Length == 1 ? 1 : step.Length == 2 && int.TryParse(step[1], NumberStyles.None, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : throw Bad(part);
            var (from, to) = step[0] == "*" ? (min, max)
                : range.Length == 1 ? (Number(range[0]), step.Length == 2 ? max : Number(range[0])) // 5/10 means from 5 on
                : range.Length == 2 ? (Number(range[0]), Number(range[1]))
                : throw Bad(part);
            if (from > to)
            {
                throw Bad(part);
            }

            for (var i = from; i <= to; i += every)
            {
                result[i] = true;
            }
        }

        return result;

        int Number(string text)
            => Array.IndexOf(names, text) is >= 0 and var index ? index + min
                : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max ? number
                : throw Bad(text);

        ArgumentException Bad(string part) => Invalid(expression, $"'{part}' is not possible in a field from {min} to {max}");
    }

    private static ArgumentException Invalid(string expression, string reason) => new($"The schedule '{expression}' is not valid: {reason}.", nameof(expression));
}
