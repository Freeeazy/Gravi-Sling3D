using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace GraviSling.Structures.EditorTools
{
    /// <summary>
    /// Turns a generator's current output into a standalone prefab: mesh assets + material assets + plain
    /// MeshRenderers/BoxColliders, no generator script. The source generator is not modified.
    /// Re-baking with the same name updates the meshes and prefab in place, so references keep working.
    /// </summary>
    public static class StructureBaker
    {
        public static string Bake(StructureGenerator gen)
        {
            if (gen == null) return null;
            bool optimize = gen.bakeMergeColliders || gen.bakeOptimizeMeshes;
            // The box list only lives in memory; regenerate (same seed = same result) if it was lost to a reload.
            if (gen.FindGeneratedRoot() == null || (optimize && !gen.HasBakeBoxes)) gen.Generate();

            TowerOptimizer opt = null;
            if (optimize && gen.HasBakeBoxes)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                opt = new TowerOptimizer(gen);
                sw.Stop();
                opt.prepMs = sw.ElapsedMilliseconds;
            }
            return BakeRoot(gen, gen.FindGeneratedRoot(), gen.bakeFolder, gen.ResolveBakeName(), gen.gameObject.layer, opt);
        }

        public static string Bake(StructureAsteroidGenerator gen)
        {
            if (gen == null) return null;
            if (gen.FindGeneratedRoot() == null) gen.Generate();
            return BakeRoot(gen, gen.FindGeneratedRoot(), gen.bakeFolder, gen.ResolveBakeName(), gen.gameObject.layer, null);
        }

        /// <summary>Bake-time optimization data for a tower: merged colliders and culled/merged render faces.</summary>
        sealed class TowerOptimizer
        {
            public readonly StructureGenerator gen;
            public readonly StructureBakeOptimizer.FaceCuller culler;
            public long prepMs;
            public int collidersBefore, collidersAfter, vertsBefore, vertsAfter;

            public TowerOptimizer(StructureGenerator gen)
            {
                this.gen = gen;
                var seeThrough = new bool[StructureMeshBuilder.MatCount];
                for (int i = 0; i < seeThrough.Length; i++)
                {
                    Material m = gen.MaterialForSlot(i);
                    // Glass (and any alpha-tested/transparent material) must not hide what is behind it.
                    seeThrough[i] = i == (int)StructureMat.Glass || (m != null && m.renderQueue >= 2450);
                }
                if (!gen.bakeOptimizeMeshes) return;
                var all = new List<StructureBakeOptimizer.IBox>();
                foreach (List<BoxSpec> list in gen.AllBakeBoxes)
                {
                    if (list == null) continue;
                    foreach (BoxSpec b in list)
                        if (StructureBakeOptimizer.TryAxisAligned(b.center, b.size, b.rotation, (int)b.mat, out var ib)) all.Add(ib);
                }
                culler = new StructureBakeOptimizer.FaceCuller(all, seeThrough);
            }
        }

        static string BakeRoot(Object gen, Transform src, string bakeFolder, string bakeName, int layer, TowerOptimizer opt)
        {
            if (src == null) { Debug.LogError("[StructureBaker] Nothing generated to bake.", gen); return null; }

            string folder = bakeFolder.Trim().Replace('\\', '/').TrimEnd('/');
            if (!folder.StartsWith("Assets")) { Debug.LogError("[StructureBaker] Bake folder must be inside Assets/: " + folder, gen); return null; }

            string meshFolder = folder + "/" + bakeName + "_Meshes";
            string matFolder = folder + "/Materials";
            EnsureFolder(folder);
            EnsureFolder(meshFolder);

            GameObject root = new GameObject(bakeName);
            root.layer = layer;
            try
            {
                int meshCount = 0;
                for (int i = 0; i < src.childCount; i++)
                {
                    Transform child = src.GetChild(i);
                    if (child.name == "Prefabs") CopyPrefabInstances(child, root.transform);
                    else meshCount += CopyChunk(child, root.transform, meshFolder, bakeName, matFolder, layer, opt);
                }

                string prefabPath = folder + "/" + bakeName + ".prefab";
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok || saved == null) { Debug.LogError("[StructureBaker] Failed to save prefab at " + prefabPath, gen); return null; }

                AssetDatabase.SaveAssets();
                string extra = opt == null ? "" : string.Format(" | box colliders {0:N0} -> {1:N0}, verts {2:N0} -> {3:N0} ({4} ms prep)",
                    opt.collidersBefore, opt.collidersAfter, opt.vertsBefore, opt.vertsAfter, opt.prepMs);
                Debug.Log(string.Format("[StructureBaker] Baked {0} ({1} meshes) -> {2}{3}", bakeName, meshCount, prefabPath, extra), saved);
                EditorGUIUtility.PingObject(saved);
                return prefabPath;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static int CopyChunk(Transform chunk, Transform parent, string meshFolder, string bakeName, string matFolder, int layer, TowerOptimizer opt)
        {
            List<BoxSpec> boxes = null;
            if (opt != null && opt.gen.TryGetBakeBoxes(chunk.name, out boxes))
                return CopyChunkOptimized(chunk, parent, meshFolder, bakeName, matFolder, layer, opt, boxes);

            var go = new GameObject(chunk.name);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = chunk.localPosition;
            go.transform.localRotation = chunk.localRotation;
            go.transform.localScale = chunk.localScale;
            int meshes = 0;

            var mf = chunk.GetComponent<MeshFilter>();
            var mr = chunk.GetComponent<MeshRenderer>();
            Mesh asset = null;
            if (mf != null && mf.sharedMesh != null)
            {
                asset = SaveMesh(mf.sharedMesh, meshFolder + "/" + bakeName + "_" + chunk.name + ".asset", bakeName + "_" + chunk.name);
                go.AddComponent<MeshFilter>().sharedMesh = asset;
                meshes++;

                if (mr != null)
                {
                    var r = go.AddComponent<MeshRenderer>();
                    Material[] src = mr.sharedMaterials;
                    var mats = new Material[src.Length];
                    for (int m = 0; m < src.Length; m++) mats[m] = ToMaterialAsset(src[m], matFolder);
                    r.sharedMaterials = mats;
                }
            }

            // Colliders on the chunk itself (asteroid chunks use a MeshCollider sharing the render mesh).
            CopyBoxColliders(chunk.gameObject, go);
            foreach (MeshCollider mc in chunk.GetComponents<MeshCollider>())
            {
                var c = go.AddComponent<MeshCollider>();
                c.sharedMesh = (mf != null && mc.sharedMesh == mf.sharedMesh && asset != null) ? asset : mc.sharedMesh;
                c.convex = mc.convex;
            }

            // Colliders live on a "Colliders" holder (many BoxColliders) plus rotated children.
            for (int i = 0; i < chunk.childCount; i++)
            {
                Transform holder = chunk.GetChild(i);
                var hgo = new GameObject(holder.name);
                hgo.layer = layer;
                hgo.transform.SetParent(go.transform, false);
                hgo.transform.localPosition = holder.localPosition;
                hgo.transform.localRotation = holder.localRotation;
                hgo.transform.localScale = holder.localScale;
                CopyBoxColliders(holder.gameObject, hgo);

                for (int j = 0; j < holder.childCount; j++)
                {
                    Transform rc = holder.GetChild(j);
                    var rgo = new GameObject(rc.name);
                    rgo.layer = layer;
                    rgo.transform.SetParent(hgo.transform, false);
                    rgo.transform.localPosition = rc.localPosition;
                    rgo.transform.localRotation = rc.localRotation;
                    rgo.transform.localScale = rc.localScale;
                    CopyBoxColliders(rc.gameObject, rgo);
                }
            }
            return meshes;
        }

        /// <summary>Tower chunk: rebuilds the mesh with hidden faces culled and merges the axis-aligned box colliders.</summary>
        static int CopyChunkOptimized(Transform chunk, Transform parent, string meshFolder, string bakeName, string matFolder, int layer,
            TowerOptimizer opt, List<BoxSpec> boxes)
        {
            var go = new GameObject(chunk.name);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = chunk.localPosition;
            go.transform.localRotation = chunk.localRotation;
            go.transform.localScale = chunk.localScale;
            int meshes = 0;

            // ---- render mesh ----
            var srcMf = chunk.GetComponent<MeshFilter>();
            if (srcMf != null && srcMf.sharedMesh != null) opt.vertsBefore += srcMf.sharedMesh.vertexCount;

            Mesh built;
            List<int> usedSlots = new List<int>();
            if (opt.gen.bakeOptimizeMeshes)
            {
                var data = new StructureBakeOptimizer.MeshData(StructureMeshBuilder.MatCount);
                var aligned = new List<StructureBakeOptimizer.IBox>(boxes.Count);
                foreach (BoxSpec b in boxes)
                {
                    if (StructureBakeOptimizer.TryAxisAligned(b.center, b.size, b.rotation, (int)b.mat, out var ib)) aligned.Add(ib);
                    else StructureBakeOptimizer.AddOrientedBox(data, b.center, b.size, b.rotation, (int)b.mat, 0.3f); // skip rebar end caps
                }
                opt.culler.BuildChunk(aligned, data);
                built = ToMesh(data, bakeName + "_" + chunk.name, usedSlots);
            }
            else
            {
                built = srcMf != null && srcMf.sharedMesh != null ? Object.Instantiate(srcMf.sharedMesh) : null;
                var smr = chunk.GetComponent<MeshRenderer>();
                if (smr != null)
                    foreach (Material m in smr.sharedMaterials) usedSlots.Add(SlotOf(opt.gen, m));
            }

            if (built != null)
            {
                Mesh asset = SaveMesh(built, meshFolder + "/" + bakeName + "_" + chunk.name + ".asset", bakeName + "_" + chunk.name);
                Object.DestroyImmediate(built);
                SetReadable(asset, false); // nothing reads tower meshes at runtime (no MeshColliders): skip the CPU copy
                opt.vertsAfter += asset.vertexCount;
                go.AddComponent<MeshFilter>().sharedMesh = asset;
                var r = go.AddComponent<MeshRenderer>();
                var mats = new Material[usedSlots.Count];
                for (int s = 0; s < usedSlots.Count; s++) mats[s] = ToMaterialAsset(opt.gen.MaterialForSlot(usedSlots[s]), matFolder);
                r.sharedMaterials = mats;
                meshes++;
            }

            // ---- colliders ----
            for (int i = 0; i < chunk.childCount; i++)
            {
                Transform holder = chunk.GetChild(i);
                var hgo = new GameObject(holder.name);
                hgo.layer = layer;
                hgo.transform.SetParent(go.transform, false);
                hgo.transform.localPosition = holder.localPosition;
                hgo.transform.localRotation = holder.localRotation;
                hgo.transform.localScale = holder.localScale;

                if (holder.name == "Colliders" && opt.gen.bakeMergeColliders && holder.localPosition == Vector3.zero &&
                    holder.localRotation == Quaternion.identity && holder.localScale == Vector3.one)
                {
                    var cols = new List<StructureBakeOptimizer.IBox>();
                    foreach (BoxSpec b in boxes)
                        if (b.collide && StructureBakeOptimizer.TryAxisAligned(b.center, b.size, b.rotation, 0, out var ib)) cols.Add(ib);
                    opt.collidersBefore += holder.GetComponents<BoxCollider>().Length;
                    StructureBakeOptimizer.MergeBoxes(cols, Mathf.RoundToInt(opt.gen.bakeColliderTolerance / StructureBakeOptimizer.Quantum));
                    foreach (StructureBakeOptimizer.IBox b in cols)
                    {
                        var c = hgo.AddComponent<BoxCollider>();
                        c.center = b.Center;
                        c.size = b.Size;
                        c.hideFlags = HideFlags.HideInInspector;
                    }
                    opt.collidersAfter += cols.Count;
                }
                else
                {
                    CopyBoxColliders(holder.gameObject, hgo);
                    int n = holder.GetComponents<BoxCollider>().Length;
                    opt.collidersBefore += n;
                    opt.collidersAfter += n;
                }

                // Tilted pieces keep their own rotated collider objects.
                for (int j = 0; j < holder.childCount; j++)
                {
                    Transform rc = holder.GetChild(j);
                    var rgo = new GameObject(rc.name);
                    rgo.layer = layer;
                    rgo.transform.SetParent(hgo.transform, false);
                    rgo.transform.localPosition = rc.localPosition;
                    rgo.transform.localRotation = rc.localRotation;
                    rgo.transform.localScale = rc.localScale;
                    CopyBoxColliders(rc.gameObject, rgo);
                    int n = rc.GetComponents<BoxCollider>().Length;
                    opt.collidersBefore += n;
                    opt.collidersAfter += n;
                }
            }
            return meshes;
        }

        static int SlotOf(StructureGenerator gen, Material m)
        {
            for (int i = 0; i < StructureMeshBuilder.MatCount; i++) if (gen.MaterialForSlot(i) == m) return i;
            return 0;
        }

        static Mesh ToMesh(StructureBakeOptimizer.MeshData d, string name, List<int> usedSlots)
        {
            usedSlots.Clear();
            if (d.verts.Count == 0) return null;
            var mesh = new Mesh();
            mesh.name = name;
            mesh.indexFormat = d.verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(d.verts);
            mesh.SetNormals(d.norms);
            mesh.SetUVs(0, d.uvs);
            for (int i = 0; i < d.tris.Length; i++) if (d.tris[i].Count > 0) usedSlots.Add(i);
            mesh.subMeshCount = usedSlots.Count;
            for (int s = 0; s < usedSlots.Count; s++) mesh.SetTriangles(d.tris[usedSlots[s]], s, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        static void SetReadable(Mesh mesh, bool readable)
        {
            if (mesh == null) return;
            var so = new SerializedObject(mesh);
            SerializedProperty p = so.FindProperty("m_IsReadable");
            if (p == null || p.boolValue == readable) return;
            p.boolValue = readable;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(mesh);
        }

        static void CopyBoxColliders(GameObject from, GameObject to)
        {
            foreach (BoxCollider bc in from.GetComponents<BoxCollider>())
            {
                var c = to.AddComponent<BoxCollider>();
                c.center = bc.center;
                c.size = bc.size;
                c.hideFlags = HideFlags.HideInInspector;
            }
        }

        static void CopyPrefabInstances(Transform from, Transform parent)
        {
            var holder = new GameObject("Prefabs");
            holder.transform.SetParent(parent, false);
            for (int i = 0; i < from.childCount; i++)
            {
                Transform inst = from.GetChild(i);
                GameObject source = PrefabUtility.GetCorrespondingObjectFromSource(inst.gameObject);
                GameObject copy = source != null
                    ? (GameObject)PrefabUtility.InstantiatePrefab(source, holder.transform)
                    : Object.Instantiate(inst.gameObject, holder.transform);
                copy.hideFlags = HideFlags.None;
                copy.name = inst.name;
                copy.transform.localPosition = inst.localPosition;
                copy.transform.localRotation = inst.localRotation;
                copy.transform.localScale = inst.localScale;
            }
        }

        static Mesh SaveMesh(Mesh source, string path, string meshName)
        {
            Mesh copy = Object.Instantiate(source);
            copy.name = meshName;
            copy.hideFlags = HideFlags.None;

            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                // Overwrite in place so the GUID (and every reference to it) stays the same.
                existing.Clear();
                EditorUtility.CopySerialized(copy, existing);
                existing.name = meshName;
                Object.DestroyImmediate(copy);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(copy, path);
            return copy;
        }

        static Material ToMaterialAsset(Material m, string matFolder)
        {
            if (m == null || AssetDatabase.Contains(m)) return m;

            EnsureFolder(matFolder);
            string path = matFolder + "/" + m.name + ".mat";
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            var copy = new Material(m);
            copy.name = m.name;
            copy.hideFlags = HideFlags.None;
            AssetDatabase.CreateAsset(copy, path);
            return copy;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = System.IO.Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
