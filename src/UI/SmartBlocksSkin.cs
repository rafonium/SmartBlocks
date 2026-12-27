using System.Collections.Generic;
using UnityEngine;

namespace SmartBlocks.UI
{
    /// <summary>
    /// Matte Tactile UI Dark visual system for SmartBlocks, audited against no-ai-design-slop & no-ui-bullshit.
    /// - Stepped matte charcoal planes (#14171C Backdrop, #1B1F26 Shell, #222730 Panel, #2A303B Raised, #161A20 Recessed).
    /// - Strict 3-step concentric corner radius family (4 px inner / 6 px controls & trays / 10 px window, cards & floating overlays).
    /// - Single 1 px structural seams, zero thick side-stripes on rounded cards, zero drop shadows on docked/inline layers.
    /// - Disciplined palette: one primary CTA (#138077), one selection/focus accent (#60A5FA / #1E3250), and semantic status hues only for real state.
    /// - Zero per-frame allocations: every Texture2D, GUIStyle, and custom GUISkin is generated once and cached.
    /// </summary>
    public static class SmartBlocksSkin
    {
        private static bool _initialized;
        private static readonly List<Texture2D> _ownedTextures = new List<Texture2D>(64);

        public static GUISkin Skin;

        // Window & stepped matte structural chrome
        public static GUIStyle WindowStyle;
        public static GUIStyle TopBarStyle;
        public static GUIStyle SidebarShellStyle;
        public static GUIStyle WorkspaceToolbarStyle;
        public static GUIStyle SectionEmptyStyle;

        // Sidebar program rows (ghost at rest -> soft selection tint when selected; unified active-state language)
        public static GUIStyle ProgramRowNormal;
        public static GUIStyle ProgramRowHover;
        public static GUIStyle ProgramRowSelected;

        // Unified Layer 2 matte block card (no thick side stripes; zone identity lives in section headers)
        public static GUIStyle BlockCard;

        // Docked inline disclosure tray (stepped matte plane + 1 px seam, zero drop shadow)
        public static GUIStyle InlineTrayBox;
        public static GUIStyle SidebarDrawerBox;
        public static GUIStyle InlineErrorBar;

        // True viewport floating overlays (matte elevation shadow reserved strictly for floating layers)
        public static GUIStyle PickBannerStyle;
        public static GUIStyle CursorTooltipValid;
        public static GUIStyle CursorTooltipInvalid;

        // Interactive tactile controls
        public static GUIStyle BtnPrimary;          // Single dominant CTA (#138077)
        public static GUIStyle BtnRaised;           // Elevated button & select trigger (#2A303B + 1 px top highlight + contact shadow)
        public static GUIStyle BtnRaisedOpen;       // Active/open select trigger (#1E3250 soft selection tint)
        public static GUIStyle BtnRaisedError;      // Invalid select trigger (1 px #F87171 danger border)
        public static GUIStyle BtnGhost;            // Transparent at rest -> quiet matte hover lift
        public static GUIStyle BtnGhostLeft;        // Left-aligned ghost menu/list option
        public static GUIStyle BtnGhostSelected;    // Selected menu/list option (unified soft selection tint)
        public static GUIStyle BtnGhostIcon;        // Square 24x24 utility icon button (up, down, close)
        public static GUIStyle BtnGhostIconDanger;  // Quiet card remove 'x' -> danger reveal on hover
        public static GUIStyle BtnGhostDanger;      // Toolbar Delete: pre-hover muted danger legibility -> bright danger hover
        public static GUIStyle BtnDangerConfirm;    // Inline 2nd-click confirmation for irreversible Delete
        public static GUIStyle BtnStatusArmed;      // Calm matte armed toggle
        public static GUIStyle BtnStatusPaused;     // Calm matte paused toggle
        public static GUIStyle CheckboxLabelStyle;

        // Segmented control (6 px recessed track + concentric 4 px raised active segment)
        public static GUIStyle SegmentedTrack;
        public static GUIStyle SegmentOff;
        public static GUIStyle SegmentOn;

        // Recessed wells, inputs, chips, and tactile checkboxes
        public static GUIStyle TextFieldStyle;
        public static GUIStyle NumberFieldStyle;
        public static GUIStyle StepperValueBox;
        public static GUIStyle PartChipNormal;
        public static GUIStyle PartChipMissing;
        public static GUIStyle CheckBoxOff;
        public static GUIStyle CheckBoxOn;

        // Typography (400 regular / 600 bold discipline)
        public static GUIStyle LabelTitle;
        public static GUIStyle LabelSection;
        public static GUIStyle LabelBold;
        public static GUIStyle LabelRegular;
        public static GUIStyle LabelMuted;
        public static GUIStyle LabelCaption;
        public static GUIStyle LabelTelemetry;
        public static GUIStyle LabelRowName;
        public static GUIStyle LabelRowNameSelected;
        public static GUIStyle LabelRowMeta;

        // Thin structural primitives & crisp zone dots
        public static Texture2D HairlineTex;
        public static Texture2D HairlineSubtleTex;
        public static Texture2D DotIfTex;
        public static Texture2D DotDelayTex;
        public static Texture2D DotThenTex;
        public static Texture2D ProgressTrackTex;
        public static Texture2D ProgressFillTex;

        // Exact Matte Tactile Dark Baseline palette (no stray accents)
        public static readonly Color ColBackdrop = Hex(0x14171C);
        public static readonly Color ColShell = Hex(0x1B1F26);
        public static readonly Color ColSubToolbar = Hex(0x181C22);
        public static readonly Color ColTray = Hex(0x1C2129);
        public static readonly Color ColPanel = Hex(0x222730);
        public static readonly Color ColRaised = Hex(0x2A303B);
        public static readonly Color ColRaisedHover = Hex(0x323946);
        public static readonly Color ColRaisedPressed = Hex(0x1F242D);
        public static readonly Color ColRecessed = Hex(0x161A20);
        public static readonly Color ColRecessedFocus = Hex(0x13171D);

        public static readonly Color ColTextPrimary = Hex(0xE6ECF5);
        public static readonly Color ColTextMuted = Hex(0xA3B1C6);
        public static readonly Color ColTextDisabled = Hex(0x707E94);

        public static readonly Color ColPrimary = Hex(0x138077);
        public static readonly Color ColPrimaryHover = Hex(0x17948A);
        public static readonly Color ColPrimaryPressed = Hex(0x0F6A62);

        public static readonly Color ColFocus = Hex(0x60A5FA);
        public static readonly Color ColSelectTint = Hex(0x1E3250);
        public static readonly Color ColSelectTintHover = Hex(0x243B5E);

        public static readonly Color ColSuccess = Hex(0x4ADE80);
        public static readonly Color ColWarning = Hex(0xFBBF24);
        public static readonly Color ColDanger = Hex(0xF87171);
        public static readonly Color ColDangerMuted = Hex(0xD98A8A);

        // Status mappings (strictly reusing baseline semantic roles)
        public static readonly Color ColDisabled = ColTextDisabled;
        public static readonly Color ColArmed = ColFocus;
        public static readonly Color ColDelaying = ColWarning;
        public static readonly Color ColDone = ColSuccess;
        public static readonly Color ColWaitingReset = ColFocus;
        public static readonly Color ColCondTrue = ColSuccess;
        public static readonly Color ColCondFalse = Hex(0x525D70);
        public static readonly Color ColWarn = ColDanger;

        private static readonly Color SeamLight = new Color(1f, 1f, 1f, 0.09f);
        private static readonly Color SeamControl = new Color(1f, 1f, 1f, 0.12f);
        private static readonly Color SeamControlHover = new Color(1f, 1f, 1f, 0.18f);
        private static readonly Color SeamOverlay = new Color(1f, 1f, 1f, 0.14f);
        private static readonly Color TopHighlight = new Color(1f, 1f, 1f, 0.09f);
        private static readonly Color TopHighlightStrong = new Color(1f, 1f, 1f, 0.13f);
        private static readonly Color TopSheenPrimary = new Color(1f, 1f, 1f, 0.20f);
        private static readonly Color InsetShadowTop = new Color(0f, 0f, 0f, 0.50f);
        private static readonly Color ContactShadow = new Color(0f, 0f, 0f, 0.42f);

        public static void EnsureInitialized()
        {
            if (_initialized && Skin != null && WindowStyle != null && WindowStyle.normal.background != null)
                return;

            _initialized = true;

            GUISkin baseSkin = HighLogic.Skin != null ? HighLogic.Skin : GUI.skin;
            Skin = Object.Instantiate(baseSkin);
            Skin.hideFlags = HideFlags.HideAndDontSave;
            Skin.settings.cursorColor = ColTextPrimary;
            Skin.settings.selectionColor = new Color(ColFocus.r, ColFocus.g, ColFocus.b, 0.34f);

            // Slim matte vertical scrollbar (4 px radius, zero legacy KSP arrows)
            Texture2D sbTrack = MakeRoundedRectTex(12, 12, ColRecessed, new Color(1f, 1f, 1f, 0.06f), Color.clear, Color.clear, Color.clear, 4f, 4f, 4f, 4f, false);
            Texture2D sbThumb = MakeRoundedRectTex(12, 16, Hex(0x363E4D), new Color(1f, 1f, 1f, 0.08f), Color.clear, Color.clear, Color.clear, 4f, 4f, 4f, 4f, false);
            Texture2D sbThumbH = MakeRoundedRectTex(12, 16, Hex(0x475266), new Color(1f, 1f, 1f, 0.12f), Color.clear, Color.clear, Color.clear, 4f, 4f, 4f, 4f, false);

            var vScroll = new GUIStyle(GUIStyle.none)
            {
                fixedWidth = 7f,
                border = new RectOffset(4, 4, 4, 4),
                margin = new RectOffset(2, 1, 2, 2)
            };
            vScroll.normal.background = sbTrack;

            var vThumb = new GUIStyle(GUIStyle.none)
            {
                fixedWidth = 7f,
                border = new RectOffset(4, 4, 4, 4)
            };
            vThumb.normal.background = sbThumb;
            vThumb.hover.background = sbThumbH;
            vThumb.active.background = sbThumbH;

            Skin.verticalScrollbar = vScroll;
            Skin.verticalScrollbarThumb = vThumb;
            Skin.verticalScrollbarUpButton = GUIStyle.none;
            Skin.verticalScrollbarDownButton = GUIStyle.none;
            Skin.horizontalScrollbar = GUIStyle.none;
            Skin.horizontalScrollbarThumb = GUIStyle.none;
            Skin.horizontalScrollbarLeftButton = GUIStyle.none;
            Skin.horizontalScrollbarRightButton = GUIStyle.none;

            // Hairlines, crisp 6x6 circular zone dots (using baseline hues only), and 4 px progress bar
            HairlineTex = MakeSolidTex(BlendOver(ColBackdrop, SeamLight));
            HairlineSubtleTex = MakeSolidTex(BlendOver(ColPanel, new Color(1f, 1f, 1f, 0.07f)));
            DotIfTex = MakeCircleDotTex(6, ColWarning);
            DotDelayTex = MakeCircleDotTex(6, ColTextMuted);
            DotThenTex = MakeCircleDotTex(6, ColFocus);
            ProgressTrackTex = MakeRoundedRectTex(14, 10, ColRecessed, new Color(1f, 1f, 1f, 0.08f), Color.clear, InsetShadowTop, Color.clear, 4f, 4f, 4f, 4f, false);
            ProgressFillTex = MakeRoundedRectTex(14, 10, ColWarning, Color.clear, TopHighlightStrong, Color.clear, Color.clear, 4f, 4f, 4f, 4f, false);

            // Structural matte planes (10 px outer window -> concentric 9 px inner shell corners; 1 px seams)
            Texture2D winBg = MakeRoundedRectTex(28, 28, new Color(ColBackdrop.r, ColBackdrop.g, ColBackdrop.b, 0.98f), new Color(1f, 1f, 1f, 0.13f), new Color(1f, 1f, 1f, 0.05f), Color.clear, Color.clear, 10f, 10f, 10f, 10f, false);
            Texture2D topBarBg = MakeEdgeSeamPlaneTex(28, 28, ColShell, BlendOver(ColShell, SeamLight), 9f, 9f, 0f, 0f, bottomSeam: true, rightSeam: false);
            Texture2D sidebarBg = MakeEdgeSeamPlaneTex(28, 28, ColShell, BlendOver(ColShell, SeamLight), 0f, 0f, 9f, 0f, bottomSeam: false, rightSeam: true);
            Texture2D toolbarBg = MakeEdgeSeamPlaneTex(16, 16, ColSubToolbar, BlendOver(ColSubToolbar, SeamLight), 0f, 0f, 0f, 0f, bottomSeam: true, rightSeam: false);
            Texture2D emptyWellBg = MakeRoundedRectTex(28, 28, Hex(0x181C22), new Color(1f, 1f, 1f, 0.07f), Color.clear, new Color(0f, 0f, 0f, 0.25f), Color.clear, 10f, 10f, 10f, 10f, false);

            // Unified Layer 2 matte block card (10 px radius, crisp 1 px hairline, quiet 1 px top highlight, zero side stripes)
            Texture2D cardTex = MakeRoundedRectTex(28, 28, ColPanel, SeamLight, new Color(1f, 1f, 1f, 0.05f), Color.clear, Color.clear, 10f, 10f, 10f, 10f, false);

            // Docked inline disclosure trays (6 px radius, stepped matte plane + 1 px seam, zero drop shadow)
            Texture2D inlineTrayBg = MakeRoundedRectTex(24, 24, ColTray, new Color(1f, 1f, 1f, 0.10f), Color.clear, new Color(0f, 0f, 0f, 0.24f), Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D sidebarDrawerBg = MakeRoundedRectTex(24, 24, ColPanel, SeamOverlay, TopHighlight, Color.clear, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D errorBarBg = MakeRoundedRectTex(24, 24, Hex(0x2B1A1D), new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.55f), Color.clear, Color.clear, Color.clear, 6f, 6f, 6f, 6f, false);

            // True viewport floating overlays (10 px / 6 px + real matte elevation shadow)
            Texture2D bannerBg = MakeFloatingOverlayTex(ColShell, SeamOverlay, TopHighlight, 10f);
            Texture2D tipValidBg = MakeFloatingOverlayTex(ColShell, new Color(ColSuccess.r, ColSuccess.g, ColSuccess.b, 0.55f), TopHighlight, 6f);
            Texture2D tipInvalidBg = MakeFloatingOverlayTex(ColShell, new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.65f), TopHighlight, 6f);

            // Primary CTA (6 px radius, #138077 + top sheen + contact shadow -> pressed dip)
            Texture2D priNorm = MakeRoundedRectTex(24, 24, ColPrimary, new Color(1f, 1f, 1f, 0.14f), TopSheenPrimary, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D priHover = MakeRoundedRectTex(24, 24, ColPrimaryHover, new Color(1f, 1f, 1f, 0.22f), TopSheenPrimary, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D priPress = MakeRoundedRectTex(24, 24, ColPrimaryPressed, new Color(1f, 1f, 1f, 0.10f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, true);

            // Raised micro-bevel controls (6 px radius, #2A303B + 1 px top highlight + contact shadow -> pressed dip)
            Texture2D raisedNorm = MakeRoundedRectTex(24, 24, ColRaised, SeamControl, TopHighlight, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D raisedHover = MakeRoundedRectTex(24, 24, ColRaisedHover, SeamControlHover, TopHighlightStrong, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D raisedPress = MakeRoundedRectTex(24, 24, ColRaisedPressed, SeamControl, Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, true);

            // Invalid raised select trigger (1 px #F87171 danger border)
            Texture2D raisedErrNorm = MakeRoundedRectTex(24, 24, Hex(0x2E2226), new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.85f), TopHighlight, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D raisedErrHover = MakeRoundedRectTex(24, 24, Hex(0x38282D), ColDanger, TopHighlightStrong, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);

            // Unified Selection / Open state (6 px, soft selection tint #1E3250 + subtle top inset + #60A5FA hairline)
            Texture2D selNorm = MakeRoundedRectTex(24, 24, ColSelectTint, new Color(ColFocus.r, ColFocus.g, ColFocus.b, 0.42f), Color.clear, new Color(0f, 0f, 0f, 0.28f), Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D selHover = MakeRoundedRectTex(24, 24, ColSelectTintHover, new Color(ColFocus.r, ColFocus.g, ColFocus.b, 0.58f), Color.clear, new Color(0f, 0f, 0f, 0.22f), Color.clear, 6f, 6f, 6f, 6f, false);

            // Ghost controls (transparent at rest -> quiet matte reveal on hover -> dip on press)
            Texture2D clearTex = MakeSolidTex(Color.clear);
            Texture2D ghostHover = MakeRoundedRectTex(20, 20, new Color(1f, 1f, 1f, 0.065f), new Color(1f, 1f, 1f, 0.10f), Color.clear, Color.clear, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D ghostPress = MakeRoundedRectTex(20, 20, new Color(0f, 0f, 0f, 0.22f), new Color(1f, 1f, 1f, 0.07f), Color.clear, new Color(0f, 0f, 0f, 0.35f), Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D ghostDanHover = MakeRoundedRectTex(20, 20, new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.16f), new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.42f), Color.clear, Color.clear, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D ghostDanPress = MakeRoundedRectTex(20, 20, new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.26f), new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.60f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, false);

            // Inline destructive confirmation state (2nd click Delete)
            Texture2D danConfNorm = MakeRoundedRectTex(24, 24, Hex(0x7F1D1D), new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.65f), TopHighlight, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D danConfHover = MakeRoundedRectTex(24, 24, Hex(0x991B1B), ColDanger, TopHighlightStrong, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D danConfPress = MakeRoundedRectTex(24, 24, Hex(0x651616), new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.50f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, true);

            // Calm Armed / Paused toggles in top bar
            Texture2D armNorm = MakeRoundedRectTex(24, 24, Hex(0x1D2D27), new Color(ColSuccess.r, ColSuccess.g, ColSuccess.b, 0.36f), TopHighlight, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D armHover = MakeRoundedRectTex(24, 24, Hex(0x233830), new Color(ColSuccess.r, ColSuccess.g, ColSuccess.b, 0.52f), TopHighlightStrong, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D armPress = MakeRoundedRectTex(24, 24, Hex(0x17241F), new Color(ColSuccess.r, ColSuccess.g, ColSuccess.b, 0.32f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, true);

            Texture2D pauNorm = MakeRoundedRectTex(24, 24, Hex(0x2D261D), new Color(ColWarning.r, ColWarning.g, ColWarning.b, 0.40f), TopHighlight, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D pauHover = MakeRoundedRectTex(24, 24, Hex(0x382F23), new Color(ColWarning.r, ColWarning.g, ColWarning.b, 0.58f), TopHighlightStrong, Color.clear, ContactShadow, 6f, 6f, 6f, 6f, true);
            Texture2D pauPress = MakeRoundedRectTex(24, 24, Hex(0x241E16), new Color(ColWarning.r, ColWarning.g, ColWarning.b, 0.34f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, true);

            // Segmented control: 6 px recessed track + exact concentric 4 px raised active segment (6 - 2 padding = 4)
            Texture2D segTrack = MakeRoundedRectTex(24, 24, ColRecessed, new Color(1f, 1f, 1f, 0.09f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D segOffHover = MakeRoundedRectTex(18, 18, new Color(1f, 1f, 1f, 0.05f), Color.clear, Color.clear, Color.clear, Color.clear, 4f, 4f, 4f, 4f, false);
            Texture2D segOnNorm = MakeRoundedRectTex(18, 18, ColRaised, SeamControl, TopHighlight, Color.clear, new Color(0f, 0f, 0f, 0.35f), 4f, 4f, 4f, 4f, true);
            Texture2D segOnHover = MakeRoundedRectTex(18, 18, ColRaisedHover, SeamControlHover, TopHighlightStrong, Color.clear, new Color(0f, 0f, 0f, 0.35f), 4f, 4f, 4f, 4f, true);

            // Recessed wells (6 px radius) + dedicated 1 px #60A5FA keyboard focus outline
            Texture2D wellNorm = MakeRoundedRectTex(24, 24, ColRecessed, new Color(1f, 1f, 1f, 0.14f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D wellHover = MakeRoundedRectTex(24, 24, ColRecessed, new Color(1f, 1f, 1f, 0.22f), Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D wellFocus = MakeRoundedRectTex(24, 24, ColRecessedFocus, ColFocus, Color.clear, InsetShadowTop, Color.clear, 6f, 6f, 6f, 6f, false);

            // Interactive part chip (6 px radius, subtle recessed surface -> soft selection hover)
            Texture2D chipNorm = MakeRoundedRectTex(24, 24, Hex(0x1B212A), new Color(1f, 1f, 1f, 0.12f), Color.clear, Color.clear, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D chipHover = MakeRoundedRectTex(24, 24, ColSelectTint, new Color(ColFocus.r, ColFocus.g, ColFocus.b, 0.50f), Color.clear, Color.clear, Color.clear, 6f, 6f, 6f, 6f, false);
            Texture2D chipMiss = MakeRoundedRectTex(24, 24, Hex(0x2B1A1D), new Color(ColDanger.r, ColDanger.g, ColDanger.b, 0.65f), Color.clear, Color.clear, Color.clear, 6f, 6f, 6f, 6f, false);

            // Tactile checkboxes (4 px radius, recessed off -> primary teal checked)
            Texture2D chkOff = MakeRoundedRectTex(18, 18, ColRecessed, new Color(1f, 1f, 1f, 0.24f), Color.clear, InsetShadowTop, Color.clear, 4f, 4f, 4f, 4f, false);
            Texture2D chkOffH = MakeRoundedRectTex(18, 18, Hex(0x1D222B), new Color(1f, 1f, 1f, 0.36f), Color.clear, InsetShadowTop, Color.clear, 4f, 4f, 4f, 4f, false);
            Texture2D chkOn = MakeRoundedRectTex(18, 18, ColPrimary, new Color(1f, 1f, 1f, 0.20f), TopSheenPrimary, Color.clear, Color.clear, 4f, 4f, 4f, 4f, false);
            Texture2D chkOnH = MakeRoundedRectTex(18, 18, ColPrimaryHover, new Color(1f, 1f, 1f, 0.28f), TopSheenPrimary, Color.clear, Color.clear, 4f, 4f, 4f, 4f, false);

            // =====================================================================
            // STYLES
            // =====================================================================

            Font uiFont = Skin.font;

            WindowStyle = new GUIStyle(Skin.window)
            {
                font = uiFont,
                border = new RectOffset(11, 11, 11, 11),
                padding = new RectOffset(1, 1, 1, 1),
                margin = new RectOffset(0, 0, 0, 0)
            };
            WindowStyle.normal.background = winBg;
            WindowStyle.onNormal.background = winBg;

            TopBarStyle = MakePanelStyle(topBarBg, new RectOffset(11, 11, 11, 4), new RectOffset(14, 10, 7, 7), new RectOffset(0, 0, 0, 0));
            SidebarShellStyle = MakePanelStyle(sidebarBg, new RectOffset(11, 4, 4, 11), new RectOffset(10, 10, 10, 10), new RectOffset(0, 0, 0, 0));
            WorkspaceToolbarStyle = MakePanelStyle(toolbarBg, new RectOffset(2, 2, 2, 2), new RectOffset(14, 14, 7, 8), new RectOffset(0, 0, 0, 0));
            SectionEmptyStyle = MakePanelStyle(emptyWellBg, new RectOffset(11, 11, 11, 11), new RectOffset(12, 12, 9, 9), new RectOffset(0, 0, 0, 0));

            ProgramRowNormal = MakePanelStyle(clearTex, new RectOffset(7, 7, 7, 7), new RectOffset(6, 6, 3, 3), new RectOffset(0, 0, 1, 1));
            ProgramRowHover = MakePanelStyle(ghostHover, new RectOffset(7, 7, 7, 7), new RectOffset(6, 6, 3, 3), new RectOffset(0, 0, 1, 1));
            ProgramRowSelected = MakePanelStyle(selNorm, new RectOffset(7, 7, 7, 7), new RectOffset(6, 6, 3, 3), new RectOffset(0, 0, 1, 1));

            BlockCard = MakePanelStyle(cardTex, new RectOffset(11, 11, 11, 11), new RectOffset(10, 10, 8, 8), new RectOffset(0, 0, 0, 4));

            InlineTrayBox = MakePanelStyle(inlineTrayBg, new RectOffset(7, 7, 7, 7), new RectOffset(8, 8, 8, 8), new RectOffset(0, 0, 8, 0));
            SidebarDrawerBox = MakePanelStyle(sidebarDrawerBg, new RectOffset(7, 7, 7, 7), new RectOffset(8, 8, 8, 8), new RectOffset(0, 0, 6, 2));
            InlineErrorBar = MakePanelStyle(errorBarBg, new RectOffset(7, 7, 7, 7), new RectOffset(10, 8, 5, 5), new RectOffset(0, 0, 6, 0));

            PickBannerStyle = new GUIStyle(GUIStyle.none)
            {
                border = new RectOffset(15, 15, 13, 17),
                overflow = new RectOffset(4, 4, 2, 6),
                padding = new RectOffset(14, 10, 6, 6)
            };
            PickBannerStyle.normal.background = bannerBg;

            CursorTooltipValid = new GUIStyle(GUIStyle.none)
            {
                font = uiFont,
                border = new RectOffset(13, 13, 11, 15),
                overflow = new RectOffset(4, 4, 2, 6),
                padding = new RectOffset(10, 10, 5, 5),
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            CursorTooltipValid.normal.background = tipValidBg;
            CursorTooltipValid.normal.textColor = ColTextPrimary;

            CursorTooltipInvalid = new GUIStyle(CursorTooltipValid);
            CursorTooltipInvalid.normal.background = tipInvalidBg;
            CursorTooltipInvalid.normal.textColor = ColDanger;

            // Tactile controls
            BtnPrimary = MakeBtn(uiFont, priNorm, priHover, priPress, Color.white, Color.white, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(10, 10, 4, 5));
            BtnRaised = MakeBtn(uiFont, raisedNorm, raisedHover, raisedPress, ColTextPrimary, Color.white, 12, FontStyle.Normal, TextAnchor.MiddleCenter, new RectOffset(8, 8, 3, 4));
            BtnRaisedOpen = MakeBtn(uiFont, selNorm, selHover, selNorm, ColTextPrimary, Color.white, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(8, 8, 3, 4));
            BtnRaisedError = MakeBtn(uiFont, raisedErrNorm, raisedErrHover, raisedPress, ColDanger, Color.white, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(8, 8, 3, 4));

            BtnGhost = MakeBtn(uiFont, clearTex, ghostHover, ghostPress, ColTextMuted, ColTextPrimary, 12, FontStyle.Normal, TextAnchor.MiddleCenter, new RectOffset(8, 8, 3, 3));
            BtnGhostLeft = MakeBtn(uiFont, clearTex, ghostHover, ghostPress, ColTextPrimary, Color.white, 12, FontStyle.Normal, TextAnchor.MiddleLeft, new RectOffset(8, 8, 3, 3));
            BtnGhostSelected = MakeBtn(uiFont, selNorm, selHover, selNorm, ColTextPrimary, Color.white, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new RectOffset(8, 8, 3, 3));

            BtnGhostIcon = MakeBtn(uiFont, clearTex, ghostHover, ghostPress, ColTextMuted, ColTextPrimary, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(0, 0, 0, 1));
            BtnGhostIcon.margin = new RectOffset(1, 1, 0, 0);

            BtnGhostIconDanger = MakeBtn(uiFont, clearTex, ghostDanHover, ghostDanPress, ColTextMuted, ColDanger, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(0, 0, 0, 1));
            BtnGhostIconDanger.margin = new RectOffset(1, 1, 0, 0);

            // Pre-hover destructive legibility on Delete (muted rose at rest -> crisp danger on hover)
            BtnGhostDanger = MakeBtn(uiFont, clearTex, ghostDanHover, ghostDanPress, ColDangerMuted, ColDanger, 12, FontStyle.Normal, TextAnchor.MiddleCenter, new RectOffset(8, 8, 3, 3));
            BtnDangerConfirm = MakeBtn(uiFont, danConfNorm, danConfHover, danConfPress, Color.white, Color.white, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(8, 8, 3, 4));

            BtnStatusArmed = MakeBtn(uiFont, armNorm, armHover, armPress, ColTextPrimary, Color.white, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(10, 10, 3, 4));
            BtnStatusArmed.richText = true;
            BtnStatusPaused = MakeBtn(uiFont, pauNorm, pauHover, pauPress, ColTextPrimary, Color.white, 12, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(10, 10, 3, 4));
            BtnStatusPaused.richText = true;

            CheckboxLabelStyle = MakeBtn(uiFont, clearTex, clearTex, clearTex, ColTextPrimary, Color.white, 12, FontStyle.Normal, TextAnchor.MiddleLeft, new RectOffset(2, 4, 2, 2));
            CheckboxLabelStyle.margin = new RectOffset(0, 0, 0, 0);

            // Segmented control
            SegmentedTrack = MakePanelStyle(segTrack, new RectOffset(7, 7, 7, 7), new RectOffset(2, 2, 2, 2), new RectOffset(2, 2, 0, 0));
            SegmentOff = MakeBtn(uiFont, clearTex, segOffHover, ghostPress, ColTextMuted, ColTextPrimary, 11, FontStyle.Normal, TextAnchor.MiddleCenter, new RectOffset(6, 6, 1, 1));
            SegmentOff.border = new RectOffset(5, 5, 5, 5);
            SegmentOff.margin = new RectOffset(0, 0, 0, 0);
            SegmentOn = MakeBtn(uiFont, segOnNorm, segOnHover, segOnNorm, ColTextPrimary, Color.white, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(6, 6, 1, 2));
            SegmentOn.border = new RectOffset(5, 5, 5, 5);
            SegmentOn.margin = new RectOffset(0, 0, 0, 0);

            // Recessed inputs & chips
            TextFieldStyle = new GUIStyle(Skin.textField)
            {
                font = uiFont,
                border = new RectOffset(7, 7, 7, 7),
                padding = new RectOffset(8, 8, 3, 3),
                margin = new RectOffset(2, 2, 0, 0),
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft
            };
            TextFieldStyle.normal.background = wellNorm;
            TextFieldStyle.hover.background = wellHover;
            TextFieldStyle.focused.background = wellFocus;
            TextFieldStyle.normal.textColor = ColTextPrimary;
            TextFieldStyle.hover.textColor = ColTextPrimary;
            TextFieldStyle.focused.textColor = Color.white;

            NumberFieldStyle = new GUIStyle(TextFieldStyle)
            {
                alignment = TextAnchor.MiddleRight,
                padding = new RectOffset(6, 7, 3, 3)
            };

            StepperValueBox = new GUIStyle(GUIStyle.none)
            {
                font = uiFont,
                border = new RectOffset(7, 7, 7, 7),
                padding = new RectOffset(4, 4, 2, 2),
                margin = new RectOffset(0, 0, 0, 0),
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            StepperValueBox.normal.background = wellNorm;
            StepperValueBox.normal.textColor = ColTextPrimary;

            PartChipNormal = MakeBtn(uiFont, chipNorm, chipHover, chipHover, ColTextPrimary, Color.white, 12, FontStyle.Normal, TextAnchor.MiddleLeft, new RectOffset(8, 8, 3, 3));
            PartChipMissing = MakeBtn(uiFont, chipMiss, chipMiss, chipMiss, ColDanger, ColDanger, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new RectOffset(8, 8, 3, 3));

            CheckBoxOff = MakeBtn(uiFont, chkOff, chkOffH, chkOff, ColTextMuted, ColTextPrimary, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(0, 0, 0, 1));
            CheckBoxOff.border = new RectOffset(5, 5, 5, 5);
            CheckBoxOff.margin = new RectOffset(0, 4, 4, 0);

            CheckBoxOn = MakeBtn(uiFont, chkOn, chkOnH, chkOn, Color.white, Color.white, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new RectOffset(0, 0, 0, 1));
            CheckBoxOn.border = new RectOffset(5, 5, 5, 5);
            CheckBoxOn.margin = new RectOffset(0, 4, 4, 0);

            // Typography (400 regular / 600 bold)
            LabelTitle = MakeLabel(uiFont, 13, FontStyle.Bold, ColTextPrimary, TextAnchor.MiddleLeft);
            LabelSection = MakeLabel(uiFont, 12, FontStyle.Bold, ColTextPrimary, TextAnchor.MiddleLeft);
            LabelBold = MakeLabel(uiFont, 12, FontStyle.Bold, ColTextPrimary, TextAnchor.MiddleLeft);
            LabelRegular = MakeLabel(uiFont, 12, FontStyle.Normal, ColTextPrimary, TextAnchor.MiddleLeft);
            LabelMuted = MakeLabel(uiFont, 12, FontStyle.Normal, ColTextMuted, TextAnchor.MiddleLeft);
            LabelCaption = MakeLabel(uiFont, 11, FontStyle.Normal, ColTextMuted, TextAnchor.MiddleLeft);
            LabelTelemetry = MakeLabel(uiFont, 11, FontStyle.Bold, ColTextMuted, TextAnchor.MiddleRight);

            LabelRowName = new GUIStyle(GUIStyle.none)
            {
                font = uiFont,
                fontSize = 12,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                padding = new RectOffset(2, 4, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            LabelRowName.normal.textColor = ColTextPrimary;

            LabelRowNameSelected = new GUIStyle(LabelRowName) { fontStyle = FontStyle.Bold };
            LabelRowNameSelected.normal.textColor = Color.white;

            LabelRowMeta = MakeLabel(uiFont, 11, FontStyle.Normal, ColTextMuted, TextAnchor.MiddleRight);
            LabelRowMeta.padding = new RectOffset(2, 4, 0, 0);
        }

        // =========================================================================
        // STYLE FACTORIES
        // =========================================================================

        private static GUIStyle MakePanelStyle(Texture2D bg, RectOffset border, RectOffset padding, RectOffset margin)
        {
            var s = new GUIStyle(GUIStyle.none)
            {
                border = border,
                padding = padding,
                margin = margin
            };
            s.normal.background = bg;
            return s;
        }

        private static GUIStyle MakeBtn(
            Font font,
            Texture2D norm,
            Texture2D hover,
            Texture2D active,
            Color textNorm,
            Color textHover,
            int fontSize,
            FontStyle fontStyle,
            TextAnchor align,
            RectOffset padding)
        {
            var s = new GUIStyle(GUIStyle.none)
            {
                font = font,
                border = new RectOffset(7, 7, 7, 7),
                padding = padding,
                margin = new RectOffset(2, 2, 0, 0),
                fontSize = fontSize,
                fontStyle = fontStyle,
                alignment = align,
                clipping = TextClipping.Clip
            };
            s.normal.background = norm;
            s.hover.background = hover;
            s.active.background = active;
            s.normal.textColor = textNorm;
            s.hover.textColor = textHover;
            s.active.textColor = textHover;
            return s;
        }

        private static GUIStyle MakeLabel(Font font, int size, FontStyle style, Color col, TextAnchor align)
        {
            var s = new GUIStyle(GUIStyle.none)
            {
                font = font,
                fontSize = size,
                fontStyle = style,
                alignment = align,
                padding = new RectOffset(1, 1, 1, 1),
                margin = new RectOffset(0, 0, 0, 0),
                wordWrap = false
            };
            s.normal.textColor = col;
            return s;
        }

        // =========================================================================
        // PIXEL-CRISP PROCEDURAL 9-SLICE TEXTURES (FilterMode.Point + SDF)
        // =========================================================================

        private static Color Hex(int rgb, float alpha = 1f)
        {
            float r = ((rgb >> 16) & 0xFF) / 255f;
            float g = ((rgb >> 8) & 0xFF) / 255f;
            float b = (rgb & 0xFF) / 255f;
            return new Color(r, g, b, alpha);
        }

        private static Color BlendOver(Color dst, Color src)
        {
            float a = src.a;
            if (a <= 0f) return dst;
            float inv = 1f - a;
            return new Color(
                dst.r * inv + src.r * a,
                dst.g * inv + src.g * a,
                dst.b * inv + src.b * a,
                Mathf.Clamp01(dst.a + a * (1f - dst.a)));
        }

        private static float RoundedBoxSdf(float px, float py, float left, float right, float bottom, float top, float rTL, float rTR, float rBL, float rBR)
        {
            float cx = 0.5f * (left + right);
            float cy = 0.5f * (bottom + top);
            float hx = 0.5f * (right - left);
            float hy = 0.5f * (top - bottom);
            float rx = (px + 0.5f) - cx;
            float ry = (py + 0.5f) - cy;
            float r = rx < 0f ? (ry > 0f ? rTL : rBL) : (ry > 0f ? rTR : rBR);
            float qx = Mathf.Abs(rx) - hx + r;
            float qy = Mathf.Abs(ry) - hy + r;
            float outX = Mathf.Max(qx, 0f);
            float outY = Mathf.Max(qy, 0f);
            return Mathf.Min(Mathf.Max(qx, qy), 0f) + Mathf.Sqrt(outX * outX + outY * outY) - r;
        }

        private static Texture2D MakeSolidTex(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            t.SetPixel(0, 0, c);
            t.Apply(false, true);
            _ownedTextures.Add(t);
            return t;
        }

        private static Texture2D MakeCircleDotTex(int size, Color color)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            float c = size * 0.5f;
            float rad = size * 0.5f - 0.35f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - c;
                    float dy = (y + 0.5f) - c;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) - rad;
                    float cov = Mathf.Clamp01(0.5f - dist);
                    t.SetPixel(x, y, new Color(color.r, color.g, color.b, color.a * cov));
                }
            }
            t.Apply(false, true);
            _ownedTextures.Add(t);
            return t;
        }

        private static Texture2D MakeRoundedRectTex(
            int w,
            int h,
            Color fill,
            Color borderOverlay,
            Color topHighlightOverlay,
            Color topInsetShadowOverlay,
            Color bottomContactShadow,
            float rTL,
            float rTR,
            float rBL,
            float rBR,
            bool reserveBottomShadowRow)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            float bottom = reserveBottomShadowRow ? 1f : 0f;
            float top = h;
            Color resolvedBorder = borderOverlay.a > 0f ? BlendOver(fill, borderOverlay) : fill;
            Color resolvedTopHi = topHighlightOverlay.a > 0f ? BlendOver(fill, topHighlightOverlay) : fill;
            Color resolvedTopIn = topInsetShadowOverlay.a > 0f ? BlendOver(fill, topInsetShadowOverlay) : fill;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float sdf = RoundedBoxSdf(x, y, 0f, w, bottom, top, rTL, rTR, rBL, rBR);
                    float cov = Mathf.Clamp01(0.5f - sdf);

                    if (cov <= 0.001f)
                    {
                        if (reserveBottomShadowRow && bottomContactShadow.a > 0f)
                        {
                            float shadowSdf = RoundedBoxSdf(x, y, 0f, w, 0f, top - 1f, rTL, rTR, rBL, rBR);
                            float sCov = Mathf.Clamp01(0.5f - shadowSdf);
                            if (sCov > 0.001f)
                            {
                                t.SetPixel(x, y, new Color(bottomContactShadow.r, bottomContactShadow.g, bottomContactShadow.b, bottomContactShadow.a * sCov));
                                continue;
                            }
                        }
                        t.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    Color inner = fill;
                    if (y == h - 2)
                    {
                        if (topInsetShadowOverlay.a > 0f) inner = resolvedTopIn;
                        else if (topHighlightOverlay.a > 0f) inner = resolvedTopHi;
                    }
                    else if (y == h - 3 && topInsetShadowOverlay.a > 0f)
                    {
                        inner = BlendOver(fill, new Color(topInsetShadowOverlay.r, topInsetShadowOverlay.g, topInsetShadowOverlay.b, topInsetShadowOverlay.a * 0.30f));
                    }

                    float borderMask = borderOverlay.a > 0f ? Mathf.Clamp01(sdf + 1.5f) : 0f;
                    Color px = Color.Lerp(inner, resolvedBorder, borderMask);
                    px.a *= cov;
                    t.SetPixel(x, y, px);
                }
            }

            t.Apply(false, true);
            _ownedTextures.Add(t);
            return t;
        }

        private static Texture2D MakeEdgeSeamPlaneTex(int w, int h, Color fill, Color seamColor, float rTL, float rTR, float rBL, float rBR, bool bottomSeam, bool rightSeam)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float sdf = RoundedBoxSdf(x, y, 0f, w, 0f, h, rTL, rTR, rBL, rBR);
                    float cov = Mathf.Clamp01(0.5f - sdf);
                    if (cov <= 0.001f)
                    {
                        t.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    Color px = fill;
                    if ((bottomSeam && y == 0) || (rightSeam && x == w - 1))
                        px = seamColor;
                    px.a *= cov;
                    t.SetPixel(x, y, px);
                }
            }

            t.Apply(false, true);
            _ownedTextures.Add(t);
            return t;
        }

        private static Texture2D MakeFloatingOverlayTex(Color fill, Color borderOverlay, Color topHighlightOverlay, float radius)
        {
            const int size = 36;
            const float left = 4f;
            const float right = 32f;
            const float bottom = 6f;
            const float top = 34f;

            var t = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color resolvedBorder = BlendOver(fill, borderOverlay);
            Color resolvedTopHi = BlendOver(fill, topHighlightOverlay);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float sdf = RoundedBoxSdf(x, y, left, right, bottom, top, radius, radius, radius, radius);
                    float cov = Mathf.Clamp01(0.5f - sdf);

                    float shadowSdf = RoundedBoxSdf(x, y, left, right, bottom - 2.2f, top - 2.2f, radius, radius, radius, radius);
                    float shadowAlpha = shadowSdf <= 0f ? 0.44f : Mathf.Clamp01(1f - shadowSdf / 4.2f) * 0.44f;
                    Color shadowCol = new Color(0f, 0f, 0f, shadowAlpha * shadowAlpha / 0.44f);

                    if (cov <= 0.001f)
                    {
                        t.SetPixel(x, y, shadowCol);
                        continue;
                    }

                    Color inner = (y == (int)top - 2) ? resolvedTopHi : fill;
                    float borderMask = Mathf.Clamp01(sdf + 1.5f);
                    Color panelPx = Color.Lerp(inner, resolvedBorder, borderMask);
                    panelPx.a = cov;

                    t.SetPixel(x, y, BlendOver(shadowCol, panelPx));
                }
            }

            t.Apply(false, true);
            _ownedTextures.Add(t);
            return t;
        }
    }
}
