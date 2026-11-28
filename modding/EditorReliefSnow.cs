using System;
using System.Security.Cryptography;
using HarmonyLib;
using SkiLines;
using UnityEngine;

namespace SkiLinesModding;

internal static class EditorReliefSnow
{
    // Run the game's generator in the editor. The workshop file stores ordinary snow cells.
    private static readonly Action<SnowManager> FillGrid = AccessTools.MethodDelegate<Action<SnowManager>>(
        AccessTools.Method(typeof(SnowManager), "FillGrid"));

    internal static bool[] Bake(float[] heights, MountainRegion region, MapSize size)
    {
        var root = new GameObject("Import snow");
        root.SetActive(false);
        try
        {
            var mountain = root.AddComponent<MountainGenerator>();
            mountain.region = region;
            var world = MapData.WorldSizeFor(size, region.style);
            mountain.WorldWidth = world.x;
            mountain.WorldHeight = world.y;
            mountain.ApplyHeightmap(heights);
            var snow = root.AddComponent<SnowManager>();
            AccessTools.Field(typeof(SnowManager), "_mg").SetValue(snow, mountain);
            AccessTools.Field(typeof(SnowManager), "_cellW").SetValue(snow, mountain.WorldWidth / 128f);
            AccessTools.Field(typeof(SnowManager), "_cellH").SetValue(snow, mountain.WorldHeight / 72f);
            FillGrid(snow);
            var grid = (bool[,])AccessTools.Field(typeof(SnowManager), "_naturalSnow").GetValue(snow);
            var mask = new bool[128 * 72];
            for (int y = 0; y < 72; y++)
            for (int x = 0; x < 128; x++)
                mask[y * 128 + x] = grid[x, y];
            return mask;
        }
        finally { UnityEngine.Object.Destroy(root); }
    }

    internal static string Stamp(bool[] mask)
    {
        using var hash = SHA256.Create();
        return "snow=" + Convert.ToBase64String(hash.ComputeHash(Array.ConvertAll(mask, value => (byte)(value ? 1 : 0))));
    }

    internal static bool[] AtAltitude(float[] meters, int threshold)
    {
        const int size = ReliefMath.NativeSize;
        var mask = new bool[128 * 72];
        for (int y = 0; y < 72; y++)
        for (int x = 0; x < 128; x++)
        {
            float gx = (x + .5f) * (size - 1) / 128, gy = (y + .5f) * (size - 1) / 72;
            int i = (int)gy * size + (int)gx;
            float south = Mathf.Lerp(meters[i], meters[i + 1], gx - (int)gx);
            float north = Mathf.Lerp(meters[i + size], meters[i + size + 1], gx - (int)gx);
            mask[y * 128 + x] = Mathf.Lerp(south, north, gy - (int)gy) >= threshold;
        }
        return mask;
    }

    internal static void Draw(Color32[] pixels, bool[] mask)
    {
        if (mask == null || mask.Length != 128 * 72) return;
        const int w = EditorReliefPreview.Width;
        const int cellW = w / 128, cellH = EditorReliefPreview.Height / 72;
        // Interpolate between cell centres for display. The Workshop file keeps the exact binary mask.
        for (int row = -1; row < 72; row++)
        for (int col = -1; col < 128; col++)
        {
            int left = Mathf.Max(0, col), right = Mathf.Min(127, col + 1);
            int lower = Mathf.Max(0, row) * 128, upper = Mathf.Min(71, row + 1) * 128;
            int a = mask[lower + left] ? 1 : 0, b = mask[lower + right] ? 1 : 0;
            int c = mask[upper + left] ? 1 : 0, d = mask[upper + right] ? 1 : 0;
            if ((a | b | c | d) == 0) continue;
            int x0 = col * cellW + cellW / 2, y0 = row * cellH + cellH / 2;
            int endX = Math.Min(w, x0 + cellW), endY = Math.Min(EditorReliefPreview.Height, y0 + cellH);
            bool solid = (a & b & c & d) != 0;
            for (int y = Math.Max(0, y0); y < endY; y++)
            {
                float fy = (y - y0 + .5f) / cellH;
                float west = Mathf.Lerp(a, c, fy), east = Mathf.Lerp(b, d, fy);
                for (int x = Math.Max(0, x0); x < endX; x++)
                {
                    int i = y * w + x;
                    int alpha = 170;
                    if (!solid)
                    {
                        float coverage = Mathf.Lerp(west, east, (x - x0 + .5f) / cellW);
                        alpha = Mathf.RoundToInt(170 * Mathf.SmoothStep(0, 1, coverage));
                    }
                    var color = pixels[i];
                    pixels[i] = new Color32((byte)((color.r * (255 - alpha) + 243 * alpha) / 255),
                        (byte)((color.g * (255 - alpha) + 248 * alpha) / 255),
                        (byte)((color.b * (255 - alpha) + 255 * alpha) / 255), 255);
                }
            }
        }
    }
}
