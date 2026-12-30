using System.Globalization;

namespace VeloMediator.EntityFrameworkCore.Tests;

public sealed class CronScheduleTests
{
    private static string Next(string expression, string after, string zone = "UTC", int count = 1)
    {
        var schedule = new CronSchedule(expression, TimeZoneInfo.FindSystemTimeZoneById(zone));
        var time = DateTimeOffset.Parse(after, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        List<string> all = [];
        for (var i = 0; i < count; i++)
        {
            time = schedule.Next(time)!.Value;
            all.Add(time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        }

        return string.Join(", ", all);
    }

    [Theory]
    [InlineData("0 2 * * *", "2026-01-01 01:59:59", "2026-01-01 02:00")]
    [InlineData("0 2 * * *", "2026-01-01 02:00", "2026-01-02 02:00")]
    [InlineData("*/15 8-17 * * MON-FRI", "2026-01-02 17:45", "2026-01-05 08:00")] // Friday evening
    [InlineData("5/20 * * * *", "2026-01-01 00:06", "2026-01-01 00:25")]
    [InlineData("0 0 1,15 jan,JUL *", "2026-01-15 00:00", "2026-07-01 00:00")]
    [InlineData("0 0 * * 7", "2026-01-01 00:00", "2026-01-04 00:00")]
    [InlineData("0 0 * * 0", "2026-01-01 00:00", "2026-01-04 00:00")]
    [InlineData("0 0 13 * FRI", "2026-01-01 00:00", "2026-01-02 00:00")] // either of both
    [InlineData("0 0 */2 * FRI", "2026-01-01 00:00", "2026-01-09 00:00")] // a star is no condition of its own, so both
    [InlineData("0 0 29 2 *", "2096-03-01 00:00", "2104-02-29 00:00")] // 2100 has none
    [InlineData("0 0 31 * *", "2026-01-31 00:00", "2026-03-31 00:00")]
    [InlineData("10-30/10 5 * * *", "2026-01-01 05:10", "2026-01-01 05:20")]
    [InlineData("@hourly", "2026-01-01 05:10", "2026-01-01 06:00")]
    [InlineData("@daily", "2026-01-01 05:10", "2026-01-02 00:00")]
    [InlineData("@weekly", "2026-01-01 05:10", "2026-01-04 00:00")]
    [InlineData("@monthly", "2026-01-01 05:10", "2026-02-01 00:00")]
    [InlineData("@yearly", "2026-01-01 05:10", "2027-01-01 00:00")]
    public void The_next_time(string expression, string after, string expected) => Assert.Equal(expected, Next(expression, after));

    [Fact]
    public void A_time_belongs_to_its_zone() => Assert.Equal("2026-06-01 23:00", Next("0 2 * * *", "2026-06-01 00:00", "Europe/Istanbul"));

    // In Berlin, 2026-03-29 02:00 is followed by 03:00, and 2026-10-25 03:00 by 02:00.
    [Theory]
    [InlineData("30 2 * * *", "2026-03-28 02:00", "2026-03-29 01:30, 2026-03-30 00:30")] // 03:30 summer time
    [InlineData("30 2 * * *", "2026-10-24 12:00", "2026-10-25 00:30, 2026-10-26 01:30")] // only the first 02:30
    [InlineData("30 * * * *", "2026-03-29 00:00", "2026-03-29 00:30, 2026-03-29 01:30, 2026-03-29 02:30")]
    [InlineData("30 * * * *", "2026-10-25 00:00", "2026-10-25 00:30, 2026-10-25 01:30, 2026-10-25 02:30")]
    public void When_the_clock_changes(string expression, string after, string expected)
        => Assert.Equal(expected, Next(expression, after, "Europe/Berlin", expected.Split(", ").Length));

    [Theory]
    [InlineData("")]
    [InlineData("* * * *")]
    [InlineData("* * * * * *")]
    [InlineData("60 * * * *")]
    [InlineData("* 24 * * *")]
    [InlineData("* * 0 * *")]
    [InlineData("* * * 13 *")]
    [InlineData("* * * * 8")]
    [InlineData("*/0 * * * *")]
    [InlineData("*/ * * * *")]
    [InlineData("5-1 * * * *")]
    [InlineData("1-2-3 * * * *")]
    [InlineData("-1 * * * *")]
    [InlineData("1, * * * *")]
    [InlineData("x * * * *")]
    [InlineData("0 0 31 2 *")]
    [InlineData("0 0 L * *")]
    public void A_wrong_expression_is_refused(string expression) => Assert.Throws<ArgumentException>(() => new CronSchedule(expression, TimeZoneInfo.Utc));
}
