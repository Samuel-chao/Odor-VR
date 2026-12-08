using System;
using UnityEditor;
using UnityEngine;
using Random = System.Random;

namespace OdorStudy.Editor
{
    public static partial class BuildGreenhouse
    {
        private readonly struct SurfaceTextures
        {
            public SurfaceTextures(Texture2D color, Texture2D normal)
            {
                Color = color;
                Normal = normal;
            }

            public Texture2D Color { get; }
            public Texture2D Normal { get; }
        }

        private static void AddSurface(Material material, SurfaceTextures textures, Vector2 tiles, float relief)
        {
            material.SetTexture("_BaseMap", textures.Color);
            material.SetTexture("_BumpMap", textures.Normal);
            material.SetTextureScale("_BaseMap", tiles);
            material.SetFloat("_BumpScale", relief);
            material.EnableKeyword("_NORMALMAP");
            EditorUtility.SetDirty(material);
        }

        private static SurfaceTextures BuildGravelSurface()
        {
            const int size = 512;
            const int cells = 26;
            var random = new Random(923);
            var pebbles = new Pebble[cells, cells];
            for (int row = 0; row < cells; row++)
            {
                for (int col = 0; col < cells; col++)
                {
                    float angle = Range(random, 0f, Mathf.PI * 2f);
                    pebbles[col, row] = new Pebble(
                        Range(random, .12f, .88f), Range(random, .12f, .88f),
                        Range(random, .29f, .54f), Range(random, .80f, 1.45f),
                        Mathf.Cos(angle), Mathf.Sin(angle),
                        Range(random, .40f, .71f), Range(random, -.047f, .067f));
                }
            }

            var colors = new Color32[size * size];
            var height = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + .5f) / size;
                    float v = (y + .5f) / size;
                    float gravelX = u * cells;
                    float gravelY = v * cells;
                    int nearestCol = Mathf.FloorToInt(gravelX);
                    int nearestRow = Mathf.FloorToInt(gravelY);
                    float sand = Noise(u, v, 96, 96, 18);
                    float speckle = Noise(u, v, 198, 198, 22);
                    float patch = Noise(u, v, 7, 7, 81);
                    float raised = 0f;
                    float stoneLight = 0f;
                    float warmth = 0f;
                    float border = 0f;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int col = nearestCol + dx;
                            int row = nearestRow + dy;
                            Pebble stone = pebbles[Wrap(col, cells), Wrap(row, cells)];
                            float deltaX = gravelX - col - stone.X;
                            float deltaY = gravelY - row - stone.Y;
                            float a = (deltaX * stone.Cos + deltaY * stone.Sin) / stone.Radius;
                            float b = (deltaY * stone.Cos - deltaX * stone.Sin) * stone.Aspect / stone.Radius;
                            float radius = a * a + b * b + (speckle - .5f) * .17f;
                            float dome = Mathf.Pow(Mathf.Max(0f, 1f - radius), .65f) * stone.Radius;
                            if (dome <= raised)
                                continue;
                            raised = dome;
                            stoneLight = stone.Light;
                            warmth = stone.Warmth;
                            border = Mathf.Clamp01((1f - radius) * 8f);
                        }
                    }

                    float baseTone = .30f + .057f * sand + .055f * patch;
                    float brightness = Mathf.Lerp(baseTone,
                        stoneLight * (.90f + .08f * sand + .075f * patch), border);
                    float stoneTint = warmth * border;
                    int index = y * size + x;
                    colors[index] = new Color(brightness + .044f + stoneTint,
                        brightness + .024f + stoneTint * .26f, brightness - .032f - stoneTint * .33f);
                    height[index] = raised + .018f * sand + .009f * speckle;
                }
            }
            return SaveSurface("Gravel Texture", size, colors, height, 3.4f);
        }

        private readonly struct Pebble
        {
            public Pebble(float x, float y, float radius, float aspect, float cos, float sin, float light, float warmth)
            {
                X = x;
                Y = y;
                Radius = radius;
                Aspect = aspect;
                Cos = cos;
                Sin = sin;
                Light = light;
                Warmth = warmth;
            }

            public readonly float X;
            public readonly float Y;
            public readonly float Radius;
            public readonly float Aspect;
            public readonly float Cos;
            public readonly float Sin;
            public readonly float Light;
            public readonly float Warmth;
        }

        private enum Finish
        {
            Timber,
            Clay,
            Soil
        }

        private static SurfaceTextures BuildFinishSurface(Finish finish)
        {
            const int size = 256;
            var colors = new Color32[size * size];
            var height = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + .5f) / size;
                    float v = (y + .5f) / size;
                    float coarse = Noise(u, v, 6, 12, 10);
                    float fine = Noise(u, v, 125, 125, 71);
                    float tone;
                    float relief;
                    switch (finish)
                    {
                        case Finish.Timber:
                            // The grain runs along local U, with slower wandering
                            // rings and a second, finer layer of long fibres.
                            float offset = Noise(u, v, 6, 8, 19);
                            float rings = .5f + .5f * Mathf.Sin(2f * Mathf.PI * (v * 26f + (offset - .5f) * 2.5f));
                            float fibre = Noise(u, v, 12, 123, 32);
                            float groove = Mathf.Pow(rings, 5f) * .55f + fibre * .45f;
                            relief = .11f * groove + .035f * coarse;
                            tone = .79f + .14f * coarse + .11f * groove + .045f * fine;
                            break;
                        case Finish.Clay:
                            float bands = Noise(u, v, 18, 46, 67);
                            relief = .034f * bands + .035f * fine;
                            tone = .78f + .16f * coarse + .085f * bands + .045f * fine;
                            break;
                        default:
                            float clumps = Noise(u, v, 39, 39, 4);
                            relief = .16f * clumps + .065f * fine;
                            tone = .62f + .16f * coarse + .19f * clumps + .10f * fine;
                            break;
                    }

                    int index = y * size + x;
                    height[index] = relief;
                    colors[index] = new Color(tone, tone * .993f, tone * .976f);
                }
            }
            return SaveSurface(finish + " Surface", size, colors, height, 2f);
        }

        private static SurfaceTextures SaveSurface(string name, int size, Color32[] colors, float[] height, float strength)
        {
            var texture = MakeSurfaceTexture(name, size, colors, false);
            var normals = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int index = y * size + x;
                    float slopeX = height[y * size + Wrap(x - 1, size)] - height[y * size + Wrap(x + 1, size)];
                    float slopeY = height[Wrap(y - 1, size) * size + x] - height[Wrap(y + 1, size) * size + x];
                    var normal = new Vector3(slopeX * strength, slopeY * strength, 1f).normalized;
                    normals[index] = new Color(normal.x * .5f + .5f, normal.y * .5f + .5f, normal.z * .5f + .5f);
                }
            }
            return new SurfaceTextures(texture, MakeSurfaceTexture(name + " Normal", size, normals, true));
        }

        private static Texture2D MakeSurfaceTexture(string name, int size, Color32[] pixels, bool linear)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 6
            };
            texture.SetPixels32(pixels);
            texture.Apply();
            return SaveAsset(texture, name.Replace(" ", "") + ".asset");
        }

        private static float Noise(float u, float v, int repeatX, int repeatY, int seed)
        {
            float x = u * repeatX;
            float y = v * repeatY;
            int i = Mathf.FloorToInt(x);
            int j = Mathf.FloorToInt(y);
            float s = x - i;
            float t = y - j;
            s *= s * (3f - 2f * s);
            t *= t * (3f - 2f * t);
            int a = Wrap(i, repeatX);
            int b = Wrap(i + 1, repeatX);
            int c = Wrap(j, repeatY);
            int d = Wrap(j + 1, repeatY);
            return Mathf.Lerp(Mathf.Lerp(GridSample(a, c, seed), GridSample(b, c, seed), s),
                Mathf.Lerp(GridSample(a, d, seed), GridSample(b, d, seed), s), t);
        }

        private static int Wrap(int index, int limit) => (index + limit) % limit;

        private static float GridSample(int x, int y, int seed)
        {
            unchecked
            {
                uint bits = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                bits = (bits ^ (bits >> 13)) * 1274126177u;
                return ((bits ^ (bits >> 16)) & 0xFFFFu) / 65535f;
            }
        }
    }
}
