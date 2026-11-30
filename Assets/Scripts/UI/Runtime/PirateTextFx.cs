using TMPro;
using UnityEngine;

namespace PirateGame.UI
{
    /// <summary>
    /// Text effects for the Pirate HUD. UGUI's Shadow/Outline components do nothing on
    /// TextMeshPro text, so the drop shadow and the red title glow are switched on in the
    /// TMP material instead.
    ///
    /// The underlay works on every TMP SDF shader. The glow needs the full
    /// "TextMeshPro/Distance Field" shader. On "Mobile/Distance Field" it is skipped quietly.
    /// </summary>
    public static class PirateTextFx
    {
        private static readonly int UnderlayColor = Shader.PropertyToID("_UnderlayColor");
        private static readonly int UnderlayOffsetX = Shader.PropertyToID("_UnderlayOffsetX");
        private static readonly int UnderlayOffsetY = Shader.PropertyToID("_UnderlayOffsetY");
        private static readonly int UnderlaySoftness = Shader.PropertyToID("_UnderlaySoftness");
        private static readonly int GlowColor = Shader.PropertyToID("_GlowColor");
        private static readonly int GlowOuter = Shader.PropertyToID("_GlowOuter");
        private static readonly int GlowPower = Shader.PropertyToID("_GlowPower");

        /// <summary>
        /// Gives the label its own material instance with a dark drop shadow and, optionally,
        /// an outer glow. Call it again after changing <c>text.font</c>, because a font
        /// swap resets the material.
        /// </summary>
        public static void Apply(TMP_Text text, Color? glow = null)
        {
            if (text == null)
                return;

            Material material = text.fontMaterial; // per-label instance

            if (material.HasProperty(UnderlayColor))
            {
                material.EnableKeyword("UNDERLAY_ON");
                material.SetColor(UnderlayColor, new Color(0f, 0f, 0f, 0.85f));
                material.SetFloat(UnderlayOffsetX, 0.12f);
                material.SetFloat(UnderlayOffsetY, -0.55f);
                material.SetFloat(UnderlaySoftness, 0.2f);
            }

            if (glow.HasValue && material.HasProperty(GlowColor))
            {
                material.EnableKeyword("GLOW_ON");
                material.SetColor(GlowColor, glow.Value);
                material.SetFloat(GlowOuter, 0.45f);
                material.SetFloat(GlowPower, 0.75f);
            }

            text.UpdateMeshPadding();
        }
    }
}