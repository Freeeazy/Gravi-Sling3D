using System.Collections.Generic;
using UnityEngine;

// One per item folder (Food, Ship Parts, ...). Owns the defaults every item in it falls back to,
// so changing one number here rebalances the whole category.
[CreateAssetMenu(menuName = "Delivery/Category Definition")]
public class CategoryDefinition : ScriptableObject
{
    [Header("Display")]
    public string displayName = "New Category";
    public Sprite icon;
    public Color tint = Color.white;

    [Header("Item defaults")]
    [Min(1f)] public float defaultHP = 25f;
    public FragilityTier defaultFragility = FragilityTier.Normal;
    [Min(0f)] public float defaultWeight = 1f;

    [Header("Pay band (credits before contract modifiers)")]
    [Min(0)] public int minPay = 50;               // Cheap items
    [Min(0)] public int maxPay = 150;              // Premium items

    [Header("Items")]
    public List<ItemDefinition> items = new List<ItemDefinition>();

    public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
    public int Count => items.Count;

    public int GetPayForTier(ValueTier tier)
    {
        int lo = Mathf.Min(minPay, maxPay);
        int hi = Mathf.Max(minPay, maxPay);
        return Mathf.RoundToInt(Mathf.Lerp(lo, hi, ValueTierUtil.GetBandPosition(tier)));
    }

    public ItemDefinition GetRandom()
    {
        if (items == null || items.Count == 0) return null;
        return items[Random.Range(0, items.Count)];
    }

    public ItemDefinition GetRandom(System.Random rng)
    {
        if (items == null || items.Count == 0) return null;
        return items[rng.Next(items.Count)];
    }

    public bool Contains(ItemDefinition item) => item != null && items.Contains(item);

    private void OnValidate()
    {
        if (maxPay < minPay) maxPay = minPay;
    }

#if UNITY_EDITOR
    // Right-click the asset header > "Collect Items From Project": fills the list with every
    // ItemDefinition whose category points here, so the two never drift apart.
    [ContextMenu("Collect Items From Project")]
    private void CollectItemsFromProject()
    {
        items.Clear();
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:ItemDefinition"))
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            var item = UnityEditor.AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
            if (item != null && item.category == this) items.Add(item);
        }
        items.Sort((a, b) => string.Compare(a.name, b.name, System.StringComparison.Ordinal));
        UnityEditor.EditorUtility.SetDirty(this);
        Debug.Log($"[{name}] collected {items.Count} items.");
    }
#endif
}
