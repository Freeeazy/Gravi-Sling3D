using System.Collections.Generic;
using UnityEngine;

// Master roster: every CategoryDefinition in the game. Items live in their categories,
// so this is the one asset a spawner or quest board needs to reach any item.
[CreateAssetMenu(menuName = "Delivery/Delivery Item Library")]
public class DeliveryItemLibrary : ScriptableObject
{
    [Header("All deliverable categories")]
    public List<CategoryDefinition> categories = new List<CategoryDefinition>();

    public int CategoryCount => categories.Count;

    public int ItemCount
    {
        get
        {
            int count = 0;
            foreach (var cat in categories)
                if (cat != null) count += cat.Count;
            return count;
        }
    }

    public CategoryDefinition GetRandomCategory(System.Random rng)
    {
        if (categories == null || categories.Count == 0) return null;
        return categories[rng.Next(categories.Count)];
    }

    // Uniform over all items (big categories come up more often), not over categories.
    public ItemDefinition GetRandom()
    {
        return GetRandom(new System.Random(Random.Range(int.MinValue, int.MaxValue)));
    }

    public ItemDefinition GetRandom(System.Random rng)
    {
        int total = ItemCount;
        if (total == 0) return null;

        int roll = rng.Next(total);
        foreach (var cat in categories)
        {
            if (cat == null) continue;
            if (roll < cat.Count) return cat.items[roll];
            roll -= cat.Count;
        }
        return null;
    }

    public ItemDefinition GetRandomOfTier(FragilityTier tier)
    {
        var pool = new List<ItemDefinition>();
        foreach (var cat in categories)
        {
            if (cat == null) continue;
            foreach (var item in cat.items)
                if (item != null && item.Fragility == tier) pool.Add(item);
        }

        if (pool.Count == 0) return null;
        return pool[Random.Range(0, pool.Count)];
    }

    public ItemDefinition GetByName(string displayName)
    {
        foreach (var cat in categories)
        {
            if (cat == null) continue;
            foreach (var item in cat.items)
                if (item != null && item.DisplayName == displayName) return item;
        }
        return null;
    }

    public CategoryDefinition GetCategoryByName(string displayName)
    {
        foreach (var cat in categories)
            if (cat != null && cat.DisplayName == displayName) return cat;
        return null;
    }
}
