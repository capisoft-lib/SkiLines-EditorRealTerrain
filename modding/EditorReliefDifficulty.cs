using System;
using HarmonyLib;
using SkiLines;
using UnityEngine;

namespace SkiLinesModding;

internal sealed class EditorReliefDifficulty
{
    private const int Width = 384, Height = 216, Grid = ReliefMath.NativeSize;
    // Beyond three world units a complete contour crossing is already green in Ski Lines.
    private const float GreenDistance = 3f;
    private static readonly Func<float, AlpineDifficulty> Classify = AccessTools.MethodDelegate<Func<float, AlpineDifficulty>>(
        AccessTools.Method(typeof(SlopeSystemBase), "LengthToDifficulty"));
    internal static readonly AlpineDifficulty[] Grades = { AlpineDifficulty.Green, AlpineDifficulty.Blue, AlpineDifficulty.Red, AlpineDifficulty.Black };
    private readonly Color32[] colors = new Color32[4];
    private readonly Color32[] pixels = new Color32[Width * Height];
    private Texture2D texture;
    private float[] heights;
    private Vector2 world;
    private int levels;

    internal Texture2D Draw(float[] samples, Vector2 size, int contourLevels)
    {
        bool changed = samples != heights || size != world || contourLevels != levels;
        for (int i = 0; i < Grades.Length; i++)
        {
            Color32 color = SkiSlopeColors.Alpine(Grades[i]);
            changed |= !colors[i].Equals(color);
            colors[i] = color;
        }
        if (!changed && texture != null) return texture;
        heights = samples;
        world = size;
        levels = contourLevels;
        float scaleX = (Grid - 1) / world.x, scaleY = (Grid - 1) / world.y;
        float step = Mathf.Min(.25f, .5f / Mathf.Max(scaleX, scaleY));
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            float gx = (x + .5f) * (Grid - 1) / Width, gy = (y + .5f) * (Grid - 1) / Height;
            int cell = (int)gy * Grid + (int)gx;
            float u = gx - (int)gx, v = gy - (int)gy;
            float a = heights[cell], b = heights[cell + 1], c = heights[cell + Grid], d = heights[cell + Grid + 1];
            float altitude = Mathf.LerpUnclamped(Mathf.LerpUnclamped(a, b, u), Mathf.LerpUnclamped(c, d, u), v);
            var gradient = new Vector2(Mathf.LerpUnclamped(b - a, d - c, v) * scaleX, Mathf.LerpUnclamped(c - a, d - b, u) * scaleY);
            Color32 color = default;
            if (gradient.sqrMagnitude > 1e-14f)
            {
                int band = Mathf.FloorToInt(altitude * levels);
                color = colors[0];
                if (band > 0 && band + 1 < levels)
                {
                    Vector2 normal = gradient / gradient.magnitude;
                    var direction = new Vector2(normal.x * scaleX, normal.y * scaleY);
                    float up = Distance(gx, gy, altitude, (band + 1f) / levels, direction, step, GreenDistance);
                    if (up < GreenDistance)
                    {
                        float down = Distance(gx, gy, altitude, (float)band / levels, -direction, step, GreenDistance - up);
                        color = colors[Array.IndexOf(Grades, Classify(up + down))];
                    }
                }
            }
            pixels[y * Width + x] = color;
        }
        if (texture == null) texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(pixels);
        texture.Apply(false);
        return texture;
    }

    // Measure both halves of a straight crossing on the same bilinear height field used by the game.
    private float Distance(float x, float y, float altitude, float target, Vector2 direction, float step, float limit)
    {
        if (target == altitude) return 0;
        bool uphill = target > altitude;
        float previous = altitude;
        for (float start = 0; start < limit; start += step)
        {
            float end = Mathf.Min(start + step, limit);
            float gx = x + end * direction.x, gy = y + end * direction.y;
            if (gx < 0 || gx >= Grid - 1 || gy < 0 || gy >= Grid - 1) break;
            int cell = (int)gy * Grid + (int)gx;
            float lower = Mathf.LerpUnclamped(heights[cell], heights[cell + 1], gx - (int)gx);
            float upper = Mathf.LerpUnclamped(heights[cell + Grid], heights[cell + Grid + 1], gx - (int)gx);
            float current = Mathf.LerpUnclamped(lower, upper, gy - (int)gy);
            if (uphill ? current >= target : current <= target)
                return start + (end - start) * ((target - previous) / (current - previous));
            if (uphill ? current < previous : current > previous) break;
            previous = current;
        }
        return GreenDistance;
    }

    internal void Dispose() { if (texture != null) UnityEngine.Object.Destroy(texture); }
}
