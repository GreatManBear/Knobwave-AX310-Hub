using System.Globalization;
namespace Knobwave;

/// Units and clock the way this PC's region writes them.
public static class Local
{
    public static bool Fahrenheit => Config.Current.Units.ToLowerInvariant() switch { "f" or "imperial" => true, "c" or "metric" => false, _ => RegionInfo.CurrentRegion.TwoLetterISORegionName is "US" or "BS" or "BZ" or "KY" or "PW" or "LR" };
    /// From Celsius.
    public static string Degrees(object celsius) => $"{(Fahrenheit ? (double)celsius * 9 / 5 + 32 : (double)celsius):0}°";
    /// "Wed, Dec 23" or "Wed, 23 Dec", in the order this region uses.
    public static string Day(DateTime t) => t.ToString("ddd, " + DateTimeFormatInfo.CurrentInfo.MonthDayPattern.Replace("MMMM", "MMM"));
    public static string BigClock(DateTime t) => t.ToString(DateTimeFormatInfo.CurrentInfo.ShortTimePattern.Contains('H') ? "H:mm" : "h:mm");
}
