using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

[CreateAssetMenu(menuName = "Delivery/NPC Library", fileName = "NPCLibrary")]
public class NPCLibrary : ScriptableObject
{
    [SerializeField] private List<NPCDefinition> npcDefinitions = new List<NPCDefinition>();

    public IReadOnlyList<NPCDefinition> NPCs => npcDefinitions;
    public int Count => npcDefinitions.Count;

#if UNITY_EDITOR
    [ContextMenu("Collect NPCs From Project")]
    private void CollectNPCsFromProject()
    {
        // Stable order follows the faction folders and numbered NPC asset names.
        var paths = new SortedSet<string>(System.StringComparer.Ordinal);
        foreach (string guid in AssetDatabase.FindAssets("t:NPCDefinition", new[] { "Assets" }))
            paths.Add(AssetDatabase.GUIDToAssetPath(guid));

        var collected = new List<NPCDefinition>(paths.Count);
        foreach (string path in paths)
        {
            var npc = AssetDatabase.LoadAssetAtPath<NPCDefinition>(path);
            if (npc != null)
                collected.Add(npc);
        }

        Undo.RecordObject(this, "Collect NPCs From Project");
        npcDefinitions = collected;
        EditorUtility.SetDirty(this);
        AssetDatabase.SaveAssetIfDirty(this);
        Debug.Log($"[{name}] Collected {Count} NPC definitions.", this);
    }
#endif
}
