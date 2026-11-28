using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;

namespace SkiLinesModding;

internal static class EditorReliefPlaces
{
    internal const int Limit = 5;
    internal const int MaxQueryLength = 100;

    internal readonly struct Result
    {
        internal readonly string Name, Context;
        internal readonly double Latitude, Longitude;

        internal Result(string name, string context, double latitude, double longitude)
        {
            Name = name;
            Context = context;
            Latitude = latitude;
            Longitude = longitude;
        }
    }

    internal static bool TryCoordinates(string text, out double latitude, out double longitude)
    {
        var parts = text.Trim().Split(new[] { ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1) parts = parts[0].Split(',');
        latitude = longitude = 0;
        return parts.Length == 2
            && double.TryParse(parts[0].TrimEnd(',').Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)
            && double.TryParse(parts[1].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out longitude)
            && IsValid(latitude, longitude);
    }

    private static bool IsValid(double latitude, double longitude) => Math.Abs(latitude) <= 85 && Math.Abs(longitude) <= 180;

    internal static UnityWebRequest Request(string query, string locale)
    {
        var url = $"https://photon.komoot.io/api/?q={Uri.EscapeDataString(query)}&limit={Limit}";
        var request = UnityWebRequest.Get(url);
        request.SetRequestHeader("Accept", "application/json");
        request.SetRequestHeader("Accept-Language", locale == "zh-Hans" ? "zh-CN" : locale);
        request.timeout = 10;
        return request;
    }

    internal static Result[] Parse(string json)
    {
        if (JObject.Parse(json)["features"] is not JArray features) throw new FormatException("Invalid Photon response");
        var results = new List<Result>(Limit);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var feature in features.OfType<JObject>())
        {
            if (feature["geometry"]?["coordinates"] is not JArray point || point.Count != 2 ||
                feature["properties"] is not JObject properties ||
                !TryNumber(point[0], out double longitude) || !TryNumber(point[1], out double latitude) ||
                !IsValid(latitude, longitude) || string.IsNullOrWhiteSpace((string)properties["name"]))
                continue;
            string name = SingleLine((string)properties["name"]);
            var context = new[] { (string)properties["city"], (string)properties["state"], (string)properties["country"] }
                .Where(value => !string.IsNullOrWhiteSpace(value) && !string.Equals(value, name, StringComparison.OrdinalIgnoreCase))
                .Select(SingleLine).Distinct(StringComparer.OrdinalIgnoreCase);
            string details = string.Join(" · ", context);
            if (!seen.Add(name + "\n" + details)) continue;
            results.Add(new Result(name, details, latitude, longitude));
            if (results.Count == Limit) break;
        }
        return results.ToArray();
    }

    private static string SingleLine(string text) => text.Trim().Replace('\n', ' ').Replace('\r', ' ');
    private static bool TryNumber(JToken token, out double number)
        => double.TryParse(token.ToString(Newtonsoft.Json.Formatting.None), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
}
