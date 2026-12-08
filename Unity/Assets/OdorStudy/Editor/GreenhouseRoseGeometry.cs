using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace OdorStudy.Editor
{
    public static partial class BuildGreenhouse
    {
        private sealed partial class Scenery
        {
            // The variants are authored once per scene rebuild, then batched with the existing materials.
            private readonly RoseModel[] detailedRoses =
            {
                CreateRoseModel(4723), CreateRoseModel(8191),
                CreateRoseModel(16477), CreateRoseModel(28447)
            };

            private void AddDetailedRose(BatchedGeometry geometry, Vector3 root, float size, float turn, Material flower)
            {
                int shape = Mathf.Abs(Mathf.FloorToInt(turn * .19f + root.x * 17f + root.z * 41f));
                RoseModel model = detailedRoses[shape % detailedRoses.Length];
                Quaternion pose = Quaternion.Euler(0f, turn, 0f);
                Vector3 scale = Vector3.one * size;
                geometry.Add(model.Flower, flower, root, pose, scale);
                geometry.Add(model.Foliage, leaf, root, pose, scale);
                geometry.Add(model.SoftGrowth, lightLeaf, root, pose, scale);
            }

            private static RoseModel CreateRoseModel(int seed)
            {
                var random = new Random(seed);
                var bloom = new RoseMesh();
                var foliage = new RoseMesh();
                var softGrowth = new RoseMesh();
                var tip = new Vector3(Range(random, -.013f, .013f), Range(random, .426f, .440f),
                    Range(random, -.012f, .012f));

                var stemPath = new Vector3[7];
                for (int i = 0; i < stemPath.Length; i++)
                    stemPath[i] = StemAt(i / (float)(stemPath.Length - 1), tip);
                foliage.AddTube(stemPath, .0065f, .0032f);

                float firstBranch = Range(random, 0f, 360f);
                for (int level = 0; level < 3; level++)
                {
                    float t = .30f + level * .225f + Range(random, -.025f, .025f);
                    float angle = firstBranch + level * 137.5f + Range(random, -10f, 10f);
                    Vector3 shoot = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    AddCompoundLeaf(foliage, softGrowth, StemAt(t, tip), shoot,
                        Range(random, .90f, 1.04f) * (1f - level * .065f), level == 2, random);
                }

                Quaternion tilt = Quaternion.Euler(Range(random, -15f, -8f), 0f, Range(random, -10f, 12f));
                float start = Range(random, 0f, 360f);
                AddPetalWhorl(bloom, random, tip, tilt, start, 5, .020f, .108f, -.007f, .082f, .061f, 6, 4);
                AddPetalWhorl(bloom, random, tip, tilt, start + 39f, 5, .014f, .080f, .004f, .095f, .047f, 5, 4);
                AddPetalWhorl(bloom, random, tip, tilt, start + 77f, 5, .007f, .048f, .013f, .103f, .032f, 4, 4);
                AddPetalWhorl(bloom, random, tip, tilt, start + 109f, 3, .004f, .026f, .019f, .108f, .024f, 4, 3);

                // The small calyx under the outer petals remains visible from a seated side view.
                for (int i = 0; i < 5; i++)
                {
                    Vector3 outwards = Quaternion.Euler(0f, start + i * 72f, 0f) * Vector3.forward;
                    Vector3 calyxStart = tip + Vector3.down * .009f;
                    AddLeaflet(foliage, calyxStart, calyxStart + .063f * outwards + Vector3.up * .021f,
                        .014f, -.005f, 1f, 4);
                }

                return new RoseModel(bloom.ToMesh("Rose petals"), foliage.ToMesh("Rose stem and leaves"),
                    softGrowth.ToMesh("Rose young leaves and veins"));
            }

            private static Vector3 StemAt(float t, Vector3 tip)
            {
                float bend = Mathf.Sin(t * Mathf.PI) * t;
                return new Vector3(tip.x * t * t + bend * .019f, tip.y * t,
                    tip.z * t * t - bend * .014f);
            }

            private static void AddPetalWhorl(RoseMesh mesh, Random random, Vector3 tip, Quaternion tilt,
                float start, int count, float baseRadius, float rimRadius, float floor, float top, float halfWidth,
                int lengthSteps, int widthSteps)
            {
                for (int i = 0; i < count; i++)
                {
                    float angle = start + i * 360f / count + Range(random, -7f, 7f);
                    Quaternion around = Quaternion.Euler(0f, angle, 0f);
                    float radius = rimRadius * Range(random, .93f, 1.04f);
                    float rim = top + Range(random, -.003f, .003f);
                    float spread = halfWidth * Range(random, .92f, 1.04f);
                    float skew = Range(random, -.004f, .004f);
                    float edgeWave = Range(random, .0008f, .0026f);

                    mesh.AddSheet(lengthSteps, widthSteps, (t, u) =>
                    {
                        float side = u * u;
                        float outer = Mathf.SmoothStep(0f, 1f, t);
                        float cup = Mathf.Lerp(baseRadius, radius, Mathf.Sin(t * Mathf.PI * .43f));
                        cup -= side * radius * .22f * t;
                        float width = spread * Mathf.Lerp(.10f, 1f, Mathf.Sin(t * Mathf.PI * .68f));
                        float lip = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.72f, 1f, t));
                        cup -= lip * radius * .12f;
                        float height = Mathf.Lerp(floor, rim, outer) + .012f * side * Mathf.Sin(Mathf.PI * t);
                        height -= lip * (.012f * side + edgeWave * Mathf.Cos((u + .2f) * Mathf.PI * .90f));
                        return tip + tilt * (around * new Vector3(u * width + skew * t * t, height, cup));
                    });
                }
            }

            private static void AddCompoundLeaf(RoseMesh foliage, RoseMesh softGrowth, Vector3 origin, Vector3 ahead,
                float scale, bool young, Random random)
            {
                Vector3 side = Vector3.Cross(Vector3.up, ahead);
                Vector3 baseNode = origin + ahead * (.038f * scale) + Vector3.up * (.027f * scale);
                Vector3 middleNode = origin + ahead * (.078f * scale) + Vector3.up * (.053f * scale);
                Vector3 terminalBase = origin + ahead * (.115f * scale) + Vector3.up * (.077f * scale);
                foliage.AddTube(new[] { origin, baseNode, middleNode, terminalBase }, .0027f, .0010f);

                RoseMesh surface = young ? softGrowth : foliage;
                RoseMesh vein = young ? foliage : softGrowth;
                Vector3 terminalTip = terminalBase + ahead * (.097f * scale)
                    + side * (Range(random, -.012f, .012f) * scale) + Vector3.down * (.014f * scale);
                AddLeaflet(surface, terminalBase, terminalTip, .037f * scale, .018f * scale,
                    Range(random, -.8f, .8f), 8, vein);

                int pairs = young ? 1 : 2;
                for (int pair = 0; pair < pairs; pair++)
                {
                    for (int handedness = -1; handedness <= 1; handedness += 2)
                    {
                        Vector3 node = pair == 0 ? baseNode : middleNode;
                        float lean = handedness * Range(random, .060f, .074f);
                        Vector3 end = node + (ahead * (.063f + pair * .006f) + side * lean
                            + Vector3.up * Range(random, -.026f, .032f)) * scale;
                        AddLeaflet(surface, node, end, (.027f + pair * .003f) * scale,
                            .014f * scale, handedness * Range(random, .24f, .72f), 8);
                    }
                }
            }

            private static void AddLeaflet(RoseMesh mesh, Vector3 start, Vector3 end, float halfWidth,
                float bow, float twist, int teethSteps, RoseMesh vein = null)
            {
                Vector3 transverse = Vector3.Cross(Vector3.up, end - start).normalized;
                Vector3 LeafAt(float t, float u)
                {
                    int row = Mathf.RoundToInt(t * teethSteps);
                    float teeth = row % 2 == 0 ? .89f : 1f;
                    float arc = Mathf.Max(0f, Mathf.Sin(Mathf.PI * t));
                    float width = halfWidth * Mathf.Pow(arc, .77f) * teeth * Mathf.Lerp(1.10f, .83f, t);
                    float fold = bow * arc * (1f - .76f * Mathf.Abs(u));
                    float curl = twist * halfWidth * u * arc * t * .52f;
                    return Vector3.Lerp(start, end, t) + transverse * (u * width)
                        + Vector3.up * (fold + curl);
                }

                mesh.AddSheet(teethSteps, 2, LeafAt);
                if (vein == null)
                    return;

                // A narrow raised midrib and two dark/light secondary ribs follow the surface.
                AddVein(vein, LeafAt(.11f, 0f), LeafAt(.47f, 0f), LeafAt(.91f, 0f), halfWidth * .032f);
                AddVein(vein, LeafAt(.29f, 0f), LeafAt(.48f, -.40f), LeafAt(.66f, -.70f), halfWidth * .018f);
                AddVein(vein, LeafAt(.46f, 0f), LeafAt(.59f, .40f), LeafAt(.73f, .64f), halfWidth * .018f);
            }

            private static void AddVein(RoseMesh mesh, Vector3 start, Vector3 bend, Vector3 end, float width)
            {
                Vector3 lift = Vector3.up * (width * .73f + .0004f);
                mesh.AddTube(new[] { start + lift, bend + lift, end + lift }, width, width * .25f, 3);
            }

            private sealed class RoseModel
            {
                public readonly Mesh Flower;
                public readonly Mesh Foliage;
                public readonly Mesh SoftGrowth;

                public RoseModel(Mesh flower, Mesh foliage, Mesh softGrowth)
                {
                    Flower = flower;
                    Foliage = foliage;
                    SoftGrowth = softGrowth;
                }
            }



            private sealed class RoseMesh
            {
                private readonly List<Vector3> vertices = new List<Vector3>();
                private readonly List<int> triangles = new List<int>();
                private readonly List<Vector3> normals = new List<Vector3>();

                public void AddSheet(int rows, int columns, Func<float, float, Vector3> sample)
                {
                    // Give each side its own normals so backlit petals remain shaded like thin surfaces.
                    int first = vertices.Count;
                    for (int row = 0; row <= rows; row++)
                    {
                        float position = row / (float)rows;
                        for (int column = 0; column <= columns; column++)
                        {
                            float side = 2f * column / columns - 1f;
                            vertices.Add(sample(position, side));
                            normals.Add(SheetNormal(sample, position, side));
                        }
                    }

                    int stride = columns + 1;
                    int backside = (rows + 1) * stride;
                    for (int i = 0; i < backside; i++)
                    {
                        vertices.Add(vertices[first + i]);
                        normals.Add(-normals[first + i]);
                    }
                    for (int row = 0; row < rows; row++)
                    {
                        for (int column = 0; column < columns; column++)
                        {
                            int a = first + row * stride + column;
                            int b = a + 1;
                            int c = a + stride + 1;
                            int d = a + stride;
                            AddQuad(triangles, a, b, c, d);
                            // Reverse winding without changing the triangulation diagonal.
                            AddQuad(triangles, a + backside, d + backside, c + backside, b + backside);
                        }
                    }
                }

                private static Vector3 SheetNormal(Func<float, float, Vector3> sample, float position, float side)
                {
                    const float step = .007f;
                    // Evaluate inside the sheet to avoid a zero tangent at a pointed end.
                    float interior = Mathf.Clamp(position, 2f * step, 1f - 2f * step);
                    Vector3 across = sample(interior, Mathf.Min(1f, side + step))
                        - sample(interior, Mathf.Max(-1f, side - step));
                    Vector3 along = sample(interior + step, side) - sample(interior - step, side);
                    return Vector3.Cross((across / step).normalized, (along / step).normalized).normalized;
                }


                public void AddTube(Vector3[] path, float startRadius, float endRadius, int sides = 6)
                {
                    int first = vertices.Count;
                    int last = path.Length - 1;
                    for (int ring = 0; ring <= last; ring++)
                    {
                        Vector3 tangent = (path[Mathf.Min(last, ring + 1)] - path[Mathf.Max(0, ring - 1)]).normalized;
                        Vector3 reference = Mathf.Abs(Vector3.Dot(tangent, Vector3.up)) > .9f
                            ? Vector3.right : Vector3.up;
                        Vector3 normal = Vector3.Cross(tangent, reference).normalized;
                        Vector3 binormal = Vector3.Cross(tangent, normal);
                        float radius = Mathf.Lerp(startRadius, endRadius, ring / (float)last);
                        for (int side = 0; side < sides; side++)
                        {
                            float angle = side * Mathf.PI * 2f / sides;
                            Vector3 offset = normal * Mathf.Cos(angle) + binormal * Mathf.Sin(angle);
                            vertices.Add(path[ring] + radius * offset);
                            normals.Add(offset);
                        }
                    }

                    for (int ring = 0; ring < last; ring++)
                    {
                        for (int side = 0; side < sides; side++)
                        {
                            int a = first + ring * sides + side;
                            int b = first + ring * sides + (side + 1) % sides;
                            AddQuad(triangles, a, b, b + sides, a + sides);
                        }
                    }
                }

                public Mesh ToMesh(string name)
                {
                    var mesh = new Mesh { name = name };
                    mesh.SetVertices(vertices);
                    mesh.SetTriangles(triangles, 0);
                    mesh.SetNormals(normals);
                    return mesh;
                }
            }
        }
    }
}

