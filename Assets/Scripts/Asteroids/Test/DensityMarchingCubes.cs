using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

internal static class DensityMarchingCubes
{
    private static readonly Vector3Int[] Corners =
    {
        new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(1, 1, 0),
        new(0, 0, 1), new(1, 0, 1), new(0, 1, 1), new(1, 1, 1)
    };

    private static readonly (int A, int B)[] Edges =
    {
        (0, 1), (1, 3), (3, 2), (2, 0), (4, 5), (5, 7), (7, 6), (6, 4),
        (0, 4), (1, 5), (3, 7), (2, 6)
    };

    // Each row lists the four corners followed by the four connecting edges in cyclic order.
    private static readonly int[,] Faces =
    {
        { 0, 1, 3, 2, 0, 1, 2, 3 }, { 4, 5, 7, 6, 4, 5, 6, 7 },
        { 0, 1, 5, 4, 0, 9, 4, 8 }, { 2, 3, 7, 6, 2, 10, 6, 11 },
        { 0, 2, 6, 4, 3, 11, 7, 8 }, { 1, 3, 7, 5, 1, 10, 5, 9 }
    };

    internal static void Build(Mesh mesh, float[] samples, int size, float threshold)
    {
        int stride = size + 1;
        int Index(Vector3Int p) => p.x + stride * (p.y + stride * p.z);

        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        var vertexByEdge = new Dictionary<(int, int), int>();
        var values = new float[8];
        var sampleIndices = new int[8];
        var vertexIndices = new int[12];
        var neighbors = new int[12, 2];
        var degrees = new int[12];
        var crossings = new int[4];
        var loop = new int[12];

        void Connect(int a, int b)
        {
            neighbors[a, degrees[a]++] = b;
            neighbors[b, degrees[b]++] = a;
        }

        for (int z = 0; z < size; z++)
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var cell = new Vector3Int(x, y, z);
            int inside = 0;
            bool known = true;
            for (int corner = 0; corner < Corners.Length; corner++)
            {
                int index = Index(cell + Corners[corner]);
                float value = samples[index];
                if (float.IsNaN(value))
                {
                    known = false;
                    break;
                }

                values[corner] = value;
                sampleIndices[corner] = index;
                if (value > threshold)
                    inside++;
            }

            if (!known || inside == 0 || inside == Corners.Length)
                continue;

            System.Array.Clear(degrees, 0, degrees.Length);
            for (int edge = 0; edge < Edges.Length; edge++)
            {
                var (a, b) = Edges[edge];
                vertexIndices[edge] = -1;
                if ((values[a] > threshold) == (values[b] > threshold))
                    continue;

                int first = sampleIndices[a];
                int second = sampleIndices[b];
                var key = (Mathf.Min(first, second), Mathf.Max(first, second));
                if (!vertexByEdge.TryGetValue(key, out int vertex))
                {
                    float t = (threshold - values[a]) / (values[b] - values[a]);
                    vertex = vertices.Count;
                    vertices.Add((Vector3)cell + Vector3.one * 0.5f +
                        Vector3.Lerp(Corners[a], Corners[b], t));
                    vertexByEdge.Add(key, vertex);
                }
                vertexIndices[edge] = vertex;
            }

            for (int face = 0; face < Faces.GetLength(0); face++)
            {
                int count = 0;
                for (int side = 0; side < 4; side++)
                {
                    int edge = Faces[face, side + 4];
                    if (vertexIndices[edge] >= 0)
                        crossings[count++] = edge;
                }

                if (count == 2)
                    Connect(crossings[0], crossings[1]);
                else if (count == 4)
                {
                    // Use only shared face samples so adjacent cubes pick the same diagonal.
                    float center = (values[Faces[face, 0]] + values[Faces[face, 1]] +
                        values[Faces[face, 2]] + values[Faces[face, 3]]) * 0.25f;
                    if ((center > threshold) == (values[Faces[face, 0]] > threshold))
                    {
                        Connect(crossings[0], crossings[1]);
                        Connect(crossings[2], crossings[3]);
                    }
                    else
                    {
                        Connect(crossings[0], crossings[3]);
                        Connect(crossings[1], crossings[2]);
                    }
                }
            }

            for (int start = 0; start < Edges.Length; start++)
            {
                if (degrees[start] == 0)
                    continue;

                int count = 0;
                int previous = -1;
                int edge = start;
                do
                {
                    loop[count++] = vertexIndices[edge];
                    int next = neighbors[edge, 0] == previous ? neighbors[edge, 1] : neighbors[edge, 0];
                    degrees[edge] = 0;
                    previous = edge;
                    edge = next;
                } while (edge != start);

                for (int i = 1; i < count - 1; i++)
                {
                    int a = loop[0], b = loop[i], c = loop[i + 1];
                    Vector3 normal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                    if (normal.sqrMagnitude < 1e-12f)
                        continue;

                    Vector3 p = (vertices[a] + vertices[b] + vertices[c]) / 3f -
                        (Vector3)cell - Vector3.one * 0.5f;
                    if (Vector3.Dot(normal, Gradient(values, p)) > 0f)
                        (b, c) = (c, b);
                    triangles.Add(a);
                    triangles.Add(b);
                    triangles.Add(c);
                }
            }
        }

        mesh.Clear();
        mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
    }

    private static Vector3 Gradient(float[] d, Vector3 p)
    {
        float dx = Mathf.Lerp(Mathf.Lerp(d[1] - d[0], d[3] - d[2], p.y),
            Mathf.Lerp(d[5] - d[4], d[7] - d[6], p.y), p.z);
        float dy = Mathf.Lerp(Mathf.Lerp(d[2] - d[0], d[3] - d[1], p.x),
            Mathf.Lerp(d[6] - d[4], d[7] - d[5], p.x), p.z);
        float dz = Mathf.Lerp(Mathf.Lerp(d[4] - d[0], d[5] - d[1], p.x),
            Mathf.Lerp(d[6] - d[2], d[7] - d[3], p.x), p.y);
        return new Vector3(dx, dy, dz);
    }
}
