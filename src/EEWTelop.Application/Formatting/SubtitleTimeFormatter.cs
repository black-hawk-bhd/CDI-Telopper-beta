using System.Globalization;

namespace EEWTelop.Application.Formatting;

public static class SubtitleTimeFormatter
{
    private static readonly TimeSpan JapanStandardTimeOffset = TimeSpan.FromHours(9);

    internal static DateTimeOffset ToJapanTime(DateTimeOffset value) => value.ToOffset(JapanStandardTimeOffset);

    public static string FormatJapanTime(DateTimeOffset value, bool use12HourTime) =>
        Format(ToJapanTime(value), use12HourTime);

    public static string Format(DateTimeOffset localTime, bool use12HourTime, bool includeMinutes = true)
    {
        if (!use12HourTime)
        {
            return localTime.ToString(includeMinutes ? "HH時mm分" : "HH時", CultureInfo.InvariantCulture);
        }

        string period = localTime.Hour < 12 ? "午前" : "午後";
        int hour = localTime.Hour % 12;
        return includeMinutes
            ? string.Create(CultureInfo.InvariantCulture, $"{period}{hour}時{localTime.Minute:00}分")
            : string.Create(CultureInfo.InvariantCulture, $"{period}{hour}時");
    }
}
