#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PirateGame.EditorTools
{
    /// <summary>
    /// Import settings for everything in a "PirateHUD/Sprites" folder: Sprite, full-rect mesh,
    /// no mipmaps, clamped, and 200 pixels per unit. The art is painted at 2x, so at 200 PPU it
    /// shows at its intended UI size and the 9-slice borders come out at the right width.
    ///
    /// The plates are sliced on the left and right only (top/bottom 0), so the pointed ends
    /// keep their angle however wide the banner gets.
    ///
    /// These settings are reapplied on every import, so to change a border change it here,
    /// not in the Sprite Editor.
    /// </summary>
    public sealed class PirateHudSpriteImporter : AssetPostprocessor
    {
        // Border order is Unity's: left, bottom, right, top (in texture pixels).
        private static readonly Dictionary<string, Vector4> Borders = new Dictionary<string, Vector4>
        {
            { "banner_plate",     new Vector4(120f, 0f, 120f, 0f) },
            { "banner_plate_max", new Vector4(120f, 0f, 120f, 0f) },
            { "loot_plate",       new Vector4(64f,  0f, 64f,  0f) },
            { "xp_panel",         new Vector4(8f,   0f, 64f,  0f) },
        };

        // Folders whose PNGs get the HUD sprite treatment. The generated art and the hand-painted
        // banner set live in different folders, and both need the same borders.
        private static readonly string[] Folders =
        {
            "/PirateHUD/Sprites/",
            "/PirateGameUI/Sprites/",
        };

        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            if (!IsHudSpritePath(path))
                return;

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;

            // Sliced Images want a full-rect mesh, not a tight one.
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);

            importer.spritePixelsPerUnit = 200f;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;

            string name = Path.GetFileNameWithoutExtension(path);
            importer.spriteBorder = Borders.TryGetValue(name, out Vector4 border) ? border : Vector4.zero;
        }

        private static bool IsHudSpritePath(string path)
        {
            for (int i = 0; i < Folders.Length; i++)
            {
                if (path.Contains(Folders[i]))
                    return true;
            }

            return false;
        }
    }
}
#endif
