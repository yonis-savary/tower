using System.Globalization;
using Cube.Data;

namespace App.Requests.Rules;

// An instant validated by Param.Datetime(): RFC 3339 with its offset, or yyyy-MM-dd HH:mm:ss in the application timezone
public static class Instant
{
    public static DateTime ToUniversalTime(string value) =>
        value.Contains('T', StringComparison.OrdinalIgnoreCase)
            ? DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).UtcDateTime
            : DateTimeConfiguration.Resolve()
                .ToUniversalTime(DateTime.ParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));


    public static DateTime ToMinute(DateTime moment) =>
        new(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, 0, moment.Kind);
}
