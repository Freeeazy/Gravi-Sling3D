using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[DefaultExecutionOrder(100)]
public sealed class AsteroidDensityMinimap : MonoBehaviour
{
    [SerializeField] private AsteroidDensityMap densityMap;
    [SerializeField] private Camera minimapCamera;
    [Tooltip("A dedicated layer included in the minimap camera's Culling Mask.")]
    [SerializeField] private string pointLayerName = "DensityMinimap";
    [SerializeField, Range(1f, 10f)] private float radiusInChunks = 4.5f;

    private const int BatchSize = 500;
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private readonly List<Point> points = new List<Point>();
    private readonly Matrix4x4[] matrices = new Matrix4x4[BatchSize];
    private readonly Vector4[] colors = new Vector4[BatchSize];
    private MaterialPropertyBlock properties;
    private Vector3Int sampledChunk;
    private int sampledRevision;
    private float sampledRadius;
    private bool hasSample;
    private AsteroidDensityMarchingCubesMap marchingMap;
    private readonly List<AsteroidDensityMarchingCubesMap.CachedSurface> localSurfaces =
        new List<AsteroidDensityMarchingCubesMap.CachedSurface>();
    private float[] localSamples;
    private int localSampleRevision;
    private bool hasLocalSample;
    private (Vector3Int origin, int size, int discoveryRevision, bool useDensity, int seed,
        float frequency, float warp, float minimum, float maximum) localSampleKey;

    private struct Point
    {
        public Vector3 OffsetFromChunkCenter;
        public float Diameter;
        public Color Color;
    }

    private void OnEnable()
    {
        properties ??= new MaterialPropertyBlock();
        hasSample = false;
        hasLocalSample = false;
        if (densityMap != null)
            densityMap.TryGetComponent(out marchingMap);
    }

    private void LateUpdate()
    {
        if (densityMap == null || minimapCamera == null)
            return;

        bool useMarchingMap = marchingMap != null && marchingMap.isActiveAndEnabled;
        AsteroidPosManager asteroidManager = useMarchingMap ? marchingMap.AsteroidManager : densityMap.AsteroidManager;
        int layer = LayerMask.NameToLayer(pointLayerName);
        if (asteroidManager == null || asteroidManager.player == null || layer < 0)
            return;

        Vector3 playerPosition = asteroidManager.player.position;
        Vector3Int chunk = asteroidManager.WorldToChunkCoord(playerPosition);
        float size = Mathf.Max(1f, asteroidManager.chunkSize);

        // Place the player at the center of the camera's isolated render space.
        minimapCamera.orthographic = true;
        minimapCamera.orthographicSize = radiusInChunks;
        float viewDepth = minimapCamera.nearClipPlane + radiusInChunks + 1f;
        minimapCamera.farClipPlane = viewDepth + radiusInChunks + 1f;
        Transform cameraTransform = minimapCamera.transform;
        Camera mainCamera = Camera.main;
        if (mainCamera != null && mainCamera != minimapCamera)
            cameraTransform.rotation = mainCamera.transform.rotation;

        Vector3 viewCenter = cameraTransform.position + cameraTransform.forward * viewDepth;

        Vector3 playerFromChunkOrigin = (playerPosition - asteroidManager.ChunkCoordToWorldOrigin(chunk)) / size;
        if (useMarchingMap)
        {
            DrawMarchingMap(asteroidManager, chunk, playerFromChunkOrigin, viewCenter, layer);
            return;
        }

        DrawPointMap(chunk, playerFromChunkOrigin - Vector3.one * 0.5f, viewCenter, layer);
    }

    private void DrawMarchingMap(AsteroidPosManager asteroidManager, Vector3Int chunk,
        Vector3 playerFromChunkOrigin, Vector3 viewCenter, int layer)
    {
        // Keep a one-cell margin so the interpolated surface covers the sphere as the player moves.
        int extent = Mathf.CeilToInt(radiusInChunks + 1f);
        int size = extent * 2;
        var origin = chunk - Vector3Int.one * extent;
        var key = (origin, size, marchingMap.DiscoveryRevision, asteroidManager.useDensity,
            asteroidManager.densitySeed, asteroidManager.densityFrequency, asteroidManager.densityWarpStrength,
            asteroidManager.minDensity, asteroidManager.maxDensity);
        if (!hasLocalSample || key != localSampleKey)
        {
            int stride = size + 1;
            int sampleCount = stride * stride * stride;
            if (localSamples == null || localSamples.Length != sampleCount)
                localSamples = new float[sampleCount];

            marchingMap.SampleDensityGrid(origin, stride, localSamples);
            localSampleKey = key;
            hasLocalSample = true;
            localSampleRevision++;
        }

        marchingMap.RefreshSurfaceMeshes(localSurfaces, localSamples, size, localSampleRevision);
        Vector3 gridPosition = viewCenter - playerFromChunkOrigin - Vector3.one * extent;
        var clipSphere = new Vector4(viewCenter.x, viewCenter.y, viewCenter.z, radiusInChunks);
        marchingMap.DrawMinimapSurfaces(localSurfaces, minimapCamera, layer,
            Matrix4x4.Translate(gridPosition), clipSphere);
    }

    private void DrawPointMap(Vector3Int chunk, Vector3 playerOffset, Vector3 viewCenter, int layer)
    {
        Mesh mesh = densityMap.PointsMesh;
        Material material = densityMap.PointsMaterial;
        if (mesh == null || material == null || !material.enableInstancing || !SystemInfo.supportsInstancing)
            return;

        if (!hasSample || chunk != sampledChunk || sampledRevision != densityMap.DiscoveryRevision ||
            sampledRadius != radiusInChunks)
            SamplePoints(chunk);

        var renderParams = new RenderParams(material)
        {
            camera = minimapCamera,
            layer = layer,
            renderingLayerMask = 1u << 2,
            matProps = properties,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
            lightProbeUsage = LightProbeUsage.Off
        };

        float radiusSquared = radiusInChunks * radiusInChunks;
        int count = 0;
        foreach (Point point in points)
        {
            Vector3 offset = point.OffsetFromChunkCenter - playerOffset;
            if (offset.sqrMagnitude > radiusSquared)
                continue;

            matrices[count] = Matrix4x4.TRS(viewCenter + offset, Quaternion.identity,
                Vector3.one * point.Diameter);
            colors[count++] = point.Color;
            if (count == BatchSize)
            {
                DrawBatch(renderParams, mesh, count);
                count = 0;
            }
        }

        if (count > 0)
            DrawBatch(renderParams, mesh, count);
    }

    private void SamplePoints(Vector3Int chunk)
    {
        points.Clear();
        sampledChunk = chunk;
        sampledRevision = densityMap.DiscoveryRevision;
        sampledRadius = radiusInChunks;
        hasSample = true;

        // Include candidates the player's sphere can reach before crossing into another chunk.
        int extent = Mathf.FloorToInt(radiusInChunks + 0.5f);
        for (int z = -extent; z <= extent; z++)
            for (int y = -extent; y <= extent; y++)
                for (int x = -extent; x <= extent; x++)
                {
                    var offset = new Vector3Int(x, y, z);
                    if (densityMap.TrySampleDiscoveredPoint(chunk + offset, out float diameter, out Color color))
                    {
                        points.Add(new Point
                        {
                            OffsetFromChunkCenter = offset,
                            Diameter = diameter,
                            Color = color
                        });
                    }
                }
    }

    private void DrawBatch(RenderParams renderParams, Mesh mesh, int count)
    {
        properties.SetVectorArray(BaseColorId, colors);
        for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            Graphics.RenderMeshInstanced(renderParams, mesh, submesh, matrices, count);
    }

    private void OnDestroy()
    {
        foreach (var surface in localSurfaces)
        {
            if (surface != null)
                Destroy(surface.Mesh);
        }
    }
}
