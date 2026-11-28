using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SkiLines;
using UnityEngine;

namespace SkiLinesModding;

internal static class EditorReliefScenery
{
    internal static string Query(ReliefPoiArea area) =>
        $"[out:json][timeout:40][bbox:{area.BoundsText}];" +
        "(wr[natural=water][water!~\"^(river|canal|ditch|stream|wastewater)$\"];" +
        "wr[building~\"^(house|apartments|chalet|hut|cabin|hotel|church|public)$\"];"+
        "wr[building][name];wr[building][tourism];node[natural~\"^(rock|stone)$\"];);out tags bb;" +
        "way[natural~\"^(cliff|scree)$\"];out tags geom;";

    private enum Category { Water, Rock, Building }

    // Native PropSpriteLibrary sprites, grouped by what they depict in the game.
    private static readonly string[] Lakes = { "misc_115", "misc_116", "misc_103", "misc_104", "misc_106" };
    private static readonly string[] Ponds = { "misc_93", "misc_99", "misc_114", "misc_115" };
    private static readonly string[] Reservoirs = { "misc_96", "misc_102", "misc_103" };
    // Long axis of each native cliff silhouette (degrees in map coordinates), and
    // texture width / height. Workshop props are upright sprites with no rotation field.
    private static readonly (int Id, float Angle, float Aspect)[] CliffSprites = {
        (71,-11.9f,2.813f), (72,-32.7f,1.318f), (73,-36.7f,1.503f), (74,-15.9f,2.653f),
        (75,12.4f,2.481f), (76,-14.1f,2.667f), (77,8.6f,2.828f), (78,14.8f,2.659f),
        (79,10.8f,2.523f), (80,9.8f,3.243f), (81,3.7f,2.987f)
    };
    private static readonly string[] Scree = { "obstacles_1", "obstacles_2", "obstacles_7", "misc_85", "misc_89", "misc_90", "misc_91" };
    private static readonly string[] Boulders = { "obstacles_5", "obstacles_6", "obstacles_25", "obstacles_26" };
    private static readonly string[] Chapels = { "misc_68", "misc_69" };
    private static readonly string[] Huts = { "misc_19", "misc_20", "obstacles_63", "obstacles_65" };
    private static readonly string[] Houses = { "obstacles_62", "obstacles_63", "obstacles_64", "obstacles_65" };
    private static readonly string[] Lodges = { "obstacles_62", "misc_185" };

    private static string[] VariantFamily(Category kind, JToken tags)
    {
        if (kind == Category.Water)
            return (string)tags["water"] switch {
                "pond" => Ponds, "basin" or "reservoir" => Reservoirs, _ => Lakes
            };
        if (kind == Category.Rock) return (string)tags["natural"] == "scree" ? Scree : Boulders;

        string building = (string)tags["building"], tourism = (string)tags["tourism"];
        if (building is "chapel" or "church" or "cathedral" || (string)tags["building:architecture"] == "chapel")
            return Chapels;
        if (building is "hut" or "cabin" || tourism is "alpine_hut" or "wilderness_hut")
            return Huts;
        if (building == "hotel" || tourism is "hotel" or "hostel" or "guest_house" || (string)tags["amenity"] == "restaurant")
            return Lodges;
        return Houses;
    }

    private static string ChooseVariant(Category kind, JToken tags, long id, string osmType)
    {
        var family = VariantFamily(kind, tags);
        // OSM node, way and relation IDs have separate namespaces. Keep the choice
        // independent of import order, culture, zoom and process-specific hash seeds.
        ulong key = unchecked((ulong)id * 3 + (osmType == "way" ? 1UL : osmType == "relation" ? 2UL : 0UL));
        key ^= key >> 33;
        key = unchecked(key * 0xff51afd7ed558ccdUL);
        key ^= key >> 33;
        return family[key % (ulong)family.Length];
    }
    private static bool Inside(Vector2 p) => p.x >= 0 && p.x <= 192 && p.y >= 0 && p.y <= 108;

    // Derivative in real metres on the same 128 by 128 height field that the author sees.
    private static Vector2 Gradient(Vector2 p, float[] meters, ReliefExtent extent)
    {
        float dx = 192f / (ReliefMath.NativeSize - 1), dy = 108f / (ReliefMath.NativeSize - 1);
        float left = Mathf.Max(0, p.x - dx), right = Mathf.Min(192, p.x + dx);
        float low = Mathf.Max(0, p.y - dy), high = Mathf.Min(108, p.y + dy);
        float H(float x, float y) => EditorReliefPois.HeightAt(meters, new Vector2(x, y));
        return new Vector2((H(right, p.y) - H(left, p.y)) / ((right-left) * (float)extent.WidthMeters / 192),
            (H(p.x, high) - H(p.x, low)) / ((high-low) * (float)extent.HeightMeters / 108));
    }

    private static bool InPolygon(Vector2 p, List<Vector2> ring)
    {
        bool inside = false;
        for (int i = 1; i < ring.Count; i++)
        {
            var a = ring[i-1]; var b = ring[i];
            if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (p.y-a.y)*(b.x-a.x)/(b.y-a.y))
                inside = !inside;
        }
        return inside;
    }

    private static Vector2 Along(List<Vector2> vertices, float[] lengths, float offset)
    {
        int index = Array.BinarySearch(lengths, offset);
        if (index >= 0) return vertices[index];
        int hi = ~index;
        if (hi == 0) return vertices[0];
        if (hi == lengths.Length) return vertices[hi - 1];
        return Vector2.Lerp(vertices[hi - 1], vertices[hi],
            (offset - lengths[hi - 1]) / (lengths[hi] - lengths[hi - 1]));
    }

    private static bool TryCliff(List<Vector2> vertices, ReliefExtent extent, float[] meters,
        out Vector2 point, out string sprite, out float size)
    {
        point = Vector2.zero; sprite = null; size = 0;
        if (vertices.Count < 2) return false;
        var lengths = new float[vertices.Count];
        for (int i = 1; i < lengths.Length; i++)
            lengths[i] = lengths[i - 1] + Vector2.Distance(vertices[i - 1], vertices[i]);
        float total = lengths[lengths.Length - 1];
        const float minimumHalfLength = .65f;
        if (total < 2 * minimumHalfLength) return false;
        float best = 0;
        int count = Mathf.Clamp(Mathf.CeilToInt(total / .5f), 1, 2048);
        for (int i = 0; i < count; i++)
        {
            float offset = total * ((i + .5f) / count);
            var center = Along(vertices, lengths, offset);
            if (!Inside(center)) continue;
            // Fit the longest supported footprint first. Shrink it at bends and endpoints.
            float available = Mathf.Min(3.5f, Mathf.Min(offset, total - offset));
            for (float half = available; half >= minimumHalfLength; half *= .72f)
            {
                var a = Along(vertices, lengths, offset - half);
                var b = Along(vertices, lengths, offset + half);
                var chord = (b - a).normalized;
                float bearing = Mathf.Atan2(chord.y, chord.x) * Mathf.Rad2Deg;
                int model = 0; float error = 180;
                for (int k = 0; k < CliffSprites.Length; k++)
                {
                    float delta = .5f * Mathf.Abs(Mathf.DeltaAngle(2*bearing, 2*CliffSprites[k].Angle));
                    if (delta < error) { model = k; error = delta; }
                }
                if (error > 12f) continue;
                var variant = CliffSprites[model];
                float angle = variant.Angle * Mathf.Deg2Rad;
                var axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                if (Vector2.Dot(axis, chord) < 0) axis = -axis;
                float weakest = float.PositiveInfinity;
                for (int k = -2; k <= 2; k++)
                {
                    float along = half*k/2;
                    var edge = Along(vertices, lengths, offset + along);
                    var drawn = center + axis*along;
                    if (!Inside(edge) || !Inside(drawn) || Vector2.Distance(edge, drawn) > Mathf.Min(.4f,.23f*half))
                    { weakest = 0; break; }
                    float at = offset + along;
                    var direction = (Along(vertices,lengths,Mathf.Min(total,at+.25f)) -
                                     Along(vertices,lengths,Mathf.Max(0,at-.25f))).normalized;
                    float descent = -Vector2.Dot(Gradient(edge,meters,extent), new Vector2(direction.y,-direction.x));
                    weakest = Mathf.Min(weakest, descent);
                }
                if (weakest < Mathf.Tan(12f*Mathf.Deg2Rad)) continue;
                float score = half * Mathf.Min(weakest,1.5f) / (1 + error/30);
                if (score > best)
                {
                    best = score; point = center; sprite = "obstacles_" + variant.Id;
                    size = 2 * half * Mathf.Abs(axis.x) / variant.Aspect;
                }
                break;
            }
        }
        return sprite != null;
    }

    private static bool TryRockSite(JArray geometry, bool cliff, ReliefExtent extent, float[] meters,
        out Vector2 point, out string sprite, out float size)
    {
        point = Vector2.zero; sprite = null; size = 0;
        if (meters?.Length != ReliefMath.NativeSize * ReliefMath.NativeSize || geometry == null) return false;
        var vertices = new List<Vector2>(geometry.Count);
        foreach (var node in geometry)
        {
            if (node is not JObject || (double?)node["lat"] is not double lat || (double?)node["lon"] is not double lon) return false;
            vertices.Add(EditorReliefPois.Project(lat, lon, extent));
        }
        if (cliff) return TryCliff(vertices, extent, meters, out point, out sprite, out size);
        float best = Mathf.Tan(15f * Mathf.Deg2Rad);
        bool found = false;
        if (vertices.Count < 4 || vertices[0] != vertices[vertices.Count-1]) return false;
        var min = vertices[0]; var max = min;
        foreach (var v in vertices) { min = Vector2.Min(min, v); max = Vector2.Max(max, v); }
        min = Vector2.Max(Vector2.zero, min); max = Vector2.Min(new Vector2(192,108), max);
        if (min.x >= max.x || min.y >= max.y) return false;
        for (int y = 0; y < 7; y++)
        for (int x = 0; x < 7; x++)
        {
            var p = new Vector2(Mathf.Lerp(min.x,max.x,(x+.5f)/7), Mathf.Lerp(min.y,max.y,(y+.5f)/7));
            if (!InPolygon(p, vertices)) continue;
            float grade = Gradient(p, meters, extent).magnitude;
            if (grade < best) continue;
            best = grade; point = p; found = true;
        }
        return found;
    }

    private sealed class Candidate
    {
        internal Category Kind;
        internal AuthoredProp Prop;
        internal bool Landmark;
        internal float Span;
        internal long Id;
    }

    internal static List<AuthoredProp> Parse(string json, ReliefExtent extent, float[] meters)
    {
        var root = JObject.Parse(json);
        if (root["remark"] != null || root["elements"] is not JArray elements)
            throw new InvalidDataException("Incomplete Overpass scenery response");
        var candidates = new List<Candidate>();
        foreach (var e in elements.OfType<JObject>())
        {
            var tags = e["tags"];
            if (tags == null) continue;
            string natural = (string)tags["natural"];
            Category kind;
            if (natural == "water") kind = Category.Water;
            else if (natural is "rock" or "stone" or "cliff" or "scree") kind = Category.Rock;
            else if (tags["building"] != null && (string)tags["building"] != "no") kind = Category.Building;
            else continue;
            var box = e["bounds"];
            var south = (double?)(box?["minlat"] ?? e["lat"]);
            var west = (double?)(box?["minlon"] ?? e["lon"]);
            var north = (double?)(box?["maxlat"] ?? e["lat"]);
            var east = (double?)(box?["maxlon"] ?? e["lon"]);
            if (!south.HasValue || !west.HasValue || !north.HasValue || !east.HasValue) continue;
            var point = EditorReliefPois.Project((south.Value + north.Value) / 2, (west.Value + east.Value) / 2, extent);
            string cliffSprite = null;
            float cliffSize = 0;
            if (natural is "cliff" or "scree")
            {
                if (!TryRockSite(e["geometry"] as JArray, natural == "cliff", extent, meters, out point, out cliffSprite, out cliffSize)) continue;
            }
            if (!Inside(point)) continue;
            var horizontal = EditorReliefPois.Project(south.Value, east.Value, extent) - EditorReliefPois.Project(south.Value, west.Value, extent);
            var vertical = EditorReliefPois.Project(north.Value, west.Value, extent) - EditorReliefPois.Project(south.Value, west.Value, extent);
            float span = Mathf.Max(horizontal.magnitude, vertical.magnitude);
            if (kind == Category.Water && span < .65f) continue;
            float size = kind switch {
                Category.Water => Mathf.Clamp(span * .75f, 1.2f, 9),
                Category.Rock => Mathf.Clamp(span * .35f, 1.5f, 3.8f),
                _ => Mathf.Clamp(span, 1.45f, 3f)
            };
            long id = (long)e["id"];
            string sprite = cliffSprite ?? ChooseVariant(kind, tags, id, (string)e["type"]);
            candidates.Add(new Candidate {
                Kind = kind, Span = span, Id = id,
                Landmark = tags["tourism"] != null || tags["name"] != null,
                Prop = new AuthoredProp { spriteId = sprite, worldPosition = point, size = cliffSprite == null ? size : cliffSize, kind = LevelPropKind.Decorative, blocksDrawing = false }
            });
        }
        // Take a turn in each geographic sector before adding a second object there.
        var selected = new List<AuthoredProp>();
        foreach (Category kind in Enum.GetValues(typeof(Category)))
        {
            int quota = kind == Category.Building ? 72 : kind == Category.Water ? 24 : 40;
            float spacing = kind == Category.Building ? 4f : 3f;
            var sectors = candidates.Where(c => c.Kind == kind)
                .OrderByDescending(c => c.Landmark).ThenByDescending(c => c.Span).ThenBy(c => c.Id)
                .GroupBy(c => (Mathf.FloorToInt(c.Prop.worldPosition.x / 24), Mathf.FloorToInt(c.Prop.worldPosition.y / 18)))
                .Select(group => new Queue<Candidate>(group)).ToList();
            while (quota > 0 && sectors.Any(s => s.Count > 0))
            {
                foreach (var sector in sectors)
                {
                    while (sector.Count > 0)
                    {
                        var prop = sector.Dequeue().Prop;
                        if (selected.Any(p => Vector2.Distance(p.worldPosition, prop.worldPosition) < Mathf.Max(spacing, (p.size + prop.size) * .65f))) continue;
                        selected.Add(prop);
                        quota--;
                        break;
                    }
                    if (quota == 0) break;
                }
            }
        }
        return selected;
    }
}
