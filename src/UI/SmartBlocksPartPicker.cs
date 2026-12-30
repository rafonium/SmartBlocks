using System;
using System.Collections.Generic;
using SmartBlocks.Engine;
using SmartBlocks.Model;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SmartBlocks.UI
{
    public struct PartActionOption
    {
        public string ModuleName;
        public int ModuleOrdinal;
        public string ActionName;
        public string GuiName;
        public string DisplayLabel;
        public int Priority;
        public bool SupportsActionMode;
    }

    /// <summary>
    /// 3D Eyedropper Part Picker + Two-Way Hover Highlighter for VAB/SPH and Flight.
    /// Uses deferred InputLock release (waits until mouse buttons are fully released + cooldown frames)
    /// so clicking a part in VAB/SPH NEVER detaches or moves that part.
    /// </summary>
    public sealed class SmartBlocksPartPicker
    {
        private const string PickInputLockId = "SmartBlocks_PartPickLock";
        private static readonly Color ColHoverValid = new Color(0.133f, 0.773f, 0.369f, 1.0f);   // VectorHUD Ok (#22C55E)
        private static readonly Color ColHoverSym = new Color(0.220f, 0.741f, 0.973f, 1.0f);     // VectorHUD Accent (#38BDF8)
        private static readonly Color ColHoverInvalid = new Color(0.937f, 0.267f, 0.267f, 1.0f); // VectorHUD Danger (#EF4444)
        private static readonly Color ColUiInspect = new Color(0.220f, 0.741f, 0.973f, 1.0f);    // VectorHUD Accent (#38BDF8)

        private ModuleSmartBlocks _ownerModule;
        private PartTargetRef _targetRef;
        private PartFilterKind _filter;
        private Action<Part> _onPickedCallback;

        private bool _isPicking;
        private bool _pickLockHeld;
        private int _deferredUnlockFrames;

        private Part _lastHoveredPart;
        private bool _lastHoveredValid;
        private string _hoverTooltip = string.Empty;

        // Track every part currently highlighted by us so we always restore cleanly
        private readonly List<Part> _highlightedParts = new List<Part>(16);
        private readonly List<Part> _uiHoverScratch = new List<Part>(8);
        private bool _uiHoverSetThisFrame;

        public bool IsPicking => _isPicking;
        public bool HasPendingUnlock => _pickLockHeld && !_isPicking;
        public PartFilterKind ActiveFilter => _filter;
        public string HoverTooltip => _hoverTooltip;
        public bool HoverIsValid => _lastHoveredValid;

        public void BeginPick(ModuleSmartBlocks owner, PartTargetRef targetRef, PartFilterKind filter, Action<Part> onPicked = null)
        {
            if (owner == null || targetRef == null) return;

            // Cancel any prior pick state without dropping the editor lock mid-click
            ClearAllHighlights();
            _ownerModule = owner;
            _targetRef = targetRef;
            _filter = filter;
            _onPickedCallback = onPicked;
            _isPicking = true;
            _deferredUnlockFrames = 0;
            _lastHoveredPart = null;
            _hoverTooltip = string.Empty;
            _lastHoveredValid = false;

            ApplyPickInputLock();
        }

        /// <summary>
        /// Ends Pick Mode. By default keeps the editor input lock active until mouse buttons
        /// are released + several frames so EditorLogic never consumes the pick click!
        /// </summary>
        public void CancelPick(bool immediateUnlock = false)
        {
            _isPicking = false;
            _ownerModule = null;
            _targetRef = null;
            _onPickedCallback = null;
            _lastHoveredPart = null;
            _hoverTooltip = string.Empty;
            _lastHoveredValid = false;
            ClearAllHighlights();

            if (immediateUnlock)
            {
                ReleasePickInputLockNow();
            }
            else if (_pickLockHeld)
            {
                // Hold the lock until mouse button is fully up + 4 frames so VAB never detaches the part
                _deferredUnlockFrames = 4;
            }
        }

        private void ApplyPickInputLock()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                // Lock all part pick/place/copy/gizmo actions while keeping camera orbit/pan/zoom completely free
                InputLockManager.SetControlLock(
                    ControlTypes.EDITOR_PAD_PICK_PLACE |
                    ControlTypes.EDITOR_PAD_PICK_COPY |
                    ControlTypes.EDITOR_GIZMO_TOOLS |
                    ControlTypes.EDITOR_ROOT_REFLOW |
                    ControlTypes.EDITOR_UNDO_REDO |
                    ControlTypes.EDITOR_SOFT_LOCK,
                    PickInputLockId);
                _pickLockHeld = true;
            }
            else if (HighLogic.LoadedSceneIsFlight)
            {
                InputLockManager.SetControlLock(
                    ControlTypes.STAGING | ControlTypes.THROTTLE | ControlTypes.GROUPS_ALL,
                    PickInputLockId);
                _pickLockHeld = true;
            }
        }

        private void ReleasePickInputLockNow()
        {
            if (_pickLockHeld)
            {
                InputLockManager.RemoveControlLock(PickInputLockId);
                _pickLockHeld = false;
            }
            _deferredUnlockFrames = 0;
        }

        /// <summary>
        /// Must be called every frame from SmartBlocksUI.Update() while picking OR waiting for deferred lock release.
        /// </summary>
        public void TickDeferredUnlock()
        {
            if (!_pickLockHeld || _isPicking) return;

            // Keep holding the lock as long as left or right mouse button is still pressed
            if (Input.GetMouseButton(0) || Input.GetMouseButton(1))
            {
                _deferredUnlockFrames = 4;
                return;
            }

            if (_deferredUnlockFrames > 0)
            {
                _deferredUnlockFrames--;
                return;
            }

            ReleasePickInputLockNow();
        }

        /// <summary>
        /// Called from SmartBlocksUI.Update() ONLY while Pick Mode is active.
        /// </summary>
        public void UpdatePicking(Rect bannerRect)
        {
            if (!_isPicking) return;

            if (_ownerModule == null || _ownerModule.part == null)
            {
                CancelPick();
                return;
            }

            // Re-assert lock if another system cleared it, and bail if user somehow already holds a part
            if (!_pickLockHeld)
                ApplyPickInputLock();

            if (HighLogic.LoadedSceneIsEditor && EditorLogic.SelectedPart != null)
            {
                CancelPick();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CancelPick();
                return;
            }

            // Convert mouse position to GUI space to avoid picking through the Cancel banner or KSP UI
            Vector2 guiMouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            bool overBanner = bannerRect.Contains(guiMouse);
            bool overKspUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            Part hovered = (overBanner || overKspUi) ? null : RaycastCraftPart();
            if (hovered != _lastHoveredPart)
            {
                ClearAllHighlights();
                _lastHoveredPart = hovered;
                _hoverTooltip = string.Empty;
                _lastHoveredValid = false;

                if (hovered != null)
                {
                    _lastHoveredValid = MatchesFilter(hovered, _filter, out string reason);
                    if (_lastHoveredValid)
                    {
                        ApplyHighlight(hovered, ColHoverValid);
                        int symCount = hovered.symmetryCounterparts != null ? hovered.symmetryCounterparts.Count : 0;
                        for (int i = 0; i < symCount; i++)
                        {
                            Part sym = hovered.symmetryCounterparts[i];
                            if (sym != null && sym != hovered)
                                ApplyHighlight(sym, ColHoverSym);
                        }
                        _hoverTooltip = BuildHoverLabel(hovered, symCount + 1, _filter);
                    }
                    else
                    {
                        ApplyHighlight(hovered, ColHoverInvalid);
                        _hoverTooltip = PartTargetRef.BuildPartDisplayName(hovered) + " (" + reason + ")";
                    }
                }
            }

            // Left-click selects valid part; lock stays held via CancelPick(immediateUnlock: false) until mouse up + cooldown!
            if (!overBanner && !overKspUi && Input.GetMouseButtonDown(0) && _lastHoveredPart != null && _lastHoveredValid)
            {
                Part picked = _lastHoveredPart;
                ModuleSmartBlocks owner = _ownerModule;
                bool keepSym = picked.symmetryCounterparts != null && picked.symmetryCounterparts.Count > 0;
                _targetRef.SetFromPart(picked, keepSym);
                Action<Part> cb = _onPickedCallback;
                CancelPick(immediateUnlock: false);
                cb?.Invoke(picked);
                owner?.NotifyProgramsChanged();
            }
        }

        public void BeginUiFrame()
        {
            _uiHoverSetThisFrame = false;
        }

        public void HighlightFromUi(ModuleSmartBlocks owner, PartTargetRef targetRef)
        {
            if (_isPicking || owner == null || targetRef == null || !targetRef.HasTarget) return;
            _uiHoverScratch.Clear();
            ResolvePartsForCurrentScene(owner, targetRef, _uiHoverScratch);
            ApplyUiHoverSet(_uiHoverScratch);
        }

        public void HighlightSinglePartFromUi(Part part)
        {
            if (_isPicking || part == null) return;
            _uiHoverScratch.Clear();
            _uiHoverScratch.Add(part);
            ApplyUiHoverSet(_uiHoverScratch);
        }

        private void ApplyUiHoverSet(List<Part> desired)
        {
            _uiHoverSetThisFrame = true;
            if (ListsEqual(_highlightedParts, desired)) return;
            ClearAllHighlights();
            for (int i = 0; i < desired.Count; i++)
                ApplyHighlight(desired[i], ColUiInspect);
        }

        public void ClearUiHighlight()
        {
            if (!_isPicking && _highlightedParts.Count > 0)
                ClearAllHighlights();
        }

        public void EndUiFrame()
        {
            if (!_isPicking && !_uiHoverSetThisFrame && _highlightedParts.Count > 0)
                ClearAllHighlights();
        }

        public void ClearAllHighlights()
        {
            for (int i = 0; i < _highlightedParts.Count; i++)
            {
                Part p = _highlightedParts[i];
                if (p != null)
                {
                    p.SetHighlightDefault();
                    p.SetHighlight(false, false);
                }
            }
            _highlightedParts.Clear();
        }

        private void ApplyHighlight(Part p, Color color)
        {
            if (p == null) return;
            p.SetHighlightType(Part.HighlightType.AlwaysOn);
            p.SetHighlightColor(color);
            p.SetHighlight(true, false);
            _highlightedParts.Add(p);
        }

        private Part RaycastCraftPart()
        {
            Camera cam = null;
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null)
                cam = EditorLogic.fetch.editorCamera;
            else if (HighLogic.LoadedSceneIsFlight && FlightCamera.fetch != null)
                cam = FlightCamera.fetch.mainCamera;

            if (cam == null) cam = CameraManager.GetCurrentCamera();
            if (cam == null) cam = Camera.main;

            if (cam != null)
            {
                Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                int mask = Part.layerMask.value;
                if (mask == 0) mask = LayerUtil.DefaultEquivalent;
                if (Physics.Raycast(ray, out RaycastHit hit, 800f, mask))
                {
                    Part p = hit.collider != null ? hit.collider.GetComponentInParent<Part>() : null;
                    if (p != null && BelongsToOwnerCraft(p))
                        return p;
                }
            }

            if (Mouse.HoveredPart != null && BelongsToOwnerCraft(Mouse.HoveredPart))
                return Mouse.HoveredPart;

            return null;
        }

        private bool BelongsToOwnerCraft(Part p)
        {
            if (p == null || _ownerModule == null) return false;
            if (HighLogic.LoadedSceneIsEditor)
            {
                return EditorLogic.fetch != null &&
                       EditorLogic.fetch.ship != null &&
                       EditorLogic.fetch.ship.parts != null &&
                       EditorLogic.fetch.ship.parts.Contains(p);
            }
            return _ownerModule.vessel != null && p.vessel == _ownerModule.vessel;
        }

        private static readonly HashSet<string> PrimaryFuelNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LqdHydrogen", "LiquidFuel", "LqdMethane", "SolidFuel", "MonoPropellant",
            "XenonGas", "ArgonGas", "Lithium", "LqdHe3", "LqdDeuterium", "Antimatter",
            "Kerosene", "RP1", "Hydrazine", "Aerozine50", "UDMH", "MMH", "Ethanol75", "LqdAmmonia"
        };

        private static readonly Dictionary<string, string> ShortLabelCache = new Dictionary<string, string>(32, StringComparer.Ordinal);
        private static readonly Dictionary<string, string> DropdownLabelCache = new Dictionary<string, string>(32, StringComparer.Ordinal);

        public static string GetResourceShortLabel(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return "Resource";
            if (ShortLabelCache.TryGetValue(resourceName, out string cached)) return cached;

            string label = resourceName;
            if (PartResourceLibrary.Instance != null)
            {
                PartResourceDefinition def = PartResourceLibrary.Instance.GetDefinition(resourceName);
                if (def != null)
                {
                    // Prefer concise familiar KSP PAW display (e.g. LH2 for LqdHydrogen, EC for ElectricCharge)
                    if (!string.IsNullOrEmpty(def.abbreviation) && def.abbreviation.Length <= 10 &&
                        !string.Equals(def.abbreviation, resourceName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(resourceName, "LqdHydrogen", StringComparison.Ordinal))
                            label = "LH2";
                        else if (string.Equals(resourceName, "LqdMethane", StringComparison.Ordinal))
                            label = "CH4 (Methane)";
                        else if (resourceName.Length > 12)
                            label = def.abbreviation;
                    }
                    else if (!string.IsNullOrEmpty(def.displayName) && def.displayName.Length <= 12)
                    {
                        label = def.displayName;
                    }
                }
            }
            ShortLabelCache[resourceName] = label;
            return label;
        }

        public static string GetResourceDropdownLabel(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return "Resource";
            if (DropdownLabelCache.TryGetValue(resourceName, out string cached)) return cached;

            string label = resourceName;
            if (PartResourceLibrary.Instance != null)
            {
                PartResourceDefinition def = PartResourceLibrary.Instance.GetDefinition(resourceName);
                if (def != null && !string.IsNullOrEmpty(def.abbreviation) &&
                    !string.Equals(def.abbreviation, resourceName, StringComparison.OrdinalIgnoreCase))
                {
                    label = def.abbreviation + " (" + resourceName + ")";
                }
            }
            DropdownLabelCache[resourceName] = label;
            return label;
        }

        public static bool HasValidResource(Part p, string resourceName)
        {
            if (p == null || p.Resources == null || string.IsNullOrEmpty(resourceName)) return false;
            PartResource pr = p.Resources.Get(resourceName);
            return pr != null && pr.maxAmount > 1e-6;
        }

        public static bool PartHasAnyValidResource(Part p)
        {
            if (p == null || p.Resources == null) return false;
            int count = p.Resources.Count;
            for (int i = 0; i < count; i++)
            {
                PartResource pr = p.Resources[i];
                if (pr != null && pr.maxAmount > 1e-6)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Picks the most sensible default resource on a part (ignoring 0-capacity phantom B9PartSwitch entries).
        /// Prefers primary propellants (LH2, LiquidFuel, LqdMethane, SolidFuel, etc.) by largest capacity,
        /// then largest non-EC resource, then ElectricCharge.
        /// </summary>
        public static string PickBestResourceForPart(Part p)
        {
            if (p == null || p.Resources == null) return null;

            string bestPrimary = null;
            double bestPrimaryMax = 0.0;
            string bestOther = null;
            double bestOtherMax = 0.0;
            string fallbackEc = null;

            int count = p.Resources.Count;
            for (int i = 0; i < count; i++)
            {
                PartResource pr = p.Resources[i];
                if (pr == null || pr.maxAmount <= 1e-6 || string.IsNullOrEmpty(pr.resourceName)) continue;

                string rn = pr.resourceName;
                if (PrimaryFuelNames.Contains(rn))
                {
                    if (pr.maxAmount > bestPrimaryMax)
                    {
                        bestPrimaryMax = pr.maxAmount;
                        bestPrimary = rn;
                    }
                }
                else if (string.Equals(rn, "ElectricCharge", StringComparison.Ordinal))
                {
                    fallbackEc = rn;
                }
                else
                {
                    if (pr.maxAmount > bestOtherMax)
                    {
                        bestOtherMax = pr.maxAmount;
                        bestOther = rn;
                    }
                }
            }

            return bestPrimary ?? bestOther ?? fallbackEc;
        }

        /// <summary>
        /// Picks the dominant propellant across the entire craft (ignoring 0-capacity phantom resources).
        /// </summary>
        public static string PickBestResourceForCraft(ModuleSmartBlocks owner)
        {
            List<Part> craftParts = GetCraftParts(owner);
            if (craftParts == null || craftParts.Count == 0) return "LiquidFuel";

            var totals = new Dictionary<string, double>(16, StringComparer.Ordinal);
            for (int i = 0; i < craftParts.Count; i++)
            {
                Part p = craftParts[i];
                if (p == null || p.Resources == null) continue;
                int rCount = p.Resources.Count;
                for (int r = 0; r < rCount; r++)
                {
                    PartResource pr = p.Resources[r];
                    if (pr == null || pr.maxAmount <= 1e-6 || string.IsNullOrEmpty(pr.resourceName)) continue;
                    totals.TryGetValue(pr.resourceName, out double cur);
                    totals[pr.resourceName] = cur + pr.maxAmount;
                }
            }

            string bestPrimary = null;
            double bestPrimaryMax = 0.0;
            string bestOther = null;
            double bestOtherMax = 0.0;
            string fallbackEc = null;

            foreach (KeyValuePair<string, double> kv in totals)
            {
                if (PrimaryFuelNames.Contains(kv.Key))
                {
                    if (kv.Value > bestPrimaryMax)
                    {
                        bestPrimaryMax = kv.Value;
                        bestPrimary = kv.Key;
                    }
                }
                else if (string.Equals(kv.Key, "ElectricCharge", StringComparison.Ordinal))
                {
                    fallbackEc = kv.Key;
                }
                else if (kv.Value > bestOtherMax)
                {
                    bestOtherMax = kv.Value;
                    bestOther = kv.Key;
                }
            }

            return bestPrimary ?? bestOther ?? fallbackEc ?? "LiquidFuel";
        }

        public static bool MatchesFilter(Part p, PartFilterKind filter, out string reason)
        {
            reason = string.Empty;
            if (p == null)
            {
                reason = "Invalid part";
                return false;
            }

            switch (filter)
            {
                case PartFilterKind.AnyPart:
                    return true;

                case PartFilterKind.HasResources:
                    if (PartHasAnyValidResource(p)) return true;
                    reason = "No resources";
                    return false;

                case PartFilterKind.HasResourcesOrCrossfeed:
                    if (PartHasAnyValidResource(p) || p.fuelCrossFeed) return true;
                    reason = "No tank/crossfeed";
                    return false;

                case PartFilterKind.IsSRB:
                {
                    int sfId = VesselTelemetryCache.SolidFuelResourceId;
                    int mCount = p.Modules.Count;
                    for (int i = 0; i < mCount; i++)
                    {
                        if (p.Modules[i] is ModuleEngines eng && VesselTelemetryCache.IsSolidEngine(eng, sfId))
                            return true;
                    }
                    reason = "Not an SRB";
                    return false;
                }

                case PartFilterKind.HasActions:
                    if (HasAnyAvailableAction(p)) return true;
                    reason = "No actions";
                    return false;

                default:
                    return true;
            }
        }

        public static bool IsSameVesselInteractionAction(string moduleName, string actionName)
        {
            if (!string.Equals(moduleName, "__PART__", StringComparison.Ordinal)) return false;
            return string.Equals(actionName, "ToggleSameVesselInteraction", StringComparison.Ordinal) ||
                   string.Equals(actionName, "SetSameVesselInteraction", StringComparison.Ordinal) ||
                   string.Equals(actionName, "RemoveSameVesselInteraction", StringComparison.Ordinal);
        }

        public static bool HasAnyAvailableAction(Part p)
        {
            if (p == null) return false;
            if (p.Modules != null)
            {
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule pm = p.Modules[m];
                    if (pm == null || !pm.isEnabled || pm.Actions == null) continue;
                    for (int a = 0; a < pm.Actions.Count; a++)
                    {
                        BaseAction ba = pm.Actions[a];
                        if (ba != null && ba.active && !string.IsNullOrEmpty(ba.guiName))
                            return true;
                    }
                }
            }
            if (p.Actions != null)
            {
                for (int i = 0; i < p.Actions.Count; i++)
                {
                    BaseAction ba = p.Actions[i];
                    if (ba != null && ba.active && !string.IsNullOrEmpty(ba.guiName) &&
                        !IsSameVesselInteractionAction("__PART__", ba.name))
                        return true;
                }
            }
            return false;
        }

        public static void CollectPartActions(Part p, List<PartActionOption> output)
        {
            output.Clear();
            if (p == null) return;

            bool partHasEngine = false;
            if (p.Modules != null)
            {
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    if (p.Modules[m] is ModuleEngines || p.Modules[m] is MultiModeEngine)
                    {
                        partHasEngine = true;
                        break;
                    }
                }

                var moduleCounts = new Dictionary<string, int>(8, StringComparer.Ordinal);
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule pm = p.Modules[m];
                    if (pm == null || !pm.isEnabled || pm.Actions == null || pm.Actions.Count == 0) continue;

                    string modName = pm.moduleName ?? string.Empty;
                    moduleCounts.TryGetValue(modName, out int ordinal);
                    moduleCounts[modName] = ordinal + 1;

                    for (int a = 0; a < pm.Actions.Count; a++)
                    {
                        BaseAction ba = pm.Actions[a];
                        if (ba == null || !ba.active || string.IsNullOrEmpty(ba.guiName)) continue;
                        string disp = ordinal > 0 ? (ba.guiName + " (#" + (ordinal + 1) + ")") : ba.guiName;
                        output.Add(new PartActionOption
                        {
                            ModuleName = modName,
                            ModuleOrdinal = ordinal,
                            ActionName = ba.name,
                            GuiName = ba.guiName,
                            DisplayLabel = disp,
                            Priority = ComputeActionPriority(pm, modName, ba.name, ba.guiName, partHasEngine),
                            SupportsActionMode = ActionSupportsMode(pm, modName, ba.name, ba.guiName)
                        });
                    }
                }
            }

            if (p.Actions != null)
            {
                for (int i = 0; i < p.Actions.Count; i++)
                {
                    BaseAction ba = p.Actions[i];
                    if (ba == null || !ba.active || string.IsNullOrEmpty(ba.guiName)) continue;
                    int pri = 850;
                    if (string.Equals(ba.name, "ToggleSameVesselInteraction", StringComparison.Ordinal)) pri = 900;
                    else if (string.Equals(ba.name, "SetSameVesselInteraction", StringComparison.Ordinal)) pri = 901;
                    else if (string.Equals(ba.name, "RemoveSameVesselInteraction", StringComparison.Ordinal)) pri = 902;

                    output.Add(new PartActionOption
                    {
                        ModuleName = "__PART__",
                        ModuleOrdinal = 0,
                        ActionName = ba.name,
                        GuiName = ba.guiName,
                        DisplayLabel = ba.guiName,
                        Priority = pri,
                        SupportsActionMode = false
                    });
                }
            }

            // Stable insertion sort by Priority ascending (zero allocations, preserves module order on ties)
            for (int i = 1; i < output.Count; i++)
            {
                PartActionOption key = output[i];
                int j = i - 1;
                while (j >= 0 && output[j].Priority > key.Priority)
                {
                    output[j + 1] = output[j];
                    j--;
                }
                output[j + 1] = key;
            }
        }

        /// <summary>
        /// Computes practical priority order for KSP part actions so the primary operational action
        /// is auto-selected by default (e.g. Decouple on decouplers/engine plates, Toggle Engine on engines,
        /// Deploy on fairings/parachutes, Undock on docking ports) and secondary/utility actions follow below.
        /// </summary>
        private static int ComputeActionPriority(PartModule pm, string modName, string actionName, string guiName, bool partHasEngine)
        {
            string act = actionName ?? string.Empty;
            string gui = guiName ?? string.Empty;

            // 1. Decouplers, separators, engine plates & hot-stage decouplers -> Decouple first
            if (pm is ModuleDecouplerBase || ContainsCI(modName, "Decoupl"))
            {
                if (ContainsCI(act, "Decouple") || ContainsCI(gui, "Decouple")) return 10;
                return 14;
            }

            // 2. Fairings & Parachutes -> Deploy first
            if (pm is ModuleProceduralFairing || ContainsCI(modName, "Fairing"))
            {
                if (ContainsCI(act, "Deploy") || ContainsCI(gui, "Deploy")) return 10;
                return 15;
            }
            if (pm is ModuleParachute || ContainsCI(modName, "Chute"))
            {
                if (ContainsCI(act, "Deploy") || ContainsCI(gui, "Deploy")) return 10;
                if (ContainsCI(act, "Arm") || ContainsCI(gui, "Arm")) return 15;
                if (ContainsCI(act, "Cut") || ContainsCI(gui, "Cut")) return 25;
                return 26;
            }

            // 3. Engines (MultiModeEngine & ModuleEngines) -> Toggle Engine first, then Activate, Shutdown, Switch Mode
            if (pm is MultiModeEngine)
            {
                if (string.Equals(act, "OnAction", StringComparison.Ordinal)) return 11;
                if (string.Equals(act, "ActivateAction", StringComparison.Ordinal)) return 13;
                if (string.Equals(act, "ShutdownAction", StringComparison.Ordinal)) return 14;
                if (string.Equals(act, "ModeAction", StringComparison.Ordinal)) return 17;
                return 20;
            }
            if (pm is ModuleEngines || ContainsCI(modName, "Engine"))
            {
                if (pm is ModuleGimbal || ContainsCI(modName, "Gimbal")) return ComputeGimbalPriority(act);
                if (string.Equals(act, "OnAction", StringComparison.Ordinal) || ContainsCI(gui, "Toggle Engine")) return 12;
                if (string.Equals(act, "ActivateAction", StringComparison.Ordinal) || ContainsCI(gui, "Activate Engine")) return 14;
                if (string.Equals(act, "ShutdownAction", StringComparison.Ordinal) || ContainsCI(gui, "Shutdown Engine")) return 15;
                if (string.Equals(act, "ToggleThrottle", StringComparison.Ordinal) || ContainsCI(gui, "Throttle")) return 28;
                return 22;
            }

            // 4. Deployable solar panels, antennas, radiators
            if (pm is ModuleDeployablePart || ContainsCI(modName, "Deployable"))
            {
                if (string.Equals(act, "ExtendPanelsAction", StringComparison.Ordinal) || ContainsCI(gui, "Toggle")) return 15;
                if (string.Equals(act, "ExtendAction", StringComparison.Ordinal) || ContainsCI(gui, "Extend")) return 16;
                if (string.Equals(act, "RetractAction", StringComparison.Ordinal) || ContainsCI(gui, "Retract")) return 17;
                return 19;
            }

            // 5. Landing gear / legs & wheel brakes
            if (string.Equals(modName, "ModuleWheelDeployment", StringComparison.Ordinal)) return 15;
            if (string.Equals(modName, "ModuleWheelBrakes", StringComparison.Ordinal)) return 22;

            // 6. Docking ports -> Undock, Decouple Node, Control From Here, Lock last
            if (pm is ModuleDockingNode)
            {
                if (string.Equals(act, "UndockAction", StringComparison.Ordinal)) return 16;
                if (string.Equals(act, "DecoupleAction", StringComparison.Ordinal)) return 17;
                if (string.Equals(act, "MakeReferenceToggle", StringComparison.Ordinal)) return 24;
                if (ContainsCI(act, "ToggleLocked")) return 70;
                if (ContainsCI(act, "EngageLock")) return 71;
                if (ContainsCI(act, "DisgageLock") || ContainsCI(act, "DisengageLock")) return 72;
                return 35;
            }

            // 7. Generic animations (cargo bays, airbrakes, ladders, doors)
            if (pm is ModuleAnimateGeneric) return 16;

            // 8. Active radiators, RCS, generators, converters, harvesters, science, lights, reaction wheels
            if (pm is ModuleActiveRadiator || ContainsCI(modName, "Radiator"))
            {
                if (ContainsCI(act, "Toggle") || ContainsCI(gui, "Toggle")) return 18;
                if (ContainsCI(act, "Activate") || ContainsCI(gui, "Activate") || ContainsCI(gui, "Start")) return 19;
                if (ContainsCI(act, "Shutdown") || ContainsCI(gui, "Shutdown") || ContainsCI(gui, "Stop")) return 20;
                return 22;
            }
            if (pm is ModuleRCS) return 18;
            if (pm is BaseConverter || pm is ModuleGenerator || ContainsCI(modName, "Reactor") || ContainsCI(modName, "Converter") || ContainsCI(modName, "Harvester"))
            {
                if (ContainsCI(act, "Toggle") || ContainsCI(gui, "Toggle")) return 18;
                if (ContainsCI(act, "Start") || ContainsCI(act, "Activate") || ContainsCI(gui, "Start") || ContainsCI(gui, "Activate")) return 19;
                if (ContainsCI(act, "Stop") || ContainsCI(act, "Shutdown") || ContainsCI(gui, "Stop") || ContainsCI(gui, "Shutdown")) return 20;
                return 23;
            }
            if (pm is ModuleScienceExperiment)
            {
                if (ContainsCI(act, "Deploy") || ContainsCI(gui, "Observe") || ContainsCI(gui, "Log") || ContainsCI(gui, "Run")) return 18;
                if (ContainsCI(act, "Reset")) return 24;
                return 22;
            }
            if (pm is ModuleLight)
            {
                if (string.Equals(act, "ToggleLightAction", StringComparison.Ordinal)) return 20;
                if (string.Equals(act, "LightOnAction", StringComparison.Ordinal)) return 21;
                if (string.Equals(act, "LightOffAction", StringComparison.Ordinal)) return 22;
                return 23;
            }
            if (pm is ModuleReactionWheel)
            {
                if (string.Equals(act, "Toggle", StringComparison.Ordinal)) return 20;
                if (string.Equals(act, "Activate", StringComparison.Ordinal)) return 21;
                if (string.Equals(act, "Deactivate", StringComparison.Ordinal)) return 22;
                return 25;
            }
            if (pm is ModuleDataTransmitter) return 22;
            if (pm is ModuleCommand)
            {
                if (string.Equals(act, "MakeReferenceToggle", StringComparison.Ordinal)) return 25;
                if (string.Equals(act, "HibernateToggle", StringComparison.Ordinal)) return 28;
                return 30;
            }

            // Secondary / auxiliary modules
            if (pm is ModuleJettison) return partHasEngine ? 65 : 35;
            if (pm is ModuleGimbal || ContainsCI(modName, "Gimbal")) return ComputeGimbalPriority(act);
            if (pm is ModuleToggleCrossfeed)
            {
                if (string.Equals(act, "ToggleAction", StringComparison.Ordinal)) return 60;
                if (string.Equals(act, "EnableAction", StringComparison.Ordinal)) return 61;
                if (string.Equals(act, "DisableAction", StringComparison.Ordinal)) return 62;
                return 63;
            }
            if (pm is ModuleColorChanger) return 75;
            if (pm is ModuleSmartBlocks) return 80;

            // Heuristic fallback for modded PartModules
            if (ContainsCI(act, "Decouple") || ContainsCI(act, "Undock") || ContainsCI(act, "Deploy") || ContainsCI(gui, "Decouple") || ContainsCI(gui, "Deploy")) return 22;
            if (ContainsCI(act, "Toggle") || ContainsCI(gui, "Toggle")) return 30;
            if (ContainsCI(act, "Activate") || ContainsCI(act, "Start") || ContainsCI(act, "Extend") || ContainsCI(act, "Enable") || ContainsCI(act, "Open")) return 32;
            if (ContainsCI(act, "Shutdown") || ContainsCI(act, "Stop") || ContainsCI(act, "Retract") || ContainsCI(act, "Disable") || ContainsCI(act, "Close")) return 34;
            return 45;
        }

        private static int ComputeGimbalPriority(string act)
        {
            if (string.Equals(act, "ToggleAction", StringComparison.Ordinal)) return 50;
            if (string.Equals(act, "LockAction", StringComparison.Ordinal)) return 51;
            if (string.Equals(act, "FreeAction", StringComparison.Ordinal)) return 52;
            if (string.Equals(act, "TogglePitchAction", StringComparison.Ordinal)) return 56;
            if (string.Equals(act, "ToggleYawAction", StringComparison.Ordinal)) return 57;
            if (string.Equals(act, "ToggleRollAction", StringComparison.Ordinal)) return 58;
            return 59;
        }

        private static bool ActionSupportsMode(PartModule pm, string modName, string actionName, string guiName)
        {
            if (pm is ModuleDeployablePart)
                return string.Equals(actionName, "ExtendPanelsAction", StringComparison.Ordinal);
            if (pm is ModuleLight)
                return string.Equals(actionName, "ToggleLightAction", StringComparison.Ordinal);
            if (pm is ModuleAnimateGeneric)
                return string.Equals(actionName, "ToggleAction", StringComparison.Ordinal);
            if (pm is ModuleColorChanger)
                return string.Equals(actionName, "ToggleAction", StringComparison.Ordinal);
            if (pm is ModuleGenerator)
                return string.Equals(actionName, "ToggleAction", StringComparison.Ordinal);
            if (pm is ModuleSmartBlocks)
                return string.Equals(actionName, "ToggleMasterArmedAction", StringComparison.Ordinal);

            return ActionSupportsModeByName(modName, actionName, guiName);
        }

        /// <summary>
        /// Returns true only when the KSP action genuinely reads KSPActionParam.type (Activate / Deactivate / Toggle).
        /// One-shot actions (Decouple, Deploy, Activate, Shutdown) and blind toggles (ModuleEngines.OnAction, ModuleRCS)
        /// ignore param.type, so hiding the ACT|DEACT|TOG pill keeps the card clean and unambiguous.
        /// </summary>
        public static bool ActionSupportsModeByName(string modName, string actionName, string guiName)
        {
            if (string.IsNullOrEmpty(actionName)) return false;
            if (string.Equals(modName, "__PART__", StringComparison.Ordinal)) return false;

            // Verified stock modules that branch on KSPActionParam.type
            if (string.Equals(actionName, "ExtendPanelsAction", StringComparison.Ordinal)) return true;
            if (string.Equals(actionName, "ToggleLightAction", StringComparison.Ordinal)) return true;
            if (string.Equals(modName, "ModuleAnimateGeneric", StringComparison.Ordinal) &&
                string.Equals(actionName, "ToggleAction", StringComparison.Ordinal)) return true;
            if (string.Equals(modName, "ModuleColorChanger", StringComparison.Ordinal) &&
                string.Equals(actionName, "ToggleAction", StringComparison.Ordinal)) return true;
            if (string.Equals(modName, "ModuleGenerator", StringComparison.Ordinal) &&
                string.Equals(actionName, "ToggleAction", StringComparison.Ordinal)) return true;
            if (string.Equals(modName, "ModuleWheelDeployment", StringComparison.Ordinal) &&
                string.Equals(actionName, "ActionToggle", StringComparison.Ordinal)) return true;
            if (string.Equals(modName, "ModuleWheelBrakes", StringComparison.Ordinal) &&
                string.Equals(actionName, "BrakeAction", StringComparison.Ordinal)) return true;
            if (string.Equals(modName, "ModuleSmartBlocks", StringComparison.Ordinal) &&
                string.Equals(actionName, "ToggleMasterArmedAction", StringComparison.Ordinal)) return true;

            // Verified stock modules whose actions ignore KSPActionParam.type (one-shot or blind toggle)
            if (string.Equals(modName, "ModuleDecouple", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleAnchoredDecoupler", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleHotStageDecoupler", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleEngines", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleEnginesFX", StringComparison.Ordinal) ||
                string.Equals(modName, "MultiModeEngine", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleProceduralFairing", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleParachute", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleJettison", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleDockingNode", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleRCS", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleRCSFX", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleGimbal", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleEngineGimbal", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleReactionWheel", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleActiveRadiator", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleResourceConverter", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleResourceHarvester", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleToggleCrossfeed", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleDataTransmitter", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleCommand", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleScienceExperiment", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleDeployableSolarPanel", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleDeployableAntenna", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleDeployableRadiator", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleDeployablePart", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleLight", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleGenerator", StringComparison.Ordinal) ||
                string.Equals(modName, "ModuleSmartBlocks", StringComparison.Ordinal))
            {
                return false;
            }

            // Conservative heuristic for unknown modded modules: show mode pill only on ambiguous Toggle actions
            if (ContainsCI(actionName, "Decouple") || ContainsCI(actionName, "Undock") ||
                ContainsCI(actionName, "Deploy") || ContainsCI(actionName, "Cut") ||
                ContainsCI(actionName, "Jettison") || ContainsCI(actionName, "Activate") ||
                ContainsCI(actionName, "Shutdown") || ContainsCI(actionName, "Start") ||
                ContainsCI(actionName, "Stop") || ContainsCI(actionName, "Enable") ||
                ContainsCI(actionName, "Disable") || ContainsCI(actionName, "Extend") ||
                ContainsCI(actionName, "Retract") || ContainsCI(actionName, "Lock") ||
                ContainsCI(actionName, "Free") || ContainsCI(actionName, "Reset"))
            {
                return false;
            }

            return ContainsCI(actionName, "Toggle") || ContainsCI(guiName, "Toggle");
        }

        private static bool ContainsCI(string haystack, string needle)
        {
            return !string.IsNullOrEmpty(haystack) &&
                   haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string BuildHoverLabel(Part p, int symTotal, PartFilterKind filter)
        {
            string name = PartTargetRef.BuildPartDisplayName(p);
            string extra = string.Empty;
            if (filter == PartFilterKind.HasActions)
            {
                int actCount = CountAvailableActions(p);
                extra = actCount == 1 ? " · 1 action" : (" · " + actCount + " actions");
            }
            else
            {
                string bestRes = PickBestResourceForPart(p);
                if (!string.IsNullOrEmpty(bestRes))
                    extra = " · " + GetResourceShortLabel(bestRes);
            }
            if (symTotal > 1)
                extra += " · " + symTotal + "x";
            if (p.inverseStage >= 0)
                extra += " · Stage " + p.inverseStage;
            return name + extra;
        }

        private static int CountAvailableActions(Part p)
        {
            if (p == null) return 0;
            int total = 0;
            if (p.Actions != null)
            {
                for (int i = 0; i < p.Actions.Count; i++)
                {
                    BaseAction ba = p.Actions[i];
                    if (ba != null && ba.active && !string.IsNullOrEmpty(ba.guiName) &&
                        !IsSameVesselInteractionAction("__PART__", ba.name))
                        total++;
                }
            }
            if (p.Modules != null)
            {
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule pm = p.Modules[m];
                    if (pm == null || !pm.isEnabled || pm.Actions == null) continue;
                    for (int a = 0; a < pm.Actions.Count; a++)
                    {
                        BaseAction ba = pm.Actions[a];
                        if (ba != null && ba.active && !string.IsNullOrEmpty(ba.guiName)) total++;
                    }
                }
            }
            return total;
        }

        public static List<Part> GetCraftParts(ModuleSmartBlocks owner)
        {
            if (HighLogic.LoadedSceneIsEditor)
                return EditorLogic.fetch?.ship?.parts;
            return owner?.vessel?.parts;
        }

        public static void ResolvePartsForCurrentScene(ModuleSmartBlocks owner, PartTargetRef targetRef, List<Part> output)
        {
            output.Clear();
            if (owner == null || targetRef == null || !targetRef.HasTarget) return;

            List<Part> craftParts = GetCraftParts(owner);
            if (craftParts == null) return;

            bool useSym = targetRef.IncludeSymmetry && targetRef.SymmetryPartIds.Count > 1;
            int count = craftParts.Count;
            for (int i = 0; i < count; i++)
            {
                Part p = craftParts[i];
                if (p == null) continue;
                if (useSym)
                {
                    if (targetRef.SymmetryPartIds.Contains(p.persistentId))
                        output.Add(p);
                }
                else if (p.persistentId == targetRef.PrimaryPartId)
                {
                    output.Add(p);
                    break;
                }
            }
        }

        public static void CollectCraftResourceNames(ModuleSmartBlocks owner, PartTargetRef specificPart, List<string> output)
        {
            output.Clear();

            if (specificPart != null && specificPart.HasTarget)
            {
                List<Part> resolved = new List<Part>(4);
                ResolvePartsForCurrentScene(owner, specificPart, resolved);
                for (int i = 0; i < resolved.Count; i++)
                {
                    Part p = resolved[i];
                    if (p == null || p.Resources == null) continue;
                    for (int r = 0; r < p.Resources.Count; r++)
                    {
                        PartResource pr = p.Resources[r];
                        if (pr == null || pr.maxAmount <= 1e-6) continue;
                        string rn = pr.resourceName;
                        if (!string.IsNullOrEmpty(rn) && !output.Contains(rn))
                            output.Add(rn);
                    }
                }
                if (output.Count > 0)
                {
                    SortResourcesByPriority(output);
                    return;
                }
            }

            List<Part> craftParts = GetCraftParts(owner);
            if (craftParts != null)
            {
                int count = craftParts.Count;
                for (int i = 0; i < count; i++)
                {
                    Part p = craftParts[i];
                    if (p == null || p.Resources == null) continue;
                    int rCount = p.Resources.Count;
                    for (int r = 0; r < rCount; r++)
                    {
                        PartResource pr = p.Resources[r];
                        if (pr == null || pr.maxAmount <= 1e-6) continue;
                        string rn = pr.resourceName;
                        if (!string.IsNullOrEmpty(rn) && !output.Contains(rn))
                            output.Add(rn);
                    }
                }
            }

            if (output.Count == 0)
            {
                output.Add("LiquidFuel");
                output.Add("Oxidizer");
                output.Add("SolidFuel");
                output.Add("MonoPropellant");
                output.Add("ElectricCharge");
            }
            SortResourcesByPriority(output);
        }

        private static void SortResourcesByPriority(List<string> list)
        {
            list.Sort((a, b) =>
            {
                int pa = GetSortRank(a);
                int pb = GetSortRank(b);
                if (pa != pb) return pa.CompareTo(pb);
                return string.Compare(a, b, StringComparison.Ordinal);
            });
        }

        private static int GetSortRank(string name)
        {
            if (PrimaryFuelNames.Contains(name)) return 0;
            if (string.Equals(name, "ElectricCharge", StringComparison.Ordinal)) return 2;
            return 1;
        }

        private static bool ListsEqual(List<Part> a, List<Part> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }
    }
}
