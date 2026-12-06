namespace Application.Services;

internal static class ReportCalendar
{
    private static readonly TimeZoneInfo Kyiv = ResolveKyivTimeZone();

    private static TimeZoneInfo ResolveKyivTimeZone()
    {
        string[] candidateIds = ["Europe/Kyiv", "Europe/Kiev", "FLE Standard Time"];
        foreach (string id in candidateIds)
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? tz))
            {
                return tz;
            }
        }
        throw new TimeZoneNotFoundException("Unable to resolve Kyiv time zone from system.");
    }

    public static DateTime InKyiv(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Kyiv);
    public static DateTime ToUtc(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), Kyiv);

    public static DateTime? Start(DateTime? value, bool kyiv) => value is { } date
        ? kyiv ? ToUtc(DateOnly.FromDateTime(date)) : DateTime.SpecifyKind(date.Date, DateTimeKind.Utc)
        : null;
}
