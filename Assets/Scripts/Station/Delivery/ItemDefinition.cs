using UnityEngine;

// How easily a package takes damage. Designers pick a tier; code reads the multiplier.
public enum FragilityTier
{
    Sturdy,   // 0.5x  (scrap, ore crates)
    Normal,   // 1.0x  (most cargo)
    Fragile,  // 1.5x  (plates, electronics)
    Delicate  // 2.5x  (glass art, eggs)
}

public static class FragilityUtil
{
    // Raw damage * this = damage applied to the package.
    public static float GetDamageMultiplier(FragilityTier tier)
    {
        switch (tier)
        {
            case FragilityTier.Sturdy:   return 0.5f;
            case FragilityTier.Normal:   return 1.0f;
            case FragilityTier.Fragile:  return 1.5f;
            case FragilityTier.Delicate: return 2.5f;
            default:                     return 1.0f;
        }
    }
}

// How valuable an item is inside its category. Picks a spot in the category's pay band.
public enum ValueTier
{
    Cheap,     // bottom of the band
    Standard,  // lower third
    Valuable,  // upper third
    Premium    // top of the band
}

public static class ValueTierUtil
{
    // 0..1 position inside a category's pay band.
    public static float GetBandPosition(ValueTier tier)
    {
        switch (tier)
        {
            case ValueTier.Cheap:    return 0f;
            case ValueTier.Standard: return 0.33f;
            case ValueTier.Valuable: return 0.66f;
            case ValueTier.Premium:  return 1f;
            default:                 return 0.33f;
        }
    }
}

// An item only stores what makes it special. Everything else comes from its category.
// Read the resolved properties (MaxHP, Fragility, Weight, BasePay), not the raw override fields.
[CreateAssetMenu(menuName = "Delivery/Item Definition")]
public class ItemDefinition : ScriptableObject
{
    [Header("Display")]
    public string displayName = "New Item";
    public Sprite icon;

    [Header("Category")]
    public CategoryDefinition category;
    public ValueTier valueTier = ValueTier.Standard;

    [Header("Overrides (off = use category default; also used if no category)")]
    public bool overrideHP;
    [Min(1f)] public float maxHP = 25f;            // plates ~10, couch ~50

    public bool overrideFragility;
    public FragilityTier fragility = FragilityTier.Normal;

    public bool overrideWeight;
    [Min(0f)] public float weight = 1f;

    public bool overridePay;
    [Min(0)] public int basePay = 100;             // credits before contract modifiers

    // ---- Resolved values ----

    public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;

    public float MaxHP => overrideHP || category == null ? maxHP : category.defaultHP;

    public FragilityTier Fragility => overrideFragility || category == null ? fragility : category.defaultFragility;

    public float Weight => overrideWeight || category == null ? weight : category.defaultWeight;

    // Credits before distance/urgency/etc. Category pay band + value tier, unless overridden.
    public int BasePay => overridePay || category == null ? basePay : category.GetPayForTier(valueTier);

    public float DamageMultiplier => FragilityUtil.GetDamageMultiplier(Fragility);

    // Convenience: raw hit damage -> damage this item actually takes.
    public float ScaleDamage(float rawDamage) => rawDamage * DamageMultiplier;
}
