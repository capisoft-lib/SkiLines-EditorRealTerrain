using System;
using HarmonyLib;
using SkiLines;
using UnityEngine;
using UnityEngine.Networking;

namespace SkiLinesModding;

internal static class EditorReliefForest
{
    // Use the game's cell selection and jitter so the preview reflects indoor and outdoor spacing.
    private static readonly Func<int, int, int, int, bool> IsChosenSlot =
        AccessTools.MethodDelegate<Func<int, int, int, int, bool>>(AccessTools.Method(typeof(ForestManager), "IsChosenDensitySlot"));
    private static readonly Func<int, int, int, float> Hash =
        AccessTools.MethodDelegate<Func<int, int, int, float>>(AccessTools.Method(typeof(ForestManager), "Hash01"));

    internal static ForestDensityLevel[] Adjust(ForestDensityLevel[] source, int percent)
    {
        if (source == null || percent == 100) return source;
        var result = (ForestDensityLevel[])source.Clone();
        for (int i = 0; i < result.Length; i++)
        {
            if (source[i] == ForestDensityLevel.None) continue;
            float rank = Hash(i % 128, i / 128, 3746399) * 100;
            if (percent < 100 && rank >= percent) result[i] = ForestDensityLevel.None;
            if (percent > 100 && rank < percent - 100) result[i] = ForestDensityLevel.High;
        }
        return result;
    }

    internal static void Draw(Color32[] pixels, ForestDensityLevel[] mask, MountainStyle style, MapSize size)
    {
        if (mask == null) return;
        const int w = EditorReliefPreview.Width, h = EditorReliefPreview.Height;
        float cellWidth = MapData.WorldSizeFor(size, style).x / 128;
        bool indoor = style == MountainStyle.SkiIndoor;
        int lowBlock = Mathf.Clamp(Mathf.RoundToInt((indoor ? 2f : 3f) / cellWidth), 1, 8);
        int highBlock = Mathf.Clamp(Mathf.RoundToInt((indoor ? 1f : 1.5f) / cellWidth), 1, 8);
        int radius = Mathf.Max(1, Mathf.RoundToInt(2.5f / cellWidth));
        for (int y = 71; y >= 0; y--)
        for (int x = 0; x < 128; x++)
        {
            var level = mask[y * 128 + x];
            if (level == ForestDensityLevel.None) continue;
            bool high = level == ForestDensityLevel.High;
            int blockSize = high ? highBlock : lowBlock;
            if (!IsChosenSlot(x, y, blockSize, high ? 119149029 : 85920343) ||
                (high && Hash(x, y, 55276489) < .12f)) continue;
            float jitter = high ? .78f : 1.35f;
            int cx = Mathf.FloorToInt((x + .5f + (Hash(x, y, 44522385) - .5f) * jitter) * w / 128);
            int cy = Mathf.FloorToInt((y + .5f + (Hash(x, y, 114554055) - .5f) * jitter) * h / 72);
            for (int dy = -radius; dy <= radius; dy++)
            {
                int py = cy + dy;
                if ((uint)py >= h) continue;
                int span = (radius - dy + 1) / 2;
                for (int dx = -span; dx <= span; dx++)
                    if ((uint)(cx + dx) < w)
                        pixels[py * w + cx + dx] = dx < 0 ? new Color32(68, 105, 76, 255) : new Color32(40, 79, 65, 255);
            }
        }
    }
    internal const string Credit = "Sentinel-2 Land Cover 2024 © Impact Observatory, Microsoft, Esri (CC BY 4.0)";
    internal const string Source = "https://www.arcgis.com/home/item.html?id=cfcb7609de5f478eb7666240902d4d3d";
    private const int Pixels = 512;
    private const string Service = "https://ic.imagery1.arcgis.com/arcgis/rest/services/Sentinel2_10m_LandCover/ImageServer/exportImage";
    // Explicit class colours: trees (2) green, clouds (10) blue, known non-tree land black.
    private const string Rule = "{\"rasterFunction\":\"Colormap\",\"rasterFunctionArguments\":{\"Colormap\":[[1,0,0,0],[2,0,255,0],[4,0,0,0],[5,0,0,0],[7,0,0,0],[8,0,0,0],[9,0,0,0],[10,0,0,255],[11,0,0,0]]}}";

    internal static UnityWebRequest Request(ReliefExtent selection)
    {
        var b = selection.Bounds();
        double world = ReliefExtent.WorldCircumference;
        string bbox = FormattableString.Invariant($"{(b.X-.5)*world:R},{(.5-b.Y-b.Height)*world:R},{(b.X+b.Width-.5)*world:R},{(.5-b.Y)*world:R}");
        var request = UnityWebRequest.Get(Service + "?f=image&format=png32&adjustAspectRatio=false&bboxSR=3857&imageSR=3857" +
            $"&bbox={bbox}&size={Pixels},{Pixels}&interpolation=RSP_NearestNeighbor&time=1719792000000&renderingRule=" + UnityWebRequest.EscapeURL(Rule));
        request.timeout = 20;
        return request;
    }

    internal static ForestDensityLevel[] Read(byte[] png, ReliefExtent selection, ForestDensityLevel[] previous)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        try
        {
            if (!ImageConversion.LoadImage(texture, png) || texture.width != Pixels || texture.height != Pixels)
                throw new ReliefImportException(ReliefText.ForestUnavailable);
            var pixels = texture.GetPixels32();
            var bounds = selection.Bounds();
            var mask = previous?.Length == 128 * 72 ? (ForestDensityLevel[])previous.Clone() : new ForestDensityLevel[128 * 72];
            bool anyData = false;
            for (int y = 0; y < 72; y++)
            for (int x = 0; x < 128; x++)
            {
                int known = 0, trees = 0;
                for (int j = 0; j < 4; j++)
                for (int i = 0; i < 4; i++)
                {
                    var (wx, wy) = selection.World((x + (i + .5) / 4) / 128, 1 - (y + (j + .5) / 4) / 72);
                    int px = Mathf.Clamp((int)((wx-bounds.X) / bounds.Width * Pixels), 0, Pixels-1);
                    int py = Mathf.Clamp((int)((1 - (wy-bounds.Y) / bounds.Height) * Pixels), 0, Pixels-1);
                    var c = pixels[py * Pixels + px];
                    if (c.a == 0 || c.r != 0 || c.b != 0 || (c.g != 0 && c.g != 255)) continue;
                    known++;
                    if (c.g == 255) trees++;
                }
                if (known == 0) continue;
                anyData = true;
                mask[y * 128 + x] = trees == 0 ? ForestDensityLevel.None :
                    trees * 2 >= known ? ForestDensityLevel.High : ForestDensityLevel.Low;
            }
            if (!anyData) throw new ReliefImportException(ReliefText.ForestUnavailable);
            return mask;
        }
        finally { UnityEngine.Object.Destroy(texture); }
    }
}
