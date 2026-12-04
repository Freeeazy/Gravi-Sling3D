using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using TMPro;
using UnityEngine;

public class StatManager : MonoBehaviour
{
    public static StatManager Instance { get; private set; }

    public SimpleMove simpleMove;

    [Header("Apply on startup")]
    [SerializeField] private bool applyOnAwake = true;

    [Header("Internal / Global Stats")]
    [SerializeField] private float orbitChargeRate = 60.0f;
    public TMP_Text orbitChargeRateText;
    [SerializeField] private float baseLaunchSpeed = 80.0f;
    public TMP_Text baseLaunchSpeedText;

    [SerializeField] private float maxSpeed = 400f;
    [SerializeField] private float acceleration = 100f;
    [SerializeField] private float boostAccelAdd = 50f;

    [SerializeField] private float boostMaxSpeed = 900f;
    [SerializeField] private float capacity = 100f;
    [SerializeField] private float drainPerSecond = 18f;
    [SerializeField] private float regenPerSecond = 10f;

    [Header("Hidden / Unique Stats")]
    [SerializeField] private float shieldCharge = 0;
    private float currentShieldCharges;
    public TMP_Text shieldChargeText;
    public GameObject shieldVisual;

    [Header("Physical Shield")]
    [SerializeField] private Material shieldMaterial;
    [SerializeField] private Color shieldOffColor = Color.black;
    [SerializeField, ColorUsage(true, true)] private Color shieldOnColor = new Color(0f, 1f, 1f, 1f);
    [SerializeField, ColorUsage(true, true)] private Color shieldHurtColor = new Color(1f, 0f, 0f, 1f);
    [SerializeField] private float shieldHitDuration = 0.45f;
    [SerializeField] private float shieldFlickerSpeed = 30f;

    private Coroutine shieldHitRoutine;
    private static readonly int ShieldColorID = Shader.PropertyToID("_ShieldColor");
    private static readonly int ShieldPulseID = Shader.PropertyToID("_ShieldPulse");

    [SerializeField] private float packagePlating = 0;
    public TMP_Text packagePlatingText;

    [Header("Temporary Cargo Stat Multipliers")]
    [SerializeField] private float cargoMaxSpeedMultiplier = 1f;
    [SerializeField] private float cargoAccelerationMultiplier = 1f;
    [SerializeField] private float cargoBoostAccelAddMultiplier = 1f;
    [SerializeField] private float cargoBoostMaxSpeedMultiplier = 1f;
    [SerializeField] private float cargoCapacityMultiplier = 1f;
    [SerializeField] private float cargoDrainPerSecondMultiplier = 1f;
    [SerializeField] private float cargoRegenPerSecondMultiplier = 1f;

    public float MaxShieldCharges => Mathf.Max(0, shieldCharge);
    public float CurrentShieldCharges => currentShieldCharges;

    [Header("Stat Targets")]
    [SerializeField] private List<ScriptStatTarget> targets = new List<ScriptStatTarget>();

    private const BindingFlags FIELD_FLAGS =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public void SetOrbitChargeRate(float value) => orbitChargeRate = value;
    public void SetBaseLaunchSpeed(float value) => baseLaunchSpeed = value;


    public void SetMaxSpeed(float value) => maxSpeed = value;
    public void SetAcceleration(float value) => acceleration = value;
    public void SetBoostAccelAdd(float value) => boostAccelAdd = value;


    public void SetBoostMaxSpeed(float value) => boostMaxSpeed = value;
    public void SetCapacity(float value) => capacity = value;
    public void SetDrainPerSecond(float value) => drainPerSecond = value;
    public void SetRegenPerSecond(float value) => regenPerSecond = value;

    public void SetPackagePlating(float value) => packagePlating = value;


    public float GetOrbitChargeRate() => orbitChargeRate;
    public float GetBaseLaunchSpeed() => baseLaunchSpeed;


    public float GetMaxSpeed() => maxSpeed;
    public float GetAcceleration() => acceleration;
    public float GetBoostAccelAdd() => boostAccelAdd;

    public float GetBoostMaxSpeed() => boostMaxSpeed;
    public float GetCapacity() => capacity;
    public float GetDrainPerSecond() => drainPerSecond;
    public float GetRegenPerSecond() => regenPerSecond;

    public float GetPackagePlating() => packagePlating;

    public void SetCargoStatMultipliers(
    float maxSpeedMultiplier,
    float accelerationMultiplier,
    float boostAccelAddMultiplier,
    float boostMaxSpeedMultiplier,
    float capacityMultiplier,
    float drainPerSecondMultiplier,
    float regenPerSecondMultiplier)
    {
        cargoMaxSpeedMultiplier = Mathf.Max(0f, maxSpeedMultiplier);
        cargoAccelerationMultiplier = Mathf.Max(0f, accelerationMultiplier);
        cargoBoostAccelAddMultiplier = Mathf.Max(0f, boostAccelAddMultiplier);
        cargoBoostMaxSpeedMultiplier = Mathf.Max(0f, boostMaxSpeedMultiplier);
        cargoCapacityMultiplier = Mathf.Max(0f, capacityMultiplier);
        cargoDrainPerSecondMultiplier = Mathf.Max(0f, drainPerSecondMultiplier);
        cargoRegenPerSecondMultiplier = Mathf.Max(0f, regenPerSecondMultiplier);

        ApplyRuntimeStats();
    }
    public void ClearCargoStatMultipliers()
    {
        SetCargoStatMultipliers(1f, 1f, 1f, 1f, 1f, 1f, 1f);
    }

    // Shield Charges
    public void SetShieldCharge(float value)
    {
        shieldCharge = Mathf.Max(0f, value);
        currentShieldCharges = Mathf.Clamp(currentShieldCharges, 0f, MaxShieldCharges);

        RefreshShieldVisuals();
    }

    public float AbsorbShieldDamage(float damage01)
    {
        if (damage01 <= 0f || currentShieldCharges <= 0f)
            return damage01;

        float absorbed = Mathf.Min(currentShieldCharges, damage01);
        currentShieldCharges -= absorbed;

        PlayShieldHitEffect();
        RefreshShieldVisuals();

        return damage01 - absorbed;
    }

    public void RefillShieldCharges()
    {
        currentShieldCharges = MaxShieldCharges;

        RefreshShieldVisuals();
    }
    private void RefreshShieldVisuals()
    {
        bool hasShieldModule = shieldCharge > 0f;
        bool showPhysicalShield = currentShieldCharges > 0;

        if (shieldVisual != null && shieldVisual.activeSelf != hasShieldModule)
            shieldVisual.SetActive(hasShieldModule);

        if (ShieldVisualHelper.Instance != null)
            ShieldVisualHelper.Instance.UpdateShieldVisual(currentShieldCharges);

        // Don't interrupt the hit animation.
        if (shieldHitRoutine != null)
            return;

        // If there are no charges and we're not currently playing the final hit animation, force the shield off.
        if (currentShieldCharges > 0)
        {
            SetShieldMaterial(shieldOnColor, 0f);
        }
        else
        {
            SetShieldMaterial(shieldOffColor, 0f);
        }
    }
    private void SetShieldMaterial(Color color, float pulse)
    {
        if (shieldMaterial == null)
            return;

        shieldMaterial.SetColor(ShieldColorID, color);
        shieldMaterial.SetFloat(ShieldPulseID, pulse);
    }
    private void PlayShieldHitEffect()
    {
        if (shieldMaterial == null)
            return;

        if (shieldHitRoutine != null)
            StopCoroutine(shieldHitRoutine);

        shieldHitRoutine = StartCoroutine(ShieldHitRoutine());
    }
    private IEnumerator ShieldHitRoutine()
    {
        float elapsed = 0f;

        while (elapsed < shieldHitDuration)
        {
            elapsed += Time.deltaTime;

            float t = Mathf.Clamp01(elapsed / shieldHitDuration);

            // Starts at 1 and fades toward 0.
            float pulse = 1f - t;

            // Rapidly alternate between red and cyan.
            float flicker = Mathf.Sin(elapsed * shieldFlickerSpeed) * 0.5f + 0.5f;

            Color reactiveColor = Color.Lerp(shieldHurtColor, shieldOnColor, flicker);

            // Fade the color itself toward black near the end.
            Color finalColor = Color.Lerp(reactiveColor, shieldOffColor, t);

            shieldMaterial.SetColor(ShieldColorID, finalColor);
            shieldMaterial.SetFloat(ShieldPulseID, pulse);

            yield return null;
        }

        shieldHitRoutine = null;

        // After the hit animation:
        // keep cyan if charges remain,
        // otherwise turn the shield off.
        if (currentShieldCharges > 0)
        {
            SetShieldMaterial(shieldOnColor, 0f);
        }
        else
        {
            SetShieldMaterial(shieldOffColor, 0f);
        }

        RefreshShieldVisuals();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        SetShieldMaterial(shieldOffColor, 0f);

        if (applyOnAwake)
            ApplyAllStats();
    }

    public void ApplyRuntimeStats()
    {
        if (simpleMove != null)
        {
            simpleMove.maxSpeed = maxSpeed * cargoMaxSpeedMultiplier;
            simpleMove.acceleration = acceleration * cargoAccelerationMultiplier;
            simpleMove.boostMaxSpeed = boostMaxSpeed * cargoBoostMaxSpeedMultiplier;
            simpleMove.boostAccelAdd = boostAccelAdd * cargoBoostAccelAddMultiplier;
        }

        if (BoostManager.Instance != null)
        {
            BoostManager.Instance.SetCapacity(capacity * cargoCapacityMultiplier);
            BoostManager.Instance.SetDrainPerSecond(drainPerSecond * cargoDrainPerSecondMultiplier);
            BoostManager.Instance.SetRegenPerSecond(regenPerSecond * cargoRegenPerSecondMultiplier);
        }

        RefreshAllStatDisplays();
    }

    [ContextMenu("Apply All Stats")]
    public void ApplyAllStats()
    {
        for (int i = 0; i < targets.Count; i++)
        {
            ApplyTarget(targets[i]);
        }
        if (orbitChargeRateText)
            orbitChargeRateText.text = FormatWholeStat(orbitChargeRate);

        if (baseLaunchSpeedText)
            baseLaunchSpeedText.text = FormatWholeStat(baseLaunchSpeed);

        if (shieldChargeText)
            shieldChargeText.text = shieldCharge.ToString("0.##", CultureInfo.InvariantCulture);

        if (packagePlatingText)
            packagePlatingText.text = FormatWholeStat(packagePlating);
    }

    public void ApplyTargetByName(string targetName)
    {
        for (int i = 0; i < targets.Count; i++)
        {
            if (targets[i].targetName == targetName)
            {
                ApplyTarget(targets[i]);
                return;
            }
        }

        Debug.LogWarning($"StatManager: No target found with name '{targetName}'.", this);
    }

    public void SetStatValue(string targetName, string statName, string newValue, bool applyImmediately = true)
    {
        for (int i = 0; i < targets.Count; i++)
        {
            if (targets[i].targetName != targetName)
                continue;

            for (int j = 0; j < targets[i].stats.Count; j++)
            {
                if (targets[i].stats[j].fieldName == statName)
                {
                    targets[i].stats[j].value = newValue;

                    if (applyImmediately)
                        ApplyTarget(targets[i]);
                    else
                        UpdateStatDisplayOnly(targets[i].stats[j]);

                    return;
                }
            }

            Debug.LogWarning($"StatManager: Target '{targetName}' exists, but stat '{statName}' was not found.", this);
            return;
        }

        Debug.LogWarning($"StatManager: No target found with name '{targetName}'.", this);
    }

    private void ApplyTarget(ScriptStatTarget target)
    {
        if (target == null || target.targetScript == null)
        {
            Debug.LogWarning("StatManager: Target or targetScript is null.", this);
            return;
        }

        Type targetType = target.targetScript.GetType();

        for (int i = 0; i < target.stats.Count; i++)
        {
            StatEntry entry = target.stats[i];

            if (string.IsNullOrWhiteSpace(entry.fieldName))
                continue;

            FieldInfo field = targetType.GetField(entry.fieldName, FIELD_FLAGS);

            if (field == null)
            {
                Debug.LogWarning(
                    $"StatManager: Field '{entry.fieldName}' was not found on script '{targetType.Name}'.",
                    target.targetScript
                );
                continue;
            }

            if (TryConvertValue(entry.value, field.FieldType, out object convertedValue))
            {
                field.SetValue(target.targetScript, convertedValue);

                // Read back actual value from the script and display it
                object liveValue = field.GetValue(target.targetScript);
                UpdateStatDisplay(entry, liveValue);
            }
            else
            {
                Debug.LogWarning(
                    $"StatManager: Could not convert value '{entry.value}' to type '{field.FieldType.Name}' " +
                    $"for field '{entry.fieldName}' on script '{targetType.Name}'.",
                    target.targetScript
                );
            }
        }
    }

    private void UpdateStatDisplayOnly(StatEntry entry)
    {
        if (entry == null || entry.valueText == null)
            return;

        entry.valueText.text = $"{entry.value}";
    }

    private void UpdateStatDisplay(StatEntry entry, object liveValue)
    {
        if (entry == null || entry.valueText == null)
            return;

        entry.valueText.text = $"{FormatValue(liveValue, entry)}";
    }

    private string FormatValue(object value, StatEntry entry)
    {
        if (value == null)
            return "null";

        if (value is float f)
            return f.ToString($"F{entry.decimalPlaces}", CultureInfo.InvariantCulture);

        if (value is Vector2 v2)
            return $"({v2.x.ToString($"F{entry.decimalPlaces}", CultureInfo.InvariantCulture)}, " +
                   $"{v2.y.ToString($"F{entry.decimalPlaces}", CultureInfo.InvariantCulture)})";

        if (value is Vector3 v3)
            return $"({v3.x.ToString($"F{entry.decimalPlaces}", CultureInfo.InvariantCulture)}, " +
                   $"{v3.y.ToString($"F{entry.decimalPlaces}", CultureInfo.InvariantCulture)}, " +
                   $"{v3.z.ToString($"F{entry.decimalPlaces}", CultureInfo.InvariantCulture)})";

        return value.ToString();
    }

    private bool TryConvertValue(string rawValue, Type targetType, out object result)
    {
        result = null;

        try
        {
            if (targetType == typeof(string))
            {
                result = rawValue;
                return true;
            }

            if (targetType == typeof(int))
            {
                if (int.TryParse(rawValue, NumberStyles.Any, CultureInfo.InvariantCulture, out int intVal))
                {
                    result = intVal;
                    return true;
                }
                return false;
            }

            if (targetType == typeof(float))
            {
                if (float.TryParse(rawValue, NumberStyles.Any, CultureInfo.InvariantCulture, out float floatVal))
                {
                    result = floatVal;
                    return true;
                }
                return false;
            }

            if (targetType == typeof(bool))
            {
                if (bool.TryParse(rawValue, out bool boolVal))
                {
                    result = boolVal;
                    return true;
                }

                if (rawValue == "0")
                {
                    result = false;
                    return true;
                }
                if (rawValue == "1")
                {
                    result = true;
                    return true;
                }

                return false;
            }

            if (targetType == typeof(Vector2))
            {
                string[] parts = rawValue.Split(',');
                if (parts.Length == 2 &&
                    float.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float x) &&
                    float.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float y))
                {
                    result = new Vector2(x, y);
                    return true;
                }
                return false;
            }

            if (targetType == typeof(Vector3))
            {
                string[] parts = rawValue.Split(',');
                if (parts.Length == 3 &&
                    float.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out float x) &&
                    float.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out float y) &&
                    float.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out float z))
                {
                    result = new Vector3(x, y, z);
                    return true;
                }
                return false;
            }

            if (targetType.IsEnum)
            {
                result = Enum.Parse(targetType, rawValue, true);
                return true;
            }

            result = Convert.ChangeType(rawValue, targetType, CultureInfo.InvariantCulture);
            return true;
        }
        catch
        {
            return false;
        }
    }
    public void RefreshAllStatDisplays()
    {
        for (int i = 0; i < targets.Count; i++)
        {
            ScriptStatTarget target = targets[i];

            if (target == null || target.targetScript == null)
                continue;

            Type targetType = target.targetScript.GetType();

            for (int j = 0; j < target.stats.Count; j++)
            {
                StatEntry entry = target.stats[j];
                if (string.IsNullOrWhiteSpace(entry.fieldName))
                    continue;

                FieldInfo field = targetType.GetField(entry.fieldName, FIELD_FLAGS);
                if (field == null)
                    continue;

                object liveValue = field.GetValue(target.targetScript);
                UpdateStatDisplay(entry, liveValue);
            }
        }
        if (orbitChargeRateText)
            orbitChargeRateText.text = FormatWholeStat(orbitChargeRate);

        if (baseLaunchSpeedText)
            baseLaunchSpeedText.text = FormatWholeStat(baseLaunchSpeed);

        if (shieldChargeText)
            shieldChargeText.text = shieldCharge.ToString("0.##", CultureInfo.InvariantCulture);

        if (packagePlatingText)
            packagePlatingText.text = FormatWholeStat(packagePlating);
    }
    public void ShowModuleHoverPreview(ModuleData module)
    {
        if (module == null)
            return;

        // Start from clean/current values first.
        RefreshAllStatDisplays();

        // Manual stat text hookups
        SetPreviewText(
            orbitChargeRateText,
            orbitChargeRate,
            module.chargeRateBonus,
            module.chargeRateBonus_Percent,
            0,
            false
        );

        SetPreviewText(
            baseLaunchSpeedText,
            baseLaunchSpeed,
            module.baseLaunchSpeedBonus,
            module.baseLaunchSpeedBonus_Percent,
            0,
            false
        );

        // StatEntry / valueText hookups
        SetPreviewForField(
            "maxSpeed",
            maxSpeed,
            module.maxSpeedBonus,
            module.maxSpeedBonus_Percent,
            false
        );

        SetPreviewForField(
            "acceleration",
            acceleration,
            module.accelerationBonus,
            module.accelerationBonus_Percent,
            false
        );

        SetPreviewForField(
            "boostAccelAdd",
            boostAccelAdd,
            module.boostAccelAddBonus,
            module.boostAccelAddBonus_Percent,
            false
        );

        SetPreviewForField(
            "boostMaxSpeed",
            boostMaxSpeed,
            module.boostMaxBonus,
            module.boostMaxBonus_Percent,
            false
        );

        SetPreviewForField(
            "capacity",
            capacity,
            module.capacityBonus,
            module.capacityBonus_Percent,
            false
        );

        // Lower drain is good, so color logic is inverted here.
        SetPreviewForField(
            "drainPerSecond",
            drainPerSecond,
            module.drainPerSecondBonus,
            module.drainPerSecondBonus_Percent,
            true
        );

        SetPreviewForField(
            "regenPerSecond",
            regenPerSecond,
            module.regenPerSecondBonus,
            module.regenPerSecondBonus_Percent,
            false
        );

        SetPreviewText(
            shieldChargeText,
            shieldCharge,
            module.shieldChargeBonus,
            0,
            2,
            false
        );

        SetPreviewText(
            packagePlatingText,
            packagePlating,
            module.packagePlatingBonus,
            0,
            0,
            false
        );
    }

    public void ShowModuleReplacementPreview(ModuleData incomingModule, ModuleData equippedModule)
    {
        if (incomingModule == null)
            return;

        if (equippedModule == null)
        {
            ShowModuleHoverPreview(incomingModule);
            return;
        }

        // Start from clean/current values first.
        RefreshAllStatDisplays();

        SetPreviewText(
            orbitChargeRateText,
            orbitChargeRate,
            incomingModule.chargeRateBonus - equippedModule.chargeRateBonus,
            incomingModule.chargeRateBonus_Percent - equippedModule.chargeRateBonus_Percent,
            0,
            false
        );

        SetPreviewText(
            baseLaunchSpeedText,
            baseLaunchSpeed,
            incomingModule.baseLaunchSpeedBonus - equippedModule.baseLaunchSpeedBonus,
            incomingModule.baseLaunchSpeedBonus_Percent - equippedModule.baseLaunchSpeedBonus_Percent,
            0,
            false
        );

        SetPreviewForField(
            "maxSpeed",
            maxSpeed,
            incomingModule.maxSpeedBonus - equippedModule.maxSpeedBonus,
            incomingModule.maxSpeedBonus_Percent - equippedModule.maxSpeedBonus_Percent,
            false
        );

        SetPreviewForField(
            "acceleration",
            acceleration,
            incomingModule.accelerationBonus - equippedModule.accelerationBonus,
            incomingModule.accelerationBonus_Percent - equippedModule.accelerationBonus_Percent,
            false
        );

        SetPreviewForField(
            "boostAccelAdd",
            boostAccelAdd,
            incomingModule.boostAccelAddBonus - equippedModule.boostAccelAddBonus,
            incomingModule.boostAccelAddBonus_Percent - equippedModule.boostAccelAddBonus_Percent,
            false
        );

        SetPreviewForField(
            "boostMaxSpeed",
            boostMaxSpeed,
            incomingModule.boostMaxBonus - equippedModule.boostMaxBonus,
            incomingModule.boostMaxBonus_Percent - equippedModule.boostMaxBonus_Percent,
            false
        );

        SetPreviewForField(
            "capacity",
            capacity,
            incomingModule.capacityBonus - equippedModule.capacityBonus,
            incomingModule.capacityBonus_Percent - equippedModule.capacityBonus_Percent,
            false
        );

        // Lower drain is good, so color logic is inverted here.
        SetPreviewForField(
            "drainPerSecond",
            drainPerSecond,
            incomingModule.drainPerSecondBonus - equippedModule.drainPerSecondBonus,
            incomingModule.drainPerSecondBonus_Percent - equippedModule.drainPerSecondBonus_Percent,
            true
        );

        SetPreviewForField(
            "regenPerSecond",
            regenPerSecond,
            incomingModule.regenPerSecondBonus - equippedModule.regenPerSecondBonus,
            incomingModule.regenPerSecondBonus_Percent - equippedModule.regenPerSecondBonus_Percent,
            false
        );

        SetPreviewText(
            shieldChargeText,
            shieldCharge,
            incomingModule.shieldChargeBonus - equippedModule.shieldChargeBonus,
            0,
            2,
            false
        );

        SetPreviewText(
            packagePlatingText,
            packagePlating,
            incomingModule.packagePlatingBonus - equippedModule.packagePlatingBonus,
            0,
            0,
            false
        );
    }
    public void HideModuleHoverPreview()
    {
        RefreshAllStatDisplays();
    }

    private void SetPreviewForField(string fieldName, float currentValue, float flatBonus, float percentBonus, bool lowerIsBetter)
    {
        for (int i = 0; i < targets.Count; i++)
        {
            ScriptStatTarget target = targets[i];

            if (target == null)
                continue;

            for (int j = 0; j < target.stats.Count; j++)
            {
                StatEntry entry = target.stats[j];

                if (entry == null || entry.valueText == null)
                    continue;

                if (entry.fieldName != fieldName)
                    continue;

                SetPreviewText(
                    entry.valueText,
                    currentValue,
                    flatBonus,
                    percentBonus,
                    entry.decimalPlaces,
                    lowerIsBetter
                );
            }
        }
    }

    private void SetPreviewText(TMP_Text text, float currentValue, float flatBonus, float percentBonus, int decimalPlaces, bool lowerIsBetter)
    {
        if (text == null)
            return;

        bool hasFlat = !Mathf.Approximately(flatBonus, 0f);
        bool hasPercent = !Mathf.Approximately(percentBonus, 0f);

        if (!hasFlat && !hasPercent)
            return;

        string currentText = currentValue.ToString($"F{decimalPlaces}", CultureInfo.InvariantCulture);
        string previewPrefix = BuildPreviewPrefix(flatBonus, percentBonus, lowerIsBetter);

        text.text = $"{previewPrefix} {currentText}";
    }

    private string BuildPreviewPrefix(float flatBonus, float percentBonus, bool lowerIsBetter)
    {
        List<string> parts = new List<string>();

        if (!Mathf.Approximately(flatBonus, 0f))
            parts.Add(ColorizeModifier(FormatSignedFlat(flatBonus), flatBonus, lowerIsBetter));

        if (!Mathf.Approximately(percentBonus, 0f))
            parts.Add(ColorizeModifier(FormatSignedPercent(percentBonus), percentBonus, lowerIsBetter));

        return string.Join(" ", parts);
    }

    private string FormatSignedFlat(float value)
    {
        return $"{value:+0.##;-0.##;0}";
    }

    private string FormatSignedPercent(float value)
    {
        return $"{value * 100f:+0.#;-0.#;0}%";
    }

    private string ColorizeModifier(string text, float rawValue, bool lowerIsBetter)
    {
        bool isGood = lowerIsBetter ? rawValue < 0f : rawValue > 0f;

        string color = isGood ? "#4DFF88" : "#FF5A5A";

        return $"<color={color}>{text}</color>";
    }
    private string FormatWholeStat(float value)
    {
        return Mathf.RoundToInt(value).ToString(CultureInfo.InvariantCulture);
    }
}

[Serializable]
public class ScriptStatTarget
{
    public string targetName;
    public MonoBehaviour targetScript;
    public List<StatEntry> stats = new List<StatEntry>();
}

[Serializable]
public class StatEntry
{
    public string fieldName;
    public string value;

    [Header("Optional UI Display")]
    public string displayLabel;
    public TMP_Text valueText;
    [Range(0, 4)] public int decimalPlaces = 2;
}