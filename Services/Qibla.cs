namespace Dockhaven.Services;

/// <summary>The direction of the Kaaba (Mecca) from a place, as a compass bearing in degrees clockwise from true north.</summary>
internal static class Qibla
{
    private const double KaabaLatitude = 21.422487;
    private const double KaabaLongitude = 39.826206;

    public static double Bearing(double latitude, double longitude)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var from = Rad(latitude);
        var to = Rad(KaabaLatitude);
        var delta = Rad(KaabaLongitude - longitude);
        var y = Math.Sin(delta) * Math.Cos(to);
        var x = Math.Cos(from) * Math.Sin(to) - Math.Sin(from) * Math.Cos(to) * Math.Cos(delta);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    /// <summary>The compass point of a bearing, in Arabic or English ("جنوب غرب" / "SW").</summary>
    public static string Direction(double bearing, bool arabic)
    {
        string[] english = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        string[] arabicNames = ["شمال", "شمال شرق", "شرق", "جنوب شرق", "جنوب", "جنوب غرب", "غرب", "شمال غرب"];
        var index = (int)Math.Round(bearing / 45) % 8;
        return (arabic ? arabicNames : english)[index];
    }

    public static string Describe(double bearing, bool arabic) =>
        TimeFormat.Digits($"{(arabic ? "القبلة" : "Qibla")} {Math.Round(bearing):0}° {Direction(bearing, arabic)}");
}
