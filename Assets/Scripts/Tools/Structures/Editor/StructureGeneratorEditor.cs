using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GraviSling.Structures.EditorTools
{
    [CustomEditor(typeof(StructureGenerator))]
    public class StructureGeneratorEditor : Editor
    {
        const string MaterialFolder = "Assets/Generated/Structures/Materials";
        string validationReport = "";

        public override void OnInspectorGUI()
        {
            var gen = (StructureGenerator)target;

            EditorGUILayout.HelpBox(
                "Cell-grid megastructure. Move/rotate the child damage volumes (orange gizmos) to carve holes; " +
                "Tunnel volumes are guaranteed fly-through channels. Change the Seed for a new layout.", MessageType.None);

            DrawDefaultInspector();

            EditorGUILayout.Space();
            if (!string.IsNullOrEmpty(gen.lastStats))
                EditorGUILayout.HelpBox(gen.lastStats, MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Generate", GUILayout.Height(28))) { gen.Generate(); MarkDirty(gen); }
                if (GUILayout.Button("Clear", GUILayout.Height(28))) { gen.Clear(); MarkDirty(gen); }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add Tunnel")) AddVolume(gen, CarveShape.Tunnel);
                if (GUILayout.Button("Add Impact Sphere")) AddVolume(gen, CarveShape.Sphere);
                if (GUILayout.Button("Add Capsule")) AddVolume(gen, CarveShape.Capsule);
            }

            if (GUILayout.Button("Bake Random Tunnels/Impacts Into Editable Volumes")) BakeRandom(gen);

            if (GUILayout.Button("Validate Fly-Through"))
            {
                int blocked = gen.ValidateFlyThrough(out validationReport);
                if (blocked > 0) Debug.LogWarning("[StructureGenerator] " + validationReport, gen);
                else Debug.Log("[StructureGenerator] " + validationReport, gen);
            }
            if (!string.IsNullOrEmpty(validationReport))
                EditorGUILayout.HelpBox(validationReport.Trim(), validationReport.Contains("BLOCKED") ? MessageType.Warning : MessageType.Info);

            if (GUILayout.Button("Create Material Assets For Empty Slots")) CreateMaterialAssets(gen);

            EditorGUILayout.Space();
            GUI.backgroundColor = new Color(0.6f, 0.9f, 0.6f);
            if (GUILayout.Button("Bake To Prefab", GUILayout.Height(30)))
            {
                string path = StructureBaker.Bake(gen);
                if (!string.IsNullOrEmpty(path)) lastBake = path;
            }
            GUI.backgroundColor = Color.white;
            EditorGUILayout.LabelField("Bakes to", gen.bakeFolder.TrimEnd('/') + "/" + gen.ResolveBakeName() + ".prefab", EditorStyles.miniLabel);
            if (!string.IsNullOrEmpty(lastBake)) EditorGUILayout.HelpBox("Last bake: " + lastBake, MessageType.Info);
        }

        string lastBake = "";

        static void MarkDirty(StructureGenerator gen)
        {
            if (!Application.isPlaying && gen.persistGenerated) EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
        }

        static void AddVolume(StructureGenerator gen, CarveShape shape)
        {
            var go = new GameObject(shape == CarveShape.Tunnel ? "Tunnel" : shape == CarveShape.Sphere ? "Impact" : "Capsule");
            Undo.RegisterCreatedObjectUndo(go, "Add Damage Volume");
            go.transform.SetParent(gen.transform, false);
            go.transform.localPosition = new Vector3(0f, gen.DimY * gen.cellSize.y * 0.5f, 0f);
            if (shape == CarveShape.Tunnel) go.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            var v = go.AddComponent<StructureDamageVolume>();
            v.shape = shape;
            if (shape == CarveShape.Sphere) v.radius = 30f;
            if (shape == CarveShape.Capsule) v.length = 120f;
            Selection.activeGameObject = go;
            gen.RequestEditorRebuild(true);
        }

        static void BakeRandom(StructureGenerator gen)
        {
            var list = new List<CarveVolume>();
            gen.GetRandomCarveVolumes(list);
            if (list.Count == 0) { Debug.Log("[StructureGenerator] No random tunnels/impacts to bake (set Random Tunnels or Random Impacts above 0)."); return; }

            Undo.RecordObject(gen, "Bake Random Damage");
            int i = 0;
            foreach (CarveVolume c in list)
            {
                var go = new GameObject((c.shape == CarveShape.Sphere ? "Impact_" : "Tunnel_") + (i++).ToString("00"));
                Undo.RegisterCreatedObjectUndo(go, "Bake Random Damage");
                go.transform.SetParent(gen.transform, false);
                Vector3 mid = (c.a + c.b) * 0.5f;
                go.transform.localPosition = mid;
                Vector3 axis = c.b - c.a;
                if (axis.sqrMagnitude > 0.0001f) go.transform.localRotation = Quaternion.LookRotation(axis.normalized, Vector3.up);

                var v = go.AddComponent<StructureDamageVolume>();
                v.shape = c.shape;
                float scale = Mathf.Max(0.0001f, gen.transform.lossyScale.x);
                v.radius = c.radius * scale;
                v.length = axis.magnitude * scale;
                v.jaggedness = c.jaggedness;
                v.guaranteeClearance = c.guaranteeClearance;
            }
            gen.randomTunnels = 0;
            gen.randomImpacts = 0;
            EditorUtility.SetDirty(gen);
            gen.RequestEditorRebuild(true);
        }

        static void CreateMaterialAssets(StructureGenerator gen)
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
            {
                Directory.CreateDirectory(MaterialFolder);
                AssetDatabase.Refresh();
            }

            Undo.RecordObject(gen, "Create Structure Materials");
            for (int i = 0; i < StructureMeshBuilder.MatCount; i++)
            {
                if (gen.materials[i] != null) continue;
                string path = MaterialFolder + "/Structure_" + (StructureMat)i + ".mat";
                Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing == null)
                {
                    existing = StructureGenerator.CreateDefaultMaterial((StructureMat)i);
                    AssetDatabase.CreateAsset(existing, path);
                }
                gen.materials[i] = existing;
            }
            AssetDatabase.SaveAssets();
            EditorUtility.SetDirty(gen);
            gen.RequestEditorRebuild(true);
        }

        [MenuItem("Tools/Gravi-Sling/Structures/Create Demo Megastructure")]
        static void CreateDemo()
        {
            var go = new GameObject("Megastructure");
            Undo.RegisterCreatedObjectUndo(go, "Create Demo Megastructure");
            var gen = go.AddComponent<StructureGenerator>();

            var a = new GameObject("Tunnel_A");
            a.transform.SetParent(go.transform, false);
            a.transform.localPosition = new Vector3(0f, 150f, 0f);
            a.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            var va = a.AddComponent<StructureDamageVolume>();
            va.radius = 30f;

            var b = new GameObject("Tunnel_B");
            b.transform.SetParent(go.transform, false);
            b.transform.localPosition = new Vector3(10f, 330f, 0f);
            b.transform.localRotation = Quaternion.Euler(6f, 40f, 0f);
            var vb = b.AddComponent<StructureDamageVolume>();
            vb.radius = 26f;

            Selection.activeGameObject = go;
            gen.Generate();
        }
    }

    [CustomEditor(typeof(StructureDamageVolume))]
    [CanEditMultipleObjects]
    public class StructureDamageVolumeEditor : Editor
    {
        void OnSceneGUI()
        {
            var v = (StructureDamageVolume)target;
            Transform t = v.transform;

            EditorGUI.BeginChangeCheck();
            Handles.color = new Color(1f, 0.6f, 0.1f, 1f);
            float r = Handles.RadiusHandle(t.rotation, t.position, v.radius);

            float len = v.length;
            if (v.shape != CarveShape.Sphere)
            {
                Vector3 tip = t.position + t.forward * (v.length * 0.5f);
                float size = HandleUtility.GetHandleSize(tip) * 0.12f;
                Vector3 moved = Handles.Slider(tip, t.forward, size, Handles.CubeHandleCap, 0f);
                len = Mathf.Max(0f, Vector3.Dot(moved - t.position, t.forward) * 2f);
            }

            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(v, "Edit Damage Volume");
                v.radius = Mathf.Max(0.5f, r);
                v.length = len;
                EditorUtility.SetDirty(v);
                ICarveHost host = v.GetComponentInParent<ICarveHost>();
                if (host != null) host.RequestEditorRebuild();
            }
        }
    }
}
