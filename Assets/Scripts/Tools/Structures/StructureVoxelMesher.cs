using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GraviSling.Structures
{
    /// <summary>
    /// Greedy voxel mesher: only faces between solid and empty voxels are emitted, and coplanar neighbouring faces
    /// are merged into big quads. Keeps big voxel asteroids light (a few thousand quads instead of millions of cubes).
    /// </summary>
    public static class StructureVoxelMesher
    {
        /// <param name="solid">Returns true if voxel (x,y,z) in grid coordinates is solid. Must return false outside the grid.</param>
        /// <param name="origin">First voxel of the chunk (grid coordinates).</param>
        /// <param name="size">Chunk size in voxels per axis.</param>
        /// <param name="toLocal">Local-space position of grid corner (0,0,0).</param>
        public static Mesh BuildChunk(Func<int, int, int, bool> solid, Vector3Int origin, int size, float voxelSize, Vector3 toLocal, string name)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            BuildChunkData(solid, origin, size, voxelSize, toLocal, verts, norms, uvs, tris);
            if (verts.Count == 0) return null;
            var mesh = new Mesh();
            mesh.name = name;
            mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        public static void BuildChunkData(Func<int, int, int, bool> solid, Vector3Int origin, int size, float voxelSize, Vector3 toLocal,
                                          List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris)
        {
            var mask = new int[size * size];
            int[] x = new int[3];
            int[] q = new int[3];
            int[] o = { origin.x, origin.y, origin.z };

            for (int d = 0; d < 3; d++)
            {
                int u = (d + 1) % 3, v = (d + 2) % 3;
                q[0] = q[1] = q[2] = 0;
                q[d] = 1;

                // Slice k sits between local voxel k and k+1 along d. The chunk owns slices 0..size-1,
                // plus slice -1 only when it starts at the grid edge (otherwise the previous chunk owns it).
                int start = o[d] == 0 ? -1 : 0;
                for (x[d] = start; x[d] < size; x[d]++)
                {
                    int n = 0;
                    for (x[v] = 0; x[v] < size; x[v]++)
                        for (x[u] = 0; x[u] < size; x[u]++)
                        {
                            bool a = solid(o[0] + x[0], o[1] + x[1], o[2] + x[2]);
                            bool b = solid(o[0] + x[0] + q[0], o[1] + x[1] + q[1], o[2] + x[2] + q[2]);
                            mask[n++] = a == b ? 0 : (a ? 1 : -1);
                        }

                    n = 0;
                    for (int j = 0; j < size; j++)
                    {
                        for (int i = 0; i < size;)
                        {
                            int c = mask[n];
                            if (c == 0) { i++; n++; continue; }

                            int w = 1;
                            while (i + w < size && mask[n + w] == c) w++;

                            int h = 1;
                            bool done = false;
                            while (j + h < size && !done)
                            {
                                for (int k = 0; k < w; k++)
                                    if (mask[n + k + h * size] != c) { done = true; break; }
                                if (!done) h++;
                            }

                            // Emit quad.
                            int[] p = new int[3];
                            p[d] = x[d] + 1;
                            p[u] = i;
                            p[v] = j;
                            Vector3 basePos = new Vector3(o[0] + p[0], o[1] + p[1], o[2] + p[2]);
                            Vector3 du = Vector3.zero, dv = Vector3.zero;
                            du[u] = w;
                            dv[v] = h;
                            Vector3 nrm = Vector3.zero;
                            nrm[d] = c;

                            int bi = verts.Count;
                            verts.Add(toLocal + basePos * voxelSize);
                            verts.Add(toLocal + (basePos + du) * voxelSize);
                            verts.Add(toLocal + (basePos + du + dv) * voxelSize);
                            verts.Add(toLocal + (basePos + dv) * voxelSize);
                            norms.Add(nrm); norms.Add(nrm); norms.Add(nrm); norms.Add(nrm);
                            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(w, 0)); uvs.Add(new Vector2(w, h)); uvs.Add(new Vector2(0, h));

                            if (c > 0) { tris.Add(bi); tris.Add(bi + 1); tris.Add(bi + 2); tris.Add(bi); tris.Add(bi + 2); tris.Add(bi + 3); }
                            else { tris.Add(bi); tris.Add(bi + 2); tris.Add(bi + 1); tris.Add(bi); tris.Add(bi + 3); tris.Add(bi + 2); }

                            for (int l = 0; l < h; l++)
                                for (int k = 0; k < w; k++)
                                    mask[n + k + l * size] = 0;

                            i += w;
                            n += w;
                        }
                    }
                }
            }

        }
    }

    /// <summary>Small deterministic 3D value noise (Unity's Mathf.PerlinNoise is 2D only).</summary>
    public static class StructureNoise
    {
        public static float Value(float x, float y, float z, int seed)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y), iz = Mathf.FloorToInt(z);
            float fx = x - ix, fy = y - iy, fz = z - iz;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            fz = fz * fz * (3f - 2f * fz);

            float c000 = StructureHash.Hash01(ix, iy, iz, seed), c100 = StructureHash.Hash01(ix + 1, iy, iz, seed);
            float c010 = StructureHash.Hash01(ix, iy + 1, iz, seed), c110 = StructureHash.Hash01(ix + 1, iy + 1, iz, seed);
            float c001 = StructureHash.Hash01(ix, iy, iz + 1, seed), c101 = StructureHash.Hash01(ix + 1, iy, iz + 1, seed);
            float c011 = StructureHash.Hash01(ix, iy + 1, iz + 1, seed), c111 = StructureHash.Hash01(ix + 1, iy + 1, iz + 1, seed);

            float x00 = Mathf.Lerp(c000, c100, fx), x10 = Mathf.Lerp(c010, c110, fx);
            float x01 = Mathf.Lerp(c001, c101, fx), x11 = Mathf.Lerp(c011, c111, fx);
            return Mathf.Lerp(Mathf.Lerp(x00, x10, fy), Mathf.Lerp(x01, x11, fy), fz) * 2f - 1f; // -1..1
        }

        public static float Fbm(Vector3 p, int octaves, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += Value(p.x, p.y, p.z, seed + i * 131) * amp;
                norm += amp;
                amp *= 0.5f;
                p *= 2.03f;
            }
            return sum / norm;
        }
    }
}
