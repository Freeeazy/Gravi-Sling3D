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
            if (gen.FindGeneratedRoot() == null) gen.Generate();
            return BakeRoot(gen, gen.FindGeneratedRoot(), gen.bakeFolder, gen.ResolveBakeName(), gen.gameObject.layer);
        }

        public static string Bake(StructureAsteroidGenerator gen)
        {
            if (gen == null) return null;
            if (gen.FindGeneratedRoot() == null) gen.Generate();
            return BakeRoot(gen, gen.FindGeneratedRoot(), gen.bakeFolder, gen.ResolveBakeName(), gen.gameObject.layer);
        }

        static string BakeRoot(Object gen, Transform src, string bakeFolder, string bakeName, int layer)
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
                    else meshCount += CopyChunk(child, root.transform, meshFolder, bakeName, matFolder, layer);
                }

                string prefabPath = folder + "/" + bakeName + ".prefab";
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok || saved == null) { Debug.LogError("[StructureBaker] Failed to save prefab at " + prefabPath, gen); return null; }

                AssetDatabase.SaveAssets();
                Debug.Log(string.Format("[StructureBaker] Baked {0} ({1} meshes) -> {2}", bakeName, meshCount, prefabPath), saved);
                EditorGUIUtility.PingObject(saved);
                return prefabPath;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static int CopyChunk(Transform chunk, Transform parent, string meshFolder, string bakeName, string matFolder, int layer)
        {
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
