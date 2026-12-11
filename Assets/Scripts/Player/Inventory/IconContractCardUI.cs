using System.Collections;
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

    [Header("Integrity Sliders")]
    public Image DefaultIntegritySlider;
    public Image OvershieldIntegritySlider;
    public Image DefaultIntegrityDamageSlider;
    public Image OvershieldIntegrityDamageSlider;

    [SerializeField] private float damageHoldTime = 0.25f;
    [SerializeField] private float damageDrainSpeed = 35f;
    [SerializeField] private ParticleSystem damageParticles;

    [Header("Damage Text")]
    [SerializeField] private float damageTextHoldTime = 1f;

    [Header("Package Colors")]
    [SerializeField] private Color fallbackPackageColor = Color.white;

    private float defaultIntegritySliderFullWidth;
    private float overshieldIntegritySliderFullWidth;
    private float displayedIntegrity;
    private float damageDrainTimer;
    private bool initializedIntegrityDisplay;

    private string currentDeliveryItem;
    private string currentDestinationName;
    private float currentDistance;
    private float currentIntegrity;
    private string currentTimeBonusText = "--:--";
    private Color currentPackageColor = Color.white;

    private string integrityExtraText = "";
    private Coroutine damageTextRoutine;

    private void Awake()
    {
        if (DefaultIntegritySlider)
            defaultIntegritySliderFullWidth = DefaultIntegritySlider.rectTransform.rect.width;

        if (OvershieldIntegritySlider)
            overshieldIntegritySliderFullWidth = OvershieldIntegritySlider.rectTransform.rect.width;

        currentPackageColor = fallbackPackageColor;
        RefreshPackageColors();
    }

    public void SetInfo(
        string deliveryItem,
        string destinationName,
        float distance,
        float integrity,
        string timeBonusText = "--:--",
        Color? packageColor = null)
    {
        currentDeliveryItem = deliveryItem;
        currentDestinationName = destinationName;
        currentDistance = distance;
        currentTimeBonusText = timeBonusText;

        Color newPackageColor = packageColor ?? fallbackPackageColor;
        if (currentPackageColor != newPackageColor)
        {
            currentPackageColor = newPackageColor;
            RefreshPackageColors();
        }

        if (!initializedIntegrityDisplay)
        {
            displayedIntegrity = integrity;
            initializedIntegrityDisplay = true;
        }
        else if (integrity < currentIntegrity)
        {
            damageDrainTimer = damageHoldTime;
            displayedIntegrity = Mathf.Max(displayedIntegrity, currentIntegrity);
        }
        else if (integrity > currentIntegrity)
        {
            displayedIntegrity = integrity;
        }

        currentIntegrity = integrity;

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
            contractIntegrityText.text = $"{currentIntegrity:0}%{integrityExtraText}";

        if (contractTimeText)
            contractTimeText.text = $"{currentTimeBonusText}";
    }

    private void RefreshPackageColors()
    {
        // Only the base fill inherits the package color.
        if (DefaultIntegritySlider)
            DefaultIntegritySlider.color = currentPackageColor;
    }

    public void ShowIntegrityDamage(float damageAmount)
    {
        if (damageAmount <= 0f)
            return;

        if (damageParticles)
        {
            damageParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            damageParticles.Play(true);
        }

        if (damageTextRoutine != null)
            StopCoroutine(damageTextRoutine);

        integrityExtraText = $" -{damageAmount:0}%";
        RefreshText();

        damageTextRoutine = StartCoroutine(ClearDamageTextAfterDelay());
    }

    private IEnumerator ClearDamageTextAfterDelay()
    {
        yield return new WaitForSeconds(damageTextHoldTime);

        integrityExtraText = "";
        RefreshText();
        damageTextRoutine = null;
    }

    private void Update()
    {
        if (!initializedIntegrityDisplay)
            return;

        if (damageDrainTimer > 0f)
        {
            damageDrainTimer -= Time.deltaTime;
        }
        else if (displayedIntegrity > currentIntegrity)
        {
            displayedIntegrity = Mathf.MoveTowards(
                displayedIntegrity,
                currentIntegrity,
                damageDrainSpeed * Time.deltaTime
            );

            RefreshIntegritySliders();
        }
    }

    private void RefreshIntegritySliders()
    {
        float currentDefault = Mathf.Clamp(currentIntegrity, 0f, 100f);
        float shownDefault = Mathf.Clamp(displayedIntegrity, 0f, 100f);

        float currentOvershield = Mathf.Clamp(currentIntegrity - 100f, 0f, 100f);
        float shownOvershield = Mathf.Clamp(displayedIntegrity - 100f, 0f, 100f);

        SetBar(DefaultIntegritySlider, defaultIntegritySliderFullWidth, currentDefault / 100f);
        SetBar(OvershieldIntegritySlider, overshieldIntegritySliderFullWidth, currentOvershield / 100f);

        SetDamageBar(DefaultIntegrityDamageSlider, defaultIntegritySliderFullWidth, currentDefault, shownDefault);
        SetDamageBar(OvershieldIntegrityDamageSlider, overshieldIntegritySliderFullWidth, currentOvershield, shownOvershield);
    }

    private void SetBar(Image image, float fullWidth, float fill01)
    {
        if (!image)
            return;

        fill01 = Mathf.Clamp01(fill01);
        image.gameObject.SetActive(fill01 > 0f);
        image.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, fullWidth * fill01);
    }

    private void SetDamageBar(Image image, float fullWidth, float currentValue, float displayedValue)
    {
        if (!image)
            return;

        float damageValue = Mathf.Max(0f, displayedValue - currentValue);
        bool showDamage = damageValue > 0.01f;
        image.gameObject.SetActive(showDamage);

        if (!showDamage)
            return;

        float currentWidth = fullWidth * Mathf.Clamp01(currentValue / 100f);
        float damageWidth = fullWidth * Mathf.Clamp01(damageValue / 100f);

        image.rectTransform.anchoredPosition = new Vector2(
            currentWidth,
            image.rectTransform.anchoredPosition.y
        );

        image.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, damageWidth);
    }

    public void Clear()
    {
        if (damageTextRoutine != null)
        {
            StopCoroutine(damageTextRoutine);
            damageTextRoutine = null;
        }

        integrityExtraText = "";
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