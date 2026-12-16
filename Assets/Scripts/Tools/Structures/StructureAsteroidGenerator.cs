using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace GraviSling.Structures
{
    /// <summary>
    /// Large voxel asteroid you can fly through ("Swiss cheese").
    ///  1. Lumpy noise body on a voxel grid (local units, same scale as the existing voxel asteroids).
    ///  2. Winding worm caves from two noise fields, surface craters, and big through-holes from damage volumes
    ///     (child StructureDamageVolume components + seeded random tunnels/hollows; tunnels are guaranteed clear).
    ///  3. Tiny floating islands are removed, then each chunk is greedy-meshed with a MeshCollider.
    ///  4. A few floating voxel rocks drift around the outside.
    /// Material: defaults to the project's asteroid shader material (object-space pixel gradient), so it matches the field.
    /// Generated objects are not saved into the scene unless persistGenerated is on; use Bake To Prefab for the game.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class StructureAsteroidGenerator : MonoBehaviour, ICarveHost
    {
        public const string GeneratedRootName = "_Generated";
        const int ChunkSize = 32;

        [Header("Body")]
        public int seed = 777;
        [Tooltip("Voxel size in LOCAL units. The existing L asteroids are about 0.5. Scale the object (or the POI scale config) for world size.")]
        [Min(0.05f)] public float voxelSize = 0.5f;
        [Tooltip("Radius of the body in voxels.")]
        [Range(8, 96)] public int radiusVoxels = 40;
        [Tooltip("Stretch per axis (potato shape).")]
        public Vector3 elongation = new Vector3(1.15f, 0.8f, 1f);
        [Tooltip("How lumpy the surface is.")]
        [Range(0f, 1f)] public float lumpiness = 0.35f;
        [Range(0.5f, 6f)] public float lumpScale = 2f;

        [Header("Swiss cheese")]
        [Tooltip("Winding worm caves inside the body (not guaranteed to be ship-sized everywhere).")]
        [Range(0f, 1f)] public float caves = 0.45f;
        [Range(0.5f, 8f)] public float caveScale = 2.5f;
        [Tooltip("Surface craters / pits.")]
        [Min(0)] public int craters = 10;
        public Vector2 craterRadius = new Vector2(0.12f, 0.3f);

        [Header("Damage volumes (world units)")]
        public bool useChildVolumes = true;
        [Min(0)] public int randomTunnels = 2;
        public Vector2 randomTunnelRadius = new Vector2(22f, 34f);
        [Min(0)] public int randomHollows = 3;
        public Vector2 randomHollowRadius = new Vector2(30f, 60f);
        [Tooltip("Tunnels always clear at least this radius (world units) around their axis.")]
        [Min(0f)] public float tunnelClearRadius = 8f;

        [Header("Cleanup and debris")]
        [Tooltip("Solid islands smaller than this (in voxels) are removed so nothing tiny floats inside the holes.")]
        [Min(0)] public int minIslandVoxels = 40;
        [Min(0)] public int floatingRocks = 40;
        public Vector2Int floatingRockSize = new Vector2Int(1, 4);

        [Header("Output")]
        [Tooltip("Empty = the project's BlueRock asteroid shader material (editor only).")]
        public Material material;
        public bool meshColliders = true;
        public bool persistGenerated = false;
        public bool autoRebuildInEditor = true;
        [Min(0.1f)] public float validationShipRadius = 5f;

        [Header("Bake")]
        public string bakeFolder = "Assets/Prefabs/CustomStructures";
        public string bakeName = "";

        [NonSerialized] public string lastStats = "";

        int dx, dy, dz;
        bool[] solid;
        readonly List<Mesh> generatedMeshes = new List<Mesh>();
        public const string DefaultMaterialGuid = "d2b02721be384d243a1e3a0def1521df"; // M_L_BlueRockShader_Lit

        public string ResolveBakeName()
        {
            string n = string.IsNullOrWhiteSpace(bakeName) ? name + "_s" + seed : bakeName.Trim();
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n;
        }

        // ------------------------------------------------------------------ lifecycle

        void OnEnable()
        {
            if (persistGenerated && FindGeneratedRoot() != null) return;
            if (Application.isPlaying) Generate();
#if UNITY_EDITOR
            else RequestEditorRebuild(true);
#endif
        }

        void OnDisable()
        {
            if (!persistGenerated) ReleaseMeshes();
        }

#if UNITY_EDITOR
        [NonSerialized] double rebuildAt = -1;

        void OnValidate() { RequestEditorRebuild(false); }

        public void RequestEditorRebuild(bool force = false)
        {
            if (Application.isPlaying) return;
            if (!force && !autoRebuildInEditor) return;
            rebuildAt = EditorApplication.timeSinceStartup + 0.25;
            EditorApplication.update -= EditorTick;
            EditorApplication.update += EditorTick;
        }

        void EditorTick()
        {
            if (this == null) { EditorApplication.update -= EditorTick; return; }
            if (rebuildAt < 0 || EditorApplication.timeSinceStartup < rebuildAt) return;
            rebuildAt = -1;
            EditorApplication.update -= EditorTick;
            if (!isActiveAndEnabled || Application.isPlaying) return;
            Generate();
        }
#else
        public void RequestEditorRebuild(bool force = false) { }
#endif

        public Transform FindGeneratedRoot()
        {
            for (int i = 0; i < transform.childCount; i++)
                if (transform.GetChild(i).name == GeneratedRootName) return transform.GetChild(i);
            return null;
        }

        public void Clear()
        {
            ReleaseMeshes();
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (c.name == GeneratedRootName) DestroyImmediate(c.gameObject);
            }
        }

        void ReleaseMeshes()
        {
            foreach (Mesh m in generatedMeshes)
            {
#if UNITY_EDITOR
                if (m != null && AssetDatabase.Contains(m)) continue;
#endif
                if (m != null) DestroyImmediate(m);
            }
            generatedMeshes.Clear();
        }

        // ------------------------------------------------------------------ volumes

        float Scale { get { return Mathf.Max(0.0001f, transform.lossyScale.x); } }

        public void CollectCarveVolumes(List<CarveVolume> output)
        {
            output.Clear();
            if (useChildVolumes)
                foreach (StructureDamageVolume v in GetComponentsInChildren<StructureDamageVolume>(false))
                    if (v.isActiveAndEnabled) output.Add(v.ToCarveVolume(transform));
            GetRandomCarveVolumes(output);
        }

        /// <summary>Seeded random tunnels and hollows, in local space (appended).</summary>
        public void GetRandomCarveVolumes(List<CarveVolume> output)
        {
            var rng = new System.Random(seed * 13 + 5);
            float r = radiusVoxels * voxelSize;
            Vector3 ext = Vector3.Scale(elongation, Vector3.one * r);
            float L = ext.magnitude * 2.5f;

            for (int i = 0; i < randomTunnels; i++)
            {
                Vector3 p = new Vector3(Rf(rng, -0.35f, 0.35f) * ext.x, Rf(rng, -0.35f, 0.35f) * ext.y, Rf(rng, -0.35f, 0.35f) * ext.z);
                Vector3 dir = new Vector3(Rf(rng, -1f, 1f), Rf(rng, -0.5f, 0.5f), Rf(rng, -1f, 1f)).normalized;
                if (dir == Vector3.zero) dir = Vector3.forward;
                CarveVolume v = new CarveVolume();
                v.shape = CarveShape.Tunnel;
                v.a = p - dir * L;
                v.b = p + dir * L;
                v.radius = Rf(rng, randomTunnelRadius.x, randomTunnelRadius.y) / Scale;
                v.jaggedness = 0.2f;
                v.guaranteeClearance = true;
                output.Add(v);
            }

            for (int i = 0; i < randomHollows; i++)
            {
                Vector3 p = new Vector3(Rf(rng, -0.6f, 0.6f) * ext.x, Rf(rng, -0.6f, 0.6f) * ext.y, Rf(rng, -0.6f, 0.6f) * ext.z);
                CarveVolume v = new CarveVolume();
                v.shape = CarveShape.Sphere;
                v.a = p;
                v.b = p;
                v.radius = Rf(rng, randomHollowRadius.x, randomHollowRadius.y) / Scale;
                v.jaggedness = 0.25f;
                v.guaranteeClearance = false;
                output.Add(v);
            }
        }

        static float Rf(System.Random r, float a, float b) { return a + (float)r.NextDouble() * (b - a); }

        // ------------------------------------------------------------------ generation

        bool Solid(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= dx || y >= dy || z >= dz) return false;
            return solid[(y * dz + z) * dx + x];
        }

        Vector3 GridOrigin { get { return new Vector3(-dx * 0.5f, -dy * 0.5f, -dz * 0.5f) * voxelSize; } }

        Vector3 VoxelCenter(int x, int y, int z)
        {
            return GridOrigin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * voxelSize;
        }

        public void Generate()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Clear();

            Vector3 e = new Vector3(Mathf.Max(0.2f, elongation.x), Mathf.Max(0.2f, elongation.y), Mathf.Max(0.2f, elongation.z));
            float R = radiusVoxels;
            float margin = 1f + lumpiness + 0.1f;
            dx = Mathf.CeilToInt(R * e.x * 2f * margin) + 2;
            dy = Mathf.CeilToInt(R * e.y * 2f * margin) + 2;
            dz = Mathf.CeilToInt(R * e.z * 2f * margin) + 2;
            solid = new bool[dx * dy * dz];

            // Craters (in voxel units, relative to the center).
            var rng = new System.Random(seed);
            var craterC = new Vector3[craters];
            var craterR = new float[craters];
            for (int i = 0; i < craters; i++)
            {
                Vector3 dir = new Vector3(Rf(rng, -1f, 1f), Rf(rng, -1f, 1f), Rf(rng, -1f, 1f)).normalized;
                craterC[i] = Vector3.Scale(dir, e) * R * Rf(rng, 0.95f, 1.15f);
                craterR[i] = R * Rf(rng, craterRadius.x, craterRadius.y);
            }

            var volumes = new List<CarveVolume>();
            CollectCarveVolumes(volumes);
            float clearLocal = tunnelClearRadius / Scale;
            float halfDiag = voxelSize * 0.87f;
            float caveWidth = Mathf.Lerp(0f, 0.22f, caves);
            int count = 0;

            for (int y = 0; y < dy; y++)
                for (int z = 0; z < dz; z++)
                    for (int x = 0; x < dx; x++)
                    {
                        Vector3 pv = new Vector3(x + 0.5f - dx * 0.5f, y + 0.5f - dy * 0.5f, z + 0.5f - dz * 0.5f); // voxel units
                        Vector3 q = new Vector3(pv.x / e.x, pv.y / e.y, pv.z / e.z);
                        float r01 = q.magnitude / R;
                        if (r01 > margin + 0.05f) continue;

                        float n = StructureNoise.Fbm(pv * (lumpScale / R), 3, seed);
                        float d = 1f - r01 + lumpiness * n;
                        if (d <= 0f) continue;

                        // Worm caves: where two independent noise fields are both near zero you get tubes.
                        if (caveWidth > 0f && r01 < 0.92f)
                        {
                            Vector3 cp = pv * (caveScale / R);
                            float c1 = StructureNoise.Fbm(cp, 2, seed + 991);
                            float c2 = StructureNoise.Fbm(cp + new Vector3(31.7f, 17.3f, 5.1f), 2, seed + 1777);
                            if (Mathf.Abs(c1) < caveWidth && Mathf.Abs(c2) < caveWidth) continue;
                        }

                        bool carved = false;
                        for (int i = 0; i < craters && !carved; i++)
                            if ((pv - craterC[i]).sqrMagnitude < craterR[i] * craterR[i]) carved = true;
                        if (carved) continue;

                        Vector3 local = VoxelCenter(x, y, z);
                        for (int v = 0; v < volumes.Count && !carved; v++)
                        {
                            CarveVolume vol = volumes[v];
                            float dist = vol.DistanceToAxis(local, out bool within);
                            if (!within) continue;
                            if (vol.guaranteeClearance && dist <= clearLocal + halfDiag) { carved = true; break; }
                            float j = StructureHash.Hash01(x, y, z, seed + 7919 * (v + 1)) * 2f - 1f;
                            if (dist <= vol.radius * (1f + vol.jaggedness * j)) carved = true;
                        }
                        if (carved) continue;

                        solid[(y * dz + z) * dx + x] = true;
                        count++;
                    }

            int removed = RemoveSmallIslands();
            BuildOutput(volumes, out int chunks, out int verts, out int rocks);

            sw.Stop();
            lastStats = string.Format("{0}x{1}x{2} voxels, {3:N0} solid ({4:N0} island voxels removed), {5} chunks, {6:N0} verts, {7} floating rocks, {8} ms",
                dx, dy, dz, count - removed, removed, chunks, verts, rocks, sw.ElapsedMilliseconds);
        }

        int RemoveSmallIslands()
        {
            if (minIslandVoxels <= 0) return 0;
            var label = new int[solid.Length];
            var queue = new Queue<int>();
            var members = new List<int>();
            int removed = 0, next = 1;

            for (int start = 0; start < solid.Length; start++)
            {
                if (!solid[start] || label[start] != 0) continue;
                members.Clear();
                queue.Enqueue(start);
                label[start] = next;
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue();
                    members.Add(i);
                    int x = i % dx, z = (i / dx) % dz, y = i / (dx * dz);
                    TryVisit(x + 1, y, z, next, label, queue);
                    TryVisit(x - 1, y, z, next, label, queue);
                    TryVisit(x, y + 1, z, next, label, queue);
                    TryVisit(x, y - 1, z, next, label, queue);
                    TryVisit(x, y, z + 1, next, label, queue);
                    TryVisit(x, y, z - 1, next, label, queue);
                }
                if (members.Count < minIslandVoxels)
                {
                    foreach (int i in members) solid[i] = false;
                    removed += members.Count;
                }
                next++;
            }
            return removed;
        }

        void TryVisit(int x, int y, int z, int id, int[] label, Queue<int> queue)
        {
            if (x < 0 || y < 0 || z < 0 || x >= dx || y >= dy || z >= dz) return;
            int i = (y * dz + z) * dx + x;
            if (!solid[i] || label[i] != 0) return;
            label[i] = id;
            queue.Enqueue(i);
        }

        // ------------------------------------------------------------------ output

        void BuildOutput(List<CarveVolume> volumes, out int chunkCount, out int vertCount, out int rockCount)
        {
            chunkCount = 0; vertCount = 0; rockCount = 0;
            HideFlags flags = persistGenerated ? HideFlags.None : HideFlags.DontSave;
            Material mat = ResolveMaterial();

            var root = new GameObject(GeneratedRootName);
            root.hideFlags = flags;
            root.transform.SetParent(transform, false);

            Func<int, int, int, bool> solidFn = Solid;
            for (int cy = 0; cy < dy; cy += ChunkSize)
                for (int cz = 0; cz < dz; cz += ChunkSize)
                    for (int cx = 0; cx < dx; cx += ChunkSize)
                    {
                        string nm = "Chunk_" + (cx / ChunkSize) + "_" + (cy / ChunkSize) + "_" + (cz / ChunkSize);
                        Mesh mesh = StructureVoxelMesher.BuildChunk(solidFn, new Vector3Int(cx, cy, cz), ChunkSize, voxelSize, GridOrigin, "StructureChunk_" + nm);
                        if (mesh == null) continue;
                        mesh.hideFlags = flags;
                        generatedMeshes.Add(mesh);

                        var go = new GameObject(nm);
                        go.hideFlags = flags;
                        go.transform.SetParent(root.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                        if (meshColliders) go.AddComponent<MeshCollider>().sharedMesh = mesh;
                        chunkCount++;
                        vertCount += mesh.vertexCount;
                    }

            // Floating voxel rocks around the outside (no colliders: pure dressing).
            if (floatingRocks > 0)
            {
                var b = new StructureMeshBuilder();
                var rng = new System.Random(seed * 3 + 11);
                float R = radiusVoxels * voxelSize;
                for (int i = 0; i < floatingRocks; i++)
                {
                    Vector3 dir = new Vector3(Rf(rng, -1f, 1f), Rf(rng, -1f, 1f), Rf(rng, -1f, 1f)).normalized;
                    Vector3 p = Vector3.Scale(dir, elongation) * R * Rf(rng, 1.2f, 1.9f);
                    p = new Vector3(Mathf.Round(p.x / voxelSize), Mathf.Round(p.y / voxelSize), Mathf.Round(p.z / voxelSize)) * voxelSize;
                    if (InAnyTunnel(p, volumes)) continue;

                    int cubes = rng.Next(1, 4);
                    for (int k = 0; k < cubes; k++)
                    {
                        int s = rng.Next(Mathf.Max(1, floatingRockSize.x), Mathf.Max(1, floatingRockSize.y) + 1);
                        Vector3 off = new Vector3(rng.Next(-1, 2), rng.Next(-1, 2), rng.Next(-1, 2)) * voxelSize * s * 0.6f;
                        b.AddBox(p + off, Vector3.one * s * voxelSize, Quaternion.identity, StructureMat.Concrete);
                    }
                    rockCount++;
                }
                var used = new List<int>();
                Mesh rockMesh = b.ToMesh("StructureChunk_Rocks", used);
                if (rockMesh != null)
                {
                    rockMesh.hideFlags = flags;
                    generatedMeshes.Add(rockMesh);
                    var go = new GameObject("Debris");
                    go.hideFlags = flags;
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = rockMesh;
                    go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    vertCount += rockMesh.vertexCount;
                }
            }
        }

        bool InAnyTunnel(Vector3 p, List<CarveVolume> volumes)
        {
            foreach (CarveVolume v in volumes)
            {
                if (v.shape == CarveShape.Sphere) continue;
                if (v.DistanceToAxis(p, out bool _) < v.radius * 1.3f) return true;
            }
            return false;
        }

        Material ResolveMaterial()
        {
            if (material != null) return material;
#if UNITY_EDITOR
            string path = AssetDatabase.GUIDToAssetPath(DefaultMaterialGuid);
            if (!string.IsNullOrEmpty(path))
            {
                Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m != null) return m;
            }
#endif
            return StructureGenerator.CreateDefaultMaterial(StructureMat.Core);
        }

        // ------------------------------------------------------------------ validation

        public int ValidateFlyThrough(out string report)
        {
            Transform root = FindGeneratedRoot();
            if (root == null) { report = "Generate first."; return -1; }
            Physics.SyncTransforms();
            var volumes = new List<CarveVolume>();
            CollectCarveVolumes(volumes);

            var sb = new System.Text.StringBuilder();
            int blocked = 0, n = 0;
            foreach (CarveVolume v in volumes)
            {
                if (v.shape == CarveShape.Sphere) continue;
                n++;
                Vector3 a = transform.TransformPoint(v.a), b = transform.TransformPoint(v.b);
                Vector3 dir = b - a;
                float dist = dir.magnitude;
                if (dist < 0.01f) continue;
                RaycastHit[] hits = Physics.SphereCastAll(a, validationShipRadius, dir / dist, dist, ~0, QueryTriggerInteraction.Ignore);
                int mine = 0;
                foreach (RaycastHit h in hits) if (h.collider.transform.IsChildOf(root)) mine++;
                if (mine == 0) sb.AppendLine("Tunnel " + n + ": clear");
                else { blocked++; sb.AppendLine("Tunnel " + n + ": BLOCKED by " + mine + " collider(s)"); }
            }
            if (n == 0) sb.AppendLine("No tunnels to check.");
            report = sb.ToString();
            return blocked;
        }
    }
}
