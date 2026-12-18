using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UI;

public class IconContractHelper : MonoBehaviour
{
    // Existing prefabs can keep their image assignment until it is moved to IconContractCardUI.
    [SerializeField] private Image targetImage;
    public Image TargetImage => targetImage;

    // Cache just the colors, without keeping an unused texture alive.
    private static readonly ConditionalWeakTable<Texture2D, Color32[]> Palettes = new();

    private static Color32[] BuildPalette(Texture2D texture)
    {
        var counts = new Dictionary<Color32, int>();
        foreach (var pixel in texture.GetPixels32())
        {
            if (pixel.a < 128) continue;
            var color = new Color32(pixel.r, pixel.g, pixel.b, 255);
            counts.TryGetValue(color, out int count);
            counts[color] = count + 1;
        }
        return counts.OrderByDescending(pair => pair.Value).Take(6).Select(pair => pair.Key).ToArray();
    }

    public static void ApplyDamagePalette(Sprite icon, ParticleSystem damageParticles)
    {
        if (!damageParticles || !icon || icon.packed || !icon.texture || !icon.texture.isReadable)
            return;

        // Each delivery icon is imported as its own single-sprite texture.
        Color32[] palette = Palettes.GetValue(icon.texture, BuildPalette);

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
