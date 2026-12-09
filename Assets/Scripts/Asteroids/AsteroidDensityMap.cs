using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using TMPro;
using UnityEngine.UI;

public sealed class AsteroidDensityMap : MonoBehaviour
{
    [SerializeField] private AsteroidPosManager asteroidManager;
    [SerializeField] private Camera mapCamera;
    [SerializeField] private CanvasGroup mapPanel;
    [SerializeField] private Transform pointsRoot;
    [SerializeField] private Mesh pointsMesh;
    [SerializeField] private Material pointsMaterial;
    [SerializeField] private Transform miniPlayer;
    [Tooltip("Passive scan radius in chunks on each axis. Scanned chunks are saved per slot.")]
    [SerializeField, Range(1, 10)] private int sampleRadius = 5;

    [Header("Point Reveal")]
    [SerializeField, Min(0f)] private float revealDelay = 0.12f;
    [SerializeField, Min(0f)] private float revealSweepDuration = 0.45f;
    [SerializeField, Min(0f)] private float pointPopDuration = 0.12f;

    [Header("Point Appearance")]
    [Tooltip("Hide map points at or below this density.")]
[SerializeField, Range(0f, 1f)] private float minimumVisibleDensity = 0.05f;
    [SerializeField, Min(0f)] private float emptyDiameter = 0.04f;
    [SerializeField, Min(0f)] private float fullDiameter = 0.42f;
    [SerializeField] private Gradient densityGradient = new Gradient();

    [Header("Map Landmarks")]
    [SerializeField] private StationPosManager stationManager;
    [SerializeField] private POIProxyManager poiProxyManager;
    [Tooltip("Nearby markers in POI chunks. Visited landmarks remain visible beyond this radius.")]
    [SerializeField, Range(0, 10)] private int poiSampleRadius = 2;
    [SerializeField] private RectTransform poiIconLayer;
    [SerializeField] private DensityMapPoiIcon poiIconPrefab;
    [SerializeField] private Sprite stationIcon;
    [SerializeField] private Sprite otherPoiIcon;
    [SerializeField] private PoiIconStyle[] poiIconStyles = System.Array.Empty<PoiIconStyle>();

    [System.Serializable]
    private sealed class PoiIconStyle
    {
        public POIType type;
        public Color tint = Color.white;
        public Sprite[] variants;
    }

    [Header("Landmark Tooltip")]
    [SerializeField] private GameObject poiTooltipRoot;
    [SerializeField] private TMP_Text poiTooltipText;
    [SerializeField] private string anomalyLabel = "Anomaly";
    [SerializeField] private string outpostLabel = "Abandoned Outpost";
    [SerializeField] private string wreckageLabel = "Wreckage";

    [SerializeField, Min(0f)] private float tooltipCursorGap = 20f;
    [SerializeField, Min(0f)] private float tooltipScreenPadding = 12f;

    private readonly HashSet<Vector3Int> visitedPoiChunks = new HashSet<Vector3Int>();
    private Vector3Int? lastPoiVisitChunk;

    private readonly List<DensityMapPoiIcon> poiIcons = new List<DensityMapPoiIcon>();
    private int visiblePoiCount;
    private DensityMapPoiIcon hoveredPoi;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private const int PointBatchSize = 500;
    private static readonly Comparer<Point> PointDepthComparer =
        Comparer<Point>.Create((a, b) => a.Depth.CompareTo(b.Depth));
    private readonly List<PointBatch> pointBatches = new List<PointBatch>();
    private readonly Vector4[] batchColors = new Vector4[PointBatchSize];
    private int pointLayer;
    private AsteroidRegionBounds regionBounds;
    private float regionRadius;
    private int revealedPointCount;
    private int settledPointCount;

    public static bool IsShowing { get; private set; }

    internal AsteroidPosManager AsteroidManager => asteroidManager;
    internal Mesh PointsMesh => pointsMesh;
    internal Material PointsMaterial => pointsMaterial;
    internal int DiscoveryRevision { get; private set; }

    private readonly List<Point> points = new List<Point>();
    private readonly HashSet<Vector3Int> discoveredChunks = new HashSet<Vector3Int>();
    private GraviSaveData discoverySave;
    private Vector3Int lastScanCenter;
    private int lastScanRadius;
    private bool hasScanned;
    private float historyRadius;
    private float historyDistance = 24f;
    private bool open;
    private bool ownsGameplayBlock;
    private float previousTimeScale;
    private float revealTime;
    private Vector3 miniPlayerScale;
    private float miniPlayerRevealStart;
    private float yaw = 35f;
    private float pitch = 25f;
    private float distance = 9f;

    private struct Point
    {
        public Vector3 Position;
        public Vector4 Color;
        public float Diameter;
        public float Depth;
    }

    private sealed class PointBatch
    {
        public readonly Matrix4x4[] Matrices = new Matrix4x4[PointBatchSize];
        public readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
    }

    private void Awake()
    {
        mapCamera.enabled = false;
        mapPanel.alpha = 0f;
        mapPanel.blocksRaycasts = false;
        mapPanel.interactable = false;
        pointLayer = LayerMask.NameToLayer("DensityMap");
        regionBounds = GetComponent<AsteroidRegionBounds>();
        if (miniPlayer != null)
            miniPlayerScale = miniPlayer.localScale;
        ClearPoiTooltip();
    }

    private void Update()
    {
        ScanNearbyChunks();

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            open = false;
        }
        else if (Input.GetKeyDown(KeyCode.M))
        {
            if (open)
                open = false;
            else if (!ownsGameplayBlock && !PauseManager.IsPaused && !UIBlock.IsUIOpen)
                OpenMap();
        }

        if (!ownsGameplayBlock)
            return;

        float dt = Time.unscaledDeltaTime;
        mapPanel.alpha = Mathf.MoveTowards(mapPanel.alpha, open ? 1f : 0f, dt / 0.18f);

        if (!open)
        { ClearPoiTooltip(); return; }

        if (Input.GetMouseButton(1))
        {
            yaw += Input.GetAxisRaw("Mouse X") * 4f;
            pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * 4f, -85f, 85f);
        }

        if (Input.GetKeyDown(KeyCode.Home))
            distance = historyDistance;

        distance = Mathf.Clamp(
            distance * Mathf.Exp(-Input.mouseScrollDelta.y * 0.15f), 2f, historyDistance);
        PositionCamera();

        // Visit one point at a time in the initial view's near-to-far order.
        float revealEnd = revealDelay + revealSweepDuration + pointPopDuration;
        bool revealing = revealTime <= revealEnd;
        if (revealing)
        {
            revealTime += dt;
            if (miniPlayer != null)
                miniPlayer.localScale = miniPlayerScale * GetPopScale(miniPlayerRevealStart);
        }

        UpdatePoiIcons();
    }

    private float GetPointRevealStart(int index)
    {
        return revealDelay + revealSweepDuration * index / Mathf.Max(1, points.Count - 1);
    }

    private float GetPopScale(float start)
    {
        float t = pointPopDuration > 0f
            ? Mathf.Clamp01((revealTime - start) / pointPopDuration)
            : (revealTime >= start ? 1f : 0f);

        float remaining = 1f - t;
        return 1f - remaining * remaining * remaining;
    }

    private float GetRevealStartAt(Vector3 worldPosition)
    {
        float depth = mapCamera.transform.InverseTransformPoint(worldPosition).z;
        int first = 0;
        int end = points.Count;
        while (first < end)
        {
            int middle = first + (end - first) / 2;
            if (points[middle].Depth < depth)
                first = middle + 1;
            else
                end = middle;
        }

        return GetPointRevealStart(Mathf.Min(first, Mathf.Max(0, points.Count - 1)));
    }

    private void OpenMap()
    {
        if (asteroidManager == null || asteroidManager.player == null)
            return;

        var ship = SimpleMove.Instance;
        if (miniPlayer != null && ship != null && ship.rb != null)
        {
            Transform shipTransform = ship.rb.transform;
            Vector3 velocity = ship.rb.linearVelocity;

            // Use the ship's facing when it's nearly stationary.
            const float minSpeed = 0.5f;
            if (velocity.sqrMagnitude < minSpeed * minSpeed)
            {
                miniPlayer.localRotation = shipTransform.rotation;
            }
            else
            {
                Quaternion turnToVelocity = Quaternion.FromToRotation(shipTransform.forward, velocity.normalized);

                miniPlayer.localRotation = turnToVelocity * shipTransform.rotation;
            }
        }

        previousTimeScale = Time.timeScale;
        ownsGameplayBlock = true;
        IsShowing = true;
        UIBlock.IsUIOpen = true;
        Time.timeScale = 0f;

        open = true;
        revealTime = 0f;
        mapPanel.blocksRaycasts = true;
        mapPanel.interactable = true;

        PositionCamera();
        SamplePoints();
        BuildPoiIcons();
        UpdateHistoryDistance();
        if (miniPlayer != null)
        {
            miniPlayerRevealStart = GetRevealStartAt(miniPlayer.position);
            miniPlayer.localScale = miniPlayerScale * GetPopScale(miniPlayerRevealStart);
        }

        distance = Mathf.Clamp(distance, 2f, historyDistance);
        PositionCamera();
        UpdatePoiIcons();
        mapCamera.enabled = true;
    }

    private void ScanNearbyChunks()
    {
        if (asteroidManager == null || asteroidManager.player == null)
            return;

        GraviSaveData save = SaveManager.Instance != null ? SaveManager.Instance.Current : null;
        if (save != discoverySave)
        {
            discoverySave = save;
            discoveredChunks.Clear();
            visitedPoiChunks.Clear();
            lastPoiVisitChunk = null;
            hasScanned = false;

            if (save != null)
            {
                if (save.discoveredAsteroidChunks == null)
                    save.discoveredAsteroidChunks = new List<Vector3Int>();

                discoveredChunks.UnionWith(save.discoveredAsteroidChunks);
                if (save.visitedPoiChunks == null)
                    save.visitedPoiChunks = new List<Vector3Int>();

                visitedPoiChunks.UnionWith(save.visitedPoiChunks);
            }
        }

        Vector3 playerPosition = asteroidManager.player.position;
        RecordPoiVisit(playerPosition);

        Vector3Int center = asteroidManager.WorldToChunkCoord(playerPosition);
        if (hasScanned && center == lastScanCenter && sampleRadius == lastScanRadius)
            return;

        hasScanned = true;
        DiscoveryRevision++;
        lastScanCenter = center;
        lastScanRadius = sampleRadius;
        for (int z = -sampleRadius; z <= sampleRadius; z++)
            for (int y = -sampleRadius; y <= sampleRadius; y++)
                for (int x = -sampleRadius; x <= sampleRadius; x++)
                {
                    Vector3Int coord = center + new Vector3Int(x, y, z);
                    if (discoveredChunks.Add(coord) && discoverySave != null)
                        discoverySave.discoveredAsteroidChunks.Add(coord);
                }
    }

    private void SamplePoints()
    {
        Vector3 playerPosition = asteroidManager.player.position;
        float size = asteroidManager.chunkSize;
        Vector3 halfChunk = Vector3.one * (size * 0.5f);
        float radiusSquared = 0f;

        points.Clear();
        revealedPointCount = 0;
        settledPointCount = 0;
        Matrix4x4 mapToView = mapCamera.transform.worldToLocalMatrix * pointsRoot.localToWorldMatrix;
        foreach (Vector3Int coord in discoveredChunks)
        {
            Vector3 chunkCenter = asteroidManager.ChunkCoordToWorldOrigin(coord) + halfChunk;
            Vector3 position = (chunkCenter - playerPosition) / size;
            radiusSquared = Mathf.Max(radiusSquared, position.sqrMagnitude);

            if (!TrySamplePointAppearance(coord, out float diameter, out Color color))
                continue;

            points.Add(new Point
            {
                Position = position,
                Diameter = diameter,
                Color = color,
                Depth = mapToView.MultiplyPoint3x4(position).z
            });
        }

        points.Sort(PointDepthComparer);
        PreparePointBatches();
        historyRadius = Mathf.Sqrt(radiusSquared) + Mathf.Max(emptyDiameter, fullDiameter) * 0.5f;
        if (regionBounds != null)
            regionRadius = regionBounds.Project(asteroidManager, playerPosition);
    }

    internal bool IsDiscovered(Vector3Int coord) => discoveredChunks.Contains(coord);

    private bool TrySamplePointAppearance(Vector3Int coord, out float diameter, out Color color)
    {
        float density = Mathf.Clamp01(asteroidManager.GetDensityForChunk(coord));
        diameter = 0f;
        color = default;
        if (density <= minimumVisibleDensity)
            return false;

        diameter = Mathf.Lerp(emptyDiameter, fullDiameter, density);
        color = densityGradient.Evaluate(density);
        if (QualitySettings.activeColorSpace == ColorSpace.Linear)
            color = color.linear;
        return true;
    }

    internal bool TrySampleDiscoveredPoint(Vector3Int coord, out float diameter, out Color color)
    {
        if (IsDiscovered(coord))
            return TrySamplePointAppearance(coord, out diameter, out color);

        diameter = 0f;
        color = default;
        return false;
    }

    private void PreparePointBatches()
    {
        for (int start = 0; start < points.Count; start += PointBatchSize)
        {
            int batchIndex = start / PointBatchSize;
            if (batchIndex == pointBatches.Count)
                pointBatches.Add(new PointBatch());

            int count = Mathf.Min(PointBatchSize, points.Count - start);
            for (int i = 0; i < count; i++)
                batchColors[i] = points[start + i].Color;

            pointBatches[batchIndex].Properties.SetVectorArray(BaseColorId, batchColors);
        }
    }

    private void DrawPoints()
    {
        if (pointsMaterial == null || pointLayer < 0)
            return;

        var renderParams = new RenderParams(pointsMaterial)
        {
            camera = mapCamera,
            layer = pointLayer,
            renderingLayerMask = 1u << 2,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
            lightProbeUsage = LightProbeUsage.Off
        };

        if (regionBounds != null && regionBounds.isActiveAndEnabled)
            regionBounds.Draw(renderParams, pointsRoot.localToWorldMatrix);

        if (pointsMesh == null || !pointsMaterial.enableInstancing || !SystemInfo.supportsInstancing)
            return;

        // Revealed points keep their final matrices for the rest of this map session.
        if (open && settledPointCount < points.Count)
        {
            Matrix4x4 mapToWorld = pointsRoot.localToWorldMatrix;
            for (int i = settledPointCount; i < points.Count; i++)
            {
                float scale = GetPopScale(GetPointRevealStart(i));
                if (scale <= 0f)
                    break;

                Point point = points[i];
                pointBatches[i / PointBatchSize].Matrices[i % PointBatchSize] =
                    mapToWorld * Matrix4x4.TRS(point.Position, Quaternion.identity,
                        Vector3.one * (point.Diameter * scale));

                if (scale >= 1f)
                    settledPointCount = i + 1;
                revealedPointCount = i + 1;
            }
        }

        for (int start = 0; start < revealedPointCount; start += PointBatchSize)
        {
            PointBatch batch = pointBatches[start / PointBatchSize];
            renderParams.matProps = batch.Properties;
            int count = Mathf.Min(PointBatchSize, revealedPointCount - start);
            for (int submesh = 0; submesh < pointsMesh.subMeshCount; submesh++)
                Graphics.RenderMeshInstanced(renderParams, pointsMesh, submesh, batch.Matrices, count);
        }
    }

    private void UpdateHistoryDistance()
    {
        float verticalHalfFov = mapCamera.fieldOfView * 0.5f * Mathf.Deg2Rad;
        float horizontalHalfFov = Mathf.Atan(Mathf.Tan(verticalHalfFov) * mapCamera.aspect);
        float halfFov = Mathf.Min(verticalHalfFov, horizontalHalfFov);
        float framingRadius = regionBounds != null && regionBounds.isActiveAndEnabled &&
            regionBounds.IncludeInMapFraming
            ? Mathf.Max(historyRadius, regionRadius)
            : historyRadius;
        historyDistance = Mathf.Max(24f, framingRadius / Mathf.Sin(halfFov) * 1.05f);
    }

    private void RecordPoiVisit(Vector3 playerPosition)
    {
        if (stationManager == null)
            return;

        Vector3Int coord = stationManager.WorldToChunkCoord(playerPosition);
        if (lastPoiVisitChunk == coord)
            return;

        lastPoiVisitChunk = coord;
        if (visitedPoiChunks.Contains(coord) ||
            !stationManager.TryGetPOIWorldPose(coord, out _, out _, out _))
            return;

        visitedPoiChunks.Add(coord);
        discoverySave?.visitedPoiChunks.Add(coord);
    }

    private void BuildPoiIcons()
    {
        visiblePoiCount = 0;
        if (stationManager != null && poiIconLayer != null && poiIconPrefab != null)
        {
            Vector3 playerPosition = asteroidManager.player.position;
            Vector3Int center = stationManager.WorldToChunkCoord(playerPosition);

            foreach (Vector3Int coord in visitedPoiChunks)
                AddPoiIcon(coord, playerPosition);

            for (int z = -poiSampleRadius; z <= poiSampleRadius; z++)
                for (int y = -poiSampleRadius; y <= poiSampleRadius; y++)
                    for (int x = -poiSampleRadius; x <= poiSampleRadius; x++)
                    {
                        Vector3Int coord = center + new Vector3Int(x, y, z);
                        if (!visitedPoiChunks.Contains(coord))
                            AddPoiIcon(coord, playerPosition);
                    }
        }

        for (int i = visiblePoiCount; i < poiIcons.Count; i++)
            poiIcons[i].gameObject.SetActive(false);
    }

    private void AddPoiIcon(Vector3Int coord, Vector3 playerPosition)
    {
        if (!stationManager.TryGetPOIWorldPose(coord, out POIType type, out Vector3 position, out _))
            return;

        string label = type switch
        {
            POIType.Station => StationNameUtil.StationName(coord, stationManager.globalSeed),
            POIType.Anomaly => anomalyLabel,
            POIType.AbandonedOutpost => outpostLabel,
            POIType.Wreckage => wreckageLabel,
            _ => type.ToString()
        };

        if (visiblePoiCount == poiIcons.Count)
            poiIcons.Add(Instantiate(poiIconPrefab, poiIconLayer));

        DensityMapPoiIcon icon = poiIcons[visiblePoiCount++];
        Vector3 mapPosition = (position - playerPosition) / asteroidManager.chunkSize;
        Sprite sprite = type == POIType.Station ? stationIcon : otherPoiIcon;

        Color tint = Color.white;
        foreach (PoiIconStyle style in poiIconStyles)
        {
            if (style == null || style.type != type)
                continue;

            tint = style.tint;
            if (style.variants != null && style.variants.Length > 0)
            {
                uint hash = unchecked((uint)StationNameUtil.StationId(coord, stationManager.globalSeed));
                Sprite variant = style.variants[(int)(hash % (uint)style.variants.Length)];
                if (variant != null)
                    sprite = variant;
            }
            break;
        }

        if (type != POIType.Station && poiProxyManager != null)
        {
            var entry = poiProxyManager.ResolvePrefabEntry(type, coord);
            if (entry != null)
            {
                if (!string.IsNullOrWhiteSpace(entry.displayName))
                    label = entry.displayName;

                if (entry.mapIcon != null)
                    sprite = entry.mapIcon;
            }
        }

        icon.Configure(mapPosition, label, sprite, tint, ShowPoiTooltip, HidePoiTooltip);
        icon.RevealStart = GetRevealStartAt(pointsRoot.TransformPoint(mapPosition));
        historyRadius = Mathf.Max(historyRadius, mapPosition.magnitude);
    }

    private void UpdatePoiIcons()
    {
        for (int i = 0; i < visiblePoiCount; i++)
        {
            DensityMapPoiIcon icon = poiIcons[i];
            Vector3 worldPosition = pointsRoot.TransformPoint(icon.MapPosition);
            Vector3 viewport = mapCamera.WorldToViewportPoint(worldPosition);
            float popScale = GetPopScale(icon.RevealStart);

            bool inView = popScale > 0f && viewport.z >= mapCamera.nearClipPlane &&
                viewport.z <= mapCamera.farClipPlane &&
                viewport.x >= 0f && viewport.x <= 1f &&
                viewport.y >= 0f && viewport.y <= 1f;

            if (icon.gameObject.activeSelf != inView)
                icon.gameObject.SetActive(inView);

            if (!inView)
                continue;

            var anchor = new Vector2(viewport.x, viewport.y);
            icon.Rect.anchorMin = anchor;
            icon.Rect.anchorMax = anchor;
            icon.Rect.anchoredPosition = Vector2.zero;
            icon.Rect.localScale = poiIconPrefab.Rect.localScale * popScale;
        }
    }

    private void ShowPoiTooltip(DensityMapPoiIcon icon)
    {
        if (!open || poiTooltipText == null || poiTooltipRoot == null)
            return;

        hoveredPoi = icon;
        poiTooltipText.text = icon.Label;
        poiTooltipRoot.SetActive(true);

        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)poiTooltipRoot.transform);
        PositionPoiTooltip();
    }

    private void HidePoiTooltip(DensityMapPoiIcon icon)
    {
        if (hoveredPoi == icon)
            ClearPoiTooltip();
    }

    private void ClearPoiTooltip()
    {
        hoveredPoi = null;
        if (poiTooltipRoot != null)
            poiTooltipRoot.SetActive(false);
    }

    private void PositionPoiTooltip()
    {
        if (poiTooltipRoot == null || !poiTooltipRoot.activeInHierarchy ||
            poiTooltipRoot.transform is not RectTransform tooltip ||
            tooltip.parent is not RectTransform parent)
            return;

        Canvas canvas = tooltip.GetComponentInParent<Canvas>();
        if (canvas == null)
            return;

        Canvas rootCanvas = canvas.rootCanvas;
        Camera uiCamera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay
            ? null
            : rootCanvas.worldCamera;

        Vector2 cursor = Input.mousePosition;
        Vector2 gap = Vector2.up * tooltipCursorGap;
        Vector2 padding = Vector2.one * tooltipScreenPadding;
        Vector2 screenSize = new Vector2(Screen.width, Screen.height);

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent, cursor + gap, uiCamera, out Vector2 above) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent, cursor - gap, uiCamera, out Vector2 below) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent, padding, uiCamera, out Vector2 lowerEdge) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent, screenSize - padding, uiCamera, out Vector2 upperEdge))
            return;

        Rect bounds = tooltip.rect;
        float x = above.x - bounds.center.x;
        float y = above.y - bounds.yMin;

        if (y + bounds.yMax > upperEdge.y)
            y = below.y - bounds.yMax;

        float minX = lowerEdge.x - bounds.xMin;
        float maxX = upperEdge.x - bounds.xMax;
        float minY = lowerEdge.y - bounds.yMin;
        float maxY = upperEdge.y - bounds.yMax;

        x = minX <= maxX ? Mathf.Clamp(x, minX, maxX) : (minX + maxX) * 0.5f;
        y = minY <= maxY ? Mathf.Clamp(y, minY, maxY) : (minY + maxY) * 0.5f;

        tooltip.position = parent.TransformPoint(new Vector3(x, y, -5f));
    }

    private void PositionCamera()
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 position = pointsRoot.position + rotation * (Vector3.back * distance);
        mapCamera.transform.SetPositionAndRotation(position, rotation);
        float clipRadius = regionBounds != null && regionBounds.isActiveAndEnabled
            ? Mathf.Max(historyRadius, regionRadius)
            : historyRadius;
        mapCamera.farClipPlane = Mathf.Max(60f, distance + clipRadius + 1f);
    }

    private void LateUpdate()
    {
        if (open && hoveredPoi != null)
            PositionPoiTooltip();

        // Keep the pause menu blocked until all Update input handlers have run.
        if (ownsGameplayBlock && !open && mapPanel.alpha <= 0f)
            FinishClose();

        if (ownsGameplayBlock)
            DrawPoints();
    }

    private void FinishClose()
    {
        mapCamera.enabled = false;
        if (miniPlayer != null)
            miniPlayer.localScale = miniPlayerScale;
        mapPanel.alpha = 0f;
        mapPanel.blocksRaycasts = false;
        mapPanel.interactable = false;
        Time.timeScale = previousTimeScale;
        UIBlock.IsUIOpen = false;
        IsShowing = false;
        ownsGameplayBlock = false;
        open = false;
        ClearPoiTooltip();
    }

    private void OnDisable()
    {
        if (ownsGameplayBlock)
            FinishClose();
    }
}
