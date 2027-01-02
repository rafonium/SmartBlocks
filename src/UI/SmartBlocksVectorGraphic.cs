using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SmartBlocks.UI
{
    public enum SmartBlocksGlyph
    {
        None = 0,
        Dot = 1,
        DotHollow = 2,
        Check = 3,
        ChevronDown = 4,
        ArrowUp = 5,
        ArrowDown = 6,
        Cross = 7,
        Plus = 8,
        Minus = 9,
        Crosshair = 10,
        Warning = 11,
        ListLines = 12
    }

    public enum GlyphAnchor
    {
        Center = 0,
        Left = 1,
        Right = 2
    }

    /// <summary>
    /// Resolution-independent pure-vector MaskableGraphic matching VectorHUD's VectorRectGraphic:
    /// matte panels, uniform 1 px hairline seams, progress fills, and pure-vector UI glyphs
    /// (zero reliance on missing Unicode characters in KSP's LiberationSans TMPFont, zero GC in OnPopulateMesh).
    /// </summary>
    public sealed class SmartBlocksVectorGraphic : MaskableGraphic
    {
        public Color FillColor = SmartBlocksTheme.PanelBg;
        public Color BorderColor = Color.clear;
        public float BorderThickness = 1f;

        public bool BorderTop = true;
        public bool BorderBottom = true;
        public bool BorderLeft = true;
        public bool BorderRight = true;

        // Optional horizontal progress fill (0..1)
        public bool UseProgressFill;
        public float ProgressStart;
        public float ProgressEnd;
        public Color ProgressColor = SmartBlocksTheme.Amber;

        // Optional pure-vector glyph rendered directly into the same graphic mesh
        public SmartBlocksGlyph Glyph = SmartBlocksGlyph.None;
        public GlyphAnchor GlyphAlign = GlyphAnchor.Center;
        public float GlyphInset = 9f;
        public Color GlyphColor = SmartBlocksTheme.Fg2;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 0.1f || r.height <= 0.1f) return;

            if (FillColor.a > 0.001f)
                AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, FillColor);

            if (UseProgressFill)
            {
                float s = Mathf.Clamp01(ProgressStart);
                float e = Mathf.Clamp01(ProgressEnd);
                if (e > s + 0.001f)
                {
                    float x0 = Mathf.Lerp(r.xMin, r.xMax, s);
                    float x1 = Mathf.Lerp(r.xMin, r.xMax, e);
                    AddQuad(vh, x0, r.yMin, x1, r.yMax, ProgressColor);
                }
            }

            float t = BorderThickness;
            if (t > 0.01f && BorderColor.a > 0.001f)
            {
                if (BorderTop)    AddQuad(vh, r.xMin, r.yMax - t, r.xMax, r.yMax, BorderColor);
                if (BorderBottom) AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMin + t, BorderColor);
                if (BorderLeft)   AddQuad(vh, r.xMin, r.yMin, r.xMin + t, r.yMax, BorderColor);
                if (BorderRight)  AddQuad(vh, r.xMax - t, r.yMin, r.xMax, r.yMax, BorderColor);
            }

            if (Glyph != SmartBlocksGlyph.None && GlyphColor.a > 0.001f)
                DrawGlyph(vh, r);
        }

        private void DrawGlyph(VertexHelper vh, Rect r)
        {
            float cx = r.center.x;
            if (GlyphAlign == GlyphAnchor.Left) cx = r.xMin + GlyphInset;
            else if (GlyphAlign == GlyphAnchor.Right) cx = r.xMax - GlyphInset;

            Vector2 c = new Vector2(cx, r.center.y);
            float s = Mathf.Min(r.width, r.height) * 0.5f;

            switch (Glyph)
            {
                case SmartBlocksGlyph.Dot:
                {
                    float rad = Mathf.Clamp(s * 0.44f, 2.2f, 3.2f);
                    DrawFilledOctagon(vh, c, rad, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.DotHollow:
                {
                    float rad = Mathf.Clamp(s * 0.44f, 2.4f, 3.3f);
                    DrawRing(vh, c, rad, 1.15f, 10, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.Check:
                {
                    float u = Mathf.Clamp(s * 0.52f, 3.2f, 4.6f);
                    Vector2 p0 = c + new Vector2(-u * 0.90f, -u * 0.05f);
                    Vector2 p1 = c + new Vector2(-u * 0.20f, -u * 0.72f);
                    Vector2 p2 = c + new Vector2(u * 0.95f, u * 0.65f);
                    AddLine(vh, p0, p1, 1.55f, GlyphColor);
                    AddLine(vh, p1, p2, 1.55f, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.ChevronDown:
                {
                    float w = 3.2f;
                    float h = 1.9f;
                    AddLine(vh, c + new Vector2(-w, h), c + new Vector2(0f, -h), 1.3f, GlyphColor);
                    AddLine(vh, c + new Vector2(0f, -h), c + new Vector2(w, h), 1.3f, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.ArrowUp:
                {
                    float w = 3.2f;
                    float h = 2.0f;
                    AddLine(vh, c + new Vector2(-w, -h), c + new Vector2(0f, h), 1.35f, GlyphColor);
                    AddLine(vh, c + new Vector2(0f, h), c + new Vector2(w, -h), 1.35f, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.ArrowDown:
                {
                    float w = 3.2f;
                    float h = 2.0f;
                    AddLine(vh, c + new Vector2(-w, h), c + new Vector2(0f, -h), 1.35f, GlyphColor);
                    AddLine(vh, c + new Vector2(0f, -h), c + new Vector2(w, h), 1.35f, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.Cross:
                {
                    float u = Mathf.Clamp(s * 0.36f, 2.8f, 3.8f);
                    AddLine(vh, c + new Vector2(-u, -u), c + new Vector2(u, u), 1.35f, GlyphColor);
                    AddLine(vh, c + new Vector2(-u, u), c + new Vector2(u, -u), 1.35f, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.Plus:
                {
                    float u = Mathf.Clamp(s * 0.38f, 3.0f, 3.8f);
                    AddQuad(vh, c.x - u, c.y - 0.65f, c.x + u, c.y + 0.65f, GlyphColor);
                    AddQuad(vh, c.x - 0.65f, c.y - u, c.x + 0.65f, c.y + u, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.Minus:
                {
                    float u = Mathf.Clamp(s * 0.38f, 3.0f, 3.8f);
                    AddQuad(vh, c.x - u, c.y - 0.65f, c.x + u, c.y + 0.65f, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.Crosshair:
                {
                    float rad = 3.6f;
                    float tick = 5.4f;
                    DrawRing(vh, c, rad, 1.1f, 12, GlyphColor);
                    AddQuad(vh, c.x - tick, c.y - 0.55f, c.x - 2.2f, c.y + 0.55f, GlyphColor);
                    AddQuad(vh, c.x + 2.2f, c.y - 0.55f, c.x + tick, c.y + 0.55f, GlyphColor);
                    AddQuad(vh, c.x - 0.55f, c.y - tick, c.x + 0.55f, c.y - 2.2f, GlyphColor);
                    AddQuad(vh, c.x - 0.55f, c.y + 2.2f, c.x + 0.55f, c.y + tick, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.Warning:
                {
                    AddQuad(vh, c.x - 0.75f, c.y - 0.6f, c.x + 0.75f, c.y + 3.6f, GlyphColor);
                    AddQuad(vh, c.x - 0.85f, c.y - 3.6f, c.x + 0.85f, c.y - 2.0f, GlyphColor);
                    break;
                }
                case SmartBlocksGlyph.ListLines:
                {
                    float hw = 3.8f;
                    AddQuad(vh, c.x - hw, c.y + 2.3f, c.x + hw, c.y + 3.4f, GlyphColor);
                    AddQuad(vh, c.x - hw, c.y - 0.55f, c.x + hw, c.y + 0.55f, GlyphColor);
                    AddQuad(vh, c.x - hw, c.y - 3.4f, c.x + hw, c.y - 2.3f, GlyphColor);
                    break;
                }
            }
        }

        private static void DrawFilledOctagon(VertexHelper vh, Vector2 center, float radius, Color col)
        {
            const int segs = 8;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                Vector2 p0 = center + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius;
                Vector2 p1 = center + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius;
                AddTriangle(vh, center, p0, p1, col);
            }
        }

        private static void DrawRing(VertexHelper vh, Vector2 center, float radius, float width, int segments, Color col)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = (i / (float)segments) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segments) * Mathf.PI * 2f;
                AddLine(vh,
                    center + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius,
                    center + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius,
                    width, col);
            }
        }

        public static void AddTriangle(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color col)
        {
            int idx = vh.currentVertCount;
            Color32 c32 = col;
            vh.AddVert(new Vector3(a.x, a.y, 0f), c32, Vector2.zero);
            vh.AddVert(new Vector3(b.x, b.y, 0f), c32, Vector2.zero);
            vh.AddVert(new Vector3(c.x, c.y, 0f), c32, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
        }

        public static void AddQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color col)
        {
            int idx = vh.currentVertCount;
            Color32 c = col;
            vh.AddVert(new Vector3(x0, y0, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(x0, y1, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(x1, y1, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(x1, y0, 0f), c, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }

        public static void AddLine(VertexHelper vh, Vector2 a, Vector2 b, float width, Color col)
        {
            Vector2 dir = b - a;
            float len = dir.magnitude;
            if (len < 0.001f) return;
            Vector2 n = new Vector2(-dir.y / len, dir.x / len) * (width * 0.5f);
            int idx = vh.currentVertCount;
            Color32 c = col;
            vh.AddVert(new Vector3(a.x - n.x, a.y - n.y, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(a.x + n.x, a.y + n.y, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(b.x + n.x, b.y + n.y, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(b.x - n.x, b.y - n.y, 0f), c, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }
    }

    /// <summary>
    /// Zero-allocation hover tint controller for VectorHUD-native buttons and rows.
    /// </summary>
    public sealed class VectorHoverFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public SmartBlocksVectorGraphic Target;
        public TMPro.TextMeshProUGUI Label;

        public Color NormalFill;
        public Color NormalBorder;
        public Color NormalText;
        public Color NormalGlyph;

        public Color HoverFill;
        public Color HoverBorder;
        public Color HoverText;
        public Color HoverGlyph;

        public System.Action OnEnterExtra;
        public System.Action OnExitExtra;

        private bool _hovered;

        public void SetColors(
            Color normalFill, Color normalBorder, Color normalText,
            Color hoverFill, Color hoverBorder, Color hoverText,
            Color? normalGlyph = null, Color? hoverGlyph = null)
        {
            NormalFill = normalFill;
            NormalBorder = normalBorder;
            NormalText = normalText;
            NormalGlyph = normalGlyph ?? normalText;

            HoverFill = hoverFill;
            HoverBorder = hoverBorder;
            HoverText = hoverText;
            HoverGlyph = hoverGlyph ?? hoverText;

            Apply();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            Apply();
            OnEnterExtra?.Invoke();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            Apply();
            OnExitExtra?.Invoke();
        }

        private void OnDisable()
        {
            if (_hovered)
            {
                _hovered = false;
                Apply();
                OnExitExtra?.Invoke();
            }
        }

        private void Apply()
        {
            if (Target != null)
            {
                Target.FillColor = _hovered ? HoverFill : NormalFill;
                Target.BorderColor = _hovered ? HoverBorder : NormalBorder;
                if (Target.Glyph != SmartBlocksGlyph.None)
                    Target.GlyphColor = _hovered ? HoverGlyph : NormalGlyph;
                Target.SetVerticesDirty();
            }
            if (Label != null)
                Label.color = _hovered ? HoverText : NormalText;
        }
    }

    /// <summary>
    /// Highlights a TMP_InputField bottom underline with VectorHUD Cyan (#38BDF8) while focused.
    /// </summary>
    public sealed class InputFocusBorder : MonoBehaviour, ISelectHandler, IDeselectHandler
    {
        public SmartBlocksVectorGraphic Bg;
        public Color NormalBorder = Color.clear;
        public Color FocusBorder = SmartBlocksTheme.Accent;

        public void OnSelect(BaseEventData eventData)
        {
            if (Bg != null)
            {
                Bg.BorderColor = FocusBorder;
                Bg.SetVerticesDirty();
            }
        }

        public void OnDeselect(BaseEventData eventData)
        {
            if (Bg != null)
            {
                Bg.BorderColor = NormalBorder;
                Bg.SetVerticesDirty();
            }
        }

        private void OnDisable()
        {
            if (Bg != null)
            {
                Bg.BorderColor = NormalBorder;
                Bg.SetVerticesDirty();
            }
        }
    }
}
