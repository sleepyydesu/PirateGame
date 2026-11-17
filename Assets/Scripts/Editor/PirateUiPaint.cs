#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PirateGame.UI.Editor
{
    /// <summary>
    /// Shared rasteriser for the generated HUD artwork. Every painter writes through here so the
    /// import settings, the premultiplied supersampling and the destination folder stay identical
    /// across the item rack and the rest of the HUD.
    /// </summary>
    internal static class PirateUiPaint
    {
        public const string GeneratedFolder = "Assets/PirateGameUI/Generated";

        /// <summary>Supersampled colour with alpha, in normalised texture space.</summary>
        public delegate Color PixelShader(float u, float v);

        public static Sprite Paint(string path, int width, int height, PixelShader shader, Vector4 border, int samples)
        {
            EnsureFolders();

            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[width * height];
            int total = samples * samples;
            float step = 1f / (samples + 1);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float ar = 0f, ag = 0f, ab = 0f, aa = 0f;
                    for (int sy = 1; sy <= samples; sy++)
                    {
                        float v = (y + sy * step) / height;
                        for (int sx = 1; sx <= samples; sx++)
                        {
                            float u = (x + sx * step) / width;
                            Color c = shader(u, v);
                            // Premultiplied accumulation keeps the edge colour from bleeding black.
                            ar += c.r * c.a;
                            ag += c.g * c.a;
                            ab += c.b * c.a;
                            aa += c.a;
                        }
                    }

                    pixels[y * width + x] = aa > 1e-5f
                        ? new Color(ar / aa, ag / aa, ab / aa, aa / total)
                        : new Color(0f, 0f, 0f, 0f);
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path);

            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return null;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = NextPow2(Mathf.Max(width, height));
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        public static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/PirateGameUI"))
                AssetDatabase.CreateFolder("Assets", "PirateGameUI");
            if (!AssetDatabase.IsValidFolder(GeneratedFolder))
                AssetDatabase.CreateFolder("Assets/PirateGameUI", "Generated");
        }

        public static int NextPow2(int value)
        {
            int power = 32;
            while (power < value) power <<= 1;
            return power;
        }

        public static Color Hex(string html)
        {
            ColorUtility.TryParseHtmlString(html, out Color color);
            return color;
        }

        /// <summary>Smooth 0..1 ramp between two edges, clamped at both ends.</summary>
        public static float Smooth(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(1e-5f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Cheap value noise in 0..1. Used for brushed and hammered surface variation.</summary>
        public static float Hash(float x, float y)
        {
            float v = Mathf.Sin(x * 127.1f + y * 311.7f) * 43758.5453f;
            return v - Mathf.Floor(v);
        }
    }
}
#endif
