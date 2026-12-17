using UnityEngine;

[CreateAssetMenu(menuName = "Delivery/Faction Visual Library", fileName = "FactionVisualLibrary")]
public class FactionVisualLibrary : ScriptableObject
{
    [System.Serializable]
    private struct Entry
    {
        public NPCFaction faction;
        public Material brightMaterial;
    }

    [SerializeField] private Entry[] entries = System.Array.Empty<Entry>();

    public Material GetBrightMaterial(NPCFaction faction)
    {
        if (faction == NPCFaction.None)
            return null;

        foreach (var entry in entries)
        {
            if (entry.faction == faction)
                return entry.brightMaterial;
        }

        return null;
    }
}
