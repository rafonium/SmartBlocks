using System;
using System.Collections.Generic;
using System.Globalization;
using SmartBlocks.Model;
using UnityEngine;

namespace SmartBlocks.UI
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class SmartBlocksUI_Flight : SmartBlocksUI { }

    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public sealed class SmartBlocksUI_Editor : SmartBlocksUI { }

    /// <summary>
    /// Calm, clutter-free Matte Tactile 3-zone (IF / DELAY / THEN) visual editor.
    /// - Zero overhead (enabled = false) when closed and all locks are released.
    /// - Stepped matte planes, single 1 px seams, concentric radii (4/6/10 px), recessed wells, and raised micro-bevels.
    /// - Audited against no-ui-bullshit, matte-tactile-ui, and no-ai-design-slop: zero side stripes, zero clipped inline shadows,
    ///   one dominant primary CTA, unified active-state language, explicit text paired with every status color, and 2-click safe Delete.
    /// </summary>
    public class SmartBlocksUI : MonoBehaviour
    {
        private static SmartBlocksUI _instance;

        private const int WindowId = 847291;
        private const string HoverLockId = "SmartBlocks_HoverLock";
        private const string TypingLockId = "SmartBlocks_TypingLock";
        private const string InputControlPrefix = "SB_INPUT_";

        private const float DefaultWindowWidth = 820f;
        private const float DefaultWindowHeight = 532f;
        private const float SidebarWidth = 210f;
        private const float ControlHeight = 24f;

        private const string LabelMasterArmed = "<color=#4ADE80>●</color>  Armed";
        private const string LabelMasterPaused = "<color=#FBBF24>○</color>  Paused";

        private enum PopupKind
        {
            None,
            AddCondition,
            AddAction,
            Templates,
            Settings,
            OptionGrid,
            PickResource,
            PickPartList,
            PickPartAction,
            PickProgramForCond,
            PickProgramForAct
        }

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

        private static readonly string[] ProximitySourceOptions =
        {
            "Target Vessel",
            "Ch 1", "Ch 2", "Ch 3", "Ch 4", "Ch 5",
            "Ch 6", "Ch 7", "Ch 8", "Ch 9", "Ch 10",
            "Ch 11", "Ch 12", "Ch 13", "Ch 14", "Ch 15",
            "Ch 16", "Ch 17", "Ch 18", "Ch 19", "Ch 20"
        };

        private ModuleSmartBlocks _activeModule;
        private int _selectedProgramId = -1;
        private bool _isOpen;

        private Rect _windowRect = new Rect(160f, 110f, DefaultWindowWidth, DefaultWindowHeight);
        private Vector2 _sidebarScroll;
        private Vector2 _editorScroll;
        private Vector2 _popupScroll;

        private bool _hoverLockActive;
        private int _deferredHoverUnlockFrames;
        private bool _typingLockActive;

        // 2-click inline Delete safeguard (prevents accidental single-click program loss with zero modal clutter)
        private int _confirmDeleteProgId = -1;
        private float _confirmDeleteUntil;

        private readonly SmartBlocksPartPicker _partPicker = new SmartBlocksPartPicker();
        private readonly List<string> _cachedResources = new List<string>(16);
        private readonly List<Part> _cachedStageParts = new List<Part>(32);
        private readonly List<Part> _resolveCheckScratch = new List<Part>(4);
        private readonly List<PartActionOption> _cachedPartActions = new List<PartActionOption>(16);
        private readonly GUIContent _tooltipScratch = new GUIContent();

        // Single active inline disclosure state
        private PopupKind _popupKind = PopupKind.None;
        private string _popupOwnerKey;
        private string _popupTitle;
        private string[] _popupOptions;
        private int _popupSelectedIndex;
        private int _popupColumns = 3;
        private Action<int> _popupOnSelectIndex;
        private ConditionBlock _popupCond;
        private ActionBlock _popupAct;
        private PartTargetRef _popupPartTarget;
        private PartFilterKind _popupPartFilter;

        // Compact viewport-floating Pick Mode bar
        private Rect _bannerRect = new Rect(0f, 52f, 540f, 40f);

        private void Awake()
        {
            _instance = this;
            enabled = false;
        }

        private void OnDestroy()
        {
            CloseInternal(immediateUnlock: true);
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

        private void OpenInternal(ModuleSmartBlocks module)
        {
            _partPicker.CancelPick(immediateUnlock: true);
            _activeModule = module;
            _isOpen = true;
            _confirmDeleteProgId = -1;
            ClosePopup();

            if (_activeModule.Programs.Count > 0)
            {
                if (_activeModule.FindProgramById(_selectedProgramId) == null)
                    _selectedProgramId = _activeModule.Programs[0].Id;
            }
            else
            {
                _selectedProgramId = -1;
            }

            ClampWindowToScreen();
            enabled = true;
        }

        private void CloseInternal(bool immediateUnlock = false)
        {
            _isOpen = false;
            _activeModule = null;
            _confirmDeleteProgId = -1;
            ClosePopup();
            _partPicker.CancelPick(immediateUnlock);
            _partPicker.ClearAllHighlights();
            ReleaseTypingLock();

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

        private void ClosePopup()
        {
            _popupKind = PopupKind.None;
            _popupOwnerKey = null;
            _popupOptions = null;
            _popupOnSelectIndex = null;
            _popupCond = null;
            _popupAct = null;
            _popupPartTarget = null;
        }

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

            if (_confirmDeleteProgId != -1 && Time.unscaledTime > _confirmDeleteUntil)
                _confirmDeleteProgId = -1;

            if (_partPicker.IsPicking)
            {
                _bannerRect.x = (Screen.width - _bannerRect.width) * 0.5f;
                _partPicker.UpdatePicking(_bannerRect);
            }
        }

        private void OnGUI()
        {
            if (!_isOpen) return;
            if (_activeModule == null || _activeModule.part == null)
            {
                CloseInternal(immediateUnlock: true);
                return;
            }

            SmartBlocksSkin.EnsureInitialized();
            GUISkin prevSkin = GUI.skin;
            GUI.skin = SmartBlocksSkin.Skin;

            if (_partPicker.IsPicking)
            {
                ReleaseHoverLockNow();
                ReleaseTypingLock();
                DrawPickBannerOverlay();
                GUI.skin = prevSkin;
                return;
            }

            _partPicker.BeginUiFrame();

            _windowRect = GUI.Window(WindowId, _windowRect, DrawMainWindow, GUIContent.none, SmartBlocksSkin.WindowStyle);
            ClampWindowToScreen();

            if (Event.current.type == EventType.Repaint)
                _partPicker.EndUiFrame();

            GUI.skin = prevSkin;
            UpdateInputLocks();
        }

        // =========================================================================
        // 3D PART PICKER FLOATING BAR & CURSOR TOOLTIP
        // =========================================================================

        private void DrawPickBannerOverlay()
        {
            _bannerRect.x = (Screen.width - _bannerRect.width) * 0.5f;
            _bannerRect.y = 52f;

            GUI.Box(_bannerRect, GUIContent.none, SmartBlocksSkin.PickBannerStyle);
            GUILayout.BeginArea(_bannerRect);
            GUILayout.BeginHorizontal();
            GUILayout.Space(12f);

            Color oldCol = GUI.contentColor;
            GUI.contentColor = SmartBlocksSkin.ColFocus;
            GUILayout.Label("●", SmartBlocksSkin.LabelBold, GUILayout.Width(12f), GUILayout.Height(40f));
            GUI.contentColor = oldCol;

            string filterText = _partPicker.ActiveFilter == PartFilterKind.IsSRB ? "SRB booster"
                : (_partPicker.ActiveFilter == PartFilterKind.HasResources ? "fuel tank or battery"
                : (_partPicker.ActiveFilter == PartFilterKind.HasActions ? "part with actions"
                : (_partPicker.ActiveFilter == PartFilterKind.HasResourcesOrCrossfeed ? "tank or crossfeed part" : "part")));

            GUILayout.Label("Click a " + filterText, SmartBlocksSkin.LabelBold, GUILayout.Height(40f));
            GUILayout.Space(10f);
            GUILayout.Label("Right-drag to orbit · Esc to cancel", SmartBlocksSkin.LabelCaption, GUILayout.Height(40f));
            GUILayout.FlexibleSpace();

            GUILayout.BeginVertical();
            GUILayout.Space(8f);
            if (GUILayout.Button("Cancel", SmartBlocksSkin.BtnRaised, GUILayout.Width(64f), GUILayout.Height(ControlHeight)))
            {
                _partPicker.CancelPick(immediateUnlock: false);
            }
            GUILayout.EndVertical();

            GUILayout.Space(10f);
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            string tip = _partPicker.HoverTooltip;
            if (!string.IsNullOrEmpty(tip))
            {
                Vector2 m = Event.current.mousePosition;
                GUIStyle tipStyle = _partPicker.HoverIsValid ? SmartBlocksSkin.CursorTooltipValid : SmartBlocksSkin.CursorTooltipInvalid;
                _tooltipScratch.text = tip;
                Vector2 sz = tipStyle.CalcSize(_tooltipScratch);
                Rect r = new Rect(m.x + 18f, m.y + 14f, sz.x + 4f, sz.y + 2f);
                if (r.xMax > Screen.width - 10f) r.x = m.x - r.width - 14f;
                if (r.yMax > Screen.height - 10f) r.y = m.y - r.height - 10f;
                GUI.Box(r, _tooltipScratch, tipStyle);
            }
        }

        // =========================================================================
        // MAIN SHELL: Top Bar (Shell) + Left Sidebar (Shell) + Right Stage (Backdrop)
        // =========================================================================

        private void DrawMainWindow(int id)
        {
            GUILayout.BeginVertical(GUILayout.ExpandHeight(true));

            // Top Shell Bar (38 px, single 1 px bottom seam)
            GUILayout.BeginHorizontal(SmartBlocksSkin.TopBarStyle, GUILayout.Height(38f));
            string partTitle = PartTargetRef.BuildPartDisplayName(_activeModule.part);
            GUILayout.Label("SmartBlocks", SmartBlocksSkin.LabelTitle, GUILayout.Height(ControlHeight));
            GUILayout.Space(8f);
            DrawVerticalHairline(14f);
            GUILayout.Space(8f);
            GUILayout.Label(partTitle, SmartBlocksSkin.LabelMuted, GUILayout.Height(ControlHeight));
            GUILayout.FlexibleSpace();

            GUIStyle armStyle = _activeModule.MasterArmed ? SmartBlocksSkin.BtnStatusArmed : SmartBlocksSkin.BtnStatusPaused;
            if (GUILayout.Button(_activeModule.MasterArmed ? LabelMasterArmed : LabelMasterPaused, armStyle, GUILayout.Width(84f), GUILayout.Height(ControlHeight)))
            {
                _activeModule.MasterArmed = !_activeModule.MasterArmed;
                _activeModule.NotifyProgramsChanged();
            }

            GUILayout.Space(6f);
            if (GUILayout.Button("×", SmartBlocksSkin.BtnGhostIconDanger, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
            {
                CloseInternal(immediateUnlock: false);
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return;
            }
            GUILayout.EndHorizontal();

            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width - 134f, 38f));

            // Main Split Body
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawSidePanel();
            DrawProgrammingArea();
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        // =========================================================================
        // LEFT SIDEBAR (Shell Layer 1, single 1 px right seam)
        // =========================================================================

        private void DrawSidePanel()
        {
            GUILayout.BeginVertical(SmartBlocksSkin.SidebarShellStyle, GUILayout.Width(SidebarWidth), GUILayout.ExpandHeight(true));

            // Single dominant primary CTA in the window
            if (GUILayout.Button("+ New Program", SmartBlocksSkin.BtnPrimary, GUILayout.Height(28f)))
            {
                BlockProgram created = _activeModule.CreateNewProgram();
                _selectedProgramId = created.Id;
                _confirmDeleteProgId = -1;
                ClosePopup();
            }

            GUILayout.Space(10f);

            _sidebarScroll = GUILayout.BeginScrollView(_sidebarScroll, GUILayout.ExpandHeight(true));
            double ut = HighLogic.LoadedSceneIsFlight ? Planetarium.GetUniversalTime() : 0.0;
            bool inFlight = HighLogic.LoadedSceneIsFlight;

            for (int i = 0; i < _activeModule.Programs.Count; i++)
            {
                DrawSidebarProgramRow(_activeModule.Programs[i], ut, inFlight);
            }

            if (_activeModule.Programs.Count == 0)
            {
                GUILayout.Space(12f);
                GUILayout.Label("No programs yet.", SmartBlocksSkin.LabelMuted);
            }

            GUILayout.EndScrollView();

            if (_popupKind == PopupKind.Templates)
                DrawTemplatePicker();
            else if (_popupKind == PopupKind.Settings)
                DrawSettingsPopover();

            GUILayout.Space(6f);
            DrawHairline(SmartBlocksSkin.HairlineTex);
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal();
            GUIStyle tmplStyle = _popupKind == PopupKind.Templates ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnGhost;
            GUIStyle optStyle = _popupKind == PopupKind.Settings ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnGhost;
            if (GUILayout.Button("Templates", tmplStyle, GUILayout.Height(26f)))
                ToggleSimplePopup(PopupKind.Templates);
            GUILayout.Space(4f);
            if (GUILayout.Button("Options", optStyle, GUILayout.Width(68f), GUILayout.Height(26f)))
                ToggleSimplePopup(PopupKind.Settings);
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        private void DrawSidebarProgramRow(BlockProgram prog, double ut, bool inFlight)
        {
            bool selected = prog.Id == _selectedProgramId;
            Rect rowRect = GUILayoutUtility.GetRect(0f, 30f, GUILayout.ExpandWidth(true));
            GUILayout.Space(2f);

            bool hovered = rowRect.Contains(Event.current.mousePosition);
            GUIStyle bgStyle = selected
                ? SmartBlocksSkin.ProgramRowSelected
                : (hovered ? SmartBlocksSkin.ProgramRowHover : SmartBlocksSkin.ProgramRowNormal);
            GUI.Box(rowRect, GUIContent.none, bgStyle);

            // 24x24 fine-pointer hit target hosting optically centered 16x16 tactile checkbox
            Rect chkHitRect = new Rect(rowRect.x + 3f, rowRect.y + 3f, 24f, 24f);
            Rect chkVisualRect = new Rect(rowRect.x + 7f, rowRect.y + 7f, 16f, 16f);
            if (GUI.Button(chkHitRect, GUIContent.none, GUIStyle.none))
            {
                prog.SetEnabled(!prog.Enabled);
                _activeModule.NotifyProgramsChanged();
            }
            if (Event.current.type == EventType.Repaint)
            {
                bool chkHover = chkHitRect.Contains(Event.current.mousePosition);
                GUIStyle chkStyle = prog.Enabled ? SmartBlocksSkin.CheckBoxOn : SmartBlocksSkin.CheckBoxOff;
                chkStyle.Draw(chkVisualRect, prog.Enabled ? "✓" : string.Empty, chkHover, false, false, false);
            }

            // Status indicator dot (always paired with literal state text when non-default so color is never the sole cue)
            bool hasWarn = HasProgramConfigWarning(prog);
            Rect dotRect = new Rect(rowRect.x + 28f, rowRect.y + 6f, 11f, 18f);
            Color oldCol = GUI.contentColor;
            GUI.contentColor = hasWarn ? SmartBlocksSkin.ColWarning : GetProgramStatusColor(prog);
            GUI.Label(dotRect, hasWarn ? "!" : "●", SmartBlocksSkin.LabelBold);
            GUI.contentColor = oldCol;

            string metaText = null;
            Color metaColor = SmartBlocksSkin.ColTextMuted;
            if (!prog.Enabled)
            {
                metaText = "Off";
                metaColor = SmartBlocksSkin.ColTextDisabled;
            }
            else if (hasWarn)
            {
                metaText = "Fix";
                metaColor = SmartBlocksSkin.ColWarning;
            }
            else if (inFlight)
            {
                if (prog.State == ProgramState.Delaying)
                {
                    double rem = Math.Max(0.0, prog.DelayEndUT - ut);
                    metaText = rem.ToString("0.0", CultureInfo.InvariantCulture) + "s";
                    metaColor = SmartBlocksSkin.ColWarning;
                }
                else if (prog.State == ProgramState.WaitingUnpack)
                {
                    metaText = "Unpack";
                    metaColor = SmartBlocksSkin.ColWarning;
                }
                else if (prog.State == ProgramState.Done)
                {
                    metaText = "Done";
                    metaColor = SmartBlocksSkin.ColSuccess;
                }
                else if (prog.State == ProgramState.WaitingReset)
                {
                    metaText = "Reset";
                    metaColor = SmartBlocksSkin.ColTextMuted;
                }
            }

            float metaWidth = metaText != null ? 44f : 0f;
            Rect nameRect = new Rect(rowRect.x + 40f, rowRect.y + 3f, Mathf.Max(20f, rowRect.width - 46f - metaWidth), 24f);
            string displayName = string.IsNullOrEmpty(prog.Name) ? ("Program " + prog.Id) : prog.Name;

            GUI.contentColor = prog.Enabled ? Color.white : SmartBlocksSkin.ColTextDisabled;
            GUI.Label(nameRect, displayName, selected ? SmartBlocksSkin.LabelRowNameSelected : SmartBlocksSkin.LabelRowName);
            GUI.contentColor = oldCol;

            if (metaText != null)
            {
                Rect metaRect = new Rect(rowRect.xMax - metaWidth - 4f, rowRect.y + 3f, metaWidth, 24f);
                GUI.contentColor = metaColor;
                GUI.Label(metaRect, metaText, SmartBlocksSkin.LabelRowMeta);
                GUI.contentColor = oldCol;
            }

            // Full-row click selection (excludes checkbox hit area)
            Rect selectHitRect = new Rect(rowRect.x + 28f, rowRect.y, rowRect.width - 28f, rowRect.height);
            if (GUI.Button(selectHitRect, GUIContent.none, GUIStyle.none))
            {
                if (_selectedProgramId != prog.Id)
                {
                    _selectedProgramId = prog.Id;
                    _confirmDeleteProgId = -1;
                }
                ClosePopup();
            }
        }

        private void ToggleSimplePopup(PopupKind kind)
        {
            _confirmDeleteProgId = -1;
            if (_popupKind == kind) ClosePopup();
            else
            {
                ClosePopup();
                _popupKind = kind;
            }
        }

        private void DrawTemplatePicker()
        {
            GUILayout.BeginVertical(SmartBlocksSkin.SidebarDrawerBox);
            DrawPopoverHeader("Templates");
            GUILayout.Space(4f);
            if (GUILayout.Button("Auto-Stage Empty", SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(ControlHeight))) AddPreset("autostage");
            if (GUILayout.Button("Auto Fairing (Space)", SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(ControlHeight))) AddPreset("fairing");
            if (GUILayout.Button("Descent Chute 2km", SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(ControlHeight))) AddPreset("chute");
            if (GUILayout.Button("Low EC Trigger", SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(ControlHeight))) AddPreset("ec_low");
            if (GUILayout.Button("Booster Recovery", SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(ControlHeight))) AddPreset("booster");
            GUILayout.EndVertical();
        }

        private void DrawSettingsPopover()
        {
            GUILayout.BeginVertical(SmartBlocksSkin.SidebarDrawerBox);
            DrawPopoverHeader("Options");
            GUILayout.Space(6f);

            bool reqEc = TactileCheckbox(_activeModule.RequireElectricCharge, "Require electric charge");
            if (reqEc != _activeModule.RequireElectricCharge)
            {
                _activeModule.RequireElectricCharge = reqEc;
                _activeModule.NotifyProgramsChanged();
            }

            BlockProgram sel = _activeModule.FindProgramById(_selectedProgramId);
            if (sel != null)
            {
                GUILayout.Space(4f);
                bool stopWarp = TactileCheckbox(sel.AutoStopWarp, "Stop warp on trigger");
                if (stopWarp != sel.AutoStopWarp) sel.AutoStopWarp = stopWarp;
            }

            GUILayout.Space(8f);
            if (GUILayout.Button("Reset all programs", SmartBlocksSkin.BtnRaised, GUILayout.Height(ControlHeight)))
            {
                _activeModule.ResetAllPrograms();
                ClosePopup();
            }
            GUILayout.EndVertical();
        }

        private void AddPreset(string key)
        {
            BlockProgram created = _activeModule.CreateNewProgram(key);
            if (string.Equals(key, "autostage", StringComparison.Ordinal) && created.Conditions.Count > 0)
            {
                created.Conditions[0].ResourceName = SmartBlocksPartPicker.PickBestResourceForCraft(_activeModule);
                created.Conditions[0].InvalidateResourceCache();
                _activeModule.NotifyProgramsChanged();
            }
            _selectedProgramId = created.Id;
            _confirmDeleteProgId = -1;
            ClosePopup();
        }

        // =========================================================================
        // RIGHT WORKSPACE: Calm Backdrop stage with 3 clean zones (IF / DELAY / THEN)
        // =========================================================================

        private void DrawProgrammingArea()
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            BlockProgram prog = _activeModule.FindProgramById(_selectedProgramId);
            if (prog == null)
            {
                GUILayout.FlexibleSpace();
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUILayout.Label("No program selected.", SmartBlocksSkin.LabelMuted);
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.FlexibleSpace();
                GUILayout.EndVertical();
                return;
            }

            // Program Toolbar (compact 40 px band + 1 px bottom seam)
            GUILayout.BeginHorizontal(SmartBlocksSkin.WorkspaceToolbarStyle, GUILayout.Height(40f));

            GUI.SetNextControlName(InputControlPrefix + "ProgName");
            string newName = GUILayout.TextField(prog.Name ?? string.Empty, 36, SmartBlocksSkin.TextFieldStyle, GUILayout.Width(200f), GUILayout.Height(ControlHeight));
            if (newName != prog.Name) prog.Name = newName;

            GUILayout.Space(8f);

            int newMode = SegmentedControl((int)prog.ExecutionMode, "Once", "Repeat", 48f, 56f);
            if (newMode != (int)prog.ExecutionMode)
            {
                prog.ExecutionMode = (ProgramExecutionMode)newMode;
                _activeModule.NotifyProgramsChanged();
            }

            GUILayout.FlexibleSpace();

            if (prog.State != ProgramState.Armed && prog.Enabled)
            {
                if (GUILayout.Button("Re-Arm", SmartBlocksSkin.BtnRaised, GUILayout.Width(62f), GUILayout.Height(ControlHeight)))
                {
                    prog.ResetRuntime();
                    _confirmDeleteProgId = -1;
                    _activeModule.NotifyProgramsChanged();
                }
                GUILayout.Space(4f);
            }

            if (GUILayout.Button("Copy", SmartBlocksSkin.BtnGhost, GUILayout.Width(48f), GUILayout.Height(ControlHeight)))
            {
                BlockProgram dup = _activeModule.DuplicateProgram(prog);
                if (dup != null) _selectedProgramId = dup.Id;
                _confirmDeleteProgId = -1;
                ClosePopup();
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return;
            }

            GUILayout.Space(2f);

            // Safe 2-click inline Delete confirmation (constant 64 px width -> zero layout jitter)
            bool confirmingDelete = _confirmDeleteProgId == prog.Id;
            GUIStyle delStyle = confirmingDelete ? SmartBlocksSkin.BtnDangerConfirm : SmartBlocksSkin.BtnGhostDanger;
            if (GUILayout.Button(confirmingDelete ? "Confirm" : "Delete", delStyle, GUILayout.Width(64f), GUILayout.Height(ControlHeight)))
            {
                if (confirmingDelete)
                {
                    _activeModule.DeleteProgram(prog);
                    _selectedProgramId = _activeModule.Programs.Count > 0 ? _activeModule.Programs[0].Id : -1;
                    _confirmDeleteProgId = -1;
                    ClosePopup();
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    return;
                }
                _confirmDeleteProgId = prog.Id;
                _confirmDeleteUntil = Time.unscaledTime + 3.5f;
            }

            GUILayout.EndHorizontal();

            // Main scrollable 3-zone work stage
            _editorScroll = GUILayout.BeginScrollView(_editorScroll, GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal();
            GUILayout.Space(14f);
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Space(12f);

            DrawIfZone(prog);

            GUILayout.Space(12f);
            DrawHairline(SmartBlocksSkin.HairlineTex);
            GUILayout.Space(12f);

            DrawDelayZone(prog);

            GUILayout.Space(12f);
            DrawHairline(SmartBlocksSkin.HairlineTex);
            GUILayout.Space(12f);

            DrawThenZone(prog);

            GUILayout.Space(14f);
            GUILayout.EndVertical();
            GUILayout.Space(10f);
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();

            GUILayout.EndVertical();
        }

        // =========================================================================
        // ZONE 1: IF
        // =========================================================================

        private void DrawIfZone(BlockProgram prog)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));
            DrawZoneDot(SmartBlocksSkin.DotIfTex, 9f);
            GUILayout.Label("IF", SmartBlocksSkin.LabelSection, GUILayout.Height(ControlHeight));

            if (prog.Conditions.Count > 1)
            {
                GUILayout.Space(8f);
                int mm = SegmentedControl((int)prog.MatchMode, "ALL", "ANY", 38f, 38f);
                if (mm != (int)prog.MatchMode) prog.MatchMode = (ConditionMatchMode)mm;
            }

            GUILayout.FlexibleSpace();
            GUIStyle addStyle = _popupKind == PopupKind.AddCondition ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised;
            if (GUILayout.Button("+ Add", addStyle, GUILayout.Width(60f), GUILayout.Height(ControlHeight)))
                ToggleSimplePopup(PopupKind.AddCondition);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            if (_popupKind == PopupKind.AddCondition)
                DrawAddConditionPalette(prog);

            if (prog.Conditions.Count == 0)
            {
                GUILayout.BeginHorizontal(SmartBlocksSkin.SectionEmptyStyle);
                GUILayout.Label("No conditions", SmartBlocksSkin.LabelMuted);
                GUILayout.EndHorizontal();
            }
            else
            {
                for (int i = 0; i < prog.Conditions.Count; i++)
                {
                    if (!DrawConditionCard(prog, prog.Conditions[i], i))
                        break;
                }
            }
        }

        private void DrawAddConditionPalette(BlockProgram prog)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.InlineTrayBox);
            DrawPopoverHeader("Add Condition");
            GUILayout.Space(6f);
            DrawConditionGroupGrid(prog, "Common", CommonConditions);
            GUILayout.Space(8f);
            DrawConditionGroupGrid(prog, "More", AdvancedConditions);
            GUILayout.EndVertical();
            GUILayout.Space(6f);
        }

        private void DrawConditionGroupGrid(BlockProgram prog, string heading, ConditionType[] items)
        {
            GUILayout.Label(heading, SmartBlocksSkin.LabelCaption);
            GUILayout.Space(3f);
            bool closed = false;
            for (int r = 0; r < items.Length && !closed; r += 3)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < 3 && (r + c) < items.Length; c++)
                {
                    ConditionType t = items[r + c];
                    if (GUILayout.Button(BlockLabels.ConditionNames[(int)t], SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(25f)))
                    {
                        ConditionBlock created = ConditionBlock.CreateDefault(t);
                        if (created.Type == ConditionType.Resource)
                        {
                            created.ResourceName = SmartBlocksPartPicker.PickBestResourceForCraft(_activeModule);
                            created.InvalidateResourceCache();
                        }
                        prog.Conditions.Add(created);
                        _activeModule.NotifyProgramsChanged();
                        ClosePopup();
                        closed = true;
                        break;
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(2f);
            }
        }

        private bool DrawConditionCard(BlockProgram prog, ConditionBlock c, int index)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.BlockCard);
            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));

            if (HighLogic.LoadedSceneIsFlight)
            {
                Color old = GUI.contentColor;
                GUI.contentColor = c.LastResult ? SmartBlocksSkin.ColCondTrue : SmartBlocksSkin.ColCondFalse;
                GUILayout.Label("●", SmartBlocksSkin.LabelBold, GUILayout.Width(13f), GUILayout.Height(ControlHeight));
                GUI.contentColor = old;
            }

            GUILayout.Label(BlockLabels.ConditionNames[(int)c.Type], SmartBlocksSkin.LabelBold, GUILayout.Width(84f), GUILayout.Height(ControlHeight));

            DrawConditionControls(prog, c, index);

            GUILayout.FlexibleSpace();

            if (HighLogic.LoadedSceneIsFlight)
            {
                string liveText = FormatConditionLiveValue(c);
                Color oldLive = GUI.contentColor;
                GUI.contentColor = !c.LastSampleValid && c.Type == ConditionType.Resource
                    ? SmartBlocksSkin.ColDanger
                    : (c.LastResult ? SmartBlocksSkin.ColSuccess : SmartBlocksSkin.ColTextMuted);
                GUILayout.Label(liveText, SmartBlocksSkin.LabelTelemetry, GUILayout.Height(ControlHeight));
                GUI.contentColor = oldLive;
                GUILayout.Space(6f);
            }

            if (prog.Conditions.Count > 1)
            {
                if (index > 0 && GUILayout.Button("↑", SmartBlocksSkin.BtnGhostIcon, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
                {
                    Swap(prog.Conditions, index, index - 1);
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    return false;
                }
                if (index < prog.Conditions.Count - 1 && GUILayout.Button("↓", SmartBlocksSkin.BtnGhostIcon, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
                {
                    Swap(prog.Conditions, index, index + 1);
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    return false;
                }
            }

            if (GUILayout.Button("×", SmartBlocksSkin.BtnGhostIconDanger, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
            {
                prog.Conditions.RemoveAt(index);
                _activeModule.NotifyProgramsChanged();
                ClosePopup();
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return false;
            }

            GUILayout.EndHorizontal();

            if (ConditionNeedsPartRow(c))
            {
                DrawPartTargetRow(
                    c.TargetPart,
                    GetPartFilterForCondition(c),
                    c,
                    null,
                    pickedPart => SyncConditionResourceToPart(c, pickedPart));

                if (c.Type == ConditionType.Resource && c.TargetPart.HasTarget)
                    DrawResourceMismatchWarningIfNeeded(c);
            }

            if (_popupCond == c)
            {
                if (_popupKind == PopupKind.OptionGrid)
                    DrawOptionGridPopup();
                else if (_popupKind == PopupKind.PickResource)
                    DrawResourcePickerPopup(c);
                else if (_popupKind == PopupKind.PickPartList)
                    DrawPartListPopup(c.TargetPart, _popupPartFilter, c, null);
                else if (_popupKind == PopupKind.PickProgramForCond)
                    DrawProgramPickerPopup(prog, id => { c.IntParam = id; _activeModule.NotifyProgramsChanged(); });
            }

            GUILayout.EndVertical();
            return true;
        }

        private void DrawConditionControls(BlockProgram prog, ConditionBlock c, int idx)
        {
            switch (c.Type)
            {
                case ConditionType.Altitude:
                    c.SubMode = SegmentedControl(c.SubMode, "AGL", "ASL", 36f, 36f);
                    DropdownButton("c_cmp_" + idx, BlockLabels.CompareShort[(int)c.Compare], 66f,
                        "Trigger When", BlockLabels.CompareNames, (int)c.Compare, 2, c, null,
                        sel => c.Compare = (CompareOp)sel);
                    DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 68f);
                    c.UnitIndex = SegmentedControl(c.UnitIndex, "m", "km", 28f, 32f);
                    break;

                case ConditionType.Speed:
                    DropdownButton("c_spd_" + idx, BlockLabels.SpeedModes[c.SubMode], 78f,
                        "Speed Type", BlockLabels.SpeedModes, c.SubMode, 2, c, null,
                        sel => c.SubMode = sel);
                    DropdownButton("c_cmp_" + idx, BlockLabels.CompareShort[(int)c.Compare], 64f,
                        "Trigger When", BlockLabels.CompareNames, (int)c.Compare, 2, c, null,
                        sel => c.Compare = (CompareOp)sel);
                    DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 64f);
                    c.UnitIndex = SegmentedControl(c.UnitIndex, "m/s", "km/s", 36f, 40f);
                    break;

                case ConditionType.Orbit:
                {
                    DropdownButton("c_orb_" + idx, BlockLabels.OrbitMetrics[c.SubMode], 86f,
                        "Orbit Parameter", BlockLabels.OrbitMetrics, c.SubMode, 2, c, null,
                        sel => { if (c.SubMode != sel) { c.SubMode = sel; c.UnitIndex = 0; } });
                    DropdownButton("c_cmp_" + idx, BlockLabels.CompareShort[(int)c.Compare], 64f,
                        "Trigger When", BlockLabels.CompareNames, (int)c.Compare, 2, c, null,
                        sel => c.Compare = (CompareOp)sel);
                    DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 64f);
                    bool isTime = (OrbitMetric)c.SubMode == OrbitMetric.TimeToApoapsis || (OrbitMetric)c.SubMode == OrbitMetric.TimeToPeriapsis;
                    c.UnitIndex = isTime
                        ? SegmentedControl(c.UnitIndex, "sec", "min", 34f, 36f)
                        : SegmentedControl(c.UnitIndex, "m", "km", 28f, 32f);
                    break;
                }

                case ConditionType.Resource:
                {
                    string resLbl = SmartBlocksPartPicker.GetResourceShortLabel(c.ResourceName);
                    bool mismatch = IsSpecificPartResourceMismatch(c);
                    bool resOpen = _popupKind == PopupKind.PickResource && _popupCond == c;
                    GUIStyle resStyle = mismatch
                        ? SmartBlocksSkin.BtnRaisedError
                        : (resOpen ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised);

                    if (GUILayout.Button((mismatch ? "! " : "") + resLbl + " ▾", resStyle, GUILayout.Width(88f), GUILayout.Height(ControlHeight)))
                    {
                        if (resOpen) ClosePopup();
                        else
                        {
                            ClosePopup();
                            _popupKind = PopupKind.PickResource;
                            _popupCond = c;
                            SmartBlocksPartPicker.CollectCraftResourceNames(
                                _activeModule,
                                (ResourceScope)c.SubMode == ResourceScope.SpecificPart ? c.TargetPart : null,
                                _cachedResources);
                        }
                    }

                    int scopeIdx = Mathf.Clamp(c.SubMode, 0, BlockLabels.ResourceScopesShort.Length - 1);
                    DropdownButton("c_rscope_" + idx, BlockLabels.ResourceScopesShort[scopeIdx], 68f,
                        "Check Scope", BlockLabels.ResourceScopes, c.SubMode, 3, c, null,
                        sel =>
                        {
                            c.SubMode = sel;
                            if ((ResourceScope)sel == ResourceScope.SpecificPart && c.TargetPart.HasTarget)
                            {
                                SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, c.TargetPart, _resolveCheckScratch);
                                if (_resolveCheckScratch.Count > 0)
                                    SyncConditionResourceToPart(c, _resolveCheckScratch[0]);
                            }
                        });

                    int trigIdx = Mathf.Clamp(c.SubMode2, 0, BlockLabels.ResourceTriggersShort.Length - 1);
                    DropdownButton("c_rtrig_" + idx, BlockLabels.ResourceTriggersShort[trigIdx], 74f,
                        "Condition", BlockLabels.ResourceTriggers, c.SubMode2, 2, c, null,
                        sel => c.SubMode2 = sel);

                    if ((ResourceTrigger)c.SubMode2 != ResourceTrigger.Empty)
                    {
                        DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 46f);
                        GUILayout.Label("%", SmartBlocksSkin.LabelMuted, GUILayout.Width(14f), GUILayout.Height(ControlHeight));
                    }
                    break;
                }

                case ConditionType.SRBMonitor:
                    c.SubMode2 = SegmentedControl(c.SubMode2, "Stage", "Part", 46f, 42f);
                    DropdownButton("c_srb_" + idx, BlockLabels.SrbModes[c.SubMode], 124f,
                        "SRB Condition", BlockLabels.SrbModes, c.SubMode, 1, c, null,
                        sel => c.SubMode = sel);
                    if ((SrbMode)c.SubMode == SrbMode.ThrustBelowPercent)
                    {
                        DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 46f);
                        GUILayout.Label("%", SmartBlocksSkin.LabelMuted, GUILayout.Width(14f), GUILayout.Height(ControlHeight));
                    }
                    break;

                case ConditionType.Atmosphere:
                    DropdownButton("c_atm_" + idx, BlockLabels.AtmoModes[c.SubMode], 124f,
                        "Atmosphere Condition", BlockLabels.AtmoModes, c.SubMode, 2, c, null,
                        sel => c.SubMode = sel);
                    if ((AtmoMode)c.SubMode == AtmoMode.DynPressureAbove || (AtmoMode)c.SubMode == AtmoMode.DynPressureBelow)
                    {
                        DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 64f);
                        GUILayout.Label("kPa", SmartBlocksSkin.LabelMuted, GUILayout.Width(26f), GUILayout.Height(ControlHeight));
                    }
                    break;

                case ConditionType.FlightEvent:
                {
                    DropdownButton("c_fe_" + idx, BlockLabels.FlightEventNames[c.SubMode], 128f,
                        "Flight Event", BlockLabels.FlightEventNames, c.SubMode, 2, c, null,
                        sel => c.SubMode = sel);
                    FlightEventKind fk = (FlightEventKind)c.SubMode;
                    if (fk == FlightEventKind.OnStageNumberReached)
                    {
                        c.IntParam = StepIntControl("Stg ", c.IntParam, 0, 99, 52f);
                    }
                    else if (fk == FlightEventKind.OnActionGroupTriggered)
                    {
                        c.IntParam = StepIntControl("AG ", Mathf.Clamp(c.IntParam, 1, 10), 1, 10, 48f);
                    }
                    else if (fk == FlightEventKind.OnMissionTimeReached)
                    {
                        DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 64f);
                        c.UnitIndex = SegmentedControl(c.UnitIndex, "sec", "min", 34f, 36f);
                    }
                    break;
                }

                case ConditionType.VesselSituation:
                    DropdownButton("c_sit_" + idx, BlockLabels.SituationNames[c.SubMode], 132f,
                        "Vessel Situation", BlockLabels.SituationNames, c.SubMode, 2, c, null,
                        sel => c.SubMode = sel);
                    break;

                case ConditionType.CommNet:
                    DropdownButton("c_comm_" + idx, BlockLabels.CommNetNames[c.SubMode], 138f,
                        "CommNet Status", BlockLabels.CommNetNames, c.SubMode, 2, c, null,
                        sel => c.SubMode = sel);
                    break;

                case ConditionType.Proximity:
                {
                    int curOpt = (ProximitySource)c.SubMode == ProximitySource.TargetVessel
                        ? 0
                        : Mathf.Clamp(c.IntParam, 1, 20);
                    string srcLbl = curOpt == 0 ? "Target" : ProximitySourceOptions[curOpt];
                    DropdownButton("c_psrc_" + idx, srcLbl, 84f,
                        "Proximity Source", ProximitySourceOptions, curOpt, 5, c, null,
                        sel =>
                        {
                            if (sel == 0)
                            {
                                c.SubMode = (int)ProximitySource.TargetVessel;
                            }
                            else
                            {
                                c.SubMode = (int)ProximitySource.RadioChannel;
                                c.IntParam = sel;
                            }
                            _activeModule.NotifyProgramsChanged();
                        });

                    DropdownButton("c_pcmp_" + idx, BlockLabels.ProxCompareShort[(int)c.Compare], 80f,
                        "Proximity Trigger", BlockLabels.ProxCompareShort, (int)c.Compare, 3, c, null,
                        sel => c.Compare = (CompareOp)sel);
                    DrawDoubleField("C_" + idx, ref c.UiTextBuffer, ref c.Threshold, 56f);
                    c.UnitIndex = SegmentedControl(c.UnitIndex, "m", "km", 28f, 32f);
                    break;
                }

                case ConditionType.RadioSignal:
                {
                    int oldCh = c.IntParam;
                    c.IntParam = StepIntControl("Ch ", Mathf.Clamp(c.IntParam, 1, 20), 1, 20, 50f);
                    if (c.IntParam != oldCh)
                        _activeModule.NotifyProgramsChanged();
                    GUILayout.Space(4f);
                    GUILayout.Label("signal received", SmartBlocksSkin.LabelMuted, GUILayout.Height(ControlHeight));
                    break;
                }

                case ConditionType.ProgramFinished:
                {
                    BlockProgram target = _activeModule.FindProgramById(c.IntParam);
                    string pLbl = target != null ? (target.Name + " ▾") : "Select Program ▾";
                    bool open = _popupKind == PopupKind.PickProgramForCond && _popupCond == c;
                    if (GUILayout.Button(pLbl, open ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised, GUILayout.Width(178f), GUILayout.Height(ControlHeight)))
                    {
                        if (open) ClosePopup();
                        else
                        {
                            ClosePopup();
                            _popupKind = PopupKind.PickProgramForCond;
                            _popupCond = c;
                        }
                    }
                    break;
                }
            }
        }

        // =========================================================================
        // ZONE 2: DELAY (Single calm matte card)
        // =========================================================================

        private void DrawDelayZone(BlockProgram prog)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(20f));
            DrawZoneDot(SmartBlocksSkin.DotDelayTex, 7f);
            GUILayout.Label("DELAY", SmartBlocksSkin.LabelSection, GUILayout.Height(20f));
            GUILayout.FlexibleSpace();
            if (prog.State == ProgramState.Delaying && HighLogic.LoadedSceneIsFlight)
            {
                double rem = Math.Max(0.0, prog.DelayEndUT - Planetarium.GetUniversalTime());
                Color oldCol = GUI.contentColor;
                GUI.contentColor = SmartBlocksSkin.ColWarning;
                GUILayout.Label(rem.ToString("0.0", CultureInfo.InvariantCulture) + "s remaining", SmartBlocksSkin.LabelTelemetry, GUILayout.Height(20f));
                GUI.contentColor = oldCol;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            GUILayout.BeginVertical(SmartBlocksSkin.BlockCard);
            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));

            GUILayout.Label("Wait", SmartBlocksSkin.LabelMuted, GUILayout.Width(34f), GUILayout.Height(ControlHeight));
            DrawDoubleField("DELAY_" + prog.Id, ref prog.UiDelayBuffer, ref prog.DelayValue, 68f);
            if (prog.DelayValue < 0.0)
            {
                prog.DelayValue = 0.0;
                prog.UiDelayBuffer = "0";
            }

            prog.DelayUnit = (TimeUnit)SegmentedControl((int)prog.DelayUnit, "sec", "min", 36f, 38f);

            GUILayout.Space(10f);
            if (prog.DelayValue <= 0.0)
            {
                GUILayout.Label("Immediate", SmartBlocksSkin.LabelCaption, GUILayout.Height(ControlHeight));
            }
            else
            {
                bool cancel = TactileCheckbox(prog.CancelDelayIfFalse, "Cancel if IF turns false");
                if (cancel != prog.CancelDelayIfFalse) prog.CancelDelayIfFalse = cancel;
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (prog.State == ProgramState.Delaying && HighLogic.LoadedSceneIsFlight)
            {
                double total = Math.Max(0.001, prog.DelayEndUT - prog.DelayStartUT);
                float frac = Mathf.Clamp01((float)((Planetarium.GetUniversalTime() - prog.DelayStartUT) / total));
                GUILayout.Space(6f);
                Rect barBg = GUILayoutUtility.GetRect(100f, 5f, GUILayout.ExpandWidth(true));
                GUI.DrawTexture(barBg, SmartBlocksSkin.ProgressTrackTex);
                GUI.DrawTexture(new Rect(barBg.x, barBg.y, barBg.width * frac, barBg.height), SmartBlocksSkin.ProgressFillTex);
            }

            GUILayout.EndVertical();
        }

        // =========================================================================
        // ZONE 3: THEN
        // =========================================================================

        private void DrawThenZone(BlockProgram prog)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));
            DrawZoneDot(SmartBlocksSkin.DotThenTex, 9f);
            GUILayout.Label("THEN", SmartBlocksSkin.LabelSection, GUILayout.Height(ControlHeight));
            GUILayout.FlexibleSpace();
            GUIStyle addStyle = _popupKind == PopupKind.AddAction ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised;
            if (GUILayout.Button("+ Add", addStyle, GUILayout.Width(60f), GUILayout.Height(ControlHeight)))
                ToggleSimplePopup(PopupKind.AddAction);
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            if (_popupKind == PopupKind.AddAction)
                DrawAddActionPalette(prog);

            if (prog.Actions.Count == 0)
            {
                GUILayout.BeginHorizontal(SmartBlocksSkin.SectionEmptyStyle);
                GUILayout.Label("No actions", SmartBlocksSkin.LabelMuted);
                GUILayout.EndHorizontal();
            }
            else
            {
                for (int i = 0; i < prog.Actions.Count; i++)
                {
                    if (!DrawActionCard(prog, prog.Actions[i], i))
                        break;
                }
            }
        }

        private void DrawAddActionPalette(BlockProgram prog)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.InlineTrayBox);
            DrawPopoverHeader("Add Action");
            GUILayout.Space(6f);
            DrawActionGroupGrid(prog, "Common", CommonActions);
            GUILayout.Space(8f);
            DrawActionGroupGrid(prog, "More", AdvancedActions);
            GUILayout.EndVertical();
            GUILayout.Space(6f);
        }

        private void DrawActionGroupGrid(BlockProgram prog, string heading, ActionType[] items)
        {
            GUILayout.Label(heading, SmartBlocksSkin.LabelCaption);
            GUILayout.Space(3f);
            bool closed = false;
            for (int r = 0; r < items.Length && !closed; r += 3)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < 3 && (r + c) < items.Length; c++)
                {
                    ActionType t = items[r + c];
                    if (GUILayout.Button(BlockLabels.ActionNames[(int)t], SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(25f)))
                    {
                        prog.Actions.Add(ActionBlock.CreateDefault(t));
                        _activeModule.NotifyProgramsChanged();
                        ClosePopup();
                        closed = true;
                        break;
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(2f);
            }
        }

        private bool DrawActionCard(BlockProgram prog, ActionBlock a, int index)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.BlockCard);
            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));

            GUILayout.Label(BlockLabels.ActionNames[(int)a.Type], SmartBlocksSkin.LabelBold, GUILayout.Width(96f), GUILayout.Height(ControlHeight));

            DrawActionControls(prog, a, index);

            GUILayout.FlexibleSpace();

            if (prog.Actions.Count > 1)
            {
                if (index > 0 && GUILayout.Button("↑", SmartBlocksSkin.BtnGhostIcon, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
                {
                    Swap(prog.Actions, index, index - 1);
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    return false;
                }
                if (index < prog.Actions.Count - 1 && GUILayout.Button("↓", SmartBlocksSkin.BtnGhostIcon, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
                {
                    Swap(prog.Actions, index, index + 1);
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    return false;
                }
            }

            if (GUILayout.Button("×", SmartBlocksSkin.BtnGhostIconDanger, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
            {
                prog.Actions.RemoveAt(index);
                _activeModule.NotifyProgramsChanged();
                ClosePopup();
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                return false;
            }

            GUILayout.EndHorizontal();

            if (a.Type == ActionType.PartFuelFlow)
            {
                DrawPartTargetRow(a.TargetPart, PartFilterKind.HasResourcesOrCrossfeed, null, a, null);
            }
            else if (a.Type == ActionType.PartAction)
            {
                DrawPartTargetRow(a.TargetPart, PartFilterKind.HasActions, null, a, pickedPart => AutoSelectFirstPartAction(a, pickedPart));
            }

            if (_popupAct == a)
            {
                if (_popupKind == PopupKind.OptionGrid)
                    DrawOptionGridPopup();
                else if (_popupKind == PopupKind.PickPartList)
                    DrawPartListPopup(a.TargetPart, _popupPartFilter, null, a);
                else if (_popupKind == PopupKind.PickPartAction)
                    DrawPartActionPickerPopup(a);
                else if (_popupKind == PopupKind.PickProgramForAct)
                    DrawProgramPickerPopup(prog, id => { a.IntParam = id; _activeModule.NotifyProgramsChanged(); });
            }

            GUILayout.EndVertical();
            return true;
        }

        private void DrawActionControls(BlockProgram prog, ActionBlock a, int idx)
        {
            switch (a.Type)
            {
                case ActionType.Stage:
                    GUILayout.Label("Fire next stage", SmartBlocksSkin.LabelMuted, GUILayout.Height(ControlHeight));
                    break;

                case ActionType.ActionGroup:
                    DropdownButton("a_ag_" + idx, BlockLabels.ActionGroupNames[Mathf.Clamp(a.IntParam, 0, BlockLabels.ActionGroupNames.Length - 1)], 78f,
                        "Select Action Group", BlockLabels.ActionGroupNames, a.IntParam, 4, null, a,
                        sel => a.IntParam = sel);
                    DropdownButton("a_agop_" + idx, BlockLabels.ActionGroupOps[Mathf.Clamp(a.SubMode, 0, BlockLabels.ActionGroupOps.Length - 1)], 88f,
                        "Action Mode", BlockLabels.ActionGroupOps, a.SubMode, 3, null, a,
                        sel => a.SubMode = sel);
                    break;

                case ActionType.Throttle:
                {
                    DrawFloatField("A_" + idx, ref a.UiFloatBuffer, ref a.FloatParam, 54f, 0f, 100f);
                    GUILayout.Label("%", SmartBlocksSkin.LabelMuted, GUILayout.Width(14f), GUILayout.Height(ControlHeight));
                    GUILayout.Space(4f);

                    int presetSel = Mathf.Approximately(a.FloatParam, 0f) ? 0
                        : (Mathf.Approximately(a.FloatParam, 50f) ? 1
                        : (Mathf.Approximately(a.FloatParam, 100f) ? 2 : -1));

                    GUILayout.BeginHorizontal(SmartBlocksSkin.SegmentedTrack, GUILayout.Height(ControlHeight));
                    if (GUILayout.Button("0%", presetSel == 0 ? SmartBlocksSkin.SegmentOn : SmartBlocksSkin.SegmentOff, GUILayout.Width(32f), GUILayout.Height(20f)))
                    {
                        a.FloatParam = 0f;
                        a.SyncUiFloatBuffer();
                    }
                    if (GUILayout.Button("50%", presetSel == 1 ? SmartBlocksSkin.SegmentOn : SmartBlocksSkin.SegmentOff, GUILayout.Width(36f), GUILayout.Height(20f)))
                    {
                        a.FloatParam = 50f;
                        a.SyncUiFloatBuffer();
                    }
                    if (GUILayout.Button("100%", presetSel == 2 ? SmartBlocksSkin.SegmentOn : SmartBlocksSkin.SegmentOff, GUILayout.Width(42f), GUILayout.Height(20f)))
                    {
                        a.FloatParam = 100f;
                        a.SyncUiFloatBuffer();
                    }
                    GUILayout.EndHorizontal();
                    break;
                }

                case ActionType.SASMode:
                    DropdownButton("a_sas_" + idx, BlockLabels.SasModeNames[Mathf.Clamp(a.IntParam, 0, BlockLabels.SasModeNames.Length - 1)], 120f,
                        "Select SAS Mode", BlockLabels.SasModeNames, a.IntParam, 3, null, a,
                        sel => a.IntParam = sel);
                    break;

                case ActionType.PartFuelFlow:
                    DropdownButton("a_flow_" + idx, BlockLabels.FuelFlowOps[Mathf.Clamp(a.IntParam, 0, BlockLabels.FuelFlowOps.Length - 1)], 136f,
                        "Fuel Flow Action", BlockLabels.FuelFlowOps, a.IntParam, 2, null, a,
                        sel => a.IntParam = sel);
                    break;

                case ActionType.SendRadio:
                {
                    a.IntParam = StepIntControl("Ch ", Mathf.Clamp(a.IntParam, 1, 20), 1, 20, 48f);
                    DropdownButton("a_rad_" + idx, BlockLabels.RadioCommandNames[Mathf.Clamp(a.SubMode, 0, BlockLabels.RadioCommandNames.Length - 1)], 114f,
                        "Radio Command", BlockLabels.RadioCommandNames, a.SubMode, 2, null, a,
                        sel => a.SubMode = sel);
                    RadioCommandMode rMode = (RadioCommandMode)a.SubMode;
                    if (rMode == RadioCommandMode.RemoteActionGroup)
                    {
                        int agIdx = Mathf.Clamp(Mathf.RoundToInt(a.FloatParam), 0, BlockLabels.ActionGroupNames.Length - 1);
                        DropdownButton("a_rag_" + idx, BlockLabels.ActionGroupNames[agIdx], 72f,
                            "Remote Action Group", BlockLabels.ActionGroupNames, agIdx, 4, null, a,
                            sel => a.FloatParam = sel);
                    }
                    else if (rMode == RadioCommandMode.RemoteThrottle)
                    {
                        DrawFloatField("A_" + idx, ref a.UiFloatBuffer, ref a.FloatParam, 46f, 0f, 100f);
                        GUILayout.Label("%", SmartBlocksSkin.LabelMuted, GUILayout.Width(14f), GUILayout.Height(ControlHeight));
                    }
                    break;
                }

                case ActionType.StopTimeWarp:
                    GUILayout.Label("Drop warp to 1x", SmartBlocksSkin.LabelMuted, GUILayout.Height(ControlHeight));
                    break;

                case ActionType.ControlProgram:
                {
                    DropdownButton("a_cpop_" + idx, BlockLabels.ControlProgramOps[Mathf.Clamp(a.SubMode, 0, BlockLabels.ControlProgramOps.Length - 1)], 76f,
                        "Action", BlockLabels.ControlProgramOps, a.SubMode, 3, null, a,
                        sel => a.SubMode = sel);
                    BlockProgram target = _activeModule.FindProgramById(a.IntParam);
                    string pLbl = target != null ? (target.Name + " ▾") : "Select Program ▾";
                    bool open = _popupKind == PopupKind.PickProgramForAct && _popupAct == a;
                    if (GUILayout.Button(pLbl, open ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised, GUILayout.Width(158f), GUILayout.Height(ControlHeight)))
                    {
                        if (open) ClosePopup();
                        else
                        {
                            ClosePopup();
                            _popupKind = PopupKind.PickProgramForAct;
                            _popupAct = a;
                        }
                    }
                    break;
                }

                case ActionType.Alert:
                    DropdownButton("a_al_" + idx, BlockLabels.AlertModes[Mathf.Clamp(a.SubMode, 0, BlockLabels.AlertModes.Length - 1)], 94f,
                        "Alert Type", BlockLabels.AlertModes, a.SubMode, 3, null, a,
                        sel => a.SubMode = sel);
                    if ((AlertMode)a.SubMode != AlertMode.BeepOnly)
                    {
                        GUI.SetNextControlName(InputControlPrefix + "Msg_" + idx);
                        a.TextParam = GUILayout.TextField(a.TextParam ?? string.Empty, 80, SmartBlocksSkin.TextFieldStyle, GUILayout.Width(190f), GUILayout.Height(ControlHeight));
                    }
                    break;

                case ActionType.PartAction:
                {
                    string actLbl = !string.IsNullOrEmpty(a.ActionGuiName)
                        ? a.ActionGuiName
                        : (a.TargetPart.HasTarget ? "Choose Action" : "Pick Part First");
                    if (actLbl.Length > 22) actLbl = actLbl.Substring(0, 20) + "..";
                    bool actOpen = _popupKind == PopupKind.PickPartAction && _popupAct == a;
                    if (GUILayout.Button(actLbl + " ▾", actOpen ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised, GUILayout.Width(174f), GUILayout.Height(ControlHeight)))
                    {
                        if (actOpen)
                        {
                            ClosePopup();
                        }
                        else if (a.TargetPart.HasTarget)
                        {
                            ClosePopup();
                            _popupKind = PopupKind.PickPartAction;
                            _popupAct = a;
                            SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, a.TargetPart, _resolveCheckScratch);
                            if (_resolveCheckScratch.Count > 0)
                                SmartBlocksPartPicker.CollectPartActions(_resolveCheckScratch[0], _cachedPartActions);
                            else
                                _cachedPartActions.Clear();
                        }
                        else
                        {
                            ClosePopup();
                            _partPicker.BeginPick(_activeModule, a.TargetPart, PartFilterKind.HasActions, pickedPart => AutoSelectFirstPartAction(a, pickedPart));
                        }
                    }

                    DropdownButton("a_pam_" + idx, BlockLabels.PartActionModes[Mathf.Clamp(a.SubMode, 0, BlockLabels.PartActionModes.Length - 1)], 84f,
                        "Invoke Mode", BlockLabels.PartActionModes, a.SubMode, 3, null, a,
                        sel => a.SubMode = sel);
                    break;
                }
            }
        }

        // =========================================================================
        // 3D PART POINTER SUB-ROW + STAGE LIST + 2-WAY HOVER HIGHLIGHT
        // =========================================================================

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

        private void TogglePartListPopup(PartTargetRef target, PartFilterKind filter, ConditionBlock condOwner, ActionBlock actOwner)
        {
            bool listOpen = _popupKind == PopupKind.PickPartList && _popupPartTarget == target;
            if (listOpen)
            {
                ClosePopup();
                return;
            }
            ClosePopup();
            _popupKind = PopupKind.PickPartList;
            _popupPartTarget = target;
            _popupPartFilter = filter;
            _popupCond = condOwner;
            _popupAct = actOwner;
            RebuildStagePartList(filter);
        }

        private void DrawPartTargetRow(
            PartTargetRef target,
            PartFilterKind filter,
            ConditionBlock condOwner,
            ActionBlock actOwner,
            Action<Part> onPicked)
        {
            GUILayout.Space(7f);
            DrawHairline(SmartBlocksSkin.HairlineSubtleTex);
            GUILayout.Space(6f);

            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));

            if (GUILayout.Button("Pick Part", SmartBlocksSkin.BtnRaised, GUILayout.Width(74f), GUILayout.Height(ControlHeight)))
            {
                ClosePopup();
                _partPicker.BeginPick(_activeModule, target, filter, onPicked);
            }

            bool listOpen = _popupKind == PopupKind.PickPartList && _popupPartTarget == target;
            if (GUILayout.Button("List ▾", listOpen ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised, GUILayout.Width(54f), GUILayout.Height(ControlHeight)))
            {
                TogglePartListPopup(target, filter, condOwner, actOwner);
            }

            GUILayout.Space(4f);

            if (target.HasTarget)
            {
                SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, target, _resolveCheckScratch);
                bool alive = _resolveCheckScratch.Count > 0;
                string label = string.IsNullOrEmpty(target.CachedLabel) ? ("Part #" + target.PrimaryPartId) : target.CachedLabel;
                if (target.CachedStage >= 0) label += "  ·  Stg " + target.CachedStage;
                if (!alive) label += HighLogic.LoadedSceneIsFlight ? "  [Detached]" : "  [Missing]";

                // Interactive chip: hover highlights 3D part on craft, click opens stage part list to change target
                if (GUILayout.Button(label, alive ? SmartBlocksSkin.PartChipNormal : SmartBlocksSkin.PartChipMissing, GUILayout.Height(ControlHeight)))
                {
                    TogglePartListPopup(target, filter, condOwner, actOwner);
                }

                if (Event.current.type == EventType.Repaint && alive)
                {
                    Rect chipRect = GUILayoutUtility.GetLastRect();
                    if (chipRect.Contains(Event.current.mousePosition))
                        _partPicker.HighlightFromUi(_activeModule, target);
                }

                if (target.SymmetryPartIds.Count > 1)
                {
                    GUILayout.Space(4f);
                    int symVal = SegmentedControl(target.IncludeSymmetry ? 1 : 0, "1", target.SymmetryPartIds.Count + "x", 24f, 30f);
                    bool nextSym = symVal == 1;
                    if (nextSym != target.IncludeSymmetry)
                    {
                        target.IncludeSymmetry = nextSym;
                        target.InvalidateCache();
                        _activeModule.NotifyProgramsChanged();
                    }
                }
            }
            else
            {
                Color oldCol = GUI.contentColor;
                GUI.contentColor = SmartBlocksSkin.ColWarning;
                GUILayout.Label("! No part selected", SmartBlocksSkin.LabelRegular, GUILayout.Height(ControlHeight));
                GUI.contentColor = oldCol;
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // =========================================================================
        // INLINE DISCLOSURE TRAYS (Consistent Ghost / Soft-Selection Interaction)
        // =========================================================================

        private void DropdownButton(
            string key,
            string currentLabel,
            float width,
            string title,
            string[] options,
            int selectedIndex,
            int columns,
            ConditionBlock condOwner,
            ActionBlock actOwner,
            Action<int> onSelect)
        {
            bool open = _popupKind == PopupKind.OptionGrid && _popupOwnerKey == key;
            if (GUILayout.Button(currentLabel + " ▾", open ? SmartBlocksSkin.BtnRaisedOpen : SmartBlocksSkin.BtnRaised, GUILayout.Width(width), GUILayout.Height(ControlHeight)))
            {
                if (open)
                {
                    ClosePopup();
                }
                else
                {
                    ClosePopup();
                    _popupKind = PopupKind.OptionGrid;
                    _popupOwnerKey = key;
                    _popupTitle = title;
                    _popupOptions = options;
                    _popupSelectedIndex = selectedIndex;
                    _popupColumns = Mathf.Max(1, columns);
                    _popupCond = condOwner;
                    _popupAct = actOwner;
                    _popupOnSelectIndex = onSelect;
                }
            }
        }

        private void DrawPopoverHeader(string title, string rightHint = null)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));
            GUILayout.Label(title, SmartBlocksSkin.LabelBold, GUILayout.Height(ControlHeight));
            GUILayout.FlexibleSpace();
            if (!string.IsNullOrEmpty(rightHint))
            {
                GUILayout.Label(rightHint, SmartBlocksSkin.LabelCaption, GUILayout.Height(ControlHeight));
                GUILayout.Space(6f);
            }
            if (GUILayout.Button("×", SmartBlocksSkin.BtnGhostIcon, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
                ClosePopup();
            GUILayout.EndHorizontal();
        }

        private void DrawOptionGridPopup()
        {
            if (_popupOptions == null) return;
            GUILayout.BeginVertical(SmartBlocksSkin.InlineTrayBox);
            DrawPopoverHeader(_popupTitle ?? "Choose");
            GUILayout.Space(4f);

            int count = _popupOptions.Length;
            int cols = _popupColumns;
            bool closed = false;
            for (int r = 0; r < count && !closed; r += cols)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < cols && (r + c) < count; c++)
                {
                    int idx = r + c;
                    GUIStyle st = (idx == _popupSelectedIndex) ? SmartBlocksSkin.BtnGhostSelected : SmartBlocksSkin.BtnGhostLeft;
                    if (GUILayout.Button(_popupOptions[idx], st, GUILayout.Height(25f)))
                    {
                        Action<int> cb = _popupOnSelectIndex;
                        ClosePopup();
                        cb?.Invoke(idx);
                        _activeModule.NotifyProgramsChanged();
                        closed = true;
                        break;
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(2f);
            }
            GUILayout.EndVertical();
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

        private void AutoSelectFirstPartAction(ActionBlock a, Part pickedPart)
        {
            if (a == null || pickedPart == null) return;
            SmartBlocksPartPicker.CollectPartActions(pickedPart, _cachedPartActions);
            if (_cachedPartActions.Count > 0)
            {
                PartActionOption first = _cachedPartActions[0];
                a.ActionModuleName = first.ModuleName;
                a.IntParam = first.ModuleOrdinal;
                a.ActionName = first.ActionName;
                a.ActionGuiName = first.DisplayLabel;
            }
            else
            {
                a.ActionModuleName = string.Empty;
                a.IntParam = 0;
                a.ActionName = string.Empty;
                a.ActionGuiName = string.Empty;
            }
            _activeModule?.NotifyProgramsChanged();
        }

        private void DrawPartActionPickerPopup(ActionBlock a)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.InlineTrayBox);
            DrawPopoverHeader("Select Part Action");
            GUILayout.Space(4f);

            if (_cachedPartActions.Count == 0)
            {
                GUILayout.Label("No active actions found on this part.", SmartBlocksSkin.LabelMuted);
            }
            else
            {
                int count = _cachedPartActions.Count;
                bool closed = false;
                for (int r = 0; r < count && !closed; r += 2)
                {
                    GUILayout.BeginHorizontal();
                    for (int c = 0; c < 2 && (r + c) < count; c++)
                    {
                        PartActionOption opt = _cachedPartActions[r + c];
                        bool isCur = string.Equals(a.ActionName, opt.ActionName, StringComparison.Ordinal) &&
                                     string.Equals(a.ActionModuleName, opt.ModuleName, StringComparison.Ordinal) &&
                                     a.IntParam == opt.ModuleOrdinal;
                        if (GUILayout.Button(opt.DisplayLabel, isCur ? SmartBlocksSkin.BtnGhostSelected : SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(25f)))
                        {
                            a.ActionModuleName = opt.ModuleName;
                            a.IntParam = opt.ModuleOrdinal;
                            a.ActionName = opt.ActionName;
                            a.ActionGuiName = opt.DisplayLabel;
                            _activeModule.NotifyProgramsChanged();
                            ClosePopup();
                            closed = true;
                            break;
                        }
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(2f);
                }
            }

            GUILayout.EndVertical();
        }

        private void DrawPartListPopup(PartTargetRef target, PartFilterKind filter, ConditionBlock condOwner, ActionBlock actOwner)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.InlineTrayBox);
            DrawPopoverHeader("Select Part", "Hover to preview");
            GUILayout.Space(4f);

            _popupScroll = GUILayout.BeginScrollView(_popupScroll, GUILayout.Height(136f));
            int lastStage = int.MinValue;
            for (int i = 0; i < _cachedStageParts.Count; i++)
            {
                Part p = _cachedStageParts[i];
                if (p == null) continue;

                if (p.inverseStage != lastStage)
                {
                    if (lastStage != int.MinValue) GUILayout.Space(4f);
                    lastStage = p.inverseStage;
                    GUILayout.Label(lastStage >= 0 ? ("Stage " + lastStage) : "Unstaged", SmartBlocksSkin.LabelCaption);
                }

                string itemText = PartTargetRef.BuildPartDisplayName(p);
                string bestRes = SmartBlocksPartPicker.PickBestResourceForPart(p);
                if (!string.IsNullOrEmpty(bestRes))
                    itemText += "  ·  " + SmartBlocksPartPicker.GetResourceShortLabel(bestRes);
                if (p.symmetryCounterparts != null && p.symmetryCounterparts.Count > 0)
                    itemText += "  (" + (p.symmetryCounterparts.Count + 1) + "x)";

                bool isCur = target != null && target.HasTarget && target.PrimaryPartId == p.persistentId;
                if (GUILayout.Button(itemText, isCur ? SmartBlocksSkin.BtnGhostSelected : SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(ControlHeight)))
                {
                    bool hasSym = p.symmetryCounterparts != null && p.symmetryCounterparts.Count > 0;
                    target.SetFromPart(p, hasSym);
                    if (condOwner != null && condOwner.Type == ConditionType.Resource)
                        SyncConditionResourceToPart(condOwner, p);
                    if (actOwner != null && actOwner.Type == ActionType.PartAction)
                        AutoSelectFirstPartAction(actOwner, p);
                    _activeModule.NotifyProgramsChanged();
                    ClosePopup();
                    break;
                }

                if (Event.current.type == EventType.Repaint)
                {
                    Rect r = GUILayoutUtility.GetLastRect();
                    if (r.Contains(Event.current.mousePosition))
                        _partPicker.HighlightSinglePartFromUi(p);
                }
            }

            if (_cachedStageParts.Count == 0)
                GUILayout.Label("No matching parts found on this craft.", SmartBlocksSkin.LabelMuted);

            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawResourcePickerPopup(ConditionBlock c)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.InlineTrayBox);
            DrawPopoverHeader("Select Resource");
            GUILayout.Space(4f);

            int count = _cachedResources.Count;
            bool closed = false;
            for (int i = 0; i < count && !closed; i += 2)
            {
                GUILayout.BeginHorizontal();
                for (int j = 0; j < 2 && (i + j) < count; j++)
                {
                    string rn = _cachedResources[i + j];
                    GUIStyle st = string.Equals(rn, c.ResourceName, StringComparison.Ordinal)
                        ? SmartBlocksSkin.BtnGhostSelected
                        : SmartBlocksSkin.BtnGhostLeft;
                    if (GUILayout.Button(SmartBlocksPartPicker.GetResourceDropdownLabel(rn), st, GUILayout.Height(25f)))
                    {
                        c.ResourceName = rn;
                        c.InvalidateResourceCache();
                        _activeModule.NotifyProgramsChanged();
                        ClosePopup();
                        closed = true;
                        break;
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(2f);
            }
            GUILayout.EndVertical();
        }

        private void DrawProgramPickerPopup(BlockProgram currentProg, Action<int> onChoose)
        {
            GUILayout.BeginVertical(SmartBlocksSkin.InlineTrayBox);
            DrawPopoverHeader("Select Program");
            GUILayout.Space(4f);

            int shown = 0;
            for (int i = 0; i < _activeModule.Programs.Count; i++)
            {
                BlockProgram other = _activeModule.Programs[i];
                if (other == currentProg) continue;
                shown++;
                if (GUILayout.Button(other.Name, SmartBlocksSkin.BtnGhostLeft, GUILayout.Height(25f)))
                {
                    onChoose(other.Id);
                    ClosePopup();
                    break;
                }
            }
            if (shown == 0)
                GUILayout.Label("Create another program first.", SmartBlocksSkin.LabelMuted);
            GUILayout.EndVertical();
        }

        // =========================================================================
        // MATTE TACTILE PRIMITIVES (Hairlines, Zone Dots, Segmented, Stepper, Checkbox)
        // =========================================================================

        private static void DrawHairline(Texture2D tex)
        {
            Rect r = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint && tex != null)
                GUI.DrawTexture(r, tex);
        }

        private static void DrawVerticalHairline(float height)
        {
            Rect r = GUILayoutUtility.GetRect(1f, ControlHeight, GUILayout.Width(1f), GUILayout.Height(ControlHeight));
            if (Event.current.type == EventType.Repaint && SmartBlocksSkin.HairlineTex != null)
            {
                float topOffset = (ControlHeight - height) * 0.5f;
                GUI.DrawTexture(new Rect(r.x, r.y + topOffset, 1f, height), SmartBlocksSkin.HairlineTex);
            }
        }

        private static void DrawZoneDot(Texture2D dotTex, float yOffset)
        {
            Rect r = GUILayoutUtility.GetRect(6f, 6f, GUILayout.Width(6f), GUILayout.Height(6f));
            r.y += yOffset;
            if (Event.current.type == EventType.Repaint && dotTex != null)
                GUI.DrawTexture(r, dotTex);
            GUILayout.Space(6f);
        }

        private static int SegmentedControl(int current, string opt0, string opt1, float w0, float w1)
        {
            int val = current == 0 ? 0 : 1;
            GUILayout.BeginHorizontal(SmartBlocksSkin.SegmentedTrack, GUILayout.Height(ControlHeight));
            if (GUILayout.Button(opt0, val == 0 ? SmartBlocksSkin.SegmentOn : SmartBlocksSkin.SegmentOff, GUILayout.Width(w0), GUILayout.Height(20f)))
                val = 0;
            if (GUILayout.Button(opt1, val == 1 ? SmartBlocksSkin.SegmentOn : SmartBlocksSkin.SegmentOff, GUILayout.Width(w1), GUILayout.Height(20f)))
                val = 1;
            GUILayout.EndHorizontal();
            return val;
        }

        private static int StepIntControl(string prefix, int value, int min, int max, float valueWidth)
        {
            if (GUILayout.Button("-", SmartBlocksSkin.BtnRaised, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
                value = Mathf.Max(min, value - 1);
            GUILayout.Box(prefix + value, SmartBlocksSkin.StepperValueBox, GUILayout.Width(valueWidth), GUILayout.Height(ControlHeight));
            if (GUILayout.Button("+", SmartBlocksSkin.BtnRaised, GUILayout.Width(ControlHeight), GUILayout.Height(ControlHeight)))
                value = Mathf.Min(max, value + 1);
            return value;
        }

        private static bool TactileCheckbox(bool value, string label)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(ControlHeight));
            bool clicked = GUILayout.Button(value ? "✓" : string.Empty, value ? SmartBlocksSkin.CheckBoxOn : SmartBlocksSkin.CheckBoxOff, GUILayout.Width(16f), GUILayout.Height(16f));
            if (GUILayout.Button(label, SmartBlocksSkin.CheckboxLabelStyle, GUILayout.Height(ControlHeight)))
                clicked = true;
            GUILayout.EndHorizontal();
            return clicked ? !value : value;
        }

        private static void DrawDoubleField(string idSuffix, ref string buffer, ref double value, float width)
        {
            if (buffer == null)
                buffer = value.ToString("0.###", CultureInfo.InvariantCulture);

            GUI.SetNextControlName(InputControlPrefix + idSuffix);
            string next = GUILayout.TextField(buffer, 16, SmartBlocksSkin.NumberFieldStyle, GUILayout.Width(width), GUILayout.Height(ControlHeight));
            if (next != buffer)
            {
                buffer = next;
                string normalized = next.Replace(',', '.');
                if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                    !double.IsNaN(parsed) && !double.IsInfinity(parsed))
                {
                    value = parsed;
                }
            }
        }

        private static void DrawFloatField(string idSuffix, ref string buffer, ref float value, float width, float min, float max)
        {
            if (buffer == null)
                buffer = value.ToString("0.#", CultureInfo.InvariantCulture);

            GUI.SetNextControlName(InputControlPrefix + idSuffix);
            string next = GUILayout.TextField(buffer, 12, SmartBlocksSkin.NumberFieldStyle, GUILayout.Width(width), GUILayout.Height(ControlHeight));
            if (next != buffer)
            {
                buffer = next;
                string normalized = next.Replace(',', '.');
                if (float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                    !float.IsNaN(parsed) && !float.IsInfinity(parsed))
                {
                    value = Mathf.Clamp(parsed, min, max);
                }
            }
        }

        private static void Swap<T>(List<T> list, int a, int b)
        {
            T tmp = list[a];
            list[a] = list[b];
            list[b] = tmp;
        }

        // =========================================================================
        // RESOURCE VALIDATION & LIVE TELEMETRY FORMATTERS
        // =========================================================================

        private void SyncConditionResourceToPart(ConditionBlock c, Part pickedPart)
        {
            if (c == null || c.Type != ConditionType.Resource || pickedPart == null) return;
            if (!SmartBlocksPartPicker.HasValidResource(pickedPart, c.ResourceName))
            {
                string best = SmartBlocksPartPicker.PickBestResourceForPart(pickedPart);
                if (!string.IsNullOrEmpty(best))
                {
                    c.ResourceName = best;
                    c.InvalidateResourceCache();
                    _activeModule?.NotifyProgramsChanged();
                }
            }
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

        private void DrawResourceMismatchWarningIfNeeded(ConditionBlock c)
        {
            if (!IsSpecificPartResourceMismatch(c)) return;
            SmartBlocksPartPicker.ResolvePartsForCurrentScene(_activeModule, c.TargetPart, _resolveCheckScratch);
            if (_resolveCheckScratch.Count == 0) return;
            string suggested = SmartBlocksPartPicker.PickBestResourceForPart(_resolveCheckScratch[0]);

            GUILayout.BeginHorizontal(SmartBlocksSkin.InlineErrorBar);
            Color oldCol = GUI.contentColor;
            GUI.contentColor = SmartBlocksSkin.ColDanger;
            GUILayout.Label("! No " + SmartBlocksPartPicker.GetResourceShortLabel(c.ResourceName) + " in this tank", SmartBlocksSkin.LabelRegular, GUILayout.Height(22f));
            GUI.contentColor = oldCol;
            GUILayout.FlexibleSpace();
            if (!string.IsNullOrEmpty(suggested))
            {
                if (GUILayout.Button("Fix -> " + SmartBlocksPartPicker.GetResourceShortLabel(suggested), SmartBlocksSkin.BtnPrimary, GUILayout.Height(22f)))
                {
                    c.ResourceName = suggested;
                    c.InvalidateResourceCache();
                    _activeModule.NotifyProgramsChanged();
                }
            }
            GUILayout.EndHorizontal();
        }

        private bool HasProgramConfigWarning(BlockProgram prog)
        {
            if (prog == null || !prog.Enabled) return false;
            if (prog.Conditions.Count == 0 || prog.Actions.Count == 0) return true;
            for (int i = 0; i < prog.Conditions.Count; i++)
            {
                ConditionBlock c = prog.Conditions[i];
                if (ConditionNeedsPartRow(c) && !c.TargetPart.HasTarget) return true;
                if (IsSpecificPartResourceMismatch(c)) return true;
            }
            for (int i = 0; i < prog.Actions.Count; i++)
            {
                ActionBlock a = prog.Actions[i];
                if (a.Type == ActionType.PartAction && (!a.TargetPart.HasTarget || string.IsNullOrEmpty(a.ActionName))) return true;
                if (a.Type == ActionType.PartFuelFlow && !a.TargetPart.HasTarget) return true;
            }
            return false;
        }

        private static string FormatConditionLiveValue(ConditionBlock c)
        {
            switch (c.Type)
            {
                case ConditionType.Resource:
                    if (!c.LastSampleValid) return "N/A";
                    return c.LastMeasuredValue.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                case ConditionType.Altitude:
                    if (!c.LastSampleValid) return c.LastResult ? "True" : "Wait";
                    return Math.Abs(c.LastMeasuredValue) >= 1000.0
                        ? ((c.LastMeasuredValue * 0.001).ToString("0.0", CultureInfo.InvariantCulture) + " km")
                        : (c.LastMeasuredValue.ToString("0", CultureInfo.InvariantCulture) + " m");
                case ConditionType.Speed:
                    if (!c.LastSampleValid) return c.LastResult ? "True" : "Wait";
                    return c.LastMeasuredValue.ToString("0", CultureInfo.InvariantCulture) + " m/s";
                case ConditionType.Orbit:
                    if (!c.LastSampleValid) return c.LastResult ? "True" : "Wait";
                    OrbitMetric om = (OrbitMetric)c.SubMode;
                    if (om == OrbitMetric.TimeToApoapsis || om == OrbitMetric.TimeToPeriapsis)
                        return c.LastMeasuredValue.ToString("0", CultureInfo.InvariantCulture) + "s";
                    return (c.LastMeasuredValue * 0.001).ToString("0.0", CultureInfo.InvariantCulture) + " km";
                case ConditionType.Atmosphere:
                    if (!c.LastSampleValid) return c.LastResult ? "True" : "Wait";
                    return c.LastMeasuredValue > 0.01
                        ? (c.LastMeasuredValue.ToString("0.1", CultureInfo.InvariantCulture) + " kPa")
                        : "Vac";
                case ConditionType.Proximity:
                    if (!c.LastSampleValid) return "--";
                    return c.LastMeasuredValue >= 1000.0
                        ? ((c.LastMeasuredValue * 0.001).ToString("0.2", CultureInfo.InvariantCulture) + " km")
                        : (c.LastMeasuredValue.ToString("0", CultureInfo.InvariantCulture) + " m");
                default:
                    return c.LastResult ? "True" : "Wait";
            }
        }

        private static Color GetProgramStatusColor(BlockProgram p)
        {
            if (!p.Enabled || p.State == ProgramState.Disabled) return SmartBlocksSkin.ColDisabled;
            switch (p.State)
            {
                case ProgramState.Armed: return SmartBlocksSkin.ColArmed;
                case ProgramState.Delaying:
                case ProgramState.WaitingUnpack: return SmartBlocksSkin.ColDelaying;
                case ProgramState.Done: return SmartBlocksSkin.ColDone;
                case ProgramState.WaitingReset: return SmartBlocksSkin.ColWaitingReset;
                default: return SmartBlocksSkin.ColDisabled;
            }
        }

        // =========================================================================
        // AIRTIGHT WINDOW BOUNDS & DEFERRED VAB INPUT LOCKS
        // =========================================================================

        private void ClampWindowToScreen()
        {
            _windowRect.width = Mathf.Min(DefaultWindowWidth, Screen.width - 20f);
            _windowRect.height = Mathf.Min(DefaultWindowHeight, Screen.height - 40f);
            _windowRect.x = Mathf.Clamp(_windowRect.x, 8f, Mathf.Max(8f, Screen.width - _windowRect.width - 8f));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 24f, Mathf.Max(24f, Screen.height - _windowRect.height - 8f));
        }

        private void UpdateInputLocks()
        {
            Vector2 guiMouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            bool mouseInside = _windowRect.Contains(guiMouse);

            if (mouseInside)
            {
                _deferredHoverUnlockFrames = 0;
                if (!_hoverLockActive)
                {
                    ControlTypes mask = HighLogic.LoadedSceneIsEditor
                        ? (ControlTypes.EDITOR_LOCK | ControlTypes.EDITOR_ICON_HOVER | ControlTypes.CAMERACONTROLS)
                        : ControlTypes.CAMERACONTROLS;
                    InputLockManager.SetControlLock(mask, HoverLockId);
                    _hoverLockActive = true;
                }
            }
            else if (_hoverLockActive && _deferredHoverUnlockFrames <= 0)
            {
                if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1))
                    ReleaseHoverLockNow();
            }

            string focused = GUI.GetNameOfFocusedControl();
            bool typing = !string.IsNullOrEmpty(focused) && focused.StartsWith(InputControlPrefix, StringComparison.Ordinal);

            if (typing)
            {
                bool clickedOutside = !mouseInside && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1));
                bool finishedKey = Event.current != null &&
                                   Event.current.type == EventType.KeyDown &&
                                   (Event.current.keyCode == KeyCode.Return ||
                                    Event.current.keyCode == KeyCode.KeypadEnter ||
                                    Event.current.keyCode == KeyCode.Escape);
                if (clickedOutside || finishedKey)
                {
                    GUI.FocusControl(null);
                    typing = false;
                }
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
    }
}
