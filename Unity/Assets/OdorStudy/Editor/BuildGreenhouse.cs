using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Random = System.Random;

namespace OdorStudy.Editor
{
    public static partial class BuildGreenhouse
    {
        private const string StudyPath = "Assets/OdorStudy";
        private const string GeneratedPath = StudyPath + "/Generated";
        public const string ScenePath = StudyPath + "/Scenes/Greenhouse.unity";
        private const string UrpPackage = "Packages/com.unity.render-pipelines.universal";
        private const float HalfWidth = 4f;
        private const float HalfLength = 10f;
        private const float Eaves = 3.15f;
        private const float Ridge = 4f;
        private const float EyeHeight = 1.28f;

        [MenuItem("Tools/Odor Study/Build Greenhouse")]
        public static void Build()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            EnsureFolder(StudyPath);
            EnsureFolder(GeneratedPath);
            EnsureFolder(StudyPath + "/Scenes");
            ConfigureRenderPipeline();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var greenhouse = new GameObject("Greenhouse").transform;
            var scenery = new Scenery();
            scenery.BuildStructure(greenhouse);
            scenery.BuildPlants(greenhouse);
            Transform firstView = scenery.BuildStations(greenhouse);
            EnsureEventProps(greenhouse);
            BuildLighting(greenhouse);
            BuildMeadowLook.Apply(greenhouse);
            BuildAmbience(greenhouse);
            BuildCamera(firstView);

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException($"Could not save the greenhouse scene to {ScenePath}.");

            var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            buildScenes.RemoveAll(entry => entry.path == ScenePath);
            buildScenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = buildScenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log($"Built greenhouse scene at {ScenePath}.");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            int separator = path.LastIndexOf('/');
            AssetDatabase.CreateFolder(path.Substring(0, separator), path.Substring(separator + 1));
        }

        private static T SaveAsset<T>(T asset, string fileName) where T : UnityEngine.Object
        {
            string path = GeneratedPath + "/" + fileName;
            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(asset, existing);
                UnityEngine.Object.DestroyImmediate(asset);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void ConfigureRenderPipeline()
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            renderer.name = "Greenhouse Renderer";
            ResourceReloader.ReloadAllNullIn(renderer, UrpPackage);
            renderer = SaveAsset(renderer, "GreenhouseRenderer.asset");

            var pipeline = UniversalRenderPipelineAsset.Create(renderer);
            pipeline.name = "Greenhouse URP";
            pipeline.msaaSampleCount = 4;
            pipeline.shadowDistance = 31f;
            pipeline.shadowCascadeCount = 2;
            pipeline.shadowDepthBias = 0.75f;
            pipeline.shadowNormalBias = 0.32f;
            pipeline.supportsHDR = false;
            using (var settings = new SerializedObject(pipeline))
            {
                settings.FindProperty("m_SoftShadowsSupported").boolValue = true;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            pipeline = SaveAsset(pipeline, "GreenhouseURP.asset");
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
        }

        private static void BuildLighting(Transform root)
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.79f, .83f, .86f);
            RenderSettings.ambientEquatorColor = new Color(.57f, .60f, .56f);
            RenderSettings.ambientGroundColor = new Color(.40f, .41f, .35f);
            RenderSettings.reflectionIntensity = .58f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(.74f, .79f, .78f);
            RenderSettings.fogStartDistance = 21f;
            RenderSettings.fogEndDistance = 58f;
            var sun = Node(root, "Warm Daylight", Vector3.zero).gameObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, .955f, .865f);
            sun.intensity = 1.17f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .81f;
            sun.transform.rotation = Quaternion.Euler(50f, -41f, 0f);
            RenderSettings.sun = sun;
            RenderSettings.skybox = CreateDaylightSky();
        }

        private static Material CreateDaylightSky()
        {
            Shader shader = Shader.Find("Skybox/Procedural");
            if (shader == null)
                throw new InvalidOperationException("The procedural skybox shader is unavailable.");
            var sky = new Material(shader) { name = "Filtered Daylight" };
            sky.SetFloat("_SunDisk", 0f);
            sky.EnableKeyword("_SUNDISK_NONE");
            sky.SetFloat("_AtmosphereThickness", .82f);
            sky.SetFloat("_Exposure", .98f);
            sky.SetColor("_SkyTint", new Color(.69f, .74f, .80f));
            sky.SetColor("_GroundColor", new Color(.48f, .51f, .44f));
            return SaveAsset(sky, "FilteredDaylight.mat");
        }

        private static void BuildAmbience(Transform root)
        {
            Transform parent = Node(root, "Ambient", Vector3.zero);
            AddLoop(parent, "AmbientBirds", .15f);
            AddLoop(parent, "VentHum", .10f);
        }

        private static void AddLoop(Transform parent, string name, float volume)
        {
            string path = StudyPath + "/Audio/" + name + ".wav";
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null)
                throw new InvalidOperationException($"Cannot find the ambient loop at {path}.");
            var source = Node(parent, name, Vector3.zero).gameObject.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.volume = volume;
        }

        private static void BuildCamera(Transform view)
        {
            var cameraObject = new GameObject("ParticipantCamera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetPositionAndRotation(view.position, view.rotation);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = RenderSettings.fogColor;
            camera.fieldOfView = 58f;
            camera.nearClipPlane = .035f;
            camera.farClipPlane = 65f;
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<ExperimentController>();
        }

        private static Transform Node(Transform parent, string name, Vector3 position)
        {
            var node = new GameObject(name).transform;
            node.SetParent(parent, false);
            node.localPosition = position;
            return node;
        }

        private sealed partial class Scenery
        {
            private readonly Mesh cube = PrimitiveMesh(PrimitiveType.Cube);
            private readonly Mesh pane = PrimitiveMesh(PrimitiveType.Quad);
            private readonly Mesh stem = PrimitiveMesh(PrimitiveType.Cylinder);
            private readonly Mesh pot = CreatePot();
            private readonly Material frame = Lit("Painted Steel", 0x42524A, .25f, .42f);
            private readonly Material handle = Lit("Dark Iron", 0x2B3732, .36f, .31f);
            private readonly Material glass = Lit("Glazing", 0xDFE6E3, .02f, .94f, .079f);
            private readonly Material wood = Lit("Oiled Cedar", 0x987050, 0f, .32f);
            private readonly Material darkWood = Lit("Cedar End Grain", 0x7D6048, 0f, .25f);
            private readonly Material soil = Lit("Planting Soil", 0x5F4D3E, 0f, .15f);
            private readonly Material leaf = Lit("Rose Leaf", 0x3F634D, 0f, .42f);
            private readonly Material lightLeaf = Lit("Young Rose Leaf", 0x638364, 0f, .35f);
            private readonly Material terra = Lit("Terracotta", 0xAF7058, 0f, .31f);
            private readonly Material grayPot = Lit("Stoneware", 0xB9B1A1, 0f, .38f);
            private readonly Material redRose = Lit("Crimson Rose", 0xBD4057, 0f, .26f);
            private readonly Material pinkRose = Lit("Blush Rose", 0xD68298, 0f, .26f);
            private readonly Material whiteRose = Lit("Ivory Rose", 0xEEE6D7, 0f, .21f);
            private readonly Material highlight = CreatePlantOutlineMaterial();

            public Scenery()
            {
                var timber = BuildFinishSurface(Finish.Timber);
                AddSurface(wood, timber, Vector2.one, .62f);
                AddSurface(darkWood, timber, Vector2.one, .58f);
                var clay = BuildFinishSurface(Finish.Clay);
                AddSurface(terra, clay, new Vector2(2f, 1f), .45f);
                AddSurface(grayPot, clay, new Vector2(2f, 1f), .33f);
                AddSurface(soil, BuildFinishSurface(Finish.Soil), Vector2.one, .56f);

                glass.SetFloat("_Cull", (float)CullMode.Off);
                glass.SetFloat("_BlendModePreserveSpecular", 1f);
                EditorUtility.SetDirty(glass);
            }

            public void BuildStructure(Transform greenhouse)
            {
                Transform shell = Node(greenhouse, "Structure", Vector3.zero);
                var steel = new BatchedGeometry(shell, "Steel Frame");
                var windows = new BatchedGeometry(shell, "Window Panes");
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * HalfWidth;
                    for (int bay = 0; bay < 10; bay++)
                    {
                        float z = -HalfLength + 2f * bay;
                        Beam(steel, frame, new Vector3(x, 0, z), new Vector3(x, Eaves, z), .076f);
                        Quaternion facing = Quaternion.Euler(0f, 90f * side, 0f);
                        AddPane(windows, new Vector3(x, 1.06f, z + 1f), facing, 1.91f, 2.02f);
                        AddPane(windows, new Vector3(x, 2.61f, z + 1f), facing, 1.91f, 1f);
                        RoofPane(windows, side, z + 1f);
                    }
                    Beam(steel, frame, new Vector3(x, 0, HalfLength), new Vector3(x, Eaves, HalfLength), .076f);
                    foreach (float height in new[] { .10f, 2.12f, Eaves })
                    {
                        Beam(steel, frame, new Vector3(x, height, -HalfLength),
                            new Vector3(x, height, HalfLength), .067f);
                    }
                }

                for (int bay = 0; bay <= 10; bay++)
                {
                    float z = -HalfLength + 2f * bay;
                    Vector3 peak = new Vector3(0, Ridge, z);
                    Beam(steel, frame, new Vector3(-HalfWidth, Eaves, z), peak, .08f);
                    Beam(steel, frame, peak, new Vector3(HalfWidth, Eaves, z), .08f);
                    if (bay % 2 == 0)
                    {
                        Beam(steel, frame, new Vector3(-HalfWidth, Eaves, z), new Vector3(HalfWidth, Eaves, z), .055f);
                        Beam(steel, frame, new Vector3(0, Eaves, z), peak, .036f);
                    }
                }
                Beam(steel, frame, new Vector3(0, Ridge, -HalfLength), new Vector3(0, Ridge, HalfLength), .105f);
                BuildEnd(steel, windows, -HalfLength, front: true);
                BuildEnd(steel, windows, HalfLength, front: false);
                AddFrameDetails(steel);
                steel.Write();
                windows.Write(castShadows: false);
                BuildFloor(greenhouse);
            }

            private void RoofPane(BatchedGeometry windows, int side, float z)
            {
                float width = new Vector2(HalfWidth, Ridge - Eaves).magnitude;
                float angle = Mathf.Atan2(Eaves - Ridge, HalfWidth) * Mathf.Rad2Deg * side;
                Quaternion rotation = Quaternion.AngleAxis(angle, Vector3.forward) * Quaternion.AngleAxis(90f, Vector3.right);
                AddPane(windows, new Vector3(side * HalfWidth * .5f, (Eaves + Ridge) * .5f, z),
                    rotation, width - .05f, 1.91f);
            }

            private void AddPane(BatchedGeometry windows, Vector3 position, Quaternion rotation, float width, float height) =>
                windows.Add(pane, glass, position, rotation, new Vector3(width, height, 1f));

            private void BuildEnd(BatchedGeometry steel, BatchedGeometry windows, float z, bool front)
            {
                foreach (float x in new[] { -2.52f, 2.52f })
                {
                    for (int i = 0; i < 2; i++)
                        AddPane(windows, new Vector3(x, .82f + 1.54f * i, z), Quaternion.identity, 2.83f, 1.47f);
                }
                foreach (float x in new[] { -2.51f, -1.03f, 1.03f, 2.51f })
                    Beam(steel, frame, new Vector3(x, 0f, z), new Vector3(x, Eaves, z), .075f);
                Beam(steel, frame, new Vector3(-HalfWidth, Eaves, z), new Vector3(HalfWidth, Eaves, z), .075f);
                Beam(steel, frame, new Vector3(-HalfWidth, 1.59f, z), new Vector3(-1.05f, 1.59f, z), .06f);
                Beam(steel, frame, new Vector3(1.05f, 1.59f, z), new Vector3(HalfWidth, 1.59f, z), .06f);
                Beam(steel, frame, new Vector3(-1.03f, 2.48f, z), new Vector3(1.03f, 2.48f, z), .07f);
                AddPane(windows, new Vector3(0, 2.81f, z), Quaternion.identity, 1.98f, .59f);
                if (front)
                    return;
                AddPane(windows, new Vector3(0, 1.23f, z), Quaternion.identity, 1.93f, 2.38f);
                Beam(steel, frame, new Vector3(0, .05f, z), new Vector3(0, 2.45f, z), .044f);
                Beam(steel, frame, new Vector3(-1.03f, 1.11f, z), new Vector3(1.03f, 1.11f, z), .045f);
                Box(steel, handle, new Vector3(.16f, 1.06f, z - .071f), new Vector3(.12f, .033f, .084f));
            }

            private void BuildFloor(Transform root)
            {
                var floorMaterial = Lit("Gravel", 0xFFFFFF, 0f, .19f);
                AddSurface(floorMaterial, BuildGravelSurface(), new Vector2(5f, 12f), .88f);
                var floor = new BatchedGeometry(root, "Gravel Floor");
                Box(floor, floorMaterial, new Vector3(0, -.11f, 0), new Vector3(8f, .22f, 20f));
                floor.Write();

                AddScenicSurrounds(root);
            }

            public void BuildPlants(Transform root)
            {
                Transform garden = Node(root, "Plantings", Vector3.zero);
                BuildBed(garden, "Red Bed", -2.36f, redRose, 33);
                BuildBed(garden, "Pink Bed", 0f, pinkRose, 74);
                BuildBed(garden, "White Bed", 2.36f, whiteRose, 145);

                BuildSideTable(garden, "Left Worktable", new Vector3(-3.45f, 0, -2.75f));
                BuildSideTable(garden, "Right Worktable", new Vector3(3.46f, 0, .25f));
                BuildSideTable(garden, "Rear Worktable", new Vector3(-3.43f, 0, 5.8f));

                for (int i = 0; i < 5; i++)
                {
                    float x = i % 2 == 0 ? -1.55f : 1.55f;
                    float z = -6f + i * 3f;
                    Transform basket = Node(garden, "Hanging Basket " + (i + 1), new Vector3(x, 2.46f, z));
                    var geometry = new BatchedGeometry(basket, "Basket Geometry");
                    geometry.Add(pot, darkWood, Vector3.zero, Quaternion.identity, new Vector3(.29f, .20f, .29f));
                    float roofHeight = Mathf.Lerp(Ridge, Eaves, Mathf.Abs(x) / HalfWidth);
                    Vector3 point = new Vector3(0f, roofHeight - 2.46f, 0f);
                    for (int sling = 0; sling < 3; sling++)
                    {
                        float angle = sling * Mathf.PI * 2f / 3f;
                        var foot = new Vector3(Mathf.Cos(angle) * .25f, .10f, Mathf.Sin(angle) * .25f);
                        Beam(geometry, frame, foot, point, .014f);
                    }
                    for (int branch = 0; branch < 5; branch++)
                    {
                        float angle = branch * 216f;
                        Vector3 position = Quaternion.Euler(0, angle, 0) * new Vector3(.15f, .08f, 0);
                        AddDetailedRose(geometry, position, .47f, angle, i % 2 == 0 ? whiteRose : pinkRose);
                    }
                    geometry.Write();
                }
            }

            private void BuildBed(Transform garden, string name, float x, Material flower, int seed)
            {
                Transform bed = Node(garden, name, new Vector3(x, 0, -.13f));
                var geometry = new BatchedGeometry(bed, "Bed Geometry");
                const float bedLength = 8.95f;
                const float bedWidth = .78f;
                Box(geometry, soil, new Vector3(0, .20f, 0), new Vector3(bedWidth, .28f, bedLength));
                foreach (float side in new[] { -1f, 1f })
                {
                    Box(geometry, darkWood, new Vector3(side * (.5f * bedWidth + .024f), .18f, 0),
                        new Vector3(.05f, .33f, bedLength + .09f));
                    Box(geometry, wood, new Vector3(side * (.5f * bedWidth + .024f), .35f, 0),
                        new Vector3(.065f, .045f, bedLength + .11f));
                    Box(geometry, darkWood, new Vector3(0, .18f, side * (.5f * bedLength + .02f)),
                        new Vector3(bedWidth, .33f, .049f));
                }
                var random = new Random(seed);
                for (int i = 0; i < 23; i++)
                {
                    for (int branch = 0; branch < 2; branch++)
                    {
                        float z = -4.14f + i * .375f + Range(random, -.11f, .11f);
                        float offset = (branch == 0 ? -.20f : .20f) + Range(random, -.068f, .068f);
                        AddDetailedRose(geometry, new Vector3(offset, .33f, z), Range(random, .72f, 1.27f),
                            Range(random, 0, 360), flower);
                    }
                }
                geometry.Write();
            }

            private void BuildSideTable(Transform garden, string name, Vector3 position)
            {
                Transform table = Node(garden, name, position);
                table.localRotation = Quaternion.Euler(0f, 90f, 0f);
                var geometry = new BatchedGeometry(table, "Worktable Geometry");
                AddTable(geometry, 2.25f, .55f);
                geometry.Write();
                BuildPottedPlant(table, "Display Plant 1", new Vector3(-.82f, .78f, 0), .76f, terra, whiteRose, false);
                BuildPottedPlant(table, "Display Plant 2", new Vector3(-.33f, .78f, .01f), .84f, grayPot, pinkRose, false);
                BuildPottedPlant(table, "Display Plant 3", new Vector3(.65f, .78f, -.04f), .92f, terra, redRose, false);
            }

            public Transform BuildStations(Transform root)
            {
                Transform stations = Node(root, "Stations", Vector3.zero);
                Transform entrance = AddView(stations, "S0_Entrance", new Vector3(0, 0, -8.5f), 0f, out _);
                AddStation(stations, "S1_Door", new Vector3(-.86f, 0, -7.85f), -35f, redRose, whiteRose);
                AddStation(stations, "S2_Bed", new Vector3(1.18f, 0, -1.3f), 0f, pinkRose, redRose);
                AddStation(stations, "S3_Bench", new Vector3(1.47f, 0, 4.64f), 56f, whiteRose, pinkRose);
                AddView(stations, "S4_Exit", new Vector3(0, 0, 8.47f), 0f, out _);
                return entrance;
            }

            private static Transform AddView(Transform root, string name, Vector3 position, float yaw, out Transform station)
            {
                station = Node(root, name, position);
                station.localRotation = Quaternion.Euler(0f, yaw, 0f);
                return Node(station, "View", new Vector3(0, EyeHeight, 0));
            }

            private void AddStation(Transform root, string name, Vector3 position, float yaw, Material plantA, Material plantB)
            {
                Transform view = AddView(root, name, position, yaw, out Transform station);
                const float center = 2.0f;
                Transform anchor = Node(station, "EventAnchor", new Vector3(0, 1.18f, center));
                AddStationTable(station, name, center);
                BuildPottedPlant(station, "PlantA", new Vector3(-.61f, .78f, center), 1f, grayPot, plantA, true);
                BuildPottedPlant(station, "PlantB", new Vector3(.61f, .78f, center), 1f, terra, plantB, true);

                Vector3 offset = anchor.position - view.position;
                if (offset.magnitude < 1.5f || offset.magnitude > 2.5f || Vector3.Angle(view.forward, offset) > 25f)
                    throw new InvalidOperationException($"The event anchor is outside the allowed viewing geometry at {name}.");
            }

            private void AddStationTable(Transform station, string name, float center)
            {
                if (name == "S2_Bed")
                {
                    foreach (float x in new[] { -.61f, .61f })
                    {
                        Transform pedestal = Node(station, x < 0 ? "Pedestal A" : "Pedestal B", new Vector3(x, 0, center));
                        var geometry = new BatchedGeometry(pedestal, "Pedestal Geometry");
                        Box(geometry, darkWood, new Vector3(0, .38f, 0f), new Vector3(.15f, .73f, .15f));
                        Box(geometry, wood, new Vector3(0, .753f, 0f), new Vector3(.36f, .054f, .37f));
                        Box(geometry, wood, new Vector3(0, .029f, 0f), new Vector3(.31f, .058f, .31f));
                        geometry.Write();
                    }
                    return;
                }
                Transform stand = Node(station, "Display Worktable", new Vector3(0, 0, center));
                var stage = new BatchedGeometry(stand, "Worktable Geometry");
                AddTable(stage, 1.81f, .65f);
                stage.Write();
            }

            private void AddTable(BatchedGeometry geometry, float width, float depth)
            {
                const float boardGap = .006f;
                for (int board = 0; board < 4; board++)
                {
                    float z = -depth * .5f + (board + .5f) * depth * .25f;
                    Box(geometry, wood, new Vector3(0, .747f, z), new Vector3(width, .066f, depth * .25f - boardGap));
                }
                foreach (float side in new[] { -1f, 1f })
                {
                    float x = side * (width * .5f - .083f);
                    foreach (float edge in new[] { -1f, 1f })
                    {
                        float z = edge * (depth * .5f - .083f);
                        Box(geometry, darkWood, new Vector3(x, .35f, z), new Vector3(.088f, .70f, .088f));
                    }
                    Box(geometry, darkWood, new Vector3(x, .64f, 0), new Vector3(.063f, .08f, depth - .13f));
                    Box(geometry, darkWood, new Vector3(0, .62f, side * (depth * .5f - .085f)),
                        new Vector3(width - .15f, .10f, .054f));
                }
            }

            private void BuildPottedPlant(Transform parent, string name, Vector3 position, float scale,
                Material ceramic, Material flower, bool interactive)
            {
                Transform plant = Node(parent, name, position);
                plant.localScale = Vector3.one * scale;
                var geometry = new BatchedGeometry(plant, "Plant Geometry");
                geometry.Add(pot, ceramic, new Vector3(0, .115f, 0), Quaternion.identity, new Vector3(.192f, .23f, .192f));
                geometry.Add(stem, soil, new Vector3(0, .203f, 0), Quaternion.identity, new Vector3(.325f, .012f, .325f));
                AddDetailedRose(geometry, new Vector3(0, .21f, 0), .89f, 0f, flower);
                AddDetailedRose(geometry, new Vector3(.118f, .21f, .035f), .64f, 156f, flower);
                AddDetailedRose(geometry, new Vector3(-.108f, .21f, -.067f), .70f, 289f, flower);
                geometry.Write();
                if (!interactive)
                    return;

                BoxCollider aim = plant.gameObject.AddComponent<BoxCollider>();
                aim.center = new Vector3(0, .345f, 0);
                aim.size = new Vector3(.52f, .70f, .52f);
                Transform outline = Node(plant, "Outline", Vector3.zero);
                foreach (MeshFilter source in plant.Find("Plant Geometry").GetComponentsInChildren<MeshFilter>())
                {
                    if (source.GetComponent<MeshRenderer>().sharedMaterial == soil)
                        continue;
                    var part = Node(outline, source.name, Vector3.zero).gameObject;
                    part.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
                    var renderer = part.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = highlight;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                outline.gameObject.SetActive(false);
            }

            private void Box(BatchedGeometry geometry, Material material, Vector3 position, Vector3 size)
            {
                geometry.Add(cube, material, position, Quaternion.identity, size);
            }

            private void Beam(BatchedGeometry geometry, Material material, Vector3 start, Vector3 end, float width)
            {
                Vector3 direction = end - start;
                geometry.Add(cube, material, (start + end) * .5f, Quaternion.FromToRotation(Vector3.up, direction),
                    new Vector3(width, direction.magnitude, width));
            }
        }

        private static float Range(Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);

        private static Material CreatePlantOutlineMaterial()
        {
            Shader shader = Shader.Find("OdorStudy/PlantOutline");
            if (shader == null)
                throw new InvalidOperationException("The plant outline shader is unavailable.");
            var material = new Material(shader) { name = "Soft White Highlight", enableInstancing = true };
            return SaveAsset(material, "SoftWhiteHighlight.mat");
        }

        private static Material Lit(string name, int hex, float metallic = 0f, float smoothness = .17f,
            float alpha = 1f)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                throw new InvalidOperationException("The Universal Render Pipeline/Lit shader is unavailable.");
            var material = new Material(shader) { name = name, enableInstancing = true };
            var color = new Color(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, alpha);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", smoothness);
            if (alpha < 1f)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_Cull", (float)CullMode.Back);
                material.SetFloat("_ZWrite", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.SetShaderPassEnabled("ShadowCaster", false);
                material.renderQueue = (int)RenderQueue.Transparent;
            }
            return SaveAsset(material, name.Replace(" ", "") + ".mat");
        }

        private static Mesh PrimitiveMesh(PrimitiveType type)
        {
            GameObject primitive = GameObject.CreatePrimitive(type);
            Mesh mesh = primitive.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(primitive);
            return mesh;
        }

        private static Mesh CreateEllipsoid()
        {
            const int turns = 10;
            const int rings = 6;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            for (int vertical = 0; vertical <= rings; vertical++)
            {
                float yAngle = Mathf.PI * vertical / rings;
                for (int turn = 0; turn <= turns; turn++)
                {
                    float angle = turn * 2f * Mathf.PI / turns;
                    Vector3 direction = new Vector3(Mathf.Sin(yAngle) * Mathf.Cos(angle),
                        Mathf.Cos(yAngle), Mathf.Sin(yAngle) * Mathf.Sin(angle));
                    vertices.Add(direction * .5f);
                    normals.Add(direction);
                    if (vertical < rings && turn < turns)
                    {
                        int index = vertical * (turns + 1) + turn;
                        AddQuad(triangles, index, index + 1, index + turns + 2, index + turns + 1);
                    }
                }
            }
            var mesh = new Mesh { name = "Low Detail Rounded Mesh" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetNormals(normals);
            return mesh;
        }

        private static Mesh CreatePot() => CreateProfile("Planter Mesh", new[]
        {
            new Vector2(0f, -.50f), new Vector2(.72f, -.50f), new Vector2(.97f, .35f),
            new Vector2(1f, .39f), new Vector2(1f, .50f), new Vector2(.84f, .50f),
            new Vector2(.70f, -.40f), new Vector2(0f, -.40f)
        });

        private static Mesh CreateProfile(string name, Vector2[] profile)
        {
            const int segments = 20;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var uv = new List<Vector2>();
            for (int row = 0; row < profile.Length; row++)
            {
                for (int segment = 0; segment <= segments; segment++)
                {
                    float angle = 2 * Mathf.PI * segment / segments;
                    vertices.Add(new Vector3(Mathf.Cos(angle) * profile[row].x, profile[row].y,
                        Mathf.Sin(angle) * profile[row].x));
                    uv.Add(new Vector2((float)segment / segments, profile[row].y + .5f));
                    if (row < profile.Length - 1 && segment < segments)
                    {
                        int index = row * (segments + 1) + segment;
                        AddQuad(triangles, index, index + segments + 1, index + segments + 2, index + 1);
                    }
                }
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetUVs(0, uv);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static void AddQuad(List<int> triangles, int a, int b, int c, int d)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
            triangles.Add(a);
            triangles.Add(c);
            triangles.Add(d);
        }

        private sealed class BatchedGeometry
        {
            private readonly Transform parent;
            private readonly string name;
            private readonly SortedDictionary<string, MaterialBatch> batches =
                new SortedDictionary<string, MaterialBatch>(StringComparer.Ordinal);

            public BatchedGeometry(Transform parent, string name)
            {
                this.parent = parent;
                this.name = name;
            }

            public void Add(Mesh mesh, Material material, Vector3 position, Quaternion rotation, Vector3 scale)
            {
                if (!batches.TryGetValue(material.name, out MaterialBatch batch))
                {
                    batch = new MaterialBatch(material);
                    batches.Add(material.name, batch);
                }
                batch.Parts.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(position, rotation, scale) });
            }

            public void Write(bool castShadows = true)
            {
                var objectRoot = Node(parent, name, Vector3.zero);
                string assetStem = TransformPath(objectRoot).Replace('/', '_').Replace(" ", "");
                foreach (MaterialBatch batch in batches.Values)
                {
                    var mesh = new Mesh { name = batch.Material.name, indexFormat = IndexFormat.UInt32 };
                    mesh.CombineMeshes(batch.Parts.ToArray(), true, true);
                    string assetName = assetStem + "_" + batch.Material.name.Replace(" ", "") + ".asset";
                    mesh = SaveAsset(mesh, assetName);
                    var part = Node(objectRoot, batch.Material.name, Vector3.zero).gameObject;
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = part.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = batch.Material;
                    renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                }
            }

            private static string TransformPath(Transform transform)
            {
                var path = new Stack<string>();
                while (transform != null)
                {
                    path.Push(transform.name);
                    transform = transform.parent;
                }
                return string.Join("/", path);
            }

            private sealed class MaterialBatch
            {
                public readonly Material Material;
                public readonly List<CombineInstance> Parts = new List<CombineInstance>();

                public MaterialBatch(Material material)
                {
                    Material = material;
                }
            }
        }
    }
}
