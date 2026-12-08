using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace OdorStudy.Editor
{
    internal static class BuildMeadowLook
    {
        private const string ArtPath = "Assets/OdorStudy/Generated/MeadowArt";
        private static readonly Dictionary<string, string> Palette = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Painted Steel", "#5E7668" }, { "Dark Iron", "#455B55" },
            { "Patinated Frame Fittings", "#839387" }, { "Weathered Foundation Stone", "#A5A595" },
            { "Oiled Cedar", "#B58157" }, { "Cedar End Grain", "#8E6245" },
            { "Planting Soil", "#6F5762" }, { "Gravel", "#C8B9A0" },
            { "Terracotta", "#CE8267" }, { "Stoneware", "#DAD7C3" },
            { "Rose Leaf", "#527D54" }, { "Young Rose Leaf", "#739955" },
            { "Crimson Rose", "#CF5673" }, { "Blush Rose", "#E996AA" }, { "Ivory Rose", "#EDE6D2" },
            { "Weathered Garden Ground", "#9DAF82" }, { "Weathered Woodland Bark", "#80756E" },
            { "Woodland Deep Sage", "#5F7F70" }, { "Woodland Muted Olive", "#789471" },
            { "Woodland Light Sage", "#88A278" }
        };

        internal static void Apply(Transform greenhouse)
        {
            Shader toon = Shader.Find("OdorStudy/ArtStudy/ToonEnvironment");
            Shader illustratedSky = Shader.Find("OdorStudy/ArtStudy/IllustratedSky");
            if (toon == null || illustratedSky == null)
                throw new InvalidOperationException("The meadow shaders must be available to generate the greenhouse.");

            EnsureFolder("Assets/OdorStudy/Generated", "MeadowArt");
            MeshRenderer[] renderers = greenhouse.GetComponentsInChildren<MeshRenderer>(true);
            var surfaces = new Dictionary<Material, Material>();
            foreach (MeshRenderer renderer in renderers)
            {
                Material original = renderer.sharedMaterial;
                if (original != null && Palette.TryGetValue(original.name, out string color) &&
                    !surfaces.ContainsKey(original))
                    surfaces.Add(original, MakeSurface(original, toon, color));
            }

            var sky = new Material(illustratedSky) { name = "Illustrated Sky" };
            RenderSettings.sun.intensity = 1.13f;
            RenderSettings.sun.shadowStrength = .71f;
            MeadowPalette.Apply(sky, surfaces);
            RenderSettings.skybox = Persist(sky, ArtPath + "/Illustrated Sky.mat");

            var saved = new Dictionary<Material, Material>();
            foreach (var surface in surfaces)
                saved.Add(surface.Key, Persist(surface.Value, $"{ArtPath}/{surface.Key.name}.mat"));
            foreach (MeshRenderer renderer in renderers)
            {
                if (renderer.sharedMaterial != null && saved.TryGetValue(renderer.sharedMaterial, out Material material))
                    renderer.sharedMaterial = material;
            }

            GreenhouseMeadow.Apply(greenhouse, toon, ArtPath);
        }

        private static Material MakeSurface(Material original, Shader toon, string color)
        {
            var material = new Material(toon) { name = original.name };
            material.SetTexture("_BaseMap", original.GetTexture("_BaseMap"));
            material.SetTextureScale("_BaseMap", original.GetTextureScale("_BaseMap"));
            material.SetTextureOffset("_BaseMap", original.GetTextureOffset("_BaseMap"));
            material.SetColor("_BaseColor", ColorFromHex(color));
            material.SetColor("_ShadeTint", ColorFromHex("#8AABC5"));
            material.SetColor("_MiddleTint", ColorFromHex(original.name == "Ivory Rose" ? "#C9CCD2" : "#C2D2D0"));
            material.SetColor("_LightTint", ColorFromHex("#FFF2DB"));
            material.SetFloat("_BandSoftness", .092f);
            material.SetFloat("_ShadeThreshold", .37f);
            material.SetFloat("_LightThreshold", .70f);
            material.SetFloat("_DiffuseWrap", .28f);
            material.SetFloat("_TextureStrength", .53f);

            Texture normal = original.GetTexture("_BumpMap");
            if (normal != null && (original.name == "Gravel" || original.name == "Oiled Cedar" ||
                original.name == "Cedar End Grain"))
            {
                material.SetTexture("_BumpMap", normal);
                material.SetFloat("_BumpScale", .24f);
                material.SetFloat("_UseNormalMap", 1f);
                material.EnableKeyword("_TOON_NORMALMAP");
            }

            return material;
        }

        private static Color ColorFromHex(string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out Color color))
                throw new ArgumentException("Invalid meadow palette color.", nameof(hex));
            return color;
        }

        internal static string EnsureFolder(string parent, string name)
        {
            string path = $"{parent}/{name}";
            if (!AssetDatabase.IsValidFolder(path) && string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, name)))
                throw new InvalidOperationException($"Could not create the generated art folder {path}.");
            return path;
        }

        internal static T Persist<T>(T asset, string path) where T : UnityEngine.Object
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(asset, path);
                return asset;
            }

            EditorUtility.CopySerialized(asset, existing);
            UnityEngine.Object.DestroyImmediate(asset);
            EditorUtility.SetDirty(existing);
            return existing;
        }
    }
}
