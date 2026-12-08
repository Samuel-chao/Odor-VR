using System;
using UnityEditor;
using UnityEngine;

namespace OdorStudy.Editor
{
    public static partial class BuildGreenhouse
    {
        public static void EnsureEventProps(Transform greenhouse)
        {
            Transform stations = greenhouse.Find("Stations");
            var props = new EventProps();
            props.Add(stations, "S1_Door", "E_BELL", props.Bell);
            props.Add(stations, "S2_Bed", "E_KEY", props.Key);
            props.Add(stations, "S3_Bench", "E_POTS", props.Pots);
        }

        private sealed class EventProps
        {
            private readonly Mesh cube = PrimitiveMesh(PrimitiveType.Cube);
            private readonly Mesh cylinder = PrimitiveMesh(PrimitiveType.Cylinder);
            private readonly Mesh globe = PrimitiveMesh(PrimitiveType.Sphere);
            private readonly Mesh pot = SaveAsset(CreatePot(), "EventPlanterMesh.asset");
            private readonly Material brass = Lit("Event Brass", 0xD8A35A, .30f, .46f);
            private readonly Material brassShadow = Lit("Event Dark Brass", 0xA67338, .25f, .36f);
            private readonly Material blackIron = Lit("Event Matte Iron", 0x3A4240, .10f, .26f);
            private readonly Material basketWood = Lit("Event Basket Willow", 0x86644A, 0f, .26f);
            private readonly Material terracotta = Lit("Event Receiving Terra", 0xAE6448, 0f, .23f);
            private readonly Material blue = Lit("Event Cobalt Blue", 0x2055D2, .15f, .40f);
            private readonly Material green = Lit("Event Lime Green", 0x77CB20, 0f, .30f);

            internal void Add(Transform stations, string stationName, string id,
                Func<Transform, AnimationClip, Vector3> build)
            {
                Transform anchor = stations.Find($"{stationName}/EventAnchor");
                if (anchor == null)
                    throw new InvalidOperationException($"Missing event anchor at {stationName}.");
                if (anchor.GetComponent<GreenhouseEvent>() != null)
                    return;

                string clipPath = $"{StudyPath}/Audio/Events/{id}.wav";
                AudioClip sound = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
                if (sound == null)
                    throw new InvalidOperationException($"Cannot load the event sound at {clipPath}.");

                var clip = new AnimationClip
                {
                    name = id + " motion",
                    frameRate = 60f,
                    legacy = true,
                    wrapMode = WrapMode.ClampForever
                };
                Vector3 soundPosition = build(anchor, clip);
                clip = SaveAsset(clip, id + "_motion.anim");
                clip.SampleAnimation(anchor.gameObject, 0f);

                var audio = Node(anchor, "Spatial Sound", soundPosition).gameObject.AddComponent<AudioSource>();
                audio.clip = sound;
                audio.spatialBlend = 1f;
                audio.dopplerLevel = 0f;
                audio.playOnAwake = false;
                audio.loop = false;
                audio.rolloffMode = AudioRolloffMode.Logarithmic;
                audio.minDistance = 2f;
                audio.maxDistance = 12f;
                anchor.gameObject.AddComponent<GreenhouseEvent>().SetAssets(clip, audio);
            }

            internal Vector3 Bell(Transform anchor, AnimationClip clip)
            {
                // The narrow iron stand occupies the open space between the door-station plants.
                Vector3 upright = new Vector3(.185f, -.4f, .095f);
                const float pivotY = .152f;
                Part(anchor, "Mount Foot", cube, blackIron, upright + Vector3.up * .010f,
                    new Vector3(.100f, .020f, .106f));
                Beam(anchor, "Mount Upright", blackIron, upright + Vector3.up * .015f,
                    new Vector3(upright.x, pivotY + .076f, upright.z), .014f);
                Beam(anchor, "Mount Arm", blackIron, new Vector3(upright.x, pivotY + .076f, upright.z),
                    new Vector3(0, pivotY + .076f, 0), .012f);
                Beam(anchor, "Mount Short Hanger", blackIron, new Vector3(0, pivotY + .076f, 0),
                    new Vector3(0, pivotY, 0), .010f);

                Transform bell = Node(anchor, "E_BELL", new Vector3(0, pivotY, 0));
                Mesh shell = SaveAsset(CreateProfile("Bell Casting", new[]
                {
                    new Vector2(.79f, -.50f), new Vector2(1f, -.50f), new Vector2(1f, -.446f),
                    new Vector2(.92f, -.356f), new Vector2(.70f, -.215f), new Vector2(.53f, .035f),
                    new Vector2(.45f, .28f), new Vector2(.29f, .39f), new Vector2(0, .40f),
                    new Vector2(0, .28f), new Vector2(.30f, .27f), new Vector2(.39f, .08f),
                    new Vector2(.54f, -.22f), new Vector2(.78f, -.43f), new Vector2(.79f, -.50f)
                }), "EventBellCasting.asset");
                Part(bell, "Brass Casting", shell, brass, new Vector3(0, -.069f, 0),
                    new Vector3(.051f, .075f, .051f));
                Part(bell, "Bell Handle", cylinder, brassShadow, new Vector3(0, -.022f, 0),
                    new Vector3(.015f, .020f, .015f));
                Part(bell, "Clapper", globe, brassShadow, new Vector3(0, -.103f, 0),
                    Vector3.one * .016f);
                AddHit(bell, new Vector3(0, -.059f, 0), new Vector3(.104f, .120f, .104f));
                AddCurve(clip, bell.name, "localEulerAnglesRaw.z",
                    new Keyframe(0, 0), new Keyframe(.34f, 28), new Keyframe(.68f, 0),
                    new Keyframe(1.02f, -26), new Keyframe(1.39f, 0), new Keyframe(1.73f, 20),
                    new Keyframe(2.08f, 0), new Keyframe(2.42f, -18), new Keyframe(2.76f, 0), new Keyframe(3f, 0));
                return new Vector3(0, pivotY - .07f, 0);
            }

            internal Vector3 Key(Transform anchor, AnimationClip clip)
            {
                Vector3 basket = new Vector3(-.090f, .469f, .078f);
                Part(anchor, "Hanging Basket", pot, basketWood, basket, new Vector3(.194f, .196f, .194f));
                Vector3 worldBasket = anchor.TransformPoint(basket);
                float roofY = Mathf.Lerp(Ridge, Eaves, Mathf.Abs(worldBasket.x) / HalfWidth);
                Vector3 roofMount = new Vector3(basket.x, roofY - anchor.position.y - .014f, basket.z);
                for (int i = 0; i < 3; i++)
                {
                    float angle = i * 2f * Mathf.PI / 3f + .5f;
                    Vector3 rim = basket + new Vector3(Mathf.Cos(angle) * .176f, .085f, Mathf.Sin(angle) * .176f);
                    Beam(anchor, $"Basket Sling {i + 1}", blackIron, rim, roofMount, .009f);
                }

                Vector3 receiver = new Vector3(-.037f, -.552f, -.168f);
                Part(anchor, "Receiver Stand Foot", cube, basketWood, new Vector3(receiver.x, -1.154f, receiver.z),
                    new Vector3(.225f, .049f, .224f));
                Part(anchor, "Receiver Stand Post", cube, basketWood, new Vector3(receiver.x, -.920f, receiver.z),
                    new Vector3(.073f, .439f, .073f));
                Part(anchor, "Receiver Stand Top", cube, basketWood, new Vector3(receiver.x, -.685f, receiver.z),
                    new Vector3(.254f, .032f, .245f));
                Part(anchor, "Receiving Terracotta Pot", pot, terracotta, receiver,
                    new Vector3(.112f, .234f, .112f));

                Transform key = Node(anchor, "E_KEY", Vector3.zero);
                Mesh keyRing = SaveAsset(KeyRing(), "EventKeyBow.asset");
                Part(key, "Blue Key Bow", keyRing, blue, new Vector3(-.020f, 0, 0), Vector3.one);
                Part(key, "Shank", cube, blue, new Vector3(.005f, 0, 0), new Vector3(.045f, .0042f, .006f));
                Part(key, "Bit", cube, blue, new Vector3(.025f, 0, -.0045f),
                    new Vector3(.006f, .0042f, .010f));
                Part(key, "Shoulder", cube, blue, new Vector3(.016f, 0, -.0028f),
                    new Vector3(.005f, .0041f, .0075f));
                AddHit(key, Vector3.zero, new Vector3(.063f, .017f, .024f));
                SetMotion(clip, key,
                    new PoseKey(0, new Vector3(-.033f, .577f, -.114f), new Vector3(12, -61, -12)),
                    new PoseKey(.31f, new Vector3(-.034f, .576f, -.119f), new Vector3(12, -58, -9)),
                    new PoseKey(.63f, new Vector3(-.034f, .561f, -.139f), new Vector3(27, -45, 8)),
                    new PoseKey(.80f, new Vector3(-.036f, .418f, -.159f), new Vector3(78, -41, 25)),
                    new PoseKey(.98f, new Vector3(-.036f, .042f, -.170f), new Vector3(169, -77, 72)),
                    new PoseKey(1.14f, new Vector3(-.034f, -.452f, -.191f), new Vector3(231, -119, 101)),
                    new PoseKey(1.26f, new Vector3(-.031f, -.423f, -.197f), new Vector3(248, -123, 104)),
                    new PoseKey(1.43f, new Vector3(-.030f, -.450f, -.204f), new Vector3(259, -126, 108)),
                    new PoseKey(1.78f, new Vector3(-.030f, -.451f, -.207f), new Vector3(263, -128, 111)),
                    new PoseKey(2.5f, new Vector3(-.030f, -.451f, -.207f), new Vector3(263, -128, 111)));
                return receiver + Vector3.up * .103f;
            }

            internal Vector3 Pots(Transform anchor, AnimationClip clip)
            {
                for (int i = 0; i < 3; i++)
                {
                    int potNumber = i + 1;
                    float delay = i * .12f;
                    float stackOffset = i * .018f;
                    float side = (i - 1) * .21f;
                    float landingZ = -.665f - i * .077f;
                    Vector3 start = new Vector3(0, -.366f + stackOffset, -.267f);
                    Transform planter = Node(anchor, $"E_POTS_{potNumber}", start);
                    Part(planter, "Plastic Planter", pot, green, Vector3.zero, new Vector3(.045f, .068f, .045f));
                    AddHit(planter, Vector3.zero, new Vector3(.091f, .070f, .091f));
                    SetMotion(clip, planter,
                        new PoseKey(0, start, Vector3.zero),
                        new PoseKey(.12f + delay, start, Vector3.zero),
                        new PoseKey(.31f + delay, new Vector3(side * .08f, -.362f + stackOffset, -.310f),
                            new Vector3(-25, side * 28, side * 14)),
                        new PoseKey(.46f + delay, new Vector3(side * .23f, -.385f + stackOffset, -.389f),
                            new Vector3(-64, side * 54, side * 27)),
                        new PoseKey(.69f + delay, new Vector3(side * .54f, -.672f, -.525f - i * .034f),
                            new Vector3(-133, side * 80, side * 52)),
                        new PoseKey(.86f + delay, new Vector3(side * .76f, -1.133f, landingZ),
                            new Vector3(-234, side * 93, side * 72)),
                        new PoseKey(1.02f + delay, new Vector3(side * .85f, -1.085f, landingZ - .065f),
                            new Vector3(-291, side * 108, side * 88)),
                        new PoseKey(1.27f + delay, new Vector3(side * .97f, -1.129f, landingZ - .153f),
                            new Vector3(-425, side * 135, 50f + side * 92)),
                        new PoseKey(1.87f + delay, new Vector3(side * 1.24f, -1.131f, landingZ - .280f),
                            new Vector3(-599, side * 165, 84f + side * 52)),
                        new PoseKey(2.55f + delay, new Vector3(side * 1.27f, -1.133f, landingZ - .300f),
                            new Vector3(-634, 9f + side * 170, 92f + side * 43)),
                        new PoseKey(3f, new Vector3(side * 1.27f, -1.133f, landingZ - .300f),
                            new Vector3(-634, 9f + side * 170, 92f + side * 43)));
                }
                return new Vector3(0, -1.125f, -.76f);
            }

            private static Transform Part(Transform parent, string name, Mesh mesh, Material material,
                Vector3 position, Vector3 scale)
            {
                Transform part = Node(parent, name, position);
                part.localScale = scale;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
                return part;
            }

            private void Beam(Transform parent, string name, Material material, Vector3 from, Vector3 to, float width)
            {
                Vector3 axis = to - from;
                Transform bar = Part(parent, name, cylinder, material, (to + from) * .5f,
                    new Vector3(width, axis.magnitude * .5f, width));
                bar.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
            }

            private static void AddHit(Transform part, Vector3 center, Vector3 size)
            {
                var collider = part.gameObject.AddComponent<BoxCollider>();
                collider.center = center;
                collider.size = size;
            }

            private static void SetMotion(AnimationClip clip, Transform part, params PoseKey[] poses)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    char dimension = "xyz"[axis];
                    var position = new Keyframe[poses.Length];
                    var rotation = new Keyframe[poses.Length];
                    for (int index = 0; index < poses.Length; index++)
                    {
                        PoseKey pose = poses[index];
                        position[index] = new Keyframe(pose.Time, pose.Position[axis]);
                        rotation[index] = new Keyframe(pose.Time, pose.Euler[axis]);
                    }
                    AddCurve(clip, part.name, $"m_LocalPosition.{dimension}", position);
                    AddCurve(clip, part.name, $"localEulerAnglesRaw.{dimension}", rotation);
                }
            }

            private static void AddCurve(AnimationClip clip, string path, string property, params Keyframe[] keys)
            {
                var curve = new AnimationCurve(keys);
                for (int i = 0; i < keys.Length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                }
                var binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), property);
                AnimationUtility.SetEditorCurve(clip, binding, curve);
            }

            private static Mesh KeyRing()
            {
                const int outsideSegments = 18;
                const int profileSegments = 8;
                const float ringRadius = .0082f;
                const float tubeRadius = .0024f;
                var vertices = new Vector3[outsideSegments * profileSegments];
                var normals = new Vector3[vertices.Length];
                var indices = new int[vertices.Length * 6];
                for (int outside = 0; outside < outsideSegments; outside++)
                {
                    float angle = outside * 2f * Mathf.PI / outsideSegments;
                    Vector3 radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    for (int profile = 0; profile < profileSegments; profile++)
                    {
                        float tube = profile * 2f * Mathf.PI / profileSegments;
                        int index = outside * profileSegments + profile;
                        Vector3 normal = radial * Mathf.Cos(tube) + Vector3.up * Mathf.Sin(tube);
                        vertices[index] = radial * ringRadius + normal * tubeRadius;
                        normals[index] = normal;
                        int nextRow = (outside + 1) % outsideSegments * profileSegments;
                        int nextProfile = (profile + 1) % profileSegments;
                        int triangle = index * 6;
                        indices[triangle] = index;
                        indices[triangle + 1] = outside * profileSegments + nextProfile;
                        indices[triangle + 2] = nextRow + nextProfile;
                        indices[triangle + 3] = index;
                        indices[triangle + 4] = nextRow + nextProfile;
                        indices[triangle + 5] = nextRow + profile;
                    }
                }
                var mesh = new Mesh { name = "Blue Key Bow", vertices = vertices, normals = normals, triangles = indices };
                return mesh;
            }

            private readonly struct PoseKey
            {
                internal readonly float Time;
                internal readonly Vector3 Position;
                internal readonly Vector3 Euler;

                internal PoseKey(float time, Vector3 position, Vector3 euler)
                {
                    Time = time;
                    Position = position;
                    Euler = euler;
                }
            }
        }
    }
}
