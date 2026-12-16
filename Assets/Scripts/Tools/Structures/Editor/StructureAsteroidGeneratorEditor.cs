using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace GraviSling.Structures.EditorTools
{
    [CustomEditor(typeof(StructureAsteroidGenerator))]
    public class StructureAsteroidGeneratorEditor : Editor
    {
        string validationReport = "";
        string lastBake = "";

        public override void OnInspectorGUI()
        {
            var gen = (StructureAsteroidGenerator)target;
            EditorGUILayout.HelpBox(
                "Voxel 'Swiss cheese' asteroid. Child damage volumes (orange gizmos) carve fly-through holes; " +
                "Tunnel volumes are guaranteed clear. Sizes are local; scale the object (or POI scale) for world size.", MessageType.None);

            DrawDefaultInspector();

            EditorGUILayout.Space();
            if (!string.IsNullOrEmpty(gen.lastStats)) EditorGUILayout.HelpBox(gen.lastStats, MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Generate", GUILayout.Height(28))) gen.Generate();
                if (GUILayout.Button("Clear", GUILayout.Height(28))) gen.Clear();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add Tunnel")) AddVolume(gen, CarveShape.Tunnel);
                if (GUILayout.Button("Add Hollow (Sphere)")) AddVolume(gen, CarveShape.Sphere);
                if (GUILayout.Button("Add Capsule")) AddVolume(gen, CarveShape.Capsule);
            }

            if (GUILayout.Button("Bake Random Tunnels/Hollows Into Editable Volumes")) BakeRandom(gen);

            if (GUILayout.Button("Validate Fly-Through"))
            {
                int blocked = gen.ValidateFlyThrough(out validationReport);
                if (blocked > 0) Debug.LogWarning("[AsteroidGenerator] " + validationReport, gen);
                else Debug.Log("[AsteroidGenerator] " + validationReport, gen);
            }
            if (!string.IsNullOrEmpty(validationReport))
                EditorGUILayout.HelpBox(validationReport.Trim(), validationReport.Contains("BLOCKED") ? MessageType.Warning : MessageType.Info);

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

        static void AddVolume(StructureAsteroidGenerator gen, CarveShape shape)
        {
            var go = new GameObject(shape == CarveShape.Tunnel ? "Tunnel" : shape == CarveShape.Sphere ? "Hollow" : "Capsule");
            Undo.RegisterCreatedObjectUndo(go, "Add Damage Volume");
            go.transform.SetParent(gen.transform, false);
            var v = go.AddComponent<StructureDamageVolume>();
            v.shape = shape;
            if (shape == CarveShape.Sphere) v.radius = 45f;
            if (shape == CarveShape.Capsule) v.length = 150f;
            Selection.activeGameObject = go;
            gen.RequestEditorRebuild(true);
        }

        static void BakeRandom(StructureAsteroidGenerator gen)
        {
            var list = new List<CarveVolume>();
            gen.GetRandomCarveVolumes(list);
            if (list.Count == 0) { Debug.Log("[AsteroidGenerator] No random tunnels/hollows to bake."); return; }

            Undo.RecordObject(gen, "Bake Random Damage");
            float scale = Mathf.Max(0.0001f, gen.transform.lossyScale.x);
            int i = 0;
            foreach (CarveVolume c in list)
            {
                var go = new GameObject((c.shape == CarveShape.Sphere ? "Hollow_" : "Tunnel_") + (i++).ToString("00"));
                Undo.RegisterCreatedObjectUndo(go, "Bake Random Damage");
                go.transform.SetParent(gen.transform, false);
                go.transform.localPosition = (c.a + c.b) * 0.5f;
                Vector3 axis = c.b - c.a;
                if (axis.sqrMagnitude > 0.0001f) go.transform.localRotation = Quaternion.LookRotation(axis.normalized, Vector3.up);
                var v = go.AddComponent<StructureDamageVolume>();
                v.shape = c.shape;
                v.radius = c.radius * scale;
                v.length = axis.magnitude * scale;
                v.jaggedness = c.jaggedness;
                v.guaranteeClearance = c.guaranteeClearance;
            }
            gen.randomTunnels = 0;
            gen.randomHollows = 0;
            EditorUtility.SetDirty(gen);
            gen.RequestEditorRebuild(true);
        }
    }
}
