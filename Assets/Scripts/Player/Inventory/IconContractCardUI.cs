using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class IconContractCardUI : MonoBehaviour
{
    [Header("Refs")]
    public TMP_Text DeliveryItemText;
    public TMP_Text TargetStationText;
    public TMP_Text contractDistanceText;
    public TMP_Text contractIntegrityText;
    public TMP_Text contractTimeText;
    [SerializeField] private Image itemIcon;
    [SerializeField] private Sprite fallbackItemIcon;

    [Header("Integrity Sliders")]
    public Image DefaultIntegritySlider;
    public Image OvershieldIntegritySlider;
    public Image DefaultIntegrityDamageSlider;
    public Image OvershieldIntegrityDamageSlider;

    [SerializeField] private float damageHoldTime = 0.25f;
    [Tooltip("Percentage of the full HP bar drained per second by the delayed damage trail.")]
    [SerializeField, Min(0.01f)] private float damageDrainSpeed = 35f;
    [SerializeField] private ParticleSystem damageParticles;

    [Header("Damage Text")]
    [SerializeField] private TMP_Text integrityDamagedText;
    [SerializeField, Min(0f)] private float damageTextPopTime = 0.12f;
    [SerializeField, Min(0f)] private float damageTextHoldTime = 1f;
    [SerializeField, Min(0.01f)] private float damageTextFadeTime = 0.55f;
    [SerializeField, Min(0f)] private float damageTextDrop = 26f;

    [Header("Package Colors")]
    [SerializeField] private Color fallbackPackageColor = Color.white;

    [Header("Fragility Colors")]
    [SerializeField] private Color sturdyColor = new Color32(136, 229, 178, 255);
    [SerializeField] private Color normalColor = Color.white;
    [SerializeField] private Color fragileColor = new Color32(255, 188, 86, 255);
    [SerializeField] private Color delicateColor = new Color32(255, 108, 108, 255);

    private float defaultIntegritySliderFullWidth;
    private float overshieldIntegritySliderFullWidth;
    private float displayedHP;
    private float baseHP;
    private float maxHP;
    private float damageDrainTimer;
    private bool initializedIntegrityDisplay;

    private string currentDeliveryItem;
    private string currentDestinationName;
    private float currentDistance;
    private float currentHP;
    private string currentTimeBonusText = "--:--";
    private Color currentPackageColor = Color.white;

    private Vector2 damageTextOrigin;
    private Vector3 damageTextScale;
    private float damageTextAlpha;
    private float damageTextElapsed = -1f;

    private void Awake()
    {
        if (DefaultIntegritySlider)
            defaultIntegritySliderFullWidth = DefaultIntegritySlider.rectTransform.rect.width;

        if (OvershieldIntegritySlider)
            overshieldIntegritySliderFullWidth = OvershieldIntegritySlider.rectTransform.rect.width;

        if (integrityDamagedText)
        {
            damageTextOrigin = integrityDamagedText.rectTransform.anchoredPosition;
            damageTextScale = integrityDamagedText.rectTransform.localScale;
            damageTextAlpha = integrityDamagedText.alpha;
            HideDamageText();
        }

        currentPackageColor = fallbackPackageColor;
        RefreshPackageColors();
    }

    public void SetItem(ItemDefinition item)
    {
        if (contractIntegrityText)
        {
            var tier = item ? item.Fragility : FragilityTier.Normal;
            contractIntegrityText.color = tier switch
            {
                FragilityTier.Sturdy => sturdyColor,
                FragilityTier.Fragile => fragileColor,
                FragilityTier.Delicate => delicateColor,
                _ => normalColor
            };
        }

        if (!itemIcon && TryGetComponent(out IconContractHelper legacy))
            itemIcon = legacy.TargetImage;

        Sprite icon = item && item.icon ? item.icon : fallbackItemIcon;
        if (itemIcon)
        {
            itemIcon.sprite = icon;
            itemIcon.enabled = icon != null;
        }

        IconContractHelper.ApplyDamagePalette(icon, damageParticles);
    }

    public void SetInfo(
        string deliveryItem,
        string destinationName,
        float distance,
        float remainingHP,
        float itemHP,
        float totalHP,
        string timeBonusText = "--:--",
        Color? packageColor = null)
    {
        currentDeliveryItem = deliveryItem;
        currentDestinationName = destinationName;
        currentDistance = distance;
        currentTimeBonusText = timeBonusText;
        baseHP = itemHP;
        maxHP = totalHP;

        Color newPackageColor = packageColor ?? fallbackPackageColor;
        if (currentPackageColor != newPackageColor)
        {
            currentPackageColor = newPackageColor;
            RefreshPackageColors();
        }

        if (!initializedIntegrityDisplay)
        {
            displayedHP = remainingHP;
            initializedIntegrityDisplay = true;
        }
        else if (remainingHP < currentHP)
        {
            damageDrainTimer = damageHoldTime;
            displayedHP = Mathf.Max(displayedHP, currentHP);
        }
        else if (remainingHP > currentHP)
        {
            displayedHP = remainingHP;
        }

        currentHP = remainingHP;

        RefreshText();
        RefreshIntegritySliders();
    }

    private void RefreshText()
    {
        if (DeliveryItemText)
            DeliveryItemText.text = currentDeliveryItem;

        if (TargetStationText)
            TargetStationText.text = currentDestinationName;

        if (contractDistanceText)
        {
            int displayDistance = Mathf.FloorToInt(currentDistance / 10f) * 10;
            contractDistanceText.text = $"{displayDistance} U";
        }

        if (contractIntegrityText)
            contractIntegrityText.text = $"{FormatHP(currentHP)}/{maxHP:0.##} HP";

        if (contractTimeText)
            contractTimeText.text = $"{currentTimeBonusText}";
    }

    private static string FormatHP(float hp) => hp > 0f && hp < 0.01f ? "<0.01" : hp.ToString("0.##");

    private void RefreshPackageColors()
    {
        // Only the base fill inherits the package color.
        if (DefaultIntegritySlider)
            DefaultIntegritySlider.color = currentPackageColor;
    }

    public void ShowIntegrityDamage(float damageAmount)
    {
        if (damageAmount <= 0f || !isActiveAndEnabled)
            return;

        if (damageParticles)
        {
            damageParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            damageParticles.Play(true);
        }

        if (!integrityDamagedText) return;

        // A second impact replaces the previous number at its original position.
        damageTextElapsed = 0f;
        integrityDamagedText.text = $"-{FormatHP(damageAmount)}";
        integrityDamagedText.gameObject.SetActive(true);
        AnimateDamageText();
    }

    private void AnimateDamageText()
    {
        float fadeStart = damageTextPopTime + damageTextHoldTime;
        float duration = fadeStart + damageTextFadeTime;
        if (damageTextElapsed >= duration)
        {
            HideDamageText();
            return;
        }

        float pop = damageTextPopTime > 0f ? Mathf.Clamp01(damageTextElapsed / damageTextPopTime) : 1f;
        float fade = Mathf.InverseLerp(fadeStart, duration, damageTextElapsed);
        RectTransform rect = integrityDamagedText.rectTransform;
        rect.localScale = damageTextScale * Mathf.SmoothStep(1.25f, 1f, pop);
        rect.anchoredPosition = damageTextOrigin + Vector2.down * (damageTextDrop * damageTextElapsed / duration);
        integrityDamagedText.alpha = damageTextAlpha * (1f - fade);
    }

    private void OnDisable() => HideDamageText();

    private void HideDamageText()
    {
        damageTextElapsed = -1f;
        if (!integrityDamagedText) return;
        integrityDamagedText.gameObject.SetActive(false);
        integrityDamagedText.rectTransform.anchoredPosition = damageTextOrigin;
        integrityDamagedText.rectTransform.localScale = damageTextScale;
        integrityDamagedText.alpha = damageTextAlpha;
    }

    private void Update()
    {
        if (damageTextElapsed >= 0f && integrityDamagedText)
        {
            damageTextElapsed += Time.unscaledDeltaTime;
            AnimateDamageText();
        }

        if (!initializedIntegrityDisplay)
            return;

        if (damageDrainTimer > 0f)
        {
            damageDrainTimer -= Time.deltaTime;
        }
        else if (displayedHP > currentHP)
        {
            displayedHP = Mathf.MoveTowards(displayedHP, currentHP, maxHP * damageDrainSpeed * 0.01f * Time.deltaTime);

            RefreshIntegritySliders();
        }
    }

    private void RefreshIntegritySliders()
    {
        // The item and its plating occupy adjacent portions of the same HP bar.
        float itemEnd = Mathf.Min(currentHP, baseHP);
        SetSegment(DefaultIntegritySlider, defaultIntegritySliderFullWidth, 0f, itemEnd);
        SetSegment(OvershieldIntegritySlider, overshieldIntegritySliderFullWidth, baseHP, currentHP);
        SetSegment(DefaultIntegrityDamageSlider, defaultIntegritySliderFullWidth, itemEnd, Mathf.Min(displayedHP, baseHP));
        SetSegment(OvershieldIntegrityDamageSlider, overshieldIntegritySliderFullWidth, Mathf.Max(baseHP, currentHP), displayedHP);
    }

    private void SetSegment(Image image, float fullWidth, float startHP, float endHP)
    {
        if (!image) return;
        bool visible = endHP > startHP && maxHP > 0f;
        image.gameObject.SetActive(visible);
        if (!visible) return;

        float unitsPerHP = fullWidth / maxHP;
        image.rectTransform.SetInsetAndSizeFromParentEdge(
            RectTransform.Edge.Left, startHP * unitsPerHP, (endHP - startHP) * unitsPerHP);
    }

    public void Clear()
    {
        if (itemIcon)
        {
            itemIcon.sprite = null;
            itemIcon.enabled = false;
        }
        HideDamageText();
        initializedIntegrityDisplay = false;
        damageDrainTimer = 0f;

        if (DeliveryItemText)
            DeliveryItemText.text = "";
        if (TargetStationText)
            TargetStationText.text = "";
        if (contractDistanceText)
            contractDistanceText.text = "";
        if (contractIntegrityText)
            contractIntegrityText.text = "";
        if (contractTimeText)
            contractTimeText.text = "";
    }
}
