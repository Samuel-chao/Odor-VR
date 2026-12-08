using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace OdorStudy.Editor
{
    internal static class GreenhouseMeadow
    {
        private static readonly Color DeepTurf = Pigment(0x45805B);
        private static readonly Color LitTurf = Pigment(0x88B64D);
        private static readonly Color DistantTurf = Pigment(0x5F9890);
        private static readonly Color TurfPath = Pigment(0xC4AB78);
        private static readonly Color GrassRoot = Pigment(0x316841);
        private static readonly Color GrassTip = Pigment(0xA8CD63);
        private static readonly Color GrassCool = Pigment(0x66AB68);
        private static readonly Color SeedShade = Pigment(0xA9B76E);
        private static readonly Color SeedLight = Pigment(0xDCE4AA);

        internal static void Apply(Transform greenhouse, Shader toon, string assetFolder)
        {
            Transform garden = greenhouse.Find("Garden Beyond Glass");
            if (garden == null || garden.GetComponentInChildren<Collider>(true) != null)
                throw new InvalidOperationException("Only the visual garden can be replaced for the meadow preview.");
            garden.gameObject.SetActive(false);

            var meadow = new GameObject("Meadow beyond glass");
            meadow.transform.SetParent(greenhouse, false);
            string folder = BuildMeadowLook.EnsureFolder(assetFolder, "Meadow");

            Material landscape = Paint(toon, folder, "Meadow land", CullMode.Back);
            Material grass = Paint(toon, folder, "Meadow blades", CullMode.Off);
            grass.SetFloat("_SkyFill", .22f);
            grass.SetFloat("_DiffuseWrap", .48f);
            grass.SetFloat("_RimStrength", .02f);
            EditorUtility.SetDirty(grass);

            int triangles = Save(meadow.transform, folder, "Rolling turf and paths", Ground(), landscape);
            var random = new Random(7919);
            for (int side = -1; side <= 1; side += 2)
            {
                string bank = side < 0 ? "West" : "East";
                float minX = side < 0 ? -18f : 4.74f;
                float maxX = side < 0 ? -4.74f : 18f;
                triangles += Save(meadow.transform, folder, bank + " lower grass",
                    GrassPatch(random, minX, maxX, -16f, 6f), grass);
                triangles += Save(meadow.transform, folder, bank + " upper grass",
                    GrassPatch(random, minX, maxX, 6f, 29f), grass);
            }
            triangles += Save(meadow.transform, folder, "South gate grass",
                GrassPatch(random, -4.74f, 4.74f, -24f, -10.73f), grass);
            triangles += Save(meadow.transform, folder, "North gate grass",
                GrassPatch(random, -4.74f, 4.74f, 10.73f, 28f), grass);
            triangles += Save(meadow.transform, folder, "Meadow trees and stone", Landmarks(random), landscape);
            Debug.Log($"Meadow scenery built as eight meshes, {triangles:N0} triangles, with no colliders or shadow casters.");
        }

        private static Material Paint(Shader shader, string folder, string name, CullMode culling)
        {
            var material = new Material(shader) { name = name };
            material.SetColor("_BaseColor", Color.white);
            material.SetColor("_ShadeTint", Pigment(0xA8CFD4).gamma);
            material.SetColor("_MiddleTint", Pigment(0xD4E7CC).gamma);
            material.SetColor("_LightTint", Pigment(0xFFF2CB).gamma);
            material.SetFloat("_BandSoftness", .11f);
            material.SetFloat("_Cull", (float)culling);
            material.SetFloat("_TextureStrength", 0f);
            material.SetFloat("_VertexColorStrength", 1f);
            material.SetFloat("_SheenStrength", 0f);
            return BuildMeadowLook.Persist(material, $"{folder}/{name}.mat");
        }

        private static MeshData Ground()
        {
            const int columns = 144;
            const int rows = 175;
            var surface = new MeshData();
            for (int row = 0; row <= rows; row++)
            {
                float z = Mathf.Lerp(-54f, 90f, row / (float)rows);
                for (int column = 0; column <= columns; column++)
                {
                    float x = Mathf.Lerp(-65f, 65f, column / (float)columns);
                    float height = Height(x, z);
                    float field = Noise(x, z, .115f);
                    float wash = Mathf.Lerp(field, Noise(x + 9f, z - 4f, .28f), .13f);
                    Color meadow = Color.Lerp(DeepTurf, LitTurf, Mathf.SmoothStep(.12f, 1f, wash));
                    float distance = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z - 3f) * .86f);
                    meadow = Color.Lerp(meadow, DistantTurf, Mathf.InverseLerp(22f, 61f, distance) * .9f);
                    Color gravel = Color.Lerp(TurfPath * .80f, TurfPath, Noise(x, z, .77f));
                    surface.Add(new Vector3(x, height, z), Vector3.up, Color.Lerp(meadow, gravel, Path(x, z)));

                    if (row < rows && column < columns)
                    {
                        int first = row * (columns + 1) + column;
                        surface.Quad(first, first + columns + 1, first + columns + 2, first + 1);
                    }
                }
            }
            return surface;
        }

        private static MeshData GrassPatch(Random random, float minX, float maxX, float minZ, float maxZ)
        {
            const float spacing = .33f;
            var mesh = new MeshData();
            for (float z = minZ; z < maxZ; z += spacing)
            {
                for (float x = minX; x < maxX; x += spacing)
                {
                    float bladeX = x + Range(random, 0f, Mathf.Min(spacing, maxX - x));
                    float bladeZ = z + Range(random, 0f, Mathf.Min(spacing, maxZ - z));
                    if (Path(bladeX, bladeZ) > .35f)
                        continue;
                    float drift = Noise(bladeX * .69f, bladeZ * 1.28f, .41f);
                    float bank = Noise(bladeX, bladeZ, .19f);
                    if (Range(random, 0f, 1f) > .31f + .58f * drift)
                        continue;

                    float height = Mathf.Lerp(.24f, .53f, bank) * Range(random, .65f, 1.22f);
                    float yaw = Range(random, 0f, 2f * Mathf.PI);
                    Vector3 side = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
                    Vector3 upwind = new Vector3(.79f, 0f, -.52f);
                    Vector3 lean = height * (upwind * Range(random, .14f, .43f) + side * Range(random, -.15f, .17f));
                    Vector3 root = new Vector3(bladeX, Height(bladeX, bladeZ) - .04f, bladeZ);
                    Color top = Color.Lerp(GrassCool, GrassTip, Mathf.Clamp01(bank * .72f + drift * .55f));
                    Stroke(mesh, root, height, Range(random, .019f, .043f), side, lean, GrassRoot, top);

                    float seeds = Noise(bladeX * 1.28f + 16f, bladeZ * .77f, .32f);
                    if (seeds > .67f && Range(random, 0f, 1f) < .14f)
                    {
                        Vector3 stem = root + Vector3.up * height * .72f + lean * .34f;
                        float crown = Range(random, .12f, .20f);
                        Stroke(mesh, stem, crown, crown * .16f, side, lean * .43f, SeedShade, SeedLight);
                        Stroke(mesh, stem, crown * .96f, crown * .15f, Vector3.Cross(side, Vector3.up),
                            lean * .43f, SeedShade, SeedLight);
                    }
                }
            }
            return mesh;
        }

        private static void Stroke(MeshData mesh, Vector3 root, float height, float halfWidth,
            Vector3 right, Vector3 lean, Color bottom, Color top)
        {
            int first = mesh.Count;
            Vector3 upright = Vector3.up * height;
            Vector3 normal = (Vector3.up + Vector3.Cross(right, Vector3.up) * .46f).normalized;
            Vector3 waist = root + upright * .55f + lean * .38f;
            Color middle = Color.Lerp(bottom, top, .72f);
            mesh.Add(root - right * halfWidth * .48f, normal, bottom);
            mesh.Add(root + right * halfWidth * .48f, normal, bottom);
            mesh.Add(waist + right * halfWidth, normal, middle);
            mesh.Add(waist - right * halfWidth, normal, middle);
            mesh.Add(root + upright + lean, normal, top);
            mesh.Quad(first, first + 1, first + 2, first + 3);
            mesh.Triangle(first + 3, first + 2, first + 4);
        }

        private static MeshData Landmarks(Random random)
        {
            var mesh = new MeshData();
            PaintTree(mesh, random, -13f, 3f, 3.85f, false);
            PaintTree(mesh, random, 13f, 16.6f, 3.7f, false);
            PaintTree(mesh, random, 18f, -7f, 4.25f, false);
            PaintTree(mesh, random, -18f, -12f, 3.2f, false);
            PaintTree(mesh, random, -19f, 17f, 4.8f, true);
            PaintTree(mesh, random, 23f, 21f, 4.9f, true);
            for (int i = 0; i < 16; i++)
            {
                float x = -40f + i * 5.2f + Range(random, -1.7f, 1.7f);
                PaintTree(mesh, random, x, Range(random, 29f, 55f), Range(random, 2.3f, 4.9f), true);
            }

            StoneShelf(mesh, random, -15.8f, 11f, 1f);
            StoneShelf(mesh, random, 14.8f, 7f, .93f);
            StoneShelf(mesh, random, 23.9f, 20.4f, 1.21f);
            StoneShelf(mesh, random, -22.2f, -6.1f, 1.14f);
            return mesh;
        }

        private static void PaintTree(MeshData mesh, Random random, float x, float z, float size, bool distant)
        {
            Vector3 root = new Vector3(x, Height(x, z), z);
            Color shadow = Pigment(distant ? 0x397B79u : 0x326954u);
            Color light = Pigment(distant ? 0x6A9B83u : 0x7AAA52u);
            float slant = Range(random, -.38f, .45f);
            Vector3 crown = root + new Vector3(slant, size * .71f, 0f);
            Lobe(mesh, root + new Vector3(slant * .4f, size * .34f, 0f),
                new Vector3(size * .038f, size * .43f, size * .043f), 9,
                Pigment(0x59594C), Pigment(0x8E8268), random);
            for (int i = 0; i < 7; i++)
            {
                float angle = i * 2.39996f;
                float orbit = size * Range(random, .12f, .31f);
                Vector3 centre = crown + new Vector3(Mathf.Cos(angle) * orbit, size * Range(random, -.13f, .16f),
                    Mathf.Sin(angle) * orbit);
                Vector3 scale = size * new Vector3(Range(random, .24f, .36f), Range(random, .18f, .26f),
                    Range(random, .22f, .32f));
                Lobe(mesh, centre, scale, 10, shadow, light, random);
            }
        }

        private static void StoneShelf(MeshData mesh, Random random, float x, float z, float scale)
        {
            for (int i = 0; i < 4; i++)
            {
                float xx = x + i * .88f * scale;
                float zz = z + Range(random, -.63f, .63f);
                float height = Range(random, .34f, .95f) * scale;
                Lobe(mesh, new Vector3(xx, Height(xx, zz) + .07f, zz),
                    new Vector3(.9f * scale, height, Range(random, .71f, 1.23f) * scale), 7,
                    Pigment(0x777E72), Pigment(0xB9AC8E), random);
            }
        }

        private static void Lobe(MeshData mesh, Vector3 centre, Vector3 scale, int turns,
            Color shadow, Color light, Random random)
        {
            const int rings = 5;
            int first = mesh.Count;
            float phase = Range(random, 0f, 6.28f);
            for (int r = 0; r <= rings; r++)
            {
                float pitch = Mathf.PI * r / rings;
                for (int c = 0; c < turns; c++)
                {
                    float angle = c * (2f * Mathf.PI / turns) + phase;
                    float sin = Mathf.Sin(pitch);
                    var normal = new Vector3(Mathf.Cos(angle) * sin, Mathf.Cos(pitch), Mathf.Sin(angle) * sin);
                    float wobble = 1f + .11f * Mathf.Sin(angle * 3f + pitch + phase) * sin
                        + .07f * Mathf.Cos(angle * 5f - pitch * 2f) * sin;
                    float sun = Mathf.Clamp01(.46f + normal.y * .38f - normal.x * .14f + normal.z * .13f);
                    mesh.Add(centre + Vector3.Scale(normal * wobble, scale), normal, Color.Lerp(shadow, light, sun));
                    if (r < rings)
                    {
                        int here = first + r * turns + c;
                        int next = first + r * turns + (c + 1) % turns;
                        mesh.Quad(here, next, next + turns, here + turns);
                    }
                }
            }
        }

        private static float Height(float x, float z)
        {
            float shell = Mathf.Max(Mathf.Abs(x) - 4f, Mathf.Abs(z) - 10f);
            float rise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.65f, 9f, shell));
            float roll = Ridge(x, z, -15f, 8f, 8f, 13f) * 1.42f
                       + Ridge(x, z, 15f, 16f, 8.6f, 15f) * 1.55f
                       + Ridge(x, z, 14f, -17f, 10f, 10f) * 1.13f
                       + Ridge(x, z, -31f, 33f, 16f, 14f) * 3.4f
                       + Ridge(x, z, 27f, 49f, 22f, 16f) * 4.2f
                       + Ridge(x, z, -18f, 67f, 27f, 15f) * 5.2f;
            return -.112f + rise * (roll + (Noise(x, z, .105f) - .44f) * .37f);
        }

        private static float Ridge(float x, float z, float cx, float cz, float width, float length)
        {
            float side = (x - cx) / width;
            float forward = (z - cz) / length;
            return Mathf.Exp(-side * side - forward * forward);
        }

        private static float Path(float x, float z)
        {
            float shell = Mathf.Max(Mathf.Abs(x) - 4f, Mathf.Abs(z) - 10f);
            float apron = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.42f, .91f, shell));
            float exit = Mathf.Max(0f, Mathf.Abs(z) - 10f);
            float bend = .72f * Mathf.Sin(exit * .34f) + .10f * exit;
            float trail = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.57f, 1.24f, Mathf.Abs(x - bend)));
            return Mathf.Max(apron, trail * (1f - Mathf.InverseLerp(12f, 21f, exit)));
        }

        private static float Noise(float x, float z, float scale)
        {
            return Mathf.PerlinNoise(x * scale + 44.8f, z * scale + 73.26f);
        }

        private static float Range(Random random, float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

        private static Color Pigment(uint rgb)
        {
            Color color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
            return color.linear;
        }

        private static int Save(Transform exterior, string folder, string name, MeshData data, Material material)
        {
            var mesh = data.Create(name);
            if (name == "Rolling turf and paths")
                mesh.RecalculateNormals();
            mesh = BuildMeadowLook.Persist(mesh, $"{folder}/{name}.asset");
            var patch = new GameObject(name);
            patch.transform.SetParent(exterior, false);
            patch.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = patch.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return data.Triangles;
        }

        private sealed class MeshData
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Color32> colors = new List<Color32>();
            private readonly List<int> triangles = new List<int>();
            internal int Count => vertices.Count;
            internal int Triangles => triangles.Count / 3;

            internal void Add(Vector3 vertex, Vector3 normal, Color color)
            {
                vertices.Add(vertex);
                normals.Add(normal);
                colors.Add(color);
            }

            internal void Triangle(int a, int b, int c)
            {
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }

            internal void Quad(int a, int b, int c, int d)
            {
                Triangle(a, b, c);
                Triangle(a, c, d);
            }

            internal Mesh Create(string name)
            {
                var mesh = new Mesh { name = name };
                if (Count > ushort.MaxValue)
                    mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetColors(colors);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
