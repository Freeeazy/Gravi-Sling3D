using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using TMPro;
using UnityEngine.UI;

public sealed class AsteroidDensityMarchingCubesMap : MonoBehaviour
{
    [SerializeField] private AsteroidPosManager asteroidManager;
    [SerializeField] private Camera mapCamera;
    [SerializeField] private CanvasGroup mapPanel;
    [SerializeField] private Transform pointsRoot;
    [SerializeField] private Transform miniPlayer;
    [Tooltip("Passive scan radius in chunks on each axis. Scanned chunks are saved per slot.")]
    [SerializeField, Range(1, 10)] private int sampleRadius = 5;

    [Header("Marching Cubes")]
    [SerializeField, Range(2, 64)] private int sectorSize = 32;
    [SerializeField] private Material surfaceMaterial;
    [SerializeField] private Material regionBoundsMaterial;
    [SerializeField] private DensitySurface[] densitySurfaces =
    {
        new DensitySurface(0.20f, new Color(0.28f, 0.55f, 0.95f), 0.06f),
        new DensitySurface(0.40f, new Color(0.32f, 0.88f, 0.94f), 0.12f),
        new DensitySurface(0.60f, new Color(1f, 0.74f, 0.28f), 0.22f),
        new DensitySurface(0.80f, new Color(1f, 0.34f, 0.20f), 0.35f)
    };

    [System.Serializable]
    private sealed class DensitySurface
    {
        public bool enabled = true;
        [Range(0f, 1f)] public float threshold;
        [ColorUsage(false, true)] public Color color;
        [Range(0f, 1f)] public float opacity;

        public DensitySurface(float threshold, Color color, float opacity)
        {
            this.threshold = threshold;
            this.color = color;
            this.opacity = opacity;
        }
    }
    [SerializeField, Min(0f)] private float revealDelay = 0.12f;
    [SerializeField, Min(0f)] private float markerPopDuration = 0.12f;

    [Header("Map Landmarks")]
    [SerializeField] private StationPosManager stationManager;
    [SerializeField] private POIProxyManager poiProxyManager;
    [Tooltip("Nearby markers in POI chunks. Visited landmarks remain visible beyond this radius.")]
    [SerializeField, Range(0, 10)] private int poiSampleRadius = 2;
    [SerializeField] private RectTransform poiIconLayer;
    [SerializeField] private DensityMapPoiIcon poiIconPrefab;
    [SerializeField] private Sprite stationIcon;
    [SerializeField] private Sprite questTargetOutline;
    [SerializeField] private Material questTargetOutlineMaterial;
    [SerializeField] private NPCQuestManager questManager;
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
    private readonly Dictionary<Vector3Int, DensityMapPoiIcon> stationIcons = new Dictionary<Vector3Int, DensityMapPoiIcon>();
    private readonly HashSet<Vector3Int> markedTargets = new HashSet<Vector3Int>();
    private readonly List<Image> questTargets = new List<Image>();
    private int visiblePoiCount;
    private DensityMapPoiIcon hoveredPoi;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int LayerOpacityId = Shader.PropertyToID("_LayerOpacity");
    private static readonly int ClipSphereId = Shader.PropertyToID("_ClipSphere");

    internal sealed class CachedSurface
    {
        public readonly Mesh Mesh = new Mesh { name = "Asteroid Density Isosurface" };
        public readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
        public int SampleRevision = -1;
        public float Threshold;
    }

    private readonly List<CachedSurface> cachedSurfaces = new List<CachedSurface>();
    private float[] surfaceSamples;
    private int sampleRevision;
    private bool refreshSurfaces;
    private int densityMapLayer;
    private AsteroidRegionBounds regionBounds;
    private float regionRadius;
    private Vector3 surfaceOffset;
    private bool hasSampledSurface;
    private (Vector3Int origin, int size, int discoveredCount, bool useDensity,
        int seed, float frequency, float warpStrength, float minimum, float maximum) surfaceKey;

    private readonly HashSet<Vector3Int> discoveredChunks = new HashSet<Vector3Int>();
    private GraviSaveData discoverySave;
    private Vector3Int lastScanCenter;
    private int lastScanRadius;
    private bool hasScanned;
    private float historyRadius;
    private float historyDistance = 24f;
    private bool open;
    private bool ownsGameplayBlock;
    public static bool IsShowing { get; private set; }
    internal AsteroidPosManager AsteroidManager => asteroidManager;
    internal int DiscoveryRevision { get; private set; }
    private float previousTimeScale;
    private float revealTime;
    private Vector3 miniPlayerScale;
    private float yaw = 35f;
    private float pitch = 25f;
    private float distance = 9f;

#if UNITY_EDITOR
    private void Reset()
    {
        if (TryGetComponent(out AsteroidDensityMap original))
        {
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(original), this);
            var source = new UnityEditor.SerializedObject(original);
            regionBoundsMaterial = source.FindProperty("pointsMaterial")?.objectReferenceValue as Material;
        }

        string materialPath = UnityEditor.AssetDatabase.GUIDToAssetPath("20f548ec0d884cdaaec7bf9fee3e91c8");
        surfaceMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(materialPath);
    }
#endif

    private void OnValidate()
    {
        refreshSurfaces = true;
    }

    private void Awake()
    {
        if (asteroidManager == null || mapCamera == null || mapPanel == null || pointsRoot == null ||
            surfaceMaterial == null)
        {
            Debug.LogWarning("Assign the density map references and surface material before testing.", this);
            enabled = false;
            return;
        }

        if (TryGetComponent(out AsteroidDensityMap original) && original.enabled)
        {
            Debug.LogWarning("Disable AsteroidDensityMap on this object before testing Marching Cubes.", this);
            enabled = false;
            return;
        }

        mapCamera.enabled = false;
        mapPanel.alpha = 0f;
        mapPanel.blocksRaycasts = false;
        mapPanel.interactable = false;
        densityMapLayer = LayerMask.NameToLayer("DensityMap");
        regionBounds = GetComponent<AsteroidRegionBounds>();
        if (miniPlayer != null)
            miniPlayerScale = miniPlayer.localScale;
        ClearPoiTooltip();
    }

    private void Update()
    {
        ScanNearbyChunks();

        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace) ||
            (open && PauseManager.IsPaused))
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

        if (refreshSurfaces)
            RefreshSurfaceMeshes();

        revealTime += dt;
        if (miniPlayer != null)
            miniPlayer.localScale = miniPlayerScale * GetPopScale(revealDelay);

        UpdatePoiIcons();
    }

    private float GetPopScale(float start)
    {
        float t = markerPopDuration > 0f
            ? Mathf.Clamp01((revealTime - start) / markerPopDuration)
            : (revealTime >= start ? 1f : 0f);

        float remaining = 1f - t;
        return 1f - remaining * remaining * remaining;
    }

    private void OpenMap()
    {
        if (asteroidManager == null || asteroidManager.player == null || surfaceMaterial == null)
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
        BuildSurface();
        if (regionBounds != null)
            regionRadius = regionBounds.Project(asteroidManager, asteroidManager.player.position);
        BuildPoiIcons();
        UpdateHistoryDistance();
        if (miniPlayer != null)
            miniPlayer.localScale = miniPlayerScale * GetPopScale(revealDelay);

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
            hasSampledSurface = false;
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

    private void BuildSurface()
    {
        Vector3 playerPosition = asteroidManager.player.position;
        int size = Mathf.Clamp(sectorSize, 2, 64);
        int halfSize = size / 2;
        Vector3Int playerChunk = asteroidManager.WorldToChunkCoord(playerPosition);

        // Floor division keeps the centered grid consistent on the negative side of the origin.
        int SectorMinimum(int chunk) => Mathf.FloorToInt((chunk + halfSize) / (float)size) * size - halfSize;
        var origin = new Vector3Int(SectorMinimum(playerChunk.x), SectorMinimum(playerChunk.y),
            SectorMinimum(playerChunk.z));
        surfaceOffset = (asteroidManager.ChunkCoordToWorldOrigin(origin) - playerPosition) /
            Mathf.Max(1f, asteroidManager.chunkSize);

        // Frame the sector even when it has no threshold crossings yet.
        Vector3 center = surfaceOffset + Vector3.one * (size * 0.5f);
        var absoluteCenter = new Vector3(Mathf.Abs(center.x), Mathf.Abs(center.y), Mathf.Abs(center.z));
        historyRadius = (absoluteCenter + Vector3.one * (size * 0.5f + 0.5f)).magnitude;

        var key = (origin, size, discoveredChunks.Count, asteroidManager.useDensity,
            asteroidManager.densitySeed, asteroidManager.densityFrequency,
            asteroidManager.densityWarpStrength, asteroidManager.minDensity, asteroidManager.maxDensity);
        if (!hasSampledSurface || key != surfaceKey)
        {
            // Cells use the first sample on the positive neighbor face as their shared border.
            int stride = size + 1;
            int sampleCount = stride * stride * stride;
            if (surfaceSamples == null || surfaceSamples.Length != sampleCount)
                surfaceSamples = new float[sampleCount];

            SampleDensityGrid(origin, stride, surfaceSamples);

            surfaceKey = key;
            hasSampledSurface = true;
            sampleRevision++;
        }

        RefreshSurfaceMeshes();
    }

    private void RefreshSurfaceMeshes()
    {
        refreshSurfaces = false;
        RefreshSurfaceMeshes(cachedSurfaces, surfaceSamples, surfaceKey.size, sampleRevision);
    }

    internal void SampleDensityGrid(Vector3Int origin, int stride, float[] samples)
    {
        int index = 0;
        for (int z = 0; z < stride; z++)
        for (int y = 0; y < stride; y++)
        for (int x = 0; x < stride; x++)
        {
            Vector3Int chunk = origin + new Vector3Int(x, y, z);
            samples[index++] = discoveredChunks.Contains(chunk)
                ? Mathf.Clamp01(asteroidManager.GetDensityForChunk(chunk))
                : float.NaN;
        }
    }

    internal void RefreshSurfaceMeshes(List<CachedSurface> surfaces, float[] samples, int size, int revision)
    {
        int count = densitySurfaces?.Length ?? 0;
        for (int i = surfaces.Count - 1; i >= count; i--)
        {
            if (surfaces[i] != null)
                Destroy(surfaces[i].Mesh);
            surfaces.RemoveAt(i);
        }

        for (int i = 0; i < count; i++)
        {
            if (i == surfaces.Count)
                surfaces.Add(null);

            DensitySurface layer = densitySurfaces[i];
            if (layer == null || !layer.enabled)
                continue;

            CachedSurface cached = surfaces[i] ??= new CachedSurface();
            float threshold = Mathf.Clamp01(layer.threshold);
            if (cached.SampleRevision == revision && cached.Threshold == threshold)
                continue;

            DensityMarchingCubes.Build(cached.Mesh, samples, size, threshold);
            cached.SampleRevision = revision;
            cached.Threshold = threshold;
        }
    }

    private void DrawSurface()
    {
        if (surfaceMaterial == null || densityMapLayer < 0)
            return;

        var renderParams = new RenderParams(surfaceMaterial)
        {
            camera = mapCamera,
            layer = densityMapLayer,
            renderingLayerMask = 1u << 2,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
            lightProbeUsage = LightProbeUsage.Off
        };
        if (regionBounds != null && regionBounds.isActiveAndEnabled && regionBoundsMaterial != null)
        {
            RenderParams boundsParams = renderParams;
            boundsParams.material = regionBoundsMaterial;
            regionBounds.Draw(boundsParams, pointsRoot.localToWorldMatrix);
        }

        if (revealTime < revealDelay)
            return;

        Matrix4x4 matrix = pointsRoot.localToWorldMatrix * Matrix4x4.Translate(surfaceOffset);
        DrawSurfaceMeshes(cachedSurfaces, renderParams, matrix, Vector4.zero);
    }

    internal void DrawMinimapSurfaces(List<CachedSurface> surfaces, Camera camera, int layer,
        Matrix4x4 matrix, Vector4 clipSphere)
    {
        var renderParams = new RenderParams(surfaceMaterial)
        {
            camera = camera,
            layer = layer,
            renderingLayerMask = 1u << 2,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
            lightProbeUsage = LightProbeUsage.Off
        };
        DrawSurfaceMeshes(surfaces, renderParams, matrix, clipSphere);
    }

    private void DrawSurfaceMeshes(List<CachedSurface> surfaces, RenderParams renderParams,
        Matrix4x4 matrix, Vector4 clipSphere)
    {
        for (int i = 0; i < Mathf.Min(surfaces.Count, densitySurfaces?.Length ?? 0); i++)
        {
            DensitySurface layer = densitySurfaces[i];
            CachedSurface cached = surfaces[i];
            if (layer == null || !layer.enabled || cached == null || cached.Mesh.subMeshCount == 0 ||
                cached.Mesh.GetIndexCount(0) == 0)
                continue;

            cached.Properties.SetColor(BaseColorId, layer.color);
            cached.Properties.SetFloat(LayerOpacityId, layer.opacity);
            cached.Properties.SetVector(ClipSphereId, clipSphere);
            renderParams.matProps = cached.Properties;
            Graphics.RenderMesh(renderParams, cached.Mesh, 0, matrix);
        }
    }

    [ContextMenu("Log Density Surface Counts")]
    private void LogDensitySurfaceCounts()
    {
        for (int i = 0; i < Mathf.Min(cachedSurfaces.Count, densitySurfaces?.Length ?? 0); i++)
        {
            CachedSurface cached = cachedSurfaces[i];
            if (cached == null || densitySurfaces[i] == null || !densitySurfaces[i].enabled)
                continue;

            Debug.Log($"Density {cached.Threshold:P0}: {cached.Mesh.vertexCount:N0} vertices, " +
                $"{cached.Mesh.GetIndexCount(0) / 3:N0} triangles.", this);
        }
    }

    private void UpdateHistoryDistance()
    {
        float verticalHalfFov = mapCamera.fieldOfView * 0.5f * Mathf.Deg2Rad;
        float horizontalHalfFov = Mathf.Atan(Mathf.Tan(verticalHalfFov) * mapCamera.aspect);
        float halfFov = Mathf.Min(verticalHalfFov, horizontalHalfFov);
        float framingRadius = regionBounds != null && regionBounds.isActiveAndEnabled &&
            regionBounds.IncludeInMapFraming && regionBoundsMaterial != null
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
        stationIcons.Clear();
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

        foreach (var target in questTargets)
            target.transform.SetAsLastSibling();

        NPCQuestManager manager = GetQuestManager();
        if (questTargetOutline != null && manager != null)
        {
            foreach (var quest in manager.ActiveQuests)
                historyRadius = Mathf.Max(historyRadius, GetQuestMapPosition(quest).magnitude);
        }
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
        GetPoiIconAppearance(coord, type, out Sprite sprite, out Color tint);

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
        if (type == POIType.Station)
            stationIcons.Add(coord, icon);
        icon.RevealStart = revealDelay;
        historyRadius = Mathf.Max(historyRadius, mapPosition.magnitude);
    }

    private void GetPoiIconAppearance(Vector3Int coord, POIType type, out Sprite sprite, out Color tint)
    {
        sprite = type == POIType.Station ? stationIcon : otherPoiIcon;
        tint = Color.white;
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

        UpdateQuestTargets();
    }

    private NPCQuestManager GetQuestManager()
    {
        if (questManager != null)
            return questManager;

        var packages = PackageDurabilityManager.Instance;
        return packages != null ? packages.questManager : null;
    }

    private Vector3 GetQuestMapPosition(NPCQuestManager.ActiveQuest quest)
    {
        if (stationIcons.TryGetValue(quest.toCoord, out DensityMapPoiIcon station))
            return station.MapPosition;

        return (quest.toWorldPos - asteroidManager.player.position) / Mathf.Max(1f, asteroidManager.chunkSize);
    }

    private void UpdateQuestTargets()
    {
        int count = 0;
        NPCQuestManager manager = GetQuestManager();
        float elapsed = revealTime - revealDelay;
        if (manager != null && questTargetOutline != null && poiIconLayer != null && elapsed >= 0f)
        {
            float lockScale = QuestBeaconImageScale.EvaluateLockScale(elapsed);
            Vector3 outlineScale = (poiIconPrefab != null ? poiIconPrefab.Rect.localScale : Vector3.one) * lockScale;
            markedTargets.Clear();
            foreach (var quest in manager.ActiveQuests)
            {
                if (!markedTargets.Add(quest.toCoord))
                    continue;

                Vector3 viewport = mapCamera.WorldToViewportPoint(pointsRoot.TransformPoint(GetQuestMapPosition(quest)));
                if (viewport.z < mapCamera.nearClipPlane || viewport.z > mapCamera.farClipPlane ||
                    viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                    continue;

                if (count == questTargets.Count)
                    questTargets.Add(CreateQuestTarget());

                var target = questTargets[count++];
                var rect = target.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(viewport.x, viewport.y);
                rect.anchoredPosition = Vector2.zero;
                rect.localScale = outlineScale;
                target.gameObject.SetActive(true);
            }
        }

        for (int i = count; i < questTargets.Count; i++)
            questTargets[i].gameObject.SetActive(false);
    }

    private Image CreateQuestTarget()
    {
        var outline = new GameObject("Quest Target", typeof(Image)).GetComponent<Image>();
        var rect = outline.rectTransform;
        rect.SetParent(poiIconLayer, false);
        rect.sizeDelta = poiIconPrefab != null ? poiIconPrefab.Rect.rect.size * 1.5f : Vector2.one * 32f;
        outline.sprite = questTargetOutline;
        outline.material = questTargetOutlineMaterial;
        outline.preserveAspect = true;
        outline.raycastTarget = false;

        return outline;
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
        float clipRadius = regionBounds != null && regionBounds.isActiveAndEnabled && regionBoundsMaterial != null
            ? Mathf.Max(historyRadius, regionRadius)
            : historyRadius;
        mapCamera.farClipPlane = Mathf.Max(60f, distance + clipRadius + 1f);
    }

    private void LateUpdate()
    {
        if (open && hoveredPoi != null)
            PositionPoiTooltip();

        if (ownsGameplayBlock && !open && mapPanel.alpha <= 0f)
            FinishClose();

        if (ownsGameplayBlock)
            DrawSurface();
    }

    private void FinishClose()
    {
        mapCamera.enabled = false;
        if (miniPlayer != null)
            miniPlayer.localScale = miniPlayerScale;
        mapPanel.alpha = 0f;
        mapPanel.blocksRaycasts = false;
        mapPanel.interactable = false;
        if (!PauseManager.IsPaused)
        {
            Time.timeScale = previousTimeScale;
            UIBlock.IsUIOpen = false;
        }
        ownsGameplayBlock = false;
        IsShowing = false;
        open = false;
        ClearPoiTooltip();
    }

    private void OnDestroy()
    {
        foreach (var target in questTargets)
        {
            if (target != null)
                Destroy(target.gameObject);
        }

        foreach (CachedSurface cached in cachedSurfaces)
        {
            if (cached != null)
                Destroy(cached.Mesh);
        }
    }

    private void OnDisable()
    {
        if (ownsGameplayBlock)
            FinishClose();
    }
}
