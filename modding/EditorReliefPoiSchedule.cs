using System;
using System.Collections.Generic;
using System.Linq;
using SkiLines;
using UnityEngine;

namespace SkiLinesModding;

internal static class ReliefPoiSchedule
{
    // WorkshopLevelPackage.EnsureArrays applies these bounds when validating or
    // reloading the map. Preview the same values without changing the source POIs.
    internal static int ArrivalDay(AuthoredPoi poi) => Math.Max(1, poi.spawnDay);
    internal static float ArrivalHour(AuthoredPoi poi) => Mathf.Clamp(poi.spawnHour, 6, 18);

    // The editor stores this calendar in the Workshop map. The native game owns spawning.
    internal static List<AuthoredPoi> Plan(IEnumerable<AuthoredPoi> retained, IEnumerable<AuthoredPoi> suggestions, bool progressive = false)
    {
        var fixedPois = retained.Where(p => p != null).ToList();
        var remaining = suggestions.Where(p => p != null).ToList();
        var planned = new List<AuthoredPoi>(remaining.Count);
        var fixedArrivals = fixedPois.Select(p => (poi: p, day: ArrivalDay(p), hour: ArrivalHour(p))).ToList();
        int destinationsSinceStation = 0;
        int slot = 0;
        while (remaining.Count > 0)
        {
            int day = 1 + slot / 2;
            int hour = slot % 2 == 0 ? 6 : 12;
            bool slowStart = progressive && day <= 5;
            if (slowStart && hour == 12)
            {
                slot++;
                continue;
            }
            int capacity = slot == 0 ? 2 : 1;
            int reserved = fixedArrivals.Count(p => p.day == day && ((slowStart && day > 1) || (p.hour < 12) == (hour == 6)));
            for (int arrival = reserved; arrival < capacity && remaining.Count > 0; arrival++)
            {
                var active = fixedArrivals.Concat(planned.Select(p => (poi: p, day: p.spawnDay, hour: p.spawnHour)))
                    .Where(p => p.day < day || (p.day == day && p.hour <= hour))
                    .OrderBy(p => p.day).ThenBy(p => p.hour).Select(p => p.poi).ToList();
                // The second opening place is for a destination. Another entrance waits until noon.
                if (slot == 0 && active.Any(p => p.type == PoiType.Station) && remaining.All(p => p.type == PoiType.Station)) break;
                var next = Next(remaining, active, destinationsSinceStation);
                planned.Add(new AuthoredPoi {
                    type = next.type, label = next.label, worldPosition = next.worldPosition,
                    spawnDay = day, spawnHour = hour
                });
                remaining.Remove(next);
                destinationsSinceStation = next.type == PoiType.Station ? 0 : destinationsSinceStation + 1;
            }
            slot++;
        }
        return planned;
    }

    private static AuthoredPoi Next(List<AuthoredPoi> candidates, List<AuthoredPoi> active, int destinationsSinceStation)
    {
        var station = active.FirstOrDefault(p => p.type == PoiType.Station);
        if (station == null)
        {
            var entrance = candidates.FirstOrDefault(p => p.type == PoiType.Station);
            if (entrance != null) return entrance;
        }
        if (active.All(p => p.type == PoiType.Station))
        {
            var destinations = candidates.Where(p => p.type != PoiType.Station).ToList();
            var peaks = destinations.Where(p => p.type == PoiType.Summit).ToList();
            if (destinations.Count > 0)
                return Nearest(peaks.Count > 0 ? peaks : destinations, station == null ? active : new List<AuthoredPoi> { station });
        }
        var entrances = candidates.Where(p => p.type == PoiType.Station).ToList();
        var others = candidates.Where(p => p.type != PoiType.Station).ToList();
        if (others.Count == 0 || (entrances.Count > 0 && destinationsSinceStation >= 4))
            return Nearest(entrances, active);
        var last = active.LastOrDefault();
        var varied = others.Where(p => last == null || p.type != last.type).ToList();
        return Nearest(varied.Count > 0 ? varied : others, active);
    }

    private static AuthoredPoi Nearest(List<AuthoredPoi> candidates, List<AuthoredPoi> active) =>
        candidates.OrderBy(p => active.Count == 0 ? 0 : active.Min(a => (p.worldPosition - a.worldPosition).sqrMagnitude))
            .First();
}
