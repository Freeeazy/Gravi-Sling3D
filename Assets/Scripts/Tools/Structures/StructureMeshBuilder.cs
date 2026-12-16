using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GraviSling.Structures
{
    /// <summary>Accumulates oriented boxes into one mesh with a submesh per material slot.</summary>
    public class StructureMeshBuilder
    {
        public const int MatCount = 6;
        const float UvMetersPerTile = 4f;

        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<Vector3> norms = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<int>[] tris = new List<int>[MatCount];

        public int BoxCount { get; private set; }
        public int VertexCount { get { return verts.Count; } }

        // For each face: normal, U axis, V axis (chosen so the winding is front-facing in Unity).
        static readonly Vector3[] FaceN = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        static readonly Vector3[] FaceU = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.left, Vector3.right };
        static readonly Vector3[] FaceV = { Vector3.up, Vector3.up, Vector3.forward, Vector3.forward, Vector3.up, Vector3.up };

        public StructureMeshBuilder()
        {
            for (int i = 0; i < MatCount; i++) tris[i] = new List<int>();
        }

        public void AddBox(Vector3 center, Vector3 size, Quaternion rot, StructureMat mat)
        {
            Vector3 h = size * 0.5f;
            List<int> t = tris[Mathf.Clamp((int)mat, 0, MatCount - 1)];

            for (int f = 0; f < 6; f++)
            {
                Vector3 n = FaceN[f], u = FaceU[f], v = FaceV[f];
                float hn = Mathf.Abs(Vector3.Dot(n, h));
                float hu = Mathf.Abs(Vector3.Dot(u, h));
                float hv = Mathf.Abs(Vector3.Dot(v, h));

                Vector3 fc = n * hn;
                Vector3 du = u * hu;
                Vector3 dv = v * hv;

                int baseIndex = verts.Count;
                verts.Add(center + rot * (fc - du - dv));
                verts.Add(center + rot * (fc - du + dv));
                verts.Add(center + rot * (fc + du + dv));
                verts.Add(center + rot * (fc + du - dv));

                Vector3 wn = rot * n;
                norms.Add(wn); norms.Add(wn); norms.Add(wn); norms.Add(wn);

                float su = hu * 2f / UvMetersPerTile;
                float sv = hv * 2f / UvMetersPerTile;
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(0f, sv));
                uvs.Add(new Vector2(su, sv));
                uvs.Add(new Vector2(su, 0f));

                t.Add(baseIndex); t.Add(baseIndex + 1); t.Add(baseIndex + 2);
                t.Add(baseIndex); t.Add(baseIndex + 2); t.Add(baseIndex + 3);
            }
            BoxCount++;
        }

        /// <summary>Builds the mesh. usedMats returns which material slot each submesh uses.</summary>
        public Mesh ToMesh(string name, List<int> usedMats)
        {
            usedMats.Clear();
            if (verts.Count == 0) return null;

            var mesh = new Mesh();
            mesh.name = name;
            mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);

            for (int i = 0; i < MatCount; i++)
                if (tris[i].Count > 0) usedMats.Add(i);

            mesh.subMeshCount = usedMats.Count;
            for (int s = 0; s < usedMats.Count; s++)
                mesh.SetTriangles(tris[usedMats[s]], s, false);

            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
