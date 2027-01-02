using System;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SmartBlocks.UI
{
    /// <summary>
    /// Exact VectorHUD Stepped Matte Tactical Aerospace design tokens & uGUI factories
    /// (aligned 1:1 with VectorHUD/DESIGN_GUIDE.md & VectorResources.cs).
    /// </summary>
    public static class SmartBlocksTheme
    {
        // Borderless Stepped Matte Tactical Aerospace Palette (identical to VectorHUD)
        public static readonly Color PopupBg     = new Color(0.055f, 0.071f, 0.094f, 0.98f); // #0E1218 @ 98%
        public static readonly Color PanelBg     = new Color(0.039f, 0.047f, 0.063f, 0.94f); // #0A0C10 @ 94%
        public static readonly Color WingBg      = new Color(0.027f, 0.035f, 0.051f, 0.96f); // #07090D @ 96%
        public static readonly Color Surface1    = new Color(0.075f, 0.094f, 0.133f, 1.00f); // #131822
        public static readonly Color CardTop     = new Color(0.090f, 0.114f, 0.161f, 1.00f); // #171D29 (two-tone card header)
        public static readonly Color Surface2    = new Color(0.110f, 0.141f, 0.196f, 1.00f); // #1C2432
        public static readonly Color WellBg      = new Color(0.020f, 0.027f, 0.039f, 1.00f); // #05070A

        public static readonly Color Line        = new Color(1.00f, 1.00f, 1.00f, 0.13f);
        public static readonly Color LineSoft    = new Color(1.00f, 1.00f, 1.00f, 0.06f);
        public static readonly Color LineStrong  = new Color(1.00f, 1.00f, 1.00f, 0.25f);

        public static readonly Color Fg          = new Color(0.957f, 0.969f, 0.980f, 1.00f); // #F4F7FA
        public static readonly Color Fg2         = new Color(0.722f, 0.761f, 0.816f, 1.00f); // #B8C2D0
        public static readonly Color FgMuted     = new Color(0.435f, 0.482f, 0.549f, 1.00f); // #6F7B8C
        public static readonly Color FgDim       = new Color(0.275f, 0.314f, 0.373f, 1.00f); // #46505F

        public static readonly Color Accent      = new Color(0.220f, 0.741f, 0.973f, 1.00f); // #38BDF8
        public static readonly Color AccentFill  = new Color(0.220f, 0.741f, 0.973f, 0.19f);
        public static readonly Color AccentHover = new Color(0.220f, 0.741f, 0.973f, 0.28f);
        public static readonly Color AccentLine  = new Color(0.220f, 0.741f, 0.973f, 0.55f);

        public static readonly Color Amber       = new Color(0.961f, 0.620f, 0.043f, 1.00f); // #F59E0B
        public static readonly Color AmberFill   = new Color(0.961f, 0.620f, 0.043f, 0.19f);
        public static readonly Color AmberHover  = new Color(0.961f, 0.620f, 0.043f, 0.28f);
        public static readonly Color AmberLine   = new Color(0.961f, 0.620f, 0.043f, 0.55f);

        public static readonly Color Ok          = new Color(0.133f, 0.773f, 0.369f, 1.00f); // #22C55E
        public static readonly Color OkFill      = new Color(0.133f, 0.773f, 0.369f, 0.19f);
        public static readonly Color OkHover     = new Color(0.133f, 0.773f, 0.369f, 0.28f);
        public static readonly Color OkLine      = new Color(0.133f, 0.773f, 0.369f, 0.55f);

        public static readonly Color Danger      = new Color(0.937f, 0.267f, 0.267f, 1.00f); // #EF4444
        public static readonly Color DangerFill  = new Color(0.937f, 0.267f, 0.267f, 0.20f);
        public static readonly Color DangerHover = new Color(0.937f, 0.267f, 0.267f, 0.30f);
        public static readonly Color DangerLine  = new Color(0.937f, 0.267f, 0.267f, 0.55f);
        public static readonly Color DangerMuted = new Color(0.840f, 0.440f, 0.440f, 1.00f);

        public static readonly Color Radial      = new Color(0.024f, 0.714f, 0.831f, 1.00f); // #06B6D4

        // Calibrated global TMPro typographic scale (identical to VectorHUD)
        public const float FontScale = 1.24f;

        private static TMP_FontAsset _font;
        private static readonly TMP_InputField.OnChangeEvent DummyOnChange = new TMP_InputField.OnChangeEvent();
        private static readonly FieldInfo FAlignConverted =
            typeof(TMP_Text).GetField("m_isAlignmentEnumConverted",
                BindingFlags.NonPublic | BindingFlags.Instance);

        public static TMP_FontAsset Font
        {
            get
            {
                if (_font == null)
                {
                    _font = UISkinManager.TMPFont;
                    if (_font == null)
                        _font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
                }
                return _font;
            }
        }

        public static void SetInputTextQuiet(TMP_InputField inp, string value)
        {
            if (inp == null || inp.text == value) return;
            var prev = inp.onValueChanged;
            inp.onValueChanged = DummyOnChange;
            inp.text = value;
            inp.onValueChanged = prev;
        }

        public static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            go.transform.SetParent(parent, false);
            return go;
        }

        public static SmartBlocksVectorGraphic CreatePanel(
            string name, Transform parent, Color fill, Color border, float borderWidth = 1f, bool raycast = false)
        {
            var go = CreateUIObject(name, parent);
            var g = go.AddComponent<SmartBlocksVectorGraphic>();
            g.FillColor = fill;
            g.BorderColor = border;
            g.BorderThickness = borderWidth;
            g.raycastTarget = raycast;
            return g;
        }

        public static TextMeshProUGUI CreateText(
            string name, Transform parent, string text, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.Left, FontStyles style = FontStyles.Normal,
            bool useEllipsis = false)
        {
            var go = CreateUIObject(name, parent);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            // KSP 1.12 TMPro fix: prevent deferred Awake() under inactive parent from clobbering alignment enum
            FAlignConverted?.SetValue(tmp, true);
            if (Font != null) tmp.font = Font;
            tmp.text = text;
            tmp.fontSize = size * FontScale;
            tmp.color = color;
            tmp.alignment = align;
            tmp.fontStyle = style;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = useEllipsis ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
            tmp.margin = Vector4.zero;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static Button CreateButton(
            string name, Transform parent, string label, float fontSize,
            Action onClick, out SmartBlocksVectorGraphic bg, out TextMeshProUGUI lbl,
            TextAlignmentOptions align = TextAlignmentOptions.Center, FontStyles style = FontStyles.Bold,
            bool useEllipsis = true)
        {
            var go = CreateUIObject(name, parent);
            bg = go.AddComponent<SmartBlocksVectorGraphic>();
            bg.FillColor = Surface1;
            bg.BorderColor = Color.clear;
            bg.BorderThickness = 1f;
            bg.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            lbl = CreateText("Label", go.transform, label, fontSize, Fg2, align, style, useEllipsis);
            bool isLeft = align == TextAlignmentOptions.Left || align == TextAlignmentOptions.MidlineLeft ||
                          align == TextAlignmentOptions.TopLeft || align == TextAlignmentOptions.BottomLeft;
            bool isRight = align == TextAlignmentOptions.Right || align == TextAlignmentOptions.MidlineRight ||
                           align == TextAlignmentOptions.TopRight || align == TextAlignmentOptions.BottomRight;
            Stretch(lbl.rectTransform, isLeft ? 6f : 2f, 0f, isRight ? 6f : 2f, 0f);

            var hover = go.AddComponent<VectorHoverFeedback>();
            hover.Target = bg;
            hover.Label = lbl;
            hover.SetColors(Surface1, Color.clear, Fg2, Surface2, Color.clear, Fg);

            return btn;
        }

        public static Button CreateDropdownButton(
            string name, Transform parent, string label, float fontSize, bool isOpen, bool isError,
            Action onClick, out SmartBlocksVectorGraphic bg, out TextMeshProUGUI lbl)
        {
            var btn = CreateButton(name, parent, label, fontSize, onClick, out bg, out lbl, TextAlignmentOptions.Left, FontStyles.Bold, true);
            Stretch(lbl.rectTransform, 6f, 0f, 15f, 0f);
            bg.Glyph = SmartBlocksGlyph.ChevronDown;
            bg.GlyphAlign = GlyphAnchor.Right;
            bg.GlyphInset = 8f;

            var hover = btn.GetComponent<VectorHoverFeedback>();
            if (isError)
            {
                hover.SetColors(DangerFill, Color.clear, Danger, DangerHover, Color.clear, Fg, Danger, Fg);
            }
            else if (isOpen)
            {
                hover.SetColors(AccentFill, Color.clear, Accent, AccentHover, Color.clear, Fg, Accent, Fg);
            }
            else
            {
                hover.SetColors(Surface1, Color.clear, Fg, Surface2, Color.clear, Fg, FgMuted, Accent);
            }
            return btn;
        }

        public static Button CreateIconButton(
            string name, Transform parent, SmartBlocksGlyph glyph,
            Action onClick, out SmartBlocksVectorGraphic bg,
            Color normalFill, Color normalBorder, Color normalGlyph,
            Color hoverFill, Color hoverBorder, Color hoverGlyph)
        {
            var go = CreateUIObject(name, parent);
            bg = go.AddComponent<SmartBlocksVectorGraphic>();
            bg.FillColor = normalFill;
            bg.BorderColor = Color.clear;
            bg.BorderThickness = 1f;
            bg.Glyph = glyph;
            bg.GlyphAlign = GlyphAnchor.Center;
            bg.GlyphColor = normalGlyph;
            bg.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var hover = go.AddComponent<VectorHoverFeedback>();
            hover.Target = bg;
            hover.SetColors(normalFill, Color.clear, normalGlyph, hoverFill, Color.clear, hoverGlyph, normalGlyph, hoverGlyph);
            return btn;
        }

        public static void StyleButton(
            Button btn,
            Color normalFill, Color normalBorder, Color normalText,
            Color hoverFill, Color hoverBorder, Color hoverText,
            Color? normalGlyph = null, Color? hoverGlyph = null)
        {
            if (btn == null) return;
            var hover = btn.GetComponent<VectorHoverFeedback>();
            if (hover != null)
            {
                hover.SetColors(normalFill, Color.clear, normalText, hoverFill, Color.clear, hoverText, normalGlyph, hoverGlyph);
                return;
            }
            var bg = btn.GetComponent<SmartBlocksVectorGraphic>();
            if (bg != null)
            {
                bg.FillColor = normalFill;
                bg.BorderColor = Color.clear;
                if (bg.Glyph != SmartBlocksGlyph.None)
                    bg.GlyphColor = normalGlyph ?? normalText;
                bg.SetVerticesDirty();
            }
        }

        /// <summary>
        /// Clean direct-keyboard numeric/text TMP_InputField (no spin arrows — DESIGN_GUIDE.md).
        /// Borderless recessed well at rest; 1 px bottom cyan underline only while focused.
        /// </summary>
        public static TMP_InputField CreateInputField(
            string name, Transform parent, string initialText, string placeholder,
            float fontSize, TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard,
            TextAlignmentOptions align = TextAlignmentOptions.Right, int charLimit = 32)
        {
            var go = CreateUIObject(name, parent);
            var bg = go.AddComponent<SmartBlocksVectorGraphic>();
            bg.FillColor = WellBg;
            bg.BorderColor = Color.clear;
            bg.BorderThickness = 1f;
            bg.BorderTop = false;
            bg.BorderLeft = false;
            bg.BorderRight = false;
            bg.BorderBottom = true;
            bg.raycastTarget = true;

            var viewport = CreateUIObject("Viewport", go.transform);
            Stretch(viewport.GetComponent<RectTransform>(), 5f, 0f, 5f, 0f);
            viewport.AddComponent<RectMask2D>();

            var ph = CreateText("Placeholder", viewport.transform, placeholder, fontSize, FgDim, align, FontStyles.Normal, true);
            Stretch(ph.rectTransform);

            var txt = CreateText("Text", viewport.transform, initialText, fontSize, Fg, align, FontStyles.Bold, false);
            Stretch(txt.rectTransform);

            var inp = go.AddComponent<TMP_InputField>();
            inp.textViewport = viewport.GetComponent<RectTransform>();
            inp.textComponent = txt;
            inp.placeholder = ph;
            inp.contentType = contentType;
            inp.characterLimit = charLimit;
            inp.text = initialText;
            inp.caretColor = Accent;
            inp.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.30f);
            inp.caretWidth = 1;

            var fb = go.AddComponent<InputFocusBorder>();
            fb.Bg = bg;
            fb.NormalBorder = Color.clear;
            fb.FocusBorder = Accent;

            return inp;
        }

        /// <summary>
        /// Creates a ScrollRect with VectorHUD's 3 px floating overlay scrollbar (0 px layout footprint,
        /// auto-hidden when content does not overflow, cyan tint on hover).
        /// </summary>
        public static ScrollRect CreateOverlayScrollView(
            Transform parent, out RectTransform content, float spacing = 4f,
            int padLeft = 0, int padRight = 6, int padTop = 0, int padBottom = 0)
        {
            var vpGo = CreateUIObject("ScrollViewport", parent);
            var vpRt = vpGo.GetComponent<RectTransform>();
            Stretch(vpRt);
            vpGo.AddComponent<RectMask2D>();
            var vpImg = vpGo.AddComponent<Image>();
            vpImg.color = Color.clear;
            vpImg.raycastTarget = true;

            var contentGo = CreateUIObject("ScrollContent", vpGo.transform);
            content = contentGo.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;

            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.spacing = spacing;
            vlg.padding = new RectOffset(padLeft, padRight, padTop, padBottom);

            var csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Floating 3 px overlay scrollbar on right edge (0 px layout impact)
            var sbGo = CreateUIObject("OverlayScrollBar", vpGo.transform);
            var sbRt = sbGo.GetComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(1f, 0f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.pivot = new Vector2(1f, 0.5f);
            sbRt.offsetMin = new Vector2(-4f, 3f);
            sbRt.offsetMax = new Vector2(-1f, -3f);

            var handleArea = CreateUIObject("SlidingArea", sbGo.transform);
            Stretch(handleArea.GetComponent<RectTransform>());
            var handleImg = CreatePanel("Handle", handleArea.transform, new Color(1f, 1f, 1f, 0.22f), Color.clear, 0f, false);
            Stretch(handleImg.rectTransform);

            var sb = sbGo.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handleImg.rectTransform;

            var scrollHover = vpGo.AddComponent<OverlayScrollHover>();
            scrollHover.Handle = handleImg;

            var sr = vpGo.AddComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 28f;
            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return sr;
        }

        public static void Stretch(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static void SetTopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        public static void SetTopRight(RectTransform rt, float rightOffset, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-rightOffset, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                child.transform.SetParent(null, false);
                UnityEngine.Object.Destroy(child);
            }
        }

        private sealed class OverlayScrollHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public SmartBlocksVectorGraphic Handle;
            private static readonly Color RestCol = new Color(1f, 1f, 1f, 0.22f);
            private static readonly Color HoverCol = new Color(0.220f, 0.741f, 0.973f, 0.55f);

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (Handle != null) { Handle.FillColor = HoverCol; Handle.SetVerticesDirty(); }
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (Handle != null) { Handle.FillColor = RestCol; Handle.SetVerticesDirty(); }
            }
        }
    }
}
