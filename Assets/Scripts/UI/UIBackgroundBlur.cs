using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// Put this on the overlay root. Its first child should be a stretched RawImage,
// with the sharp popup drawn above it. Enable the root to take a fresh snapshot.
[DisallowMultipleComponent]
[RequireComponent(typeof(CanvasGroup))]
public sealed class UIBackgroundBlur : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RawImage background;
    [SerializeField] private Material blurMaterial;

    [Header("Snapshot")]
    [Tooltip("Radius in screen pixels per blur pass.")]
    [Range(0f, 16f)] [SerializeField] private float blurRadius = 4f;
    [Range(1, 4)] [SerializeField] private int iterations = 2;
    [Range(1, 4)] [SerializeField] private int downsample = 2;
    [Tooltip("Use the alpha channel to adjust how much the background is dimmed.")]
    [SerializeField] private Color overlayColor = new Color32(2, 11, 15, 191);

    [Header("Animation")]
    [Min(0f)] [SerializeField] private float fadeDuration = 0.15f;

    private static readonly int BlurStep = Shader.PropertyToID("_BlurStep");
    private static readonly int OverlayColor = Shader.PropertyToID("_OverlayColor");

    private CanvasGroup group;
    private RenderTexture snapshot;

    public void Show() => gameObject.SetActive(true);
    public void Hide() => gameObject.SetActive(false);

    private void OnEnable()
    {
        group = GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = true;

        if (background)
        {
            // The blur material runs offscreen. uGUI only displays the finished texture.
            background.material = null;
            background.texture = null;
            background.color = overlayColor;
            background.raycastTarget = true;
        }

        StartCoroutine(CaptureAndFade());
    }

    private IEnumerator CaptureAndFade()
    {
        // Capture after the camera and the board UI have both rendered, without the popup.
        yield return new WaitForEndOfFrame();

        if (background && blurMaterial && blurMaterial.shader.isSupported)
        {
            try
            {
                CaptureSnapshot();
                background.texture = snapshot;
                background.color = Color.white;
            }
            catch (System.Exception error)
            {
                ReleaseSnapshot();
                Debug.LogException(error, this);
            }
        }
        else
        {
            Debug.LogWarning("UIBackgroundBlur needs a RawImage and a supported blur material.", this);
        }

        float duration = fadeDuration;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            yield return null;
            elapsed += Time.unscaledDeltaTime;
            group.alpha = Mathf.SmoothStep(0f, 1f, elapsed / duration);
        }

        group.alpha = 1f;
        group.interactable = true;
    }

    private void CaptureSnapshot()
    {
        int width = Mathf.Max(1, Screen.width);
        int height = Mathf.Max(1, Screen.height);
        int divisor = Mathf.Max(1, downsample);
        int w = Mathf.Max(1, width / divisor);
        int h = Mathf.Max(1, height / divisor);
        var previous = RenderTexture.active;
        RenderTexture screen = null;
        RenderTexture scratch = null;
        Material pass = null;

        try
        {
            screen = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            screen.filterMode = FilterMode.Bilinear;
            ScreenCapture.CaptureScreenshotIntoRenderTexture(screen);

            snapshot = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32)
            {
                name = "UI Background Snapshot",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            Graphics.Blit(screen, snapshot);

            scratch = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            scratch.filterMode = FilterMode.Bilinear;
            scratch.wrapMode = TextureWrapMode.Clamp;
            pass = new Material(blurMaterial);

            // Sample offsets are in full-screen UVs, independent of downsampling.
            float step = blurRadius / 4f;
            int count = Mathf.Max(1, iterations);
            for (int i = 0; i < count; i++)
            {
                pass.SetVector(BlurStep, new Vector4(step / width, 0f, 0f, 0f));
                pass.SetColor(OverlayColor, Color.clear);
                Graphics.Blit(snapshot, scratch, pass, 0);

                pass.SetVector(BlurStep, new Vector4(0f, step / height, 0f, 0f));
                pass.SetColor(OverlayColor, i == count - 1 ? overlayColor : Color.clear);
                Graphics.Blit(scratch, snapshot, pass, 0);
            }
        }
        finally
        {
            RenderTexture.active = previous;
            if (screen) RenderTexture.ReleaseTemporary(screen);
            if (scratch) RenderTexture.ReleaseTemporary(scratch);
            if (pass) Destroy(pass);
        }
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        if (group)
        {
            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }
        ReleaseSnapshot();
    }

    private void ReleaseSnapshot()
    {
        if (!snapshot) return;
        if (background && background.texture == snapshot) background.texture = null;
        snapshot.Release();
        Destroy(snapshot);
        snapshot = null;
    }
}
