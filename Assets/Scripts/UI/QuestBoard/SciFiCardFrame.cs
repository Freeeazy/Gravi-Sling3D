using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Procedural sci-fi card frame for UGUI (the QuestBoard mockup's ".card" look):
/// gradient fill, thin outline, chamfered top-right corner with a thicker accent line on the diagonal.
/// It is a Graphic, so it rebuilds itself whenever the RectTransform resizes or an inspector value
/// changes (also in edit mode). No sprites or 9-slicing needed.
/// Put it on the card's background object (first child, or the card root) and lay content on top.
/// </summary>
[AddComponentMenu("UI/Gravi-Sling/Sci-Fi Card Frame")]
[RequireComponent(typeof(CanvasRenderer))]
public class SciFiCardFrame : MaskableGraphic
{
    [System.Flags]
    public enum Corner { None = 0, TopLeft = 1, TopRight = 2, BottomRight = 4, BottomLeft = 8 }

    [Header("Shape")]
    [Tooltip("Which corners get the 45 degree cut.")]
    public Corner chamferedCorners = Corner.TopRight;
    [Tooltip("Size of the corner cut, in canvas units (mockup: 14).")]
    [Min(0f)] public float chamferSize = 14f;

    [Header("Fill")]
    public bool drawFill = true;
    public Color fillColorA = Hex(0x193333);
    public Color fillColorB = Hex(0x102326);
    [Tooltip("CSS-style gradient angle: 0 = toward top, 90 = toward right (mockup: 120).")]
    public float gradientAngle = 120f;
    [Tooltip("Where Color B is fully reached along the gradient, 0-1 (mockup: 0.8).")]
    [Range(0.05f, 1f)] public float gradientEnd = 0.8f;

    [Header("Outline")]
    [Min(0f)] public float outlineThickness = 1f;
    public Color outlineColor = Hex(0x40605C);

    [Header("Corner Accent")]
    [Tooltip("Thickness of the line along each chamfer (the thicker 'divot').")]
    [Min(0f)] public float accentThickness = 2f;
    public Color accentColor = Hex(0x64847C);

    [Header("Highlight (hover / selected)")]
    [Tooltip("Swap to the highlight colors. Toggle from code or with SciFiCardHighlight.")]
    [SerializeField] bool highlighted;
    public Color highlightFill = Hex(0x224339);
    public Color highlightOutline = Hex(0x85F7AB);
    public Color highlightAccent = Hex(0x85F7AB);

    public bool Highlighted
    {
        get { return highlighted; }
        set { if (highlighted == value) return; highlighted = value; SetVerticesDirty(); }
    }

    /// <summary>Call after changing fields from code at runtime.</summary>
    public void Refresh() { SetVerticesDirty(); }

    // Outer outline (clockwise from bottom-left), the inner edge of the border, and per-edge info.
    static readonly Vector2[] s_outer = new Vector2[8];
    static readonly Vector2[] s_inner = new Vector2[8];
    static readonly bool[] s_isChamferEdge = new bool[8];

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        if (r.width <= 0f || r.height <= 0f) return;

        int n = BuildOutline(r);

        // Inner polygon: every edge moved inward by its own thickness (outline or accent).
        float maxInset = Mathf.Min(r.width, r.height) * 0.5f;
        for (int i = 0; i < n; i++)
        {
            int prev = (i + n - 1) % n;
            float tPrev = Mathf.Min(EdgeThickness(prev), maxInset);
            float tCur = Mathf.Min(EdgeThickness(i), maxInset);
            s_inner[i] = OffsetCorner(s_outer[prev], s_outer[i], s_outer[(i + 1) % n], tPrev, tCur);
        }

        Color fillA = highlighted ? highlightFill : fillColorA;
        Color fillB = highlighted ? highlightFill : fillColorB;
        Color line = highlighted ? highlightOutline : outlineColor;
        Color accent = highlighted ? highlightAccent : accentColor;

        // ---- fill (fan over the inner polygon; it is convex) ----
        if (drawFill)
        {
            Vector2 center = r.center;
            int c = vh.currentVertCount;
            AddVert(vh, center, GradientAt(center, r, fillA, fillB));
            for (int i = 0; i < n; i++) AddVert(vh, s_inner[i], GradientAt(s_inner[i], r, fillA, fillB));
            for (int i = 0; i < n; i++) vh.AddTriangle(c, c + 1 + i, c + 1 + (i + 1) % n);
        }

        // ---- border: one quad per edge, between the outer and inner outline ----
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            if (EdgeThickness(i) <= 0f) continue;
            Color col = s_isChamferEdge[i] ? accent : line;
            int b = vh.currentVertCount;
            AddVert(vh, s_outer[i], col);
            AddVert(vh, s_outer[j], col);
            AddVert(vh, s_inner[j], col);
            AddVert(vh, s_inner[i], col);
            vh.AddTriangle(b, b + 1, b + 2);
            vh.AddTriangle(b, b + 2, b + 3);
        }
    }

    float EdgeThickness(int edge) { return s_isChamferEdge[edge] ? accentThickness : outlineThickness; }

    int BuildOutline(Rect r)
    {
        float c = Mathf.Min(chamferSize, Mathf.Min(r.width, r.height) * 0.5f);
        int n = 0;
        // Clockwise in UI space (y up): bottom-left, top-left, top-right, bottom-right.
        n = AddCorner(n, Corner.BottomLeft, new Vector2(r.xMin, r.yMin), new Vector2(r.xMin + c, r.yMin), new Vector2(r.xMin, r.yMin + c), c);
        n = AddCorner(n, Corner.TopLeft, new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMax - c), new Vector2(r.xMin + c, r.yMax), c);
        n = AddCorner(n, Corner.TopRight, new Vector2(r.xMax, r.yMax), new Vector2(r.xMax - c, r.yMax), new Vector2(r.xMax, r.yMax - c), c);
        n = AddCorner(n, Corner.BottomRight, new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMin + c), new Vector2(r.xMax - c, r.yMin), c);
        return n;
    }

    // Adds either the plain corner or the two ends of its cut; the edge between those two ends is a chamfer edge.
    int AddCorner(int n, Corner which, Vector2 corner, Vector2 cutStart, Vector2 cutEnd, float c)
    {
        if ((chamferedCorners & which) != 0 && c > 0.01f)
        {
            s_outer[n] = cutStart; s_isChamferEdge[n] = true; n++;
            s_outer[n] = cutEnd; s_isChamferEdge[n] = false; n++;
        }
        else
        {
            s_outer[n] = corner; s_isChamferEdge[n] = false; n++;
        }
        return n;
    }

    // Intersection of the two neighbouring edges after moving each inward (to the right of a clockwise edge).
    static Vector2 OffsetCorner(Vector2 a, Vector2 b, Vector2 c, float tAB, float tBC)
    {
        Vector2 d1 = (b - a).normalized, d2 = (c - b).normalized;
        Vector2 n1 = new Vector2(d1.y, -d1.x), n2 = new Vector2(d2.y, -d2.x); // inward for clockwise winding
        Vector2 p1 = b + n1 * tAB, p2 = b + n2 * tBC;
        float den = d1.x * d2.y - d1.y * d2.x;
        if (Mathf.Abs(den) < 1e-5f) return p1;
        float s = ((p2.x - p1.x) * d2.y - (p2.y - p1.y) * d2.x) / den;
        return p1 + d1 * s;
    }

    Color GradientAt(Vector2 p, Rect r, Color a, Color b)
    {
        // CSS linear-gradient: angle 0 points up, 90 right; the line spans the whole box.
        float rad = gradientAngle * Mathf.Deg2Rad;
        Vector2 dir = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad));
        float len = Mathf.Abs(r.width * dir.x) + Mathf.Abs(r.height * dir.y);
        float t = 0.5f + Vector2.Dot(p - r.center, dir) / Mathf.Max(len, 0.0001f);
        return Color.Lerp(a, b, Mathf.Clamp01(t / gradientEnd));
    }

    void AddVert(VertexHelper vh, Vector2 p, Color c)
    {
        UIVertex v = UIVertex.simpleVert;
        v.position = p;
        v.color = c * color; // Graphic.color still tints/fades the whole card
        vh.AddVert(v);
    }

    static Color Hex(int rgb)
    {
        return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
    }

    /// <summary>Clicks/hover ignore the cut-off corner.</summary>
    public override bool Raycast(Vector2 sp, Camera eventCamera)
    {
        if (!base.Raycast(sp, eventCamera)) return false;
        if (chamferedCorners == Corner.None) return true;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, sp, eventCamera, out Vector2 local)) return true;
        Rect r = GetPixelAdjustedRect();
        float c = Mathf.Min(chamferSize, Mathf.Min(r.width, r.height) * 0.5f);
        if ((chamferedCorners & Corner.TopRight) != 0 && (r.xMax - local.x) + (r.yMax - local.y) < c) return false;
        if ((chamferedCorners & Corner.TopLeft) != 0 && (local.x - r.xMin) + (r.yMax - local.y) < c) return false;
        if ((chamferedCorners & Corner.BottomRight) != 0 && (r.xMax - local.x) + (local.y - r.yMin) < c) return false;
        if ((chamferedCorners & Corner.BottomLeft) != 0 && (local.x - r.xMin) + (local.y - r.yMin) < c) return false;
        return true;
    }
}
