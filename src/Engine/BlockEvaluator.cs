using System;
using System.Collections.Generic;
using KSP.UI.Screens;
using SmartBlocks.Model;
using UnityEngine;

namespace SmartBlocks.Engine
{
    /// <summary>
    /// Zero-allocation evaluator for IF condition blocks and executor for THEN action blocks.
    /// </summary>
    public static class BlockEvaluator
    {
        private const double EmptyAmountTolerance = 1e-5; // Absorbs IEEE-754 floating-point dust at 0 units without triggering early on large tanks

        // Procedural shared beep AudioClip (generated once, zero external asset & zero component leak)
        private static AudioClip _beepClip;
        private static AudioSource _beepSource;
        private static readonly List<Part> _inactiveStageScratch = new List<Part>(32);

        public static bool EvaluateProgramConditions(
            ModuleSmartBlocks owner,
            BlockProgram program,
            VesselTelemetryCache tel)
        {
            int count = program.Conditions.Count;
            if (count == 0) return false;

            bool allTrue = true;
            bool anyTrue = false;

            // Always evaluate every condition so edge-crossing PrevValue stays synchronized
            for (int i = 0; i < count; i++)
            {
                ConditionBlock cond = program.Conditions[i];
                bool res = EvaluateCondition(owner, cond, tel);
                cond.LastResult = res;
                if (res) anyTrue = true;
                else allTrue = false;
            }

            return program.MatchMode == ConditionMatchMode.All ? allTrue : anyTrue;
        }

        public static bool EvaluateCondition(
            ModuleSmartBlocks owner,
            ConditionBlock c,
            VesselTelemetryCache tel)
        {
            switch (c.Type)
            {
                case ConditionType.Altitude:
                {
                    double val = ((AltitudeMode)c.SubMode == AltitudeMode.AGL) ? tel.Agl : tel.Asl;
                    double target = ((DistanceUnit)c.UnitIndex == DistanceUnit.Kilometers) ? c.Threshold * 1000.0 : c.Threshold;
                    c.LastMeasuredValue = val;
                    c.LastSampleValid = true;
                    return EvalNumeric(c, val, target);
                }

                case ConditionType.Speed:
                {
                    double val;
                    switch ((SpeedMode)c.SubMode)
                    {
                        case SpeedMode.Vertical: val = tel.VerticalSpeed; break;
                        case SpeedMode.Horizontal: val = tel.HorizontalSpeed; break;
                        case SpeedMode.Orbital: val = tel.OrbitalSpeed; break;
                        default: val = tel.SurfaceSpeed; break;
                    }
                    double target = ((SpeedUnit)c.UnitIndex == SpeedUnit.KilometersPerSec) ? c.Threshold * 1000.0 : c.Threshold;
                    c.LastMeasuredValue = val;
                    c.LastSampleValid = true;
                    return EvalNumeric(c, val, target);
                }

                case ConditionType.Orbit:
                {
                    OrbitMetric metric = (OrbitMetric)c.SubMode;
                    double val;
                    double target;
                    if (metric == OrbitMetric.TimeToApoapsis || metric == OrbitMetric.TimeToPeriapsis)
                    {
                        val = (metric == OrbitMetric.TimeToApoapsis) ? tel.TimeToAp : tel.TimeToPe;
                        target = ((TimeUnit)c.UnitIndex == TimeUnit.Minutes) ? c.Threshold * 60.0 : c.Threshold;
                    }
                    else
                    {
                        val = (metric == OrbitMetric.Apoapsis) ? tel.Apoapsis : tel.Periapsis;
                        target = ((DistanceUnit)c.UnitIndex == DistanceUnit.Kilometers) ? c.Threshold * 1000.0 : c.Threshold;
                    }
                    c.LastMeasuredValue = val;
                    c.LastSampleValid = true;
                    return EvalNumeric(c, val, target);
                }

                case ConditionType.Resource:
                    return EvalResource(c, tel);

                case ConditionType.SRBMonitor:
                    return EvalSrb(c, tel);

                case ConditionType.Atmosphere:
                {
                    c.LastMeasuredValue = tel.DynPressurekPa;
                    c.LastSampleValid = true;
                    switch ((AtmoMode)c.SubMode)
                    {
                        case AtmoMode.InVacuum: return !tel.InAtmosphere;
                        case AtmoMode.InAtmosphere: return tel.InAtmosphere;
                        case AtmoMode.DynPressureAbove: return tel.DynPressurekPa > c.Threshold;
                        case AtmoMode.DynPressureBelow: return tel.DynPressurekPa < c.Threshold;
                        default: return false;
                    }
                }

                case ConditionType.FlightEvent:
                    return EvalFlightEvent(c, tel);

                case ConditionType.VesselSituation:
                    return EvalSituation((SituationTarget)c.SubMode, tel.Situation);

                case ConditionType.CommNet:
                {
                    switch ((CommNetTarget)c.SubMode)
                    {
                        case CommNetTarget.ConnectedHome: return tel.CommConnectedHome;
                        case CommNetTarget.KscLinkLost: return !tel.CommConnectedHome;
                        case CommNetTarget.TotalSignalLoss: return !tel.CommConnected;
                        case CommNetTarget.AnySignalConnected: return tel.CommConnected;
                        default: return false;
                    }
                }

                case ConditionType.Proximity:
                    return EvalProximity(owner, c, tel);

                case ConditionType.RadioSignal:
                    return c.EventLatched;

                case ConditionType.ProgramFinished:
                {
                    BlockProgram targetProg = owner.FindProgramById(c.IntParam);
                    if (targetProg == null) return false;
                    if (targetProg.CompletionCounter > c.LastSeenCompletionCount)
                    {
                        c.LastSeenCompletionCount = targetProg.CompletionCounter;
                        c.EventLatched = true;
                    }
                    return c.EventLatched;
                }

                default:
                    return false;
            }
        }

        private static bool EvalNumeric(ConditionBlock c, double current, double target)
        {
            bool result;
            switch (c.Compare)
            {
                case CompareOp.Above:
                    result = current > target;
                    break;
                case CompareOp.Below:
                    result = current < target;
                    break;
                case CompareOp.CrossUp:
                    result = c.HasPrevSample && c.PrevValue <= target && current > target;
                    break;
                case CompareOp.CrossDown:
                    result = c.HasPrevSample && c.PrevValue >= target && current < target;
                    break;
                case CompareOp.CrossEither:
                    result = c.HasPrevSample &&
                             ((c.PrevValue <= target && current > target) ||
                              (c.PrevValue >= target && current < target));
                    break;
                default:
                    result = false;
                    break;
            }

            c.PrevValue = current;
            c.HasPrevSample = true;
            return result;
        }

        private static bool EvalResource(ConditionBlock c, VesselTelemetryCache tel)
        {
            if (!c.TryGetResourceId(out int resId))
            {
                c.LastSampleValid = false;
                return false;
            }

            double amount = 0.0;
            double maxAmount = 0.0;
            ResourceScope scope = (ResourceScope)c.SubMode;

            if (scope == ResourceScope.SpecificPart)
            {
                if (!c.TargetPart.HasTarget)
                {
                    c.LastSampleValid = false;
                    return false;
                }
                tel.ResolvePartTarget(c.TargetPart);
                List<Part> parts = c.TargetPart.ResolvedParts;
                int pCount = parts.Count;
                if (pCount == 0)
                {
                    c.LastSampleValid = false;
                    return false;
                }

                for (int i = 0; i < pCount; i++)
                {
                    Part p = parts[i];
                    if (p == null) continue;
                    PartResource pr = p.Resources.Get(resId);
                    if (pr != null && pr.maxAmount > 1e-6)
                    {
                        amount += pr.amount;
                        maxAmount += pr.maxAmount;
                    }
                }
            }
            else if (scope == ResourceScope.ActiveStage)
            {
                tel.GetActiveStageResource(resId, out amount, out maxAmount);
            }
            else
            {
                tel.GetVesselResource(resId, out amount, out maxAmount);
            }

            if (maxAmount <= 1e-6)
            {
                c.LastSampleValid = false;
                return false;
            }

            double pct = amount <= EmptyAmountTolerance ? 0.0 : (amount / maxAmount) * 100.0;
            c.LastMeasuredValue = pct;
            c.LastSampleValid = true;
            ResourceTrigger trig = (ResourceTrigger)c.SubMode2;
            bool result;

            switch (trig)
            {
                case ResourceTrigger.Empty:
                    result = pct <= 0.0;
                    break;
                case ResourceTrigger.BelowPercent:
                    result = pct <= c.Threshold;
                    break;
                case ResourceTrigger.AbovePercent:
                    result = pct >= c.Threshold;
                    break;
                case ResourceTrigger.DrainingBelow:
                    result = c.HasPrevSample && c.PrevValue > c.Threshold && pct <= c.Threshold;
                    break;
                case ResourceTrigger.FillingAbove:
                    result = c.HasPrevSample && c.PrevValue < c.Threshold && pct >= c.Threshold;
                    break;
                default:
                    result = false;
                    break;
            }

            c.PrevValue = pct;
            c.HasPrevSample = true;
            return result;
        }

        private static bool EvalSrb(ConditionBlock c, VesselTelemetryCache tel)
        {
            SrbScope scope = (SrbScope)c.SubMode2;
            SrbMode mode = (SrbMode)c.SubMode;
            double g = tel.LocalGravity;

            if (scope == SrbScope.SpecificPart)
            {
                if (!c.TargetPart.HasTarget) return false;
                tel.ResolvePartTarget(c.TargetPart);
                List<Part> parts = c.TargetPart.ResolvedParts;
                int pCount = parts.Count;
                if (pCount == 0) return false;

                for (int i = 0; i < pCount; i++)
                {
                    Part p = parts[i];
                    if (p == null) continue;
                    int modCount = p.Modules.Count;
                    for (int m = 0; m < modCount; m++)
                    {
                        if (p.Modules[m] is ModuleEngines eng && CheckSingleSrb(eng, mode, c.Threshold, g))
                            return true;
                    }
                }
                return false;
            }

            // Active Stage SRB scan (uses pre-cached SrbEngines list, zero allocations)
            List<ModuleEngines> srbs = tel.SrbEngines;
            int srbCount = srbs.Count;
            for (int i = 0; i < srbCount; i++)
            {
                ModuleEngines eng = srbs[i];
                if (eng == null || eng.part == null) continue;
                if (!eng.EngineIgnited && eng.part.inverseStage < tel.CurrentStage) continue;
                if (CheckSingleSrb(eng, mode, c.Threshold, g))
                    return true;
            }
            return false;
        }

        private static bool CheckSingleSrb(ModuleEngines eng, SrbMode mode, double thresholdPct, double localGravity)
        {
            // Never fire before the SRB has been ignited
            if (!eng.EngineIgnited) return false;

            switch (mode)
            {
                case SrbMode.FlameoutOrEmpty:
                    return eng.flameout || !eng.isOperational || eng.finalThrust <= 0.01f;

                case SrbMode.ThrustBelowWeight:
                {
                    if (eng.flameout || !eng.isOperational) return true;
                    double massTons = eng.part.mass + eng.part.GetResourceMass();
                    double weightKn = massTons * localGravity;
                    return eng.finalThrust <= weightKn;
                }

                case SrbMode.ThrustBelowPercent:
                {
                    if (eng.flameout || !eng.isOperational) return true;
                    float maxT = eng.maxThrust;
                    if (maxT <= 0.001f) return true;
                    return (eng.finalThrust / maxT) * 100.0 <= thresholdPct;
                }

                default:
                    return false;
            }
        }

        private static bool EvalFlightEvent(ConditionBlock c, VesselTelemetryCache tel)
        {
            FlightEventKind kind = (FlightEventKind)c.SubMode;
            switch (kind)
            {
                case FlightEventKind.OnStageActivated:
                case FlightEventKind.OnActionGroupTriggered:
                case FlightEventKind.OnVesselSplit:
                    return c.EventLatched;

                case FlightEventKind.OnStageNumberReached:
                    return tel.CurrentStage == c.IntParam;

                case FlightEventKind.OnPartDetached:
                {
                    if (!c.TargetPart.HasTarget) return false;
                    tel.ResolvePartTarget(c.TargetPart);
                    // Triggers once the part was confirmed on this vessel and is now absent
                    return c.TargetPart.WasEverPresentInFlight && c.TargetPart.ResolvedParts.Count == 0;
                }

                case FlightEventKind.OnMissionTimeReached:
                {
                    double targetSec = ((TimeUnit)c.UnitIndex == TimeUnit.Minutes) ? c.Threshold * 60.0 : c.Threshold;
                    return tel.MissionTime >= targetSec;
                }

                default:
                    return false;
            }
        }

        private static bool EvalSituation(SituationTarget target, Vessel.Situations sit)
        {
            switch (target)
            {
                case SituationTarget.Prelaunch: return sit == Vessel.Situations.PRELAUNCH;
                case SituationTarget.Flying: return sit == Vessel.Situations.FLYING;
                case SituationTarget.SubOrbital: return sit == Vessel.Situations.SUB_ORBITAL;
                case SituationTarget.Orbiting: return sit == Vessel.Situations.ORBITING;
                case SituationTarget.Escaping: return sit == Vessel.Situations.ESCAPING;
                case SituationTarget.Landed: return sit == Vessel.Situations.LANDED;
                case SituationTarget.Splashed: return sit == Vessel.Situations.SPLASHED;
                case SituationTarget.LandedOrSplashed: return sit == Vessel.Situations.LANDED || sit == Vessel.Situations.SPLASHED;
                default: return false;
            }
        }

        private static bool EvalProximity(ModuleSmartBlocks owner, ConditionBlock c, VesselTelemetryCache tel)
        {
            double targetDist = ((DistanceUnit)c.UnitIndex == DistanceUnit.Kilometers) ? c.Threshold * 1000.0 : c.Threshold;
            double nearestDist = double.PositiveInfinity;
            ProximitySource source = (ProximitySource)c.SubMode;

            if (source == ProximitySource.TargetVessel)
            {
                ITargetable tgt = tel.Vessel.targetObject;
                if (tgt == null) return false;
                Transform tr = tgt.GetTransform();
                if (tr == null) return false;
                nearestDist = Vector3d.Distance(tel.Vessel.CoM, tr.position);
            }
            else
            {
                SmartBlocksManager mgr = SmartBlocksManager.Instance;
                if (mgr == null) return false;
                nearestDist = mgr.FindNearestChannelDistance(owner, c.IntParam);
            }

            if (double.IsInfinity(nearestDist))
            {
                c.HasPrevSample = false;
                c.LastSampleValid = false;
                return false;
            }

            c.LastMeasuredValue = nearestDist;
            c.LastSampleValid = true;
            return EvalNumeric(c, nearestDist, targetDist);
        }

        // =========================================================================
        // ACTION EXECUTION (THEN ZONE)
        // =========================================================================

        public static bool ProgramHasPhysicalActions(BlockProgram program)
        {
            int count = program.Actions.Count;
            for (int i = 0; i < count; i++)
            {
                ActionType t = program.Actions[i].Type;
                if (t == ActionType.Stage || t == ActionType.ActionGroup || t == ActionType.Throttle ||
                    t == ActionType.SASMode || t == ActionType.PartFuelFlow || t == ActionType.SendRadio ||
                    t == ActionType.PartAction)
                    return true;
            }
            return false;
        }

        public static void ExecuteProgramActions(
            ModuleSmartBlocks owner,
            BlockProgram program,
            VesselTelemetryCache tel)
        {
            Vessel vessel = tel.Vessel;
            if (vessel == null) return;

            int count = program.Actions.Count;
            for (int i = 0; i < count; i++)
            {
                ExecuteAction(owner, program.Actions[i], tel);
            }
        }

        public static void ExecuteAction(ModuleSmartBlocks owner, ActionBlock a, VesselTelemetryCache tel)
        {
            Vessel vessel = tel.Vessel;
            if (vessel == null) return;

            switch (a.Type)
            {
                case ActionType.Stage:
                    ExecuteStage(vessel);
                    break;

                case ActionType.ActionGroup:
                {
                    KSPActionGroup ag = BlockLabels.ToKspActionGroup((ActionGroupTarget)a.IntParam);
                    if (ag != KSPActionGroup.None)
                        ExecuteActionGroup(vessel, ag, (ActionGroupOp)a.SubMode);
                    break;
                }

                case ActionType.Throttle:
                {
                    float thr = Mathf.Clamp01(a.FloatParam * 0.01f);
                    if (vessel.isActiveVessel && FlightInputHandler.state != null)
                        FlightInputHandler.state.mainThrottle = thr;
                    if (vessel.ctrlState != null)
                        vessel.ctrlState.mainThrottle = thr;
                    break;
                }

                case ActionType.SASMode:
                    ExecuteSasMode(vessel, (SasModeTarget)a.IntParam);
                    break;

                case ActionType.PartFuelFlow:
                    ExecutePartFuelFlow(a, tel);
                    break;

                case ActionType.SendRadio:
                {
                    SmartBlocksManager mgr = SmartBlocksManager.Instance;
                    if (mgr != null)
                        mgr.BroadcastRadio(owner, a.IntParam, (RadioCommandMode)a.SubMode, a.FloatParam);
                    break;
                }

                case ActionType.StopTimeWarp:
                {
                    if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0)
                        TimeWarp.SetRate(0, false, false);
                    break;
                }

                case ActionType.ControlProgram:
                {
                    BlockProgram target = owner.FindProgramById(a.IntParam);
                    if (target != null)
                    {
                        switch ((ControlProgramOp)a.SubMode)
                        {
                            case ControlProgramOp.Enable:
                                target.SetEnabled(true);
                                break;
                            case ControlProgramOp.Disable:
                                target.SetEnabled(false);
                                break;
                            case ControlProgramOp.Reset:
                                target.ResetRuntime();
                                break;
                        }
                        owner.NotifyProgramsChanged();
                    }
                    break;
                }

                case ActionType.Alert:
                {
                    AlertMode mode = (AlertMode)a.SubMode;
                    if (mode == AlertMode.BeepAndMessage || mode == AlertMode.BeepOnly)
                        PlayBeep();
                    if ((mode == AlertMode.BeepAndMessage || mode == AlertMode.MessageOnly) && !string.IsNullOrEmpty(a.TextParam))
                        ScreenMessages.PostScreenMessage("[SmartBlocks] " + a.TextParam, 4.0f, ScreenMessageStyle.UPPER_CENTER);
                    break;
                }

                case ActionType.PartAction:
                    ExecutePartAction(a, tel);
                    break;
            }
        }

        public static void ExecuteStage(Vessel v)
        {
            if (v == null) return;
            if (v.isActiveVessel)
            {
                StageManager.ActivateNextStage();
                return;
            }

            // Safe staging on inactive loaded vessel (e.g. decoupled booster recovery)
            if (v.rootPart == null) return;
            int highestNext = FindHighestNextStage(v.rootPart, v.currentStage);
            if (highestNext < 0) return;

            _inactiveStageScratch.Clear();
            CollectPartsForStage(v.rootPart, highestNext, _inactiveStageScratch);
            int count = _inactiveStageScratch.Count;
            for (int i = 0; i < count; i++)
            {
                Part p = _inactiveStageScratch[i];
                if (p != null && p.vessel == v)
                {
                    p.activate(highestNext, v);
                }
            }
            _inactiveStageScratch.Clear();
            v.currentStage = highestNext;
        }

        private static int FindHighestNextStage(Part root, int currentStage)
        {
            int best = -1;
            if (root == null) return best;
            if (root.inverseStage < currentStage)
                best = root.inverseStage;

            int cCount = root.children.Count;
            for (int i = 0; i < cCount; i++)
            {
                int childBest = FindHighestNextStage(root.children[i], currentStage);
                if (childBest > best && childBest < currentStage)
                    best = childBest;
            }
            return best;
        }

        private static void CollectPartsForStage(Part root, int targetStage, List<Part> output)
        {
            if (root == null) return;
            if (root.inverseStage >= targetStage)
                output.Add(root);
            int cCount = root.children.Count;
            for (int i = 0; i < cCount; i++)
                CollectPartsForStage(root.children[i], targetStage, output);
        }

        public static void ExecuteActionGroup(Vessel v, KSPActionGroup ag, ActionGroupOp op)
        {
            if (v == null || v.ActionGroups == null) return;
            switch (op)
            {
                case ActionGroupOp.Toggle:
                    v.ActionGroups.ToggleGroup(ag);
                    break;
                case ActionGroupOp.Activate:
                    v.ActionGroups.SetGroup(ag, true);
                    break;
                case ActionGroupOp.Deactivate:
                    v.ActionGroups.SetGroup(ag, false);
                    break;
            }
        }

        private static void ExecuteSasMode(Vessel v, SasModeTarget mode)
        {
            if (v == null || v.ActionGroups == null) return;
            if (mode == SasModeTarget.Off)
            {
                v.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                return;
            }

            v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            if (v.Autopilot == null) return;

            VesselAutopilot.AutopilotMode apMode;
            switch (mode)
            {
                case SasModeTarget.Prograde: apMode = VesselAutopilot.AutopilotMode.Prograde; break;
                case SasModeTarget.Retrograde: apMode = VesselAutopilot.AutopilotMode.Retrograde; break;
                case SasModeTarget.Normal: apMode = VesselAutopilot.AutopilotMode.Normal; break;
                case SasModeTarget.Antinormal: apMode = VesselAutopilot.AutopilotMode.Antinormal; break;
                case SasModeTarget.RadialIn: apMode = VesselAutopilot.AutopilotMode.RadialIn; break;
                case SasModeTarget.RadialOut: apMode = VesselAutopilot.AutopilotMode.RadialOut; break;
                case SasModeTarget.Target: apMode = VesselAutopilot.AutopilotMode.Target; break;
                case SasModeTarget.AntiTarget: apMode = VesselAutopilot.AutopilotMode.AntiTarget; break;
                case SasModeTarget.Maneuver: apMode = VesselAutopilot.AutopilotMode.Maneuver; break;
                default: apMode = VesselAutopilot.AutopilotMode.StabilityAssist; break;
            }

            if (v.Autopilot.CanSetMode(apMode))
                v.Autopilot.SetMode(apMode);
        }

        private static void ExecutePartAction(ActionBlock a, VesselTelemetryCache tel)
        {
            if (!a.TargetPart.HasTarget || string.IsNullOrEmpty(a.ActionName)) return;
            tel.ResolvePartTarget(a.TargetPart);
            List<Part> parts = a.TargetPart.ResolvedParts;
            int count = parts.Count;
            if (count == 0) return;

            KSPActionType actType;
            switch (a.SubMode)
            {
                case 1: actType = KSPActionType.Deactivate; break;
                case 2: actType = KSPActionType.Toggle; break;
                default: actType = KSPActionType.Activate; break;
            }

            KSPActionParam param = new KSPActionParam(KSPActionGroup.None, actType);
            bool isPartLevel = string.Equals(a.ActionModuleName, "__PART__", StringComparison.Ordinal);

            for (int i = 0; i < count; i++)
            {
                Part p = parts[i];
                if (p == null) continue;
                try
                {
                    BaseAction act = FindMatchingAction(p, isPartLevel, a.ActionModuleName, a.IntParam, a.ActionName);
                    if (act != null && act.active)
                        act.Invoke(param);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[SmartBlocks] PartAction '" + a.ActionName + "' on '" + p.name + "' failed: " + ex.Message);
                }
            }
        }

        private static BaseAction FindMatchingAction(Part p, bool isPartLevel, string moduleName, int moduleOrdinal, string actionName)
        {
            if (isPartLevel)
            {
                if (p.Actions == null) return null;
                for (int i = 0; i < p.Actions.Count; i++)
                {
                    BaseAction ba = p.Actions[i];
                    if (ba != null && string.Equals(ba.name, actionName, StringComparison.Ordinal))
                        return ba;
                }
                return null;
            }

            if (p.Modules == null) return null;
            BaseAction fallback = null;
            int mCount = p.Modules.Count;

            // Pass 1: enabled modules matching exact moduleName & ordinal; Pass 2: fallback ignoring isEnabled if action is active
            for (int pass = 0; pass < 2; pass++)
            {
                int seenOrdinal = 0;
                for (int m = 0; m < mCount; m++)
                {
                    PartModule pm = p.Modules[m];
                    if (pm == null || pm.Actions == null) continue;
                    if (pass == 0 && !pm.isEnabled) continue;
                    if (!string.Equals(pm.moduleName, moduleName, StringComparison.Ordinal)) continue;

                    BaseAction foundOnMod = null;
                    int aCount = pm.Actions.Count;
                    for (int a = 0; a < aCount; a++)
                    {
                        BaseAction ba = pm.Actions[a];
                        if (ba != null && string.Equals(ba.name, actionName, StringComparison.Ordinal))
                        {
                            foundOnMod = ba;
                            break;
                        }
                    }

                    if (foundOnMod != null)
                    {
                        if (seenOrdinal == moduleOrdinal) return foundOnMod;
                        if (fallback == null) fallback = foundOnMod;
                    }
                    seenOrdinal++;
                }
                if (fallback != null) return fallback;
            }
            return null;
        }

        private static void ExecutePartFuelFlow(ActionBlock a, VesselTelemetryCache tel)
        {
            if (!a.TargetPart.HasTarget) return;
            tel.ResolvePartTarget(a.TargetPart);
            List<Part> parts = a.TargetPart.ResolvedParts;
            int count = parts.Count;
            if (count == 0) return;

            PartFuelFlowOp op = (PartFuelFlowOp)a.IntParam;
            for (int i = 0; i < count; i++)
            {
                Part p = parts[i];
                if (p == null) continue;

                if (op == PartFuelFlowOp.DisableCrossfeed)
                {
                    p.fuelCrossFeed = false;
                }
                else if (op == PartFuelFlowOp.EnableCrossfeed)
                {
                    p.fuelCrossFeed = true;
                }
                else
                {
                    int rCount = p.Resources.Count;
                    for (int r = 0; r < rCount; r++)
                    {
                        PartResource pr = p.Resources[r];
                        if (pr == null) continue;
                        if (op == PartFuelFlowOp.LockFlow) pr.flowState = false;
                        else if (op == PartFuelFlowOp.UnlockFlow) pr.flowState = true;
                        else pr.flowState = !pr.flowState;
                    }
                }
            }
        }

        public static void PlayBeep()
        {
            if (_beepClip == null)
                _beepClip = CreateBeepClip();

            if (_beepSource == null)
            {
                GameObject go = new GameObject("SmartBlocks_BeepAudio");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _beepSource = go.AddComponent<AudioSource>();
                _beepSource.spatialBlend = 0f;
                _beepSource.playOnAwake = false;
            }

            _beepSource.volume = Mathf.Clamp01(GameSettings.UI_VOLUME * 0.6f);
            _beepSource.PlayOneShot(_beepClip);
        }

        private static AudioClip CreateBeepClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.11f;
            int samples = (int)(sampleRate * duration);
            float[] data = new float[samples];
            const float freq = 920f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                // Smooth envelope to avoid audio clicks
                float env = 1f;
                if (i < 220) env = i / 220f;
                else if (i > samples - 440) env = (samples - i) / 440f;
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.35f * env;
            }
            AudioClip clip = AudioClip.Create("SmartBlocksBeep", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
