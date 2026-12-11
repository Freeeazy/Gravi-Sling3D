using UnityEngine;
using UnityEngine.UI;
using System.Linq;

public class IconContractHelper : MonoBehaviour
{
    private const string DeliveryIconPath = "DeliveryItemIcons";
    private static Sprite[] deliveryIcons;

    [SerializeField] private Image targetImage;
    [SerializeField] private ParticleSystem damageParticles;

    private void Awake()
    {
        if (!targetImage)
            return;

        deliveryIcons ??= Resources.LoadAll<Sprite>(DeliveryIconPath);
        if (deliveryIcons.Length == 0)
        {
            Debug.LogWarning($"No sprites found in Resources/{DeliveryIconPath}.", this);
            return;
        }

        targetImage.sprite = deliveryIcons[Random.Range(0, deliveryIcons.Length)];

        ApplyDamagePalette(targetImage.sprite);
    }

    private void ApplyDamagePalette(Sprite icon)
    {
        if (!damageParticles || !icon.texture.isReadable)
            return;

        // Each delivery icon is imported as its own single-sprite texture.
        Color32[] palette = icon.texture.GetPixels32()
            .Where(pixel => pixel.a >= 128)
            .GroupBy(pixel => new Color32(pixel.r, pixel.g, pixel.b, 255))
            .OrderByDescending(group => group.Count())
            .Take(6)
            .Select(group => group.Key)
            .ToArray();

        if (palette.Length == 0)
            return;

        var main = damageParticles.main;
        if (palette.Length == 1)
        {
            main.startColor = new ParticleSystem.MinMaxGradient(palette[0]);
            return;
        }

        var colorKeys = new GradientColorKey[palette.Length];
        for (int i = 0; i < palette.Length; i++)
        {
            // Divide the gradient into equally sized bands of solid color.
            colorKeys[i] = new GradientColorKey(palette[i], (i + 1f) / palette.Length);
        }

        var gradient = new Gradient { mode = GradientMode.Fixed };
        gradient.SetKeys(colorKeys, new[]
        {
        new GradientAlphaKey(1f, 0f),
        new GradientAlphaKey(1f, 1f)
    });

        main.startColor = new ParticleSystem.MinMaxGradient(gradient)
        {
            mode = ParticleSystemGradientMode.RandomColor
        };
    }
}
