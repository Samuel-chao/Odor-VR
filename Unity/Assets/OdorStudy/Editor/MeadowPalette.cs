using System.Collections.Generic;
using UnityEngine;

namespace OdorStudy.Editor
{
    internal static class MeadowPalette
    {
        internal static void Apply(Material sky, Dictionary<Material, Material> surfaces)
        {
            SetColor(sky, "_Zenith", "#286AAA");
            SetColor(sky, "_Horizon", "#93D6E7");
            SetColor(sky, "_CloudLight", "#FCF5DB");
            SetColor(sky, "_CloudShade", "#A7C7DC");
            sky.SetFloat("_SkyRampHeight", .44f);
            sky.SetFloat("_CloudScale", 1.12f);
            sky.SetFloat("_CloudDensityShift", .031f);
            sky.SetFloat("_CloudFeather", .069f);

            RenderSettings.fogColor = ColorFromHex("#92C8DD");
            RenderSettings.fogStartDistance = 20f;
            RenderSettings.fogEndDistance = 57f;
            RenderSettings.sun.color = ColorFromHex("#FFF3D9");

            foreach (KeyValuePair<Material, Material> surface in surfaces)
            {
                Material material = surface.Value;
                switch (surface.Key.name)
                {
                    case "Painted Steel":
                        SetColor(material, "_BaseColor", "#597269");
                        SetColor(material, "_ShadeTint", "#7898B4");
                        break;
                    case "Gravel":
                        SetColor(material, "_BaseColor", "#C6B79E");
                        material.SetFloat("_TextureStrength", .53f);
                        material.SetFloat("_BumpScale", .19f);
                        material.SetFloat("_SheenStrength", .025f);
                        break;
                    case "Planting Soil":
                        SetColor(material, "_BaseColor", "#715C54");
                        break;
                    case "Oiled Cedar":
                        SetColor(material, "_BaseColor", "#B58559");
                        material.SetFloat("_SheenStrength", .036f);
                        break;
                    case "Rose Leaf":
                    case "Young Rose Leaf":
                        SetColor(material, "_BaseColor", surface.Key.name == "Rose Leaf" ? "#5D8450" : "#80A65B");
                        SetColor(material, "_ShadeTint", "#79A4B7");
                        SetColor(material, "_MiddleTint", "#BECF9E");
                        SetColor(material, "_LightTint", "#F7E7A7");
                        SetColor(material, "_RimTint", "#E9E69D");
                        material.SetFloat("_RimStrength", .12f);
                        break;
                    case "Crimson Rose":
                        SetPetal(material, "#D6536D");
                        break;
                    case "Blush Rose":
                        SetPetal(material, "#ECA1AC");
                        break;
                    case "Ivory Rose":
                        SetColor(material, "_ShadeTint", "#919CB6");
                        SetColor(material, "_LightTint", "#F4EBD7");
                        material.SetFloat("_RimStrength", .035f);
                        material.SetFloat("_SheenStrength", .022f);
                        break;
                }
            }
        }

        private static void SetPetal(Material material, string color)
        {
            SetColor(material, "_BaseColor", color);
            SetColor(material, "_ShadeTint", "#9295C3");
            SetColor(material, "_MiddleTint", "#D1BFCD");
            SetColor(material, "_LightTint", "#FFF2D7");
            material.SetFloat("_BandSoftness", .115f);
            material.SetFloat("_RimStrength", .047f);
            material.SetFloat("_SheenStrength", .033f);
        }

        private static void SetColor(Material material, string property, string color)
        {
            material.SetColor(property, ColorFromHex(color));
        }

        private static Color ColorFromHex(string hex)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out Color color))
                throw new System.ArgumentException("Invalid meadow palette color.", nameof(hex));
            return color;
        }
    }
}
