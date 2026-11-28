using System;
using System.Globalization;
using System.Linq;
using SkiLines;

namespace SkiLinesModding;

internal static class EditorReliefContours
{
    internal const string AttributionUrl = "https://github.com/tilezen/joerd/blob/master/docs/attribution.md";
    private const string NativeWorkshop = "Ski Lines Workshop";

    internal static int ReadInterval(string description)
        => TryReadFooter(description?.TrimEnd() ?? "", out _, out int interval, out _) ? interval : 0;

    private static string[] CreditFields(string description)
    {
        string text = description?.TrimEnd() ?? "";
        if (!TryReadFooter(text, out int start, out _, out _)) return Array.Empty<string>();
        return text.Substring(start, text.IndexOf('\n', start) - start).Split(new[] { " · " }, StringSplitOptions.None);
    }

    internal static bool SnowDisabled(string description) => CreditFields(description).Contains("snow-off");

    internal static bool TryReadExtent(string description, out ReliefExtent extent)
    {
        extent = default;
        var fields = CreditFields(description);
        if (fields.Length < 4 || !fields[3].EndsWith(" m", StringComparison.Ordinal)) return false;
        var centre = fields[1].Split(',');
        var size = fields[3].Substring(0, fields[3].Length - 2).Split('×');
        bool Number(string value, out double result) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
            && !double.IsNaN(result) && !double.IsInfinity(result);
        if (centre.Length != 2 || size.Length != 2 || !Number(centre[0], out double lat)
            || !Number(centre[1], out double lon) || Math.Abs(lat) > 85.052 || Math.Abs(lon) > 180
            || !Number(size[0], out double width) || !Number(size[1], out double height)
            || height < 49.99 || Math.Abs(width - height * ReliefExtent.Aspect) > .04) return false;
        double angle = 0;
        string rotation = fields.FirstOrDefault(f => f.StartsWith("rot=", StringComparison.Ordinal));
        if (rotation != null && (!Number(rotation.Substring(4), out angle) || Math.Abs(angle) > 180)) return false;
        double mercatorWidth = width / (ReliefExtent.WorldCircumference * Math.Cos(lat * Math.PI / 180));
        if (mercatorWidth > 1) return false;
        extent = ReliefExtent.FromCenter(lat, lon, mercatorWidth, ReliefExtent.Aspect, angle, constrainCenter: false);
        return true;
    }

    internal static int? ReadSnowline(string description)
    {
        string text = description?.TrimEnd() ?? "";
        if (!TryReadFooter(text, out int start, out _, out _)) return null;
        const string marker = " · snowline=";
        string line = text.Substring(start, text.IndexOf('\n', start) - start);
        int at = line.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return null;
        at += marker.Length;
        int end = line.IndexOf(" · ", at, StringComparison.Ordinal);
        return end > at && int.TryParse(line.Substring(at, end - at), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int meters) ? meters : null;
    }

    internal static bool HasAuthoredSnow(string description)
    {
        string text = description?.TrimEnd() ?? "";
        return TryReadFooter(text, out int start, out _, out _) && HasAuthoredSnow(text, start);
    }

    internal static string SetAuthoredSnow(string description, bool authored)
    {
        string text = description?.TrimEnd() ?? "";
        if (!TryReadFooter(text, out int start, out _, out _) || HasAuthoredSnow(text, start) == authored) return description;
        int end = text.IndexOf('\n', start);
        if (authored) return text.Insert(end, AuthoredSnowSuffix());
        int suffix = text.LastIndexOf(" · ", end - 1, end - start, StringComparison.Ordinal);
        return text.Remove(suffix, end - suffix);
    }

    private static bool HasAuthoredSnow(string text, int start)
    {
        string line = text.Substring(start, text.IndexOf('\n', start) - start);
        return EditorReliefLocale.Codes.Any(locale => line.EndsWith(
            " · " + EditorReliefLocale.ForLocale(ReliefText.AuthoredSnow, locale), StringComparison.Ordinal));
    }

    private static string AuthoredSnowSuffix() => " · " + EditorReliefLocale.Get(ReliefText.AuthoredSnow);

    internal static string ReadFooter(string description)
    {
        string text = description?.TrimEnd() ?? "";
        return TryReadFooter(text, out int start, out _, out _) ? text.Substring(start) : null;
    }

    internal static string WithFooter(string description, string footer)
    {
        string body = RemoveAttribution(description) ?? "";
        if (footer == null) return body;
        return body.Length == 0 ? footer : body.TrimEnd() + "\n\n" + footer;
    }

    internal static string RemoveAttribution(string description)
    {
        string text = (description ?? "").TrimEnd();
        bool removed = false;
        while (TryReadFooter(text, out int start, out _, out _))
        {
            removed = true;
            text = text.Substring(0, start).TrimEnd();
        }
        return removed ? text : description;
    }

    internal static bool CanGenerateSnow(string description, bool[] mask)
    {
        if (HasAuthoredSnow(description)) return false;
        string text = description?.TrimEnd() ?? "";
        if (mask != null && TryReadFooter(text, out int start, out _, out _))
        {
            string credit = text.Substring(start, text.IndexOf('\n', start) - start);
            if (credit.Contains(" · snow=")) return credit.EndsWith(" · " + EditorReliefSnow.Stamp(mask), StringComparison.Ordinal);
        }
        return mask == null || !mask.Any(cell => cell);
    }

    internal static string SaveAttribution(string description, ReliefExtent extent, ReliefAltitudeRange altitude, string snowStamp, bool importForest, int? snowline = null, bool snowOff = false)
    {
        string text = description?.TrimEnd() ?? "";
        bool forestCredit = importForest || text.Contains(EditorReliefForest.Credit);
        text = RemoveAttribution(text);
        string coordinates = FormattableString.Invariant($"{extent.Latitude:F8}, {extent.Longitude:F8}");
        string dimensions = FormattableString.Invariant($"{extent.WidthMeters:F2} × {extent.HeightMeters:F2} m");
        var footer = EditorReliefLocale.Format(ReliefText.MapDescription, coordinates, ReliefMath.Spacing(extent)) + " · " + dimensions
            + FormattableString.Invariant($" · rot={extent.Angle:R}")
            + (snowOff ? " · snow-off" : "")
            + (forestCredit ? " · " + EditorReliefForest.Credit : "")
            + (snowline.HasValue ? " · snowline=" + snowline.Value.ToString(CultureInfo.InvariantCulture) : "")
            + (snowStamp == null ? "" : " · " + snowStamp)
            + (snowStamp == null ? AuthoredSnowSuffix() : "")
            + "\n" + AltitudeLine(altitude) + "\n" + NativeWorkshop + "\n" + AttributionUrl;
        return text.Length == 0 ? footer : text + "\n\n" + footer;
    }

    private static string AltitudeLine(ReliefAltitudeRange altitude)
        => FormattableString.Invariant($"{EditorReliefLocale.Get(ReliefText.AltitudeRange)} · {altitude.Minimum:R} – {altitude.Maximum:R} m");

    private static bool TryReadFooter(string text, out int start, out int interval, out ReliefAltitudeRange altitude)
    {
        start = interval = 0;
        altitude = default;
        if (!text.EndsWith("\n" + AttributionUrl, StringComparison.Ordinal)) return false;
        int separator = text.LastIndexOf("\n\n", StringComparison.Ordinal);
        start = separator < 0 ? 0 : separator + 2;
        var lines = text.Substring(start).Split('\n');
        if (lines.Length < 2 || lines.Length > 5 || !lines[0].Contains("Mapzen Terrain Tiles ·")) return false;
        int settings = lines.Length - 2;
        if (settings > 0 && lines[settings] == NativeWorkshop) settings--;
        if (settings > 0 && TryReadAltitudeLine(lines[settings], out altitude)) settings--;
        if (settings == 0) return true;
        if (settings != 1) return false;

        int valueStart = lines[1].LastIndexOf(" · ", StringComparison.Ordinal);
        int units = lines[1].LastIndexOf(' ');
        if (valueStart < 0 || units <= valueStart + 3) return false;
        if (!int.TryParse(lines[1].Substring(valueStart + 3, units - valueStart - 3), NumberStyles.None,
                CultureInfo.InvariantCulture, out interval) || interval < 25 || interval > 25000 || interval % 25 != 0) return false;
        return HasLocalizedLabel(lines[1], ReliefText.Contours);
    }

    private static bool TryReadAltitudeLine(string line, out ReliefAltitudeRange altitude)
    {
        altitude = default;
        if (!line.EndsWith(" m", StringComparison.Ordinal) || !HasLocalizedLabel(line, ReliefText.AltitudeRange)) return false;
        int start = line.IndexOf(" · ", StringComparison.Ordinal) + 3;
        int separator = line.IndexOf(" – ", start, StringComparison.Ordinal);
        if (separator < 0 || separator + 5 >= line.Length ||
            !float.TryParse(line.Substring(start, separator - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var min) ||
            !float.TryParse(line.Substring(separator + 3, line.Length - separator - 5), NumberStyles.Float, CultureInfo.InvariantCulture, out var max))
            return false;
        altitude = new ReliefAltitudeRange(min, max);
        return altitude.IsValid;
    }

    private static bool HasLocalizedLabel(string line, ReliefText label)
        => EditorReliefLocale.Codes.Any(locale => line.StartsWith(EditorReliefLocale.ForLocale(label, locale) + " · ", StringComparison.Ordinal));

}
