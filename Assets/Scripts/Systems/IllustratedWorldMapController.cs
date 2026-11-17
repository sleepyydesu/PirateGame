using System;
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif
/// <summary>
/// Illustrated world map controller using piecewise affine triangulation.
///
/// Preserves:
/// - Existing TreasureMap button
/// - Existing close button
/// - M and Escape controls
/// - Existing illustrated map image
/// - Existing player marker
///
/// Island 1 uses the existing landmarks array.
/// Additional islands have independent landmarks and triangles.
///
/// Mapping is done in two passes:
///   PASS 1: strict inside-triangle test on every island (no fallback).
///   PASS 2: if no triangle contains the point, the owning island is chosen
///           by distance to its landmark bounding box, and nearest-edge
///           mapping is then applied to THAT island only.
/// </summary>
public sealed class IllustratedWorldMapController : MonoBehaviour
{
    [Header("Scene View Debugging")]
    [SerializeField] private bool showCalibrationDebug = true;

    [SerializeField] private bool showTriangleLines = true;

    [SerializeField] private bool showLandmarkMarkers = true;

    [SerializeField] private bool showLandmarkLabels = true;

    [SerializeField] private float debugDrawHeight = 2f;

    [SerializeField] private float landmarkMarkerSize = 3f;

    [SerializeField] private float landmarkLabelHeight = 4f;

    [Header("Triangle Coverage Visualizer")]
    [Tooltip("Shows a sampled grid in Scene view: green = inside a triangle, red = outside all triangles.")]
    [SerializeField] private bool showCoverageGrid = true;

    [Tooltip("Distance between coverage samples in Unity world units. Smaller values show finer gaps but draw more gizmos.")]
    [SerializeField, Min(5f)] private float coverageGridSpacing = 25f;

    [Tooltip("Size of each coverage sample marker.")]
    [SerializeField, Min(0.1f)] private float coverageDotSize = 1.5f;

    [Tooltip("Height at which coverage samples are drawn in the Scene view.")]
    [SerializeField] private float coverageDrawHeight = 3f;

    [Tooltip("Safety limit for the number of samples drawn per island.")]
    [SerializeField, Min(100)] private int coverageMaxSamples = 12000;

    [Tooltip("Assign every Unity Terrain tile that belongs to Island 1. The visualizer scans the combined world-space bounds of these terrains. If empty, it falls back to the landmark bounds.")]
    [SerializeField] private Terrain[] island1CoverageTerrains = new Terrain[0];

    [Tooltip("Vertical offset above the sampled terrain surface for coverage dots.")]
    [SerializeField, Min(0f)] private float coverageSurfaceOffset = 2f;

    [SerializeField] private Color coveredSampleColor = new Color(0.1f, 1f, 0.2f, 0.8f);
    [SerializeField] private Color uncoveredSampleColor = new Color(1f, 0.15f, 0.1f, 0.9f);
    [Serializable]
    public struct MapLandmark
    {
        public string LandmarkName;
        [Tooltip("Actual Unity world X coordinate.")]
        public float worldX;

        [Tooltip("Actual Unity world Z coordinate.")]
        public float worldZ;

        [Tooltip("Horizontal position on artwork (0 = left, 1 = right).")]
        [Range(0f, 1f)]
        public float artU;

        [Tooltip("Vertical position on artwork (0 = bottom, 1 = top).")]
        [Range(0f, 1f)]
        public float artV;
    }

    [Serializable]
    public struct MapTriangle
    {
        [Tooltip("Index of first landmark.")]
        public int a;

        [Tooltip("Index of second landmark.")]
        public int b;

        [Tooltip("Index of third landmark.")]
        public int c;
    }

    [Serializable]
    public class AdditionalIsland
    {
        public string islandName = "Island 2";

        [Tooltip("Calibration landmarks belonging to this island.")]
        public MapLandmark[] landmarks;

        [Tooltip("Triangles connecting the landmarks.")]
        public MapTriangle[] triangles;

        [Tooltip("Optional. Terrain tiles of this island. Used only by the Scene View coverage grid so it scans the whole island instead of just the landmark bounds.")]
        public Terrain[] coverageTerrains;
    }

    [Header("UI References")]
    [SerializeField] private GameObject fullWorldMapPanel;
    [SerializeField] private Image combinedMapImage;
    [SerializeField] private RectTransform playerMarker;

    [Header("In-Game Map Coverage Grid")]
    [Tooltip("Transparent Image layered over the illustrated map.")]
    [SerializeField] private Image mapCoverageGridImage;

    [SerializeField] private bool showMapCoverageGrid = false;

    [Tooltip("Width of the generated transparent grid texture.")]
    [SerializeField, Range(512, 4096)]
    private int mapCoverageTextureWidth = 2048;

    [Header("In-Game Calibration Overlay")]
    [Tooltip("A second transparent Image, sibling of the map artwork. Shows landmarks, triangle outlines and filled coverage.")]
    [SerializeField] private Image mapCalibrationOverlayImage;
    [SerializeField] private bool showMapCalibrationOverlay = false;
    [SerializeField] private bool showMapLandmarkDots = true;
    [SerializeField] private bool showMapLandmarkLabels = true;
    [SerializeField] private bool showMapTriangleLines = true;
    [SerializeField] private bool showMapTriangleFill = true;
    [SerializeField, Range(0f, 1f)] private float mapTriangleFillAlpha = 0.25f;
    [SerializeField, Range(512, 4096)] private int overlayTextureWidth = 2048;
    [SerializeField, Range(2, 12)] private int overlayDotRadius = 5;
    [SerializeField, Range(1, 6)] private int overlayLineThickness = 2;
    [SerializeField] private int overlayLabelFontSize = 14;

    private Texture2D overlayTexture;
    private Sprite overlaySprite;

    [Tooltip("Clickable TreasureMap section on PirateHUD.")]
    [SerializeField] private Button treasureMapButton;

    [SerializeField] private Button closeWorldMapButton;

    [Header("Player")]
    [SerializeField] private Transform player;

    [Header("Legacy World Bounds Fallback")]
    [Tooltip("Used only when no valid calibration triangles exist.")]
    [SerializeField] private float worldMinX = 1616f;

    [SerializeField] private float worldMaxX = 3025f;
    [SerializeField] private float worldMinZ = 855f;
    [SerializeField] private float worldMaxZ = 1611f;

    [Header("Playable Area")]
    [Tooltip("Allows an assigned PlayerMotor to move only inside the world X/Z limits above.")]
    [SerializeField] private bool constrainPlayerToMapBounds = true;

    [Header("Map Alignment")]
    [SerializeField] private bool clampMarkerToMapEdges = true;
    [SerializeField] private bool invertMapX = false;
    [SerializeField] private bool invertMapZ = false;

    [Header("Island 1 Calibration")]
    [Tooltip("Your existing four landmarks. Their serialized values are preserved.")]
    [SerializeField]
    private MapLandmark[] landmarks =
        new MapLandmark[0];

    [Tooltip("Triangles connecting Island 1 landmarks.")]
    [SerializeField]
    private MapTriangle[] island1Triangles =
        new MapTriangle[0];

    [Header("Additional Islands")]
    [Tooltip("Add Island 2, Island 3, etc. Each island has independent calibration.")]
    [SerializeField]
    private AdditionalIsland[] additionalIslands =
        new AdditionalIsland[0];

    [Header("Ocean Calibration")]
    [Tooltip("Independent ocean landmarks. Checked AFTER all island triangles.")]
    [SerializeField] private MapLandmark[] oceanLandmarks = new MapLandmark[0];

    [Tooltip("Triangles connecting the ocean landmarks.")]
    [SerializeField] private MapTriangle[] oceanTriangles = new MapTriangle[0];

    [Header("Ship Marker (Optional)")]
    [SerializeField] private bool showShipMarker = false;
    [SerializeField] private Transform ship;
    [SerializeField] private RectTransform shipMarker;

    [Header("Legacy")]
    [Tooltip("Kept for compatibility with the previous Inspector setup. Not used by triangulation.")]
    [SerializeField] private float landmarkBlendRadius = 50f;
    [Header("Temporary Mapping Diagnostics")]
    [SerializeField] private bool enableMappingDiagnostics = false;
    [SerializeField] private float diagnosticLogInterval = 0.5f;

    private float nextDiagnosticTime;
    private string lastDiagnosticMessage;
    // Generated in-game coverage grid.
    private Texture2D mapCoverageTexture;
    private Sprite mapCoverageSprite;

    private void Awake()
    {
        if (playerMarker != null)
        {
            playerMarker.anchorMin = new Vector2(0.5f, 0.5f);
            playerMarker.anchorMax = new Vector2(0.5f, 0.5f);
            playerMarker.pivot = new Vector2(0.5f, 0.5f);
        }
        if (shipMarker != null)
        {
            shipMarker.anchorMin = new Vector2(0.5f, 0.5f);
            shipMarker.anchorMax = new Vector2(0.5f, 0.5f);
            shipMarker.pivot = new Vector2(0.5f, 0.5f);
        }
    }

    private void OnEnable()
    {
        if (treasureMapButton != null)
            treasureMapButton.onClick.AddListener(OpenMap);

        if (closeWorldMapButton != null)
            closeWorldMapButton.onClick.AddListener(CloseMap);
    }

    private void Start()
    {
        SetMapVisible(false);

        BuildMapCoverageGrid();
        BuildMapCalibrationOverlay();

        UpdatePlayerMarker();
        UpdateShipMarker();
    }

    private void Update()
    {
        if (ToggleKeyPressedThisFrame())
        {
            ToggleMap();
            return;
        }

        if (IsMapOpen && EscapePressedThisFrame())
            CloseMap();
    }

    private void LateUpdate()
    {
        UpdatePlayerMarker();
        UpdateShipMarker();
    }

    private void OnDisable()
    {
        if (treasureMapButton != null)
            treasureMapButton.onClick.RemoveListener(OpenMap);

        if (closeWorldMapButton != null)
            closeWorldMapButton.onClick.RemoveListener(CloseMap);
    }

    public void OpenMap()
    {
        SetMapVisible(true);
    }

    public void CloseMap()
    {
        SetMapVisible(false);
    }

    public void ToggleMap()
    {
        SetMapVisible(!IsMapOpen);
    }

    public Vector3 ConstrainToPlayableArea(Vector3 position)
    {
        if (!constrainPlayerToMapBounds ||
            worldMaxX - worldMinX <= 0.001f ||
            worldMaxZ - worldMinZ <= 0.001f)
        {
            return position;
        }

        position.x = Mathf.Clamp(position.x, worldMinX, worldMaxX);
        position.z = Mathf.Clamp(position.z, worldMinZ, worldMaxZ);
        return position;
    }

    private bool IsMapOpen =>
        fullWorldMapPanel != null &&
        fullWorldMapPanel.activeSelf;

    private void SetMapVisible(bool visible)
    {
        if (fullWorldMapPanel != null &&
            fullWorldMapPanel.activeSelf != visible)
        {
            fullWorldMapPanel.SetActive(visible);
        }

        if (treasureMapButton != null &&
            treasureMapButton.gameObject.activeSelf == visible)
        {
            treasureMapButton.gameObject.SetActive(!visible);
        }
    }

    private void BuildMapCalibrationOverlay()
    {
        if (mapCalibrationOverlayImage == null)
            return;

        if (!showMapCalibrationOverlay)
        {
            mapCalibrationOverlayImage.gameObject.SetActive(false);
            return;
        }

        if (combinedMapImage == null || combinedMapImage.sprite == null)
            return;

        RectTransform overlayRect = mapCalibrationOverlayImage.rectTransform;
        RectTransform mapRect = combinedMapImage.rectTransform;

        if (overlayRect.parent != mapRect.parent)
        {
            Debug.LogWarning("[World Map] MapCalibrationOverlay must be a sibling of IslandArtwork.");
            return;
        }

        overlayRect.anchorMin = mapRect.anchorMin;
        overlayRect.anchorMax = mapRect.anchorMax;
        overlayRect.pivot = mapRect.pivot;
        overlayRect.anchoredPosition = mapRect.anchoredPosition;
        overlayRect.sizeDelta = mapRect.sizeDelta;
        overlayRect.localRotation = mapRect.localRotation;
        overlayRect.localScale = mapRect.localScale;
        overlayRect.SetSiblingIndex(mapRect.GetSiblingIndex() + 1);

        mapCalibrationOverlayImage.raycastTarget = false;
        mapCalibrationOverlayImage.preserveAspect = combinedMapImage.preserveAspect;
        mapCalibrationOverlayImage.type = Image.Type.Simple;
        mapCalibrationOverlayImage.color = Color.white;

        float aspect = combinedMapImage.sprite.rect.width / combinedMapImage.sprite.rect.height;
        int w = Mathf.Max(512, overlayTextureWidth);
        int h = Mathf.Max(1, Mathf.RoundToInt(w / aspect));

        overlayTexture = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        overlayTexture.name = "Generated_MapCalibrationOverlay";
        overlayTexture.wrapMode = TextureWrapMode.Clamp;

        Color32[] pixels = new Color32[w * h];

        // Collect every calibrated region: Island 1, extra islands, ocean.
        var regions = new List<(MapLandmark[] pts, MapTriangle[] tris, Color color, string name)>();
        regions.Add((landmarks, island1Triangles, new Color(0.1f, 1f, 0.2f), "I1"));

        Color[] palette = { Color.cyan, new Color(1f, 0.65f, 0.1f), Color.magenta, Color.yellow, Color.white };
        if (additionalIslands != null)
        {
            for (int i = 0; i < additionalIslands.Length; i++)
            {
                if (additionalIslands[i] == null) continue;
                regions.Add((additionalIslands[i].landmarks, additionalIslands[i].triangles,
                             palette[i % palette.Length], "I" + (i + 2)));
            }
        }
        regions.Add((oceanLandmarks, oceanTriangles, new Color(0.2f, 0.5f, 1f), "O"));

        // Pass 1: filled triangles (lowest layer).
        if (showMapTriangleFill)
        {
            foreach (var r in regions)
            {
                if (r.pts == null || r.tris == null) continue;
                Color32 fill = r.color;
                fill.a = (byte)(mapTriangleFillAlpha * 255f);

                foreach (MapTriangle t in r.tris)
                {
                    if (!ValidTriangle(t, r.pts.Length)) continue;
                    FillOverlayTriangle(pixels, w, h,
                        ArtToPixel(r.pts[t.a], w, h),
                        ArtToPixel(r.pts[t.b], w, h),
                        ArtToPixel(r.pts[t.c], w, h), fill);
                }
            }
        }

        // Pass 2: triangle outlines.
        if (showMapTriangleLines)
        {
            foreach (var r in regions)
            {
                if (r.pts == null || r.tris == null) continue;
                Color32 line = r.color;

                foreach (MapTriangle t in r.tris)
                {
                    if (!ValidTriangle(t, r.pts.Length)) continue;
                    Vector2Int a = ArtToPixel(r.pts[t.a], w, h);
                    Vector2Int b = ArtToPixel(r.pts[t.b], w, h);
                    Vector2Int c = ArtToPixel(r.pts[t.c], w, h);
                    DrawOverlayLine(pixels, w, h, a, b, overlayLineThickness, line);
                    DrawOverlayLine(pixels, w, h, b, c, overlayLineThickness, line);
                    DrawOverlayLine(pixels, w, h, c, a, overlayLineThickness, line);
                }
            }
        }

        // Pass 3: landmark dots (top layer) with a dark outline for contrast.
        if (showMapLandmarkDots)
        {
            foreach (var r in regions)
            {
                if (r.pts == null) continue;
                for (int i = 0; i < r.pts.Length; i++)
                {
                    Vector2Int p = ArtToPixel(r.pts[i], w, h);
                    DrawCoverageDot(pixels, w, h, p.x, p.y, overlayDotRadius + 2, new Color32(0, 0, 0, 255));
                    DrawCoverageDot(pixels, w, h, p.x, p.y, overlayDotRadius, r.color);
                }
            }
        }

        overlayTexture.SetPixels32(pixels);
        overlayTexture.Apply(false, false);

        overlaySprite = Sprite.Create(overlayTexture, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        overlaySprite.name = "Generated_MapCalibrationOverlay_Sprite";

        mapCalibrationOverlayImage.sprite = overlaySprite;
        mapCalibrationOverlayImage.enabled = true;
        mapCalibrationOverlayImage.gameObject.SetActive(true);

        if (showMapLandmarkLabels)
            BuildOverlayLabels(regions, overlayRect);
    }

    private void BuildOverlayLabels(
        List<(MapLandmark[] pts, MapTriangle[] tris, Color color, string name)> regions,
        RectTransform parent)
    {
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        Vector2 size = GetDisplayedSpriteSize(combinedMapImage);

        foreach (var r in regions)
        {
            if (r.pts == null) continue;

            for (int i = 0; i < r.pts.Length; i++)
            {
                float u = r.pts[i].artU;
                float v = r.pts[i].artV;
                if (invertMapX) u = 1f - u;
                if (invertMapZ) v = 1f - v;

                var go = new GameObject($"Label_{r.name}_{i}", typeof(RectTransform), typeof(Text));
                go.transform.SetParent(parent, false);

                var rt = (RectTransform)go.transform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(260f, 24f);
                rt.anchoredPosition = new Vector2((u - 0.5f) * size.x, (v - 0.5f) * size.y + 16f);

                var text = go.GetComponent<Text>();
                text.font = font;
                text.fontSize = overlayLabelFontSize;
                text.fontStyle = FontStyle.Bold;
                text.alignment = TextAnchor.MiddleCenter;
                text.color = r.color;
                text.raycastTarget = false;
                text.horizontalOverflow = HorizontalWrapMode.Overflow;

                string n = string.IsNullOrWhiteSpace(r.pts[i].LandmarkName) ? "" : " " + r.pts[i].LandmarkName;
                text.text = $"{r.name}-{i}{n}";

                go.AddComponent<Outline>().effectColor = Color.black;
            }
        }
    }

    private Vector2Int ArtToPixel(MapLandmark lm, int w, int h)
    {
        float u = lm.artU;
        float v = lm.artV;
        if (invertMapX) u = 1f - u;
        if (invertMapZ) v = 1f - v;
        return new Vector2Int(Mathf.RoundToInt(u * (w - 1)), Mathf.RoundToInt(v * (h - 1)));
    }

    private static void DrawOverlayLine(
        Color32[] pixels, int w, int h,
        Vector2Int a, Vector2Int b, int thickness, Color32 color)
    {
        int steps = Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
        if (steps == 0) steps = 1;
        int r = Mathf.Max(0, thickness / 2);

        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            int x = Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t));
            int y = Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t));

            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    int px = x + dx, py = y + dy;
                    if (px < 0 || px >= w || py < 0 || py >= h) continue;
                    pixels[py * w + px] = color;
                }
        }
    }

    private static void FillOverlayTriangle(
        Color32[] pixels, int w, int h,
        Vector2Int a, Vector2Int b, Vector2Int c, Color32 color)
    {
        int minX = Mathf.Max(0, Mathf.Min(a.x, Mathf.Min(b.x, c.x)));
        int maxX = Mathf.Min(w - 1, Mathf.Max(a.x, Mathf.Max(b.x, c.x)));
        int minY = Mathf.Max(0, Mathf.Min(a.y, Mathf.Min(b.y, c.y)));
        int maxY = Mathf.Min(h - 1, Mathf.Max(a.y, Mathf.Max(b.y, c.y)));

        float denom = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
        if (Mathf.Abs(denom) < 0.0001f) return;

        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float l1 = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / denom;
                float l2 = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / denom;
                float l3 = 1f - l1 - l2;

                if (l1 < 0f || l2 < 0f || l3 < 0f) continue;

                // Source-over blend so overlapping triangles stack up visibly.
                Color32 dst = pixels[y * w + x];
                float sa = color.a / 255f;
                float da = dst.a / 255f;
                float oa = sa + da * (1f - sa);
                if (oa <= 0f) continue;

                byte R = (byte)((color.r * sa + dst.r * da * (1f - sa)) / oa);
                byte G = (byte)((color.g * sa + dst.g * da * (1f - sa)) / oa);
                byte B = (byte)((color.b * sa + dst.b * da * (1f - sa)) / oa);
                pixels[y * w + x] = new Color32(R, G, B, (byte)(oa * 255f));
            }
    }

    private static bool EscapePressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null &&
               Keyboard.current.escapeKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Escape);
#endif
    }

    private static bool ToggleKeyPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null &&
               Keyboard.current.mKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.M);
#endif
    }

    // ---------------------------------------------------------
    // PLAYER MARKER
    // ---------------------------------------------------------

    private void UpdatePlayerMarker()
    {
        if (player == null ||
            combinedMapImage == null ||
            playerMarker == null ||
            combinedMapImage.sprite == null)
        {
            return;
        }

        Vector2 artUV = WorldToArtUV(
            player.position.x,
            player.position.z
        );

        float u = artUV.x;
        float v = artUV.y;

        bool insideBounds =
            u >= 0f && u <= 1f &&
            v >= 0f && v <= 1f;

        if (!insideBounds && !clampMarkerToMapEdges)
        {
            playerMarker.gameObject.SetActive(false);
            return;
        }

        if (clampMarkerToMapEdges)
        {
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);
        }

        if (invertMapX)
            u = 1f - u;

        if (invertMapZ)
            v = 1f - v;

        if (!playerMarker.gameObject.activeSelf)
            playerMarker.gameObject.SetActive(true);

        Vector2 displayedSize =
            GetDisplayedSpriteSize(combinedMapImage);

        playerMarker.anchoredPosition = new Vector2(
            (u - 0.5f) * displayedSize.x,
            (v - 0.5f) * displayedSize.y
        );
    }

    private void UpdateShipMarker()
    {
        if (shipMarker == null)
            return;

        if (!showShipMarker || ship == null ||
            combinedMapImage == null || combinedMapImage.sprite == null)
        {
            if (shipMarker.gameObject.activeSelf)
                shipMarker.gameObject.SetActive(false);
            return;
        }

        Vector2 artUV = WorldToArtUV(ship.position.x, ship.position.z);
        float u = artUV.x;
        float v = artUV.y;

        bool inside = u >= 0f && u <= 1f && v >= 0f && v <= 1f;

        if (!inside && !clampMarkerToMapEdges)
        {
            shipMarker.gameObject.SetActive(false);
            return;
        }

        if (clampMarkerToMapEdges)
        {
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);
        }

        if (invertMapX) u = 1f - u;
        if (invertMapZ) v = 1f - v;

        if (!shipMarker.gameObject.activeSelf)
            shipMarker.gameObject.SetActive(true);

        Vector2 size = GetDisplayedSpriteSize(combinedMapImage);
        shipMarker.anchoredPosition = new Vector2(
            (u - 0.5f) * size.x,
            (v - 0.5f) * size.y);
    }

    // ---------------------------------------------------------
    // WORLD TO ARTWORK MAPPING
    // ---------------------------------------------------------

    private Vector2 WorldToArtUV(float worldX, float worldZ)
    {
        Vector2 p = new Vector2(worldX, worldZ);

        // PASS 1: strict inside-triangle test on every island.
        // No nearest-edge fallback is involved here, so one island
        // can never "steal" a point that another island contains.
        if (TryMapInsideTriangle(
            landmarks,
            island1Triangles,
            p,
            out Vector2 uv,
            out int tri))
        {
            LogMapping("Island 1", tri, "INSIDE TRIANGLE", 0f, p, uv);
            return uv;
        }

        if (additionalIslands != null)
        {
            for (int i = 0; i < additionalIslands.Length; i++)
            {
                AdditionalIsland island = additionalIslands[i];

                if (island == null)
                    continue;

                if (TryMapInsideTriangle(
                    island.landmarks,
                    island.triangles,
                    p,
                    out uv,
                    out tri))
                {
                    LogMapping(
                        island.islandName,
                        tri,
                        "INSIDE TRIANGLE",
                        0f,
                        p,
                        uv
                    );
                    return uv;
                }
            }
        }

        if (TryMapInsideTriangle(
            oceanLandmarks,
            oceanTriangles,
            p,
            out uv,
            out tri))
        {
            LogMapping("Ocean", tri, "INSIDE OCEAN TRIANGLE", 0f, p, uv);
            return uv;
        }

        // PASS 2: no triangle contains the point.
        // Choose the owning island by its landmark bounding box FIRST,
        // then use nearest-edge mapping on that island only.
        string bestName = null;
        float bestBox = float.PositiveInfinity;
        float bestEdge = float.PositiveInfinity;
        Vector2 bestUV = Vector2.zero;
        int bestTri = -1;

        int count = 1 + (additionalIslands != null ? additionalIslands.Length : 0);

        for (int k = 0; k < count; k++)
        {
            MapLandmark[] pts;
            MapTriangle[] tris;
            string name;

            if (k == 0)
            {
                pts = landmarks;
                tris = island1Triangles;
                name = "Island 1";
            }
            else
            {
                AdditionalIsland isl = additionalIslands[k - 1];

                if (isl == null)
                    continue;

                pts = isl.landmarks;
                tris = isl.triangles;
                name = isl.islandName;
            }

            if (pts == null || tris == null || pts.Length < 3)
                continue;

            float box = DistanceToLandmarkBoundsSquared(pts, p);

            float edge = NearestEdgeUV(
                pts,
                tris,
                p,
                out Vector2 edgeUV,
                out int edgeTri
            );

            if (edgeTri < 0)
                continue;

            // Smaller bounding-box distance wins.
            // Edge distance only breaks ties.
            bool better =
                box < bestBox - 0.01f ||
                (Mathf.Abs(box - bestBox) <= 0.01f && edge < bestEdge);

            if (!better)
                continue;

            bestName = name;
            bestBox = box;
            bestEdge = edge;
            bestUV = edgeUV;
            bestTri = edgeTri;
        }

        if (bestName != null)
        {
            LogMapping(
                bestName,
                bestTri,
                "NEAREST EDGE (island chosen by bounds)",
                Mathf.Sqrt(bestEdge),
                p,
                bestUV
            );
            return bestUV;
        }

        if (enableMappingDiagnostics)
            Debug.LogWarning("[World Map Diagnostic] No valid island data. Using linear fallback.");

        return LinearWorldToArtUV(worldX, worldZ);
    }

    // Returns true only if the point is inside a triangle of this island.
    private static bool TryMapInsideTriangle(
        MapLandmark[] points,
        MapTriangle[] triangles,
        Vector2 p,
        out Vector2 uv,
        out int triangleIndex)
    {
        uv = Vector2.zero;
        triangleIndex = -1;

        if (points == null ||
            triangles == null ||
            points.Length < 3)
        {
            return false;
        }

        for (int i = 0; i < triangles.Length; i++)
        {
            if (!ValidTriangle(triangles[i], points.Length))
                continue;

            MapLandmark A = points[triangles[i].a];
            MapLandmark B = points[triangles[i].b];
            MapLandmark C = points[triangles[i].c];

            if (!TryGetBarycentric(
                p,
                new Vector2(A.worldX, A.worldZ),
                new Vector2(B.worldX, B.worldZ),
                new Vector2(C.worldX, C.worldZ),
                out Vector3 w))
            {
                continue;
            }

            if (w.x < -0.0001f ||
                w.y < -0.0001f ||
                w.z < -0.0001f)
            {
                continue;
            }

            uv =
                new Vector2(A.artU, A.artV) * w.x +
                new Vector2(B.artU, B.artV) * w.y +
                new Vector2(C.artU, C.artV) * w.z;

            triangleIndex = i;
            return true;
        }

        return false;
    }

    // Squared distance from a point to the island's landmark bounding box.
    // Returns 0 if the point is inside the box.
    private static float DistanceToLandmarkBoundsSquared(
        MapLandmark[] points,
        Vector2 p)
    {
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity;
        float maxZ = float.NegativeInfinity;

        for (int i = 0; i < points.Length; i++)
        {
            minX = Mathf.Min(minX, points[i].worldX);
            maxX = Mathf.Max(maxX, points[i].worldX);
            minZ = Mathf.Min(minZ, points[i].worldZ);
            maxZ = Mathf.Max(maxZ, points[i].worldZ);
        }

        float dx = Mathf.Max(minX - p.x, 0f, p.x - maxX);
        float dz = Mathf.Max(minZ - p.y, 0f, p.y - maxZ);

        return dx * dx + dz * dz;
    }

    // Nearest point on any triangle edge of ONE island.
    // Returns the squared distance, or +infinity if nothing valid exists.
    private static float NearestEdgeUV(
        MapLandmark[] points,
        MapTriangle[] triangles,
        Vector2 p,
        out Vector2 bestUV,
        out int bestTriangle)
    {
        float best = float.PositiveInfinity;
        bestUV = Vector2.zero;
        bestTriangle = -1;

        for (int i = 0; i < triangles.Length; i++)
        {
            if (!ValidTriangle(triangles[i], points.Length))
                continue;

            MapLandmark A = points[triangles[i].a];
            MapLandmark B = points[triangles[i].b];
            MapLandmark C = points[triangles[i].c];

            ClosestOnEdge(p, A, B, i, ref best, ref bestUV, ref bestTriangle);
            ClosestOnEdge(p, B, C, i, ref best, ref bestUV, ref bestTriangle);
            ClosestOnEdge(p, C, A, i, ref best, ref bestUV, ref bestTriangle);
        }

        return best;
    }

    private static void ClosestOnEdge(
        Vector2 p,
        MapLandmark a,
        MapLandmark b,
        int triangleIndex,
        ref float best,
        ref Vector2 bestUV,
        ref int bestTriangle)
    {
        Vector2 wa = new Vector2(a.worldX, a.worldZ);
        Vector2 wb = new Vector2(b.worldX, b.worldZ);

        Vector2 edge = wb - wa;
        float lengthSquared = edge.sqrMagnitude;

        if (lengthSquared < 0.000001f)
            return;

        float t = Mathf.Clamp01(
            Vector2.Dot(p - wa, edge) / lengthSquared
        );

        float distanceSquared =
            (p - (wa + edge * t)).sqrMagnitude;

        if (distanceSquared >= best)
            return;

        best = distanceSquared;

        bestUV = Vector2.Lerp(
            new Vector2(a.artU, a.artV),
            new Vector2(b.artU, b.artV),
            t
        );

        bestTriangle = triangleIndex;
    }

    private void LogMapping(
        string island,
        int triangle,
        string mode,
        float distance,
        Vector2 p,
        Vector2 uv)
    {
        if (!enableMappingDiagnostics ||
            Time.unscaledTime < nextDiagnosticTime)
        {
            return;
        }

        string message =
            $"[World Map Diagnostic]\n" +
            $"Island: {island}\n" +
            $"Triangle: {triangle}\n" +
            $"Mapping: {mode}\n" +
            $"Distance from triangle region: {distance:F2} units\n" +
            $"Player World XZ: ({p.x:F2}, {p.y:F2})\n" +
            $"Artwork UV: ({uv.x:F4}, {uv.y:F4})";

        if (message != lastDiagnosticMessage)
        {
            Debug.Log(message);
            lastDiagnosticMessage = message;
        }

        nextDiagnosticTime =
            Time.unscaledTime + diagnosticLogInterval;
    }

    private static bool ValidTriangle(
        MapTriangle triangle,
        int pointCount)
    {
        if (triangle.a < 0 ||
            triangle.b < 0 ||
            triangle.c < 0 ||
            triangle.a >= pointCount ||
            triangle.b >= pointCount ||
            triangle.c >= pointCount)
        {
            return false;
        }

        return triangle.a != triangle.b &&
               triangle.b != triangle.c &&
               triangle.c != triangle.a;
    }

    // ---------------------------------------------------------
    // BARYCENTRIC COORDINATES
    // ---------------------------------------------------------

    private static bool TryGetBarycentric(
        Vector2 point,
        Vector2 a,
        Vector2 b,
        Vector2 c,
        out Vector3 weights)
    {
        weights = Vector3.zero;

        Vector2 v0 = b - a;
        Vector2 v1 = c - a;
        Vector2 v2 = point - a;

        float d00 = Vector2.Dot(v0, v0);
        float d01 = Vector2.Dot(v0, v1);
        float d11 = Vector2.Dot(v1, v1);
        float d20 = Vector2.Dot(v2, v0);
        float d21 = Vector2.Dot(v2, v1);

        float denominator =
            d00 * d11 - d01 * d01;

        if (Mathf.Abs(denominator) < 0.000001f)
            return false;

        float v =
            (d11 * d20 - d01 * d21) / denominator;

        float w =
            (d00 * d21 - d01 * d20) / denominator;

        float u = 1f - v - w;

        weights = new Vector3(u, v, w);

        return true;
    }

    // ---------------------------------------------------------
    // LINEAR FALLBACK
    // ---------------------------------------------------------

    private Vector2 LinearWorldToArtUV(
        float worldX,
        float worldZ)
    {
        if (worldMaxX - worldMinX <= 0.001f ||
            worldMaxZ - worldMinZ <= 0.001f)
        {
            return new Vector2(0.5f, 0.5f);
        }

        float u =
            (worldX - worldMinX) /
            (worldMaxX - worldMinX);

        float v =
            (worldZ - worldMinZ) /
            (worldMaxZ - worldMinZ);

        return new Vector2(u, v);
    }

    // ---------------------------------------------------------
    // IMAGE DISPLAY SIZE
    // ---------------------------------------------------------

    private static Vector2 GetDisplayedSpriteSize(Image image)
    {
        Rect rect = image.rectTransform.rect;
        Sprite sprite = image.sprite;

        if (sprite == null ||
            rect.width <= 0f ||
            rect.height <= 0f)
        {
            return rect.size;
        }

        float spriteAspect =
            sprite.rect.width / sprite.rect.height;

        float containerAspect =
            rect.width / rect.height;

        if (containerAspect > spriteAspect)
        {
            return new Vector2(
                rect.height * spriteAspect,
                rect.height
            );
        }

        return new Vector2(
            rect.width,
            rect.width / spriteAspect
        );
    }

    private void BuildMapCoverageGrid()
    {
        if (!showMapCoverageGrid)
        {
            if (mapCoverageGridImage != null)
                mapCoverageGridImage.gameObject.SetActive(false);
            return;
        }

        if (mapCoverageGridImage == null ||
            combinedMapImage == null ||
            combinedMapImage.sprite == null)
        {
            Debug.LogWarning(
                "[World Map] Coverage grid Image or map artwork is missing."
            );
            return;
        }

        if (landmarks == null || landmarks.Length < 3 ||
            island1Triangles == null || island1Triangles.Length == 0)
        {
            Debug.LogWarning(
                "[World Map] Island 1 has no valid calibration data for the coverage grid."
            );
            return;
        }

        if (!TryGetMapCoverageBounds(
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ))
        {
            Debug.LogWarning(
                "[World Map] Could not determine Island 1 coverage bounds."
            );
            return;
        }

        // Keep the overlay aligned with the original artwork.
        RectTransform gridRect = mapCoverageGridImage.rectTransform;
        RectTransform mapRect = combinedMapImage.rectTransform;

        if (gridRect.parent != mapRect.parent)
        {
            Debug.LogWarning(
                "[World Map] MapCoverageGrid must be a sibling of IslandArtwork."
            );
            return;
        }

        gridRect.anchorMin = mapRect.anchorMin;
        gridRect.anchorMax = mapRect.anchorMax;
        gridRect.pivot = mapRect.pivot;
        gridRect.anchoredPosition = mapRect.anchoredPosition;
        gridRect.sizeDelta = mapRect.sizeDelta;
        gridRect.localRotation = mapRect.localRotation;
        gridRect.localScale = mapRect.localScale;

        // Place the grid above the artwork, but below the player marker.
        gridRect.SetSiblingIndex(
            mapRect.GetSiblingIndex() + 1
        );

        mapCoverageGridImage.raycastTarget = false;
        mapCoverageGridImage.preserveAspect =
            combinedMapImage.preserveAspect;
        mapCoverageGridImage.type = Image.Type.Simple;
        mapCoverageGridImage.color = Color.white;

        // Calculate texture dimensions using the original artwork aspect ratio.
        float artworkAspect =
            combinedMapImage.sprite.rect.width /
            combinedMapImage.sprite.rect.height;

        int textureWidth = Mathf.Max(512, mapCoverageTextureWidth);

        int textureHeight = Mathf.Max(
            1,
            Mathf.RoundToInt(textureWidth / artworkAspect)
        );

        mapCoverageTexture = new Texture2D(
            textureWidth,
            textureHeight,
            TextureFormat.RGBA32,
            false,
            true
        );

        mapCoverageTexture.name = "Generated_MapCoverageGrid";
        mapCoverageTexture.filterMode = FilterMode.Point;
        mapCoverageTexture.wrapMode = TextureWrapMode.Clamp;

        Color32[] pixels = new Color32[
            textureWidth * textureHeight
        ];

        // Transparent background.
        Color32 transparent = new Color32(0, 0, 0, 0);

        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = transparent;

        // Match the Scene View grid spacing and sample limits.
        float spacing = Mathf.Max(5f, coverageGridSpacing);

        int columns =
            Mathf.CeilToInt((maxX - minX) / spacing) + 1;

        int rows =
            Mathf.CeilToInt((maxZ - minZ) / spacing) + 1;

        long sampleCount = (long)columns * rows;

        int safeMaxSamples = Mathf.Max(100, coverageMaxSamples);

        if (sampleCount > safeMaxSamples)
        {
            float scale = Mathf.Sqrt(
                (float)sampleCount / safeMaxSamples
            );

            spacing *= scale;

            columns =
                Mathf.CeilToInt((maxX - minX) / spacing) + 1;

            rows =
                Mathf.CeilToInt((maxZ - minZ) / spacing) + 1;
        }

        // Keep the dot size proportional to the Scene View dot size.
        float worldWidth = Mathf.Max(0.001f, maxX - minX);

        int dotRadius = Mathf.Clamp(
            Mathf.RoundToInt(
                (coverageDotSize * 0.5f / worldWidth) * textureWidth
            ),
            1,
            8
        );

        Color32 green = coveredSampleColor;
        Color32 red = uncoveredSampleColor;

        int coveredCount = 0;
        int uncoveredCount = 0;

        for (int x = 0; x < columns; x++)
        {
            float worldX = Mathf.Min(
                minX + x * spacing,
                maxX
            );

            for (int z = 0; z < rows; z++)
            {
                float worldZ = Mathf.Min(
                    minZ + z * spacing,
                    maxZ
                );

                // Calculate the corresponding artwork position.
                bool hasMapping = TryGetCoverageMapUV(
                    new Vector2(worldX, worldZ),
                    out Vector2 artUV,
                    out bool covered
                );

                if (!hasMapping)
                    continue;

                if (covered)
                    coveredCount++;
                else
                    uncoveredCount++;

                // Apply the same map orientation settings as the player marker.
                float u = artUV.x;
                float v = artUV.y;

                if (invertMapX)
                    u = 1f - u;

                if (invertMapZ)
                    v = 1f - v;

                // Do not draw samples outside the artwork.
                if (u < 0f || u > 1f ||
                    v < 0f || v > 1f)
                {
                    continue;
                }

                int pixelX = Mathf.RoundToInt(
                    u * (textureWidth - 1)
                );

                int pixelY = Mathf.RoundToInt(
                    v * (textureHeight - 1)
                );

                Color32 dotColor = covered ? green : red;

                DrawCoverageDot(
                    pixels,
                    textureWidth,
                    textureHeight,
                    pixelX,
                    pixelY,
                    dotRadius,
                    dotColor
                );
            }
        }

        mapCoverageTexture.SetPixels32(pixels);
        mapCoverageTexture.Apply(false, false);

        // Create a Sprite so it can be displayed by a normal UI Image.
        mapCoverageSprite = Sprite.Create(
            mapCoverageTexture,
            new Rect(0, 0, textureWidth, textureHeight),
            new Vector2(0.5f, 0.5f),
            100f
        );

        mapCoverageSprite.name = "Generated_MapCoverageGrid_Sprite";

        mapCoverageGridImage.sprite = mapCoverageSprite;
        mapCoverageGridImage.enabled = true;
        mapCoverageGridImage.gameObject.SetActive(
            showMapCoverageGrid
        );

        Debug.Log(
            $"[World Map] Coverage grid generated. " +
            $"Green samples: {coveredCount}, " +
            $"Red samples: {uncoveredCount}, " +
            $"Spacing: {spacing:F2} world units."
        );
    }


    // Draws one small circular dot into the transparent texture.
    private static void DrawCoverageDot(
        Color32[] pixels,
        int width,
        int height,
        int centerX,
        int centerY,
        int radius,
        Color32 color)
    {
        int radiusSquared = radius * radius;

        for (int x = -radius; x <= radius; x++)
        {
            for (int y = -radius; y <= radius; y++)
            {
                if (x * x + y * y > radiusSquared)
                    continue;

                int pixelX = centerX + x;
                int pixelY = centerY + y;

                if (pixelX < 0 || pixelX >= width ||
                    pixelY < 0 || pixelY >= height)
                {
                    continue;
                }

                pixels[pixelY * width + pixelX] = color;
            }
        }
    }


    // Uses the same Terrain bounds as the Scene View coverage visualizer.
    private bool TryGetMapCoverageBounds(
        out float minX,
        out float maxX,
        out float minZ,
        out float maxZ)
    {
        minX = float.PositiveInfinity;
        maxX = float.NegativeInfinity;
        minZ = float.PositiveInfinity;
        maxZ = float.NegativeInfinity;

        bool foundTerrain = false;

        if (island1CoverageTerrains != null)
        {
            for (int i = 0; i < island1CoverageTerrains.Length; i++)
            {
                Terrain terrain = island1CoverageTerrains[i];

                if (terrain == null || terrain.terrainData == null)
                    continue;

                Vector3 origin = terrain.transform.position;

                Vector3 size = Vector3.Scale(
                    terrain.terrainData.size,
                    terrain.transform.lossyScale
                );

                minX = Mathf.Min(minX, origin.x);
                maxX = Mathf.Max(maxX, origin.x + size.x);

                minZ = Mathf.Min(minZ, origin.z);
                maxZ = Mathf.Max(maxZ, origin.z + size.z);

                foundTerrain = true;
            }
        }

        if (foundTerrain)
            return maxX > minX && maxZ > minZ;

        // Same fallback as the Scene View visualizer.
        if (landmarks == null || landmarks.Length == 0)
            return false;

        for (int i = 0; i < landmarks.Length; i++)
        {
            minX = Mathf.Min(minX, landmarks[i].worldX);
            maxX = Mathf.Max(maxX, landmarks[i].worldX);

            minZ = Mathf.Min(minZ, landmarks[i].worldZ);
            maxZ = Mathf.Max(maxZ, landmarks[i].worldZ);
        }

        return maxX > minX && maxZ > minZ;
    }


    // Returns the artwork UV for a coverage sample.
    // True means the world position is covered by a triangle.
    // False means the position is uncovered and its UV is estimated
    // by extending the nearest triangle's affine mapping.

    private bool TryGetCoverageMapUV(
        Vector2 worldPoint,
        out Vector2 artUV,
        out bool covered)
    {
        artUV = Vector2.zero;
        covered = false;

        // First, find a triangle that actually contains the point.
        for (int i = 0; i < island1Triangles.Length; i++)
        {
            MapTriangle triangle = island1Triangles[i];

            if (!ValidTriangle(triangle, landmarks.Length))
                continue;

            MapLandmark a = landmarks[triangle.a];
            MapLandmark b = landmarks[triangle.b];
            MapLandmark c = landmarks[triangle.c];

            Vector2 worldA = new Vector2(a.worldX, a.worldZ);
            Vector2 worldB = new Vector2(b.worldX, b.worldZ);
            Vector2 worldC = new Vector2(c.worldX, c.worldZ);

            if (!TryGetBarycentric(
                worldPoint,
                worldA,
                worldB,
                worldC,
                out Vector3 weights))
            {
                continue;
            }

            if (weights.x < -0.0001f ||
                weights.y < -0.0001f ||
                weights.z < -0.0001f)
            {
                continue;
            }

            Vector2 artA = new Vector2(a.artU, a.artV);
            Vector2 artB = new Vector2(b.artU, b.artV);
            Vector2 artC = new Vector2(c.artU, c.artV);

            artUV =
                artA * weights.x +
                artB * weights.y +
                artC * weights.z;

            covered = true;
            return true;
        }

        // No containing triangle. Find the nearest triangle.
        // Extend its affine mapping to estimate the red dot position.
        float bestDistance = float.PositiveInfinity;
        bool foundNearest = false;

        for (int i = 0; i < island1Triangles.Length; i++)
        {
            MapTriangle triangle = island1Triangles[i];

            if (!ValidTriangle(triangle, landmarks.Length))
                continue;

            MapLandmark a = landmarks[triangle.a];
            MapLandmark b = landmarks[triangle.b];
            MapLandmark c = landmarks[triangle.c];

            Vector2 worldA = new Vector2(a.worldX, a.worldZ);
            Vector2 worldB = new Vector2(b.worldX, b.worldZ);
            Vector2 worldC = new Vector2(c.worldX, c.worldZ);

            if (!TryGetBarycentric(
                worldPoint,
                worldA,
                worldB,
                worldC,
                out Vector3 weights))
            {
                continue;
            }

            float distance = Mathf.Min(
                DistanceToSegmentSquared(worldPoint, worldA, worldB),
                DistanceToSegmentSquared(worldPoint, worldB, worldC),
                DistanceToSegmentSquared(worldPoint, worldC, worldA)
            );

            if (distance >= bestDistance)
                continue;

            bestDistance = distance;

            Vector2 artA = new Vector2(a.artU, a.artV);
            Vector2 artB = new Vector2(b.artU, b.artV);
            Vector2 artC = new Vector2(c.artU, c.artV);

            artUV =
                artA * weights.x +
                artB * weights.y +
                artC * weights.z;

            foundNearest = true;
        }

        covered = false;

        return foundNearest;
    }



    private static float DistanceToSegmentSquared(
        Vector2 point,
        Vector2 start,
        Vector2 end)
    {
        Vector2 edge = end - start;

        float lengthSquared = edge.sqrMagnitude;

        if (lengthSquared < 0.000001f)
            return (point - start).sqrMagnitude;

        float t = Mathf.Clamp01(
            Vector2.Dot(point - start, edge) / lengthSquared
        );

        Vector2 closest = start + edge * t;

        return (point - closest).sqrMagnitude;
    }


    // Clean up generated resources when this controller is destroyed.
    private void OnDestroy()
    {
        if (mapCoverageSprite != null)
            Destroy(mapCoverageSprite);

        if (mapCoverageTexture != null)
            Destroy(mapCoverageTexture);

        if (overlaySprite != null) Destroy(overlaySprite);
        if (overlayTexture != null) Destroy(overlayTexture);
    }


#if UNITY_EDITOR

    // ---------------------------------------------------------
    // SCENE VIEW CALIBRATION DEBUGGING
    // ---------------------------------------------------------

    private void OnDrawGizmosSelected()
    {
        if (!showCalibrationDebug)
            return;

        // Island 1: Green
        DrawIslandDebug(
            landmarks,
            island1Triangles,
            new Color(0.1f, 1f, 0.2f, 1f),
            "Island 1",
            island1CoverageTerrains
        );

        DrawIslandDebug(
            oceanLandmarks,
            oceanTriangles,
            new Color(0.2f, 0.5f, 1f, 1f),
            "Ocean",
            null);

        // Additional islands get different colors.
        if (additionalIslands == null)
            return;

        Color[] islandColors =
        {
        Color.cyan,
        new Color(1f, 0.65f, 0.1f),
        Color.magenta,
        Color.yellow,
        Color.white
    };

        for (int i = 0; i < additionalIslands.Length; i++)
        {
            AdditionalIsland island = additionalIslands[i];

            if (island == null)
                continue;

            Color islandColor =
                islandColors[i % islandColors.Length];

            string islandLabel =
                string.IsNullOrEmpty(island.islandName)
                    ? $"Island {i + 2}"
                    : island.islandName;

            DrawIslandDebug(
                island.landmarks,
                island.triangles,
                islandColor,
                islandLabel,
                island.coverageTerrains
            );
        }
    }

    private void DrawIslandDebug(
        MapLandmark[] points,
        MapTriangle[] triangles,
        Color islandColor,
        string islandName,
        Terrain[] coverageTerrains)
    {
        if (points == null)
            return;

        // Draw sampled coverage before the triangle lines so the boundaries remain visible.
        if (showCoverageGrid)
            DrawCoverageGrid(points, triangles, coverageTerrains);

        // Draw triangle boundaries.
        if (showTriangleLines && triangles != null)
        {
            Gizmos.color = islandColor;

            foreach (MapTriangle triangle in triangles)
            {
                if (!ValidTriangle(triangle, points.Length))
                    continue;

                Vector3 a = GetDebugPosition(points[triangle.a]);
                Vector3 b = GetDebugPosition(points[triangle.b]);
                Vector3 c = GetDebugPosition(points[triangle.c]);

                Gizmos.DrawLine(a, b);
                Gizmos.DrawLine(b, c);
                Gizmos.DrawLine(c, a);
            }
        }

        // Draw landmark markers and labels.
        for (int i = 0; i < points.Length; i++)
        {
            MapLandmark landmark = points[i];

            Vector3 position = GetDebugPosition(landmark);

            if (showLandmarkMarkers)
            {
                Gizmos.color = islandColor;

                Gizmos.DrawSphere(
                    position,
                    landmarkMarkerSize
                );
            }

            if (showLandmarkLabels)
            {
                string landmarkName =
                    string.IsNullOrWhiteSpace(landmark.LandmarkName)
                        ? "Unnamed Landmark"
                        : landmark.LandmarkName;

                string label =
                    $"{i} - {landmarkName}";

                GUIStyle style = new GUIStyle(EditorStyles.boldLabel);

                style.normal.textColor = islandColor;

                style.fontSize = 12;

                Handles.color = islandColor;

                Handles.Label(
                    position + Vector3.up * landmarkLabelHeight,
                    $"{islandName}: {label}",
                    style
                );
            }
        }
    }

    /// <summary>
    /// Draws a sampled grid over the assigned Terrain bounds. Green samples are
    /// inside at least one configured triangle; red samples are outside every
    /// triangle. If no Terrain is assigned, landmark bounds are used instead.
    /// This is a visual diagnostic only and does not change runtime mapping.
    /// </summary>
    private void DrawCoverageGrid(
        MapLandmark[] points,
        MapTriangle[] triangles,
        Terrain[] coverageTerrains)
    {
        if (points == null || points.Length < 3 ||
            triangles == null || triangles.Length == 0)
        {
            return;
        }

        if (!TryGetCoverageBounds(
            points,
            coverageTerrains,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ))
        {
            return;
        }

        float spacing = Mathf.Max(5f, coverageGridSpacing);
        int columns = Mathf.CeilToInt((maxX - minX) / spacing) + 1;
        int rows = Mathf.CeilToInt((maxZ - minZ) / spacing) + 1;

        // Increase spacing automatically if the selected bounds would create
        // too many gizmos. This keeps the Scene view responsive.
        long sampleCount = (long)columns * rows;
        int safeMaxSamples = Mathf.Max(100, coverageMaxSamples);
        if (sampleCount > safeMaxSamples)
        {
            float scale = Mathf.Sqrt((float)sampleCount / safeMaxSamples);
            spacing *= scale;
            columns = Mathf.CeilToInt((maxX - minX) / spacing) + 1;
            rows = Mathf.CeilToInt((maxZ - minZ) / spacing) + 1;
        }

        float halfDot = Mathf.Max(0.05f, coverageDotSize * 0.5f);
        Vector3 dotSize = new Vector3(halfDot * 2f, 0.2f, halfDot * 2f);

        for (int x = 0; x < columns; x++)
        {
            float worldX = Mathf.Min(minX + x * spacing, maxX);

            for (int z = 0; z < rows; z++)
            {
                float worldZ = Mathf.Min(minZ + z * spacing, maxZ);

                bool covered = IsPointCoveredByAnyTriangle(
                    new Vector2(worldX, worldZ),
                    points,
                    triangles);

                Gizmos.color = covered
                    ? coveredSampleColor
                    : uncoveredSampleColor;

                float drawY = GetCoverageSampleHeight(
                    worldX,
                    worldZ,
                    coverageTerrains);

                Gizmos.DrawCube(
                    new Vector3(worldX, drawY, worldZ),
                    dotSize);
            }
        }
    }

    private bool TryGetCoverageBounds(
        MapLandmark[] points,
        Terrain[] coverageTerrains,
        out float minX,
        out float maxX,
        out float minZ,
        out float maxZ)
    {
        minX = float.PositiveInfinity;
        maxX = float.NegativeInfinity;
        minZ = float.PositiveInfinity;
        maxZ = float.NegativeInfinity;

        bool foundTerrain = false;

        if (coverageTerrains != null)
        {
            for (int i = 0; i < coverageTerrains.Length; i++)
            {
                Terrain terrain = coverageTerrains[i];
                if (terrain == null || terrain.terrainData == null)
                    continue;

                Vector3 origin = terrain.transform.position;
                Vector3 size = Vector3.Scale(
                    terrain.terrainData.size,
                    terrain.transform.lossyScale);

                minX = Mathf.Min(minX, origin.x);
                maxX = Mathf.Max(maxX, origin.x + size.x);
                minZ = Mathf.Min(minZ, origin.z);
                maxZ = Mathf.Max(maxZ, origin.z + size.z);
                foundTerrain = true;
            }
        }

        if (foundTerrain)
            return maxX > minX && maxZ > minZ;

        // Fallback for islands where no Terrain has been assigned.
        if (points == null || points.Length == 0)
            return false;

        for (int i = 0; i < points.Length; i++)
        {
            minX = Mathf.Min(minX, points[i].worldX);
            maxX = Mathf.Max(maxX, points[i].worldX);
            minZ = Mathf.Min(minZ, points[i].worldZ);
            maxZ = Mathf.Max(maxZ, points[i].worldZ);
        }

        return maxX > minX && maxZ > minZ;
    }

    private float GetCoverageSampleHeight(
        float worldX,
        float worldZ,
        Terrain[] coverageTerrains)
    {
        if (coverageTerrains != null)
        {
            for (int i = 0; i < coverageTerrains.Length; i++)
            {
                Terrain terrain = coverageTerrains[i];
                if (terrain == null || terrain.terrainData == null)
                    continue;

                Vector3 origin = terrain.transform.position;
                Vector3 size = terrain.terrainData.size;

                if (worldX < origin.x || worldX > origin.x + size.x ||
                    worldZ < origin.z || worldZ > origin.z + size.z)
                {
                    continue;
                }

                Vector3 worldPosition = new Vector3(worldX, origin.y, worldZ);
                return terrain.SampleHeight(worldPosition) + origin.y + coverageSurfaceOffset;
            }
        }

        return coverageDrawHeight;
    }

    private static bool IsPointCoveredByAnyTriangle(
        Vector2 worldPoint,
        MapLandmark[] points,
        MapTriangle[] triangles)
    {
        for (int i = 0; i < triangles.Length; i++)
        {
            MapTriangle triangle = triangles[i];

            if (!ValidTriangle(triangle, points.Length))
                continue;

            MapLandmark a = points[triangle.a];
            MapLandmark b = points[triangle.b];
            MapLandmark c = points[triangle.c];

            if (!TryGetBarycentric(
                worldPoint,
                new Vector2(a.worldX, a.worldZ),
                new Vector2(b.worldX, b.worldZ),
                new Vector2(c.worldX, c.worldZ),
                out Vector3 weights))
            {
                continue;
            }

            const float edgeTolerance = 0.0001f;

            if (weights.x >= -edgeTolerance &&
                weights.y >= -edgeTolerance &&
                weights.z >= -edgeTolerance)
            {
                return true;
            }
        }

        return false;
    }

    private Vector3 GetDebugPosition(MapLandmark landmark)
    {
        return new Vector3(
            landmark.worldX,
            debugDrawHeight,
            landmark.worldZ
        );
    }

#endif
}