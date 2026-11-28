using System;
using SkiLines;
using UnityEngine;

namespace SkiLinesModding;

// Map Maker's shaded terrain and contour geometry with the selected Ski Lines colours.
internal sealed class EditorReliefPreview
{
    internal const int Width = 1280;
    internal const int Height = 720;
    private const int Grid = ReliefMath.NativeSize;
    private const float CellWidth = (float)Width / Grid;
    private const float CellHeight = (float)Height / Grid;
    private const float Stroke = Width / 1350f;
    private static readonly Color32 Snow = new(248, 248, 248, 72);
    private static readonly Color32 MinorInk = new(35, 73, 97, 102);
    private static readonly Color32 MajorInk = new(25, 61, 97, 135);

    private float[] heights;
    private double levels;
    private readonly Color32[] ground = new Color32[Width * Height];
    private readonly Color32[] pixels = new Color32[Width * Height];
    private readonly byte[] minor = new byte[Width * Height];
    private readonly byte[] major = new byte[Width * Height];
    private TerrainPalette shadedPalette;
    internal Color32[] Draw(float[] terrain, TerrainPalette palette, double contourLevels)
    {
        bool terrainChanged = terrain != heights;
        bool contoursChanged = terrainChanged || levels != contourLevels;
        levels = contourLevels;
        bool paletteChanged = shadedPalette != palette;
        heights = terrain;
        if (contoursChanged || paletteChanged)
        {
            ShadeTerrain(palette);
            shadedPalette = palette;
        }
        if (contoursChanged)
        {
            Array.Clear(minor, 0, minor.Length);
            Array.Clear(major, 0, major.Length);
            TraceContours();
        }
        if (contoursChanged || paletteChanged)
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                var color = ground[i];
                if (minor[i] != 0) color = Blend(color, MinorInk, minor[i] / 255f);
                if (major[i] != 0) color = Blend(color, MajorInk, major[i] / 255f);
                ground[i] = color;
            }
        }
        Array.Copy(ground, pixels, pixels.Length);
        return pixels;
    }

    private void ShadeTerrain(TerrainPalette palette)
    {
        var tile = new Color[Grid * Grid];
        for (int y = 0; y < Grid; y++)
        for (int x = 0; x < Grid; x++)
        {
            int i = y * Grid + x;
            Color color = TerrainPalette.GetTerrainColor(palette, heights[i]);
            float dx = At(x + 1, y) - At(x - 1, y);
            float dy = At(x, y + 1) - At(x, y - 1);
            float broadX = At(x + 4, y) - At(x - 4, y);
            float broadY = At(x, y + 4) - At(x, y - 4);
            float shade = Mathf.Clamp((dy - dx) * 470 + (broadY - broadX) * 132, -63, 33);
            tile[i] = new Color32(Channel(color.r * 255 + shade), Channel(color.g * 255 + shade),
                Channel(color.b * 255 + shade), 255);
        }

        // The website scales the shaded sample grid with bilinear smoothing before laying down the snow.
        for (int y = 0; y < Height; y++)
        {
            float gy = Mathf.Clamp((y + .5f) / CellHeight - .5f, 0, Grid - 1);
            int south = (int)gy, north = Math.Min(south + 1, Grid - 1);
            for (int x = 0; x < Width; x++)
            {
                float gx = Mathf.Clamp((x + .5f) / CellWidth - .5f, 0, Grid - 1);
                int west = (int)gx, east = Math.Min(west + 1, Grid - 1);
                Color lower = Color.LerpUnclamped(tile[south * Grid + west], tile[south * Grid + east], gx - west);
                Color upper = Color.LerpUnclamped(tile[north * Grid + west], tile[north * Grid + east], gx - west);
                ground[y * Width + x] = Blend(Color.LerpUnclamped(lower, upper, gy - south), Snow, 1);
            }
        }
    }

    private float At(int x, int y) => heights[Mathf.Clamp(y, 0, Grid - 1) * Grid + Mathf.Clamp(x, 0, Grid - 1)];

    private void TraceContours()
    {
        double step = 1d / levels;
        int majorInterval = HeightMap.MajorContourInterval((int)Math.Ceiling(levels));
        Span<Vector2> crossings = stackalloc Vector2[4];
        for (int row = 0; row < Grid - 1; row++)
        for (int col = 0; col < Grid - 1; col++)
        {
            int i = row * Grid + col;
            double a = heights[i], b = heights[i + 1], c = heights[i + Grid + 1], d = heights[i + Grid];
            double low = Math.Min(Math.Min(a, b), Math.Min(c, d));
            double high = Math.Max(Math.Max(a, b), Math.Max(c, d));
            float x = (col + .5f) * CellWidth, y = (row + .5f) * CellHeight;
            int end = (int)Math.Floor(high / step);
            for (int index = (int)Math.Floor(low / step) + 1; index <= end && index < levels; index++)
            {
                double level = index * step;
                bool aa = a >= level, bb = b >= level, cc = c >= level, dd = d >= level;
                int count = 0;
                if (aa != bb) crossings[count++] = new Vector2(x + CellWidth * (float)((level - a) / (b - a)), y);
                if (bb != cc) crossings[count++] = new Vector2(x + CellWidth, y + CellHeight * (float)((level - b) / (c - b)));
                if (cc != dd) crossings[count++] = new Vector2(x + CellWidth * (float)((level - d) / (c - d)), y + CellHeight);
                if (dd != aa) crossings[count++] = new Vector2(x, y + CellHeight * (float)((level - a) / (d - a)));

                // Connect around the corners opposite the cell centre at a saddle.
                int start = count == 4 && ((a + b + c + d) / 4 >= level) != aa ? 1 : 0;
                bool indexContour = index % majorInterval == 0;
                var coverage = indexContour ? major : minor;
                float radius = Stroke * (indexContour ? 1.45f : 1) / 2;
                for (int edge = 0; edge + 1 < count; edge += 2)
                    StrokeSegment(crossings[(start + edge) % count], crossings[(start + edge + 1) % count], radius, coverage);
            }
        }
    }

    private static void StrokeSegment(Vector2 start, Vector2 end, float radius, byte[] coverage)
    {
        Vector2 delta = end - start;
        float lengthSquared = delta.sqrMagnitude;
        if (lengthSquared <= 1e-8f) return;
        float inverse = 1 / lengthSquared, reach = radius + .5f;
        int left = Math.Max(0, Mathf.CeilToInt(Mathf.Min(start.x, end.x) - reach - .5f));
        int right = Math.Min(Width - 1, Mathf.FloorToInt(Mathf.Max(start.x, end.x) + reach - .5f));
        int bottom = Math.Max(0, Mathf.CeilToInt(Mathf.Min(start.y, end.y) - reach - .5f));
        int top = Math.Min(Height - 1, Mathf.FloorToInt(Mathf.Max(start.y, end.y) + reach - .5f));
        for (int y = bottom; y <= top; y++)
        for (int x = left; x <= right; x++)
        {
            var offset = new Vector2(x + .5f - start.x, y + .5f - start.y);
            float t = Mathf.Clamp01(Vector2.Dot(offset, delta) * inverse);
            float distanceSquared = (offset - delta * t).sqrMagnitude;
            if (distanceSquared >= reach * reach) continue;
            int i = y * Width + x;
            byte weight = Channel((reach - Mathf.Sqrt(distanceSquared)) * 255);
            coverage[i] = Math.Max(coverage[i], weight);
        }
    }

    private static byte Channel(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp(value, 0, 255));

    private static Color32 Blend(Color32 color, Color32 ink, float coverage)
    {
        float alpha = ink.a * coverage / 255;
        return new Color32(Channel(color.r + (ink.r - color.r) * alpha),
            Channel(color.g + (ink.g - color.g) * alpha), Channel(color.b + (ink.b - color.b) * alpha), 255);
    }
}
