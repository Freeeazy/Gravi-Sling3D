using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public sealed class AsteroidStartupLayout : ScriptableObject
{
    // Increment if placement, seed hashing, or the baked index format changes.
    private const int LayoutVersion = 1;

    [SerializeField] private int version;
    [SerializeField] private Vector3Int center;
    [SerializeField] private int gridWidth;
    [SerializeField] private float chunkSize;
    [SerializeField] private int fixedSeed;
    [SerializeField, HideInInspector] private string settingsJson;
    [SerializeField] private AsteroidFieldData[] bakedChunks;

    internal AsteroidFieldData GetBakedChunk(int index) => bakedChunks[index];

    internal bool MatchesBake(
        Vector3Int actualCenter, int width, float size, int seed, string json)
    {
        return version == LayoutVersion && center == actualCenter &&
            gridWidth == width && chunkSize == size &&
            fixedSeed == seed && settingsJson == json &&
            bakedChunks != null && bakedChunks.Length == width * width * width;
    }

    internal Warmup BeginWarmup(int worldSeed)
    {
        if (version != LayoutVersion || string.IsNullOrEmpty(settingsJson))
            return null;

        var settings =
            JsonUtility.FromJson<AsteroidFieldRuntimeGenerator.Settings>(settingsJson);

        if (!AsteroidFieldRuntimeGenerator.CanGenerate(settings))
            return null;

        int seed = WorldSeed.Derive(worldSeed, WorldSeed.AsteroidPositions);
        return new Warmup(center, gridWidth, chunkSize, seed, settingsJson, settings);
    }

    internal static IEnumerable<Vector3Int> GetCoords(Vector3Int center, int width)
    {
        int half = width / 2;
        for (int dz = -half; dz <= half; dz++)
            for (int dy = -half; dy <= half; dy++)
                for (int dx = -half; dx <= half; dx++)
                    yield return new Vector3Int(
                        center.x + dx, center.y + dy, center.z + dz);
    }

    internal sealed class Warmup
    {
        private readonly int width;
        private readonly float size;
        private readonly int seed;
        private readonly string settingsJson;

        private readonly ConcurrentDictionary<Vector3Int, AsteroidFieldRuntimeGenerator.ChunkBuffers>
            chunks = new ConcurrentDictionary<Vector3Int, AsteroidFieldRuntimeGenerator.ChunkBuffers>();

        private readonly Task worker;
        private volatile bool stopped;

        internal Warmup(
            Vector3Int center, int width, float size, int seed, string json,
            AsteroidFieldRuntimeGenerator.Settings settings)
        {
            this.width = width;
            this.size = size;
            this.seed = seed;
            settingsJson = json;

            worker = Task.Run(async () =>
            {
                if (stopped) return;

                // Generate the spawn chunk first, then pace the rest.
                Build(center, settings);

                foreach (Vector3Int coord in GetCoords(center, width))
                {
                    if (coord == center) continue;
                    if (stopped) return;

                    await Task.Delay(100).ConfigureAwait(false);

                    if (stopped) return;
                    Build(coord, settings);
                }
            });
        }

        internal bool Matches(int width, float size, int seed, string json)
        {
            return this.width == width && this.size == size &&
                this.seed == seed && settingsJson == json;
        }

        internal bool TryGetChunk(
            Vector3Int coord,
            out AsteroidFieldRuntimeGenerator.ChunkBuffers buffers)
        {
            return chunks.TryGetValue(coord, out buffers);
        }

        internal void Stop()
        {
            stopped = true;
            if (worker.IsFaulted)
                Debug.LogException(worker.Exception);
        }

        private void Build(
            Vector3Int coord, AsteroidFieldRuntimeGenerator.Settings settings)
        {
            var buffers = AsteroidFieldRuntimeGenerator.GenerateBuffers(
                settings,
                Vector3.zero,
                size,
                AsteroidPosManager.HashSeed(seed, coord),
                localSpace: true);

            if (!stopped)
                chunks.TryAdd(coord, buffers);
        }
    }

#if UNITY_EDITOR
    internal void Capture(AsteroidPosManager manager, int width, float size, bool bake)
    {
        version = LayoutVersion;
        center = manager.WorldToChunkCoord(manager.player.position);
        gridWidth = width;
        chunkSize = size;
        fixedSeed = manager.globalSeed;
        settingsJson = JsonUtility.ToJson(manager.settings);

        if (!bake) return;

        bakedChunks = new AsteroidFieldData[width * width * width];
        int index = 0;

        foreach (Vector3Int coord in GetCoords(center, width))
        {
            var data = AsteroidFieldRuntimeGenerator.GenerateChunk(
                manager.settings,
                Vector3.zero,
                size,
                AsteroidPosManager.HashSeed(fixedSeed, coord),
                localSpace: true);

            data.name = $"Chunk {coord.x}, {coord.y}, {coord.z}";
            UnityEditor.AssetDatabase.AddObjectToAsset(data, this);
            bakedChunks[index++] = data;
        }
    }
#endif
}