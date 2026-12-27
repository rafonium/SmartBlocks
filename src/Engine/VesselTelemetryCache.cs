using System;
using System.Collections.Generic;
using SmartBlocks.Model;
using UnityEngine;

namespace SmartBlocks.Engine
{
    /// <summary>
    /// Per-vessel telemetry & structural cache computed at most once per evaluation tick.
    /// Zero heap allocations in the flight hot path.
    /// </summary>
    public sealed class VesselTelemetryCache
    {
        public Vessel Vessel;
        public int LastTickId = -1;
        public int PartMapRev;

        // Cached part lookup & engine lists (rebuilt ONLY on structural modification)
        public readonly Dictionary<uint, Part> PartById = new Dictionary<uint, Part>(64);
        public readonly List<ModuleEngines> AllEngines = new List<ModuleEngines>(16);
        public readonly List<ModuleEngines> SrbEngines = new List<ModuleEngines>(8);
        private int _cachedPartCount = -1;

        // Telemetry snapshot (refreshed once per tick)
        public double UT;
        public double Asl;
        public double Agl;
        public double SurfaceSpeed;
        public double VerticalSpeed;
        public double HorizontalSpeed;
        public double OrbitalSpeed;
        public double Apoapsis;
        public double Periapsis;
        public double TimeToAp;
        public double TimeToPe;
        public double DynPressurekPa;
        public double LocalGravity;
        public bool InAtmosphere;
        public Vessel.Situations Situation;
        public double MissionTime;
        public int CurrentStage;
        public bool CommConnected;
        public bool CommConnectedHome;
        public bool HasElectricCharge;

        // Action group change detection (zero-alloc bitmask for Custom01..Custom10)
        public bool AgMaskInitialized;
        public int PrevAgMask;
        public int ChangedAgMask;

        // Per-tick lazy resource total cache (flat arrays, zero GC, reset via count = 0)
        private const int MaxCachedRes = 16;
        private readonly int[] _vResId = new int[MaxCachedRes];
        private readonly double[] _vResAmt = new double[MaxCachedRes];
        private readonly double[] _vResMax = new double[MaxCachedRes];
        private int _vResCount;

        private readonly int[] _sResId = new int[MaxCachedRes];
        private readonly double[] _sResAmt = new double[MaxCachedRes];
        private readonly double[] _sResMax = new double[MaxCachedRes];
        private int _sResCount;

        // Scratch array for PartSet deduplication (zero alloc)
        private readonly PartSet[] _seenPartSets = new PartSet[16];

        private static bool _ecIdInit;
        private static bool _ecIdFound;
        private static int _ecResourceId;
        private static bool _sfIdInit;
        private static bool _sfIdFound;
        private static int _solidFuelResourceId;
        private static int[] _customAgGroupIndices;

        public static bool TryGetEcResourceId(out int id)
        {
            if (!_ecIdInit && PartResourceLibrary.Instance != null)
            {
                PartResourceDefinition def = PartResourceLibrary.Instance.GetDefinition("ElectricCharge");
                _ecIdInit = true;
                _ecIdFound = def != null;
                _ecResourceId = def != null ? def.id : 0;
            }
            id = _ecResourceId;
            return _ecIdFound;
        }

        public static int SolidFuelResourceId
        {
            get
            {
                if (!_sfIdInit && PartResourceLibrary.Instance != null)
                {
                    PartResourceDefinition def = PartResourceLibrary.Instance.GetDefinition("SolidFuel");
                    _sfIdInit = true;
                    _sfIdFound = def != null;
                    _solidFuelResourceId = def != null ? def.id : 0;
                }
                return _solidFuelResourceId;
            }
        }

        public static bool HasSolidFuelResourceId
        {
            get
            {
                int _ = SolidFuelResourceId;
                return _sfIdFound;
            }
        }

        private static void EnsureAgIndices()
        {
            if (_customAgGroupIndices != null) return;
            _customAgGroupIndices = new int[10];
            for (int i = 0; i < 10; i++)
            {
                _customAgGroupIndices[i] = BaseAction.GetGroupIndex(BlockLabels.CustomAgFromOneBased(i + 1));
            }
        }

        public void Reset(Vessel vessel)
        {
            Vessel = vessel;
            LastTickId = -1;
            _cachedPartCount = -1;
            PartMapRev++;
            PartById.Clear();
            AllEngines.Clear();
            SrbEngines.Clear();
            AgMaskInitialized = false;
            PrevAgMask = 0;
            ChangedAgMask = 0;
            _vResCount = 0;
            _sResCount = 0;
        }

        public void MarkStructureDirty()
        {
            _cachedPartCount = -1;
            PartMapRev++;
        }

        public void EnsureStructuralCache()
        {
            if (Vessel == null || Vessel.parts == null) return;
            int count = Vessel.parts.Count;
            if (_cachedPartCount == count) return;

            _cachedPartCount = count;
            PartMapRev++;
            PartById.Clear();
            AllEngines.Clear();
            SrbEngines.Clear();

            int sfId = SolidFuelResourceId;
            for (int i = 0; i < count; i++)
            {
                Part p = Vessel.parts[i];
                if (p == null) continue;
                if (p.persistentId != 0)
                    PartById[p.persistentId] = p;

                int modCount = p.Modules.Count;
                for (int m = 0; m < modCount; m++)
                {
                    if (p.Modules[m] is ModuleEngines eng)
                    {
                        AllEngines.Add(eng);
                        if (IsSolidEngine(eng, sfId))
                            SrbEngines.Add(eng);
                    }
                }
            }
        }

        public static bool IsSolidEngine(ModuleEngines eng, int solidFuelId)
        {
            if (eng == null) return false;
            if (eng.engineType == EngineType.SolidBooster) return true;
            if (eng.propellants != null)
            {
                int count = eng.propellants.Count;
                for (int i = 0; i < count; i++)
                {
                    Propellant pr = eng.propellants[i];
                    if (pr != null && (pr.id == solidFuelId || string.Equals(pr.name, "SolidFuel", StringComparison.Ordinal)))
                        return true;
                }
            }
            return false;
        }

        public void UpdateForTick(int tickId, double ut)
        {
            if (LastTickId == tickId || Vessel == null) return;
            LastTickId = tickId;
            UT = ut;
            _vResCount = 0;
            _sResCount = 0;

            EnsureStructuralCache();

            CelestialBody body = Vessel.mainBody;
            double asl = body != null ? body.GetAltitude(Vessel.CoM) : Vessel.altitude;
            Asl = asl;
            if (body != null)
            {
                double terrain = Vessel.terrainAltitude;
                Agl = (body.ocean && terrain < 0.0) ? asl : (asl - terrain);
                InAtmosphere = body.atmosphere && asl < body.atmosphereDepth;
            }
            else
            {
                Agl = asl;
                InAtmosphere = false;
            }

            SurfaceSpeed = Vessel.srfSpeed;
            VerticalSpeed = Vessel.verticalSpeed;
            HorizontalSpeed = Vessel.horizontalSrfSpeed;
            OrbitalSpeed = Vessel.obt_speed;
            DynPressurekPa = Vessel.dynamicPressurekPa;
            LocalGravity = Vessel.graviticAcceleration.magnitude;
            Situation = Vessel.situation;
            MissionTime = Vessel.missionTime;
            CurrentStage = Vessel.currentStage;

            Orbit orbit = Vessel.orbit;
            if (orbit != null)
            {
                Apoapsis = orbit.ApA;
                Periapsis = orbit.PeA;
                TimeToAp = orbit.timeToAp;
                TimeToPe = orbit.timeToPe;
            }
            else
            {
                Apoapsis = 0.0;
                Periapsis = 0.0;
                TimeToAp = 0.0;
                TimeToPe = 0.0;
            }

            if (Vessel.connection != null)
            {
                CommConnected = Vessel.connection.IsConnected;
                CommConnectedHome = Vessel.connection.IsConnectedHome;
            }
            else
            {
                // When CommNet is disabled in difficulty settings, treat as connected
                CommConnected = true;
                CommConnectedHome = true;
            }

            // Fast EC check (handles signed negative hash IDs cleanly)
            if (TryGetEcResourceId(out int ecId))
            {
                GetVesselResource(ecId, out double ecAmt, out double ecMax);
                HasElectricCharge = ecMax <= 0.0 || ecAmt > 1e-4;
            }
            else
            {
                HasElectricCharge = true;
            }

            // Detect Custom01..Custom10 action group changes via bitmask
            ChangedAgMask = 0;
            if (Vessel.ActionGroups != null && Vessel.ActionGroups.groups != null)
            {
                EnsureAgIndices();
                int mask = 0;
                List<bool> groups = Vessel.ActionGroups.groups;
                int gCount = groups.Count;
                for (int i = 0; i < 10; i++)
                {
                    int idx = _customAgGroupIndices[i];
                    if (idx >= 0 && idx < gCount && groups[idx])
                        mask |= (1 << i);
                }

                if (AgMaskInitialized)
                {
                    ChangedAgMask = mask ^ PrevAgMask;
                }
                else
                {
                    AgMaskInitialized = true;
                }
                PrevAgMask = mask;
            }
        }

        public void ResolvePartTarget(PartTargetRef target)
        {
            if (target == null || !target.HasTarget) return;
            if (target.ResolvedVessel == Vessel && target.ResolvedRev == PartMapRev)
                return;

            target.ResolvedParts.Clear();
            target.ResolvedVessel = Vessel;
            target.ResolvedRev = PartMapRev;

            if (target.IncludeSymmetry && target.SymmetryPartIds.Count > 1)
            {
                int count = target.SymmetryPartIds.Count;
                for (int i = 0; i < count; i++)
                {
                    if (PartById.TryGetValue(target.SymmetryPartIds[i], out Part p) && p != null)
                        target.ResolvedParts.Add(p);
                }
            }
            else
            {
                if (PartById.TryGetValue(target.PrimaryPartId, out Part p) && p != null)
                    target.ResolvedParts.Add(p);
            }

            if (target.ResolvedParts.Count > 0)
                target.WasEverPresentInFlight = true;
        }

        public void GetVesselResource(int resourceId, out double amount, out double maxAmount)
        {
            for (int i = 0; i < _vResCount; i++)
            {
                if (_vResId[i] == resourceId)
                {
                    amount = _vResAmt[i];
                    maxAmount = _vResMax[i];
                    return;
                }
            }

            amount = 0.0;
            maxAmount = 0.0;
            if (Vessel != null)
            {
                Vessel.GetConnectedResourceTotals(resourceId, out amount, out maxAmount, true);
            }

            if (_vResCount < MaxCachedRes)
            {
                _vResId[_vResCount] = resourceId;
                _vResAmt[_vResCount] = amount;
                _vResMax[_vResCount] = maxAmount;
                _vResCount++;
            }
        }

        /// <summary>
        /// Computes resource totals for the active stage using ignited/active engines' connected PartSets
        /// (handles asparagus staging, crossfeed, and multi-stage propellants with zero allocations).
        /// Falls back to parts in inverseStage >= currentStage or whole vessel if no active engine uses that resource.
        /// </summary>
        public void GetActiveStageResource(int resourceId, out double amount, out double maxAmount)
        {
            for (int i = 0; i < _sResCount; i++)
            {
                if (_sResId[i] == resourceId)
                {
                    amount = _sResAmt[i];
                    maxAmount = _sResMax[i];
                    return;
                }
            }

            amount = 0.0;
            maxAmount = 0.0;

            if (Vessel != null)
            {
                int seenCount = 0;
                bool matchedEngine = false;
                int engCount = AllEngines.Count;

                // Pass 1: prefer currently burning (ignited & non-flameout) engines so hot-staging
                // ignores spent lower-stage engines that have already flamed out.
                for (int pass = 0; pass < 2 && !matchedEngine; pass++)
                {
                    for (int i = 0; i < engCount; i++)
                    {
                        ModuleEngines eng = AllEngines[i];
                        if (eng == null || eng.part == null) continue;
                        if (pass == 0)
                        {
                            if (!eng.EngineIgnited || eng.flameout || !eng.isOperational) continue;
                        }
                        else
                        {
                            if (!eng.EngineIgnited && eng.part.inverseStage < CurrentStage) continue;
                        }
                        if (!EngineUsesResource(eng, resourceId)) continue;

                        matchedEngine = true;
                        PartSet ps = eng.part.crossfeedPartSet;
                        if (ps != null)
                        {
                            bool alreadySeen = false;
                            for (int s = 0; s < seenCount; s++)
                            {
                                if (_seenPartSets[s] == ps)
                                {
                                    alreadySeen = true;
                                    break;
                                }
                            }
                            if (alreadySeen) continue;
                            if (seenCount < _seenPartSets.Length)
                                _seenPartSets[seenCount++] = ps;

                            ps.GetConnectedResourceTotals(resourceId, out double a, out double m, true);
                            amount += a;
                            maxAmount += m;
                        }
                        else
                        {
                            eng.part.GetConnectedResourceTotals(resourceId, out double a, out double m, true);
                            amount += a;
                            maxAmount += m;
                        }
                    }
                }

                // Clear scratch refs so we never hold dead PartSet references
                for (int s = 0; s < seenCount; s++)
                    _seenPartSets[s] = null;

                if (!matchedEngine)
                {
                    // Fallback: sum parts in current or already-activated stages
                    int pCount = Vessel.parts.Count;
                    for (int i = 0; i < pCount; i++)
                    {
                        Part p = Vessel.parts[i];
                        if (p == null || p.inverseStage < CurrentStage) continue;
                        PartResource pr = p.Resources.Get(resourceId);
                        if (pr != null && pr.flowState)
                        {
                            amount += pr.amount;
                            maxAmount += pr.maxAmount;
                        }
                    }

                    // If nothing found on staged parts (e.g. root batteries), fall back to whole vessel
                    if (maxAmount <= 0.0)
                    {
                        GetVesselResource(resourceId, out amount, out maxAmount);
                    }
                }
            }

            if (_sResCount < MaxCachedRes)
            {
                _sResId[_sResCount] = resourceId;
                _sResAmt[_sResCount] = amount;
                _sResMax[_sResCount] = maxAmount;
                _sResCount++;
            }
        }

        private static bool EngineUsesResource(ModuleEngines eng, int resourceId)
        {
            if (eng.propellants == null) return false;
            int count = eng.propellants.Count;
            for (int i = 0; i < count; i++)
            {
                Propellant pr = eng.propellants[i];
                if (pr != null && pr.id == resourceId)
                    return true;
            }
            return false;
        }
    }
}
