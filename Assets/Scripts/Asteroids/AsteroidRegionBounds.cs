using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(AsteroidDensityMap))]
public sealed class AsteroidRegionBounds : MonoBehaviour
{
    [Tooltip("Center of the region in world chunk coordinates. (0, 0, 0) centers it at the world origin.")]
    [SerializeField] private Vector3Int originChunk = Vector3Int.zero;
    [Tooltip("Region size in density-map chunks along each world axis.")]
    [SerializeField] private Vector3Int sizeInChunks = new Vector3Int(64, 64, 64);
    [SerializeField] private Color wireColor = new Color(0.3f, 0.8f, 1f, 1f);
    [Tooltip("Extend the map's zoom-out range so Home can frame the whole region.")]
    [SerializeField] private bool includeInMapFraming = true;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private Mesh wireMesh;
    private MaterialPropertyBlock wireProperties;
    private Bounds mapBounds;

    internal bool IncludeInMapFraming => includeInMapFraming;

    internal float Project(AsteroidPosManager asteroidManager, Vector3 playerPosition)
    {
        float chunkSize = Mathf.Max(1f, asteroidManager.chunkSize);
        Vector3 center = (asteroidManager.ChunkCoordToWorldOrigin(originChunk) - playerPosition) / chunkSize;
        var size = new Vector3(
            Mathf.Max(1, sizeInChunks.x),
            Mathf.Max(1, sizeInChunks.y),
            Mathf.Max(1, sizeInChunks.z));
        mapBounds = new Bounds(center, size);

        var absoluteCenter = new Vector3(Mathf.Abs(center.x), Mathf.Abs(center.y), Mathf.Abs(center.z));
        return (absoluteCenter + mapBounds.extents).magnitude;
    }

    internal void Draw(RenderParams renderParams, Matrix4x4 mapToWorld)
    {
        if (wireMesh == null)
        {
            wireMesh = new Mesh { name = "Asteroid Region Wireframe" };
            wireMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, 0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, 0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f)
            };
            wireMesh.SetIndices(new[]
            {
                0, 1, 1, 2, 2, 3, 3, 0,
                4, 5, 5, 6, 6, 7, 7, 4,
                0, 4, 1, 5, 2, 6, 3, 7
            }, MeshTopology.Lines, 0);
            wireProperties = new MaterialPropertyBlock();
        }

        wireProperties.SetColor(BaseColorId, wireColor);
        renderParams.matProps = wireProperties;
        Matrix4x4 matrix = mapToWorld * Matrix4x4.TRS(mapBounds.center, Quaternion.identity, mapBounds.size);
        Graphics.RenderMesh(renderParams, wireMesh, 0, matrix);
    }

    private void OnDestroy()
    {
        if (wireMesh != null)
            Destroy(wireMesh);
    }
}
