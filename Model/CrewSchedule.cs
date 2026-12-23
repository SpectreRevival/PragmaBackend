using System.Globalization;

namespace Model;

// The recorded dates of the game are all a Tuesday at 09:00, so a crew week is taken to start then, in UTC.
public static class CrewSchedule
{
    /// <summary>When the week of this moment started. It is the week_start of its row in past_crews.</summary>
    public static DateTimeOffset WeekStart(DateTimeOffset now)
    {
        DateTime utc = now.UtcDateTime;
        DateTime start = utc.Date.AddDays(-(((int)utc.DayOfWeek - (int)DayOfWeek.Tuesday + 7) % 7)).AddHours(9);
        return new DateTimeOffset(start > utc ? start.AddDays(-7) : start, TimeSpan.Zero);
    }

    /// <summary>The next weekly automation, as the game is sent it.</summary>
    public static string NextAutomationDate(DateTimeOffset now)
    {
        return WeekStart(now).AddDays(7).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
    }
}
