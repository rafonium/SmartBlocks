using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SmartBlocks.Model
{
    /// <summary>
    /// Persistent reference to a picked part (and optionally its symmetry group).
    /// Resolves to direct Part object references cached per vessel structural revision (O(1) runtime lookup).
    /// </summary>
    public sealed class PartTargetRef
    {
        public uint PrimaryPartId;
        public readonly List<uint> SymmetryPartIds = new List<uint>(4);
        public bool IncludeSymmetry = true;
        public string CachedLabel = string.Empty;
        public int CachedStage = -1;

        // Runtime cached references (never serialized)
        [NonSerialized] public readonly List<Part> ResolvedParts = new List<Part>(4);
        [NonSerialized] public int ResolvedRev = -1;
        [NonSerialized] public Vessel ResolvedVessel;
        [NonSerialized] public bool WasEverPresentInFlight;

        public bool HasTarget => PrimaryPartId != 0;

        public void Clear()
        {
            PrimaryPartId = 0;
            SymmetryPartIds.Clear();
            CachedLabel = string.Empty;
            CachedStage = -1;
            InvalidateCache();
        }

        public void InvalidateCache()
        {
            ResolvedParts.Clear();
            ResolvedRev = -1;
            ResolvedVessel = null;
        }

        public void SetFromPart(Part part, bool includeSymmetry)
        {
            Clear();
            if (part == null) return;

            PrimaryPartId = part.persistentId;
            IncludeSymmetry = includeSymmetry;
            CachedStage = part.inverseStage;
            CachedLabel = BuildPartDisplayName(part);

            SymmetryPartIds.Add(part.persistentId);
            if (part.symmetryCounterparts != null)
            {
                int count = part.symmetryCounterparts.Count;
                for (int i = 0; i < count; i++)
                {
                    Part sym = part.symmetryCounterparts[i];
                    if (sym != null && sym.persistentId != 0 && sym.persistentId != PrimaryPartId)
                    {
                        SymmetryPartIds.Add(sym.persistentId);
                    }
                }
            }
        }

        /// <summary>
        /// Remaps PrimaryPartId and SymmetryPartIds when KSP regenerates persistentIds
        /// (craft load with orbital ID collision, craft merge, subassembly load, or Alt+Click copy).
        /// </summary>
        public bool RemapPersistentIds(Dictionary<uint, uint> changedIDs)
        {
            if (!HasTarget || changedIDs == null || changedIDs.Count == 0) return false;
            bool changed = false;

            if (changedIDs.TryGetValue(PrimaryPartId, out uint newPrimary) && newPrimary != 0 && newPrimary != PrimaryPartId)
            {
                PrimaryPartId = newPrimary;
                changed = true;
            }

            if (SymmetryPartIds.Count > 0)
            {
                for (int i = 0; i < SymmetryPartIds.Count; i++)
                {
                    uint oldId = SymmetryPartIds[i];
                    if (changedIDs.TryGetValue(oldId, out uint newId) && newId != 0 && newId != oldId)
                    {
                        SymmetryPartIds[i] = newId;
                        changed = true;
                    }
                }

                if (changed)
                {
                    // Deduplicate in-place while preserving order
                    for (int i = SymmetryPartIds.Count - 1; i >= 0; i--)
                    {
                        uint id = SymmetryPartIds[i];
                        bool dup = false;
                        for (int j = 0; j < i; j++)
                        {
                            if (SymmetryPartIds[j] == id)
                            {
                                dup = true;
                                break;
                            }
                        }
                        if (dup) SymmetryPartIds.RemoveAt(i);
                    }
                }
            }

            if (PrimaryPartId != 0 && !SymmetryPartIds.Contains(PrimaryPartId))
                SymmetryPartIds.Insert(0, PrimaryPartId);

            if (changed)
                InvalidateCache();

            return changed;
        }

        public bool RemapSinglePersistentId(uint oldId, uint newId)
        {
            if (!HasTarget || oldId == 0 || newId == 0 || oldId == newId) return false;
            bool changed = false;

            if (PrimaryPartId == oldId)
            {
                PrimaryPartId = newId;
                changed = true;
            }

            for (int i = SymmetryPartIds.Count - 1; i >= 0; i--)
            {
                if (SymmetryPartIds[i] == oldId)
                {
                    if (SymmetryPartIds.Contains(newId))
                        SymmetryPartIds.RemoveAt(i);
                    else
                        SymmetryPartIds[i] = newId;
                    changed = true;
                }
            }

            if (PrimaryPartId != 0 && !SymmetryPartIds.Contains(PrimaryPartId))
                SymmetryPartIds.Insert(0, PrimaryPartId);

            if (changed)
                InvalidateCache();

            return changed;
        }

        /// <summary>
        /// Synchronizes live symmetry counterparts, stage number, and label against the current craft.
        /// If PrimaryPartId was replaced during a symmetry edit/reattach, promotes any surviving symmetry
        /// partner to PrimaryPartId instead of losing the target.
        /// </summary>
        public bool SyncWithCraftParts(List<Part> craftParts)
        {
            if (!HasTarget || craftParts == null || craftParts.Count == 0) return false;

            Part anchor = null;
            int pCount = craftParts.Count;
            for (int i = 0; i < pCount; i++)
            {
                Part p = craftParts[i];
                if (p != null && p.persistentId == PrimaryPartId)
                {
                    anchor = p;
                    break;
                }
            }

            // Fallback: if the previously picked symmetry counterpart was destroyed/recreated,
            // promote any surviving symmetry counterpart to anchor so the target stays alive.
            if (anchor == null && SymmetryPartIds.Count > 1)
            {
                for (int i = 0; i < pCount && anchor == null; i++)
                {
                    Part p = craftParts[i];
                    if (p == null || p.persistentId == 0) continue;
                    if (SymmetryPartIds.Contains(p.persistentId))
                        anchor = p;
                }
            }

            if (anchor == null) return false;

            bool idsChanged = false;
            bool metaChanged = false;

            if (PrimaryPartId != anchor.persistentId)
            {
                PrimaryPartId = anchor.persistentId;
                idsChanged = true;
            }

            string newLabel = BuildPartDisplayName(anchor);
            if (!string.Equals(CachedLabel, newLabel, StringComparison.Ordinal))
            {
                CachedLabel = newLabel;
                metaChanged = true;
            }

            if (CachedStage != anchor.inverseStage)
            {
                CachedStage = anchor.inverseStage;
                metaChanged = true;
            }

            // Rebuild live symmetry list from anchor + its current counterparts
            int expectedCount = 1;
            if (anchor.symmetryCounterparts != null)
            {
                for (int i = 0; i < anchor.symmetryCounterparts.Count; i++)
                {
                    Part sym = anchor.symmetryCounterparts[i];
                    if (sym != null && sym.persistentId != 0 && sym.persistentId != PrimaryPartId)
                        expectedCount++;
                }
            }

            bool symMatches = SymmetryPartIds.Count == expectedCount && SymmetryPartIds.Contains(PrimaryPartId);
            if (symMatches && anchor.symmetryCounterparts != null)
            {
                for (int i = 0; i < anchor.symmetryCounterparts.Count; i++)
                {
                    Part sym = anchor.symmetryCounterparts[i];
                    if (sym != null && sym.persistentId != 0 && !SymmetryPartIds.Contains(sym.persistentId))
                    {
                        symMatches = false;
                        break;
                    }
                }
            }

            if (!symMatches)
            {
                SymmetryPartIds.Clear();
                SymmetryPartIds.Add(PrimaryPartId);
                if (anchor.symmetryCounterparts != null)
                {
                    for (int i = 0; i < anchor.symmetryCounterparts.Count; i++)
                    {
                        Part sym = anchor.symmetryCounterparts[i];
                        if (sym != null && sym.persistentId != 0 && sym.persistentId != PrimaryPartId && !SymmetryPartIds.Contains(sym.persistentId))
                            SymmetryPartIds.Add(sym.persistentId);
                    }
                }
                idsChanged = true;
            }

            if (idsChanged)
                InvalidateCache();

            return idsChanged || metaChanged;
        }

        public int TargetIdCount => IncludeSymmetry && SymmetryPartIds.Count > 1 ? SymmetryPartIds.Count : (PrimaryPartId != 0 ? 1 : 0);

        public static string BuildPartDisplayName(Part p)
        {
            if (p == null) return "None";
            string title = p.partInfo != null && !string.IsNullOrEmpty(p.partInfo.title)
                ? p.partInfo.title
                : p.name;
            if (title.Length > 26)
                title = title.Substring(0, 24) + "..";
            return title;
        }

        public PartTargetRef DeepClone()
        {
            var copy = new PartTargetRef
            {
                PrimaryPartId = PrimaryPartId,
                IncludeSymmetry = IncludeSymmetry,
                CachedLabel = CachedLabel,
                CachedStage = CachedStage
            };
            for (int i = 0; i < SymmetryPartIds.Count; i++)
                copy.SymmetryPartIds.Add(SymmetryPartIds[i]);
            return copy;
        }

        public void Save(ConfigNode parent, string nodeName)
        {
            if (PrimaryPartId == 0) return;
            ConfigNode n = parent.AddNode(nodeName);
            n.AddValue("primaryId", PrimaryPartId.ToString(CultureInfo.InvariantCulture));
            n.AddValue("includeSym", IncludeSymmetry ? "1" : "0");
            n.AddValue("label", CachedLabel ?? string.Empty);
            n.AddValue("stage", CachedStage.ToString(CultureInfo.InvariantCulture));
            if (SymmetryPartIds.Count > 1)
            {
                var sb = new StringBuilder(SymmetryPartIds.Count * 11);
                for (int i = 0; i < SymmetryPartIds.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(SymmetryPartIds[i].ToString(CultureInfo.InvariantCulture));
                }
                n.AddValue("symIds", sb.ToString());
            }
        }

        public void Load(ConfigNode parent, string nodeName)
        {
            Clear();
            ConfigNode n = parent.GetNode(nodeName);
            if (n == null) return;

            uint.TryParse(n.GetValue("primaryId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out PrimaryPartId);
            string inc = n.GetValue("includeSym");
            IncludeSymmetry = inc != "0";
            CachedLabel = n.GetValue("label") ?? string.Empty;
            int.TryParse(n.GetValue("stage"), NumberStyles.Integer, CultureInfo.InvariantCulture, out CachedStage);

            string symStr = n.GetValue("symIds");
            if (!string.IsNullOrEmpty(symStr))
            {
                string[] parts = symStr.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (uint.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) && id != 0)
                        SymmetryPartIds.Add(id);
                }
            }
            if (PrimaryPartId != 0 && SymmetryPartIds.Count == 0)
                SymmetryPartIds.Add(PrimaryPartId);
        }
    }

    public sealed class ConditionBlock
    {
        public ConditionType Type = ConditionType.Altitude;
        public CompareOp Compare = CompareOp.CrossUp;
        public double Threshold = 70.0;
        public int UnitIndex = 1; // e.g., km for Altitude, m/s for Speed, sec for Time
        public int SubMode;       // Enum-specific sub-mode (AltitudeMode, SpeedMode, OrbitMetric, ResourceScope, SrbMode, AtmoMode, FlightEventKind, SituationTarget, CommNetTarget, ProximitySource)
        public int SubMode2;      // Secondary sub-mode (ResourceTrigger, SrbScope)
        public int IntParam = 1;  // Channel 1..20, Stage #, AG 1..10, Target Program ID
        public string ResourceName = "LiquidFuel";
        public PartTargetRef TargetPart = new PartTargetRef();

        // Runtime cached / transient state (zero alloc in FixedUpdate)
        [NonSerialized] public int CachedResourceId;
        [NonSerialized] public bool HasCachedResourceId;
        [NonSerialized] public bool CachedResourceFound;
        [NonSerialized] public string CachedResourceNameKey;
        [NonSerialized] public bool HasPrevSample;
        [NonSerialized] public double PrevValue;
        [NonSerialized] public bool EventLatched;
        [NonSerialized] public int LastSeenCompletionCount;
        [NonSerialized] public bool LastResult;
        [NonSerialized] public double LastMeasuredValue;
        [NonSerialized] public bool LastSampleValid;
        [NonSerialized] public string UiTextBuffer; // Cached numeric input buffer for IMGUI

        public static ConditionBlock CreateDefault(ConditionType type)
        {
            var c = new ConditionBlock { Type = type };
            switch (type)
            {
                case ConditionType.Altitude:
                    c.SubMode = (int)AltitudeMode.AGL;
                    c.Compare = CompareOp.CrossUp;
                    c.Threshold = 70.0;
                    c.UnitIndex = (int)DistanceUnit.Kilometers;
                    break;
                case ConditionType.Speed:
                    c.SubMode = (int)SpeedMode.Surface;
                    c.Compare = CompareOp.CrossUp;
                    c.Threshold = 250.0;
                    c.UnitIndex = (int)SpeedUnit.MetersPerSec;
                    break;
                case ConditionType.Orbit:
                    c.SubMode = (int)OrbitMetric.Apoapsis;
                    c.Compare = CompareOp.CrossUp;
                    c.Threshold = 200.0;
                    c.UnitIndex = (int)DistanceUnit.Kilometers;
                    break;
                case ConditionType.Resource:
                    c.SubMode = (int)ResourceScope.ActiveStage;
                    c.SubMode2 = (int)ResourceTrigger.Empty;
                    c.ResourceName = "LiquidFuel";
                    c.Threshold = 1.0;
                    break;
                case ConditionType.SRBMonitor:
                    c.SubMode = (int)SrbMode.FlameoutOrEmpty;
                    c.SubMode2 = (int)SrbScope.ActiveStage;
                    c.Threshold = 5.0;
                    break;
                case ConditionType.Atmosphere:
                    c.SubMode = (int)AtmoMode.InVacuum;
                    c.Threshold = 10.0;
                    break;
                case ConditionType.FlightEvent:
                    c.SubMode = (int)FlightEventKind.OnStageActivated;
                    c.IntParam = 1;
                    c.Threshold = 10.0;
                    c.UnitIndex = (int)TimeUnit.Seconds;
                    break;
                case ConditionType.VesselSituation:
                    c.SubMode = (int)SituationTarget.Orbiting;
                    break;
                case ConditionType.CommNet:
                    c.SubMode = (int)CommNetTarget.TotalSignalLoss;
                    break;
                case ConditionType.Proximity:
                    c.SubMode = (int)ProximitySource.RadioChannel;
                    c.Compare = CompareOp.CrossDown;
                    c.IntParam = 1;
                    c.Threshold = 100.0;
                    c.UnitIndex = (int)DistanceUnit.Meters;
                    break;
                case ConditionType.RadioSignal:
                    c.IntParam = 1;
                    break;
                case ConditionType.ProgramFinished:
                    c.IntParam = 0;
                    break;
            }
            c.SyncUiTextBuffer();
            return c;
        }

        public void SyncUiTextBuffer()
        {
            UiTextBuffer = Threshold.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public void ResetRuntime()
        {
            HasPrevSample = false;
            PrevValue = 0.0;
            EventLatched = false;
            LastResult = false;
            LastMeasuredValue = 0.0;
            LastSampleValid = false;
            TargetPart.WasEverPresentInFlight = false;
        }

        public void InvalidateResourceCache()
        {
            HasCachedResourceId = false;
            CachedResourceFound = false;
            CachedResourceId = 0;
            CachedResourceNameKey = null;
        }

        /// <summary>
        /// Resolves KSP's signed 32-bit PartResourceDefinition.id (which is string.GetHashCode()
        /// and can legitimately be negative, e.g. LqdHydrogen = -1154601244).
        /// </summary>
        public bool TryGetResourceId(out int resourceId)
        {
            if (HasCachedResourceId && string.Equals(CachedResourceNameKey, ResourceName, StringComparison.Ordinal))
            {
                resourceId = CachedResourceId;
                return CachedResourceFound;
            }

            CachedResourceNameKey = ResourceName;
            if (PartResourceLibrary.Instance != null && !string.IsNullOrEmpty(ResourceName))
            {
                PartResourceDefinition def = PartResourceLibrary.Instance.GetDefinition(ResourceName);
                if (def != null)
                {
                    CachedResourceId = def.id;
                    CachedResourceFound = true;
                    HasCachedResourceId = true;
                    resourceId = CachedResourceId;
                    return true;
                }
                // Library is ready but definition not found: cache miss for this name
                CachedResourceId = 0;
                CachedResourceFound = false;
                HasCachedResourceId = true;
                resourceId = 0;
                return false;
            }

            // Library not yet initialized: do not cache failure permanently
            HasCachedResourceId = false;
            CachedResourceFound = false;
            CachedResourceId = 0;
            resourceId = 0;
            return false;
        }

        public ConditionBlock DeepClone()
        {
            var copy = new ConditionBlock
            {
                Type = Type,
                Compare = Compare,
                Threshold = Threshold,
                UnitIndex = UnitIndex,
                SubMode = SubMode,
                SubMode2 = SubMode2,
                IntParam = IntParam,
                ResourceName = ResourceName,
                TargetPart = TargetPart.DeepClone()
            };
            copy.SyncUiTextBuffer();
            return copy;
        }

        public void Save(ConfigNode parent)
        {
            ConfigNode n = parent.AddNode("CONDITION");
            n.AddValue("type", ((int)Type).ToString(CultureInfo.InvariantCulture));
            n.AddValue("cmp", ((int)Compare).ToString(CultureInfo.InvariantCulture));
            n.AddValue("val", Threshold.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("unit", UnitIndex.ToString(CultureInfo.InvariantCulture));
            n.AddValue("sub", SubMode.ToString(CultureInfo.InvariantCulture));
            n.AddValue("sub2", SubMode2.ToString(CultureInfo.InvariantCulture));
            n.AddValue("ip", IntParam.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(ResourceName))
                n.AddValue("res", ResourceName);
            TargetPart.Save(n, "PART_REF");
        }

        public static ConditionBlock Load(ConfigNode n)
        {
            var c = new ConditionBlock();
            if (int.TryParse(n.GetValue("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t))
                c.Type = (ConditionType)t;
            if (int.TryParse(n.GetValue("cmp"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cmp))
                c.Compare = (CompareOp)cmp;
            double.TryParse(n.GetValue("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out c.Threshold);
            int.TryParse(n.GetValue("unit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out c.UnitIndex);
            int.TryParse(n.GetValue("sub"), NumberStyles.Integer, CultureInfo.InvariantCulture, out c.SubMode);
            int.TryParse(n.GetValue("sub2"), NumberStyles.Integer, CultureInfo.InvariantCulture, out c.SubMode2);
            int.TryParse(n.GetValue("ip"), NumberStyles.Integer, CultureInfo.InvariantCulture, out c.IntParam);
            string res = n.GetValue("res");
            if (!string.IsNullOrEmpty(res))
                c.ResourceName = res;
            c.TargetPart.Load(n, "PART_REF");
            c.SyncUiTextBuffer();
            return c;
        }
    }

    public sealed class ActionBlock
    {
        public ActionType Type = ActionType.Stage;
        public int IntParam;          // AG target, SAS mode, Radio Ch (1..20), Target Program ID, PartFuelFlowOp, or PartAction module ordinal
        public int SubMode;           // AG op, RadioCommandMode, ControlProgramOp, AlertMode, or KSPActionType (0=Act, 1=Deact, 2=Toggle)
        public float FloatParam;      // Throttle (0..100) or Remote AG index (0..15) / Remote Throttle (0..100)
        public string TextParam = string.Empty;
        public string ActionModuleName = string.Empty;
        public string ActionName = string.Empty;
        public string ActionGuiName = string.Empty;
        public PartTargetRef TargetPart = new PartTargetRef();

        [NonSerialized] public string UiFloatBuffer;

        public static ActionBlock CreateDefault(ActionType type)
        {
            var a = new ActionBlock { Type = type };
            switch (type)
            {
                case ActionType.Stage:
                    break;
                case ActionType.ActionGroup:
                    a.IntParam = (int)ActionGroupTarget.Custom01;
                    a.SubMode = (int)ActionGroupOp.Activate;
                    break;
                case ActionType.Throttle:
                    a.FloatParam = 0f;
                    break;
                case ActionType.SASMode:
                    a.IntParam = (int)SasModeTarget.Prograde;
                    break;
                case ActionType.PartFuelFlow:
                    a.IntParam = (int)PartFuelFlowOp.LockFlow;
                    break;
                case ActionType.SendRadio:
                    a.IntParam = 1;
                    a.SubMode = (int)RadioCommandMode.SignalOnly;
                    a.FloatParam = 0f;
                    break;
                case ActionType.StopTimeWarp:
                    break;
                case ActionType.ControlProgram:
                    a.IntParam = 0;
                    a.SubMode = (int)ControlProgramOp.Enable;
                    break;
                case ActionType.Alert:
                    a.SubMode = (int)AlertMode.BeepAndMessage;
                    a.TextParam = "Program executed";
                    break;
                case ActionType.PartAction:
                    a.IntParam = 0;
                    a.SubMode = 0; // KSPActionType.Activate
                    break;
            }
            a.SyncUiFloatBuffer();
            return a;
        }

        public void SyncUiFloatBuffer()
        {
            UiFloatBuffer = FloatParam.ToString("0.#", CultureInfo.InvariantCulture);
        }

        public ActionBlock DeepClone()
        {
            var copy = new ActionBlock
            {
                Type = Type,
                IntParam = IntParam,
                SubMode = SubMode,
                FloatParam = FloatParam,
                TextParam = TextParam ?? string.Empty,
                ActionModuleName = ActionModuleName ?? string.Empty,
                ActionName = ActionName ?? string.Empty,
                ActionGuiName = ActionGuiName ?? string.Empty,
                TargetPart = TargetPart.DeepClone()
            };
            copy.SyncUiFloatBuffer();
            return copy;
        }

        public void Save(ConfigNode parent)
        {
            ConfigNode n = parent.AddNode("ACTION");
            n.AddValue("type", ((int)Type).ToString(CultureInfo.InvariantCulture));
            n.AddValue("ip", IntParam.ToString(CultureInfo.InvariantCulture));
            n.AddValue("sub", SubMode.ToString(CultureInfo.InvariantCulture));
            n.AddValue("fp", FloatParam.ToString("R", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(TextParam))
                n.AddValue("txt", TextParam);
            if (!string.IsNullOrEmpty(ActionModuleName))
                n.AddValue("amod", ActionModuleName);
            if (!string.IsNullOrEmpty(ActionName))
                n.AddValue("aname", ActionName);
            if (!string.IsNullOrEmpty(ActionGuiName))
                n.AddValue("agui", ActionGuiName);
            TargetPart.Save(n, "PART_REF");
        }

        public static ActionBlock Load(ConfigNode n)
        {
            var a = new ActionBlock();
            if (int.TryParse(n.GetValue("type"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t))
                a.Type = (ActionType)t;
            int.TryParse(n.GetValue("ip"), NumberStyles.Integer, CultureInfo.InvariantCulture, out a.IntParam);
            int.TryParse(n.GetValue("sub"), NumberStyles.Integer, CultureInfo.InvariantCulture, out a.SubMode);
            float.TryParse(n.GetValue("fp"), NumberStyles.Float, CultureInfo.InvariantCulture, out a.FloatParam);
            a.TextParam = n.GetValue("txt") ?? string.Empty;
            a.ActionModuleName = n.GetValue("amod") ?? string.Empty;
            a.ActionName = n.GetValue("aname") ?? string.Empty;
            a.ActionGuiName = n.GetValue("agui") ?? string.Empty;
            a.TargetPart.Load(n, "PART_REF");
            a.SyncUiFloatBuffer();
            return a;
        }
    }

    public sealed class BlockProgram
    {
        public int Id;
        public string Name = "New Program";
        public bool Enabled = true;
        public ConditionMatchMode MatchMode = ConditionMatchMode.All;
        public ProgramExecutionMode ExecutionMode = ProgramExecutionMode.Once;
        public bool CancelDelayIfFalse;
        public bool AutoStopWarp = true;

        public double DelayValue;
        public TimeUnit DelayUnit = TimeUnit.Seconds;

        public readonly List<ConditionBlock> Conditions = new List<ConditionBlock>(4);
        public readonly List<ActionBlock> Actions = new List<ActionBlock>(4);

        // Runtime execution state (persisted across F5/F9 quicksaves)
        public ProgramState State = ProgramState.Armed;
        public double DelayStartUT;
        public double DelayEndUT;
        public int CompletionCounter;

        [NonSerialized] public string UiDelayBuffer = "0";

        public double DelaySeconds => DelayValue <= 0.0 ? 0.0 : (DelayUnit == TimeUnit.Minutes ? DelayValue * 60.0 : DelayValue);

        public void SyncUiBuffers()
        {
            UiDelayBuffer = DelayValue.ToString("0.###", CultureInfo.InvariantCulture);
            for (int i = 0; i < Conditions.Count; i++)
                Conditions[i].SyncUiTextBuffer();
            for (int i = 0; i < Actions.Count; i++)
                Actions[i].SyncUiFloatBuffer();
        }

        public void ResetRuntime()
        {
            State = Enabled ? ProgramState.Armed : ProgramState.Disabled;
            DelayStartUT = 0.0;
            DelayEndUT = 0.0;
            for (int i = 0; i < Conditions.Count; i++)
                Conditions[i].ResetRuntime();
        }

        public void SetEnabled(bool enabled)
        {
            Enabled = enabled;
            if (!enabled)
            {
                State = ProgramState.Disabled;
                DelayStartUT = 0.0;
                DelayEndUT = 0.0;
            }
            else if (State == ProgramState.Disabled)
            {
                State = ProgramState.Armed;
                for (int i = 0; i < Conditions.Count; i++)
                    Conditions[i].ResetRuntime();
            }
        }

        public bool IsRunnable => Enabled && (State == ProgramState.Armed || State == ProgramState.Delaying || State == ProgramState.WaitingReset || State == ProgramState.WaitingUnpack);

        public BlockProgram DeepClone(int newId)
        {
            var copy = new BlockProgram
            {
                Id = newId,
                Name = Name,
                Enabled = Enabled,
                MatchMode = MatchMode,
                ExecutionMode = ExecutionMode,
                CancelDelayIfFalse = CancelDelayIfFalse,
                AutoStopWarp = AutoStopWarp,
                DelayValue = DelayValue,
                DelayUnit = DelayUnit,
                State = Enabled ? ProgramState.Armed : ProgramState.Disabled
            };
            for (int i = 0; i < Conditions.Count; i++)
                copy.Conditions.Add(Conditions[i].DeepClone());
            for (int i = 0; i < Actions.Count; i++)
                copy.Actions.Add(Actions[i].DeepClone());
            copy.SyncUiBuffers();
            return copy;
        }

        public void Save(ConfigNode parent)
        {
            ConfigNode n = parent.AddNode("PROGRAM");
            n.AddValue("id", Id.ToString(CultureInfo.InvariantCulture));
            n.AddValue("name", Name ?? "Program");
            n.AddValue("en", Enabled ? "1" : "0");
            n.AddValue("mm", ((int)MatchMode).ToString(CultureInfo.InvariantCulture));
            n.AddValue("em", ((int)ExecutionMode).ToString(CultureInfo.InvariantCulture));
            n.AddValue("cdf", CancelDelayIfFalse ? "1" : "0");
            n.AddValue("asw", AutoStopWarp ? "1" : "0");
            n.AddValue("dval", DelayValue.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("dunit", ((int)DelayUnit).ToString(CultureInfo.InvariantCulture));
            n.AddValue("st", ((int)State).ToString(CultureInfo.InvariantCulture));
            if (State == ProgramState.Delaying)
            {
                n.AddValue("dsut", DelayStartUT.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("deut", DelayEndUT.ToString("R", CultureInfo.InvariantCulture));
            }
            if (CompletionCounter != 0)
                n.AddValue("cc", CompletionCounter.ToString(CultureInfo.InvariantCulture));

            for (int i = 0; i < Conditions.Count; i++)
                Conditions[i].Save(n);
            for (int i = 0; i < Actions.Count; i++)
                Actions[i].Save(n);
        }

        public static BlockProgram Load(ConfigNode n)
        {
            var p = new BlockProgram();
            int.TryParse(n.GetValue("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out p.Id);
            p.Name = n.GetValue("name") ?? "Program";
            p.Enabled = n.GetValue("en") != "0";
            if (int.TryParse(n.GetValue("mm"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mm))
                p.MatchMode = (ConditionMatchMode)mm;
            if (int.TryParse(n.GetValue("em"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int em))
                p.ExecutionMode = (ProgramExecutionMode)em;
            p.CancelDelayIfFalse = n.GetValue("cdf") == "1";
            p.AutoStopWarp = n.GetValue("asw") != "0";
            double.TryParse(n.GetValue("dval"), NumberStyles.Float, CultureInfo.InvariantCulture, out p.DelayValue);
            if (int.TryParse(n.GetValue("dunit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int du))
                p.DelayUnit = (TimeUnit)du;
            if (int.TryParse(n.GetValue("st"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int st))
                p.State = (ProgramState)st;
            else
                p.State = p.Enabled ? ProgramState.Armed : ProgramState.Disabled;
            double.TryParse(n.GetValue("dsut"), NumberStyles.Float, CultureInfo.InvariantCulture, out p.DelayStartUT);
            double.TryParse(n.GetValue("deut"), NumberStyles.Float, CultureInfo.InvariantCulture, out p.DelayEndUT);
            int.TryParse(n.GetValue("cc"), NumberStyles.Integer, CultureInfo.InvariantCulture, out p.CompletionCounter);

            ConfigNode[] condNodes = n.GetNodes("CONDITION");
            for (int i = 0; i < condNodes.Length; i++)
                p.Conditions.Add(ConditionBlock.Load(condNodes[i]));

            ConfigNode[] actNodes = n.GetNodes("ACTION");
            for (int i = 0; i < actNodes.Length; i++)
                p.Actions.Add(ActionBlock.Load(actNodes[i]));

            p.SyncUiBuffers();
            return p;
        }

        public static BlockProgram CreateTemplate(int id, string templateKey)
        {
            var p = new BlockProgram { Id = id, Enabled = true, State = ProgramState.Armed };
            switch (templateKey)
            {
                case "autostage":
                    p.Name = "Auto-Stage Empty";
                    var c1 = ConditionBlock.CreateDefault(ConditionType.Resource);
                    c1.SubMode = (int)ResourceScope.ActiveStage;
                    c1.SubMode2 = (int)ResourceTrigger.Empty;
                    c1.ResourceName = "LiquidFuel";
                    p.Conditions.Add(c1);
                    p.DelayValue = 0.5;
                    p.Actions.Add(ActionBlock.CreateDefault(ActionType.Stage));
                    break;

                case "fairing":
                    p.Name = "Auto Fairing / Space";
                    var c2 = ConditionBlock.CreateDefault(ConditionType.Atmosphere);
                    c2.SubMode = (int)AtmoMode.InVacuum;
                    p.Conditions.Add(c2);
                    p.DelayValue = 1.0;
                    var a2 = ActionBlock.CreateDefault(ActionType.ActionGroup);
                    a2.IntParam = (int)ActionGroupTarget.Custom01;
                    a2.SubMode = (int)ActionGroupOp.Activate;
                    p.Actions.Add(a2);
                    break;

                case "chute":
                    p.Name = "Descent Chute 2km";
                    var c3 = ConditionBlock.CreateDefault(ConditionType.Altitude);
                    c3.SubMode = (int)AltitudeMode.AGL;
                    c3.Compare = CompareOp.CrossDown;
                    c3.Threshold = 2000.0;
                    c3.UnitIndex = (int)DistanceUnit.Meters;
                    p.Conditions.Add(c3);
                    p.DelayValue = 0.0;
                    var a3 = ActionBlock.CreateDefault(ActionType.ActionGroup);
                    a3.IntParam = (int)ActionGroupTarget.Custom02;
                    a3.SubMode = (int)ActionGroupOp.Activate;
                    p.Actions.Add(a3);
                    break;

                case "ec_low":
                    p.Name = "Low EC -> AG3";
                    p.ExecutionMode = ProgramExecutionMode.AutoReset;
                    var c4 = ConditionBlock.CreateDefault(ConditionType.Resource);
                    c4.SubMode = (int)ResourceScope.EntireVessel;
                    c4.SubMode2 = (int)ResourceTrigger.DrainingBelow;
                    c4.ResourceName = "ElectricCharge";
                    c4.Threshold = 20.0;
                    p.Conditions.Add(c4);
                    var a4 = ActionBlock.CreateDefault(ActionType.ActionGroup);
                    a4.IntParam = (int)ActionGroupTarget.Custom03;
                    a4.SubMode = (int)ActionGroupOp.Activate;
                    p.Actions.Add(a4);
                    break;

                case "booster":
                    p.Name = "Booster Recovery";
                    var c5 = ConditionBlock.CreateDefault(ConditionType.FlightEvent);
                    c5.SubMode = (int)FlightEventKind.OnVesselSplit;
                    p.Conditions.Add(c5);
                    p.DelayValue = 2.0;
                    var a5 = ActionBlock.CreateDefault(ActionType.SASMode);
                    a5.IntParam = (int)SasModeTarget.Retrograde;
                    p.Actions.Add(a5);
                    break;

                default:
                    p.Name = "Program " + id;
                    p.DelayValue = 0.0;
                    break;
            }
            p.SyncUiBuffers();
            return p;
        }
    }
}
