using System;
using System.Collections.Generic;
using UnityEngine;

namespace GraviSling.Structures
{
    /// <summary>
    /// Bake-time optimizer for graybox output (pure C#, no scene objects).
    ///  - Colliders: greedy-merges axis-aligned boxes into fewer, bigger boxes. The merged set covers exactly the
    ///    same volume as the input (two boxes only merge when their union is itself a box).
    ///  - Render: drops every box face that is hidden by touching or overlapping geometry, then greedy-merges the
    ///    visible parts of each plane into as few quads as possible (per material).
    /// Coordinates are snapped to whole millimeters so "touching" is exact.
    /// </summary>
    public static class StructureBakeOptimizer
    {
        public const float Quantum = 0.001f; // 1 mm
        const float UvMetersPerTile = 4f;
        const int BucketSize = 4000; // 4 m, in mm

        /// <summary>Axis-aligned box in millimeters. Min is inclusive, max exclusive.</summary>
        public struct IBox
        {
            public int x0, y0, z0, x1, y1, z1;
            public int mat;

            public int Min(int a) { return a == 0 ? x0 : a == 1 ? y0 : z0; }
            public int Max(int a) { return a == 0 ? x1 : a == 1 ? y1 : z1; }
            public void SetMin(int a, int v) { if (a == 0) x0 = v; else if (a == 1) y0 = v; else z0 = v; }
            public void SetMax(int a, int v) { if (a == 0) x1 = v; else if (a == 1) y1 = v; else z1 = v; }

            public Vector3 Center { get { return new Vector3(x0 + x1, y0 + y1, z0 + z1) * (0.5f * Quantum); } }
            public Vector3 Size { get { return new Vector3(x1 - x0, y1 - y0, z1 - z0) * Quantum; } }
            public bool Empty { get { return x1 <= x0 || y1 <= y0 || z1 <= z0; } }
        }

        public static int Q(float v) { return (int)Math.Round(v / Quantum); }

        /// <summary>Converts an oriented box to a millimeter AABB if its rotation is a multiple of 90 degrees.</summary>
        public static bool TryAxisAligned(Vector3 center, Vector3 size, Quaternion rot, int mat, out IBox box)
        {
            Vector3 ex = rot * Vector3.right, ey = rot * Vector3.up, ez = rot * Vector3.forward;
            box = default(IBox);
            if (!AxisAligned(ex) || !AxisAligned(ey) || !AxisAligned(ez)) return false;
            Vector3 aabb = Abs(ex) * size.x + Abs(ey) * size.y + Abs(ez) * size.z;
            Vector3 h = aabb * 0.5f;
            box.x0 = Q(center.x - h.x); box.x1 = Q(center.x + h.x);
            box.y0 = Q(center.y - h.y); box.y1 = Q(center.y + h.y);
            box.z0 = Q(center.z - h.z); box.z1 = Q(center.z + h.z);
            box.mat = mat;
            return true;
        }

        static bool AxisAligned(Vector3 v)
        {
            v = Abs(v);
            return Mathf.Max(v.x, Mathf.Max(v.y, v.z)) > 0.9999f;
        }

        static Vector3 Abs(Vector3 v) { return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z)); }

        // =====================================================================
        // Collider merge
        // =====================================================================

        /// <summary>
        /// Merges boxes in place. Removes empty and fully-contained boxes, then repeatedly joins boxes that share an
        /// identical cross-section and touch or overlap along the remaining axis. mat is ignored.
        /// </summary>
        public static void MergeBoxes(List<IBox> boxes) { MergeBoxes(boxes, 0); }

        /// <summary>
        /// Same as MergeBoxes, then (tolerance &gt; 0, in mm) also joins touching boxes whose cross-sections differ by
        /// at most tolerance on each side. The result can stick out up to tolerance past the original boxes (e.g.
        /// two broken wall stumps of 2.1 m and 2.4 m become one 2.4 m box), never more.
        /// </summary>
        public static void MergeBoxes(List<IBox> boxes, int tolerance)
        {
            MergeExact(boxes);
            if (tolerance > 0 && boxes.Count > 1)
            {
                MergeTolerant(boxes, tolerance);
                MergeExact(boxes);
            }
        }

        static void MergeExact(List<IBox> boxes)
        {
            boxes.RemoveAll(b => b.Empty);
            RemoveContained(boxes);
            int[] order = { 1, 0, 2 }; // stack columns/walls first, then rows, then sheets
            int last = -1;
            for (int iter = 0; iter < 12 && boxes.Count != last; iter++)
            {
                last = boxes.Count;
                foreach (int a in order) MergeAlong(boxes, a);
                RemoveContained(boxes);
            }
        }

        // A merged box plus its "inner" bounds (largest member min / smallest member max on each axis), which
        // bounds how far the merged box sticks out past its members.
        struct MBox
        {
            public IBox o;
            public int i0x, i0y, i0z, i1x, i1y, i1z;
            public bool alive;

            public int IMin(int a) { return a == 0 ? i0x : a == 1 ? i0y : i0z; }
            public int IMax(int a) { return a == 0 ? i1x : a == 1 ? i1y : i1z; }
            public void SetIMin(int a, int v) { if (a == 0) i0x = v; else if (a == 1) i0y = v; else i0z = v; }
            public void SetIMax(int a, int v) { if (a == 0) i1x = v; else if (a == 1) i1y = v; else i1z = v; }
        }

        const int MergeGrid = 10000; // 10 m hash cells

        static void MergeTolerant(List<IBox> boxes, int tol)
        {
            var m = new MBox[boxes.Count];
            for (int i = 0; i < m.Length; i++)
            {
                IBox b = boxes[i];
                m[i] = new MBox { o = b, i0x = b.x0, i0y = b.y0, i0z = b.z0, i1x = b.x1, i1y = b.y1, i1z = b.z1, alive = true };
            }

            var grid = new Dictionary<long, List<int>>();
            for (int i = 0; i < m.Length; i++) Insert(grid, m[i].o, i);

            var stamp = new int[m.Length];
            int stampId = 0;
            var cand = new List<int>();
            for (int round = 0; round < 8; round++)
            {
                int merges = 0;
                for (int i = 0; i < m.Length; i++)
                {
                    if (!m[i].alive) continue;
                    bool grew = true;
                    while (grew)
                    {
                        grew = false;
                        stampId++;
                        Gather(grid, m[i].o, cand, stamp, stampId);
                        foreach (int j in cand)
                        {
                            if (j == i || !m[j].alive) continue;
                            if (!TryMerge(ref m[i], m[j], tol)) continue;
                            m[j].alive = false;
                            merges++;
                            grew = true;
                        }
                        if (grew) Insert(grid, m[i].o, i);
                    }
                }
                if (merges == 0) break;
            }

            boxes.Clear();
            for (int i = 0; i < m.Length; i++) if (m[i].alive) boxes.Add(m[i].o);
        }

        static bool TryMerge(ref MBox a, MBox b, int tol)
        {
            for (int ax = 0; ax < 3; ax++)
            {
                // Must touch or overlap along ax...
                if (b.o.Min(ax) > a.o.Max(ax) || a.o.Min(ax) > b.o.Max(ax)) return false;
            }
            for (int ax = 0; ax < 3; ax++)
            {
                // ...and on the other two axes the bounding box may only grow by tol past every member.
                bool ok = true;
                for (int k = 1; k <= 2 && ok; k++)
                {
                    int c = (ax + k) % 3;
                    int oMin = Math.Min(a.o.Min(c), b.o.Min(c)), oMax = Math.Max(a.o.Max(c), b.o.Max(c));
                    int iMin = Math.Max(a.IMin(c), b.IMin(c)), iMax = Math.Min(a.IMax(c), b.IMax(c));
                    if (iMin - oMin > tol || oMax - iMax > tol) ok = false;
                }
                if (!ok) continue;

                for (int k = 1; k <= 2; k++)
                {
                    int c = (ax + k) % 3;
                    int oMin = Math.Min(a.o.Min(c), b.o.Min(c)), oMax = Math.Max(a.o.Max(c), b.o.Max(c));
                    a.SetIMin(c, Math.Max(a.IMin(c), b.IMin(c)));
                    a.SetIMax(c, Math.Min(a.IMax(c), b.IMax(c)));
                    a.o.SetMin(c, oMin);
                    a.o.SetMax(c, oMax);
                }
                // Along the join axis the members are contiguous, so the whole range counts as covered.
                int nMin = Math.Min(a.o.Min(ax), b.o.Min(ax)), nMax = Math.Max(a.o.Max(ax), b.o.Max(ax));
                a.o.SetMin(ax, nMin); a.o.SetMax(ax, nMax);
                a.SetIMin(ax, nMin); a.SetIMax(ax, nMax);
                return true;
            }
            return false;
        }

        static long CellKey(int x, int y, int z)
        {
            return ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
        }

        static void Insert(Dictionary<long, List<int>> grid, IBox b, int i)
        {
            for (int x = FloorDiv(b.x0, MergeGrid); x <= FloorDiv(b.x1, MergeGrid); x++)
                for (int y = FloorDiv(b.y0, MergeGrid); y <= FloorDiv(b.y1, MergeGrid); y++)
                    for (int z = FloorDiv(b.z0, MergeGrid); z <= FloorDiv(b.z1, MergeGrid); z++)
                    {
                        long k = CellKey(x, y, z);
                        if (!grid.TryGetValue(k, out List<int> l)) grid[k] = l = new List<int>();
                        l.Add(i);
                    }
        }

        static void Gather(Dictionary<long, List<int>> grid, IBox b, List<int> result, int[] stamp, int id)
        {
            result.Clear();
            for (int x = FloorDiv(b.x0, MergeGrid); x <= FloorDiv(b.x1, MergeGrid); x++)
                for (int y = FloorDiv(b.y0, MergeGrid); y <= FloorDiv(b.y1, MergeGrid); y++)
                    for (int z = FloorDiv(b.z0, MergeGrid); z <= FloorDiv(b.z1, MergeGrid); z++)
                    {
                        if (!grid.TryGetValue(CellKey(x, y, z), out List<int> l)) continue;
                        foreach (int j in l)
                        {
                            if (stamp[j] == id) continue;
                            stamp[j] = id;
                            result.Add(j);
                        }
                    }
        }

        static void MergeAlong(List<IBox> boxes, int a)
        {
            if (boxes.Count < 2) return;
            int b1 = (a + 1) % 3, b2 = (a + 2) % 3;
            boxes.Sort((p, q) =>
            {
                int c = p.Min(b1).CompareTo(q.Min(b1)); if (c != 0) return c;
                c = p.Max(b1).CompareTo(q.Max(b1)); if (c != 0) return c;
                c = p.Min(b2).CompareTo(q.Min(b2)); if (c != 0) return c;
                c = p.Max(b2).CompareTo(q.Max(b2)); if (c != 0) return c;
                return p.Min(a).CompareTo(q.Min(a));
            });

            var outList = new List<IBox>(boxes.Count);
            IBox cur = boxes[0];
            for (int i = 1; i < boxes.Count; i++)
            {
                IBox n = boxes[i];
                bool sameSection = n.Min(b1) == cur.Min(b1) && n.Max(b1) == cur.Max(b1) &&
                                   n.Min(b2) == cur.Min(b2) && n.Max(b2) == cur.Max(b2);
                if (sameSection && n.Min(a) <= cur.Max(a))
                {
                    if (n.Max(a) > cur.Max(a)) cur.SetMax(a, n.Max(a));
                }
                else
                {
                    outList.Add(cur);
                    cur = n;
                }
            }
            outList.Add(cur);
            boxes.Clear();
            boxes.AddRange(outList);
        }

        /// <summary>Drops boxes that sit entirely inside another box (keeps one copy of duplicates).</summary>
        static void RemoveContained(List<IBox> boxes)
        {
            if (boxes.Count < 2) return;
            var index = new BoxIndex(boxes);
            var keep = new List<IBox>(boxes.Count);
            var cand = new List<int>();
            for (int i = 0; i < boxes.Count; i++)
            {
                IBox b = boxes[i];
                bool inside = false;
                index.Query(0, (b.x0 + b.x1) >> 1, cand);
                foreach (int j in cand)
                {
                    if (j == i) continue;
                    IBox o = boxes[j];
                    if (o.x0 <= b.x0 && o.y0 <= b.y0 && o.z0 <= b.z0 && o.x1 >= b.x1 && o.y1 >= b.y1 && o.z1 >= b.z1)
                    {
                        bool identical = o.x0 == b.x0 && o.y0 == b.y0 && o.z0 == b.z0 && o.x1 == b.x1 && o.y1 == b.y1 && o.z1 == b.z1;
                        if (!identical || j < i) { inside = true; break; }
                    }
                }
                if (!inside) keep.Add(b);
            }
            boxes.Clear();
            boxes.AddRange(keep);
        }

        /// <summary>Buckets boxes along each axis so plane/point queries only look at nearby boxes.</summary>
        sealed class BoxIndex
        {
            readonly Dictionary<int, List<int>>[] buckets = new Dictionary<int, List<int>>[3];

            public BoxIndex(List<IBox> boxes)
            {
                for (int a = 0; a < 3; a++) buckets[a] = new Dictionary<int, List<int>>();
                for (int i = 0; i < boxes.Count; i++)
                {
                    for (int a = 0; a < 3; a++)
                    {
                        int k0 = FloorDiv(boxes[i].Min(a), BucketSize), k1 = FloorDiv(boxes[i].Max(a), BucketSize);
                        for (int k = k0; k <= k1; k++)
                        {
                            if (!buckets[a].TryGetValue(k, out List<int> l)) buckets[a][k] = l = new List<int>();
                            l.Add(i);
                        }
                    }
                }
            }

            /// <summary>Every box whose extent along axis a could contain coordinate c (a superset).</summary>
            public void Query(int a, int c, List<int> result)
            {
                result.Clear();
                if (buckets[a].TryGetValue(FloorDiv(c, BucketSize), out List<int> l)) result.AddRange(l);
            }
        }

        static int FloorDiv(int v, int d) { return v >= 0 ? v / d : -((-v + d - 1) / d); }

        // =====================================================================
        // Render face culling + greedy quad merge
        // =====================================================================

        /// <summary>Output mesh data, one triangle list per material slot.</summary>
        public sealed class MeshData
        {
            public readonly List<Vector3> verts = new List<Vector3>();
            public readonly List<Vector3> norms = new List<Vector3>();
            public readonly List<Vector2> uvs = new List<Vector2>();
            public readonly List<int>[] tris;
            // Shared corners of axis-aligned quads (same position + same facing = identical vertex).
            internal readonly Dictionary<VKey, int> weld = new Dictionary<VKey, int>();

            public MeshData(int matCount)
            {
                tris = new List<int>[matCount];
                for (int i = 0; i < matCount; i++) tris[i] = new List<int>();
            }
        }

        // Same face tables as StructureMeshBuilder, so winding and orientation match exactly.
        static readonly Vector3[] FaceN = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        static readonly Vector3[] FaceU = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.left, Vector3.right };
        static readonly Vector3[] FaceV = { Vector3.up, Vector3.up, Vector3.forward, Vector3.forward, Vector3.up, Vector3.up };

        struct FaceRect { public int u0, v0, u1, v1, mat; }

        internal struct VKey : IEquatable<VKey>
        {
            public int x, y, z, face;
            public bool Equals(VKey o) { return x == o.x && y == o.y && z == o.z && face == o.face; }
            public override bool Equals(object o) { return o is VKey k && Equals(k); }
            public override int GetHashCode() { unchecked { return ((x * 73856093) ^ (y * 19349663) ^ (z * 83492791)) * 8 + face; } }
        }

        /// <summary>
        /// Hidden-face culler. Build it once from every box of the structure (all chunks), then call
        /// BuildChunk for each chunk. seeThrough[mat] = true means that material does not hide other
        /// materials (it still hides faces of see-through materials, e.g. glass touching glass).
        /// </summary>
        public sealed class FaceCuller
        {
            readonly List<IBox> occluders;
            readonly BoxIndex index;
            readonly bool[] seeThrough;
            readonly List<int> cand = new List<int>();

            public FaceCuller(List<IBox> allBoxes, bool[] seeThrough)
            {
                this.seeThrough = seeThrough;
                // Merge occluders per opacity group: fewer boxes to test, same covered volume.
                var opaque = new List<IBox>();
                var clear = new List<IBox>();
                foreach (IBox b in allBoxes) (IsSeeThrough(b.mat) ? clear : opaque).Add(b);
                MergeBoxes(opaque);
                MergeBoxes(clear);
                occluders = new List<IBox>(opaque.Count + clear.Count);
                for (int i = 0; i < opaque.Count; i++) { IBox b = opaque[i]; b.mat = 0; occluders.Add(b); }
                for (int i = 0; i < clear.Count; i++) { IBox b = clear[i]; b.mat = 1; occluders.Add(b); }
                index = new BoxIndex(occluders);
            }

            bool IsSeeThrough(int mat) { return seeThrough != null && mat >= 0 && mat < seeThrough.Length && seeThrough[mat]; }

            /// <summary>
            /// Adds the visible, merged faces of axis-aligned boxes to output. Returns how many quads were written.
            /// </summary>
            public int BuildChunk(List<IBox> boxes, MeshData output)
            {
                // Group faces by plane: (axis, side, coordinate).
                var planes = new Dictionary<long, List<FaceRect>>();
                foreach (IBox b in boxes)
                {
                    if (b.Empty) continue;
                    for (int a = 0; a < 3; a++)
                    {
                        int ua = (a + 1) % 3, va = (a + 2) % 3;
                        var r = new FaceRect { u0 = b.Min(ua), u1 = b.Max(ua), v0 = b.Min(va), v1 = b.Max(va), mat = b.mat };
                        AddFace(planes, a, +1, b.Max(a), r);
                        AddFace(planes, a, -1, b.Min(a), r);
                    }
                }

                int quads = 0;
                var keys = new List<long>(planes.Keys);
                keys.Sort(); // deterministic output
                foreach (long key in keys) quads += BuildPlane(key, planes[key], output);
                return quads;
            }

            static void AddFace(Dictionary<long, List<FaceRect>> planes, int axis, int side, int coord, FaceRect r)
            {
                long key = PlaneKey(axis, side, coord);
                if (!planes.TryGetValue(key, out List<FaceRect> l)) planes[key] = l = new List<FaceRect>();
                l.Add(r);
            }

            static long PlaneKey(int axis, int side, int coord)
            {
                return ((long)coord << 3) | (long)(axis << 1) | (side > 0 ? 1L : 0L);
            }

            int BuildPlane(long key, List<FaceRect> faces, MeshData output)
            {
                int coord = (int)(key >> 3);
                int axis = (int)((key >> 1) & 3);
                int side = (key & 1) != 0 ? 1 : -1;
                int ua = (axis + 1) % 3, va = (axis + 2) % 3;

                int bu0 = int.MaxValue, bv0 = int.MaxValue, bu1 = int.MinValue, bv1 = int.MinValue;
                foreach (FaceRect f in faces)
                {
                    bu0 = Math.Min(bu0, f.u0); bv0 = Math.Min(bv0, f.v0);
                    bu1 = Math.Max(bu1, f.u1); bv1 = Math.Max(bv1, f.v1);
                }

                // Occluders fill the space just outside this plane (side +1: [c, c+e], side -1: [c-e, c]).
                var occ = new List<FaceRect>();
                index.Query(axis, side > 0 ? coord : coord - 1, cand);
                foreach (int i in cand)
                {
                    IBox o = occluders[i];
                    bool covers = side > 0 ? (o.Min(axis) <= coord && o.Max(axis) > coord)
                                           : (o.Min(axis) < coord && o.Max(axis) >= coord);
                    if (!covers) continue;
                    int u0 = Math.Max(o.Min(ua), bu0), u1 = Math.Min(o.Max(ua), bu1);
                    int v0 = Math.Max(o.Min(va), bv0), v1 = Math.Min(o.Max(va), bv1);
                    if (u1 <= u0 || v1 <= v0) continue;
                    occ.Add(new FaceRect { u0 = u0, u1 = u1, v0 = v0, v1 = v1, mat = o.mat });
                }

                // Compress coordinates into a small grid.
                var us = new List<int>(); var vs = new List<int>();
                foreach (FaceRect f in faces) { us.Add(f.u0); us.Add(f.u1); vs.Add(f.v0); vs.Add(f.v1); }
                foreach (FaceRect f in occ) { us.Add(f.u0); us.Add(f.u1); vs.Add(f.v0); vs.Add(f.v1); }
                SortUnique(us); SortUnique(vs);
                int nu = us.Count - 1, nv = vs.Count - 1;
                if (nu <= 0 || nv <= 0) return 0;

                var cell = new int[nu * nv];
                for (int i = 0; i < cell.Length; i++) cell[i] = -1;
                foreach (FaceRect f in faces)
                {
                    int i0 = us.BinarySearch(f.u0), i1 = us.BinarySearch(f.u1);
                    int j0 = vs.BinarySearch(f.v0), j1 = vs.BinarySearch(f.v1);
                    for (int j = j0; j < j1; j++)
                        for (int i = i0; i < i1; i++)
                            if (cell[j * nu + i] < 0) cell[j * nu + i] = f.mat; // first box wins coplanar overlaps
                }
                // -1 = nothing here, -2 = hidden by solid geometry ("don't care": a quad may run through it,
                // since it faces into solid and can never be seen), >= 0 = visible face of that material.
                foreach (FaceRect o in occ)
                {
                    bool clearOnly = o.mat == 1; // see-through occluder hides only see-through faces
                    int i0 = us.BinarySearch(o.u0), i1 = us.BinarySearch(o.u1);
                    int j0 = vs.BinarySearch(o.v0), j1 = vs.BinarySearch(o.v1);
                    for (int j = j0; j < j1; j++)
                        for (int i = i0; i < i1; i++)
                        {
                            int idx = j * nu + i;
                            if (!clearOnly) cell[idx] = -2;
                            else if (cell[idx] >= 0 && IsSeeThrough(cell[idx])) cell[idx] = -1;
                        }
                }

                // Greedy rectangles per material, allowed to cover don't-care cells.
                var done = new bool[cell.Length];
                int quads = 0;
                int face = axis * 2 + (side > 0 ? 0 : 1);
                for (int j = 0; j < nv; j++)
                {
                    for (int i = 0; i < nu; i++)
                    {
                        int m = cell[j * nu + i];
                        if (m < 0 || done[j * nu + i]) continue;

                        int w = 1;
                        while (i + w < nu && Usable(cell, done, j * nu + i + w, m)) w++;
                        while (w > 1 && cell[j * nu + i + w - 1] == -2) w--; // no point ending on hidden cells

                        int h = 1, lastUseful = 1;
                        while (j + h < nv)
                        {
                            bool row = true, useful = false;
                            for (int k = 0; k < w; k++)
                            {
                                int idx = (j + h) * nu + i + k;
                                if (!Usable(cell, done, idx, m)) { row = false; break; }
                                if (cell[idx] == m) useful = true;
                            }
                            if (!row) break;
                            h++;
                            if (useful) lastUseful = h;
                        }
                        h = lastUseful;

                        for (int y = 0; y < h; y++)
                            for (int x = 0; x < w; x++)
                            {
                                int idx = (j + y) * nu + i + x;
                                if (cell[idx] == m) done[idx] = true;
                            }

                        EmitQuad(output, face, axis, coord, ua, va, us[i], us[i + w], vs[j], vs[j + h], m);
                        quads++;
                    }
                }
                return quads;
            }
        }

        static bool Usable(int[] cell, bool[] done, int idx, int m)
        {
            int c = cell[idx];
            return c == -2 || (c == m && !done[idx]);
        }

        static void SortUnique(List<int> l)
        {
            l.Sort();
            int n = 0;
            for (int i = 0; i < l.Count; i++) if (n == 0 || l[i] != l[n - 1]) l[n++] = l[i];
            l.RemoveRange(n, l.Count - n);
        }

        static void EmitQuad(MeshData o, int face, int axis, int coord, int ua, int va, int u0, int u1, int v0, int v1, int mat)
        {
            var c = new Vector3();
            var h = new Vector3();
            c[axis] = coord * Quantum;
            c[ua] = (u0 + u1) * 0.5f * Quantum; h[ua] = (u1 - u0) * 0.5f * Quantum;
            c[va] = (v0 + v1) * 0.5f * Quantum; h[va] = (v1 - v0) * 0.5f * Quantum;

            Vector3 n = FaceN[face], u = FaceU[face], v = FaceV[face];
            Vector3 du = u * Mathf.Abs(Vector3.Dot(u, h));
            Vector3 dv = v * Mathf.Abs(Vector3.Dot(v, h));
            int a = WeldedVertex(o, c - du - dv, face);
            int b = WeldedVertex(o, c - du + dv, face);
            int cc = WeldedVertex(o, c + du + dv, face);
            int d = WeldedVertex(o, c + du - dv, face);
            List<int> t = o.tris[Mathf.Clamp(mat, 0, o.tris.Length - 1)];
            t.Add(a); t.Add(b); t.Add(cc);
            t.Add(a); t.Add(cc); t.Add(d);
        }

        static int WeldedVertex(MeshData o, Vector3 p, int face)
        {
            var key = new VKey { x = Q(p.x), y = Q(p.y), z = Q(p.z), face = face };
            if (o.weld.TryGetValue(key, out int i)) return i;
            i = o.verts.Count;
            o.verts.Add(p);
            o.norms.Add(FaceN[face]);
            o.uvs.Add(new Vector2(Vector3.Dot(p, FaceU[face]), Vector3.Dot(p, FaceV[face])) / UvMetersPerTile);
            o.weld[key] = i;
            return i;
        }

        /// <summary>
        /// Adds the faces of an oriented box (used for tilted pieces). Faces smaller than minFace on both sides
        /// (e.g. the end caps of 14 cm rebar) are skipped: they are a few pixels at most.
        /// </summary>
        public static void AddOrientedBox(MeshData o, Vector3 center, Vector3 size, Quaternion rot, int mat, float minFace = 0f)
        {
            Vector3 h = size * 0.5f;
            for (int f = 0; f < 6; f++)
            {
                Vector3 n = FaceN[f], u = FaceU[f], v = FaceV[f];
                Vector3 fc = n * Mathf.Abs(Vector3.Dot(n, h));
                Vector3 du = u * Mathf.Abs(Vector3.Dot(u, h));
                Vector3 dv = v * Mathf.Abs(Vector3.Dot(v, h));
                if (du.magnitude * 2f < minFace && dv.magnitude * 2f < minFace) continue;
                AddQuad(o,
                    center + rot * (fc - du - dv), center + rot * (fc - du + dv),
                    center + rot * (fc + du + dv), center + rot * (fc + du - dv),
                    rot * n, rot * u, rot * v, mat);
            }
        }

        static void AddQuad(MeshData o, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 u, Vector3 v, int mat)
        {
            int baseIndex = o.verts.Count;
            o.verts.Add(a); o.verts.Add(b); o.verts.Add(c); o.verts.Add(d);
            o.norms.Add(n); o.norms.Add(n); o.norms.Add(n); o.norms.Add(n);
            // World-planar UVs: tiles stay continuous across merged quads.
            o.uvs.Add(new Vector2(Vector3.Dot(a, u), Vector3.Dot(a, v)) / UvMetersPerTile);
            o.uvs.Add(new Vector2(Vector3.Dot(b, u), Vector3.Dot(b, v)) / UvMetersPerTile);
            o.uvs.Add(new Vector2(Vector3.Dot(c, u), Vector3.Dot(c, v)) / UvMetersPerTile);
            o.uvs.Add(new Vector2(Vector3.Dot(d, u), Vector3.Dot(d, v)) / UvMetersPerTile);
            List<int> t = o.tris[Mathf.Clamp(mat, 0, o.tris.Length - 1)];
            t.Add(baseIndex); t.Add(baseIndex + 1); t.Add(baseIndex + 2);
            t.Add(baseIndex); t.Add(baseIndex + 2); t.Add(baseIndex + 3);
        }
    }
}
