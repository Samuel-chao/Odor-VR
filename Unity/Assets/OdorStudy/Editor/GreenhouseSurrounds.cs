using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Random = System.Random;

namespace OdorStudy.Editor
{
    public static partial class BuildGreenhouse
    {
        private sealed partial class Scenery
        {
            private const float ScenicHalfWidth = 36f;
            private const float ScenicNear = -34f;
            private const float ScenicFar = 48f;

            private void AddScenicSurrounds(Transform root)
            {
                Transform exterior = Node(root, "Garden Beyond Glass", Vector3.zero);
                var terrain = new BatchedGeometry(exterior, "Textured Garden Terrain");
                Material ground = Lit("Weathered Garden Ground", 0xFFFFFF, 0f, .12f);
                ground.SetTexture("_BaseMap", GardenGroundTexture());
                EditorUtility.SetDirty(ground);

                var foliage = new[]
                {
                    Lit("Woodland Deep Sage", 0x405244),
                    Lit("Woodland Muted Olive", 0x4F6050),
                    Lit("Woodland Light Sage", 0x626F57)
                };
                Material bark = Lit("Weathered Woodland Bark", 0x53564A);
                Mesh groundMesh = GardenGroundMesh();
                Mesh canopy = GardenCanopyMesh(14, 7);
                Mesh scrub = GardenCanopyMesh(10, 6);
                Mesh distantCanopy = GardenCanopyMesh(8, 5);
                Mesh tuft = GardenTuftMesh();
                var random = new Random(301);

                terrain.Add(groundMesh, ground, Vector3.zero, Quaternion.identity, Vector3.one);
                terrain.Write(castShadows: false);
                for (int side = -1; side <= 1; side += 2)
                {
                    var sidePlanting = new BatchedGeometry(exterior, side < 0 ? "West Hedgerow" : "East Hedgerow");
                    for (int i = 0; i < 20; i++)
                    {
                        float z = -14f + 1.58f * i + Range(random, -.45f, .45f);
                        float x = side * (7.9f + Mathf.Sin(z * .23f) + Range(random, -.7f, .8f));
                        AddHedge(sidePlanting, scrub, foliage, random, x, z, Range(random, .87f, 1.41f), 5);
                    }

                    for (int i = 0; i < 14; i++)
                    {
                        float z = -14.2f + i * 2.43f + Range(random, -.81f, .81f);
                        float x = side * Range(random, 9f, 13.1f);
                        AddHedge(sidePlanting, distantCanopy, foliage, random, x, z, Range(random, 1.38f, 2.29f), 4);
                    }

                    for (int i = 0; i < 7; i++)
                    {
                        float z = -16f + i * 5.9f + Range(random, -2.8f, 2.8f);
                        float x = side * Range(random, 13.6f, 19.8f);
                        AddGardenTree(sidePlanting, canopy, bark, foliage, random, x, z, Range(random, 4.3f, 6.6f));
                    }

                    for (int i = 0; i < 7; i++)
                    {
                        float z = -18f + i * 7.5f + Range(random, -3.6f, 3.6f);
                        float x = side * Range(random, 22f, 31f);
                        AddGardenTree(sidePlanting, distantCanopy, bark, foliage, random, x, z, Range(random, 6.2f, 9.3f));
                    }

                    sidePlanting.Write(castShadows: false);
                }

                var distantPlanting = new BatchedGeometry(exterior, "Distant Woodland");
                for (int i = -6; i <= 6; i++)
                {
                    float x = 3.44f * i + Range(random, -1.4f, 1.4f);
                    float z = Range(random, 25.6f, 41.3f);
                    AddGardenTree(distantPlanting, distantCanopy, bark, foliage, random, x, z, Range(random, 5.1f, 9.1f));

                    if (i != 0)
                        AddHedge(distantPlanting, distantCanopy, foliage, random, x * .77f, Range(random, 17.3f, 27.1f),
                            Range(random, 1.1f, 2.3f), 4);
                }

                distantPlanting.Write(castShadows: false);
                var groundcover = new BatchedGeometry(exterior, "Grass Fringe");
                for (int i = 0; i < 350; i++)
                {
                    float x = Range(random, -13.4f, 13.4f);
                    float z = Range(random, -19.3f, 24.6f);
                    if (DistanceFromShell(x, z) < .54f || PathCoverage(x, z) > .45f)
                        continue;

                    groundcover.Add(tuft, foliage[i % foliage.Length], GroundAt(x, z) - Vector3.up * .02f,
                        Quaternion.Euler(0f, Range(random, 0f, 360f), 0f),
                        Vector3.one * Range(random, .50f, 1.32f));
                }

                // The exterior has no colliders and cannot shadow the experiment.
                groundcover.Write(castShadows: false);
                Object.DestroyImmediate(groundMesh);
                Object.DestroyImmediate(canopy);
                Object.DestroyImmediate(scrub);
                Object.DestroyImmediate(distantCanopy);
                Object.DestroyImmediate(tuft);
            }

            private void AddFrameDetails(BatchedGeometry steel)
            {
                Material foundation = Lit("Weathered Foundation Stone", 0x817F73);
                Material fitting = Lit("Patinated Frame Fittings", 0x6D7770, .44f, .34f);
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * HalfWidth;
                    Box(steel, foundation, new Vector3(x, -.016f, 0f),
                        new Vector3(.17f, .14f, 2f * HalfLength));
                    Box(steel, frame, new Vector3(x + .045f * side, Eaves - .036f, 0f),
                        new Vector3(.145f, .066f, 2f * HalfLength));
                    Box(steel, fitting, new Vector3(x + .098f * side, Eaves - .007f, 0f),
                        new Vector3(.025f, .027f, 2f * HalfLength));

                    for (int bay = 1; bay < 10; bay++)
                    {
                        float z = -HalfLength + 2f * bay;
                        Box(steel, fitting, new Vector3(x - .047f * side, Eaves - .123f, z),
                            new Vector3(.013f, .15f, .132f));
                        Box(steel, fitting, new Vector3(x - .047f * side, .128f, z),
                            new Vector3(.013f, .096f, .109f));
                    }

                    foreach (float z in new[] { -HalfLength, HalfLength })
                        Box(steel, foundation, new Vector3(side * 2.52f, -.016f, z),
                            new Vector3(2.96f, .14f, .15f));
                }

                Box(steel, fitting, new Vector3(0f, Ridge + .017f, 0f),
                    new Vector3(.16f, .040f, 2f * HalfLength));
            }

            private void AddHedge(BatchedGeometry geometry, Mesh canopy, Material[] foliage, Random random,
                float x, float z, float height, int clumps)
            {
                float turn = Range(random, 0f, 360f);
                for (int part = 0; part < clumps; part++)
                {
                    float width = Range(random, .78f, 1.32f);
                    Quaternion around = Quaternion.Euler(0f, turn + part * 137.5f, 0f);
                    Vector3 direction = around * Vector3.forward;
                    float spread = part < 2 ? .35f : .60f;
                    Vector3 foot = GroundAt(x + direction.x * spread, z + direction.z * spread);
                    float crownHeight = height * Range(random, .63f, 1.04f);
                    geometry.Add(canopy, foliage[random.Next(foliage.Length)], foot + Vector3.up * (crownHeight * .35f),
                        around * Quaternion.Euler(Range(random, -9f, 9f), 0f, 0f),
                        new Vector3(width, crownHeight, Range(random, .93f, 1.48f)));
                }
            }

            private void AddGardenTree(BatchedGeometry geometry, Mesh canopy, Material bark, Material[] foliage,
                Random random, float x, float z, float height)
            {
                Vector3 root = GroundAt(x, z) - Vector3.up * .05f;
                var bend = root + new Vector3(Range(random, -.29f, .29f), height * .21f, Range(random, -.29f, .29f));
                var fork = bend + new Vector3(Range(random, -.49f, .49f), height * Range(random, .16f, .28f),
                    Range(random, -.45f, .45f));
                Vector3 crown = root + new Vector3(Range(random, -.67f, .67f), height * Range(random, .64f, .81f),
                    Range(random, -.52f, .52f));
                AddGardenBranch(geometry, bark, root, bend, height * .045f);
                AddGardenBranch(geometry, bark, bend, fork, height * .035f);
                AddGardenBranch(geometry, bark, fork, crown, height * .025f);

                float turn = Range(random, 0f, 360f);
                for (int i = 0; i < 10; i++)
                {
                    Quaternion angle = Quaternion.Euler(0f, turn + i * 137.5f, 0f);
                    float radius = i < 4 ? Range(random, .06f, .11f) : Range(random, .12f, .24f);
                    Vector3 tip = crown + angle * new Vector3(height * radius,
                        height * Range(random, -.19f, .08f), 0f);
                    if (i == 4 || i == 7)
                        AddGardenBranch(geometry, bark, fork, tip, height * .015f);

                    float width = height * Range(random, .20f, .30f);
                    float foliageHeight = height * Range(random, .24f, .40f);
                    Vector3 tilt = new Vector3(Range(random, -24f, 24f), 0f, Range(random, -18f, 18f));
                    geometry.Add(canopy, foliage[i % foliage.Length], tip, angle * Quaternion.Euler(tilt),
                        new Vector3(width, foliageHeight, width * Range(random, .77f, 1.16f)));
                }
            }

            private void AddGardenBranch(BatchedGeometry geometry, Material bark, Vector3 start, Vector3 end, float width)
            {
                Vector3 axis = end - start;
                geometry.Add(stem, bark, (start + end) * .5f, Quaternion.FromToRotation(Vector3.up, axis),
                    new Vector3(width, axis.magnitude * .5f, width));
            }

            private static Vector3 GroundAt(float x, float z)
            {
                float beyond = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 9f, DistanceFromShell(x, z)));
                float rise = .72f * Mathf.PerlinNoise(x * .042f + 5.2f, z * .046f + 8.1f)
                    + .19f * Mathf.PerlinNoise(x * .17f + 10.7f, z * .16f - 5f);
                return new Vector3(x, -.105f + beyond * (rise - .13f), z);
            }

            private static float DistanceFromShell(float x, float z)
            {
                return Mathf.Max(Mathf.Abs(x) - HalfWidth, Mathf.Abs(z) - HalfLength);
            }

            private static float PathCoverage(float x, float z)
            {
                float perimeter = 1f - Mathf.SmoothStep(0f, 1f,
                    Mathf.InverseLerp(.46f, .80f, DistanceFromShell(x, z)));
                float beyondDoor = Mathf.Max(0f, Mathf.Abs(z) - HalfLength);
                float route = .68f * Mathf.Sin(.23f * beyondDoor) + .029f * beyondDoor;
                float passage = (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.81f, 1.31f, Mathf.Abs(x - route))))
                    * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(9.5f, 10f, Mathf.Abs(z)))
                    * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 16f, beyondDoor)));
                return Mathf.Max(perimeter, passage);
            }

            private static Mesh GardenGroundMesh()
            {
                const int steps = 49;
                var points = new List<Vector3>();
                var uvs = new List<Vector2>();
                var triangles = new List<int>();
                for (int row = 0; row <= steps; row++)
                {
                    for (int col = 0; col <= steps; col++)
                    {
                        float u = col / (float)steps;
                        float v = row / (float)steps;
                        points.Add(GroundAt(Mathf.Lerp(-ScenicHalfWidth, ScenicHalfWidth, u),
                            Mathf.Lerp(ScenicNear, ScenicFar, v)));
                        uvs.Add(new Vector2(u, v));
                        if (row < steps && col < steps)
                        {
                            int index = row * (steps + 1) + col;
                            AddQuad(triangles, index, index + steps + 1, index + steps + 2, index + 1);
                        }
                    }
                }
                var mesh = new Mesh { name = "Scenic Ground Surface" };
                mesh.SetVertices(points);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                return mesh;
            }

            private static Texture2D GardenGroundTexture()
            {
                const int size = 512;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Garden Grass and Gravel" };
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Trilinear;
                texture.anisoLevel = 4;
                var pixels = new Color32[size * size];
                Color turfShade = new Color32(74, 83, 66, 255);
                Color turfLight = new Color32(130, 136, 106, 255);
                Color dustShade = new Color32(126, 118, 100, 255);
                Color dustLight = new Color32(166, 152, 130, 255);
                for (int row = 0; row < size; row++)
                {
                    float z = Mathf.Lerp(ScenicNear, ScenicFar, (row + .5f) / size);
                    for (int col = 0; col < size; col++)
                    {
                        float x = Mathf.Lerp(-ScenicHalfWidth, ScenicHalfWidth, (col + .5f) / size);
                        float tufts = Mathf.PerlinNoise(x * .49f + 2.7f, z * .44f + 16.9f);
                        float patches = Mathf.PerlinNoise(x * .17f + 18.8f, z * .13f + 31.2f);
                        float grains = Mathf.PerlinNoise(x * 4.67f + 12.5f, z * 4.13f + 8.1f);
                        Color turf = Color.Lerp(turfShade, turfLight, tufts * .35f + patches * .48f + grains * .17f);
                        Color dust = Color.Lerp(dustShade, dustLight, grains * .62f + tufts * .38f);
                        float mask = Mathf.Clamp01(PathCoverage(x, z) + (tufts - .5f) * .15f);
                        pixels[row * size + col] = Color.Lerp(turf, dust, mask);
                    }
                }

                texture.SetPixels32(pixels);
                texture.Apply();
                return SaveAsset(texture, "GardenGrassAndGravel.asset");
            }

            private static Mesh GardenCanopyMesh(int turns, int rings)
            {
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var triangles = new List<int>();
                for (int vertical = 0; vertical <= rings; vertical++)
                {
                    float elevation = Mathf.PI * vertical / rings;
                    for (int horizontal = 0; horizontal <= turns; horizontal++)
                    {
                        float turn = horizontal % turns * 2f * Mathf.PI / turns;
                        Vector3 direction = new Vector3(Mathf.Sin(elevation) * Mathf.Cos(turn),
                            Mathf.Cos(elevation), Mathf.Sin(elevation) * Mathf.Sin(turn));
                        vertices.Add(CanopySurface(direction));

                        Vector3 up = Mathf.Abs(direction.y) > .92f ? Vector3.right : Vector3.up;
                        Vector3 tangent = Vector3.Cross(up, direction).normalized * .035f;
                        Vector3 bitangent = Vector3.Cross(direction, tangent);
                        Vector3 slopeX = CanopySurface((direction + tangent).normalized)
                            - CanopySurface((direction - tangent).normalized);
                        Vector3 slopeY = CanopySurface((direction + bitangent).normalized)
                            - CanopySurface((direction - bitangent).normalized);
                        normals.Add(Vector3.Cross(slopeX, slopeY).normalized);
                        if (vertical < rings && horizontal < turns)
                        {
                            int index = vertical * (turns + 1) + horizontal;
                            AddQuad(triangles, index, index + 1, index + turns + 2, index + turns + 1);
                        }
                    }
                }

                var mesh = new Mesh { name = "Smooth Irregular Foliage" };
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetTriangles(triangles, 0);
                return mesh;
            }

            private static Vector3 CanopySurface(Vector3 direction)
            {
                float shape = Mathf.PerlinNoise(direction.x * 1.8f + direction.y * 1.3f + 9f,
                    direction.z * 1.8f + direction.y * .8f + 14f);
                float texture = Mathf.PerlinNoise(direction.x * 4.1f + direction.y * 3.7f + 22f,
                    direction.z * 4.1f - direction.y + 8f);
                return direction * (.50f + .13f * (shape - .5f) + .045f * (texture - .5f));
            }

            private static Mesh GardenTuftMesh()
            {
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var triangles = new List<int>();
                for (int blade = 0; blade < 5; blade++)
                {
                    Quaternion lean = Quaternion.Euler(0f, blade * 137.5f, 0f);
                    float width = .018f + .004f * (blade % 3);
                    float height = .13f + .022f * (blade % 4);
                    Vector3 foot = lean * (Vector3.forward * (.019f + .009f * blade));
                    int index = vertices.Count;
                    vertices.Add(foot - lean * Vector3.right * width);
                    vertices.Add(foot + lean * Vector3.right * width);
                    vertices.Add(foot + lean * new Vector3(width * .5f, height * .61f, .037f));
                    vertices.Add(foot + lean * new Vector3(-width * .5f, height * .61f, .037f));
                    vertices.Add(foot + lean * new Vector3(0f, height, .084f));
                    for (int normal = 0; normal < 5; normal++)
                        normals.Add(Vector3.up);
                    AddQuad(triangles, index, index + 1, index + 2, index + 3);
                    AddQuad(triangles, index + 3, index + 2, index + 1, index);
                    triangles.AddRange(new[] { index + 3, index + 2, index + 4, index + 4, index + 2, index + 3 });
                }

                var mesh = new Mesh { name = "Sparse Grass Tuft" };
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetTriangles(triangles, 0);
                return mesh;
            }
        }
    }
}
