using System;
using System.Collections.Generic;
using System.Linq;
using SkiLines;
using UnityEngine;

namespace SkiLinesModding;

internal sealed partial class EditorReliefPois
{
    private const int Grid = ReliefMath.NativeSize;
    private const float PeakDropMeters = 5f;
    private const float SummitSpacing = 32f;
    private const float TerminalRadiusMeters = 150f;
    private const float TerminalElevationTolerance = 50f;
    private readonly List<AuthoredPoi> liftAndPisteSummits = new();
    private readonly List<AuthoredPoi> pisteSummits = new();
    private readonly List<AuthoredPoi> liftSummits = new();
    private readonly List<AuthoredPoi> otherSummits = new();
    private readonly Dictionary<AuthoredPoi, float> inferredViews = new();

    private static Vector2 CellPosition(int index) =>
        new((index % Grid) * 192f / (Grid - 1), (index / Grid) * 108f / (Grid - 1));

    internal static AuthoredPoi ValleyStation(float[] heights, List<AuthoredPoi> existing)
    {
        // Prefer the lowest sufficiently spaced cell. On a crowded draft maximize clearance first.
        Vector2 best = new(96, 54);
        float bestClearance = -1, bestHeight = float.PositiveInfinity;
        for (int i = 0; i < heights.Length; i++)
        {
            var position = CellPosition(i);
            if (!InSuggestionArea(position)) continue;
            float clearance = MinimumSpacing * MinimumSpacing;
            foreach (var poi in existing)
                clearance = Mathf.Min(clearance, (poi.worldPosition - position).sqrMagnitude);
            if (clearance < bestClearance || (clearance == bestClearance && heights[i] >= bestHeight)) continue;
            best = position;
            bestClearance = clearance;
            bestHeight = heights[i];
        }
        return new AuthoredPoi { type = PoiType.Station, worldPosition = best, spawnDay = 1, spawnHour = 6 };
    }

    private void AddTerrainPois(float[] heights, float unitsPerMeter, List<(Vector2 position, string name)> peakNames,
        List<Vector2> upperTerminals, int seed)
    {
        if (heights == null || heights.Length != Grid * Grid) throw new ArgumentException("Expected a native height grid.");
        var named = new HashSet<string>(StringComparer.Ordinal);
        var peaks = PeakCells(heights).Where(i => InSuggestionArea(CellPosition(i))).OrderByDescending(i => heights[i]).ToList();
        var arrivals = new Dictionary<int, int>();
        foreach (var terminal in upperTerminals)
        {
            float altitude = HeightAt(heights, terminal);
            float nearest = TerminalRadiusMeters * unitsPerMeter;
            int match = -1;
            foreach (int index in peaks)
            {
                float distance = Vector2.Distance(CellPosition(index), terminal);
                if (distance > nearest || Math.Abs(heights[index] - altitude) > TerminalElevationTolerance) continue;
                nearest = distance;
                match = index;
            }
            if (match >= 0) arrivals[match] = arrivals.TryGetValue(match, out int count) ? count + 1 : 1;
        }

        // Prefer an interchange when two otherwise eligible summits are too close together.
        foreach (var index in peaks.OrderByDescending(i => arrivals.TryGetValue(i, out int count) ? count : 0))
        {
            var position = CellPosition(index);
            var name = peakNames.Where(p => Vector2.Distance(position, p.position) <= Math.Min(8f, 100 * unitsPerMeter))
                .OrderBy(p => (position - p.position).sqrMagnitude).ThenBy(p => p.name, StringComparer.Ordinal)
                .Select(p => p.name).FirstOrDefault();
            var summit = Add(PoiType.Summit, position, name != null && named.Add(name) ? name : "");
            bool onPiste = NearPiste(position, heights, TerminalRadiusMeters * unitsPerMeter);
            var group = arrivals.ContainsKey(index) ? (onPiste ? liftAndPisteSummits : liftSummits)
                : (onPiste ? pisteSummits : otherSummits);
            group.Add(summit);
        }

        // Shuffle once per area so the preview, Add button and cached reload use the same draw.
        var random = new System.Random(seed);
        for (int i = otherSummits.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (otherSummits[i], otherSummits[j]) = (otherSummits[j], otherSummits[i]);
        }

        // Evaluate locations on the mapped pistes. Keep the most open view in each sampled grid cell.
        var views = new Dictionary<int, (Vector2 position, float score)>();
        foreach (var run in Runs)
        for (int i = 1; i < run.Length; i++)
        {
            var a = run[i - 1];
            var delta = run[i] - a;
            float start = 0, end = 1;
            if (!ReliefMath.Clip(a.x, delta.x, 192, ref start, ref end) ||
                !ReliefMath.Clip(a.y, delta.y, 108, ref start, ref end)) continue;
            int steps = Math.Max(1, Mathf.CeilToInt(delta.magnitude * (end - start) / 3));
            for (int j = 0; j <= steps; j++)
            {
                var point = a + delta * Mathf.Lerp(start, end, (float)j / steps);
                if (!InSuggestionArea(point)) continue;
                float score = ViewScore(heights, point, unitsPerMeter);
                if (score <= 0) continue;
                int cell = Mathf.RoundToInt(point.y / 108 * (Grid - 1)) * Grid + Mathf.RoundToInt(point.x / 192 * (Grid - 1));
                if (!views.TryGetValue(cell, out var best) || score > best.score) views[cell] = (point, score);
            }
        }
        foreach (var view in views.Values)
            inferredViews.Add(Add(PoiType.Viewpoint, view.position, ""), view.score);
    }

    private bool NearPiste(Vector2 summit, float[] heights, float radius)
    {
        float altitude = HeightAt(heights, summit);
        foreach (var run in Runs)
        for (int i = 1; i < run.Length; i++)
        {
            var segment = run[i] - run[i - 1];
            if (segment.sqrMagnitude <= 0) continue;
            float t = Mathf.Clamp01(Vector2.Dot(summit - run[i - 1], segment) / segment.sqrMagnitude);
            var nearest = run[i - 1] + t * segment;
            if (Inside(nearest) && (nearest - summit).sqrMagnitude <= radius * radius &&
                Math.Abs(HeightAt(heights, nearest) - altitude) <= TerminalElevationTolerance) return true;
        }
        return false;
    }

    // Try the largest group first: a central peak can otherwise block two compatible neighbours.
    private static List<AuthoredPoi> SpacedSummits(List<AuthoredPoi> candidates, int slots)
    {
        var chosen = new List<AuthoredPoi>(slots);
        bool Find(int start, int remaining)
        {
            if (remaining == 0) return true;
            for (int i = start; i <= candidates.Count - remaining; i++)
            {
                var peak = candidates[i];
                if (chosen.Any(p => Vector2.Distance(p.worldPosition, peak.worldPosition) < SummitSpacing)) continue;
                chosen.Add(peak);
                if (Find(i + 1, remaining - 1)) return true;
                chosen.RemoveAt(chosen.Count - 1);
            }
            return false;
        }
        for (int count = Math.Min(slots, candidates.Count); count > 0; count--)
            if (Find(0, count)) break;
        return chosen;
    }

    // The connected region above (peak - 5 m) must close inside the crop without reaching a higher cell.
    // Equal summits connected above that contour share one marker, including flat-topped hills.
    internal static IEnumerable<int> PeakCells(float[] heights)
    {
        var examined = new bool[heights.Length];
        var visited = new int[heights.Length];
        var queue = new Queue<int>();
        for (int y = 1; y < Grid - 1; y++)
        for (int x = 1; x < Grid - 1; x++)
        {
            int peak = y * Grid + x;
            if (examined[peak]) continue;
            float high = heights[peak];
            bool maximum = true;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (heights[peak + dy * Grid + dx] > high) maximum = false;
            if (!maximum) continue;

            visited[peak] = peak;
            queue.Enqueue(peak);
            bool closed = true;
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                int cx = cell % Grid, cy = cell / Grid;
                if (heights[cell] == high) examined[cell] = true;
                if (heights[cell] > high || cx == 0 || cy == 0 || cx == Grid - 1 || cy == Grid - 1)
                {
                    closed = false;
                    queue.Clear();
                    break;
                }
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int next = cell + dy * Grid + dx;
                    if (visited[next] == peak || heights[next] <= high - PeakDropMeters) continue;
                    visited[next] = peak;
                    queue.Enqueue(next);
                }
            }
            if (closed) yield return peak;
        }
    }

    private static readonly Vector2[] LookDirections = Enumerable.Range(0, 8).Select(i =>
        new Vector2(Mathf.Cos(i * Mathf.PI / 4), Mathf.Sin(i * Mathf.PI / 4))).ToArray();

    private static float ViewScore(float[] heights, Vector2 point, float unitsPerMeter)
    {
        float top = HeightAt(heights, point);
        Span<float> slopes = stackalloc float[8];
        for (int d = 0; d < slopes.Length; d++)
        {
            float grade = float.PositiveInfinity;
            for (int distance = 3; distance <= 12; distance += 3)
            {
                var probe = point + LookDirections[d] * distance;
                if (!Inside(probe)) { grade = 0; break; }
                grade = Mathf.Min(grade, (top - HeightAt(heights, probe)) * unitsPerMeter / distance);
            }
            slopes[d] = grade;
        }
        // Three adjacent downhill rays span 90 degrees. Require a sustained 8% drop on each.
        float best = 0;
        for (int d = 0; d < slopes.Length; d++)
            best = Mathf.Max(best, Mathf.Min(slopes[d], Mathf.Min(slopes[(d + 1) % 8], slopes[(d + 2) % 8])));
        return best >= .08f ? best : 0;
    }

    internal static float HeightAt(float[] heights, Vector2 point)
    {
        float x = Mathf.Clamp01(point.x / 192) * (Grid - 1), y = Mathf.Clamp01(point.y / 108) * (Grid - 1);
        int left = (int)x, right = Math.Min(left + 1, Grid - 1), row = (int)y;
        int lower = row * Grid, upper = Math.Min(row + 1, Grid - 1) * Grid;
        return Mathf.Lerp(Mathf.Lerp(heights[lower + left], heights[lower + right], x - left),
            Mathf.Lerp(heights[upper + left], heights[upper + right], x - left), y - row);
    }
}
