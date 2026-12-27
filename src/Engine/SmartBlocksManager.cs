using System;
using System.Collections.Generic;
using SmartBlocks.Model;
using UnityEngine;

namespace SmartBlocks.Engine
{
    /// <summary>
    /// Centralized Flight scheduler, telemetry cache host, event bus, and radio/proximity registry.
    /// Guarantees 0.000 ms overhead for idle vessels and zero per-tick heap allocations.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class SmartBlocksManager : MonoBehaviour
    {
        public static SmartBlocksManager Instance { get; private set; }

        public const int MaxRadioChannel = 20;
        private const double RadioMaxRangeMeters = 2500.0;
        private const double RadioMaxRangeSqr = RadioMaxRangeMeters * RadioMaxRangeMeters;
        private const double SensorTickInterval = 0.10; // 10 Hz sensor evaluation
        private const double FineDelayWindow = 0.25;    // Per-physics-frame precision near delay expiry

        private readonly List<ModuleSmartBlocks> _allModules = new List<ModuleSmartBlocks>(16);
        private readonly List<ModuleSmartBlocks> _activeModules = new List<ModuleSmartBlocks>(16);
        private readonly List<ModuleSmartBlocks> _delayingModules = new List<ModuleSmartBlocks>(8);
        private readonly List<ModuleSmartBlocks>[] _channelMembers = new List<ModuleSmartBlocks>[MaxRadioChannel + 1];

        private readonly Dictionary<Vessel, VesselTelemetryCache> _telemetryByVessel = new Dictionary<Vessel, VesselTelemetryCache>(16);
        private readonly List<Vessel> _deadVesselScratch = new List<Vessel>(8);
        private readonly List<ModuleSmartBlocks> _moduleIterationScratch = new List<ModuleSmartBlocks>(16);

        private double _nextSensorTickUT;
        private int _tickCounter;
        private bool _registriesDirty;

        private static readonly List<ModuleSmartBlocks> _pendingRegistrations = new List<ModuleSmartBlocks>(16);

        private void Awake()
        {
            Instance = this;
            for (int i = 0; i <= MaxRadioChannel; i++)
                _channelMembers[i] = new List<ModuleSmartBlocks>(4);

            // Flush any modules whose OnStart ran before SmartBlocksManager.Awake
            if (_pendingRegistrations.Count > 0)
            {
                for (int i = 0; i < _pendingRegistrations.Count; i++)
                {
                    ModuleSmartBlocks mod = _pendingRegistrations[i];
                    if (mod != null && mod.part != null && !_allModules.Contains(mod))
                    {
                        _allModules.Add(mod);
                        mod.LastKnownVessel = mod.vessel;
                    }
                }
                _pendingRegistrations.Clear();
                _registriesDirty = true;
            }
        }

        public static void RegisterOrQueue(ModuleSmartBlocks mod)
        {
            if (mod == null) return;
            if (Instance != null)
            {
                Instance.RegisterModule(mod);
            }
            else if (!_pendingRegistrations.Contains(mod))
            {
                _pendingRegistrations.Add(mod);
            }
        }

        public static void UnregisterOrDequeue(ModuleSmartBlocks mod)
        {
            if (mod == null) return;
            _pendingRegistrations.Remove(mod);
            if (Instance != null)
                Instance.UnregisterModule(mod);
        }

        private void Start()
        {
            GameEvents.onStageActivate.Add(OnStageActivate);
            GameEvents.onVesselWasModified.Add(OnVesselModified);
            GameEvents.onVesselLoaded.Add(OnVesselModified);
            GameEvents.onVesselWillDestroy.Add(OnVesselWillDestroy);
            GameEvents.onVesselCreate.Add(OnVesselCreate);
            GameEvents.onPartCouple.Add(OnPartCouple);
            GameEvents.onPartDeCouple.Add(OnPartDecouple);
            GameEvents.onPartDie.Add(OnPartDie);

            // One-time safety sweep for already-loaded vessels on Flight scene startup
            if (FlightGlobals.VesselsLoaded != null)
            {
                int vCount = FlightGlobals.VesselsLoaded.Count;
                for (int v = 0; v < vCount; v++)
                {
                    Vessel vessel = FlightGlobals.VesselsLoaded[v];
                    if (vessel == null || vessel.parts == null) continue;
                    int pCount = vessel.parts.Count;
                    for (int p = 0; p < pCount; p++)
                    {
                        Part part = vessel.parts[p];
                        if (part == null || part.Modules == null) continue;
                        int mCount = part.Modules.Count;
                        for (int m = 0; m < mCount; m++)
                        {
                            if (part.Modules[m] is ModuleSmartBlocks sb)
                                RegisterModule(sb);
                        }
                    }
                }
            }
        }

        private void OnDestroy()
        {
            GameEvents.onStageActivate.Remove(OnStageActivate);
            GameEvents.onVesselWasModified.Remove(OnVesselModified);
            GameEvents.onVesselLoaded.Remove(OnVesselModified);
            GameEvents.onVesselWillDestroy.Remove(OnVesselWillDestroy);
            GameEvents.onVesselCreate.Remove(OnVesselCreate);
            GameEvents.onPartCouple.Remove(OnPartCouple);
            GameEvents.onPartDeCouple.Remove(OnPartDecouple);
            GameEvents.onPartDie.Remove(OnPartDie);

            _allModules.Clear();
            _activeModules.Clear();
            _delayingModules.Clear();
            _telemetryByVessel.Clear();
            if (Instance == this) Instance = null;
        }

        public void RegisterModule(ModuleSmartBlocks mod)
        {
            if (mod == null) return;
            if (!_allModules.Contains(mod))
                _allModules.Add(mod);
            mod.LastKnownVessel = mod.vessel;
            _registriesDirty = true;
        }

        public void UnregisterModule(ModuleSmartBlocks mod)
        {
            if (mod == null) return;
            _allModules.Remove(mod);
            _activeModules.Remove(mod);
            _delayingModules.Remove(mod);
            for (int ch = 1; ch <= MaxRadioChannel; ch++)
                _channelMembers[ch].Remove(mod);
        }

        public void MarkRegistriesDirty()
        {
            _registriesDirty = true;
        }

        private void RebuildRegistries()
        {
            _registriesDirty = false;
            _activeModules.Clear();
            _delayingModules.Clear();
            for (int ch = 1; ch <= MaxRadioChannel; ch++)
                _channelMembers[ch].Clear();

            for (int i = _allModules.Count - 1; i >= 0; i--)
            {
                ModuleSmartBlocks mod = _allModules[i];
                if (mod == null || mod.part == null)
                {
                    _allModules.RemoveAt(i);
                    continue;
                }

                bool hasRunnable = false;
                bool hasDelaying = false;
                if (mod.MasterArmed)
                {
                    int pCount = mod.Programs.Count;
                    for (int p = 0; p < pCount; p++)
                    {
                        BlockProgram prog = mod.Programs[p];
                        if (!prog.IsRunnable) continue;
                        hasRunnable = true;
                        if (prog.State == ProgramState.Delaying || prog.State == ProgramState.WaitingUnpack)
                            hasDelaying = true;

                        int cCount = prog.Conditions.Count;
                        for (int c = 0; c < cCount; c++)
                        {
                            ConditionBlock cond = prog.Conditions[c];
                            if (cond.Type == ConditionType.RadioSignal ||
                                (cond.Type == ConditionType.Proximity && (ProximitySource)cond.SubMode == ProximitySource.RadioChannel))
                            {
                                int ch = Mathf.Clamp(cond.IntParam, 1, MaxRadioChannel);
                                List<ModuleSmartBlocks> list = _channelMembers[ch];
                                if (!list.Contains(mod))
                                    list.Add(mod);
                            }
                        }
                    }
                }

                if (hasRunnable)
                    _activeModules.Add(mod);
                if (hasDelaying)
                    _delayingModules.Add(mod);
            }
        }

        public VesselTelemetryCache GetOrCreateTelemetry(Vessel v)
        {
            if (v == null) return null;
            if (!_telemetryByVessel.TryGetValue(v, out VesselTelemetryCache cache))
            {
                cache = new VesselTelemetryCache();
                cache.Reset(v);
                _telemetryByVessel[v] = cache;
            }
            return cache;
        }

        private void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            if (FlightDriver.Pause) return;

            if (_registriesDirty)
                RebuildRegistries();

            // Zero-cost early exit when no armed/runnable programs exist anywhere
            if (_activeModules.Count == 0) return;

            double ut = Planetarium.GetUniversalTime();

            // 1. High-precision delay & warp-unpack completion check (only for modules currently counting down or unpacking)
            if (_delayingModules.Count > 0)
            {
                bool ranDelayStep = false;
                for (int i = 0; i < _delayingModules.Count; i++)
                {
                    ModuleSmartBlocks mod = _delayingModules[i];
                    if (mod == null || mod.vessel == null || !mod.vessel.loaded || !mod.MasterArmed) continue;
                    int pCount = mod.Programs.Count;
                    for (int p = 0; p < pCount; p++)
                    {
                        BlockProgram prog = mod.Programs[p];
                        if (prog.State == ProgramState.WaitingUnpack)
                        {
                            if (!mod.vessel.packed && (TimeWarp.fetch == null || TimeWarp.WarpMode != TimeWarp.Modes.HIGH || TimeWarp.CurrentRateIndex == 0))
                            {
                                if (!ranDelayStep)
                                {
                                    _tickCounter++;
                                    ranDelayStep = true;
                                }
                                VesselTelemetryCache tel = GetOrCreateTelemetry(mod.vessel);
                                tel.UpdateForTick(_tickCounter, ut);
                                if (!mod.RequireElectricCharge || tel.HasElectricCharge)
                                    FinalizeProgramExecution(mod, prog, tel);
                            }
                        }
                        else if (prog.State == ProgramState.Delaying && (prog.DelayEndUT - ut) <= FineDelayWindow)
                        {
                            if (!ranDelayStep)
                            {
                                _tickCounter++;
                                ranDelayStep = true;
                            }
                            if (ut >= prog.DelayEndUT)
                            {
                                VesselTelemetryCache tel = GetOrCreateTelemetry(mod.vessel);
                                tel.UpdateForTick(_tickCounter, ut);
                                if (!mod.RequireElectricCharge || tel.HasElectricCharge)
                                    CompleteProgramExecution(mod, prog, tel);
                            }
                        }
                    }
                }
                if (_registriesDirty)
                    RebuildRegistries();
            }

            // 2. Main 10 Hz sensor evaluation pass (with FMRS / quickload backward-UT recovery)
            if (ut < _nextSensorTickUT)
            {
                if (_nextSensorTickUT - ut > SensorTickInterval * 2.0)
                    _nextSensorTickUT = ut;
                else
                    return;
            }
            _nextSensorTickUT = ut + SensorTickInterval;
            _tickCounter++;

            // Snapshot active modules to scratch list because actions (Stage/ControlProgram) may modify registries
            _moduleIterationScratch.Clear();
            for (int i = 0; i < _activeModules.Count; i++)
                _moduleIterationScratch.Add(_activeModules[i]);

            int count = _moduleIterationScratch.Count;
            for (int i = 0; i < count; i++)
            {
                ModuleSmartBlocks mod = _moduleIterationScratch[i];
                if (mod == null || mod.part == null || mod.vessel == null || !mod.vessel.loaded) continue;
                if (!mod.MasterArmed) continue;

                // Detect vessel split (e.g. decoupled booster with its own probe core)
                if (mod.LastKnownVessel != null && mod.LastKnownVessel != mod.vessel)
                {
                    mod.LastKnownVessel = mod.vessel;
                    LatchVesselSplit(mod);
                }
                else if (mod.LastKnownVessel == null)
                {
                    mod.LastKnownVessel = mod.vessel;
                }

                VesselTelemetryCache tel = GetOrCreateTelemetry(mod.vessel);
                tel.UpdateForTick(_tickCounter, ut);

                // Forward action group bitmask edge changes to FlightEvent conditions
                if (tel.ChangedAgMask != 0)
                    LatchActionGroups(mod, tel.ChangedAgMask);

                // Power check: onboard computer requires EC unless user toggled it off
                if (mod.RequireElectricCharge && !tel.HasElectricCharge)
                    continue;

                EvaluateModule(mod, tel, ut);
            }

            _moduleIterationScratch.Clear();
            if (_registriesDirty)
                RebuildRegistries();
        }

        private void EvaluateModule(ModuleSmartBlocks mod, VesselTelemetryCache tel, double ut)
        {
            bool stateChanged = false;
            int pCount = mod.Programs.Count;

            for (int p = 0; p < pCount; p++)
            {
                BlockProgram prog = mod.Programs[p];
                if (!prog.Enabled) continue;

                if (prog.State == ProgramState.Disabled || prog.State == ProgramState.Done || prog.State == ProgramState.WaitingUnpack)
                    continue;

                bool condMet = BlockEvaluator.EvaluateProgramConditions(mod, prog, tel);

                if (prog.State == ProgramState.WaitingReset)
                {
                    // AutoReset waits until conditions become false before re-arming
                    if (!condMet)
                    {
                        prog.State = ProgramState.Armed;
                        stateChanged = true;
                    }
                    ClearImpulseEvents(prog);
                    continue;
                }

                if (prog.State == ProgramState.Delaying)
                {
                    if (prog.CancelDelayIfFalse && !condMet)
                    {
                        prog.State = ProgramState.Armed;
                        prog.DelayStartUT = 0.0;
                        prog.DelayEndUT = 0.0;
                        stateChanged = true;
                        _registriesDirty = true;
                    }
                    else if (ut >= prog.DelayEndUT)
                    {
                        CompleteProgramExecution(mod, prog, tel);
                        stateChanged = true;
                    }
                    ClearImpulseEvents(prog);
                    continue;
                }

                // State == Armed
                if (condMet)
                {
                    double delaySec = prog.DelaySeconds;
                    if (delaySec > 0.001)
                    {
                        prog.State = ProgramState.Delaying;
                        prog.DelayStartUT = ut;
                        prog.DelayEndUT = ut + delaySec;
                        stateChanged = true;
                        _registriesDirty = true;
                    }
                    else
                    {
                        CompleteProgramExecution(mod, prog, tel);
                        stateChanged = true;
                    }
                    ClearAllLatchedEvents(prog);
                }
                else
                {
                    ClearImpulseEvents(prog);
                }
            }

            if (stateChanged)
                mod.RefreshPawStatus();
        }

        private void CompleteProgramExecution(ModuleSmartBlocks mod, BlockProgram prog, VesselTelemetryCache tel)
        {
            prog.DelayStartUT = 0.0;
            prog.DelayEndUT = 0.0;

            // If on-rails high time warp is active and program has physical actions, drop warp FIRST
            // and wait until the vessel is fully unpacked before firing physical actions!
            if (prog.AutoStopWarp &&
                tel.Vessel != null &&
                BlockEvaluator.ProgramHasPhysicalActions(prog) &&
                (tel.Vessel.packed || (TimeWarp.fetch != null && TimeWarp.WarpMode == TimeWarp.Modes.HIGH && TimeWarp.CurrentRateIndex > 0)))
            {
                if (TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0)
                    TimeWarp.SetRate(0, true, false);
                prog.State = ProgramState.WaitingUnpack;
                ClearAllLatchedEvents(prog);
                _registriesDirty = true;
                mod.RefreshPawStatus();
                return;
            }

            FinalizeProgramExecution(mod, prog, tel);
        }

        private void FinalizeProgramExecution(ModuleSmartBlocks mod, BlockProgram prog, VesselTelemetryCache tel)
        {
            prog.DelayStartUT = 0.0;
            prog.DelayEndUT = 0.0;
            prog.CompletionCounter++;

            if (prog.ExecutionMode == ProgramExecutionMode.AutoReset)
                prog.State = ProgramState.WaitingReset;
            else
                prog.State = ProgramState.Done;

            ClearAllLatchedEvents(prog);
            _registriesDirty = true;

            BlockEvaluator.ExecuteProgramActions(mod, prog, tel);
            mod.RefreshPawStatus();
        }

        private static void ClearImpulseEvents(BlockProgram prog)
        {
            int cCount = prog.Conditions.Count;
            for (int i = 0; i < cCount; i++)
            {
                ConditionBlock c = prog.Conditions[i];
                if (!c.EventLatched) continue;
                if (c.Type == ConditionType.RadioSignal)
                {
                    c.EventLatched = false;
                }
                else if (c.Type == ConditionType.FlightEvent)
                {
                    FlightEventKind kind = (FlightEventKind)c.SubMode;
                    if (kind == FlightEventKind.OnStageActivated || kind == FlightEventKind.OnActionGroupTriggered)
                        c.EventLatched = false;
                }
            }
        }

        private static void ClearAllLatchedEvents(BlockProgram prog)
        {
            int cCount = prog.Conditions.Count;
            for (int i = 0; i < cCount; i++)
                prog.Conditions[i].EventLatched = false;
        }

        // =========================================================================
        // RADIO & PROXIMITY BUS (O(k) PER CHANNEL)
        // =========================================================================

        public double FindNearestChannelDistance(ModuleSmartBlocks requester, int channel)
        {
            if (requester == null || requester.vessel == null) return double.PositiveInfinity;
            int ch = Mathf.Clamp(channel, 1, MaxRadioChannel);
            List<ModuleSmartBlocks> list = _channelMembers[ch];
            int count = list.Count;
            double bestSqr = double.PositiveInfinity;
            Vector3d origin = requester.vessel.CoM;

            for (int i = 0; i < count; i++)
            {
                ModuleSmartBlocks other = list[i];
                if (other == null || other == requester || other.vessel == null || other.vessel == requester.vessel)
                    continue;
                if (!other.vessel.loaded) continue;

                double sqr = (other.vessel.CoM - origin).sqrMagnitude;
                if (sqr < bestSqr && sqr <= RadioMaxRangeSqr)
                    bestSqr = sqr;
            }

            return double.IsInfinity(bestSqr) ? double.PositiveInfinity : Math.Sqrt(bestSqr);
        }

        public void BroadcastRadio(ModuleSmartBlocks sender, int channel, RadioCommandMode cmdMode, float floatParam)
        {
            if (sender == null || sender.vessel == null) return;
            int ch = Mathf.Clamp(channel, 1, MaxRadioChannel);
            List<ModuleSmartBlocks> list = _channelMembers[ch];
            int count = list.Count;
            Vector3d origin = sender.vessel.CoM;
            double ut = Planetarium.GetUniversalTime();

            for (int i = 0; i < count; i++)
            {
                ModuleSmartBlocks receiver = list[i];
                if (receiver == null || receiver == sender || receiver.vessel == null || receiver.vessel == sender.vessel)
                    continue;
                if (!receiver.vessel.loaded || !receiver.MasterArmed) continue;

                double sqr = (receiver.vessel.CoM - origin).sqrMagnitude;
                if (sqr > RadioMaxRangeSqr) continue;

                VesselTelemetryCache rTel = GetOrCreateTelemetry(receiver.vessel);
                rTel.UpdateForTick(_tickCounter, ut);
                if (receiver.RequireElectricCharge && !rTel.HasElectricCharge)
                    continue;

                // Latch any IF RadioSignal [ch] condition on the receiver
                int pCount = receiver.Programs.Count;
                for (int p = 0; p < pCount; p++)
                {
                    BlockProgram prog = receiver.Programs[p];
                    if (!prog.IsRunnable) continue;
                    int cCount = prog.Conditions.Count;
                    for (int c = 0; c < cCount; c++)
                    {
                        ConditionBlock cond = prog.Conditions[c];
                        if (cond.Type == ConditionType.RadioSignal && cond.IntParam == ch)
                            cond.EventLatched = true;
                    }
                }

                // Optional direct Radio-GAGA style remote command execution
                if (cmdMode == RadioCommandMode.RemoteStage)
                {
                    BlockEvaluator.ExecuteStage(receiver.vessel);
                }
                else if (cmdMode == RadioCommandMode.RemoteActionGroup)
                {
                    int agIdx = Mathf.Clamp(Mathf.RoundToInt(floatParam), 0, BlockLabels.ActionGroupNames.Length - 1);
                    KSPActionGroup ag = BlockLabels.ToKspActionGroup((ActionGroupTarget)agIdx);
                    if (ag != KSPActionGroup.None)
                        BlockEvaluator.ExecuteActionGroup(receiver.vessel, ag, ActionGroupOp.Toggle);
                }
                else if (cmdMode == RadioCommandMode.RemoteThrottle)
                {
                    float thr = Mathf.Clamp01(floatParam * 0.01f);
                    if (receiver.vessel.ctrlState != null)
                        receiver.vessel.ctrlState.mainThrottle = thr;
                }
            }
        }

        // =========================================================================
        // CENTRALIZED KSP EVENT FORWARDING
        // =========================================================================

        private void OnStageActivate(int stageNumber)
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null) return;

            if (_telemetryByVessel.TryGetValue(active, out VesselTelemetryCache tel))
                tel.MarkStructureDirty();

            int count = _activeModules.Count;
            for (int i = 0; i < count; i++)
            {
                ModuleSmartBlocks mod = _activeModules[i];
                if (mod == null || mod.vessel != active) continue;
                int pCount = mod.Programs.Count;
                for (int p = 0; p < pCount; p++)
                {
                    BlockProgram prog = mod.Programs[p];
                    if (!prog.IsRunnable) continue;
                    int cCount = prog.Conditions.Count;
                    for (int c = 0; c < cCount; c++)
                    {
                        ConditionBlock cond = prog.Conditions[c];
                        if (cond.Type == ConditionType.FlightEvent &&
                            (FlightEventKind)cond.SubMode == FlightEventKind.OnStageActivated)
                        {
                            cond.EventLatched = true;
                        }
                    }
                }
            }
        }

        private void LatchActionGroups(ModuleSmartBlocks mod, int changedAgMask)
        {
            int pCount = mod.Programs.Count;
            for (int p = 0; p < pCount; p++)
            {
                BlockProgram prog = mod.Programs[p];
                if (!prog.IsRunnable) continue;
                int cCount = prog.Conditions.Count;
                for (int c = 0; c < cCount; c++)
                {
                    ConditionBlock cond = prog.Conditions[c];
                    if (cond.Type == ConditionType.FlightEvent &&
                        (FlightEventKind)cond.SubMode == FlightEventKind.OnActionGroupTriggered)
                    {
                        int bit = Mathf.Clamp(cond.IntParam, 1, 10) - 1;
                        if ((changedAgMask & (1 << bit)) != 0)
                            cond.EventLatched = true;
                    }
                }
            }
        }

        private static void LatchVesselSplit(ModuleSmartBlocks mod)
        {
            int pCount = mod.Programs.Count;
            for (int p = 0; p < pCount; p++)
            {
                BlockProgram prog = mod.Programs[p];
                if (!prog.IsRunnable) continue;
                int cCount = prog.Conditions.Count;
                for (int c = 0; c < cCount; c++)
                {
                    ConditionBlock cond = prog.Conditions[c];
                    if (cond.Type == ConditionType.FlightEvent &&
                        (FlightEventKind)cond.SubMode == FlightEventKind.OnVesselSplit)
                    {
                        cond.EventLatched = true;
                    }
                }
            }
        }

        private void OnVesselModified(Vessel v)
        {
            if (v != null && _telemetryByVessel.TryGetValue(v, out VesselTelemetryCache tel))
                tel.MarkStructureDirty();
            _registriesDirty = true;
        }

        private void OnVesselCreate(Vessel v)
        {
            _registriesDirty = true;
        }

        private void OnPartCouple(GameEvents.FromToAction<Part, Part> action)
        {
            if (action.from != null && action.from.vessel != null) OnVesselModified(action.from.vessel);
            if (action.to != null && action.to.vessel != null) OnVesselModified(action.to.vessel);
        }

        private void OnPartDecouple(Part p)
        {
            if (p != null && p.vessel != null) OnVesselModified(p.vessel);
            _registriesDirty = true;
        }

        private void OnPartDie(Part p)
        {
            if (p != null && p.vessel != null) OnVesselModified(p.vessel);
        }

        private void OnVesselWillDestroy(Vessel v)
        {
            if (v != null) _telemetryByVessel.Remove(v);
            PruneDeadVessels();
            _registriesDirty = true;
        }

        private void PruneDeadVessels()
        {
            _deadVesselScratch.Clear();
            foreach (KeyValuePair<Vessel, VesselTelemetryCache> kv in _telemetryByVessel)
            {
                if (kv.Key == null)
                    _deadVesselScratch.Add(kv.Key);
            }
            for (int i = 0; i < _deadVesselScratch.Count; i++)
                _telemetryByVessel.Remove(_deadVesselScratch[i]);
            _deadVesselScratch.Clear();
        }
    }
}
