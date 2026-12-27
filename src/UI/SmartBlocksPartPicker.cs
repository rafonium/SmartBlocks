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
                bool keepSym = picked.symmetryCounterparts != null && picked.symmetryCounterparts.Count > 0;
                _targetRef.SetFromPart(picked, keepSym);
                _ownerModule.NotifyProgramsChanged();
                Action<Part> cb = _onPickedCallback;
                CancelPick(immediateUnlock: false);
                cb?.Invoke(picked);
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

        public static bool HasAnyAvailableAction(Part p)
        {
            if (p == null) return false;
            if (p.Actions != null)
            {
                for (int i = 0; i < p.Actions.Count; i++)
                {
                    BaseAction ba = p.Actions[i];
                    if (ba != null && ba.active && !string.IsNullOrEmpty(ba.guiName))
                        return true;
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
                        if (ba != null && ba.active && !string.IsNullOrEmpty(ba.guiName))
                            return true;
                    }
                }
            }
            return false;
        }

        public static void CollectPartActions(Part p, List<PartActionOption> output)
        {
            output.Clear();
            if (p == null) return;

            if (p.Actions != null)
            {
                for (int i = 0; i < p.Actions.Count; i++)
                {
                    BaseAction ba = p.Actions[i];
                    if (ba == null || !ba.active || string.IsNullOrEmpty(ba.guiName)) continue;
                    output.Add(new PartActionOption
                    {
                        ModuleName = "__PART__",
                        ModuleOrdinal = 0,
                        ActionName = ba.name,
                        GuiName = ba.guiName,
                        DisplayLabel = ba.guiName
                    });
                }
            }

            if (p.Modules != null)
            {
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
                            DisplayLabel = disp
                        });
                    }
                }
            }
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
                    if (ba != null && ba.active && !string.IsNullOrEmpty(ba.guiName)) total++;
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
