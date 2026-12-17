using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public struct WeightedCategory
{
    public CategoryDefinition category;
    [Min(0f)] public float weight;                 // relative, e.g. Food 7 / Household 3
}

[Serializable]
public struct FavoriteItem
{
    public ItemDefinition item;
    [Min(0f)] public float bonusWeight;            // same scale as category weights
}

// A hand-authored NPC: who they are and what they tend to order.
[CreateAssetMenu(menuName = "Delivery/NPC Definition")]
public class NPCDefinition : ScriptableObject
{
    [Header("Identity")]
    public string displayName = "New NPC";
    public string nickname;                        // "Exact Change"
    public Sprite portrait;
    public NPCFaction faction = NPCFaction.None;
    public string species;                         // flavor only
    public NPCAgeBand ageBand = NPCAgeBand.Adult;
    [TextArea(2, 4)] public string bio;

    [Header("Orders")]
    public List<WeightedCategory> preferredCategories = new List<WeightedCategory>();
    public List<FavoriteItem> favoriteItems = new List<FavoriteItem>();

    public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;

    // "Inez 'Exact Change'" or just "Inez".
    public string FullName => string.IsNullOrEmpty(nickname) ? DisplayName : $"{DisplayName} '{nickname}'";

    public bool HasPreferences
    {
        get
        {
            foreach (var entry in preferredCategories)
                if (entry.category != null && entry.weight > 0f && entry.category.Count > 0) return true;
            foreach (var fav in favoriteItems)
                if (fav.item != null && fav.bonusWeight > 0f) return true;
            return false;
        }
    }

    public ItemDefinition RollItem(DeliveryItemLibrary fallback = null)
    {
        return RollItem(new System.Random(UnityEngine.Random.Range(int.MinValue, int.MaxValue)), fallback);
    }

    // One roll over every category weight plus every favorite's bonus weight.
    // Category weight is split evenly across its items. A favorite adds a direct bonus.
    // Example: Food 7, Drink 3, Coffee Cup bonus 2 -> Coffee Cup 2/12 directly, plus its normal chance via Drink.
    // With no usable preferences, rolls from the fallback library (e.g. the master library).
    public ItemDefinition RollItem(System.Random rng, DeliveryItemLibrary fallback = null,
        ICollection<ItemDefinition> excluded = null)
    {
        // Keep each item's share of its category weight. An exclusion applies to
        // every way the same asset can be drawn, including favorite bonuses.
        double total = 0;
        foreach (var entry in preferredCategories)
        {
            if (!IsUsable(entry)) continue;
            int eligible = 0;
            foreach (var item in entry.category.items)
                if (Available(item)) eligible++;
            total += (double)entry.weight * eligible / entry.category.Count;
        }
        foreach (var fav in favoriteItems)
            if (fav.bonusWeight > 0f && Available(fav.item)) total += fav.bonusWeight;

        if (total <= 0)
            return fallback != null && excluded == null ? fallback.GetRandom(rng) : null;

        double roll = rng.NextDouble() * total;
        ItemDefinition last = null;

        foreach (var fav in favoriteItems)
        {
            if (fav.bonusWeight <= 0f || !Available(fav.item)) continue;
            last = fav.item;
            if (roll < fav.bonusWeight) return fav.item;
            roll -= fav.bonusWeight;
        }

        foreach (var entry in preferredCategories)
        {
            if (!IsUsable(entry)) continue;
            double weight = (double)entry.weight / entry.category.Count;
            foreach (var item in entry.category.items)
            {
                if (!Available(item)) continue;
                last = item;
                if (roll < weight) return item;
                roll -= weight;
            }
        }

        return last;

        bool Available(ItemDefinition item) => item && (excluded == null || !excluded.Contains(item));
    }

    // Category only (e.g. to theme a contract card), ignoring favorites.
    public CategoryDefinition RollCategory(System.Random rng)
    {
        float total = 0f;
        foreach (var entry in preferredCategories)
            if (IsUsable(entry)) total += entry.weight;
        if (total <= 0f) return null;

        float roll = (float)rng.NextDouble() * total;
        CategoryDefinition last = null;
        foreach (var entry in preferredCategories)
        {
            if (!IsUsable(entry)) continue;
            last = entry.category;
            if (roll < entry.weight) return entry.category;
            roll -= entry.weight;
        }
        return last;
    }

    public bool IsFavorite(ItemDefinition item)
    {
        if (item == null) return false;
        foreach (var fav in favoriteItems)
            if (fav.item == item) return true;
        return false;
    }

    private static bool IsUsable(WeightedCategory entry)
        => entry.category != null && entry.weight > 0f && entry.category.Count > 0;
}
