namespace WpfClient.Models;

/// <summary>The app shows every date in Kyiv time, like the server's reports and PDFs.</summary>
public static class KyivTime
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");

    /// <summary>Converts a UTC or local API time to Kyiv time. An unspecified time is taken as already in Kyiv.</summary>
    public static DateTime From(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? value : TimeZoneInfo.ConvertTime(value, Zone);

    public static DateTime Today => TimeZoneInfo.ConvertTime(DateTime.UtcNow, Zone).Date;
}
