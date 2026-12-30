using System;
using System.Collections.Generic;
using System.Globalization;
using SmartBlocks.Model;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SmartBlocks.UI
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class SmartBlocksUI_Flight : SmartBlocksUI { }

    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public sealed class SmartBlocksUI_Editor : SmartBlocksUI { }

    /// <summary>
    /// VectorHUD-native pure-vector Unity uGUI editor for SmartBlocks (IF / DELAY / THEN).
    /// Enforces VectorHUD DESIGN_GUIDE.md + no-ui-bullshit invariants:
    /// - Stepped Matte Tactical Aerospace surfaces (#0A0D12 / #0A0C10 / #080A0E / #11151C / #06080B) with uniform 1 px seams.
    /// - Fixed-size, header-draggable window (0 px cursor drift; anchored popovers never shift scroll or cards).
    /// - 3 px floating overlay scrollbars (0 px layout footprint, auto-hidden when not overflowing).
    /// - Pure-vector glyphs & calibrated KSP TMP SDF typography (zero Unicode tofu, zero bitmap blur).
    /// - Direct-keyboard TMP_InputField numerics (zero spin arrows) + 0 B/frame steady-state Flight telemetry.
    /// - Zero overhead (Canvas inactive + MonoBehaviour disabled) when closed; F2 hide-UI synced; airtight VAB locks.
    /// </summary>
    public class SmartBlocksUI : MonoBehaviour
    {
        private static SmartBlocksUI _instance;
        private static Vector2? _savedWindowPos;
        private static float _uiScale = 1.0f;

        private const string HoverLockId = "SmartBlocks_HoverLock";
        private const string TypingLockId = "SmartBlocks_TypingLock";

        // Fixed outer geometry (760 x 486 — compact tactical aerospace proportion, 0 px drift)
        private const float WinWidth = 760f;
        private const float WinHeight = 486f;
        private const float HeaderH = 28f;
        private const float FooterH = 28f;
        private const float SidebarW = 192f;
        private const float ToolbarH = 32f;
        private const float WorkspaceW = WinWidth - SidebarW - 2f; // 566 px
        private const float BodyH = WinHeight - HeaderH;           // 458 px
        private const float CardW = WorkspaceW - 20f;              // 546 px
        private const float RowCtrlH = 22f;

        private const float PickBannerW = 500f;
        private const float PickBannerH = 32f;

        private static readonly ConditionType[] CommonConditions =
        {
            ConditionType.Altitude,
            ConditionType.Resource,
            ConditionType.SRBMonitor,
            ConditionType.Speed,
            ConditionType.Orbit,
            ConditionType.FlightEvent
        };

        private static readonly ConditionType[] AdvancedConditions =
        {
            ConditionType.Atmosphere,
            ConditionType.VesselSituation,
            ConditionType.CommNet,
            ConditionType.Proximity,
            ConditionType.RadioSignal,
            ConditionType.ProgramFinished
        };

        private static readonly ActionType[] CommonActions =
        {
            ActionType.Stage,
            ActionType.PartAction,
            ActionType.ActionGroup,
            ActionType.Throttle,
            ActionType.SASMode,
            ActionType.StopTimeWarp
        };

        private static readonly ActionType[] AdvancedActions =
        {
            ActionType.PartFuelFlow,
            ActionType.SendRadio,
            ActionType.ControlProgram,
            ActionType.Alert
        };

        private static readonly string[] CondCardTags =
        {
            "ALTITUDE", "SPEED", "ORBIT", "RESOURCE", "SRB", "ATMO",
            "EVENT", "SITUATION", "COMMNET", "PROXIMITY", "RADIO", "PROG DONE"
        };

        private static readonly string[] ActCardTags =
        {
            "STAGE", "ACT GROUP", "THROTTLE", "SAS MODE", "FUEL FLOW",
            "SEND RADIO", "STOP WARP", "CTRL PROG", "ALERT", "PART ACT"
        };

        private static readonly string[] ProximitySourceOptions =
        {
            "Target Vessel",
            "Ch 1", "Ch 2", "Ch 3", "Ch 4", "Ch 5",
            "Ch 6", "Ch 7", "Ch 8", "Ch 9", "Ch 10",
            "Ch 11", "Ch 12", "Ch 13", "Ch 14", "Ch 15",
            "Ch 16", "Ch 17", "Ch 18", "Ch 19", "Ch 20"
        };

        private static readonly float[] ScalePresets = { 0.85f, 1.00f, 1.15f };
        private static readonly Vector3[] CornerScratch = new Vector3[4];

        // Active runtime state
        private ModuleSmartBlocks _activeModule;
        private int _selectedProgramId = -1;
        private bool _isOpen;
        private bool _f2Hidden;

        private bool _hoverLockActive;
        private int _deferredHoverUnlockFrames;
        private bool _typingLockActive;

        // 2-click inline Delete safeguard (0 px layout jitter)
        private int _confirmDeleteProgId = -1;
        private float _confirmDeleteUntil;

        private float _nextLivePoll;
        private string _openPopoverKey;

        // Scratch & helpers (zero steady-state GC)
        private readonly SmartBlocksPartPicker _partPicker = new SmartBlocksPartPicker();
        private readonly SmartBlocksFormatter _fmt = new SmartBlocksFormatter(48);
        private readonly List<string> _cachedResources = new List<string>(16);
        private readonly List<Part> _cachedStageParts = new List<Part>(32);
        private readonly List<Part> _resolveCheckScratch = new List<Part>(4);
        private readonly List<PartActionOption> _cachedPartActions = new List<PartActionOption>(16);

        // Live 5 Hz Flight binding refs
        private readonly List<SidebarLiveRow> _sidebarLiveRows = new List<SidebarLiveRow>(16);
        private readonly List<ConditionLiveRef> _condLiveRefs = new List<ConditionLiveRef>(8);

        private sealed class SidebarLiveRow
        {
            public BlockProgram Program;
            public SmartBlocksVectorGraphic Pip;
            public TextMeshProUGUI NameLbl;
            public TextMeshProUGUI MetaLbl;
            public int LastStateHash;
        }

        private sealed class ConditionLiveRef
        {
            public ConditionBlock Condition;
            public SmartBlocksVectorGraphic CardBg;
            public SmartBlocksVectorGraphic Dot;
            public TextMeshProUGUI LiveLbl;
            public bool LastResult;
            public bool LastValid;
            public bool Initialized;
        }

        // Canvas & static shell elements
        private GameObject _canvasGo;
        private GameObject _windowGo;
        private RectTransform _windowRt;
        private SmartBlocksVectorGraphic _windowBg;

        private TextMeshProUGUI _headerPartLbl;
        private Button _masterBtn;
        private SmartBlocksVectorGraphic _masterBg;
        private TextMeshProUGUI _masterLbl;

        private ScrollRect _sidebarScroll;
        private RectTransform _sidebarContent;
        private Button _tmplFooterBtn;
        private Button _optFooterBtn;

        private GameObject _emptyWorkspaceGo;
        private GameObject _activeWorkspaceGo;
        private TMP_InputField _progNameInp;
        private Button _onceSegBtn, _repeatSegBtn;
        private TextMeshProUGUI _onceSegLbl, _repeatSegLbl;
        private Button _rearmBtn;
        private Button _delBtn;
        private TextMeshProUGUI _delLbl;

        private ScrollRect _workspaceScroll;
        private RectTransform _workspaceContent;
        private TextMeshProUGUI _footerStatusLbl;

        // Active Delay live controls (updated in-place so typing never loses focus)
        private TextMeshProUGUI _delayRemLbl;
        private GameObject _delayImmediateGo;
        private Button _delayCancelBtn;
        private SmartBlocksVectorGraphic _delayCancelDot;
        private SmartBlocksVectorGraphic _delayProgBar;
        private LayoutElement _delayCardLayout;

        // Floating anchored popover overlay (0 px drift!)
        private GameObject _overlayGo;
        private RectTransform _popoverBoxRt;
        private RectTransform _popoverBodyRt;
        private TextMeshProUGUI _popoverTitleLbl;
        private TextMeshProUGUI _popoverHintLbl;

        // 3D Part Pick Banner & Cursor Tooltip
        private GameObject _pickBannerGo;
        private RectTransform _pickBannerRt;
        private TextMeshProUGUI _pickBannerTitle;
        private GameObject _cursorTipGo;
        private RectTransform _cursorTipRt;
        private SmartBlocksVectorGraphic _cursorTipBg;
        private TextMeshProUGUI _cursorTipLbl;
        private string _lastTipText;
        private bool _lastTipValid;

        // =========================================================================
        // LIFECYCLE & PUBLIC API
        // =========================================================================

        private void Awake()
        {
            _instance = this;
            enabled = false;
            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);
        }

        private void OnDestroy()
        {
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            CloseInternal(immediateUnlock: true);
            if (_canvasGo != null)
            {
                Destroy(_canvasGo);
                _canvasGo = null;
            }
            if (_instance == this) _instance = null;
        }

        public static void OpenFor(ModuleSmartBlocks module)
        {
            if (_instance == null || module == null) return;
            _instance.OpenInternal(module);
        }

        public static void NotifyModuleDestroyed(ModuleSmartBlocks module)
        {
            if (_instance != null && _instance._activeModule == module)
                _instance.CloseInternal(immediateUnlock: true);
        }

        public static void NotifyModuleTargetsRefreshed(ModuleSmartBlocks module)
        {
            if (_instance != null && _instance._isOpen && _instance._activeModule == module &&
                !_instance._partPicker.IsPicking && !_instance.IsTypingInOurInputField())
                _instance.RebuildAll(preserveScroll: true);
        }

        private void OnHideUI()
        {
            _f2Hidden = true;
            if (_canvasGo != null) _canvasGo.SetActive(false);
        }

        private void OnShowUI()
        {
            _f2Hidden = false;
            if (_canvasGo != null && _isOpen) _canvasGo.SetActive(true);
        }

        private void OpenInternal(ModuleSmartBlocks module)
        {
            EnsureCanvasBuilt();

            _partPicker.CancelPick(immediateUnlock: true);
            _activeModule = module;
            _activeModule.SyncAllTargetsWithCurrentCraft();
            _isOpen = true;
            _confirmDeleteProgId = -1;
            ClosePopover();

            if (_activeModule.Programs.Count > 0)
            {
                if (_activeModule.FindProgramById(_selectedProgramId) == null)
                    _selectedProgramId = _activeModule.Programs[0].Id;
            }
            else
            {
                _selectedProgramId = -1;
            }

            _canvasGo.SetActive(!_f2Hidden);
            _windowGo.SetActive(true);
            _pickBannerGo.SetActive(false);
            _cursorTipGo.SetActive(false);

            ApplyWindowScaleAndClamp();
            RebuildAll(preserveScroll: false);
            _nextLivePoll = 0f;
            enabled = true;
        }

        private void CloseInternal(bool immediateUnlock = false)
        {
            _isOpen = false;
            _activeModule = null;
            _confirmDeleteProgId = -1;
            ClosePopover();
            _partPicker.CancelPick(immediateUnlock);
            _partPicker.ClearAllHighlights();
            ReleaseTypingLock();

            if (_canvasGo != null) _canvasGo.SetActive(false);

            if (immediateUnlock)
            {
                ReleaseHoverLockNow();
                enabled = false;
            }
            else if (_hoverLockActive)
            {
                _deferredHoverUnlockFrames = 3;
            }
            else if (!_partPicker.HasPendingUnlock)
            {
                enabled = false;
            }
        }

        // =========================================================================
        // PER-FRAME UPDATE (Zero steady-state GC; 5 Hz Flight telemetry refresh)
        // =========================================================================

        private void Update()
        {
            _partPicker.TickDeferredUnlock();
            TickDeferredHoverUnlock();

            if (!_isOpen)
            {
                if (!_hoverLockActive && !_partPicker.HasPendingUnlock && !_typingLockActive)
                    enabled = false;
                return;
            }

            if (_activeModule == null || _activeModule.part == null)
            {
                CloseInternal(immediateUnlock: true);
                return;
            }

            if (_f2Hidden)
            {
                ReleaseHoverLockNow();
                ReleaseTypingLock();
                return;
            }

            // 3D Part Pick Mode active
            if (_partPicker.IsPicking)
            {
                ReleaseHoverLockNow();
                ReleaseTypingLock();
                UpdatePickModeFrame();
                return;
            }

            // Delete confirmation auto-timeout
            if (_confirmDeleteProgId != -1 && Time.unscaledTime > _confirmDeleteUntil)
            {
                _confirmDeleteProgId = -1;
                RefreshDeleteButtonVisual();
            }

            // Keyboard handling (Escape blurs focused input or closes open popover)
            bool typing = IsTypingInOurInputField();
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (typing && EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                    typing = false;
                }
                else if (_overlayGo != null && _overlayGo.activeSelf)
                {
                    ClosePopover();
                }
            }

            UpdateInputLocks(typing);

            // Live 5 Hz Flight telemetry & status refresh (0 B/frame GC)
            if (HighLogic.LoadedSceneIsFlight && Time.unscaledTime >= _nextLivePoll)
            {
                _nextLivePoll = Time.unscaledTime + 0.2f;
                RefreshFlightLiveValues();
            }
        }

        private void UpdatePickModeFrame()
        {
            float bw = PickBannerW * _uiScale;
            float bh = PickBannerH * _uiScale;
            float bx = Mathf.Round((Screen.width - bw) * 0.5f);
            float by = 44f;
            _pickBannerRt.anchoredPosition = new Vector2(bx, -by);
            _pickBannerRt.localScale = new Vector3(_uiScale, _uiScale, 1f);

            Rect bannerGuiRect = new Rect(bx, by, bw, bh);
            _partPicker.UpdatePicking(bannerGuiRect);

            if (!_partPicker.IsPicking)
            {
                ExitPickModeToWindow();
                return;
            }

            // Update cursor tooltip
            string tip = _partPicker.HoverTooltip;
            if (!string.IsNullOrEmpty(tip))
            {
                if (!_cursorTipGo.activeSelf) _cursorTipGo.SetActive(true);
                bool valid = _partPicker.HoverIsValid;
                if (!string.Equals(tip, _lastTipText, StringComparison.Ordinal) || valid != _lastTipValid)
                {
                    _lastTipText = tip;
                    _lastTipValid = valid;
                    _cursorTipLbl.text = tip;
                    _cursorTipLbl.color = valid ? SmartBlocksTheme.Fg : SmartBlocksTheme.Danger;
                    _cursorTipBg.BorderColor = valid ? SmartBlocksTheme.Ok : SmartBlocksTheme.Danger;
                    _cursorTipBg.SetVerticesDirty();
                    float tw = Mathf.Clamp(_cursorTipLbl.preferredWidth + 16f, 80f, 340f);
                    _cursorTipRt.sizeDelta = new Vector2(tw, 22f);
                }

                float mx = Input.mousePosition.x;
                float my = Screen.height - Input.mousePosition.y;
                float w = _cursorTipRt.sizeDelta.x * _uiScale;
                float h = _cursorTipRt.sizeDelta.y * _uiScale;
                float tx = mx + 16f;
                float ty = my + 14f;
                if (tx + w > Screen.width - 8f) tx = mx - w - 12f;
                if (ty + h > Screen.height - 8f) ty = my - h - 10f;
                _cursorTipRt.anchoredPosition = new Vector2(Mathf.Round(tx), -Mathf.Round(ty));
                _cursorTipRt.localScale = new Vector3(_uiScale, _uiScale, 1f);
            }
            else if (_cursorTipGo.activeSelf)
            {
                _cursorTipGo.SetActive(false);
            }
        }

        private void StartPickMode(PartTargetRef target, PartFilterKind filter, Action<Part> onPicked)
        {
            ClosePopover();
            _partPicker.ClearUiHighlight();
            _windowGo.SetActive(false);
            _pickBannerGo.SetActive(true);
            _cursorTipGo.SetActive(false);
            _lastTipText = null;

            string filterLabel = filter == PartFilterKind.IsSRB ? "SRB BOOSTER"
                : (filter == PartFilterKind.HasResources ? "FUEL TANK OR BATTERY"
                : (filter == PartFilterKind.HasActions ? "PART WITH ACTIONS"
                : (filter == PartFilterKind.HasResourcesOrCrossfeed ? "TANK OR CROSSFEED PART" : "TARGET PART")));
            _pickBannerTitle.text = "PICK " + filterLabel;

            ReleaseHoverLockNow();
            ReleaseTypingLock();

            _partPicker.BeginPick(_activeModule, target, filter, picked =>
            {
                onPicked?.Invoke(picked);
            });
        }

        private void ExitPickModeToWindow()
        {
            _pickBannerGo.SetActive(false);
            _cursorTipGo.SetActive(false);
            if (_isOpen && _activeModule != null)
            {
                _windowGo.SetActive(true);
                RebuildAll(preserveScroll: true);
            }
        }

        // =========================================================================
        // LAZY CANVAS & STATIC SHELL CONSTRUCTION (Built once per scene)
        // =========================================================================

        private void EnsureCanvasBuilt()
        {
            if (_canvasGo != null) return;

            _canvasGo = new GameObject("SmartBlocks_RootCanvas");
            _canvasGo.layer = 5;
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 110;

            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            _canvasGo.AddComponent<GraphicRaycaster>();

            BuildMainWindowShell(_canvasGo.transform);
            BuildPickBannerAndTooltip(_canvasGo.transform);

            _canvasGo.SetActive(false);
        }

        private void BuildMainWindowShell(Transform root)
        {
            _windowGo = SmartBlocksTheme.CreateUIObject("SmartBlocks_Window", root);
            _windowRt = _windowGo.GetComponent<RectTransform>();
            SmartBlocksTheme.SetTopLeft(_windowRt, 120f, 90f, WinWidth, WinHeight);

            _windowBg = _windowGo.AddComponent<SmartBlocksVectorGraphic>();
            _windowBg.FillColor = SmartBlocksTheme.PopupBg;
            _windowBg.BorderColor = SmartBlocksTheme.LineStrong;
            _windowBg.BorderThickness = 1f;
            _windowBg.raycastTarget = true;

            // -----------------------------------------------------------------
            // TOP HEADER BAR (28 px, Surface1, draggable — VectorHUD PopupFrame)
            // -----------------------------------------------------------------
            var headerBg = SmartBlocksTheme.CreatePanel("Header", _windowGo.transform, SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, 1f, true);
            headerBg.BorderTop = false;
            headerBg.BorderLeft = false;
            headerBg.BorderRight = false;
            SmartBlocksTheme.SetTopLeft(headerBg.rectTransform, 1f, 1f, WinWidth - 2f, HeaderH - 1f);

            var drag = headerBg.gameObject.AddComponent<HeaderDragProxy>();
            drag.Owner = this;

            var titleLbl = SmartBlocksTheme.CreateText("Title", headerBg.transform, "SMARTBLOCKS", 9f, SmartBlocksTheme.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(titleLbl.rectTransform, 10f, 0f, 94f, HeaderH - 1f);

            var sepLbl = SmartBlocksTheme.CreateText("Sep", headerBg.transform, "/", 8.5f, SmartBlocksTheme.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(sepLbl.rectTransform, 104f, 0f, 10f, HeaderH - 1f);

            _headerPartLbl = SmartBlocksTheme.CreateText("PartName", headerBg.transform, "", 8.5f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, useEllipsis: true);
            SmartBlocksTheme.SetTopLeft(_headerPartLbl.rectTransform, 116f, 0f, 490f, HeaderH - 1f);

            _masterBtn = SmartBlocksTheme.CreateButton("MasterBtn", headerBg.transform, "ARMED", 8f, () =>
            {
                if (_activeModule == null) return;
                _activeModule.MasterArmed = !_activeModule.MasterArmed;
                _activeModule.NotifyProgramsChanged();
                RefreshHeaderMasterButton();
            }, out _masterBg, out _masterLbl, TextAlignmentOptions.Center, FontStyles.Bold, false);
            SmartBlocksTheme.Stretch(_masterLbl.rectTransform, 14f, 0f, 4f, 0f);
            _masterBg.GlyphAlign = GlyphAnchor.Left;
            _masterBg.GlyphInset = 10f;
            SmartBlocksTheme.SetTopRight(_masterBg.rectTransform, 30f, 3f, 78f, 20f);

            SmartBlocksTheme.CreateIconButton("CloseBtn", headerBg.transform, SmartBlocksGlyph.Cross,
                () => CloseInternal(immediateUnlock: false), out var closeBg,
                Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Danger);
            SmartBlocksTheme.SetTopRight(closeBg.rectTransform, 5f, 3f, 20f, 20f);

            // -----------------------------------------------------------------
            // LEFT SIDEBAR (192 px, WingBg, 1 px right seam)
            // -----------------------------------------------------------------
            var sideBg = SmartBlocksTheme.CreatePanel("Sidebar", _windowGo.transform, SmartBlocksTheme.WingBg, SmartBlocksTheme.Line, 1f, false);
            sideBg.BorderTop = false;
            sideBg.BorderLeft = false;
            sideBg.BorderBottom = false;
            SmartBlocksTheme.SetTopLeft(sideBg.rectTransform, 1f, HeaderH, SidebarW, BodyH - 1f);

            // Sidebar top CTA bar (+ NEW)
            var sideTop = SmartBlocksTheme.CreatePanel("SideTop", sideBg.transform, SmartBlocksTheme.Surface1, SmartBlocksTheme.LineSoft, 1f, false);
            sideTop.BorderTop = false; sideTop.BorderLeft = false; sideTop.BorderRight = false;
            SmartBlocksTheme.SetTopLeft(sideTop.rectTransform, 0f, 0f, SidebarW - 1f, ToolbarH);

            var newBtn = SmartBlocksTheme.CreateButton("NewProgBtn", sideTop.transform, "+ NEW PROGRAM", 8f, () =>
            {
                if (_activeModule == null) return;
                BlockProgram created = _activeModule.CreateNewProgram();
                _selectedProgramId = created.Id;
                _confirmDeleteProgId = -1;
                ClosePopover();
                RebuildAll(preserveScroll: false);
            }, out var newBg, out _);
            SmartBlocksTheme.StyleButton(newBtn,
                SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
            SmartBlocksTheme.SetTopLeft(newBg.rectTransform, 8f, 5f, SidebarW - 17f, RowCtrlH);

            // Sidebar 3 px overlay-scrollable program list
            var sideListHost = SmartBlocksTheme.CreateUIObject("SideListHost", sideBg.transform);
            SmartBlocksTheme.SetTopLeft(sideListHost.GetComponent<RectTransform>(), 0f, ToolbarH, SidebarW - 1f, BodyH - 1f - ToolbarH - FooterH);
            _sidebarScroll = SmartBlocksTheme.CreateOverlayScrollView(sideListHost.transform, out _sidebarContent, spacing: 2f, padLeft: 6, padRight: 6, padTop: 6, padBottom: 6);

            // Sidebar footer (TEMPLATES | OPT)
            var sideFoot = SmartBlocksTheme.CreatePanel("SideFoot", sideBg.transform, SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, 1f, false);
            sideFoot.BorderBottom = false; sideFoot.BorderLeft = false; sideFoot.BorderRight = false;
            SmartBlocksTheme.SetTopLeft(sideFoot.rectTransform, 0f, BodyH - 1f - FooterH, SidebarW - 1f, FooterH);

            _tmplFooterBtn = SmartBlocksTheme.CreateButton("TemplatesBtn", sideFoot.transform, "TEMPLATES", 7.6f, () =>
            {
                ToggleAnchoredPopover("templates", _tmplFooterBtn.GetComponent<RectTransform>(), preferAbove: true, OpenTemplatesPopover);
            }, out var tBg, out _);
            SmartBlocksTheme.SetTopLeft(tBg.rectTransform, 7f, 4f, 102f, 20f);

            _optFooterBtn = SmartBlocksTheme.CreateButton("OptionsBtn", sideFoot.transform, "OPT", 7.6f, () =>
            {
                ToggleAnchoredPopover("options", _optFooterBtn.GetComponent<RectTransform>(), preferAbove: true, OpenOptionsPopover);
            }, out var oBg, out _);
            SmartBlocksTheme.SetTopLeft(oBg.rectTransform, 113f, 4f, 70f, 20f);

            // -----------------------------------------------------------------
            // RIGHT WORKSPACE (566 px, PanelBg)
            // -----------------------------------------------------------------
            var workBg = SmartBlocksTheme.CreatePanel("Workspace", _windowGo.transform, SmartBlocksTheme.PanelBg, Color.clear, 0f, false);
            SmartBlocksTheme.SetTopLeft(workBg.rectTransform, 1f + SidebarW, HeaderH, WorkspaceW, BodyH - 1f);

            // Empty placeholder (only shown when vessel command part has 0 programs)
            _emptyWorkspaceGo = SmartBlocksTheme.CreateUIObject("EmptyWorkspace", workBg.transform);
            SmartBlocksTheme.Stretch(_emptyWorkspaceGo.GetComponent<RectTransform>(), 0f, 0f, 0f, FooterH);
            var emptyLbl = SmartBlocksTheme.CreateText("EmptyLbl", _emptyWorkspaceGo.transform, "NO PROGRAM SELECTED", 8.5f, SmartBlocksTheme.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
            SmartBlocksTheme.Stretch(emptyLbl.rectTransform);

            // Active Program container (Toolbar + Scrollable 3-Zone stage)
            _activeWorkspaceGo = SmartBlocksTheme.CreateUIObject("ActiveWorkspace", workBg.transform);
            SmartBlocksTheme.Stretch(_activeWorkspaceGo.GetComponent<RectTransform>(), 0f, 0f, 0f, FooterH);

            var tbBg = SmartBlocksTheme.CreatePanel("Toolbar", _activeWorkspaceGo.transform, SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, 1f, false);
            tbBg.BorderTop = false; tbBg.BorderLeft = false; tbBg.BorderRight = false;
            SmartBlocksTheme.SetTopLeft(tbBg.rectTransform, 0f, 0f, WorkspaceW, ToolbarH);

            _progNameInp = SmartBlocksTheme.CreateInputField("ProgNameInp", tbBg.transform, "", "Program name...", 8.5f,
                TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft, 36);
            SmartBlocksTheme.SetTopLeft(_progNameInp.GetComponent<RectTransform>(), 10f, 5f, 188f, RowCtrlH);
            _progNameInp.onValueChanged.AddListener(OnProgramNameChanged);
            _progNameInp.onEndEdit.AddListener(_ => _activeModule?.NotifyProgramsChanged());

            // Execution Mode Segmented Control (ONCE | REPEAT)
            var modeTrack = SmartBlocksTheme.CreatePanel("ModeTrack", tbBg.transform, SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, 1f, false);
            SmartBlocksTheme.SetTopLeft(modeTrack.rectTransform, 206f, 5f, 98f, RowCtrlH);

            _onceSegBtn = SmartBlocksTheme.CreateButton("OnceBtn", modeTrack.transform, "ONCE", 7.5f, () => SetExecutionMode(ProgramExecutionMode.Once), out var onBg, out _onceSegLbl);
            SmartBlocksTheme.SetTopLeft(onBg.rectTransform, 2f, 2f, 45f, 18f);

            _repeatSegBtn = SmartBlocksTheme.CreateButton("RepeatBtn", modeTrack.transform, "REPEAT", 7.5f, () => SetExecutionMode(ProgramExecutionMode.AutoReset), out var rpBg, out _repeatSegLbl);
            SmartBlocksTheme.SetTopLeft(rpBg.rectTransform, 49f, 2f, 47f, 18f);

            // Toolbar right buttons: RE-ARM (context auto-hide), COPY, DEL/CONFIRM
            _rearmBtn = SmartBlocksTheme.CreateButton("RearmBtn", tbBg.transform, "RE-ARM", 7.6f, () =>
            {
                BlockProgram p = GetSelectedProgram();
                if (p == null) return;
                p.ResetRuntime();
                _confirmDeleteProgId = -1;
                _activeModule.NotifyProgramsChanged();
                RebuildAll(preserveScroll: true);
            }, out var raBg, out _);
            SmartBlocksTheme.StyleButton(_rearmBtn,
                SmartBlocksTheme.AmberFill, SmartBlocksTheme.Amber, SmartBlocksTheme.Amber,
                SmartBlocksTheme.AmberHover, SmartBlocksTheme.Amber, SmartBlocksTheme.Fg);
            SmartBlocksTheme.SetTopRight(raBg.rectTransform, 114f, 5f, 54f, RowCtrlH);

            var copyBtn = SmartBlocksTheme.CreateButton("CopyBtn", tbBg.transform, "COPY", 7.6f, () =>
            {
                BlockProgram p = GetSelectedProgram();
                if (p == null || _activeModule == null) return;
                BlockProgram dup = _activeModule.DuplicateProgram(p);
                if (dup != null) _selectedProgramId = dup.Id;
                _confirmDeleteProgId = -1;
                ClosePopover();
                RebuildAll(preserveScroll: false);
            }, out var cpBg, out _);
            SmartBlocksTheme.SetTopRight(cpBg.rectTransform, 68f, 5f, 42f, RowCtrlH);

            _delBtn = SmartBlocksTheme.CreateButton("DelBtn", tbBg.transform, "DEL", 7.6f, OnDeleteButtonClicked, out var dlBg, out _delLbl);
            SmartBlocksTheme.SetTopRight(dlBg.rectTransform, 10f, 5f, 54f, RowCtrlH);

            // Workspace 3 px overlay-scrollable 3-Zone stage
            var wsScrollHost = SmartBlocksTheme.CreateUIObject("WorkScrollHost", _activeWorkspaceGo.transform);
            SmartBlocksTheme.SetTopLeft(wsScrollHost.GetComponent<RectTransform>(), 0f, ToolbarH, WorkspaceW, BodyH - 1f - ToolbarH - FooterH);
            _workspaceScroll = SmartBlocksTheme.CreateOverlayScrollView(wsScrollHost.transform, out _workspaceContent, spacing: 6f, padLeft: 10, padRight: 10, padTop: 8, padBottom: 12);

            // Workspace Bottom Footer (28 px, flush with sidebar footer)
            var workFoot = SmartBlocksTheme.CreatePanel("WorkFoot", workBg.transform, SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, 1f, false);
            workFoot.BorderBottom = false; workFoot.BorderLeft = false; workFoot.BorderRight = false;
            SmartBlocksTheme.SetTopLeft(workFoot.rectTransform, 0f, BodyH - 1f - FooterH, WorkspaceW, FooterH);

            _footerStatusLbl = SmartBlocksTheme.CreateText("FootStatus", workFoot.transform, "", 7.8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            SmartBlocksTheme.SetTopLeft(_footerStatusLbl.rectTransform, 10f, 0f, 404f, FooterH);

            var resetAllBtn = SmartBlocksTheme.CreateButton("ResetAllBtn", workFoot.transform, "RESET ALL", 7.6f, () =>
            {
                if (_activeModule == null) return;
                _activeModule.ResetAllPrograms();
                ClosePopover();
                RebuildAll(preserveScroll: true);
            }, out var rstBg, out _);
            SmartBlocksTheme.SetTopRight(rstBg.rectTransform, 68f, 4f, 72f, 20f);

            var doneBtn = SmartBlocksTheme.CreateButton("DoneBtn", workFoot.transform, "DONE", 8f, () => CloseInternal(immediateUnlock: false), out var dnBg, out _);
            SmartBlocksTheme.StyleButton(doneBtn,
                SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
            SmartBlocksTheme.SetTopRight(dnBg.rectTransform, 8f, 4f, 54f, 20f);

            // -----------------------------------------------------------------
            // FLOATING ANCHORED POPOVER OVERLAY (Zero-Cursor-Drift Layer)
            // -----------------------------------------------------------------
            _overlayGo = SmartBlocksTheme.CreateUIObject("PopoverOverlay", _windowGo.transform);
            SmartBlocksTheme.Stretch(_overlayGo.GetComponent<RectTransform>());

            // Transparent click-outside scrim
            var scrimGo = SmartBlocksTheme.CreateUIObject("Scrim", _overlayGo.transform);
            SmartBlocksTheme.Stretch(scrimGo.GetComponent<RectTransform>());
            var scrimImg = scrimGo.AddComponent<Image>();
            scrimImg.color = new Color(0f, 0f, 0f, 0.01f);
            scrimImg.raycastTarget = true;
            var scrimBtn = scrimGo.AddComponent<Button>();
            scrimBtn.transition = Selectable.Transition.None;
            scrimBtn.onClick.AddListener(ClosePopover);

            // Crisp VectorHUD matte popover box
            var popBg = SmartBlocksTheme.CreatePanel("PopoverBox", _overlayGo.transform, SmartBlocksTheme.PopupBg, SmartBlocksTheme.Accent, 1f, true);
            _popoverBoxRt = popBg.rectTransform;

            var popHead = SmartBlocksTheme.CreatePanel("PopHead", popBg.transform, SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, 1f, false);
            popHead.BorderTop = false; popHead.BorderLeft = false; popHead.BorderRight = false;
            var phRt = popHead.rectTransform;
            phRt.anchorMin = new Vector2(0f, 1f); phRt.anchorMax = new Vector2(1f, 1f);
            phRt.pivot = new Vector2(0.5f, 1f); phRt.anchoredPosition = Vector2.zero; phRt.sizeDelta = new Vector2(0f, 24f);

            _popoverTitleLbl = SmartBlocksTheme.CreateText("PopTitle", popHead.transform, "", 8f, SmartBlocksTheme.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            SmartBlocksTheme.Stretch(_popoverTitleLbl.rectTransform, 8f, 0f, 90f, 0f);

            _popoverHintLbl = SmartBlocksTheme.CreateText("PopHint", popHead.transform, "", 7.2f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Normal, true);
            SmartBlocksTheme.Stretch(_popoverHintLbl.rectTransform, 80f, 0f, 26f, 0f);

            SmartBlocksTheme.CreateIconButton("PopClose", popHead.transform, SmartBlocksGlyph.Cross, ClosePopover, out var pcBg,
                Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Danger);
            SmartBlocksTheme.SetTopRight(pcBg.rectTransform, 3f, 2f, 20f, 20f);

            var popBodyGo = SmartBlocksTheme.CreateUIObject("PopBody", popBg.transform);
            _popoverBodyRt = popBodyGo.GetComponent<RectTransform>();
            SmartBlocksTheme.Stretch(_popoverBodyRt, 6f, 28f, 6f, 6f);

            _overlayGo.SetActive(false);
        }

        private void BuildPickBannerAndTooltip(Transform root)
        {
            var banBg = SmartBlocksTheme.CreatePanel("PickBanner", root, SmartBlocksTheme.PopupBg, SmartBlocksTheme.Accent, 1f, true);
            _pickBannerGo = banBg.gameObject;
            _pickBannerRt = banBg.rectTransform;
            SmartBlocksTheme.SetTopLeft(_pickBannerRt, 200f, 44f, PickBannerW, PickBannerH);

            var icon = SmartBlocksTheme.CreatePanel("PickIcon", banBg.transform, Color.clear, Color.clear, 0f, false);
            icon.Glyph = SmartBlocksGlyph.Crosshair;
            icon.GlyphColor = SmartBlocksTheme.Accent;
            SmartBlocksTheme.SetTopLeft(icon.rectTransform, 8f, 6f, 20f, 20f);

            _pickBannerTitle = SmartBlocksTheme.CreateText("PickTitle", banBg.transform, "PICK PART", 8.8f, SmartBlocksTheme.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(_pickBannerTitle.rectTransform, 32f, 0f, 224f, PickBannerH);

            var hint = SmartBlocksTheme.CreateText("PickHint", banBg.transform, "RMB ORBIT · ESC CANCEL", 7.6f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            SmartBlocksTheme.SetTopRight(hint.rectTransform, 76f, 0f, 166f, PickBannerH);

            var cancelBtn = SmartBlocksTheme.CreateButton("CancelPick", banBg.transform, "CANCEL", 7.8f, () =>
            {
                _partPicker.CancelPick(immediateUnlock: false);
                ExitPickModeToWindow();
            }, out var cBg, out _);
            SmartBlocksTheme.StyleButton(cancelBtn,
                SmartBlocksTheme.Surface1, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg2,
                SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Danger);
            SmartBlocksTheme.SetTopRight(cBg.rectTransform, 6f, 6f, 62f, 20f);

            _pickBannerGo.SetActive(false);

            // Floating cursor tooltip (non-raycast)
            _cursorTipBg = SmartBlocksTheme.CreatePanel("PickTooltip", root, SmartBlocksTheme.PopupBg, SmartBlocksTheme.Ok, 1f, false);
            _cursorTipGo = _cursorTipBg.gameObject;
            _cursorTipRt = _cursorTipBg.rectTransform;
            SmartBlocksTheme.SetTopLeft(_cursorTipRt, 0f, 0f, 160f, 22f);

            _cursorTipLbl = SmartBlocksTheme.CreateText("TipTxt", _cursorTipBg.transform, "", 8.2f, SmartBlocksTheme.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            SmartBlocksTheme.Stretch(_cursorTipLbl.rectTransform, 7f, 0f, 7f, 0f);
            _cursorTipGo.SetActive(false);
        }

        // =========================================================================
        // FULL & TARGETED UI REBUILDS (Scroll-Preserving, Zero-Cursor-Drift)
        // =========================================================================

        private void RebuildAll(bool preserveScroll)
        {
            if (_activeModule == null) return;
            _partPicker.ClearUiHighlight();

            _headerPartLbl.text = PartTargetRef.BuildPartDisplayName(_activeModule.part).ToUpperInvariant();
            RefreshHeaderMasterButton();
            RebuildSidebar(preserveScroll);
            RebuildWorkspace(preserveScroll);
            RefreshFooterStatus();
        }

        private void RefreshHeaderMasterButton()
        {
            if (_activeModule == null || _masterBtn == null) return;
            bool armed = _activeModule.MasterArmed;
            _masterLbl.text = armed ? "ARMED" : "PAUSED";
            _masterBg.Glyph = armed ? SmartBlocksGlyph.Dot : SmartBlocksGlyph.DotHollow;
            if (armed)
            {
                SmartBlocksTheme.StyleButton(_masterBtn,
                    SmartBlocksTheme.OkFill, SmartBlocksTheme.Ok, SmartBlocksTheme.Ok,
                    SmartBlocksTheme.OkHover, SmartBlocksTheme.Ok, SmartBlocksTheme.Fg,
                    SmartBlocksTheme.Ok, SmartBlocksTheme.Ok);
            }
            else
            {
                SmartBlocksTheme.StyleButton(_masterBtn,
                    SmartBlocksTheme.AmberFill, SmartBlocksTheme.Amber, SmartBlocksTheme.Amber,
                    SmartBlocksTheme.AmberHover, SmartBlocksTheme.Amber, SmartBlocksTheme.Fg,
                    SmartBlocksTheme.Amber, SmartBlocksTheme.Amber);
            }
        }

        private void RebuildSidebar(bool preserveScroll)
        {
            float savedY = preserveScroll ? _sidebarContent.anchoredPosition.y : 0f;
            SmartBlocksTheme.ClearChildren(_sidebarContent);
            _sidebarLiveRows.Clear();

            if (_activeModule == null || _activeModule.Programs.Count == 0)
            {
                var empty = SmartBlocksTheme.CreateText("NoProgs", _sidebarContent, "NO PROGRAMS", 8f, SmartBlocksTheme.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
                var le = empty.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 28f;
                return;
            }

            double ut = HighLogic.LoadedSceneIsFlight ? Planetarium.GetUniversalTime() : 0.0;
            bool inFlight = HighLogic.LoadedSceneIsFlight;

            for (int i = 0; i < _activeModule.Programs.Count; i++)
            {
                BlockProgram prog = _activeModule.Programs[i];
                bool selected = prog.Id == _selectedProgramId;

                var rowGo = SmartBlocksTheme.CreateUIObject("ProgRow_" + prog.Id, _sidebarContent);
                var le = rowGo.AddComponent<LayoutElement>();
                le.preferredHeight = 26f;

                var rowBg = rowGo.AddComponent<SmartBlocksVectorGraphic>();
                rowBg.FillColor = selected ? SmartBlocksTheme.AccentFill : Color.clear;
                rowBg.BorderColor = selected ? SmartBlocksTheme.Accent : Color.clear;
                rowBg.BorderThickness = 1f;
                rowBg.raycastTarget = true;

                var rowBtn = rowGo.AddComponent<Button>();
                rowBtn.transition = Selectable.Transition.None;
                BlockProgram captured = prog;
                rowBtn.onClick.AddListener(() =>
                {
                    if (_selectedProgramId != captured.Id)
                    {
                        _selectedProgramId = captured.Id;
                        _confirmDeleteProgId = -1;
                        ClosePopover();
                        RebuildAll(preserveScroll: false);
                    }
                    else
                    {
                        ClosePopover();
                    }
                });

                var rowHover = rowGo.AddComponent<VectorHoverFeedback>();
                rowHover.Target = rowBg;
                if (selected)
                {
                    rowHover.SetColors(
                        SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg,
                        SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                }
                else
                {
                    rowHover.SetColors(
                        Color.clear, Color.clear, SmartBlocksTheme.Fg2,
                        SmartBlocksTheme.Surface1, SmartBlocksTheme.LineSoft, SmartBlocksTheme.Fg);
                }

                // Vector Enable Checkbox (16x16 visual inside 22x24 hit target)
                var chkHit = SmartBlocksTheme.CreateUIObject("ChkHit", rowGo.transform);
                SmartBlocksTheme.SetTopLeft(chkHit.GetComponent<RectTransform>(), 2f, 1f, 22f, 24f);
                var chkImg = chkHit.AddComponent<Image>();
                chkImg.color = Color.clear;
                chkImg.raycastTarget = true;

                var chkBox = SmartBlocksTheme.CreatePanel("ChkBox", chkHit.transform,
                    prog.Enabled ? SmartBlocksTheme.OkFill : SmartBlocksTheme.WellBg,
                    prog.Enabled ? SmartBlocksTheme.Ok : SmartBlocksTheme.LineStrong, 1f, false);
                chkBox.Glyph = prog.Enabled ? SmartBlocksGlyph.Check : SmartBlocksGlyph.None;
                chkBox.GlyphColor = SmartBlocksTheme.Ok;
                SmartBlocksTheme.SetTopLeft(chkBox.rectTransform, 3f, 4f, 15f, 15f);

                var chkBtn = chkHit.AddComponent<Button>();
                chkBtn.transition = Selectable.Transition.None;
                chkBtn.onClick.AddListener(() =>
                {
                    captured.SetEnabled(!captured.Enabled);
                    _activeModule.NotifyProgramsChanged();
                    RebuildSidebar(preserveScroll: true);
                    if (captured.Id == _selectedProgramId) RefreshToolbarAndFooter();
                });

                // Status Pip
                bool hasWarn = HasProgramConfigWarning(prog);
                var pip = SmartBlocksTheme.CreatePanel("Pip", rowGo.transform, Color.clear, Color.clear, 0f, false);
                pip.Glyph = hasWarn ? SmartBlocksGlyph.Warning : SmartBlocksGlyph.Dot;
                pip.GlyphColor = hasWarn ? SmartBlocksTheme.Amber : GetProgramStatusColor(prog);
                SmartBlocksTheme.SetTopLeft(pip.rectTransform, 25f, 7f, 10f, 12f);

                // Program Name
                string dispName = string.IsNullOrEmpty(prog.Name) ? ("Program " + prog.Id) : prog.Name;
                Color nameCol = !prog.Enabled ? SmartBlocksTheme.FgDim : (selected ? SmartBlocksTheme.Fg : SmartBlocksTheme.Fg2);
                var nameLbl = SmartBlocksTheme.CreateText("Name", rowGo.transform, dispName, 8.2f, nameCol,
                    TextAlignmentOptions.MidlineLeft, selected ? FontStyles.Bold : FontStyles.Normal, useEllipsis: true);
                SmartBlocksTheme.SetTopLeft(nameLbl.rectTransform, 37f, 0f, 102f, 26f);

                // Right-aligned status badge (blank when calmly armed — zero idle filler!)
                var metaLbl = SmartBlocksTheme.CreateText("Meta", rowGo.transform, "", 7.4f, SmartBlocksTheme.FgMuted,
                    TextAlignmentOptions.MidlineRight, FontStyles.Bold, useEllipsis: false);
                SmartBlocksTheme.SetTopRight(metaLbl.rectTransform, 5f, 0f, 40f, 26f);

                var liveRow = new SidebarLiveRow
                {
                    Program = prog,
                    Pip = pip,
                    NameLbl = nameLbl,
                    MetaLbl = metaLbl,
                    LastStateHash = int.MinValue
                };
                UpdateSidebarLiveRow(liveRow, ut, inFlight);
                _sidebarLiveRows.Add(liveRow);
            }

            if (preserveScroll)
                RestoreScroll(_sidebarScroll, _sidebarContent, savedY);
        }

        private void RebuildWorkspace(bool preserveScroll)
        {
            float savedY = preserveScroll ? _workspaceContent.anchoredPosition.y : 0f;
            SmartBlocksTheme.ClearChildren(_workspaceContent);
            _condLiveRefs.Clear();
            _delayRemLbl = null;
            _delayImmediateGo = null;
            _delayCancelBtn = null;
            _delayCancelDot = null;
            _delayProgBar = null;
            _delayCardLayout = null;

            BlockProgram prog = GetSelectedProgram();
            if (prog == null)
            {
                _emptyWorkspaceGo.SetActive(true);
                _activeWorkspaceGo.SetActive(false);
                return;
            }

            _emptyWorkspaceGo.SetActive(false);
            _activeWorkspaceGo.SetActive(true);

            // Sync Toolbar
            SmartBlocksTheme.SetInputTextQuiet(_progNameInp, prog.Name ?? string.Empty);
            RefreshToolbarAndFooter();

            // -----------------------------------------------------------------
            // ZONE 1: IF
            // -----------------------------------------------------------------
            BuildIfZone(prog);
            AddZoneSeam();

            // -----------------------------------------------------------------
            // ZONE 2: DELAY
            // -----------------------------------------------------------------
            BuildDelayZone(prog);
            AddZoneSeam();

            // -----------------------------------------------------------------
            // ZONE 3: THEN
            // -----------------------------------------------------------------
            BuildThenZone(prog);

            if (preserveScroll)
                RestoreScroll(_workspaceScroll, _workspaceContent, savedY);
        }

        private void RefreshToolbarAndFooter()
        {
            BlockProgram prog = GetSelectedProgram();
            if (prog == null) return;

            bool isOnce = prog.ExecutionMode == ProgramExecutionMode.Once;
            StyleSegmentedPill(_onceSegBtn, _onceSegLbl, isOnce);
            StyleSegmentedPill(_repeatSegBtn, _repeatSegLbl, !isOnce);

            _rearmBtn.gameObject.SetActive(prog.Enabled && prog.State != ProgramState.Armed);
            RefreshDeleteButtonVisual();
            RefreshFooterStatus();
        }

        private void RefreshDeleteButtonVisual()
        {
            BlockProgram prog = GetSelectedProgram();
            bool confirming = prog != null && _confirmDeleteProgId == prog.Id;
            _delLbl.text = confirming ? "CONFIRM" : "DEL";
            if (confirming)
            {
                SmartBlocksTheme.StyleButton(_delBtn,
                    SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Fg,
                    SmartBlocksTheme.DangerHover, SmartBlocksTheme.Danger, SmartBlocksTheme.Fg);
            }
            else
            {
                SmartBlocksTheme.StyleButton(_delBtn,
                    SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, SmartBlocksTheme.DangerMuted,
                    SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Danger);
            }
        }

        private void RefreshFooterStatus()
        {
            BlockProgram prog = GetSelectedProgram();
            if (prog == null)
            {
                _footerStatusLbl.text = string.Empty;
                return;
            }

            // Context-only notice: warnings, errors, or active Flight non-idle states (zero idle filler!)
            if (TryGetProgramConfigIssue(prog, out string issue))
            {
                _footerStatusLbl.text = issue;
                _footerStatusLbl.color = SmartBlocksTheme.Amber;
                return;
            }

            if (!prog.Enabled)
            {
                _footerStatusLbl.text = "PROGRAM DISABLED";
                _footerStatusLbl.color = SmartBlocksTheme.FgDim;
                return;
            }

            if (HighLogic.LoadedSceneIsFlight)
            {
                if (prog.State == ProgramState.Delaying)
                {
                    double rem = Math.Max(0.0, prog.DelayEndUT - Planetarium.GetUniversalTime());
                    _fmt.Clear();
                    _fmt.Append("DELAYING ");
                    _fmt.AppendFixed(rem, 1);
                    _fmt.Append("s");
                    _fmt.Commit(_footerStatusLbl);
                    _footerStatusLbl.color = SmartBlocksTheme.Amber;
                    return;
                }
                if (prog.State == ProgramState.WaitingUnpack)
                {
                    _footerStatusLbl.text = "WAITING VESSEL UNPACK (WARP -> 1X)";
                    _footerStatusLbl.color = SmartBlocksTheme.Amber;
                    return;
                }
                if (prog.State == ProgramState.Done)
                {
                    _footerStatusLbl.text = "EXECUTED";
                    _footerStatusLbl.color = SmartBlocksTheme.Ok;
                    return;
                }
                if (prog.State == ProgramState.WaitingReset)
                {
                    _footerStatusLbl.text = "WAITING CONDITION RESET";
                    _footerStatusLbl.color = SmartBlocksTheme.Accent;
                    return;
                }
            }

            _footerStatusLbl.text = string.Empty;
        }

        // =========================================================================
        // ZONE 1: IF
        // =========================================================================

        private void BuildIfZone(BlockProgram prog)
        {
            var hdr = CreateFixedRow("IfHeader", _workspaceContent, 22f);

            var dot = SmartBlocksTheme.CreatePanel("Dot", hdr.transform, Color.clear, Color.clear, 0f, false);
            dot.Glyph = SmartBlocksGlyph.Dot;
            dot.GlyphColor = SmartBlocksTheme.Amber;
            SmartBlocksTheme.SetTopLeft(dot.rectTransform, 0f, 5f, 10f, 12f);

            var lbl = SmartBlocksTheme.CreateText("Lbl", hdr.transform, "IF", 8.5f, SmartBlocksTheme.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(lbl.rectTransform, 13f, 0f, 22f, 22f);

            if (prog.Conditions.Count > 1)
            {
                BuildSegmented2(hdr.transform, 40f, 1f, "ALL", "ANY", 34f, 34f, 20f, (int)prog.MatchMode, v =>
                {
                    prog.MatchMode = (ConditionMatchMode)v;
                    _activeModule.NotifyProgramsChanged();
                    RebuildWorkspace(preserveScroll: true);
                });
            }

            Button addBtn = null;
            addBtn = SmartBlocksTheme.CreateButton("AddCondBtn", hdr.transform, "+ ADD", 7.6f, () =>
            {
                ToggleAnchoredPopover("add_cond", addBtn.GetComponent<RectTransform>(), false, () => OpenAddConditionPopover(prog));
            }, out var abg, out _);
            SmartBlocksTheme.StyleButton(addBtn,
                SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
            SmartBlocksTheme.SetTopRight(abg.rectTransform, 0f, 1f, 56f, 20f);

            if (prog.Conditions.Count == 0)
            {
                BuildEmptyZoneWell("+ ADD CONDITION", rt =>
                    ToggleAnchoredPopover("add_cond", rt, false, () => OpenAddConditionPopover(prog)));
                return;
            }

            for (int i = 0; i < prog.Conditions.Count; i++)
                BuildConditionCard(prog, prog.Conditions[i], i);
        }

        private void BuildConditionCard(BlockProgram prog, ConditionBlock c, int index)
        {
            bool needsPart = ConditionNeedsPartRow(c);
            bool hasMismatch = needsPart && c.Type == ConditionType.Resource && c.TargetPart.HasTarget && IsSpecificPartResourceMismatch(c);
            bool missingPart = needsPart && (!c.TargetPart.HasTarget || IsPartMissingInEditor(c.TargetPart));
            bool inFlight = HighLogic.LoadedSceneIsFlight;

            float totalH = 30f + (needsPart ? 28f : 0f) + (hasMismatch ? 26f : 0f);
            var cardGo = SmartBlocksTheme.CreateUIObject("CondCard_" + index, _workspaceContent);
            var le = cardGo.AddComponent<LayoutElement>();
            le.preferredHeight = totalH;

            Color cardBorder = (hasMismatch || missingPart)
                ? SmartBlocksTheme.DangerLine
                : (inFlight && c.LastResult ? SmartBlocksTheme.OkLine : SmartBlocksTheme.Line);
            var cardBg = cardGo.AddComponent<SmartBlocksVectorGraphic>();
            cardBg.FillColor = SmartBlocksTheme.CardTop;
            cardBg.BorderColor = cardBorder;
            cardBg.BorderThickness = 1f;
            cardBg.raycastTarget = false;

            // Main Row (30 px)
            SmartBlocksVectorGraphic liveDot = null;
            float tagX = 8f;
            float tagW = 68f;
            if (inFlight)
            {
                liveDot = SmartBlocksTheme.CreatePanel("LiveDot", cardGo.transform, Color.clear, Color.clear, 0f, false);
                liveDot.Glyph = SmartBlocksGlyph.Dot;
                liveDot.GlyphColor = c.LastResult ? SmartBlocksTheme.Ok : SmartBlocksTheme.FgDim;
                SmartBlocksTheme.SetTopLeft(liveDot.rectTransform, 6f, 9f, 10f, 12f);
                tagX = 18f;
                tagW = 60f;
            }

            string tag = CondCardTags[Mathf.Clamp((int)c.Type, 0, CondCardTags.Length - 1)];
            var tagLbl = SmartBlocksTheme.CreateText("Tag", cardGo.transform, tag, 7.6f, SmartBlocksTheme.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(tagLbl.rectTransform, tagX, 0f, tagW, 30f);

            // Condition-specific controls (starting at x = 80, y = 4, h = 22)
            BuildConditionControls(cardGo.transform, prog, c, index);

            // Right utility icons (×, ↓, ↑) + live Flight telemetry
            bool multi = prog.Conditions.Count > 1;
            float rightCursor = 5f;

            SmartBlocksTheme.CreateIconButton("DelCond", cardGo.transform, SmartBlocksGlyph.Cross, () =>
            {
                prog.Conditions.RemoveAt(index);
                _activeModule.NotifyProgramsChanged();
                ClosePopover();
                RebuildAll(preserveScroll: true);
            }, out var delBg,
                Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Danger);
            SmartBlocksTheme.SetTopRight(delBg.rectTransform, rightCursor, 5f, 20f, 20f);
            rightCursor += 22f;

            if (multi)
            {
                if (index < prog.Conditions.Count - 1)
                {
                    SmartBlocksTheme.CreateIconButton("MoveDn", cardGo.transform, SmartBlocksGlyph.ArrowDown, () =>
                    {
                        Swap(prog.Conditions, index, index + 1);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildWorkspace(preserveScroll: true);
                    }, out var dnBg,
                        Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                        SmartBlocksTheme.Surface2, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
                    SmartBlocksTheme.SetTopRight(dnBg.rectTransform, rightCursor, 5f, 20f, 20f);
                    rightCursor += 21f;
                }
                if (index > 0)
                {
                    SmartBlocksTheme.CreateIconButton("MoveUp", cardGo.transform, SmartBlocksGlyph.ArrowUp, () =>
                    {
                        Swap(prog.Conditions, index, index - 1);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildWorkspace(preserveScroll: true);
                    }, out var upBg,
                        Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                        SmartBlocksTheme.Surface2, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
                    SmartBlocksTheme.SetTopRight(upBg.rectTransform, rightCursor, 5f, 20f, 20f);
                    rightCursor += 21f;
                }
            }

            if (inFlight)
            {
                var liveLbl = SmartBlocksTheme.CreateText("LiveVal", cardGo.transform, "", 8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                SmartBlocksTheme.SetTopRight(liveLbl.rectTransform, rightCursor + 4f, 0f, 68f, 30f);
                var liveRef = new ConditionLiveRef
                {
                    Condition = c,
                    CardBg = cardBg,
                    Dot = liveDot,
                    LiveLbl = liveLbl,
                    Initialized = false
                };
                UpdateConditionLiveRef(liveRef);
                _condLiveRefs.Add(liveRef);
            }

            // Optional Two-Tone Part Target Sub-Row (darker WellBg #06080B)
            float subY = 30f;
            if (needsPart)
            {
                BuildPartTargetSubRow(cardGo.transform, subY, hasMismatch ? 28f : 27f, c.TargetPart, GetPartFilterForCondition(c), c, null,
                    pickedPart => SyncConditionResourceToPart(c, pickedPart, notify: false));
                subY += 28f;
            }

            // Optional Inline Resource Mismatch Bar (with 1-click FIX button)
            if (hasMismatch)
                BuildResourceMismatchSubRow(cardGo.transform, subY, c);
        }

        private void BuildConditionControls(Transform parent, BlockProgram prog, ConditionBlock c, int idx)
        {
            float x = 80f;
            const float y = 4f;

            switch (c.Type)
            {
                case ConditionType.Altitude:
                    BuildSegmented2(parent, x, y, "AGL", "ASL", 32f, 32f, RowCtrlH, c.SubMode, v =>
                    {
                        c.SubMode = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    x += 72f;
                    BuildOptionDropdown(parent, x, y, 60f, "c_cmp_" + idx, BlockLabels.CompareShort[(int)c.Compare].ToUpperInvariant(),
                        "TRIGGER WHEN", BlockLabels.CompareNames, (int)c.Compare, 2, sel => c.Compare = (CompareOp)sel);
                    x += 64f;
                    BuildDoubleInput(parent, x, y, 64f, c.Threshold, v => c.Threshold = v);
                    x += 68f;
                    BuildSegmented2(parent, x, y, "m", "km", 24f, 28f, RowCtrlH, c.UnitIndex, v =>
                    {
                        c.UnitIndex = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    break;

                case ConditionType.Speed:
                    BuildOptionDropdown(parent, x, y, 72f, "c_spd_" + idx, BlockLabels.SpeedModes[c.SubMode].ToUpperInvariant(),
                        "SPEED TYPE", BlockLabels.SpeedModes, c.SubMode, 2, sel => c.SubMode = sel);
                    x += 76f;
                    BuildOptionDropdown(parent, x, y, 58f, "c_cmp_" + idx, BlockLabels.CompareShort[(int)c.Compare].ToUpperInvariant(),
                        "TRIGGER WHEN", BlockLabels.CompareNames, (int)c.Compare, 2, sel => c.Compare = (CompareOp)sel);
                    x += 62f;
                    BuildDoubleInput(parent, x, y, 62f, c.Threshold, v => c.Threshold = v);
                    x += 66f;
                    BuildSegmented2(parent, x, y, "m/s", "km/s", 34f, 38f, RowCtrlH, c.UnitIndex, v =>
                    {
                        c.UnitIndex = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    break;

                case ConditionType.Orbit:
                {
                    BuildOptionDropdown(parent, x, y, 82f, "c_orb_" + idx, BlockLabels.OrbitMetrics[c.SubMode].ToUpperInvariant(),
                        "ORBIT METRIC", BlockLabels.OrbitMetrics, c.SubMode, 2, sel =>
                        {
                            if (c.SubMode != sel) { c.SubMode = sel; c.UnitIndex = 0; }
                        });
                    x += 86f;
                    BuildOptionDropdown(parent, x, y, 58f, "c_cmp_" + idx, BlockLabels.CompareShort[(int)c.Compare].ToUpperInvariant(),
                        "TRIGGER WHEN", BlockLabels.CompareNames, (int)c.Compare, 2, sel => c.Compare = (CompareOp)sel);
                    x += 62f;
                    BuildDoubleInput(parent, x, y, 62f, c.Threshold, v => c.Threshold = v);
                    x += 66f;
                    bool isTime = (OrbitMetric)c.SubMode == OrbitMetric.TimeToApoapsis || (OrbitMetric)c.SubMode == OrbitMetric.TimeToPeriapsis;
                    BuildSegmented2(parent, x, y, isTime ? "sec" : "m", isTime ? "min" : "km", isTime ? 30f : 24f, isTime ? 32f : 28f, RowCtrlH, c.UnitIndex, v =>
                    {
                        c.UnitIndex = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    break;
                }

                case ConditionType.Resource:
                {
                    string resLbl = SmartBlocksPartPicker.GetResourceShortLabel(c.ResourceName);
                    bool mismatch = IsSpecificPartResourceMismatch(c);
                    string resKey = "c_res_" + idx;
                    Button resBtn = null;
                    resBtn = SmartBlocksTheme.CreateDropdownButton("ResBtn", parent, (mismatch ? "! " : "") + resLbl, 7.6f,
                        _openPopoverKey == resKey, mismatch, () =>
                        {
                            ToggleAnchoredPopover(resKey, resBtn.GetComponent<RectTransform>(), false, () => OpenResourcePopover(c));
                        }, out var rBg, out _);
                    SmartBlocksTheme.SetTopLeft(rBg.rectTransform, x, y, 80f, RowCtrlH);
                    x += 84f;

                    int scopeIdx = Mathf.Clamp(c.SubMode, 0, BlockLabels.ResourceScopesShort.Length - 1);
                    BuildOptionDropdown(parent, x, y, 58f, "c_rscope_" + idx, BlockLabels.ResourceScopesShort[scopeIdx].ToUpperInvariant(),
                        "CHECK SCOPE", BlockLabels.ResourceScopes, c.SubMode, 3, sel =>
                        {
                            c.SubMode = sel;
                            if ((ResourceScope)sel == ResourceScope.SpecificPart)
                            {
                                if (c.TargetPart.HasTarget)
                                {
                                    SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, c.TargetPart, _resolveCheckScratch);
                                    if (_resolveCheckScratch.Count > 0)
                                        SyncConditionResourceToPart(c, _resolveCheckScratch[0], notify: false);
                                }
                                else
                                {
                                    StartPickMode(c.TargetPart, PartFilterKind.HasResources, picked => SyncConditionResourceToPart(c, picked, notify: false));
                                }
                            }
                        });
                    x += 62f;

                    int trigIdx = Mathf.Clamp(c.SubMode2, 0, BlockLabels.ResourceTriggersShort.Length - 1);
                    BuildOptionDropdown(parent, x, y, 68f, "c_rtrig_" + idx, BlockLabels.ResourceTriggersShort[trigIdx].ToUpperInvariant(),
                        "CONDITION", BlockLabels.ResourceTriggers, c.SubMode2, 2, sel => c.SubMode2 = sel);
                    x += 72f;

                    if ((ResourceTrigger)c.SubMode2 != ResourceTrigger.Empty)
                    {
                        BuildDoubleInput(parent, x, y, 48f, c.Threshold, v => c.Threshold = v);
                        x += 50f;
                        var pct = SmartBlocksTheme.CreateText("Pct", parent, "%", 8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                        SmartBlocksTheme.SetTopLeft(pct.rectTransform, x, y, 14f, RowCtrlH);
                    }
                    break;
                }

                case ConditionType.SRBMonitor:
                    BuildSegmented2(parent, x, y, "STAGE", "PART", 42f, 38f, RowCtrlH, c.SubMode2, v =>
                    {
                        c.SubMode2 = v;
                        _activeModule.NotifyProgramsChanged();
                        if ((SrbScope)v == SrbScope.SpecificPart && !c.TargetPart.HasTarget)
                            StartPickMode(c.TargetPart, PartFilterKind.IsSRB, null);
                        else
                            RebuildAll(preserveScroll: true);
                    });
                    x += 88f;
                    BuildOptionDropdown(parent, x, y, 126f, "c_srb_" + idx, BlockLabels.SrbModes[c.SubMode].ToUpperInvariant(),
                        "SRB CONDITION", BlockLabels.SrbModes, c.SubMode, 1, sel => c.SubMode = sel);
                    x += 130f;
                    if ((SrbMode)c.SubMode == SrbMode.ThrustBelowPercent)
                    {
                        BuildDoubleInput(parent, x, y, 48f, c.Threshold, v => c.Threshold = v);
                        var pct = SmartBlocksTheme.CreateText("Pct", parent, "%", 8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                        SmartBlocksTheme.SetTopLeft(pct.rectTransform, x + 50f, y, 14f, RowCtrlH);
                    }
                    break;

                case ConditionType.Atmosphere:
                    BuildOptionDropdown(parent, x, y, 128f, "c_atm_" + idx, BlockLabels.AtmoModes[c.SubMode].ToUpperInvariant(),
                        "ATMOSPHERE", BlockLabels.AtmoModes, c.SubMode, 2, sel => c.SubMode = sel);
                    x += 132f;
                    if ((AtmoMode)c.SubMode == AtmoMode.DynPressureAbove || (AtmoMode)c.SubMode == AtmoMode.DynPressureBelow)
                    {
                        BuildDoubleInput(parent, x, y, 60f, c.Threshold, v => c.Threshold = v);
                        var u = SmartBlocksTheme.CreateText("Kpa", parent, "kPa", 7.8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                        SmartBlocksTheme.SetTopLeft(u.rectTransform, x + 63f, y, 26f, RowCtrlH);
                    }
                    break;

                case ConditionType.FlightEvent:
                {
                    BuildOptionDropdown(parent, x, y, 124f, "c_fe_" + idx, BlockLabels.FlightEventNames[c.SubMode].ToUpperInvariant(),
                        "FLIGHT EVENT", BlockLabels.FlightEventNames, c.SubMode, 2, sel =>
                        {
                            c.SubMode = sel;
                            if ((FlightEventKind)sel == FlightEventKind.OnPartDetached && !c.TargetPart.HasTarget)
                                StartPickMode(c.TargetPart, PartFilterKind.AnyPart, null);
                        });
                    x += 128f;
                    FlightEventKind fk = (FlightEventKind)c.SubMode;
                    if (fk == FlightEventKind.OnStageNumberReached)
                    {
                        BuildStepper(parent, x, y, "STG ", c.IntParam, 0, 99, 46f, v => c.IntParam = v);
                    }
                    else if (fk == FlightEventKind.OnActionGroupTriggered)
                    {
                        BuildStepper(parent, x, y, "AG ", Mathf.Clamp(c.IntParam, 1, 10), 1, 10, 44f, v => c.IntParam = v);
                    }
                    else if (fk == FlightEventKind.OnMissionTimeReached)
                    {
                        BuildDoubleInput(parent, x, y, 60f, c.Threshold, v => c.Threshold = v);
                        BuildSegmented2(parent, x + 64f, y, "sec", "min", 30f, 32f, RowCtrlH, c.UnitIndex, v =>
                        {
                            c.UnitIndex = v;
                            _activeModule.NotifyProgramsChanged();
                            RebuildWorkspace(preserveScroll: true);
                        });
                    }
                    break;
                }

                case ConditionType.VesselSituation:
                    BuildOptionDropdown(parent, x, y, 132f, "c_sit_" + idx, BlockLabels.SituationNames[c.SubMode].ToUpperInvariant(),
                        "VESSEL SITUATION", BlockLabels.SituationNames, c.SubMode, 2, sel => c.SubMode = sel);
                    break;

                case ConditionType.CommNet:
                    BuildOptionDropdown(parent, x, y, 138f, "c_comm_" + idx, BlockLabels.CommNetNames[c.SubMode].ToUpperInvariant(),
                        "COMMNET STATUS", BlockLabels.CommNetNames, c.SubMode, 2, sel => c.SubMode = sel);
                    break;

                case ConditionType.Proximity:
                {
                    int curOpt = (ProximitySource)c.SubMode == ProximitySource.TargetVessel ? 0 : Mathf.Clamp(c.IntParam, 1, 20);
                    string srcLbl = curOpt == 0 ? "TARGET" : ProximitySourceOptions[curOpt].ToUpperInvariant();
                    BuildOptionDropdown(parent, x, y, 70f, "c_psrc_" + idx, srcLbl,
                        "PROXIMITY SOURCE", ProximitySourceOptions, curOpt, 5, sel =>
                        {
                            if (sel == 0) c.SubMode = (int)ProximitySource.TargetVessel;
                            else { c.SubMode = (int)ProximitySource.RadioChannel; c.IntParam = sel; }
                        });
                    x += 74f;
                    BuildOptionDropdown(parent, x, y, 80f, "c_pcmp_" + idx, BlockLabels.ProxCompareShort[(int)c.Compare].ToUpperInvariant(),
                        "PROXIMITY TRIGGER", BlockLabels.ProxCompareShort, (int)c.Compare, 3, sel => c.Compare = (CompareOp)sel);
                    x += 84f;
                    BuildDoubleInput(parent, x, y, 56f, c.Threshold, v => c.Threshold = v);
                    x += 60f;
                    BuildSegmented2(parent, x, y, "m", "km", 24f, 28f, RowCtrlH, c.UnitIndex, v =>
                    {
                        c.UnitIndex = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    break;
                }

                case ConditionType.RadioSignal:
                    BuildStepper(parent, x, y, "CH ", Mathf.Clamp(c.IntParam, 1, 20), 1, 20, 44f, v => c.IntParam = v);
                    var rTxt = SmartBlocksTheme.CreateText("RadTxt", parent, "SIGNAL RECEIVED", 7.6f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                    SmartBlocksTheme.SetTopLeft(rTxt.rectTransform, x + 90f, y, 120f, RowCtrlH);
                    break;

                case ConditionType.ProgramFinished:
                {
                    BlockProgram tgt = _activeModule.FindProgramById(c.IntParam);
                    string pLbl = tgt != null ? tgt.Name : "SELECT PROGRAM";
                    string pKey = "c_prog_" + idx;
                    Button pBtn = null;
                    pBtn = SmartBlocksTheme.CreateDropdownButton("ProgPickBtn", parent, pLbl, 7.6f, _openPopoverKey == pKey, false, () =>
                    {
                        ToggleAnchoredPopover(pKey, pBtn.GetComponent<RectTransform>(), false, () =>
                            OpenProgramPickerPopover(prog, c.IntParam, id => { c.IntParam = id; _activeModule.NotifyProgramsChanged(); RebuildAll(preserveScroll: true); }));
                    }, out var pbBg, out _);
                    SmartBlocksTheme.SetTopLeft(pbBg.rectTransform, x, y, 180f, RowCtrlH);
                    break;
                }
            }
        }

        // =========================================================================
        // ZONE 2: DELAY
        // =========================================================================

        private void BuildDelayZone(BlockProgram prog)
        {
            var hdr = CreateFixedRow("DelayHeader", _workspaceContent, 20f);

            var dot = SmartBlocksTheme.CreatePanel("Dot", hdr.transform, Color.clear, Color.clear, 0f, false);
            dot.Glyph = SmartBlocksGlyph.Dot;
            dot.GlyphColor = SmartBlocksTheme.FgMuted;
            SmartBlocksTheme.SetTopLeft(dot.rectTransform, 0f, 4f, 10f, 12f);

            var lbl = SmartBlocksTheme.CreateText("Lbl", hdr.transform, "DELAY", 8.5f, SmartBlocksTheme.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(lbl.rectTransform, 13f, 0f, 54f, 20f);

            _delayRemLbl = SmartBlocksTheme.CreateText("DelayRem", hdr.transform, "", 7.8f, SmartBlocksTheme.Amber, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            SmartBlocksTheme.SetTopRight(_delayRemLbl.rectTransform, 0f, 0f, 120f, 20f);

            bool delayingNow = HighLogic.LoadedSceneIsFlight && prog.State == ProgramState.Delaying;
            var cardGo = SmartBlocksTheme.CreateUIObject("DelayCard", _workspaceContent);
            _delayCardLayout = cardGo.AddComponent<LayoutElement>();
            _delayCardLayout.preferredHeight = delayingNow ? 37f : 30f;

            var cardBg = cardGo.AddComponent<SmartBlocksVectorGraphic>();
            cardBg.FillColor = SmartBlocksTheme.CardTop;
            cardBg.BorderColor = SmartBlocksTheme.Line;
            cardBg.BorderThickness = 1f;
            cardBg.raycastTarget = false;

            var waitLbl = SmartBlocksTheme.CreateText("WaitLbl", cardGo.transform, "WAIT", 7.6f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(waitLbl.rectTransform, 8f, 0f, 36f, 30f);

            BuildDoubleInput(cardGo.transform, 46f, 4f, 64f, prog.DelayValue, v =>
            {
                prog.DelayValue = Math.Max(0.0, v);
                bool zero = prog.DelayValue <= 0.0;
                if (_delayImmediateGo != null) _delayImmediateGo.SetActive(zero);
                if (_delayCancelBtn != null) _delayCancelBtn.gameObject.SetActive(!zero);
            }, nonNegative: true);

            BuildSegmented2(cardGo.transform, 114f, 4f, "sec", "min", 32f, 34f, RowCtrlH, (int)prog.DelayUnit, v =>
            {
                prog.DelayUnit = (TimeUnit)v;
                _activeModule.NotifyProgramsChanged();
                RebuildWorkspace(preserveScroll: true);
            });

            bool isZero = prog.DelayValue <= 0.0;
            var immLbl = SmartBlocksTheme.CreateText("ImmLbl", cardGo.transform, "IMMEDIATE", 7.6f, SmartBlocksTheme.FgDim, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(immLbl.rectTransform, 194f, 0f, 90f, 30f);
            _delayImmediateGo = immLbl.gameObject;
            _delayImmediateGo.SetActive(isZero);

            // VectorHUD tactile toggle button: CANCEL IF FALSE
            _delayCancelBtn = SmartBlocksTheme.CreateButton("CancelFalseBtn", cardGo.transform, "CANCEL IF FALSE", 7.5f, () =>
            {
                prog.CancelDelayIfFalse = !prog.CancelDelayIfFalse;
                _activeModule.NotifyProgramsChanged();
                RefreshDelayCancelToggle(prog.CancelDelayIfFalse);
            }, out var cBg, out var cLbl, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, false);
            SmartBlocksTheme.Stretch(cLbl.rectTransform, 8f, 0f, 18f, 0f);
            SmartBlocksTheme.SetTopLeft(cBg.rectTransform, 194f, 4f, 126f, RowCtrlH);

            _delayCancelDot = SmartBlocksTheme.CreatePanel("CDot", cBg.transform, Color.clear, Color.clear, 0f, false);
            _delayCancelDot.Glyph = SmartBlocksGlyph.Dot;
            SmartBlocksTheme.SetTopRight(_delayCancelDot.rectTransform, 5f, 5f, 10f, 12f);

            RefreshDelayCancelToggle(prog.CancelDelayIfFalse);
            _delayCancelBtn.gameObject.SetActive(!isZero);

            // 3 px VectorHUD Amber countdown bar (shown only while delaying in Flight)
            _delayProgBar = SmartBlocksTheme.CreatePanel("DelayBar", cardGo.transform, new Color(1f, 1f, 1f, 0.09f), Color.clear, 0f, false);
            _delayProgBar.UseProgressFill = true;
            _delayProgBar.ProgressColor = SmartBlocksTheme.Amber;
            SmartBlocksTheme.SetTopLeft(_delayProgBar.rectTransform, 8f, 30f, CardW - 16f, 3f);
            _delayProgBar.gameObject.SetActive(delayingNow);

            if (delayingNow)
                RefreshDelayLiveVisual(prog, Planetarium.GetUniversalTime());
        }

        private void RefreshDelayCancelToggle(bool on)
        {
            if (_delayCancelBtn == null) return;
            if (on)
            {
                SmartBlocksTheme.StyleButton(_delayCancelBtn,
                    SmartBlocksTheme.AccentFill, SmartBlocksTheme.AccentLine, SmartBlocksTheme.Fg,
                    SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                if (_delayCancelDot != null) { _delayCancelDot.GlyphColor = SmartBlocksTheme.Accent; _delayCancelDot.SetVerticesDirty(); }
            }
            else
            {
                SmartBlocksTheme.StyleButton(_delayCancelBtn,
                    SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, SmartBlocksTheme.FgMuted,
                    SmartBlocksTheme.Surface1, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
                if (_delayCancelDot != null) { _delayCancelDot.GlyphColor = SmartBlocksTheme.FgDim; _delayCancelDot.SetVerticesDirty(); }
            }
        }

        // =========================================================================
        // ZONE 3: THEN
        // =========================================================================

        private void BuildThenZone(BlockProgram prog)
        {
            var hdr = CreateFixedRow("ThenHeader", _workspaceContent, 22f);

            var dot = SmartBlocksTheme.CreatePanel("Dot", hdr.transform, Color.clear, Color.clear, 0f, false);
            dot.Glyph = SmartBlocksGlyph.Dot;
            dot.GlyphColor = SmartBlocksTheme.Accent;
            SmartBlocksTheme.SetTopLeft(dot.rectTransform, 0f, 5f, 10f, 12f);

            var lbl = SmartBlocksTheme.CreateText("Lbl", hdr.transform, "THEN", 8.5f, SmartBlocksTheme.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(lbl.rectTransform, 13f, 0f, 44f, 22f);

            Button addBtn = null;
            addBtn = SmartBlocksTheme.CreateButton("AddActBtn", hdr.transform, "+ ADD", 7.6f, () =>
            {
                ToggleAnchoredPopover("add_act", addBtn.GetComponent<RectTransform>(), false, () => OpenAddActionPopover(prog));
            }, out var abg, out _);
            SmartBlocksTheme.StyleButton(addBtn,
                SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
            SmartBlocksTheme.SetTopRight(abg.rectTransform, 0f, 1f, 56f, 20f);

            if (prog.Actions.Count == 0)
            {
                BuildEmptyZoneWell("+ ADD ACTION", rt =>
                    ToggleAnchoredPopover("add_act", rt, false, () => OpenAddActionPopover(prog)));
                return;
            }

            for (int i = 0; i < prog.Actions.Count; i++)
                BuildActionCard(prog, prog.Actions[i], i);
        }

        private void BuildActionCard(BlockProgram prog, ActionBlock a, int index)
        {
            bool needsPart = a.Type == ActionType.PartFuelFlow || a.Type == ActionType.PartAction;
            bool missingPart = needsPart && (!a.TargetPart.HasTarget || IsPartMissingInEditor(a.TargetPart) || (a.Type == ActionType.PartAction && string.IsNullOrEmpty(a.ActionName)));

            float totalH = 30f + (needsPart ? 28f : 0f);
            var cardGo = SmartBlocksTheme.CreateUIObject("ActCard_" + index, _workspaceContent);
            var le = cardGo.AddComponent<LayoutElement>();
            le.preferredHeight = totalH;

            var cardBg = cardGo.AddComponent<SmartBlocksVectorGraphic>();
            cardBg.FillColor = SmartBlocksTheme.CardTop;
            cardBg.BorderColor = missingPart ? SmartBlocksTheme.DangerLine : SmartBlocksTheme.Line;
            cardBg.BorderThickness = 1f;
            cardBg.raycastTarget = false;

            string tag = ActCardTags[Mathf.Clamp((int)a.Type, 0, ActCardTags.Length - 1)];
            var tagLbl = SmartBlocksTheme.CreateText("Tag", cardGo.transform, tag, 7.6f, SmartBlocksTheme.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(tagLbl.rectTransform, 8f, 0f, 74f, 30f);

            BuildActionControls(cardGo.transform, prog, a, index);

            // Right utility icons (×, ↓, ↑)
            bool multi = prog.Actions.Count > 1;
            float rightCursor = 5f;

            SmartBlocksTheme.CreateIconButton("DelAct", cardGo.transform, SmartBlocksGlyph.Cross, () =>
            {
                prog.Actions.RemoveAt(index);
                _activeModule.NotifyProgramsChanged();
                ClosePopover();
                RebuildAll(preserveScroll: true);
            }, out var delBg,
                Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Danger);
            SmartBlocksTheme.SetTopRight(delBg.rectTransform, rightCursor, 5f, 20f, 20f);
            rightCursor += 22f;

            if (multi)
            {
                if (index < prog.Actions.Count - 1)
                {
                    SmartBlocksTheme.CreateIconButton("MoveDn", cardGo.transform, SmartBlocksGlyph.ArrowDown, () =>
                    {
                        Swap(prog.Actions, index, index + 1);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildWorkspace(preserveScroll: true);
                    }, out var dnBg,
                        Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                        SmartBlocksTheme.Surface2, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
                    SmartBlocksTheme.SetTopRight(dnBg.rectTransform, rightCursor, 5f, 20f, 20f);
                    rightCursor += 21f;
                }
                if (index > 0)
                {
                    SmartBlocksTheme.CreateIconButton("MoveUp", cardGo.transform, SmartBlocksGlyph.ArrowUp, () =>
                    {
                        Swap(prog.Actions, index, index - 1);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildWorkspace(preserveScroll: true);
                    }, out var upBg,
                        Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                        SmartBlocksTheme.Surface2, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
                    SmartBlocksTheme.SetTopRight(upBg.rectTransform, rightCursor, 5f, 20f, 20f);
                }
            }

            if (needsPart)
            {
                PartFilterKind flt = a.Type == ActionType.PartAction ? PartFilterKind.HasActions : PartFilterKind.HasResourcesOrCrossfeed;
                Action<Part> onPick = a.Type == ActionType.PartAction ? (Action<Part>)(p => AutoSelectSmartPartAction(a, p, notify: false)) : null;
                BuildPartTargetSubRow(cardGo.transform, 30f, 27f, a.TargetPart, flt, null, a, onPick);
            }
        }

        private void BuildActionControls(Transform parent, BlockProgram prog, ActionBlock a, int idx)
        {
            float x = 84f;
            const float y = 4f;

            switch (a.Type)
            {
                case ActionType.Stage:
                {
                    var l = SmartBlocksTheme.CreateText("StgTxt", parent, "FIRE NEXT STAGE", 7.8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                    SmartBlocksTheme.SetTopLeft(l.rectTransform, x, y, 160f, RowCtrlH);
                    break;
                }

                case ActionType.ActionGroup:
                    BuildOptionDropdown(parent, x, y, 74f, "a_ag_" + idx,
                        BlockLabels.ActionGroupNames[Mathf.Clamp(a.IntParam, 0, BlockLabels.ActionGroupNames.Length - 1)].ToUpperInvariant(),
                        "ACTION GROUP", BlockLabels.ActionGroupNames, a.IntParam, 4, sel => a.IntParam = sel);
                    x += 78f;
                    BuildSegmented3(parent, x, y, "TOG", "ACT", "DEACT", 38f, 38f, 48f, RowCtrlH, a.SubMode, v =>
                    {
                        a.SubMode = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    break;

                case ActionType.Throttle:
                {
                    Button b0 = null, b50 = null, b100 = null;
                    TextMeshProUGUI l0 = null, l50 = null, l100 = null;

                    void RefreshThrottleSegs()
                    {
                        StyleSegmentedPill(b0, l0, Mathf.Approximately(a.FloatParam, 0f));
                        StyleSegmentedPill(b50, l50, Mathf.Approximately(a.FloatParam, 50f));
                        StyleSegmentedPill(b100, l100, Mathf.Approximately(a.FloatParam, 100f));
                    }

                    TMP_InputField thrInp = BuildFloatInput(parent, x, y, 52f, a.FloatParam, 0f, 100f, v =>
                    {
                        a.FloatParam = v;
                        RefreshThrottleSegs();
                    });
                    x += 54f;
                    var pct = SmartBlocksTheme.CreateText("Pct", parent, "%", 8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                    SmartBlocksTheme.SetTopLeft(pct.rectTransform, x, y, 14f, RowCtrlH);
                    x += 18f;

                    var track = SmartBlocksTheme.CreatePanel("ThrSeg", parent, SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, 1f, false);
                    SmartBlocksTheme.SetTopLeft(track.rectTransform, x, y, 110f, RowCtrlH);

                    b0 = SmartBlocksTheme.CreateButton("T0", track.transform, "0%", 7.4f, () =>
                    {
                        a.FloatParam = 0f;
                        a.SyncUiFloatBuffer();
                        SmartBlocksTheme.SetInputTextQuiet(thrInp, "0");
                        _activeModule?.NotifyProgramsChanged();
                        RefreshThrottleSegs();
                    }, out var bg0, out l0);
                    SmartBlocksTheme.SetTopLeft(bg0.rectTransform, 2f, 2f, 30f, 18f);

                    b50 = SmartBlocksTheme.CreateButton("T50", track.transform, "50%", 7.4f, () =>
                    {
                        a.FloatParam = 50f;
                        a.SyncUiFloatBuffer();
                        SmartBlocksTheme.SetInputTextQuiet(thrInp, "50");
                        _activeModule?.NotifyProgramsChanged();
                        RefreshThrottleSegs();
                    }, out var bg50, out l50);
                    SmartBlocksTheme.SetTopLeft(bg50.rectTransform, 34f, 2f, 34f, 18f);

                    b100 = SmartBlocksTheme.CreateButton("T100", track.transform, "100%", 7.4f, () =>
                    {
                        a.FloatParam = 100f;
                        a.SyncUiFloatBuffer();
                        SmartBlocksTheme.SetInputTextQuiet(thrInp, "100");
                        _activeModule?.NotifyProgramsChanged();
                        RefreshThrottleSegs();
                    }, out var bg100, out l100);
                    SmartBlocksTheme.SetTopLeft(bg100.rectTransform, 70f, 2f, 38f, 18f);

                    RefreshThrottleSegs();
                    break;
                }

                case ActionType.SASMode:
                    BuildOptionDropdown(parent, x, y, 122f, "a_sas_" + idx,
                        BlockLabels.SasModeNames[Mathf.Clamp(a.IntParam, 0, BlockLabels.SasModeNames.Length - 1)].ToUpperInvariant(),
                        "SAS MODE", BlockLabels.SasModeNames, a.IntParam, 3, sel => a.IntParam = sel);
                    break;

                case ActionType.PartFuelFlow:
                    BuildOptionDropdown(parent, x, y, 136f, "a_flow_" + idx,
                        BlockLabels.FuelFlowOps[Mathf.Clamp(a.IntParam, 0, BlockLabels.FuelFlowOps.Length - 1)].ToUpperInvariant(),
                        "FUEL FLOW ACTION", BlockLabels.FuelFlowOps, a.IntParam, 2, sel => a.IntParam = sel);
                    break;

                case ActionType.SendRadio:
                {
                    BuildStepper(parent, x, y, "CH ", Mathf.Clamp(a.IntParam, 1, 20), 1, 20, 44f, v => a.IntParam = v);
                    x += 88f;
                    BuildOptionDropdown(parent, x, y, 108f, "a_rad_" + idx,
                        BlockLabels.RadioCommandNames[Mathf.Clamp(a.SubMode, 0, BlockLabels.RadioCommandNames.Length - 1)].ToUpperInvariant(),
                        "RADIO COMMAND", BlockLabels.RadioCommandNames, a.SubMode, 2, sel => a.SubMode = sel);
                    x += 112f;

                    RadioCommandMode rm = (RadioCommandMode)a.SubMode;
                    if (rm == RadioCommandMode.RemoteActionGroup)
                    {
                        int agIdx = Mathf.Clamp(Mathf.RoundToInt(a.FloatParam), 0, BlockLabels.ActionGroupNames.Length - 1);
                        BuildOptionDropdown(parent, x, y, 72f, "a_rag_" + idx, BlockLabels.ActionGroupNames[agIdx].ToUpperInvariant(),
                            "REMOTE ACTION GROUP", BlockLabels.ActionGroupNames, agIdx, 4, sel => a.FloatParam = sel);
                    }
                    else if (rm == RadioCommandMode.RemoteThrottle)
                    {
                        BuildFloatInput(parent, x, y, 48f, a.FloatParam, 0f, 100f, v => a.FloatParam = v);
                        var pct = SmartBlocksTheme.CreateText("Pct", parent, "%", 8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                        SmartBlocksTheme.SetTopLeft(pct.rectTransform, x + 50f, y, 14f, RowCtrlH);
                    }
                    break;
                }

                case ActionType.StopTimeWarp:
                {
                    var l = SmartBlocksTheme.CreateText("WarpTxt", parent, "DROP TIME WARP TO 1X", 7.8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                    SmartBlocksTheme.SetTopLeft(l.rectTransform, x, y, 180f, RowCtrlH);
                    break;
                }

                case ActionType.ControlProgram:
                {
                    BuildSegmented3(parent, x, y, "EN", "DIS", "RST", 36f, 38f, 38f, RowCtrlH, a.SubMode, v =>
                    {
                        a.SubMode = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    x += 124f;

                    BlockProgram tgt = _activeModule.FindProgramById(a.IntParam);
                    string pLbl = tgt != null ? tgt.Name : "SELECT PROGRAM";
                    string pKey = "a_prog_" + idx;
                    Button pBtn = null;
                    pBtn = SmartBlocksTheme.CreateDropdownButton("ActProgBtn", parent, pLbl, 7.6f, _openPopoverKey == pKey, false, () =>
                    {
                        ToggleAnchoredPopover(pKey, pBtn.GetComponent<RectTransform>(), false, () =>
                            OpenProgramPickerPopover(prog, a.IntParam, id => { a.IntParam = id; _activeModule.NotifyProgramsChanged(); RebuildAll(preserveScroll: true); }));
                    }, out var pbBg, out _);
                    SmartBlocksTheme.SetTopLeft(pbBg.rectTransform, x, y, 168f, RowCtrlH);
                    break;
                }

                case ActionType.Alert:
                {
                    BuildSegmented3(parent, x, y, "BEEP+MSG", "BEEP", "MSG", 64f, 40f, 38f, RowCtrlH, a.SubMode, v =>
                    {
                        a.SubMode = v;
                        _activeModule.NotifyProgramsChanged();
                        RebuildWorkspace(preserveScroll: true);
                    });
                    x += 154f;
                    if ((AlertMode)a.SubMode != AlertMode.BeepOnly)
                    {
                        var msgInp = SmartBlocksTheme.CreateInputField("MsgInp", parent, a.TextParam ?? string.Empty, "Message...", 8f,
                            TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft, 80);
                        SmartBlocksTheme.SetTopLeft(msgInp.GetComponent<RectTransform>(), x, y, 186f, RowCtrlH);
                        msgInp.onValueChanged.AddListener(s => a.TextParam = s ?? string.Empty);
                        msgInp.onEndEdit.AddListener(_ => _activeModule?.NotifyProgramsChanged());
                    }
                    break;
                }

                case ActionType.PartAction:
                {
                    string actLbl = !string.IsNullOrEmpty(a.ActionGuiName)
                        ? a.ActionGuiName
                        : (a.TargetPart.HasTarget ? "CHOOSE ACTION" : "PICK PART FIRST");
                    string key = "a_pa_" + idx;
                    bool err = a.TargetPart.HasTarget && string.IsNullOrEmpty(a.ActionName);
                    bool showMode = a.TargetPart.HasTarget &&
                                    !string.IsNullOrEmpty(a.ActionName) &&
                                    SmartBlocksPartPicker.ActionSupportsModeByName(a.ActionModuleName, a.ActionName, a.ActionGuiName);

                    Button paBtn = null;
                    paBtn = SmartBlocksTheme.CreateDropdownButton("PartActBtn", parent, actLbl, 7.6f, _openPopoverKey == key, err, () =>
                    {
                        if (a.TargetPart.HasTarget)
                        {
                            ToggleAnchoredPopover(key, paBtn.GetComponent<RectTransform>(), false, () => OpenPartActionPopover(a));
                        }
                        else
                        {
                            StartPickMode(a.TargetPart, PartFilterKind.HasActions, picked => AutoSelectSmartPartAction(a, picked, notify: false));
                        }
                    }, out var paBg, out _);
                    SmartBlocksTheme.SetTopLeft(paBg.rectTransform, x, y, showMode ? 184f : 272f, RowCtrlH);

                    if (showMode)
                    {
                        x += 188f;
                        BuildSegmented3(parent, x, y, "ACT", "DEACT", "TOG", 38f, 48f, 38f, RowCtrlH, a.SubMode, v =>
                        {
                            a.SubMode = v;
                            _activeModule.NotifyProgramsChanged();
                            RebuildWorkspace(preserveScroll: true);
                        });
                    }
                    break;
                }
            }
        }

        // =========================================================================
        // TWO-TONE PART TARGET SUB-ROW & RESOURCE MISMATCH SUB-ROW
        // =========================================================================

        private void BuildPartTargetSubRow(
            Transform cardParent,
            float y,
            float height,
            PartTargetRef target,
            PartFilterKind filter,
            ConditionBlock condOwner,
            ActionBlock actOwner,
            Action<Part> onPicked)
        {
            var well = SmartBlocksTheme.CreatePanel("PartWell", cardParent, SmartBlocksTheme.WellBg, SmartBlocksTheme.LineSoft, 1f, false);
            well.BorderLeft = false; well.BorderRight = false; well.BorderBottom = false;
            SmartBlocksTheme.SetTopLeft(well.rectTransform, 1f, y, CardW - 2f, height);

            // PICK button with vector Crosshair glyph (accented if no part picked yet)
            var pickBtn = SmartBlocksTheme.CreateButton("PickBtn", well.transform, "PICK", 7.4f, () =>
            {
                StartPickMode(target, filter, onPicked);
            }, out var pBg, out var pLbl, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, false);
            SmartBlocksTheme.Stretch(pLbl.rectTransform, 19f, 0f, 4f, 0f);
            pBg.Glyph = SmartBlocksGlyph.Crosshair;
            pBg.GlyphAlign = GlyphAnchor.Left;
            pBg.GlyphInset = 10f;
            if (!target.HasTarget)
            {
                SmartBlocksTheme.StyleButton(pickBtn,
                    SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                    SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg,
                    SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
            }
            else
            {
                SmartBlocksTheme.StyleButton(pickBtn,
                    SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, SmartBlocksTheme.Fg2,
                    SmartBlocksTheme.Surface2, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg,
                    SmartBlocksTheme.Accent, SmartBlocksTheme.Accent);
            }
            SmartBlocksTheme.SetTopLeft(pBg.rectTransform, 7f, 4f, 56f, 20f);

            // LIST button
            string listKey = "plist_" + target.GetHashCode();
            Button listBtn = null;
            listBtn = SmartBlocksTheme.CreateDropdownButton("ListBtn", well.transform, "LIST", 7.4f, _openPopoverKey == listKey, false, () =>
            {
                ToggleAnchoredPopover(listKey, listBtn.GetComponent<RectTransform>(), false, () =>
                    OpenPartListPopover(target, filter, condOwner, actOwner));
            }, out var lBg, out _);
            SmartBlocksTheme.SetTopLeft(lBg.rectTransform, 67f, 4f, 50f, 20f);

            if (target.HasTarget)
            {
                SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, target, _resolveCheckScratch);
                bool alive = _resolveCheckScratch.Count > 0;
                bool hasSym = target.SymmetryPartIds.Count > 1;

                string label = string.IsNullOrEmpty(target.CachedLabel) ? ("Part #" + target.PrimaryPartId) : target.CachedLabel;
                if (target.CachedStage >= 0) label += "  ·  STG " + target.CachedStage;
                if (!alive) label += HighLogic.LoadedSceneIsFlight ? "  [DETACHED]" : "  [MISSING]";

                float chipW = hasSym ? (CardW - 2f - 122f - 68f) : (CardW - 2f - 122f - 8f);
                Button chipBtn = null;
                chipBtn = SmartBlocksTheme.CreateButton("PartChip", well.transform, label, 7.6f, () =>
                {
                    if (!alive)
                    {
                        StartPickMode(target, filter, onPicked);
                    }
                    else
                    {
                        ToggleAnchoredPopover(listKey, chipBtn.GetComponent<RectTransform>(), false, () =>
                            OpenPartListPopover(target, filter, condOwner, actOwner));
                    }
                }, out var chipBg, out _, TextAlignmentOptions.MidlineLeft, alive ? FontStyles.Normal : FontStyles.Bold, true);
                SmartBlocksTheme.SetTopLeft(chipBg.rectTransform, 121f, 4f, chipW, 20f);

                var chipHover = chipBtn.GetComponent<VectorHoverFeedback>();
                if (alive)
                {
                    chipHover.SetColors(
                        SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, SmartBlocksTheme.Fg,
                        SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                    chipHover.OnEnterExtra = () => _partPicker.HighlightFromUi(_activeModule, target);
                    chipHover.OnExitExtra = () => _partPicker.ClearUiHighlight();
                }
                else
                {
                    chipHover.SetColors(
                        SmartBlocksTheme.DangerFill, SmartBlocksTheme.Danger, SmartBlocksTheme.Danger,
                        SmartBlocksTheme.DangerHover, SmartBlocksTheme.Danger, SmartBlocksTheme.Fg);
                }

                if (hasSym)
                {
                    BuildSegmented2(well.transform, CardW - 2f - 64f, 4f, "1", target.SymmetryPartIds.Count + "x", 24f, 28f, 20f,
                        target.IncludeSymmetry ? 1 : 0, v =>
                        {
                            target.IncludeSymmetry = v == 1;
                            target.InvalidateCache();
                            _activeModule.NotifyProgramsChanged();
                            RebuildWorkspace(preserveScroll: true);
                        });
                }
            }
            else
            {
                var warn = SmartBlocksTheme.CreateText("NoPart", well.transform, "! SELECT TARGET PART", 7.6f, SmartBlocksTheme.Amber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                SmartBlocksTheme.SetTopLeft(warn.rectTransform, 123f, 0f, 240f, 27f);
            }
        }

        private void BuildResourceMismatchSubRow(Transform cardParent, float y, ConditionBlock c)
        {
            SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, c.TargetPart, _resolveCheckScratch);
            string suggested = _resolveCheckScratch.Count > 0 ? SmartBlocksPartPicker.PickBestResourceForPart(_resolveCheckScratch[0]) : null;

            var bar = SmartBlocksTheme.CreatePanel("MismatchBar", cardParent, SmartBlocksTheme.DangerFill, SmartBlocksTheme.DangerLine, 1f, false);
            bar.BorderLeft = false; bar.BorderRight = false; bar.BorderBottom = false;
            SmartBlocksTheme.SetTopLeft(bar.rectTransform, 1f, y, CardW - 2f, 25f);

            var msg = SmartBlocksTheme.CreateText("ErrMsg", bar.transform,
                "! NO " + SmartBlocksPartPicker.GetResourceShortLabel(c.ResourceName).ToUpperInvariant() + " IN THIS TANK",
                7.6f, SmartBlocksTheme.Danger, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(msg.rectTransform, 8f, 0f, 340f, 25f);

            if (!string.IsNullOrEmpty(suggested))
            {
                var fixBtn = SmartBlocksTheme.CreateButton("FixResBtn", bar.transform,
                    "FIX -> " + SmartBlocksPartPicker.GetResourceShortLabel(suggested).ToUpperInvariant(), 7.4f, () =>
                    {
                        c.ResourceName = suggested;
                        c.InvalidateResourceCache();
                        _activeModule.NotifyProgramsChanged();
                        RebuildAll(preserveScroll: true);
                    }, out var fBg, out _);
                SmartBlocksTheme.StyleButton(fixBtn,
                    SmartBlocksTheme.OkFill, SmartBlocksTheme.Ok, SmartBlocksTheme.Ok,
                    SmartBlocksTheme.OkHover, SmartBlocksTheme.Ok, SmartBlocksTheme.Fg);
                SmartBlocksTheme.SetTopRight(fBg.rectTransform, 6f, 3f, 98f, 19f);
            }
        }

        // =========================================================================
        // FLOATING ANCHORED POPOVERS (Zero-Cursor-Drift Layer)
        // =========================================================================

        private void ToggleAnchoredPopover(string key, RectTransform anchor, bool preferAbove, Action populate)
        {
            if (_overlayGo.activeSelf && string.Equals(_openPopoverKey, key, StringComparison.Ordinal))
            {
                ClosePopover();
                return;
            }
            ClosePopover();
            _openPopoverKey = key;
            _popoverHintLbl.text = string.Empty;
            SmartBlocksTheme.ClearChildren(_popoverBodyRt);

            populate?.Invoke();

            _overlayGo.SetActive(true);
            PositionPopoverNearAnchor(anchor, _popoverBoxRt.sizeDelta.x, _popoverBoxRt.sizeDelta.y, preferAbove);
        }

        private void ClosePopover()
        {
            _openPopoverKey = null;
            _partPicker.ClearUiHighlight();
            if (_overlayGo != null && _overlayGo.activeSelf)
                _overlayGo.SetActive(false);
        }

        private void PositionPopoverNearAnchor(RectTransform anchor, float popW, float popH, bool preferAbove)
        {
            float px = (WinWidth - popW) * 0.5f;
            float py = (WinHeight - popH) * 0.5f;

            if (anchor != null)
            {
                anchor.GetWorldCorners(CornerScratch);
                // CornerScratch[0] = BL, CornerScratch[1] = TL in screen pixels (ScreenSpaceOverlay)
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_windowRt, CornerScratch[0], null, out Vector2 localBL);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_windowRt, CornerScratch[1], null, out Vector2 localTL);

                float ax = localBL.x;
                float aBottom = -localBL.y;
                float aTop = -localTL.y;

                px = ax;
                if (preferAbove)
                {
                    py = aTop - popH - 4f;
                    if (py < HeaderH + 4f) py = aBottom + 4f;
                }
                else
                {
                    py = aBottom + 4f;
                    if (py + popH > WinHeight - 8f)
                        py = aTop - popH - 4f;
                }
            }

            px = Mathf.Clamp(px, 8f, Mathf.Max(8f, WinWidth - popW - 8f));
            py = Mathf.Clamp(py, HeaderH + 4f, Mathf.Max(HeaderH + 4f, WinHeight - popH - 6f));
            SmartBlocksTheme.SetTopLeft(_popoverBoxRt, Mathf.Round(px), Mathf.Round(py), popW, popH);
        }

        private void OpenAddConditionPopover(BlockProgram prog)
        {
            _popoverTitleLbl.text = "ADD CONDITION";
            const float colW = 118f;
            const float gap = 4f;
            const int cols = 3;
            float popW = 12f + cols * colW + (cols - 1) * gap; // 374 px

            float y = 0f;
            y = BuildConditionPaletteGroup(prog, "COMMON", CommonConditions, y, cols, colW, gap);
            y += 6f;
            y = BuildConditionPaletteGroup(prog, "MORE", AdvancedConditions, y, cols, colW, gap);

            _popoverBoxRt.sizeDelta = new Vector2(popW, 34f + y);
        }

        private float BuildConditionPaletteGroup(BlockProgram prog, string heading, ConditionType[] items, float startY, int cols, float colW, float gap)
        {
            var h = SmartBlocksTheme.CreateText("H_" + heading, _popoverBodyRt, heading, 7.2f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(h.rectTransform, 2f, startY, 120f, 14f);
            float y = startY + 16f;

            for (int r = 0; r < items.Length; r += cols)
            {
                for (int c = 0; c < cols && (r + c) < items.Length; c++)
                {
                    ConditionType t = items[r + c];
                    var btn = SmartBlocksTheme.CreateButton("AC_" + t, _popoverBodyRt, BlockLabels.ConditionNames[(int)t].ToUpperInvariant(), 7.6f, () =>
                    {
                        ConditionBlock created = ConditionBlock.CreateDefault(t);
                        if (created.Type == ConditionType.Resource)
                        {
                            created.ResourceName = SmartBlocksPartPicker.PickBestResourceForCraft(_activeModule);
                            created.InvalidateResourceCache();
                        }
                        prog.Conditions.Add(created);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildAll(preserveScroll: true);
                    }, out var bg, out _, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                    SmartBlocksTheme.SetTopLeft(bg.rectTransform, c * (colW + gap), y, colW, 23f);
                }
                y += 26f;
            }
            return y;
        }

        private void OpenAddActionPopover(BlockProgram prog)
        {
            _popoverTitleLbl.text = "ADD ACTION";
            const float colW = 118f;
            const float gap = 4f;
            const int cols = 3;
            float popW = 12f + cols * colW + (cols - 1) * gap;

            float y = 0f;
            y = BuildActionPaletteGroup(prog, "COMMON", CommonActions, y, cols, colW, gap);
            y += 6f;
            y = BuildActionPaletteGroup(prog, "MORE", AdvancedActions, y, cols, colW, gap);

            _popoverBoxRt.sizeDelta = new Vector2(popW, 34f + y);
        }

        private float BuildActionPaletteGroup(BlockProgram prog, string heading, ActionType[] items, float startY, int cols, float colW, float gap)
        {
            var h = SmartBlocksTheme.CreateText("H_" + heading, _popoverBodyRt, heading, 7.2f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(h.rectTransform, 2f, startY, 120f, 14f);
            float y = startY + 16f;

            for (int r = 0; r < items.Length; r += cols)
            {
                for (int c = 0; c < cols && (r + c) < items.Length; c++)
                {
                    ActionType t = items[r + c];
                    var btn = SmartBlocksTheme.CreateButton("AA_" + t, _popoverBodyRt, BlockLabels.ActionNames[(int)t].ToUpperInvariant(), 7.6f, () =>
                    {
                        ActionBlock created = ActionBlock.CreateDefault(t);
                        prog.Actions.Add(created);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        if (t == ActionType.PartAction)
                        {
                            StartPickMode(created.TargetPart, PartFilterKind.HasActions, picked => AutoSelectSmartPartAction(created, picked, notify: false));
                        }
                        else if (t == ActionType.PartFuelFlow)
                        {
                            StartPickMode(created.TargetPart, PartFilterKind.HasResourcesOrCrossfeed, null);
                        }
                        else
                        {
                            RebuildAll(preserveScroll: true);
                        }
                    }, out var bg, out _, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                    SmartBlocksTheme.SetTopLeft(bg.rectTransform, c * (colW + gap), y, colW, 23f);
                }
                y += 26f;
            }
            return y;
        }

        private void OpenOptionGridPopover(string title, string[] options, int selectedIndex, int cols, Action<int> onSelect)
        {
            _popoverTitleLbl.text = title;
            int count = options.Length;
            int rows = (count + cols - 1) / cols;
            float colW = cols == 1 ? 176f : (cols == 2 ? 142f : (cols == 3 ? 106f : (cols == 4 ? 76f : 62f)));
            const float gap = 4f;
            float popW = 12f + cols * colW + (cols - 1) * gap;
            float popH = 34f + rows * 25f;

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    int idx = r * cols + c;
                    if (idx >= count) break;
                    bool sel = idx == selectedIndex;
                    int captured = idx;
                    var btn = SmartBlocksTheme.CreateButton("Opt_" + idx, _popoverBodyRt, options[idx].ToUpperInvariant(), 7.5f, () =>
                    {
                        ClosePopover();
                        onSelect?.Invoke(captured);
                        _activeModule.NotifyProgramsChanged();
                        if (!_partPicker.IsPicking)
                            RebuildAll(preserveScroll: true);
                    }, out var bg, out _, cols >= 4 ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);

                    if (sel)
                    {
                        SmartBlocksTheme.StyleButton(btn,
                            SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                            SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                    }
                    SmartBlocksTheme.SetTopLeft(bg.rectTransform, c * (colW + gap), r * 25f, colW, 22f);
                }
            }

            _popoverBoxRt.sizeDelta = new Vector2(popW, popH);
        }

        private void OpenResourcePopover(ConditionBlock c)
        {
            _popoverTitleLbl.text = "SELECT RESOURCE";
            SmartBlocksPartPicker.CollectCraftResourceNames(
                _activeModule,
                (ResourceScope)c.SubMode == ResourceScope.SpecificPart ? c.TargetPart : null,
                _cachedResources);

            int count = _cachedResources.Count;
            const int cols = 2;
            const float colW = 152f;
            const float gap = 4f;
            int rows = Math.Max(1, (count + cols - 1) / cols);
            float popW = 12f + cols * colW + gap;
            float popH = Mathf.Min(240f, 36f + rows * 25f);

            SmartBlocksTheme.CreateOverlayScrollView(_popoverBodyRt, out var content, spacing: 3f, padLeft: 0, padRight: 4, padTop: 0, padBottom: 0);
            for (int r = 0; r < rows; r++)
            {
                var rowGo = CreateFixedRow("ResRow_" + r, content, 22f);
                for (int j = 0; j < cols; j++)
                {
                    int idx = r * cols + j;
                    if (idx >= count) break;
                    string rn = _cachedResources[idx];
                    bool cur = string.Equals(rn, c.ResourceName, StringComparison.Ordinal);
                    var btn = SmartBlocksTheme.CreateButton("Res_" + idx, rowGo.transform, SmartBlocksPartPicker.GetResourceDropdownLabel(rn), 7.5f, () =>
                    {
                        c.ResourceName = rn;
                        c.InvalidateResourceCache();
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildAll(preserveScroll: true);
                    }, out var bg, out _, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                    if (cur)
                    {
                        SmartBlocksTheme.StyleButton(btn,
                            SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                            SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                    }
                    SmartBlocksTheme.SetTopLeft(bg.rectTransform, j * (colW + gap), 0f, colW, 22f);
                }
            }

            _popoverBoxRt.sizeDelta = new Vector2(popW, popH);
        }

        private void OpenPartListPopover(PartTargetRef target, PartFilterKind filter, ConditionBlock condOwner, ActionBlock actOwner)
        {
            _popoverTitleLbl.text = "SELECT PART";
            _popoverHintLbl.text = "HOVER TO PREVIEW";
            RebuildStagePartList(filter);

            const float popW = 310f;
            const float popH = 228f;
            SmartBlocksTheme.CreateOverlayScrollView(_popoverBodyRt, out var content, spacing: 2f, padLeft: 0, padRight: 5, padTop: 0, padBottom: 0);

            if (_cachedStageParts.Count == 0)
            {
                var none = SmartBlocksTheme.CreateText("None", content, "NO MATCHING PARTS ON CRAFT", 7.8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
                none.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
            }
            else
            {
                int lastStage = int.MinValue;
                for (int i = 0; i < _cachedStageParts.Count; i++)
                {
                    Part p = _cachedStageParts[i];
                    if (p == null) continue;

                    if (p.inverseStage != lastStage)
                    {
                        lastStage = p.inverseStage;
                        var stgHdr = SmartBlocksTheme.CreateText("Stg_" + lastStage, content,
                            lastStage >= 0 ? ("STAGE " + lastStage) : "UNSTAGED",
                            7.2f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                        stgHdr.gameObject.AddComponent<LayoutElement>().preferredHeight = 15f;
                    }

                    string itemText = PartTargetRef.BuildPartDisplayName(p);
                    string bestRes = SmartBlocksPartPicker.PickBestResourceForPart(p);
                    if (!string.IsNullOrEmpty(bestRes))
                        itemText += "  ·  " + SmartBlocksPartPicker.GetResourceShortLabel(bestRes);
                    if (p.symmetryCounterparts != null && p.symmetryCounterparts.Count > 0)
                        itemText += "  (" + (p.symmetryCounterparts.Count + 1) + "x)";

                    bool isCur = target != null && target.HasTarget && target.PrimaryPartId == p.persistentId;
                    Part capturedPart = p;
                    var btn = SmartBlocksTheme.CreateButton("PartItem_" + i, content, itemText, 7.6f, () =>
                    {
                        bool hasSym = capturedPart.symmetryCounterparts != null && capturedPart.symmetryCounterparts.Count > 0;
                        target.SetFromPart(capturedPart, hasSym);
                        if (condOwner != null && condOwner.Type == ConditionType.Resource)
                            SyncConditionResourceToPart(condOwner, capturedPart, notify: false);
                        if (actOwner != null && actOwner.Type == ActionType.PartAction)
                            AutoSelectSmartPartAction(actOwner, capturedPart, notify: false);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildAll(preserveScroll: true);
                    }, out var bg, out _, TextAlignmentOptions.MidlineLeft, isCur ? FontStyles.Bold : FontStyles.Normal, true);
                    btn.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

                    var hv = btn.GetComponent<VectorHoverFeedback>();
                    if (isCur)
                    {
                        hv.SetColors(
                            SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                            SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                    }
                    hv.OnEnterExtra = () => _partPicker.HighlightSinglePartFromUi(capturedPart);
                    hv.OnExitExtra = () => _partPicker.ClearUiHighlight();
                }
            }

            _popoverBoxRt.sizeDelta = new Vector2(popW, popH);
        }

        private void OpenPartActionPopover(ActionBlock a)
        {
            _popoverTitleLbl.text = "SELECT PART ACTION";
            SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, a.TargetPart, _resolveCheckScratch);
            if (_resolveCheckScratch.Count > 0)
                SmartBlocksPartPicker.CollectPartActions(_resolveCheckScratch[0], _cachedPartActions);
            else
                _cachedPartActions.Clear();

            const int cols = 2;
            const float colW = 152f;
            const float gap = 4f;
            float popW = 12f + cols * colW + gap;

            if (_cachedPartActions.Count == 0)
            {
                var none = SmartBlocksTheme.CreateText("NoAct", _popoverBodyRt, "NO ACTIVE ACTIONS ON PART", 7.8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
                SmartBlocksTheme.Stretch(none.rectTransform);
                _popoverBoxRt.sizeDelta = new Vector2(popW, 66f);
                return;
            }

            int count = _cachedPartActions.Count;
            int rows = (count + cols - 1) / cols;
            float popH = Mathf.Min(230f, 36f + rows * 25f);
            SmartBlocksTheme.CreateOverlayScrollView(_popoverBodyRt, out var content, spacing: 3f, padLeft: 0, padRight: 4, padTop: 0, padBottom: 0);

            for (int r = 0; r < rows; r++)
            {
                var rowGo = CreateFixedRow("PaRow_" + r, content, 22f);
                for (int c = 0; c < cols; c++)
                {
                    int idx = r * cols + c;
                    if (idx >= count) break;
                    PartActionOption opt = _cachedPartActions[idx];
                    bool isCur = string.Equals(a.ActionName, opt.ActionName, StringComparison.Ordinal) &&
                                 string.Equals(a.ActionModuleName, opt.ModuleName, StringComparison.Ordinal) &&
                                 a.IntParam == opt.ModuleOrdinal;
                    PartActionOption captured = opt;
                    var btn = SmartBlocksTheme.CreateButton("Pa_" + idx, rowGo.transform, opt.DisplayLabel, 7.5f, () =>
                    {
                        a.ActionModuleName = captured.ModuleName;
                        a.IntParam = captured.ModuleOrdinal;
                        a.ActionName = captured.ActionName;
                        a.ActionGuiName = captured.DisplayLabel;
                        if (!captured.SupportsActionMode) a.SubMode = 0;
                        _activeModule.NotifyProgramsChanged();
                        ClosePopover();
                        RebuildAll(preserveScroll: true);
                    }, out var bg, out _, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                    if (isCur)
                    {
                        SmartBlocksTheme.StyleButton(btn,
                            SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                            SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                    }
                    SmartBlocksTheme.SetTopLeft(bg.rectTransform, c * (colW + gap), 0f, colW, 22f);
                }
            }

            _popoverBoxRt.sizeDelta = new Vector2(popW, popH);
        }

        private void OpenProgramPickerPopover(BlockProgram currentProg, int selectedId, Action<int> onChoose)
        {
            _popoverTitleLbl.text = "SELECT PROGRAM";
            const float popW = 212f;
            int shown = 0;
            float y = 0f;

            for (int i = 0; i < _activeModule.Programs.Count; i++)
            {
                BlockProgram other = _activeModule.Programs[i];
                if (other == currentProg) continue;
                shown++;
                bool cur = other.Id == selectedId;
                int capturedId = other.Id;
                var btn = SmartBlocksTheme.CreateButton("Prg_" + other.Id, _popoverBodyRt, other.Name, 7.6f, () =>
                {
                    ClosePopover();
                    onChoose?.Invoke(capturedId);
                }, out var bg, out _, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                if (cur)
                {
                    SmartBlocksTheme.StyleButton(btn,
                        SmartBlocksTheme.AccentFill, SmartBlocksTheme.Accent, SmartBlocksTheme.Accent,
                        SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
                }
                SmartBlocksTheme.SetTopLeft(bg.rectTransform, 0f, y, popW - 12f, 22f);
                y += 25f;
            }

            if (shown == 0)
            {
                var l = SmartBlocksTheme.CreateText("NoOther", _popoverBodyRt, "NO OTHER PROGRAMS", 7.8f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
                SmartBlocksTheme.SetTopLeft(l.rectTransform, 0f, 4f, popW - 12f, 22f);
                y = 28f;
            }

            _popoverBoxRt.sizeDelta = new Vector2(popW, 34f + y);
        }

        private void OpenTemplatesPopover()
        {
            _popoverTitleLbl.text = "TEMPLATES";
            const float popW = 196f;
            string[] keys = { "autostage", "fairing", "chute", "ec_low", "booster" };
            string[] names = { "AUTO-STAGE EMPTY", "AUTO FAIRING (SPACE)", "DESCENT CHUTE 2KM", "LOW EC TRIGGER", "BOOSTER RECOVERY" };

            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                var btn = SmartBlocksTheme.CreateButton("Tmpl_" + k, _popoverBodyRt, names[i], 7.6f, () => AddPreset(k),
                    out var bg, out _, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                SmartBlocksTheme.SetTopLeft(bg.rectTransform, 0f, i * 25f, popW - 12f, 22f);
            }

            _popoverBoxRt.sizeDelta = new Vector2(popW, 34f + keys.Length * 25f);
        }

        private void OpenOptionsPopover()
        {
            _popoverTitleLbl.text = "OPTIONS";
            const float popW = 216f;
            float y = 0f;

            // Require EC toggle item (VectorHUD Settings style)
            BuildPopoverToggleRow("REQUIRE ELECTRIC CHARGE", _activeModule.RequireElectricCharge, popW - 12f, y, () =>
            {
                _activeModule.RequireElectricCharge = !_activeModule.RequireElectricCharge;
                _activeModule.NotifyProgramsChanged();
                OpenOptionsPopoverRebuild();
            });
            y += 26f;

            BlockProgram sel = GetSelectedProgram();
            if (sel != null)
            {
                BuildPopoverToggleRow("STOP WARP ON TRIGGER", sel.AutoStopWarp, popW - 12f, y, () =>
                {
                    sel.AutoStopWarp = !sel.AutoStopWarp;
                    _activeModule.NotifyProgramsChanged();
                    OpenOptionsPopoverRebuild();
                });
                y += 26f;
            }

            // UI Scale segmented presets (85% | 100% | 115%) — matches VectorHUD Style tab
            var scLbl = SmartBlocksTheme.CreateText("ScLbl", _popoverBodyRt, "UI SCALE", 7.4f, SmartBlocksTheme.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            SmartBlocksTheme.SetTopLeft(scLbl.rectTransform, 2f, y + 3f, 54f, 20f);

            var scTrack = SmartBlocksTheme.CreatePanel("ScTrack", _popoverBodyRt, SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, 1f, false);
            SmartBlocksTheme.SetTopLeft(scTrack.rectTransform, 60f, y + 2f, 144f, 22f);

            for (int i = 0; i < ScalePresets.Length; i++)
            {
                float sc = ScalePresets[i];
                bool active = Mathf.Abs(_uiScale - sc) < 0.02f;
                var b = SmartBlocksTheme.CreateButton("Sc_" + i, scTrack.transform, Mathf.RoundToInt(sc * 100f) + "%", 7.4f, () =>
                {
                    _uiScale = sc;
                    ApplyWindowScaleAndClamp();
                    OpenOptionsPopoverRebuild();
                }, out var bg, out var lbl);
                StyleSegmentedPill(b, lbl, active);
                SmartBlocksTheme.SetTopLeft(bg.rectTransform, 2f + i * 47f, 2f, 45f, 18f);
            }
            y += 30f;

            _popoverBoxRt.sizeDelta = new Vector2(popW, 34f + y);
        }

        private void OpenOptionsPopoverRebuild()
        {
            SmartBlocksTheme.ClearChildren(_popoverBodyRt);
            OpenOptionsPopover();
            PositionPopoverNearAnchor(_optFooterBtn.GetComponent<RectTransform>(), _popoverBoxRt.sizeDelta.x, _popoverBoxRt.sizeDelta.y, preferAbove: true);
        }

        private void BuildPopoverToggleRow(string label, bool on, float width, float y, Action onToggle)
        {
            var btn = SmartBlocksTheme.CreateButton("Tog_" + label, _popoverBodyRt, label, 7.5f, onToggle,
                out var bg, out var lbl, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            SmartBlocksTheme.Stretch(lbl.rectTransform, 8f, 0f, 18f, 0f);
            SmartBlocksTheme.SetTopLeft(bg.rectTransform, 0f, y, width, 23f);

            var dot = SmartBlocksTheme.CreatePanel("TDot", bg.transform, Color.clear, Color.clear, 0f, false);
            dot.Glyph = SmartBlocksGlyph.Dot;
            dot.GlyphColor = on ? SmartBlocksTheme.Accent : SmartBlocksTheme.FgDim;
            SmartBlocksTheme.SetTopRight(dot.rectTransform, 6f, 5f, 10f, 12f);

            if (on)
            {
                SmartBlocksTheme.StyleButton(btn,
                    SmartBlocksTheme.AccentFill, SmartBlocksTheme.AccentLine, SmartBlocksTheme.Fg,
                    SmartBlocksTheme.AccentHover, SmartBlocksTheme.Accent, SmartBlocksTheme.Fg);
            }
            else
            {
                SmartBlocksTheme.StyleButton(btn,
                    SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, SmartBlocksTheme.Fg2,
                    SmartBlocksTheme.Surface1, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
            }
        }

        // =========================================================================
        // REUSABLE VECTORHUD-NATIVE MICRO CONTROLS
        // =========================================================================

        private static GameObject CreateFixedRow(string name, Transform parent, float height)
        {
            var go = SmartBlocksTheme.CreateUIObject(name, parent);
            go.AddComponent<LayoutElement>().preferredHeight = height;
            return go;
        }

        private void AddZoneSeam()
        {
            var seam = SmartBlocksTheme.CreatePanel("ZoneSeam", _workspaceContent, SmartBlocksTheme.Line, Color.clear, 0f, false);
            seam.gameObject.AddComponent<LayoutElement>().preferredHeight = 1f;
        }

        private void BuildEmptyZoneWell(string text, Action<RectTransform> onClick)
        {
            SmartBlocksVectorGraphic wellBg = null;
            var btn = SmartBlocksTheme.CreateButton("EmptyWell", _workspaceContent, text, 7.6f, () =>
            {
                if (wellBg != null) onClick?.Invoke(wellBg.rectTransform);
            }, out wellBg, out _, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, false);
            btn.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
            SmartBlocksTheme.StyleButton(btn,
                SmartBlocksTheme.WellBg, SmartBlocksTheme.LineSoft, SmartBlocksTheme.FgMuted,
                SmartBlocksTheme.Surface1, SmartBlocksTheme.AccentLine, SmartBlocksTheme.Accent);
        }

        private void BuildOptionDropdown(
            Transform parent, float x, float y, float width,
            string key, string currentLabel, string title,
            string[] options, int selectedIndex, int cols, Action<int> onSelect)
        {
            Button btn = null;
            btn = SmartBlocksTheme.CreateDropdownButton("DD_" + key, parent, currentLabel, 7.5f, _openPopoverKey == key, false, () =>
            {
                ToggleAnchoredPopover(key, btn.GetComponent<RectTransform>(), false, () =>
                    OpenOptionGridPopover(title, options, selectedIndex, cols, onSelect));
            }, out var bg, out _);
            SmartBlocksTheme.SetTopLeft(bg.rectTransform, x, y, width, RowCtrlH);
        }

        private static void BuildSegmented2(
            Transform parent, float x, float y,
            string opt0, string opt1, float w0, float w1, float height,
            int current, Action<int> onChange)
        {
            int val = current == 0 ? 0 : 1;
            float trackW = w0 + w1 + 6f;
            float innerH = height - 4f;
            var track = SmartBlocksTheme.CreatePanel("Seg2", parent, SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, 1f, false);
            SmartBlocksTheme.SetTopLeft(track.rectTransform, x, y, trackW, height);

            var b0 = SmartBlocksTheme.CreateButton("S0", track.transform, opt0, 7.4f, () => { if (val != 0) onChange(0); }, out var bg0, out var l0);
            StyleSegmentedPill(b0, l0, val == 0);
            SmartBlocksTheme.SetTopLeft(bg0.rectTransform, 2f, 2f, w0, innerH);

            var b1 = SmartBlocksTheme.CreateButton("S1", track.transform, opt1, 7.4f, () => { if (val != 1) onChange(1); }, out var bg1, out var l1);
            StyleSegmentedPill(b1, l1, val == 1);
            SmartBlocksTheme.SetTopLeft(bg1.rectTransform, 4f + w0, 2f, w1, innerH);
        }

        private static void BuildSegmented3(
            Transform parent, float x, float y,
            string opt0, string opt1, string opt2,
            float w0, float w1, float w2, float height,
            int current, Action<int> onChange)
        {
            int val = Mathf.Clamp(current, 0, 2);
            float trackW = w0 + w1 + w2 + 8f;
            float innerH = height - 4f;
            var track = SmartBlocksTheme.CreatePanel("Seg3", parent, SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, 1f, false);
            SmartBlocksTheme.SetTopLeft(track.rectTransform, x, y, trackW, height);

            var b0 = SmartBlocksTheme.CreateButton("S0", track.transform, opt0, 7.3f, () => { if (val != 0) onChange(0); }, out var bg0, out var l0);
            StyleSegmentedPill(b0, l0, val == 0);
            SmartBlocksTheme.SetTopLeft(bg0.rectTransform, 2f, 2f, w0, innerH);

            var b1 = SmartBlocksTheme.CreateButton("S1", track.transform, opt1, 7.3f, () => { if (val != 1) onChange(1); }, out var bg1, out var l1);
            StyleSegmentedPill(b1, l1, val == 1);
            SmartBlocksTheme.SetTopLeft(bg1.rectTransform, 4f + w0, 2f, w1, innerH);

            var b2 = SmartBlocksTheme.CreateButton("S2", track.transform, opt2, 7.3f, () => { if (val != 2) onChange(2); }, out var bg2, out var l2);
            StyleSegmentedPill(b2, l2, val == 2);
            SmartBlocksTheme.SetTopLeft(bg2.rectTransform, 6f + w0 + w1, 2f, w2, innerH);
        }

        private static void StyleSegmentedPill(Button btn, TextMeshProUGUI lbl, bool active)
        {
            if (btn == null) return;
            if (active)
            {
                // Iconic VectorHUD high-contrast white-on-obsidian active segment
                SmartBlocksTheme.StyleButton(btn,
                    SmartBlocksTheme.Fg, Color.clear, SmartBlocksTheme.WellBg,
                    SmartBlocksTheme.Fg, Color.clear, SmartBlocksTheme.WellBg);
                if (lbl != null) lbl.fontStyle = FontStyles.Bold;
            }
            else
            {
                SmartBlocksTheme.StyleButton(btn,
                    Color.clear, Color.clear, SmartBlocksTheme.FgMuted,
                    SmartBlocksTheme.Surface2, Color.clear, SmartBlocksTheme.Fg);
                if (lbl != null) lbl.fontStyle = FontStyles.Bold;
            }
        }

        private void BuildStepper(Transform parent, float x, float y, string prefix, int value, int min, int max, float valW, Action<int> onChanged)
        {
            TextMeshProUGUI valLbl = null;
            int cur = value;

            SmartBlocksTheme.CreateIconButton("StepDn", parent, SmartBlocksGlyph.Minus, () =>
            {
                int next = Mathf.Max(min, cur - 1);
                if (next != cur)
                {
                    cur = next;
                    onChanged(cur);
                    if (valLbl != null) valLbl.text = prefix + cur;
                    _activeModule.NotifyProgramsChanged();
                }
            }, out var dnBg,
                SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, SmartBlocksTheme.Fg2,
                SmartBlocksTheme.Surface2, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
            SmartBlocksTheme.SetTopLeft(dnBg.rectTransform, x, y, 20f, RowCtrlH);

            var box = SmartBlocksTheme.CreatePanel("StepVal", parent, SmartBlocksTheme.WellBg, SmartBlocksTheme.Line, 1f, false);
            SmartBlocksTheme.SetTopLeft(box.rectTransform, x + 20f, y, valW, RowCtrlH);
            valLbl = SmartBlocksTheme.CreateText("Val", box.transform, prefix + cur, 7.8f, SmartBlocksTheme.Fg, TextAlignmentOptions.Center, FontStyles.Bold);
            SmartBlocksTheme.Stretch(valLbl.rectTransform);

            SmartBlocksTheme.CreateIconButton("StepUp", parent, SmartBlocksGlyph.Plus, () =>
            {
                int next = Mathf.Min(max, cur + 1);
                if (next != cur)
                {
                    cur = next;
                    onChanged(cur);
                    if (valLbl != null) valLbl.text = prefix + cur;
                    _activeModule.NotifyProgramsChanged();
                }
            }, out var upBg,
                SmartBlocksTheme.Surface1, SmartBlocksTheme.Line, SmartBlocksTheme.Fg2,
                SmartBlocksTheme.Surface2, SmartBlocksTheme.LineStrong, SmartBlocksTheme.Fg);
            SmartBlocksTheme.SetTopLeft(upBg.rectTransform, x + 20f + valW, y, 20f, RowCtrlH);
        }

        private TMP_InputField BuildDoubleInput(
            Transform parent, float x, float y, float width, double initial,
            Action<double> onChanged, bool nonNegative = false)
        {
            string initStr = initial.ToString("0.###", CultureInfo.InvariantCulture);
            var inp = SmartBlocksTheme.CreateInputField("NumInp", parent, initStr, "0", 8.2f,
                TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.MidlineRight, 16);
            SmartBlocksTheme.SetTopLeft(inp.GetComponent<RectTransform>(), x, y, width, RowCtrlH);

            double lastValid = initial;
            inp.onValueChanged.AddListener(s =>
            {
                if (string.IsNullOrEmpty(s)) return;
                string norm = s.Replace(',', '.');
                if (double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                    !double.IsNaN(parsed) && !double.IsInfinity(parsed))
                {
                    if (nonNegative && parsed < 0.0) parsed = 0.0;
                    lastValid = parsed;
                    onChanged(parsed);
                }
            });
            inp.onEndEdit.AddListener(s =>
            {
                string norm = (s ?? string.Empty).Replace(',', '.');
                if (double.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                    !double.IsNaN(parsed) && !double.IsInfinity(parsed))
                {
                    if (nonNegative && parsed < 0.0) parsed = 0.0;
                    lastValid = parsed;
                    onChanged(parsed);
                }
                SmartBlocksTheme.SetInputTextQuiet(inp, lastValid.ToString("0.###", CultureInfo.InvariantCulture));
                _activeModule?.NotifyProgramsChanged();
            });
            return inp;
        }

        private TMP_InputField BuildFloatInput(
            Transform parent, float x, float y, float width, float initial, float min, float max, Action<float> onChanged)
        {
            string initStr = initial.ToString("0.#", CultureInfo.InvariantCulture);
            var inp = SmartBlocksTheme.CreateInputField("FltInp", parent, initStr, "0", 8.2f,
                TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.MidlineRight, 10);
            SmartBlocksTheme.SetTopLeft(inp.GetComponent<RectTransform>(), x, y, width, RowCtrlH);

            float lastValid = initial;
            inp.onValueChanged.AddListener(s =>
            {
                if (string.IsNullOrEmpty(s)) return;
                string norm = s.Replace(',', '.');
                if (float.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                    !float.IsNaN(parsed) && !float.IsInfinity(parsed))
                {
                    lastValid = Mathf.Clamp(parsed, min, max);
                    onChanged(lastValid);
                }
            });
            inp.onEndEdit.AddListener(s =>
            {
                string norm = (s ?? string.Empty).Replace(',', '.');
                if (float.TryParse(norm, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                    !float.IsNaN(parsed) && !float.IsInfinity(parsed))
                {
                    lastValid = Mathf.Clamp(parsed, min, max);
                    onChanged(lastValid);
                }
                SmartBlocksTheme.SetInputTextQuiet(inp, lastValid.ToString("0.#", CultureInfo.InvariantCulture));
                _activeModule?.NotifyProgramsChanged();
            });
            return inp;
        }

        // =========================================================================
        // ZERO-ALLOC 5 HZ LIVE FLIGHT UPDATES
        // =========================================================================

        private void RefreshFlightLiveValues()
        {
            if (_activeModule == null) return;
            double ut = Planetarium.GetUniversalTime();

            for (int i = 0; i < _sidebarLiveRows.Count; i++)
                UpdateSidebarLiveRow(_sidebarLiveRows[i], ut, true);

            for (int i = 0; i < _condLiveRefs.Count; i++)
                UpdateConditionLiveRef(_condLiveRefs[i]);

            BlockProgram prog = GetSelectedProgram();
            if (prog != null)
            {
                bool showRearm = prog.Enabled && prog.State != ProgramState.Armed;
                if (_rearmBtn != null && _rearmBtn.gameObject.activeSelf != showRearm)
                    _rearmBtn.gameObject.SetActive(showRearm);

                RefreshDelayLiveVisual(prog, ut);
            }

            RefreshFooterStatus();
        }

        private void UpdateSidebarLiveRow(SidebarLiveRow row, double ut, bool inFlight)
        {
            BlockProgram prog = row.Program;
            bool hasWarn = HasProgramConfigWarning(prog);

            SmartBlocksGlyph glyph = hasWarn ? SmartBlocksGlyph.Warning : SmartBlocksGlyph.Dot;
            Color pipCol = hasWarn ? SmartBlocksTheme.Amber : GetProgramStatusColor(prog);
            if (row.Pip.Glyph != glyph || row.Pip.GlyphColor != pipCol)
            {
                row.Pip.Glyph = glyph;
                row.Pip.GlyphColor = pipCol;
                row.Pip.SetVerticesDirty();
            }

            if (!prog.Enabled)
            {
                if (row.LastStateHash != 1)
                {
                    row.MetaLbl.text = "OFF";
                    row.MetaLbl.color = SmartBlocksTheme.FgDim;
                    row.LastStateHash = 1;
                }
            }
            else if (hasWarn)
            {
                if (row.LastStateHash != 2)
                {
                    row.MetaLbl.text = "FIX";
                    row.MetaLbl.color = SmartBlocksTheme.Amber;
                    row.LastStateHash = 2;
                }
            }
            else if (inFlight && prog.State == ProgramState.Delaying)
            {
                double rem = Math.Max(0.0, prog.DelayEndUT - ut);
                _fmt.Clear();
                _fmt.AppendFixed(rem, 1);
                _fmt.Append('s');
                _fmt.Commit(row.MetaLbl);
                row.MetaLbl.color = SmartBlocksTheme.Amber;
                row.LastStateHash = 3;
            }
            else if (inFlight && prog.State == ProgramState.WaitingUnpack)
            {
                if (row.LastStateHash != 4)
                {
                    row.MetaLbl.text = "UNPK";
                    row.MetaLbl.color = SmartBlocksTheme.Amber;
                    row.LastStateHash = 4;
                }
            }
            else if (inFlight && prog.State == ProgramState.Done)
            {
                if (row.LastStateHash != 5)
                {
                    row.MetaLbl.text = "DONE";
                    row.MetaLbl.color = SmartBlocksTheme.Ok;
                    row.LastStateHash = 5;
                }
            }
            else if (inFlight && prog.State == ProgramState.WaitingReset)
            {
                if (row.LastStateHash != 6)
                {
                    row.MetaLbl.text = "RST";
                    row.MetaLbl.color = SmartBlocksTheme.Accent;
                    row.LastStateHash = 6;
                }
            }
            else if (row.LastStateHash != 0)
            {
                row.MetaLbl.text = string.Empty;
                row.LastStateHash = 0;
            }
        }

        private void UpdateConditionLiveRef(ConditionLiveRef r)
        {
            ConditionBlock c = r.Condition;
            bool res = c.LastResult;
            bool valid = c.LastSampleValid;

            if (!r.Initialized || res != r.LastResult)
            {
                r.Dot.GlyphColor = res ? SmartBlocksTheme.Ok : SmartBlocksTheme.FgDim;
                r.Dot.SetVerticesDirty();

                bool hasErr = (ConditionNeedsPartRow(c) && !c.TargetPart.HasTarget) || IsSpecificPartResourceMismatch(c);
                Color border = hasErr ? SmartBlocksTheme.DangerLine : (res ? SmartBlocksTheme.OkLine : SmartBlocksTheme.Line);
                if (r.CardBg.BorderColor != border)
                {
                    r.CardBg.BorderColor = border;
                    r.CardBg.SetVerticesDirty();
                }
            }

            r.LiveLbl.color = (!valid && c.Type == ConditionType.Resource)
                ? SmartBlocksTheme.Danger
                : (res ? SmartBlocksTheme.Ok : SmartBlocksTheme.FgMuted);

            WriteConditionTelemetry(c, r.LiveLbl);
            r.LastResult = res;
            r.LastValid = valid;
            r.Initialized = true;
        }

        private void WriteConditionTelemetry(ConditionBlock c, TextMeshProUGUI target)
        {
            _fmt.Clear();
            switch (c.Type)
            {
                case ConditionType.Resource:
                    if (!c.LastSampleValid) _fmt.Append("N/A");
                    else { _fmt.AppendFixed(c.LastMeasuredValue, 1); _fmt.Append('%'); }
                    break;
                case ConditionType.Altitude:
                    if (!c.LastSampleValid) _fmt.Append(c.LastResult ? "TRUE" : "WAIT");
                    else if (Math.Abs(c.LastMeasuredValue) >= 1000.0) { _fmt.AppendFixed(c.LastMeasuredValue * 0.001, 1, true); _fmt.Append(" km"); }
                    else { _fmt.AppendFixed(c.LastMeasuredValue, 0, true); _fmt.Append(" m"); }
                    break;
                case ConditionType.Speed:
                    if (!c.LastSampleValid) _fmt.Append(c.LastResult ? "TRUE" : "WAIT");
                    else { _fmt.AppendFixed(c.LastMeasuredValue, 0, true); _fmt.Append(" m/s"); }
                    break;
                case ConditionType.Orbit:
                    if (!c.LastSampleValid) _fmt.Append(c.LastResult ? "TRUE" : "WAIT");
                    else
                    {
                        OrbitMetric om = (OrbitMetric)c.SubMode;
                        if (om == OrbitMetric.TimeToApoapsis || om == OrbitMetric.TimeToPeriapsis)
                        {
                            _fmt.AppendFixed(c.LastMeasuredValue, 0, true);
                            _fmt.Append('s');
                        }
                        else
                        {
                            _fmt.AppendFixed(c.LastMeasuredValue * 0.001, 1, true);
                            _fmt.Append(" km");
                        }
                    }
                    break;
                case ConditionType.Atmosphere:
                    if (!c.LastSampleValid) _fmt.Append(c.LastResult ? "TRUE" : "WAIT");
                    else if (c.LastMeasuredValue > 0.01) { _fmt.AppendFixed(c.LastMeasuredValue, 1); _fmt.Append(" kPa"); }
                    else _fmt.Append("VAC");
                    break;
                case ConditionType.Proximity:
                    if (!c.LastSampleValid) _fmt.Append("--");
                    else if (c.LastMeasuredValue >= 1000.0) { _fmt.AppendFixed(c.LastMeasuredValue * 0.001, 2); _fmt.Append(" km"); }
                    else { _fmt.AppendFixed(c.LastMeasuredValue, 0, true); _fmt.Append(" m"); }
                    break;
                default:
                    _fmt.Append(c.LastResult ? "TRUE" : "WAIT");
                    break;
            }
            _fmt.Commit(target);
        }

        private void RefreshDelayLiveVisual(BlockProgram prog, double ut)
        {
            if (_delayRemLbl == null || _delayProgBar == null || _delayCardLayout == null) return;

            bool delaying = prog.State == ProgramState.Delaying;
            if (delaying)
            {
                double rem = Math.Max(0.0, prog.DelayEndUT - ut);
                double total = Math.Max(0.001, prog.DelayEndUT - prog.DelayStartUT);
                float frac = Mathf.Clamp01((float)((ut - prog.DelayStartUT) / total));

                _fmt.Clear();
                _fmt.AppendFixed(rem, 1);
                _fmt.Append("s REMAINING");
                _fmt.Commit(_delayRemLbl);

                if (!_delayProgBar.gameObject.activeSelf)
                {
                    _delayProgBar.gameObject.SetActive(true);
                    _delayCardLayout.preferredHeight = 37f;
                }
                _delayProgBar.ProgressEnd = frac;
                _delayProgBar.SetVerticesDirty();
            }
            else if (_delayProgBar.gameObject.activeSelf)
            {
                _delayRemLbl.text = string.Empty;
                _delayProgBar.gameObject.SetActive(false);
                _delayCardLayout.preferredHeight = 30f;
            }
        }

        // =========================================================================
        // ACTIONS, PRESETS, VALIDATION & HELPERS
        // =========================================================================

        private BlockProgram GetSelectedProgram()
        {
            return _activeModule != null ? _activeModule.FindProgramById(_selectedProgramId) : null;
        }

        private void OnProgramNameChanged(string next)
        {
            BlockProgram prog = GetSelectedProgram();
            if (prog == null) return;
            prog.Name = next ?? string.Empty;

            // Update matching sidebar row label directly without rebuilding tree
            for (int i = 0; i < _sidebarLiveRows.Count; i++)
            {
                if (_sidebarLiveRows[i].Program == prog && _sidebarLiveRows[i].NameLbl != null)
                {
                    _sidebarLiveRows[i].NameLbl.text = string.IsNullOrEmpty(prog.Name) ? ("Program " + prog.Id) : prog.Name;
                    break;
                }
            }
        }

        private void SetExecutionMode(ProgramExecutionMode mode)
        {
            BlockProgram prog = GetSelectedProgram();
            if (prog == null || prog.ExecutionMode == mode) return;
            prog.ExecutionMode = mode;
            _activeModule.NotifyProgramsChanged();
            RefreshToolbarAndFooter();
        }

        private void OnDeleteButtonClicked()
        {
            BlockProgram prog = GetSelectedProgram();
            if (prog == null || _activeModule == null) return;

            if (_confirmDeleteProgId == prog.Id)
            {
                _activeModule.DeleteProgram(prog);
                _selectedProgramId = _activeModule.Programs.Count > 0 ? _activeModule.Programs[0].Id : -1;
                _confirmDeleteProgId = -1;
                ClosePopover();
                RebuildAll(preserveScroll: false);
                return;
            }

            _confirmDeleteProgId = prog.Id;
            _confirmDeleteUntil = Time.unscaledTime + 3.5f;
            RefreshDeleteButtonVisual();
        }

        private void AddPreset(string key)
        {
            if (_activeModule == null) return;
            BlockProgram created = _activeModule.CreateNewProgram(key);
            if (string.Equals(key, "autostage", StringComparison.Ordinal) && created.Conditions.Count > 0)
            {
                created.Conditions[0].ResourceName = SmartBlocksPartPicker.PickBestResourceForCraft(_activeModule);
                created.Conditions[0].InvalidateResourceCache();
                _activeModule.NotifyProgramsChanged();
            }
            _selectedProgramId = created.Id;
            _confirmDeleteProgId = -1;
            ClosePopover();
            RebuildAll(preserveScroll: false);
        }

        private static bool ConditionNeedsPartRow(ConditionBlock c)
        {
            if (c.Type == ConditionType.Resource && (ResourceScope)c.SubMode == ResourceScope.SpecificPart) return true;
            if (c.Type == ConditionType.SRBMonitor && (SrbScope)c.SubMode2 == SrbScope.SpecificPart) return true;
            if (c.Type == ConditionType.FlightEvent && (FlightEventKind)c.SubMode == FlightEventKind.OnPartDetached) return true;
            return false;
        }

        private static PartFilterKind GetPartFilterForCondition(ConditionBlock c)
        {
            if (c.Type == ConditionType.Resource) return PartFilterKind.HasResources;
            if (c.Type == ConditionType.SRBMonitor) return PartFilterKind.IsSRB;
            return PartFilterKind.AnyPart;
        }

        private void RebuildStagePartList(PartFilterKind filter)
        {
            _cachedStageParts.Clear();
            List<Part> craft = SmartBlocksPartPicker.GetCraftParts(_activeModule);
            if (craft == null) return;

            for (int i = 0; i < craft.Count; i++)
            {
                Part p = craft[i];
                if (p != null && SmartBlocksPartPicker.MatchesFilter(p, filter, out _))
                    _cachedStageParts.Add(p);
            }

            _cachedStageParts.Sort((a, b) =>
            {
                int cmp = b.inverseStage.CompareTo(a.inverseStage);
                if (cmp != 0) return cmp;
                return string.Compare(PartTargetRef.BuildPartDisplayName(a), PartTargetRef.BuildPartDisplayName(b), StringComparison.Ordinal);
            });
        }

        private void SyncConditionResourceToPart(ConditionBlock c, Part pickedPart, bool notify = true)
        {
            if (c == null || c.Type != ConditionType.Resource || pickedPart == null) return;
            if (!SmartBlocksPartPicker.HasValidResource(pickedPart, c.ResourceName))
            {
                string best = SmartBlocksPartPicker.PickBestResourceForPart(pickedPart);
                if (!string.IsNullOrEmpty(best))
                {
                    c.ResourceName = best;
                    c.InvalidateResourceCache();
                    if (notify) _activeModule?.NotifyProgramsChanged();
                }
            }
        }

        private void AutoSelectSmartPartAction(ActionBlock a, Part pickedPart, bool notify = true)
        {
            if (a == null || pickedPart == null) return;
            SmartBlocksPartPicker.CollectPartActions(pickedPart, _cachedPartActions);
            if (_cachedPartActions.Count > 0)
            {
                int chosenIdx = 0;

                // When replacing a part (e.g. re-picking a [MISSING] part), preserve the user's previous
                // action if the newly picked part supports the exact same action!
                if (!string.IsNullOrEmpty(a.ActionName))
                {
                    int fallbackMatch = -1;
                    for (int i = 0; i < _cachedPartActions.Count; i++)
                    {
                        PartActionOption opt = _cachedPartActions[i];
                        if (!string.Equals(opt.ActionName, a.ActionName, StringComparison.Ordinal)) continue;
                        if (string.Equals(opt.ModuleName, a.ActionModuleName, StringComparison.Ordinal) &&
                            opt.ModuleOrdinal == a.IntParam)
                        {
                            chosenIdx = i;
                            fallbackMatch = -1;
                            break;
                        }
                        if (fallbackMatch < 0) fallbackMatch = i;
                    }
                    if (fallbackMatch >= 0) chosenIdx = fallbackMatch;
                }

                PartActionOption chosen = _cachedPartActions[chosenIdx];
                bool preserved = !string.IsNullOrEmpty(a.ActionName) &&
                                 string.Equals(a.ActionName, chosen.ActionName, StringComparison.Ordinal);

                a.ActionModuleName = chosen.ModuleName;
                a.IntParam = chosen.ModuleOrdinal;
                a.ActionName = chosen.ActionName;
                a.ActionGuiName = chosen.DisplayLabel;
                if (!chosen.SupportsActionMode)
                    a.SubMode = 0; // Activate (safe for one-shot actions like DeployFairingAction)
                else if (!preserved)
                    a.SubMode = 2; // Toggle default for 3-mode toggles (solar panels, cargo bays, lights)
            }
            else
            {
                a.ActionModuleName = string.Empty;
                a.IntParam = 0;
                a.ActionName = string.Empty;
                a.ActionGuiName = string.Empty;
            }
            if (notify) _activeModule?.NotifyProgramsChanged();
        }

        private bool IsPartMissingInEditor(PartTargetRef target)
        {
            if (!HighLogic.LoadedSceneIsEditor || target == null || !target.HasTarget) return false;
            SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, target, _resolveCheckScratch);
            return _resolveCheckScratch.Count == 0;
        }

        private bool IsSpecificPartResourceMismatch(ConditionBlock c)
        {
            if (c == null || c.Type != ConditionType.Resource || (ResourceScope)c.SubMode != ResourceScope.SpecificPart || !c.TargetPart.HasTarget)
                return false;
            SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, c.TargetPart, _resolveCheckScratch);
            if (_resolveCheckScratch.Count == 0) return false;
            for (int i = 0; i < _resolveCheckScratch.Count; i++)
            {
                if (SmartBlocksPartPicker.HasValidResource(_resolveCheckScratch[i], c.ResourceName))
                    return false;
            }
            return true;
        }

        private bool HasProgramConfigWarning(BlockProgram prog)
        {
            return TryGetProgramConfigIssue(prog, out _);
        }

        private bool TryGetProgramConfigIssue(BlockProgram prog, out string issue)
        {
            issue = null;
            if (prog == null || !prog.Enabled) return false;

            // Fresh blank program (0 IF & 0 THEN): stay calm without noisy amber FIX warning
            if (prog.Conditions.Count == 0 && prog.Actions.Count == 0) return false;

            if (prog.Conditions.Count == 0) { issue = "! ADD AT LEAST ONE IF CONDITION"; return true; }
            if (prog.Actions.Count == 0) { issue = "! ADD AT LEAST ONE THEN ACTION"; return true; }
            for (int i = 0; i < prog.Conditions.Count; i++)
            {
                ConditionBlock c = prog.Conditions[i];
                if (ConditionNeedsPartRow(c))
                {
                    if (!c.TargetPart.HasTarget) { issue = "! SELECT TARGET PART IN IF"; return true; }
                    if (IsPartMissingInEditor(c.TargetPart)) { issue = "! TARGET PART MISSING IN IF"; return true; }
                }
                if (IsSpecificPartResourceMismatch(c)) { issue = "! RESOURCE MISMATCH ON TARGET TANK"; return true; }
            }
            for (int i = 0; i < prog.Actions.Count; i++)
            {
                ActionBlock a = prog.Actions[i];
                if (a.Type == ActionType.PartAction)
                {
                    if (!a.TargetPart.HasTarget) { issue = "! SELECT TARGET PART IN THEN"; return true; }
                    if (IsPartMissingInEditor(a.TargetPart)) { issue = "! TARGET PART MISSING IN THEN"; return true; }
                    if (string.IsNullOrEmpty(a.ActionName)) { issue = "! CHOOSE PART ACTION IN THEN"; return true; }
                }
                else if (a.Type == ActionType.PartFuelFlow)
                {
                    if (!a.TargetPart.HasTarget) { issue = "! SELECT TARGET TANK IN THEN"; return true; }
                    if (IsPartMissingInEditor(a.TargetPart)) { issue = "! TARGET TANK MISSING IN THEN"; return true; }
                }
            }
            return false;
        }

        private static Color GetProgramStatusColor(BlockProgram p)
        {
            if (!p.Enabled || p.State == ProgramState.Disabled) return SmartBlocksTheme.FgDim;
            switch (p.State)
            {
                case ProgramState.Armed: return SmartBlocksTheme.Accent;
                case ProgramState.Delaying:
                case ProgramState.WaitingUnpack: return SmartBlocksTheme.Amber;
                case ProgramState.Done: return SmartBlocksTheme.Ok;
                case ProgramState.WaitingReset: return SmartBlocksTheme.Accent;
                default: return SmartBlocksTheme.FgDim;
            }
        }

        private static void RestoreScroll(ScrollRect sr, RectTransform content, float savedY)
        {
            if (sr == null || content == null) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            float viewH = sr.viewport != null ? sr.viewport.rect.height : 0f;
            float maxY = Mathf.Max(0f, content.rect.height - viewH);
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(savedY, 0f, maxY));
        }

        private static void Swap<T>(List<T> list, int a, int b)
        {
            T tmp = list[a];
            list[a] = list[b];
            list[b] = tmp;
        }

        // =========================================================================
        // WINDOW POSITIONING, SCALE, DRAGGING & AIRTIGHT VAB/FLIGHT INPUT LOCKS
        // =========================================================================

        private void ApplyWindowScaleAndClamp()
        {
            if (_windowRt == null) return;
            float maxScaleW = (Screen.width - 16f) / WinWidth;
            float maxScaleH = (Screen.height - 32f) / WinHeight;
            float effScale = Mathf.Clamp(_uiScale, 0.75f, Mathf.Min(1.20f, Mathf.Min(maxScaleW, maxScaleH)));
            _windowRt.localScale = new Vector3(effScale, effScale, 1f);

            if (!_savedWindowPos.HasValue)
            {
                float cx = Mathf.Round((Screen.width - WinWidth * effScale) * 0.5f);
                float cy = Mathf.Round((Screen.height - WinHeight * effScale) * 0.5f);
                _savedWindowPos = new Vector2(cx, -cy);
            }

            _windowRt.anchoredPosition = _savedWindowPos.Value;
            ClampWindowPosition();
        }

        private void DragWindowBy(Vector2 screenDelta)
        {
            _windowRt.anchoredPosition += screenDelta;
            ClampWindowPosition();
            _savedWindowPos = _windowRt.anchoredPosition;
        }

        private void SetDragVisual(bool dragging)
        {
            if (_windowBg != null)
            {
                _windowBg.BorderColor = dragging ? SmartBlocksTheme.Accent : SmartBlocksTheme.LineStrong;
                _windowBg.SetVerticesDirty();
            }
        }

        private void ClampWindowPosition()
        {
            float sc = _windowRt.localScale.x;
            float maxX = Mathf.Max(0f, Screen.width - WinWidth * sc);
            float maxY = Mathf.Max(0f, Screen.height - WinHeight * sc);
            float x = Mathf.Clamp(_windowRt.anchoredPosition.x, 0f, maxX);
            float topY = Mathf.Clamp(-_windowRt.anchoredPosition.y, 0f, maxY);
            _windowRt.anchoredPosition = new Vector2(Mathf.Round(x), -Mathf.Round(topY));
            _savedWindowPos = _windowRt.anchoredPosition;
        }

        private bool IsTypingInOurInputField()
        {
            if (EventSystem.current == null || _canvasGo == null) return false;
            GameObject sel = EventSystem.current.currentSelectedGameObject;
            if (sel == null || !sel.transform.IsChildOf(_canvasGo.transform)) return false;
            var inp = sel.GetComponent<TMP_InputField>();
            return inp != null && inp.isFocused;
        }

        private void UpdateInputLocks(bool typing)
        {
            bool mouseInside = _windowGo != null && _windowGo.activeInHierarchy &&
                               RectTransformUtility.RectangleContainsScreenPoint(_windowRt, Input.mousePosition, null);

            if (mouseInside)
            {
                _deferredHoverUnlockFrames = 0;
                if (!_hoverLockActive)
                {
                    // Never lock ControlTypes.CAMERACONTROLS outside the VAB/SPH editor:
                    // PlanetariumCamera.LateUpdate() skips pivot.rotation updates when CAMERACONTROLS
                    // is locked (without ControlTypes.All), causing Map View to spin with vessel orientation.
                    ControlTypes mask = HighLogic.LoadedSceneIsEditor
                        ? (ControlTypes.EDITOR_LOCK | ControlTypes.EDITOR_ICON_HOVER | ControlTypes.CAMERACONTROLS)
                        : ControlTypes.MAP_UI;
                    InputLockManager.SetControlLock(mask, HoverLockId);
                    _hoverLockActive = true;
                }
            }
            else if (_hoverLockActive && _deferredHoverUnlockFrames <= 0)
            {
                if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1))
                    ReleaseHoverLockNow();
            }

            if (typing && !_typingLockActive)
            {
                InputLockManager.SetControlLock(
                    ControlTypes.ALL_SHIP_CONTROLS |
                    ControlTypes.STAGING |
                    ControlTypes.GROUPS_ALL |
                    ControlTypes.THROTTLE |
                    ControlTypes.TIMEWARP |
                    ControlTypes.EDITOR_SOFT_LOCK,
                    TypingLockId);
                _typingLockActive = true;
            }
            else if (!typing && _typingLockActive)
            {
                ReleaseTypingLock();
            }
        }

        private void TickDeferredHoverUnlock()
        {
            if (!_hoverLockActive || _isOpen) return;
            if (Input.GetMouseButton(0) || Input.GetMouseButton(1))
            {
                _deferredHoverUnlockFrames = 3;
                return;
            }
            if (_deferredHoverUnlockFrames > 0)
            {
                _deferredHoverUnlockFrames--;
                return;
            }
            ReleaseHoverLockNow();
        }

        private void ReleaseHoverLockNow()
        {
            if (_hoverLockActive)
            {
                InputLockManager.RemoveControlLock(HoverLockId);
                _hoverLockActive = false;
            }
            _deferredHoverUnlockFrames = 0;
        }

        private void ReleaseTypingLock()
        {
            if (_typingLockActive)
            {
                InputLockManager.RemoveControlLock(TypingLockId);
                _typingLockActive = false;
            }
        }

        private sealed class HeaderDragProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public SmartBlocksUI Owner;
            private Vector2 _lastPos;
            private bool _dragging;

            public void OnBeginDrag(PointerEventData eventData)
            {
                GameObject hit = eventData.pointerCurrentRaycast.gameObject;
                if (hit != null && hit != gameObject && hit.GetComponentInParent<Button>() != null)
                {
                    _dragging = false;
                    return;
                }
                _dragging = true;
                _lastPos = eventData.position;
                Owner.SetDragVisual(true);
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (!_dragging) return;
                Vector2 delta = eventData.position - _lastPos;
                _lastPos = eventData.position;
                Owner.DragWindowBy(delta);
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                if (!_dragging) return;
                _dragging = false;
                Owner.SetDragVisual(false);
            }
        }
    }
}
