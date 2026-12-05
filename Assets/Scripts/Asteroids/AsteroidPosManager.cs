using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Profiling;

/// <summary>
/// Runtime chunk manager: keeps a 3x3x3 set of AsteroidFieldData chunks around the player.
/// Recycles data without regenerating geometry; owns assignment and density state.
/// </summary>
public class AsteroidPosManager : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Player or camera root to track.")]
    public Transform player;

    [Header("Collision")]
    public AsteroidFieldCollisionDetector collisionDetector;

    [Header("Chunk Volume")]
    [Min(1f)] public float chunkSize = 1000f; // 1k x 1k x 1k
    [Tooltip("3 means 3x3x3. Keep odd.")]
    [Min(1)] public int gridWidth = 3;

    [Header("Generation")]
    public int globalSeed = 12345;
    public AsteroidFieldRuntimeGenerator.Settings settings = new AsteroidFieldRuntimeGenerator.Settings();
    [SerializeField] private AsteroidStartupLayout bakedStartupLayout;

    [Header("Asteroid Density")]
    public bool useDensity = true;

    [Tooltip("Lowest possible density multiplier. 0.25 means 25% of the generated asteroids can show.")]
    [Range(-1f, 1f)] public float minDensity = 0.35f;

    [Tooltip("Highest possible density multiplier. 0.75 means at most 75% of generated asteroids can show.")]
    [Range(0f, 1f)] public float maxDensity = 0.75f;

    [Tooltip("How zoomed-in/out the density noise is. Smaller = smoother larger regions.")]
    [Min(0.0001f)] public float densityFrequency = 0.12f;

    [Tooltip("Maximum bend per axis in density noise cells. Zero disables the warp.")]
    [Range(0f, 0.5f)] public float densityWarpStrength;

    [Tooltip("Separate seed just for density noise.")]
    public int densitySeed = 9999;

    [Header("Debug")]
    public bool generateOnStart = true;
    public bool logChunkCreates = true;

    /// <summary>
    /// Raised whenever a chunk coord is assigned a data object.
    /// IMPORTANT: data contents don't change; only its coord changes.
    /// </summary>
    public event Action<Vector3Int, AsteroidFieldData> OnChunkCreated;
    public event Action OnGridChanged;
    public int ChunksVersion { get; private set; }

    private struct DensityCache
    {
        public AsteroidFieldData data;
        public int sourceCount;
        public int visibleCount;
    }
    private readonly Dictionary<Vector3Int, DensityCache> _densityByCoord =
        new Dictionary<Vector3Int, DensityCache>(64);
    private bool _densitySettingsCached;
    private bool _cachedUseDensity;
    private float _cachedMinDensity, _cachedMaxDensity, _cachedFrequency, _cachedWarpStrength;
    private int _cachedDensitySeed;

    // coord -> data currently occupying that coord (changes on shift)
    private readonly Dictionary<Vector3Int, AsteroidFieldData> _chunks = new Dictionary<Vector3Int, AsteroidFieldData>(64);

    // reusable list buffers to avoid GC in ShiftGrid
    private readonly List<Vector3Int> _toRemove = new List<Vector3Int>(64);
    private readonly List<Vector3Int> _toAdd = new List<Vector3Int>(64);

    private Vector3Int _lastCenterChunk;

    private static readonly ProfilerMarker GenerateChunkMarker = new ProfilerMarker("Asteroids.GenerateChunk");

    internal AsteroidStartupLayout.Warmup StartupWarmup { private get; set; }

    public void ApplyWorldSeed(int worldSeed)
    {
        globalSeed = WorldSeed.Derive(worldSeed, WorldSeed.AsteroidPositions);

        densitySeed = WorldSeed.Derive(worldSeed, WorldSeed.AsteroidDensity);

        _densityByCoord.Clear();
        _densitySettingsCached = false;
    }

    private void Awake()
    {
        if (!player)
        {
            Camera cam = Camera.main;
            player = cam ? cam.transform : transform;
        }
        chunkSize = Mathf.Max(1f, chunkSize);
        gridWidth = Mathf.Max(1, gridWidth);

        if (gridWidth % 2 == 0) gridWidth += 1; // enforce odd

        if (!collisionDetector)
            collisionDetector = FindFirstObjectByType<AsteroidFieldCollisionDetector>();
        if (collisionDetector && !collisionDetector.posManager)
            collisionDetector.posManager = this;
    }

    private void Start()
    {
        if (generateOnStart)
            EnsureGrid();

        StartupWarmup = null;
        _lastCenterChunk = WorldToChunkCoord(player.position);
        UpdateCollisionChunk(_lastCenterChunk);
    }

    private void Update()
    {
        bool densityChanged = RefreshDensitySettings();
        Vector3Int newCenter = WorldToChunkCoord(player ? player.position : transform.position);
        if (newCenter == _lastCenterChunk)
        {
            if (densityChanged) UpdateCollisionChunk(newCenter);
            return;
        }

        ShiftGrid_NoRegen(newCenter);
        _lastCenterChunk = newCenter;

        UpdateCollisionChunk(newCenter);
    }

    public IReadOnlyDictionary<Vector3Int, AsteroidFieldData> Chunks => _chunks;

    private void EnsureGrid(bool useStartupCaches = true)
    {
        if (!AsteroidFieldRuntimeGenerator.CanGenerate(settings))
            return;

        ClearGrid();

        Vector3Int center = WorldToChunkCoord(player ? player.position : Vector3.zero);
        string settingsJson = JsonUtility.ToJson(settings);

        bool useBake = useStartupCaches && bakedStartupLayout &&
            bakedStartupLayout.MatchesBake(
                center, gridWidth, chunkSize, globalSeed, settingsJson);

        bool useWarmup = useStartupCaches && StartupWarmup != null &&
            StartupWarmup.Matches(gridWidth, chunkSize, globalSeed, settingsJson);

        int index = 0;
        foreach (Vector3Int coord in AsteroidStartupLayout.GetCoords(center, gridWidth))
        {
            AsteroidFieldData data = null;

            if (useWarmup && StartupWarmup.TryGetChunk(coord, out var buffers))
            {
                data = buffers.CreateData();
            }
            else if (useBake)
            {
                var baked = bakedStartupLayout.GetBakedChunk(index);
                if (baked)
                    data = Instantiate(baked);
            }

            CreateChunk_OneTime(coord, data);
            index++;
        }

        NotifyGridChanged();
    }

    private void CreateChunk_OneTime(Vector3Int coord, AsteroidFieldData data = null)
    {
        Vector3 origin = ChunkCoordToWorldOrigin(coord);

        if (!data)
        {
            using (GenerateChunkMarker.Auto())
            {
                data = AsteroidFieldRuntimeGenerator.GenerateChunk(
                    settings, origin, chunkSize, HashSeed(globalSeed, coord),
                    localSpace: true);
            }
        }

        _chunks[coord] = data;

        if (logChunkCreates)
            Debug.Log($"[AsteroidPosManager] Created chunk {coord} origin={origin} count={data.count}");

        OnChunkCreated?.Invoke(coord, data);
    }

    // --- shifting WITHOUT regeneration ---
    private void ShiftGrid_NoRegen(Vector3Int newCenter)
    {
        // Compute desired coords around newCenter
        int half = gridWidth / 2;

        _toRemove.Clear();
        _toAdd.Clear();

        // mark which existing coords are now out of range
        foreach (var kv in _chunks)
        {
            Vector3Int c = kv.Key;
            if (Mathf.Abs(c.x - newCenter.x) > half ||
                Mathf.Abs(c.y - newCenter.y) > half ||
                Mathf.Abs(c.z - newCenter.z) > half)
            {
                _toRemove.Add(c);
            }
        }

        // find coords we need that we don't have
        for (int dz = -half; dz <= half; dz++)
            for (int dy = -half; dy <= half; dy++)
                for (int dx = -half; dx <= half; dx++)
                {
                    Vector3Int want = new Vector3Int(newCenter.x + dx, newCenter.y + dy, newCenter.z + dz);
                    if (!_chunks.ContainsKey(want))
                        _toAdd.Add(want);
                }

        // Reassign data objects from old coords to new coords
        int moves = Mathf.Min(_toRemove.Count, _toAdd.Count);

        for (int i = 0; i < moves; i++)
        {
            Vector3Int oldCoord = _toRemove[i];
            Vector3Int newCoord = _toAdd[i];

            AsteroidFieldData data = _chunks[oldCoord];
            _chunks.Remove(oldCoord);
            _densityByCoord.Remove(oldCoord);

            // A new spatial assignment respawns this recycled template for BOTH consumers.
            // Revisiting a still-loaded assignment never runs this reset.
            data.ResetRuntimeDestruction();
            _chunks[newCoord] = data;

            if (logChunkCreates)
                Debug.Log($"[AsteroidPosManager] Moved chunk data {oldCoord} -> {newCoord}");

            // Tell listeners the coord assignment changed (data contents did NOT change)
            OnChunkCreated?.Invoke(newCoord, data);

            if (logChunkCreates)
            {
                float density = GetDensityForChunk(newCoord);
                int visible = GetVisibleCountForChunk(newCoord, data);
                Debug.Log($"[AsteroidDensity] Chunk {newCoord} density={density:0.00}, visible={visible}/{data.count}");
            }
        }

        // Safety: if something got out of sync, fill missing with new allocations (rare)
        for (int i = moves; i < _toAdd.Count; i++)
        {
            CreateChunk_OneTime(_toAdd[i]);
        }
        NotifyGridChanged();
    }

    private void NotifyGridChanged()
    {
        unchecked { ChunksVersion++; }
        OnGridChanged?.Invoke();
    }

    private void UpdateCollisionChunk(Vector3Int centerChunk)
    {
        if (!collisionDetector) return;

        if (_chunks.TryGetValue(centerChunk, out var data))
        {
            collisionDetector.SetCurrentChunk(data, ChunkCoordToWorldOrigin(centerChunk),
                GetVisibleCountForChunk(centerChunk, data));
        }
    }

    public Vector3Int WorldToChunkCoord(Vector3 worldPos)
    {
        float size = Mathf.Max(1f, chunkSize);
        int cx = Mathf.FloorToInt(worldPos.x / size);
        int cy = Mathf.FloorToInt(worldPos.y / size);
        int cz = Mathf.FloorToInt(worldPos.z / size);
        return new Vector3Int(cx, cy, cz);
    }

    public Vector3 ChunkCoordToWorldOrigin(Vector3Int coord)
    {
        float size = Mathf.Max(1f, chunkSize);
        return new Vector3(coord.x * size, coord.y * size, coord.z * size);
    }

    internal static int HashSeed(int baseSeed, Vector3Int c)
    {
        unchecked
        {
            int h = baseSeed;
            h = (h * 397) ^ c.x;
            h = (h * 397) ^ c.y;
            h = (h * 397) ^ c.z;
            return h;
        }
    }
    public float GetDensityForChunk(Vector3Int coord)
    {
        if (!useDensity)
            return 1f;

        // Sample at chunk center in "chunk coordinate space"
        Vector3 sample = new Vector3(
            coord.x * densityFrequency,
            coord.y * densityFrequency,
            coord.z * densityFrequency
        );

        if (densityWarpStrength > 0f)
        {
            Vector3 warpSample = sample * 0.5f;
            var offset = new Vector3(
                SmoothValueNoise3D(warpSample, densitySeed ^ 0x3A5F791B),
                SmoothValueNoise3D(warpSample, densitySeed ^ 0x5D27A961),
                SmoothValueNoise3D(warpSample, densitySeed ^ 0x692FE053));

            // The legacy hash yields [0, 0.5]. Center that range for a signed displacement.
            sample += (offset * 4f - Vector3.one) * densityWarpStrength;
        }

        float noise01 = SmoothValueNoise3D(sample, densitySeed);

        return Mathf.Lerp(minDensity, maxDensity, noise01);
    }

    public int GetVisibleCountForChunk(Vector3Int coord, AsteroidFieldData data)
    {
        if (data == null || data.count <= 0)
            return 0;

        RefreshDensitySettings();
        if (_densityByCoord.TryGetValue(coord, out var cached) &&
            cached.data == data && cached.sourceCount == data.count)
            return cached.visibleCount;

        int visible = Mathf.Clamp(Mathf.RoundToInt(data.count * GetDensityForChunk(coord)), 0, data.count);
        _densityByCoord[coord] = new DensityCache
        {
            data = data,
            sourceCount = data.count,
            visibleCount = visible
        };
        return visible;
    }

    private bool RefreshDensitySettings()
    {
        if (_densitySettingsCached && _cachedUseDensity == useDensity &&
            _cachedMinDensity == minDensity && _cachedMaxDensity == maxDensity &&
            _cachedFrequency == densityFrequency && _cachedWarpStrength == densityWarpStrength &&
            _cachedDensitySeed == densitySeed)
            return false;

        _cachedUseDensity = useDensity;
        _cachedMinDensity = minDensity;
        _cachedMaxDensity = maxDensity;
        _cachedFrequency = densityFrequency;
        _cachedWarpStrength = densityWarpStrength;
        _cachedDensitySeed = densitySeed;
        _densitySettingsCached = true;
        _densityByCoord.Clear();
        return true;
    }

    private static float SmoothValueNoise3D(Vector3 p, int seed)
    {
        int x0 = Mathf.FloorToInt(p.x);
        int y0 = Mathf.FloorToInt(p.y);
        int z0 = Mathf.FloorToInt(p.z);

        int x1 = x0 + 1;
        int y1 = y0 + 1;
        int z1 = z0 + 1;

        float tx = SmoothStep01(p.x - x0);
        float ty = SmoothStep01(p.y - y0);
        float tz = SmoothStep01(p.z - z0);

        float c000 = Hash01(x0, y0, z0, seed);
        float c100 = Hash01(x1, y0, z0, seed);
        float c010 = Hash01(x0, y1, z0, seed);
        float c110 = Hash01(x1, y1, z0, seed);

        float c001 = Hash01(x0, y0, z1, seed);
        float c101 = Hash01(x1, y0, z1, seed);
        float c011 = Hash01(x0, y1, z1, seed);
        float c111 = Hash01(x1, y1, z1, seed);

        float x00 = Mathf.Lerp(c000, c100, tx);
        float x10 = Mathf.Lerp(c010, c110, tx);
        float x01 = Mathf.Lerp(c001, c101, tx);
        float x11 = Mathf.Lerp(c011, c111, tx);

        float y0v = Mathf.Lerp(x00, x10, ty);
        float y1v = Mathf.Lerp(x01, x11, ty);

        return Mathf.Lerp(y0v, y1v, tz);
    }

    private static float SmoothStep01(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    private static float Hash01(int x, int y, int z, int seed)
    {
        unchecked
        {
            int h = seed;
            h = h * 374761393 + x * 668265263;
            h = h * 1274126177 + y * 2246822519.GetHashCode();
            h = h * 3266489917.GetHashCode() + z * 1597334677;

            h ^= h >> 13;
            h *= 1274126177;
            h ^= h >> 16;

            uint u = (uint)h;
            return u / (float)uint.MaxValue;
        }
    }

    private void OnDestroy() => ClearGrid();

    private void ClearGrid()
    {
        foreach (var data in _chunks.Values)
        {
            if (!data) continue;

            if (Application.isPlaying)
                Destroy(data);
            else
                DestroyImmediate(data);
        }

        _chunks.Clear();
        _densityByCoord.Clear();
    }

#if UNITY_EDITOR
    [ContextMenu("Capture MainGame Asteroid Warmup Profile")]
    private void CaptureWarmupProfile() => WriteStartupLayout(bake: false);

    [ContextMenu("Bake Fixed Asteroid Startup Layout")]
    private void BakeFixedStartupLayout() => WriteStartupLayout(bake: true);

    private void WriteStartupLayout(bool bake)
    {
        if (Application.isPlaying || !player ||
            !AsteroidFieldRuntimeGenerator.CanGenerate(settings))
            return;

        string filename = gameObject.scene.name +
            (bake ? "AsteroidLayout" : "AsteroidWarmup");

        string path = UnityEditor.EditorUtility.SaveFilePanelInProject(
            "Save Asteroid Startup Layout",
            filename,
            "asset",
            "Choose where to save the asteroid layout.");

        if (string.IsNullOrEmpty(path))
            return;

        var layout = ScriptableObject.CreateInstance<AsteroidStartupLayout>();
        path = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(path);
        UnityEditor.AssetDatabase.CreateAsset(layout, path);
        layout.Capture(this, Mathf.Max(1, gridWidth) | 1, Mathf.Max(1f, chunkSize), bake);

        if (bake)
        {
            UnityEditor.Undo.RecordObject(this, "Assign Asteroid Startup Layout");
            bakedStartupLayout = layout;
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
        }

        UnityEditor.EditorUtility.SetDirty(layout);
        UnityEditor.AssetDatabase.SaveAssets();
        UnityEditor.EditorGUIUtility.PingObject(layout);
    }

    [ContextMenu("Regenerate All Chunks (Editor Only)")]
    private void RegenerateAllEditorOnly() => EnsureGrid(useStartupCaches: false);
#endif
}
