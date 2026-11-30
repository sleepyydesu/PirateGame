using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Drives the TreasureMap minimap from the live top-down render texture.
///
/// The render texture covers the whole world; the RawImage samples only a small window of it
/// (<see cref="visibleFraction"/>) centred on the player, so the minimap shows a short-range,
/// local view while the full-screen map shows everything. The window is clamped to the texture
/// edges, and the marker follows the player inside the window so it stays exact at the borders.
///
/// Attach to the RawImage that displays the map (PirateHUD/TreasureMap/MapViewport/MapTexture).
/// </summary>
[DisallowMultipleComponent]
public sealed class MinimapController : MonoBehaviour
{
    [Header("References")]
    [Tooltip("RawImage that shows the live map render texture.")]
    [SerializeField] private RawImage mapImage;
    [Tooltip("Marker kept on top of the player. Stays centred unless the window is clamped at an edge.")]
    [SerializeField] private RectTransform playerMarker;
    [Tooltip("Orthographic top-down camera that renders the live map into the render texture.")]
    [SerializeField] private Camera mapCamera;
    [SerializeField] private Transform player;

    [Header("Texture")]
    [Tooltip("Render texture shown by the minimap. Assigned to the RawImage on Awake.")]
    [SerializeField] private Texture liveMapTexture;

    [Header("Zoom")]
    [Tooltip("Fraction of the live map shown by the minimap. 1 = whole world, 0.2 = local view.")]
    [Range(0.05f, 1f)]
    [SerializeField] private float visibleFraction = 0.22f;

    private void Awake()
    {
        if (mapImage == null) mapImage = GetComponent<RawImage>();
        if (mapImage != null && liveMapTexture != null) mapImage.texture = liveMapTexture;
        if (mapImage != null) mapImage.color = new Color(1f, 1f, 1f, 1f);
        if (playerMarker != null)
        {
            playerMarker.anchorMin = new Vector2(0.5f, 0.5f);
            playerMarker.anchorMax = new Vector2(0.5f, 0.5f);
            playerMarker.pivot = new Vector2(0.5f, 0.5f);
        }
    }

    private void LateUpdate()
    {
        if (mapImage == null || player == null || mapCamera == null) return;

        float halfHeight = mapCamera.orthographicSize;
        if (halfHeight <= 0.001f) return;

        float aspect = 1f;
        RenderTexture target = mapCamera.targetTexture;
        if (target != null && target.height > 0)
            aspect = (float)target.width / target.height;
        else if (mapCamera.aspect > 0f)
            aspect = mapCamera.aspect;

        float halfWidth = halfHeight * aspect;
        Vector3 center = mapCamera.transform.position;

        // Camera looks straight down with its up vector on +Z, so texture U = world X and V = world Z.
        float u = (player.position.x - (center.x - halfWidth)) / (2f * halfWidth);
        float v = (player.position.z - (center.z - halfHeight)) / (2f * halfHeight);

        float fraction = Mathf.Clamp(visibleFraction, 0.05f, 1f);
        float x = Mathf.Clamp(u - fraction * 0.5f, 0f, 1f - fraction);
        float y = Mathf.Clamp(v - fraction * 0.5f, 0f, 1f - fraction);

        mapImage.uvRect = new Rect(x, y, fraction, fraction);

        if (playerMarker == null) return;

        Rect viewport = mapImage.rectTransform.rect;
        float markerX = Mathf.Clamp((u - x) / fraction, 0f, 1f);
        float markerY = Mathf.Clamp((v - y) / fraction, 0f, 1f);
        playerMarker.anchoredPosition = new Vector2(
            (markerX - 0.5f) * viewport.width,
            (markerY - 0.5f) * viewport.height);
    }
}
