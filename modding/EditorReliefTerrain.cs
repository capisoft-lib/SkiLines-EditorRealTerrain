using System;
using System.Collections;
using System.Collections.Generic;
using SkiLines;
using UnityEngine;
using UnityEngine.Networking;

namespace SkiLinesModding;

internal sealed class ReliefImportException : InvalidOperationException
{
    internal ReliefImportException(ReliefText key) : base(EditorReliefLocale.Get(key)) { }
}

// Web Mercator, measured as fractions of the world. Y grows southward.
internal readonly struct ReliefExtent
{
    internal const double Aspect = 16d / 9;
    internal const double WorldCircumference = 40075016.686;
    internal readonly double X, Y, Width, Height;
    internal readonly double Angle;
    private readonly double cosine, sine;
    internal double CenterX => X + Width / 2;
    internal double CenterY => Y + Height / 2;
    internal double Longitude => CenterX * 360 - 180;
    internal double Latitude => Math.Atan(Math.Sinh(Math.PI * (1 - 2 * CenterY))) * 180 / Math.PI;
    internal double WidthMeters => Width * WorldCircumference * Math.Cos(Latitude * Math.PI / 180);
    internal double HeightMeters => Height * WorldCircumference * Math.Cos(Latitude * Math.PI / 180);

    internal ReliefExtent(double x, double y, double width, double height, double angle = 0)
        : this(x, y, width, height, angle, constrainCenter: true) { }

    private ReliefExtent(double x, double y, double width, double height, double angle, bool constrainCenter)
    {
        Width = width;
        Height = height;
        Angle = angle;
        cosine = Math.Cos(angle * Math.PI / 180);
        sine = Math.Sin(angle * Math.PI / 180);
        if (!constrainCenter)
        {
            X = x;
            Y = y;
            return;
        }
        double halfX = Math.Min(.5, (Math.Abs(cosine) * width + Math.Abs(sine) * height) / 2);
        double halfY = Math.Min(.5, (Math.Abs(sine) * width + Math.Abs(cosine) * height) / 2);
        X = Math.Max(halfX, Math.Min(1 - halfX, x + width / 2)) - width / 2;
        Y = Math.Max(halfY, Math.Min(1 - halfY, y + height / 2)) - height / 2;
    }

    internal static ReliefExtent Centered(double latitude, double longitude, double width, double aspect, double angle = 0)
        => FromCenter(latitude, longitude, width, aspect, angle, constrainCenter: true);

    internal static ReliefExtent FromCenter(double latitude, double longitude, double width, double aspect, double angle, bool constrainCenter)
    {
        double y = (1 - Math.Asinh(Math.Tan(latitude * Math.PI / 180)) / Math.PI) / 2;
        return new ReliefExtent((longitude + 180) / 360 - width / 2, y - width / aspect / 2, width, width / aspect, angle, constrainCenter);
    }

    internal (double X, double Y) World(double u, double v)
    {
        double dx = (u - .5) * Width, dy = (v - .5) * Height;
        return (CenterX + cosine * dx - sine * dy, CenterY + sine * dx + cosine * dy);
    }

    internal (double U, double V) Local(double x, double y)
    {
        double dx = x - CenterX, dy = y - CenterY;
        return (.5 + (cosine * dx + sine * dy) / Width, .5 + (-sine * dx + cosine * dy) / Height);
    }

    internal ReliefExtent Pan(Vector2 from, Vector2 to)
    {
        var start = World(from.x, from.y);
        var end = World(to.x, to.y);
        return new ReliefExtent(X + start.X - end.X, Y + start.Y - end.Y, Width, Height, Angle);
    }

    internal ReliefExtent Zoom(Vector2 around, double factor)
    {
        double width = Math.Max(EditorReliefTiles.MinimumBasemapWidth, Math.Min(1, Width * factor));
        double height = Height * width / Width;
        var before = World(around.x, around.y);
        return AtAnchor(before, around.x, around.y, width, height, Angle);
    }

    internal ReliefExtent WithAngle(double angle) => new(X, Y, Width, Height, angle, constrainCenter: false);

    private static ReliefExtent AtAnchor((double X, double Y) anchor, double u, double v, double width, double height, double angle)
    {
        double radians = angle * Math.PI / 180;
        double dx = (u - .5) * width, dy = (v - .5) * height;
        double x = anchor.X - Math.Cos(radians) * dx + Math.Sin(radians) * dy;
        double y = anchor.Y - Math.Sin(radians) * dx - Math.Cos(radians) * dy;
        return new ReliefExtent(x - width / 2, y - height / 2, width, height, angle);
    }

    internal ReliefExtent Select(Vector2 from, Vector2 to)
    {
        double dx = (double)to.x - from.x, dy = (double)to.y - from.y;
        bool left = dx < 0 || (dx == 0 && from.x > .5f);
        bool up = dy < 0 || (dy == 0 && from.y > .5f);
        double maxWidth = Width * (left ? from.x : 1d - from.x);
        double maxHeight = Height * (up ? from.y : 1d - from.y);
        double wantedWidth = Math.Max(Math.Abs(dx) * Width, Math.Abs(dy) * Height * Aspect);
        double width = Math.Min(wantedWidth, Math.Min(maxWidth, maxHeight * Aspect));
        double height = width / Aspect;
        double centerU = from.x + (left ? -width : width) / (2 * Width);
        double centerV = from.y + (up ? -height : height) / (2 * Height);
        var (x, y) = World(centerU, centerV);
        return new ReliefExtent(x - width / 2, y - height / 2, width, height, Angle);
    }

    internal ReliefExtent Bounds()
    {
        if (Angle == 0) return this;
        double halfX = (Math.Abs(cosine) * Width + Math.Abs(sine) * Height) / 2;
        double halfY = (Math.Abs(sine) * Width + Math.Abs(cosine) * Height) / 2;
        double x = Math.Max(0, CenterX - halfX), y = Math.Max(0, CenterY - halfY);
        return new ReliefExtent(x, y, Math.Min(1, CenterX + halfX) - x, Math.Min(1, CenterY + halfY) - y);
    }

    internal bool Contains(ReliefExtent area)
        => X <= area.X && Y <= area.Y && X + Width >= area.X + area.Width && Y + Height >= area.Y + area.Height;

    internal Rect Crop(ReliefExtent area)
    {
        var (u, v) = Local(area.CenterX, area.CenterY);
        double width = area.Width / Width, height = area.Height / Height;
        return new Rect((float)(u - width / 2), (float)(1 - v - height / 2), (float)width, (float)height);
    }
}

internal readonly struct ReliefAltitudeRange(float minimum, float maximum)
{
    internal ReliefAltitudeRange(MountainRegion region) : this(region.minAltitude, region.maxAltitude) { }
    internal float Minimum { get; } = minimum;
    internal float Maximum { get; } = maximum;
    internal float Span => Maximum - Minimum;
    internal bool IsValid => Minimum >= -12000 && Maximum <= 12000 && Maximum > Minimum;
}

internal static class ReliefMath
{
    internal static bool Clip(float origin, float delta, float max, ref float start, ref float end)
    {
        if (delta == 0) return origin >= 0 && origin <= max;
        float a = -origin / delta, b = (max - origin) / delta;
        start = Mathf.Max(start, Mathf.Min(a, b));
        end = Mathf.Min(end, Mathf.Max(a, b));
        return start <= end;
    }

    internal const int NativeSize = 128;

    // At our target of 50 geographic metres per game unit, the three vanilla
    // widths (64, 192, 288) cover 3.2, 9.6 and 14.4 km respectively.
    // Use the nearest width, favouring the larger map on an exact tie.
    internal static MapSize SuggestMapSize(double widthMeters)
    {
        // A Mercator round-trip can put an exact boundary a few ULPs below it.
        const double projectionToleranceMeters = 1e-8;
        if (widthMeters < 6400 - projectionToleranceMeters) return MapSize.Small;
        if (widthMeters < 12000 - projectionToleranceMeters) return MapSize.Medium;
        return MapSize.Large;
    }

    internal static int Spacing(ReliefExtent extent) => Math.Max(1, (int)Math.Round(extent.WidthMeters / (NativeSize - 1)));
    internal static float Decode(Color32 pixel) => pixel.r * 256 + pixel.g + pixel.b / 256f - 32768;
    internal static float Mix(float a, float b, double t) => a + (b - a) * (float)t;

    // The square sample grid covers a 16:9 map. Two horizontal binomial passes
    // and six vertical passes give almost the same smoothing radius on the ground.
    internal static float[] SmoothElevations(float[] heights)
    {
        var work = new float[heights.Length];
        var result = new float[heights.Length];
        var input = heights;
        for (int pass = 0; pass < 8; pass++)
        {
            bool horizontal = pass < 2;
            int stride = horizontal ? 1 : NativeSize;
            var output = pass % 2 == 0 ? work : result;
            for (int y = 0; y < NativeSize; y++)
            for (int x = 0; x < NativeSize; x++)
            {
                int i = y * NativeSize + x;
                int coordinate = horizontal ? x : y;
                // Keep the edge sample along this axis, preserving a constant slope to the boundary.
                output[i] = coordinate == 0 || coordinate == NativeSize - 1 ? input[i]
                    : input[i] + ((input[i - stride] - input[i]) + (input[i + stride] - input[i])) * .25f;
            }
            input = output;
        }
        return result;
    }

}

internal sealed class EditorReliefTiles : IDisposable
{
    internal sealed class TileCoverage
    {
        internal readonly Dictionary<(int, int), Color32[]> Tiles;
        internal readonly int Zoom, Left, Right, Top, Bottom;
        internal int Width => (Right - Left + 1) * TileSize;
        internal int Height => (Bottom - Top + 1) * TileSize;
        internal ReliefExtent Extent => new((double)Left / (1 << Zoom), (double)Top / (1 << Zoom),
            (double)Width / (TileSize << Zoom), (double)Height / (TileSize << Zoom));

        internal TileCoverage(Dictionary<(int, int), Color32[]> tiles, int zoom, int left, int right, int top, int bottom)
        {
            Tiles = tiles;
            Zoom = zoom;
            Left = left;
            Right = right;
            Top = top;
            Bottom = bottom;
        }

        internal Color32[] BuildAtlas()
        {
            var pixels = new Color32[Width * Height];
            foreach (var pair in Tiles)
            {
                int left = (pair.Key.Item1 - Left) * TileSize;
                int bottom = (Bottom - pair.Key.Item2) * TileSize;
                for (int row = 0; row < TileSize; row++)
                    Array.Copy(pair.Value, row * TileSize, pixels, (bottom + row) * Width + left, TileSize);
            }
            return pixels;
        }
    }

    private const int TileSize = 256;
    internal const int BasemapPixelWidth = 1107;
    private const int MaxBasemapZoom = 19;
    internal const double MinimumBasemapWidth = (double)BasemapPixelWidth / (TileSize << MaxBasemapZoom);
    private const int CacheSize = 64;
    private const int MaxRequestTiles = 32;
    private const string BasemapEndpoint = "https://server.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer/tile";
    private const string ElevationEndpoint = "https://elevation-tiles-prod.s3.amazonaws.com/terrarium";
    private readonly Dictionary<(bool topographic, int zoom, int x, int y), Color32[]> cache = new();
    private readonly Queue<(bool topographic, int zoom, int x, int y)> age = new();
    private readonly HashSet<UnityWebRequest> active = new();

    internal IEnumerator Read(ReliefExtent extent, int width, int height, Func<bool> canceled,
        Action<float[]> finish, Action<string> fail)
        => ReadTiles(extent, width, false, canceled,
            coverage => finish(ReadHeights(coverage, extent, width, height)), fail);

    internal IEnumerator ReadTopographic(ReliefExtent extent, Func<bool> canceled,
        Action<TileCoverage> finish, Action<string> fail)
        => ReadTiles(extent, BasemapPixelWidth, true, canceled, finish, fail);

    private IEnumerator ReadTiles(ReliefExtent extent, int width, bool topographic, Func<bool> canceled,
        Action<TileCoverage> finish, Action<string> fail)
    {
        double rasterZoom = Math.Log(width / (TileSize * extent.Width), 2);
        int zoom = topographic ? Math.Max(0, Math.Min(MaxBasemapZoom, (int)Math.Round(rasterZoom)))
            : Math.Max(0, Math.Min(14, (int)Math.Ceiling(rasterZoom + 1)));
        int x0, x1, y0, y1;
        var bounds = extent.Bounds();
        int tileLimit = topographic ? 42 : MaxRequestTiles;
        do
        {
            int size = TileSize << zoom;
            x0 = (int)Pixel(bounds.X, size) / TileSize;
            x1 = ((int)Pixel(bounds.X + bounds.Width, size) + 1) / TileSize;
            y0 = (int)Pixel(bounds.Y, size) / TileSize;
            y1 = ((int)Pixel(bounds.Y + bounds.Height, size) + 1) / TileSize;
            if ((x1 - x0 + 1) * (y1 - y0 + 1) <= tileLimit) break;
            zoom--;
        } while (zoom >= 0);

        var tiles = new Dictionary<(int, int), Color32[]>();
        var missing = new List<(int x, int y)>();
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            if (cache.TryGetValue((topographic, zoom, x, y), out var tile)) tiles.Add((x, y), tile);
            else missing.Add((x, y));
        }

        for (int first = 0; first < missing.Count; first += 4)
        {
            var batch = new List<((int x, int y) cell, UnityWebRequest request)>();
            try
            {
                for (int i = first; i < Math.Min(missing.Count, first + 4); i++)
                {
                    var cell = missing[i];
                    // Esri's raster endpoint places the row before the column.
                    var url = topographic ? $"{BasemapEndpoint}/{zoom}/{cell.y}/{cell.x}"
                        : $"{ElevationEndpoint}/{zoom}/{cell.x}/{cell.y}.png";
                    var request = UnityWebRequest.Get(url);
                    if (topographic) request.SetRequestHeader("User-Agent", $"SkiLines-EditorRelief/{EditorReliefPlugin.Version}");
                    request.timeout = topographic ? 8 : 12;
                    active.Add(request);
                    batch.Add((cell, request));
                    request.SendWebRequest();
                }
                foreach (var (cell, request) in batch)
                {
                    while (!canceled() && !request.isDone) yield return null;
                    if (canceled()) yield break;
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        fail(EditorReliefLocale.Get(ReliefText.TerrainUnavailable));
                        yield break;
                    }
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    try
                    {
                        if (!ImageConversion.LoadImage(texture, request.downloadHandler.data) || texture.width != TileSize || texture.height != TileSize)
                        {
                            fail(EditorReliefLocale.Get(ReliefText.BadTile));
                            yield break;
                        }
                        var pixels = texture.GetPixels32();
                        tiles.Add(cell, pixels);
                        var key = (topographic, zoom, cell.x, cell.y);
                        if (!cache.ContainsKey(key))
                        {
                            if (cache.Count == CacheSize) cache.Remove(age.Dequeue());
                            cache.Add(key, pixels);
                            age.Enqueue(key);
                        }
                    }
                    finally { UnityEngine.Object.Destroy(texture); }
                }
            }
            finally
            {
                foreach (var (_, request) in batch) Release(request);
            }
        }

        if (!canceled()) finish(new TileCoverage(tiles, zoom, x0, x1, y0, y1));
    }

    private static float[] ReadHeights(TileCoverage coverage, ReliefExtent extent, int width, int height)
    {
        int rasterSize = TileSize << coverage.Zoom;
        var result = new float[width * height];
        var tiles = coverage.Tiles;
        for (int y = 0; y < height; y++)
        {
            // Native arrays start at the south-west corner.
            for (int x = 0; x < width; x++)
            {
                var (worldX, worldY) = extent.World((double)x / (width - 1), 1 - (double)y / (height - 1));
                double px = Pixel(worldX, rasterSize), py = Pixel(worldY, rasterSize);
                int ix = (int)px, iy = (int)py;
                result[y * width + x] = HeightAtPixel(Sample(tiles, ix, iy), Sample(tiles, ix + 1, iy),
                    Sample(tiles, ix, iy + 1), Sample(tiles, ix + 1, iy + 1), px - ix, py - iy);
            }
        }
        return result;
    }

    private static double Pixel(double normalized, int size) => Math.Max(0, Math.Min(size - 1.001, normalized * size - .5));
    private static Color32 Sample(Dictionary<(int, int), Color32[]> tiles, int x, int y)
        => tiles[(x / TileSize, y / TileSize)][(TileSize - 1 - y % TileSize) * TileSize + x % TileSize];

    private static float HeightAtPixel(Color32 a, Color32 b, Color32 c, Color32 d, double u, double v)
        => ReliefMath.Mix(ReliefMath.Mix(ReliefMath.Decode(a), ReliefMath.Decode(b), u),
            ReliefMath.Mix(ReliefMath.Decode(c), ReliefMath.Decode(d), u), v);

    private void Release(UnityWebRequest request)
    {
        if (!active.Remove(request)) return;
        if (!request.isDone) request.Abort();
        request.Dispose();
    }

    public void Dispose()
    {
        foreach (var request in new List<UnityWebRequest>(active)) Release(request);
        cache.Clear();
        age.Clear();
    }
}
