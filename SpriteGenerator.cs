using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using DCommonPixelFormat = Vortice.DCommon.PixelFormat;
using DCommonAlphaMode = Vortice.DCommon.AlphaMode;

namespace AsteroidMinerD2D;

enum AsteroidType { Iron, Gold, Crystal }

sealed class SpriteAtlas : IDisposable
{
    public required ID2D1Bitmap Ship { get; init; }
    public required ID2D1Bitmap ThrusterA { get; init; }
    public required ID2D1Bitmap ThrusterB { get; init; }
    public required ID2D1Bitmap LaserBolt { get; init; }
    public required ID2D1Bitmap[] IronAsteroids { get; init; }
    public required ID2D1Bitmap[] GoldAsteroids { get; init; }
    public required ID2D1Bitmap[] CrystalAsteroids { get; init; }
    public required ID2D1Bitmap IronOre { get; init; }
    public required ID2D1Bitmap GoldOre { get; init; }
    public required ID2D1Bitmap CrystalOre { get; init; }

    public ID2D1Bitmap GetAsteroid(AsteroidType type, int variant) => type switch
    {
        AsteroidType.Iron => IronAsteroids[variant % IronAsteroids.Length],
        AsteroidType.Gold => GoldAsteroids[variant % GoldAsteroids.Length],
        _ => CrystalAsteroids[variant % CrystalAsteroids.Length]
    };

    public ID2D1Bitmap GetOre(AsteroidType type) => type switch
    {
        AsteroidType.Iron => IronOre,
        AsteroidType.Gold => GoldOre,
        _ => CrystalOre
    };

    public void Dispose()
    {
        Ship.Dispose();
        ThrusterA.Dispose();
        ThrusterB.Dispose();
        LaserBolt.Dispose();
        foreach (var b in IronAsteroids) b.Dispose();
        foreach (var b in GoldAsteroids) b.Dispose();
        foreach (var b in CrystalAsteroids) b.Dispose();
        IronOre.Dispose();
        GoldOre.Dispose();
        CrystalOre.Dispose();
    }
}

static class SpriteGenerator
{
    public static SpriteAtlas GenerateAll(ID2D1RenderTarget rt) => new()
    {
        Ship = CreateShipSprite(rt),
        ThrusterA = CreateThrusterSprite(rt, 1.0f),
        ThrusterB = CreateThrusterSprite(rt, 0.72f),
        LaserBolt = CreateLaserSprite(rt),
        IronAsteroids =
        [
            CreateAsteroidSprite(rt, AsteroidType.Iron, 101),
            CreateAsteroidSprite(rt, AsteroidType.Iron, 202),
            CreateAsteroidSprite(rt, AsteroidType.Iron, 303)
        ],
        GoldAsteroids =
        [
            CreateAsteroidSprite(rt, AsteroidType.Gold, 404),
            CreateAsteroidSprite(rt, AsteroidType.Gold, 505),
            CreateAsteroidSprite(rt, AsteroidType.Gold, 606)
        ],
        CrystalAsteroids =
        [
            CreateAsteroidSprite(rt, AsteroidType.Crystal, 707),
            CreateAsteroidSprite(rt, AsteroidType.Crystal, 808),
            CreateAsteroidSprite(rt, AsteroidType.Crystal, 909)
        ],
        IronOre = CreateOreSprite(rt, 0.55f, 0.85f, 0.95f),
        GoldOre = CreateOreSprite(rt, 1.00f, 0.82f, 0.22f),
        CrystalOre = CreateOreSprite(rt, 0.95f, 0.30f, 0.95f)
    };

    static ID2D1Bitmap CreateShipSprite(ID2D1RenderTarget rt)
    {
        var c = new PixelCanvas(32, 32);

        // Wingtip laser barrels
        c.FillRect(4, 11, 2, 8, 0.45f, 0.52f, 0.62f, 1f);
        c.FillRect(26, 11, 2, 8, 0.45f, 0.52f, 0.62f, 1f);
        c.FillRect(4, 10, 2, 2, 0.25f, 1.00f, 0.65f, 1f);
        c.FillRect(26, 10, 2, 2, 0.25f, 1.00f, 0.65f, 1f);

        // Swept industrial wings & hull with directional shading
        for (int y = 2; y <= 27; y++)
        {
            float halfW = y switch
            {
                < 10 => (y - 2) * 0.65f + 1.5f,
                < 20 => 6.5f + (y - 10) * 0.72f,
                < 25 => 13.5f - (y - 20) * 0.4f,
                _ => 6.0f
            };

            for (int x = 0; x < 32; x++)
            {
                float dx = x - 15.5f;
                if (MathF.Abs(dx) > halfW) continue;

                // Cutout notch near tail engines
                if (y >= 24 && MathF.Abs(dx) is > 2.2f and < 5.2f) continue;

                float shade = 0.72f - (dx / 16f) * 0.28f - (y / 32f) * 0.14f;
                float r = 0.68f * shade;
                float g = 0.76f * shade;
                float b = 0.86f * shade;

                // Yellow industrial mining stripes on wings
                if (y is >= 17 and <= 21 && MathF.Abs(dx) is >= 7.5f and <= 10.5f)
                {
                    r = 0.96f * (shade + 0.12f);
                    g = 0.74f * (shade + 0.12f);
                    b = 0.15f * (shade + 0.12f);
                }

                // Center fuselage spine highlight
                if (MathF.Abs(dx) < 2.3f && y > 4)
                {
                    r += 0.12f;
                    g += 0.14f;
                    b += 0.18f;
                }

                c.SetPixel(x, y, r, g, b, 1f);
            }
        }

        // Glowing cyan cockpit canopy
        c.FillEllipse(15.5f, 12.5f, 3.0f, 5.2f, 0.12f, 0.72f, 0.92f, 1f);
        c.FillEllipse(14.7f, 11.2f, 1.3f, 2.5f, 0.72f, 0.97f, 1.00f, 1f);

        // Twin thruster nozzles
        c.FillRect(10, 26, 4, 3, 0.25f, 0.28f, 0.34f, 1f);
        c.FillRect(18, 26, 4, 3, 0.25f, 0.28f, 0.34f, 1f);
        c.FillRect(11, 28, 2, 1, 0.35f, 0.85f, 1.00f, 1f);
        c.FillRect(19, 28, 2, 1, 0.35f, 0.85f, 1.00f, 1f);

        c.AddOutline(0.08f, 0.10f, 0.16f, 0.95f);
        return c.ToBitmap(rt);
    }

    static ID2D1Bitmap CreateThrusterSprite(ID2D1RenderTarget rt, float lengthScale)
    {
        var c = new PixelCanvas(16, 16);
        float maxLen = 14f * lengthScale;

        for (int y = 0; y < 16; y++)
        {
            float t = y / maxLen;
            if (t > 1f) continue;

            float radius = (1f - t) * 4.5f;
            for (int x = 0; x < 16; x++)
            {
                float d = MathF.Abs(x - 7.5f) / MathF.Max(0.5f, radius);
                if (d >= 1f) continue;

                float intensity = (1f - d) * (1f - t);
                float r = MathF.Min(1f, 0.30f + intensity * 1.1f);
                float g = MathF.Min(1f, 0.65f + intensity * 0.8f);
                float b = 1.0f;
                c.BlendPixel(x, y, r, g, b, intensity * 0.95f);
            }
        }
        return c.ToBitmap(rt);
    }

    static ID2D1Bitmap CreateLaserSprite(ID2D1RenderTarget rt)
    {
        var c = new PixelCanvas(12, 24);
        for (int y = 0; y < 24; y++)
        {
            float vy = (y - 11.5f) / 11.5f;
            for (int x = 0; x < 12; x++)
            {
                float vx = (x - 5.5f) / 5.5f;
                float dist = MathF.Sqrt(vx * vx + vy * vy * 0.65f);
                if (dist >= 1f) continue;

                float glow = MathF.Pow(1f - dist, 1.8f);
                float core = MathF.Max(0f, 1f - dist * 2.2f);
                float r = 0.25f * glow + 0.75f * core;
                float g = 1.00f * glow + 0.40f * core;
                float b = 0.55f * glow + 0.55f * core;
                c.SetPixel(x, y, r, g, b, MathF.Min(1f, glow * 1.4f));
            }
        }
        return c.ToBitmap(rt);
    }

    static ID2D1Bitmap CreateAsteroidSprite(ID2D1RenderTarget rt, AsteroidType type, int seed)
    {
        const int size = 48;
        var c = new PixelCanvas(size, size);
        var rng = new Random(seed);

        float p1 = (float)(rng.NextDouble() * Math.Tau);
        float p2 = (float)(rng.NextDouble() * Math.Tau);
        float p3 = (float)(rng.NextDouble() * Math.Tau);
        float a1 = 1.8f + (float)rng.NextDouble() * 1.8f;
        float a2 = 1.2f + (float)rng.NextDouble() * 1.4f;
        float a3 = 0.8f + (float)rng.NextDouble() * 1.0f;

        (float br, float bg, float bb) = type switch
        {
            AsteroidType.Iron => (0.56f, 0.59f, 0.64f),
            AsteroidType.Gold => (0.54f, 0.47f, 0.36f),
            _ => (0.34f, 0.26f, 0.44f)
        };

        // Pre-generate craters
        int craterCount = rng.Next(4, 7);
        var craters = new (float X, float Y, float R)[craterCount];
        for (int i = 0; i < craterCount; i++)
        {
            float ang = (float)(rng.NextDouble() * Math.Tau);
            float dist = (float)(rng.NextDouble() * 11.0);
            craters[i] = (
                23.5f + MathF.Cos(ang) * dist,
                23.5f + MathF.Sin(ang) * dist,
                2.5f + (float)rng.NextDouble() * 3.8f);
        }

        // Pre-generate mineral vein / crystal clusters
        int veinCount = type == AsteroidType.Iron ? 2 : 6;
        var veins = new (float X, float Y, float R)[veinCount];
        for (int i = 0; i < veinCount; i++)
        {
            float ang = (float)(rng.NextDouble() * Math.Tau);
            float dist = 3f + (float)(rng.NextDouble() * 11.5);
            veins[i] = (
                23.5f + MathF.Cos(ang) * dist,
                23.5f + MathF.Sin(ang) * dist,
                2.0f + (float)rng.NextDouble() * 2.8f);
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - 23.5f;
                float dy = y - 23.5f;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float angle = MathF.Atan2(dy, dx);

                float edgeRadius = 17.8f
                    + a1 * MathF.Sin(2f * angle + p1)
                    + a2 * MathF.Cos(3f * angle + p2)
                    + a3 * MathF.Sin(5f * angle + p3);

                if (dist > edgeRadius) continue;

                // Pseudo-3D top-left lighting
                float nx = dx / edgeRadius;
                float ny = dy / edgeRadius;
                float nz = MathF.Sqrt(MathF.Max(0.05f, 1f - nx * nx - ny * ny));
                float light = Math.Clamp(nx * -0.52f + ny * -0.56f + nz * 0.65f, 0.20f, 1.18f);

                // Subtle procedural rock grain
                float grain = ((Hash(x, y, seed) & 0xFF) / 255f - 0.5f) * 0.16f;
                float shade = light + grain;

                // Apply craters
                foreach (var cr in craters)
                {
                    float cdx = x - cr.X;
                    float cdy = y - cr.Y;
                    float cd = MathF.Sqrt(cdx * cdx + cdy * cdy);
                    if (cd < cr.R)
                    {
                        shade *= 0.68f + (cd / cr.R) * 0.18f;
                        if (cdx + cdy > cr.R * 0.65f) shade += 0.16f; // sunlit rim
                    }
                }

                float r = br * shade;
                float g = bg * shade;
                float b = bb * shade;

                // Embed ore veins
                foreach (var v in veins)
                {
                    float vd = MathF.Sqrt((x - v.X) * (x - v.X) + (y - v.Y) * (y - v.Y));
                    if (vd < v.R)
                    {
                        float strength = 1f - vd / v.R;
                        if (type == AsteroidType.Gold)
                        {
                            r = Lerp(r, 1.00f, strength * 0.90f);
                            g = Lerp(g, 0.84f, strength * 0.90f);
                            b = Lerp(b, 0.18f, strength * 0.90f);
                        }
                        else if (type == AsteroidType.Crystal)
                        {
                            r = Lerp(r, 1.00f, strength * 0.95f);
                            g = Lerp(g, 0.34f, strength * 0.95f);
                            b = Lerp(b, 0.98f, strength * 0.95f);
                        }
                        else
                        {
                            r = Lerp(r, 0.72f, strength * 0.55f);
                            g = Lerp(g, 0.86f, strength * 0.55f);
                            b = Lerp(b, 0.95f, strength * 0.55f);
                        }
                    }
                }

                c.SetPixel(x, y, r, g, b, 1f);
            }
        }

        c.AddOutline(0.08f, 0.08f, 0.12f, 0.95f);
        return c.ToBitmap(rt);
    }

    static ID2D1Bitmap CreateOreSprite(ID2D1RenderTarget rt, float r, float g, float b)
    {
        const int size = 20;
        var c = new PixelCanvas(size, size);

        // Soft outer glow
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - 9.5f) / 9.5f;
                float dy = (y - 9.5f) / 9.5f;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < 1f)
                {
                    float glow = MathF.Pow(1f - d, 2.4f) * 0.55f;
                    c.BlendPixel(x, y, r, g, b, glow);
                }

                // Faceted diamond crystal core
                float manhattan = MathF.Abs(x - 9.5f) * 1.15f + MathF.Abs(y - 9.5f) * 0.95f;
                if (manhattan < 6.0f)
                {
                    float facet = (x < 10 && y < 10) ? 1.25f : (x >= 10 && y >= 10) ? 0.68f : 0.95f;
                    c.SetPixel(x, y, r * facet, g * facet, b * facet, 1f);
                }
            }
        }

        // Specular glint
        c.SetPixel(8, 7, 1f, 1f, 1f, 1f);
        c.SetPixel(9, 7, 1f, 1f, 1f, 0.85f);
        c.SetPixel(8, 8, 1f, 1f, 1f, 0.85f);
        return c.ToBitmap(rt);
    }

    static int Hash(int x, int y, int seed)
    {
        unchecked
        {
            int h = seed * 374761393 + x * 668265263 + y * 2147483647;
            h = (h ^ (h >> 13)) * 1274126177;
            return h ^ (h >> 16);
        }
    }

    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    sealed class PixelCanvas(int width, int height)
    {
        readonly float[] _r = new float[width * height];
        readonly float[] _g = new float[width * height];
        readonly float[] _b = new float[width * height];
        readonly float[] _a = new float[width * height];

        public void SetPixel(int x, int y, float r, float g, float b, float a)
        {
            if (x < 0 || x >= width || y < 0 || y >= height) return;
            int i = y * width + x;
            _r[i] = Math.Clamp(r, 0f, 1f);
            _g[i] = Math.Clamp(g, 0f, 1f);
            _b[i] = Math.Clamp(b, 0f, 1f);
            _a[i] = Math.Clamp(a, 0f, 1f);
        }

        public void BlendPixel(int x, int y, float r, float g, float b, float a)
        {
            if (x < 0 || x >= width || y < 0 || y >= height) return;
            int i = y * width + x;
            float sa = Math.Clamp(a, 0f, 1f);
            float da = _a[i];
            float outA = sa + da * (1f - sa);
            if (outA <= 0.0001f) return;

            _r[i] = (r * sa + _r[i] * da * (1f - sa)) / outA;
            _g[i] = (g * sa + _g[i] * da * (1f - sa)) / outA;
            _b[i] = (b * sa + _b[i] * da * (1f - sa)) / outA;
            _a[i] = outA;
        }

        public void FillRect(int x, int y, int w, int h, float r, float g, float b, float a)
        {
            for (int py = y; py < y + h; py++)
                for (int px = x; px < x + w; px++)
                    SetPixel(px, py, r, g, b, a);
        }

        public void FillEllipse(float cx, float cy, float rx, float ry, float r, float g, float b, float a)
        {
            int minX = Math.Max(0, (int)(cx - rx - 1));
            int maxX = Math.Min(width - 1, (int)(cx + rx + 1));
            int minY = Math.Max(0, (int)(cy - ry - 1));
            int maxY = Math.Min(height - 1, (int)(cy + ry + 1));

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = (x - cx) / rx;
                    float dy = (y - cy) / ry;
                    if (dx * dx + dy * dy <= 1f)
                        SetPixel(x, y, r, g, b, a);
                }
            }
        }

        public void AddOutline(float r, float g, float b, float a)
        {
            bool[] opaque = new bool[width * height];
            for (int i = 0; i < opaque.Length; i++)
                opaque[i] = _a[i] > 0.5f;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (opaque[y * width + x]) continue;

                    bool touches =
                        (x > 0 && opaque[y * width + (x - 1)]) ||
                        (x < width - 1 && opaque[y * width + (x + 1)]) ||
                        (y > 0 && opaque[(y - 1) * width + x]) ||
                        (y < height - 1 && opaque[(y + 1) * width + x]);

                    if (touches)
                        SetPixel(x, y, r, g, b, a);
                }
            }
        }

        public ID2D1Bitmap ToBitmap(ID2D1RenderTarget rt)
        {
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];

            for (int i = 0; i < width * height; i++)
            {
                float alpha = _a[i];
                int offset = i * 4;
                pixels[offset] = (byte)Math.Clamp((int)(_b[i] * alpha * 255f), 0, 255);     // B
                pixels[offset + 1] = (byte)Math.Clamp((int)(_g[i] * alpha * 255f), 0, 255); // G
                pixels[offset + 2] = (byte)Math.Clamp((int)(_r[i] * alpha * 255f), 0, 255); // R
                pixels[offset + 3] = (byte)Math.Clamp((int)(alpha * 255f), 0, 255);         // A
            }

            var pixelFormat = new DCommonPixelFormat(Format.B8G8R8A8_UNorm, DCommonAlphaMode.Premultiplied);
            var bitmap = rt.CreateBitmap(
                new SizeI(width, height),
                nint.Zero,
                (uint)stride,
                new BitmapProperties(pixelFormat, 96f, 96f));
            bitmap.CopyFromMemory(pixels, (uint)stride);
            return bitmap;
        }
    }
}