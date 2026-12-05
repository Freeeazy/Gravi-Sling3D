using UnityEditor;
using UnityEngine;

public sealed class UVSphereGenerator : EditorWindow
{
    [SerializeField] private int longitudeSegments = 8;
    [SerializeField] private int latitudeSegments = 4;

    [MenuItem("Tools/Gravi-Sling/UV Sphere Generator")]
    private static void Open()
    {
        GetWindow<UVSphereGenerator>("UV Sphere Generator");
    }

    private void OnGUI()
    {
        longitudeSegments = EditorGUILayout.IntSlider("Longitude Segments", longitudeSegments, 3, 64);
        latitudeSegments = EditorGUILayout.IntSlider("Latitude Segments", latitudeSegments, 2, 32);

        int triangleCount = 2 * longitudeSegments * (latitudeSegments - 1);
        EditorGUILayout.LabelField($"Triangles: {triangleCount}  |  Diameter: 1 unit");

        if (!GUILayout.Button("Save Mesh Asset"))
            return;

        string meshName = $"UVSphere_{longitudeSegments}x{latitudeSegments}";
        string path = EditorUtility.SaveFilePanelInProject(
            "Save UV Sphere", meshName, "asset", "Choose where to save the generated mesh.");
        if (string.IsNullOrEmpty(path))
            return;

        // Always create a new asset so any meshes already assigned in scenes keep their references.
        path = AssetDatabase.GenerateUniqueAssetPath(path);
        Mesh mesh = GenerateMesh(longitudeSegments, latitudeSegments);
        mesh.name = System.IO.Path.GetFileNameWithoutExtension(path);
        AssetDatabase.CreateAsset(mesh, path);
        Selection.activeObject = mesh;
        EditorGUIUtility.PingObject(mesh);
    }

    private static Mesh GenerateMesh(int longitude, int latitude)
    {
        int ringStride = longitude + 1;
        int ringCount = latitude - 1;
        int topPoleStart = ringCount * ringStride;
        int bottomPoleStart = topPoleStart + longitude;
        int vertexCount = bottomPoleStart + longitude;
        var normals = new Vector3[vertexCount];
        var positions = new Vector3[vertexCount];
        var uvs = new Vector2[vertexCount];
        var triangles = new int[6 * longitude * ringCount];

        for (int ring = 0; ring < ringCount; ring++)
        {
            float v = 1f - (ring + 1f) / latitude;
            float polarAngle = Mathf.PI * (1f - v);
            float height = Mathf.Cos(polarAngle);
            float ringRadius = Mathf.Sin(polarAngle);

            for (int segment = 0; segment <= longitude; segment++)
            {
                int index = ring * ringStride + segment;
                float u = (float)segment / longitude;
                float azimuth = segment == longitude ? 0f : u * 2f * Mathf.PI;
                normals[index] = new Vector3(
                    ringRadius * Mathf.Cos(azimuth), height, ringRadius * Mathf.Sin(azimuth));
                uvs[index] = new Vector2(u, v);
            }
        }

        int triangleIndex = 0;
        int lastRingStart = (ringCount - 1) * ringStride;
        for (int segment = 0; segment < longitude; segment++)
        {
            // Give each cap triangle its own pole UV, centered over the matching wedge.
            float u = (segment + 0.5f) / longitude;
            normals[topPoleStart + segment] = Vector3.up;
            normals[bottomPoleStart + segment] = Vector3.down;
            uvs[topPoleStart + segment] = new Vector2(u, 1f);
            uvs[bottomPoleStart + segment] = new Vector2(u, 0f);

            triangles[triangleIndex++] = topPoleStart + segment;
            triangles[triangleIndex++] = segment + 1;
            triangles[triangleIndex++] = segment;

            triangles[triangleIndex++] = lastRingStart + segment;
            triangles[triangleIndex++] = lastRingStart + segment + 1;
            triangles[triangleIndex++] = bottomPoleStart + segment;
        }

        for (int ring = 0; ring < ringCount - 1; ring++)
        {
            for (int segment = 0; segment < longitude; segment++)
            {
                int upper = ring * ringStride + segment;
                int lower = upper + ringStride;
                triangles[triangleIndex++] = upper;
                triangles[triangleIndex++] = upper + 1;
                triangles[triangleIndex++] = lower;
                triangles[triangleIndex++] = upper + 1;
                triangles[triangleIndex++] = lower + 1;
                triangles[triangleIndex++] = lower;
            }
        }

        for (int i = 0; i < vertexCount; i++)
            positions[i] = normals[i] * 0.5f;

        var mesh = new Mesh
        {
            vertices = positions,
            normals = normals,
            uv = uvs,
            triangles = triangles
        };
        mesh.RecalculateBounds();
        return mesh;
    }
}
