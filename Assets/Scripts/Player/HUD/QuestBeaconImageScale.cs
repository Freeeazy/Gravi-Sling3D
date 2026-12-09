using UnityEngine;
using UnityEngine.UI;

[AddComponentMenu("")]
public sealed class QuestBeaconImageScale : BaseMeshEffect
{
    private float _scale = 1f;

    internal static float EvaluateLockScale(float elapsed)
    {
        const float snapEnd = 0.12f;
        const float reboundEnd = 0.22f;
        const float acquisitionEnd = 0.40f;

        if (elapsed < snapEnd)
            return Mathf.SmoothStep(1.30f, 0.95f, elapsed / snapEnd);
        if (elapsed < reboundEnd)
            return Mathf.SmoothStep(0.95f, 1.05f, (elapsed - snapEnd) / (reboundEnd - snapEnd));
        if (elapsed < acquisitionEnd)
            return Mathf.SmoothStep(1.05f, 1f, (elapsed - reboundEnd) / (acquisitionEnd - reboundEnd));

        float phase = Mathf.Repeat(elapsed - acquisitionEnd, 1.60f);
        if (phase < 1f)
            return Mathf.Lerp(1f, 1.20f, phase * phase);
        if (phase < 1.12f)
            return Mathf.SmoothStep(1.20f, 0.95f, (phase - 1f) / 0.12f);
        if (phase < 1.22f)
            return Mathf.SmoothStep(0.95f, 1.05f, (phase - 1.12f) / 0.10f);
        return Mathf.SmoothStep(1.05f, 1f, (phase - 1.22f) / 0.18f);
    }

    public void SetScale(float scale)
    {
        if (Mathf.Approximately(_scale, scale))
            return;

        _scale = scale;
        graphic.SetVerticesDirty();
    }

    public override void ModifyMesh(VertexHelper vertices)
    {
        if (!IsActive() || Mathf.Approximately(_scale, 1f))
            return;

        Vector3 center = graphic.rectTransform.rect.center;
        var vertex = new UIVertex();
        for (int i = 0; i < vertices.currentVertCount; i++)
        {
            vertices.PopulateUIVertex(ref vertex, i);
            vertex.position = center + (vertex.position - center) * _scale;
            vertices.SetUIVertex(vertex, i);
        }
    }
}
