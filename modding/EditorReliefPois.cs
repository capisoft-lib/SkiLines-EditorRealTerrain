using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SkiLines;
using UnityEngine;

namespace SkiLinesModding;

// Store the geographic response. Rotation, cropping and placement are repeated for each map.
internal sealed class ReliefPoiArea
{
    private const string CachePrefix = "v4_";
    internal static readonly string[] LiftTypes = { "cable_car", "gondola", "mixed_lift", "chair_lift", "drag_lift",
        "t-bar", "j-bar", "platter", "rope_tow", "magic_carpet" };
    private static readonly string LiftWays = "way[aerialway~\"^(" + string.Join("|", LiftTypes) + ")$\"]";
    private readonly string bounds;
    internal string BoundsText => bounds;
    private readonly double[] edges;
    internal readonly string CacheName;

    internal ReliefPoiArea(ReliefExtent selection)
    {
        var box = selection.Bounds();
        double Latitude(double y) => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) * 180 / Math.PI;
        // Outward rounding lets a second drag over the same resort share a download.
        edges = new[] {
            Math.Floor(Latitude(box.Y + box.Height) * 50), Math.Floor((box.X * 360 - 180) * 50),
            Math.Ceiling(Latitude(box.Y) * 50), Math.Ceiling(((box.X + box.Width) * 360 - 180) * 50)
        };
        bounds = string.Join(",", edges.Select(x => (x / 50).ToString("0.00", CultureInfo.InvariantCulture)));
        CacheName = CachePrefix + bounds.Replace(',', '_') + ".json";
    }

    internal string Query()
    {
        string[] filters = { "[natural=peak]", "[tourism~\"^(viewpoint|alpine_hut|wilderness_hut)$\"]",
            "[amenity~\"^(restaurant|cafe|bar|pub)$\"]", "[emergency=mountain_rescue]", "[\"piste:type\"=snow_park]" };
        string places = string.Concat(filters.Select(f => $"nwr{f}({bounds});"));
        // Include public access just beyond a cached crop. A bounded lookup avoids doing
        // a separate Overpass proximity search around every lift in a large resort.
        const double latitudePad = 650 * 360 / ReliefExtent.WorldCircumference;
        double north = edges[2] / 50, south = edges[0] / 50;
        double longitudePad = latitudePad / Math.Cos(Math.Max(Math.Abs(south), Math.Abs(north)) * Math.PI / 180);
        var accessBounds = FormattableString.Invariant($"{Math.Max(-90, south - latitudePad):F6},{Math.Max(-180, edges[1] / 50 - longitudePad):F6},{Math.Min(90, north + latitudePad):F6},{Math.Min(180, edges[3] / 50 + longitudePad):F6}");
        return $"[out:json][timeout:35];way[\"piste:type\"~\"(^|;)downhill(;|$)\"][area!=yes]({bounds})->.runs;" +
            ".runs out geom;(" + places + ")->.places;nwr.places(around.runs:150);out center;" +
            $"{LiftWays}({bounds});out geom;nwr[aerialway=station]({bounds});out center;" +
            $"(node[place~\"^(town|village|hamlet|suburb)$\"][name]({accessBounds});" +
            $"nwr[amenity=parking][access!~\"^(no|private)$\"]({accessBounds});" +
            $"node[highway=bus_stop]({accessBounds}););out center;";
    }

    internal string ReadCache(string directory)
    {
        string file = Path.Combine(directory, CacheName);
        var cutoff = DateTime.UtcNow.AddDays(-30);
        if (File.Exists(file) && File.GetLastWriteTimeUtc(file) >= cutoff) return File.ReadAllText(file);
        if (!Directory.Exists(directory)) return null;
        // A smaller frame (or a rotation inside the original download) is also a cache hit.
        foreach (var entry in new DirectoryInfo(directory).GetFiles(CachePrefix + "*.json").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (entry.LastWriteTimeUtc < cutoff) continue;
            var parts = Path.GetFileNameWithoutExtension(entry.Name).Substring(CachePrefix.Length).Split('_');
            if (parts.Length != 4) continue;
            var box = new double[4];
            bool valid = true;
            for (int i = 0; i < 4; i++)
                valid &= double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out box[i]);
            if (valid && box[0] <= edges[0] / 50 && box[1] <= edges[1] / 50 &&
                box[2] >= edges[2] / 50 && box[3] >= edges[3] / 50) return File.ReadAllText(entry.FullName);
        }
        return null;
    }

    internal void SaveCache(string directory, string json)
    {
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, CacheName);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        long size = 0;
        int count = 0;
        foreach (var entry in new DirectoryInfo(directory).GetFiles("v?_*.json").Where(f => f.Name.StartsWith("v1_") || f.Name.StartsWith("v2_") || f.Name.StartsWith("v3_") || f.Name.StartsWith(CachePrefix)).OrderByDescending(f => f.LastWriteTimeUtc))
        {
            size += entry.Length;
            if (++count > 16 || size > 32 * 1024 * 1024 || entry.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30)) entry.Delete();
        }
    }
}

internal sealed partial class EditorReliefPois
{
    internal readonly List<AuthoredPoi> Points = new();
    private readonly List<(AuthoredPoi poi, string village, bool hasLocalAccess, int liftRank)> rankedEntrances = new();
    private float stationSpacing = StationSpacing;
    internal readonly List<Vector2[]> Runs = new();

    internal static EditorReliefPois Parse(string json, ReliefExtent extent, float[] meters)
    {
        var root = JObject.Parse(json);
        if (root["remark"] != null || root["elements"] is not JArray elements)
            throw new InvalidDataException("Incomplete Overpass response.");
        var result = new EditorReliefPois();
        float unitsPerMeter = (float)(192 / extent.WidthMeters);
        result.stationSpacing = Math.Max(StationSpacing, 700 * unitsPerMeter);
        var peakNames = new List<(Vector2 position, string name)>();
        var anchors = new List<(Vector2 position, string village)>();
        var upperTerminals = new List<Vector2>();
        var boarding = new List<(Vector2 position, int rank, string name)>();
        var taggedStops = new List<Vector2>();
        var stations = new List<(Vector2 position, string name, bool entry)>();
        foreach (JObject feature in elements)
        {
            if (feature["tags"] is not JObject tags) continue;
            var piste = (string)tags["piste:type"];
            if (feature["geometry"] is JArray geometry && piste?.Split(';').Contains("downhill") == true)
            {
                var ids = (JArray)feature["nodes"];
                if (ids == null || ids.Count < 2 || ids.Count != geometry.Count || (long)ids[0] == (long)ids.Last) continue;
                result.Runs.Add(geometry.Select(point => Project(point, extent)).ToArray());
            }
            string lift = (string)tags["aerialway"];
            if (feature["geometry"] is JArray liftLine && liftLine.Count >= 2 && ReliefPoiArea.LiftTypes.Contains(lift))
            {
                bool reverse = (string)tags["oneway"] == "-1";
                var start = Project(reverse ? liftLine.Last : liftLine.First, extent);
                var end = Project(reverse ? liftLine.First : liftLine.Last, extent);
                var upper = end;
                var lower = start;
                // If both stations are on the DEM, its elevations also resolve reversed bidirectional ways.
                if (Inside(start) && Inside(end) && HeightAt(meters, start) > HeightAt(meters, end))
                    (lower, upper) = (end, start);
                if (Inside(upper) && start != end) upperTerminals.Add(upper);
                int rank = lift switch {
                    "cable_car" or "gondola" or "mixed_lift" => 3, "chair_lift" => 2, _ => 1
                };
                if (start != end && InSuggestionArea(lower)) boarding.Add((lower, rank, (string)tags["name"] ?? ""));
            }
            var coordinate = feature["center"] ?? feature;
            if (coordinate["lat"] == null || coordinate["lon"] == null) continue;
            var point = Project(coordinate, extent);
            string name = (string)tags["name"] ?? "";
            if ((string)tags["place"] is ("village" or "town" or "hamlet" or "suburb") && name.Length > 0) anchors.Add((point, name));
            else if ((string)tags["amenity"] == "parking" || (string)tags["highway"] == "bus_stop") anchors.Add((point, null));
            if (!Inside(point)) continue;
            if ((string)tags["aerialway"] == "station") taggedStops.Add(point);
            if ((string)tags["natural"] == "peak" && name.Length > 0) peakNames.Add((point, name));
            var kind = Kind(tags);
            if (kind == PoiType.Station)
            {
                var access = (string)tags["aerialway:access"];
                if (access == null || access == "entry" || access == "both")
                    stations.Add((point, name, access == "entry" || access == "both"));
            }
            else if (kind.HasValue && InSuggestionArea(point)) result.Add(kind.Value, point, name);
        }
        // Some mapped lifts have no separate station feature at the lower end.
        foreach (var lower in boarding)
            if (!taggedStops.Any(p => Vector2.Distance(p, lower.position) <= 40 * unitsPerMeter))
                stations.Add((lower.position, lower.name, false));

        // An embarkation point is a resort entrance only when visitors can reach it from outside the pistes.
        var entrances = new List<(Vector2 position, string name, string village, float distance, int liftRank, bool entry, bool hasLocalAccess)>();
        foreach (var station in stations)
        {
            if (!InSuggestionArea(station.position)) continue;
            int liftRank = boarding.Where(b => Vector2.Distance(b.position, station.position) <= 40 * unitsPerMeter)
                .Select(b => b.rank).DefaultIfEmpty(0).Max();
            if (!station.entry && liftRank == 0) continue;
            var nearby = anchors.Select(a => (a.village, distance: Vector2.Distance(station.position, a.position) / unitsPerMeter))
                .Where(a => a.distance <= (a.village != null ? 650 : 180))
                .OrderBy(a => a.village == null).ThenBy(a => a.distance).ThenBy(a => a.village, StringComparer.Ordinal).ToList();
            foreach (var access in nearby.Take(1))
                entrances.Add((station.position, station.name, access.village, access.distance, liftRank, station.entry, nearby.Any(a => a.village == null)));
        }
        foreach (var entrance in entrances.OrderByDescending(e => e.liftRank).ThenBy(e => e.village == null).ThenBy(e => e.distance)
            .ThenByDescending(e => e.entry).ThenBy(e => e.position.x).ThenBy(e => e.position.y).ThenBy(e => e.name, StringComparer.Ordinal))
        {
            var poi = result.Add(PoiType.Station, entrance.position, entrance.village ?? entrance.name);
            result.rankedEntrances.Add((poi, entrance.village, entrance.hasLocalAccess, entrance.liftRank));
        }
        int seed = unchecked((int)Math.Round(extent.Latitude * 10000) * 397 ^ (int)Math.Round(extent.Longitude * 10000));
        result.AddTerrainPois(meters, unitsPerMeter, peakNames, upperTerminals, seed);
        return result;
    }

    private static Vector2 Project(JToken point, ReliefExtent extent) => Project((double)point["lat"], (double)point["lon"], extent);

    internal static Vector2 Project(double lat, double lon, ReliefExtent extent)
    {
        double y = (1 - Math.Asinh(Math.Tan(lat * Math.PI / 180)) / Math.PI) / 2;
        var (u, v) = extent.Local((lon + 180) / 360, y);
        return new Vector2((float)(u * 192), (float)((1 - v) * 108));
    }

    private static bool Inside(Vector2 p) => p.x >= 0 && p.x <= 192 && p.y >= 0 && p.y <= 108;

    private static PoiType? Kind(JObject t)
    {
        if ((string)t["aerialway"] == "station") return (string)t["aerialway:access"] == "exit" ? null : PoiType.Station;
        if ((string)t["emergency"] == "mountain_rescue") return PoiType.Rescue;
        if ((string)t["piste:type"] == "snow_park") return PoiType.Snowpark;
        if ((string)t["tourism"] is "alpine_hut" or "wilderness_hut") return PoiType.Refuge;
        if ((string)t["tourism"] == "viewpoint") return PoiType.Viewpoint;
        return (string)t["amenity"] switch {
            "restaurant" => PoiType.Restaurant, "cafe" or "bar" or "pub" => PoiType.Bar, _ => null
        };
    }

    private AuthoredPoi Add(PoiType kind, Vector2 point, string label)
    {
        var poi = new AuthoredPoi { type = kind, worldPosition = point, label = label, spawnDay = 1, spawnHour = 6 };
        Points.Add(poi);
        return poi;
    }

    // Editor coordinates span 192 × 108 regardless of the geographic extent.
    internal const float EdgeInset = 11f;
    private static bool InSuggestionArea(Vector2 p) =>
        p.x >= EdgeInset && p.x <= 192 - EdgeInset && p.y >= EdgeInset && p.y <= 108 - EdgeInset;

    internal const float MinimumSpacing = 8f;
    private const float StationSpacing = 32f;
    private const int MaxStations = 4;

    private static bool IsHospitality(PoiType type) =>
        type is PoiType.Bar or PoiType.Restaurant or PoiType.Refuge;

    internal List<AuthoredPoi> Missing(IEnumerable<AuthoredPoi> existing)
    {
        var placed = existing.Where(p => p != null).ToList();
        var occupied = placed.Select(p => p.worldPosition).ToList();
        var stationPositions = placed.Where(p => p.type == PoiType.Station).Select(p => p.worldPosition).ToList();
        var additions = new List<AuthoredPoi>();
        var summits = placed.Where(p => p.type == PoiType.Summit).Select(p => p.worldPosition).ToList();
        var viewpoints = placed.Where(p => p.type == PoiType.Viewpoint).Select(p => p.worldPosition).ToList();
        // Public stops within 180 m of two bases necessarily fail the 700 m separation.
        // Without independent local access, a village centre can justify just one entrance.
        var villages = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var station in placed.Where(p => p.type == PoiType.Station))
        {
            var mapped = rankedEntrances.FirstOrDefault(e => (e.poi.worldPosition - station.worldPosition).sqrMagnitude < .001f);
            var village = mapped.poi == null ? station.label : mapped.village;
            if (!string.IsNullOrWhiteSpace(village))
                villages[village] = mapped.hasLocalAccess && (!villages.TryGetValue(village, out bool local) || local);
        }
        while (stationPositions.Count < MaxStations)
        {
            var entrance = rankedEntrances.Where(e =>
                (e.village == null || !villages.TryGetValue(e.village, out bool local) || (local && e.hasLocalAccess))
                && Clearance(e.poi, occupied) >= MinimumSpacing * MinimumSpacing
                && Clearance(e.poi, stationPositions) >= stationSpacing * stationSpacing)
                .OrderByDescending(e => e.liftRank)
                .ThenByDescending(e => Clearance(e.poi, stationPositions)).FirstOrDefault();
            if (entrance.poi == null) break;
            if (entrance.village != null) villages[entrance.village] = entrance.hasLocalAccess;
            additions.Add(entrance.poi);
            occupied.Add(entrance.poi.worldPosition);
            stationPositions.Add(entrance.poi.worldPosition);
        }

        foreach (var group in new[] { liftAndPisteSummits, liftSummits, pisteSummits, otherSummits })
        {
            if (summits.Count >= 3) break;
            var eligible = group.Where(peak => occupied.All(p => Vector2.Distance(p, peak.worldPosition) >= MinimumSpacing)
                && summits.All(p => Vector2.Distance(p, peak.worldPosition) >= SummitSpacing)).ToList();
            foreach (var peak in SpacedSummits(eligible, 3 - summits.Count))
            {
                additions.Add(peak);
                occupied.Add(peak.worldPosition);
                summits.Add(peak.worldPosition);
            }
        }

        var candidates = Points.Where(p => !IsHospitality(p.type) && p.type != PoiType.Station && p.type != PoiType.Summit);
        foreach (var candidate in SpreadCandidates(candidates, occupied, viewpoints))
        {
            if (candidate.type == PoiType.Viewpoint) viewpoints.Add(candidate.worldPosition);
            occupied.Add(candidate.worldPosition);
            additions.Add(candidate);
        }
        // Across 13 official maps, 341 other POIs accompany 65 bars, 68 restaurants and 68 huts.
        // Scale the three targets to the rest of this map; keep unavailable categories vacant.
        int otherCount = placed.Count(p => !IsHospitality(p.type) && p.type != PoiType.Other) + additions.Count;
        var services = Points.Where(p => IsHospitality(p.type)).GroupBy(p => p.type)
            .OrderBy(group => group.Count()).ThenBy(group => group.Key);
        foreach (var group in services)
        {
            int weight = group.Key == PoiType.Bar ? 65 : 68;
            int vanillaMax = group.Key == PoiType.Restaurant ? 6 : 7;
            int target = Mathf.Clamp(Mathf.RoundToInt(otherCount * weight / 341f), 1, vanillaMax);
            int remaining = target - placed.Count(p => p.type == group.Key);
            foreach (var option in SpreadCandidates(group, occupied, viewpoints).Take(Math.Max(0, remaining)))
            {
                occupied.Add(option.worldPosition);
                additions.Add(option);

            }
        }
        return OrderForSlider(additions, placed);
    }

    private static float Clearance(AuthoredPoi poi, List<Vector2> positions)
    {
        float nearest = float.PositiveInfinity;
        foreach (var point in positions)
            nearest = Math.Min(nearest, (poi.worldPosition - point).sqrMagnitude);
        return nearest;
    }

    private IEnumerable<AuthoredPoi> SpreadCandidates(IEnumerable<AuthoredPoi> candidates,
        List<Vector2> occupied, List<Vector2> viewpoints)
    {
        var remaining = candidates.OrderBy(p => p.type).ThenBy(p => p.worldPosition.x)
            .ThenBy(p => p.worldPosition.y).ThenBy(p => p.label, StringComparer.Ordinal).ToList();
        while (remaining.Count > 0)
        {
            var best = remaining.Where(p => p.type != PoiType.Viewpoint ||
                    (viewpoints.Count < 3 && Clearance(p, viewpoints) >= 28f * 28f))
                .Select(p => (poi: p, gap: Clearance(p, occupied)))
                .Where(c => c.gap >= MinimumSpacing * MinimumSpacing)
                .OrderBy(c => inferredViews.ContainsKey(c.poi))
                .ThenBy(c => string.IsNullOrWhiteSpace(c.poi.label))
                .ThenByDescending(c => c.gap)
                .ThenByDescending(c => inferredViews.TryGetValue(c.poi, out float score) ? score : 0f)
                .FirstOrDefault();
            if (best.poi == null) yield break;
            remaining.Remove(best.poi);
            yield return best.poi;
        }
    }

    private List<AuthoredPoi> OrderForSlider(List<AuthoredPoi> selected, List<AuthoredPoi> placed)
    {
        var positions = placed.Select(p => p.worldPosition).ToList();
        var ordered = new List<AuthoredPoi>(selected.Count);
        void Take(AuthoredPoi poi)
        {
            ordered.Add(poi);
            positions.Add(poi.worldPosition);
            selected.Remove(poi);
        }

        var start = selected.FirstOrDefault(p => p.type == PoiType.Station);
        if (start != null && placed.All(p => p.type != PoiType.Station)) Take(start);
        while (selected.Count > 0)
        {
            // Reveal peaks in service priority order and mapped viewpoints before inferred views.
            var nextPeak = selected.FirstOrDefault(p => p.type == PoiType.Summit);
            bool mappedView = selected.Any(p => p.type == PoiType.Viewpoint && !inferredViews.ContainsKey(p));
            Take(selected.Where(p => (p.type != PoiType.Summit || p == nextPeak)
                    && (!mappedView || !inferredViews.ContainsKey(p)))
                .OrderByDescending(p => Clearance(p, positions)).First());
        }
        return ordered;
    }
}
