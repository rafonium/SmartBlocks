using System;

namespace SmartBlocks.Model
{
    public enum ConditionMatchMode
    {
        All = 0, // AND
        Any = 1  // OR
    }

    public enum ProgramExecutionMode
    {
        Once = 0,
        AutoReset = 1
    }

    public enum ProgramState
    {
        Disabled = 0,
        Armed = 1,
        Delaying = 2,
        Done = 3,
        WaitingReset = 4,
        WaitingUnpack = 5
    }

    public enum ConditionType
    {
        Altitude = 0,
        Speed = 1,
        Orbit = 2,
        Resource = 3,
        SRBMonitor = 4,
        Atmosphere = 5,
        FlightEvent = 6,
        VesselSituation = 7,
        CommNet = 8,
        Proximity = 9,
        RadioSignal = 10,
        ProgramFinished = 11
    }

    public enum ActionType
    {
        Stage = 0,
        ActionGroup = 1,
        Throttle = 2,
        SASMode = 3,
        PartFuelFlow = 4,
        SendRadio = 5,
        StopTimeWarp = 6,
        ControlProgram = 7,
        Alert = 8,
        PartAction = 9
    }

    public enum CompareOp
    {
        CrossUp = 0,
        CrossDown = 1,
        CrossEither = 2,
        Above = 3,
        Below = 4
    }

    public enum DistanceUnit
    {
        Meters = 0,
        Kilometers = 1
    }

    public enum SpeedUnit
    {
        MetersPerSec = 0,
        KilometersPerSec = 1
    }

    public enum TimeUnit
    {
        Seconds = 0,
        Minutes = 1
    }

    public enum AltitudeMode
    {
        AGL = 0,
        ASL = 1
    }

    public enum SpeedMode
    {
        Surface = 0,
        Vertical = 1,
        Horizontal = 2,
        Orbital = 3
    }

    public enum OrbitMetric
    {
        Apoapsis = 0,
        Periapsis = 1,
        TimeToApoapsis = 2,
        TimeToPeriapsis = 3
    }

    public enum ResourceScope
    {
        ActiveStage = 0,
        EntireVessel = 1,
        SpecificPart = 2
    }

    public enum ResourceTrigger
    {
        Empty = 0,
        BelowPercent = 1,
        AbovePercent = 2,
        DrainingBelow = 3,
        FillingAbove = 4
    }

    public enum SrbScope
    {
        ActiveStage = 0,
        SpecificPart = 1
    }

    public enum SrbMode
    {
        FlameoutOrEmpty = 0,
        ThrustBelowWeight = 1,
        ThrustBelowPercent = 2
    }

    public enum AtmoMode
    {
        InVacuum = 0,
        InAtmosphere = 1,
        DynPressureAbove = 2,
        DynPressureBelow = 3
    }

    public enum FlightEventKind
    {
        OnStageActivated = 0,
        OnStageNumberReached = 1,
        OnActionGroupTriggered = 2,
        OnVesselSplit = 3,
        OnPartDetached = 4,
        OnMissionTimeReached = 5
    }

    public enum SituationTarget
    {
        Prelaunch = 0,
        Flying = 1,
        SubOrbital = 2,
        Orbiting = 3,
        Escaping = 4,
        Landed = 5,
        Splashed = 6,
        LandedOrSplashed = 7
    }

    public enum CommNetTarget
    {
        ConnectedHome = 0,
        KscLinkLost = 1,
        TotalSignalLoss = 2,
        AnySignalConnected = 3
    }

    public enum ProximitySource
    {
        RadioChannel = 0,
        TargetVessel = 1
    }

    public enum ActionGroupTarget
    {
        Custom01 = 0,
        Custom02 = 1,
        Custom03 = 2,
        Custom04 = 3,
        Custom05 = 4,
        Custom06 = 5,
        Custom07 = 6,
        Custom08 = 7,
        Custom09 = 8,
        Custom10 = 9,
        Light = 10,
        RCS = 11,
        SAS = 12,
        Brakes = 13,
        Gear = 14,
        Abort = 15
    }

    public enum ActionGroupOp
    {
        Toggle = 0,
        Activate = 1,
        Deactivate = 2
    }

    public enum SasModeTarget
    {
        Off = 0,
        StabilityAssist = 1,
        Prograde = 2,
        Retrograde = 3,
        Normal = 4,
        Antinormal = 5,
        RadialIn = 6,
        RadialOut = 7,
        Target = 8,
        AntiTarget = 9,
        Maneuver = 10
    }

    public enum PartFuelFlowOp
    {
        LockFlow = 0,
        UnlockFlow = 1,
        ToggleFlow = 2,
        DisableCrossfeed = 3,
        EnableCrossfeed = 4
    }

    public enum RadioCommandMode
    {
        SignalOnly = 0,
        RemoteStage = 1,
        RemoteActionGroup = 2,
        RemoteThrottle = 3
    }

    public enum ControlProgramOp
    {
        Enable = 0,
        Disable = 1,
        Reset = 2
    }

    public enum AlertMode
    {
        BeepAndMessage = 0,
        BeepOnly = 1,
        MessageOnly = 2
    }

    public enum PartFilterKind
    {
        AnyPart = 0,
        HasResources = 1,
        IsSRB = 2,
        HasResourcesOrCrossfeed = 3,
        HasActions = 4
    }

    /// <summary>
    /// Cached display labels to prevent string allocations during OnGUI and FixedUpdate.
    /// </summary>
    public static class BlockLabels
    {
        public static readonly string[] ConditionNames =
        {
            "Altitude",
            "Speed",
            "Orbit",
            "Resource",
            "SRB Monitor",
            "Atmosphere",
            "Flight Event",
            "Situation",
            "CommNet",
            "Proximity",
            "Radio Signal",
            "Program Done"
        };

        public static readonly string[] ActionNames =
        {
            "Stage",
            "Action Group",
            "Set Throttle",
            "SAS Mode",
            "Tank Fuel Flow",
            "Send Radio",
            "Stop Time Warp",
            "Control Program",
            "Beep / Message",
            "Part Action"
        };

        public static readonly string[] CompareNames =
        {
            "Ascent (Cross Up)",
            "Descent (Cross Down)",
            "Cross Either",
            "Above (>)",
            "Below (<)"
        };

        public static readonly string[] CompareShort =
        {
            "Up ^",
            "Down v",
            "Cross",
            ">",
            "<"
        };

        public static readonly string[] ProxCompareShort =
        {
            "Depart >",
            "Approach <",
            "Cross",
            ">",
            "<"
        };

        public static readonly string[] AltitudeModes = { "AGL", "ASL" };
        public static readonly string[] SpeedModes = { "Surface", "Vertical", "Horizontal", "Orbital" };
        public static readonly string[] OrbitMetrics = { "Apoapsis", "Periapsis", "Time to Ap", "Time to Pe" };
        public static readonly string[] ResourceScopes = { "Active Stage", "Entire Vessel", "Specific Part" };
        public static readonly string[] ResourceScopesShort = { "Stage", "Vessel", "Part" };
        public static readonly string[] ResourceTriggers = { "Empty (<= 0.1%)", "Below (< %)", "Above (> %)", "Draining Below (< %)", "Filling Above (> %)" };
        public static readonly string[] ResourceTriggersShort = { "Empty", "< %", "> %", "Drain <", "Fill >" };
        public static readonly string[] SrbScopes = { "Active Stage", "Specific Part" };
        public static readonly string[] SrbModes = { "Flameout / Empty", "Thrust <= Weight", "Thrust < %" };
        public static readonly string[] AtmoModes = { "In Vacuum", "In Atmosphere", "Dyn Press > kPa", "Dyn Press < kPa" };
        public static readonly string[] FlightEventNames =
        {
            "On Stage Fired",
            "Stage Number ==",
            "On AG Triggered",
            "On Vessel Split",
            "On Part Detached",
            "MET >="
        };
        public static readonly string[] SituationNames =
        {
            "Prelaunch",
            "Flying",
            "Sub-Orbital",
            "Orbiting",
            "Escaping",
            "Landed",
            "Splashed",
            "Landed/Splashed"
        };
        public static readonly string[] CommNetNames =
        {
            "Connected (KSC)",
            "KSC Link Lost",
            "Total Loss",
            "Any Signal"
        };
        public static readonly string[] ProximitySources = { "Radio Ch", "Target Vessel" };
        public static readonly string[] ActionGroupNames =
        {
            "AG 1", "AG 2", "AG 3", "AG 4", "AG 5",
            "AG 6", "AG 7", "AG 8", "AG 9", "AG 10",
            "Lights", "RCS", "SAS", "Brakes", "Gear", "Abort"
        };
        public static readonly string[] ActionGroupOps = { "Toggle", "Activate", "Deactivate" };
        public static readonly string[] PartActionModes = { "Activate", "Deactivate", "Toggle" };
        public static readonly string[] SasModeNames =
        {
            "SAS Off",
            "Stability",
            "Prograde",
            "Retrograde",
            "Normal",
            "Anti-Normal",
            "Radial In",
            "Radial Out",
            "Target",
            "Anti-Target",
            "Maneuver"
        };
        public static readonly string[] FuelFlowOps =
        {
            "Lock Flow",
            "Unlock Flow",
            "Toggle Flow",
            "Disable Crossfeed",
            "Enable Crossfeed"
        };
        public static readonly string[] RadioCommandNames =
        {
            "Signal Only",
            "Remote Stage",
            "Remote AG",
            "Remote Throttle"
        };
        public static readonly string[] ControlProgramOps = { "Enable", "Disable", "Reset" };
        public static readonly string[] AlertModes = { "Beep + Msg", "Beep Only", "Msg Only" };
        public static readonly string[] DistanceUnits = { "m", "km" };
        public static readonly string[] SpeedUnits = { "m/s", "km/s" };
        public static readonly string[] TimeUnits = { "sec", "min" };

        public static KSPActionGroup ToKspActionGroup(ActionGroupTarget target)
        {
            switch (target)
            {
                case ActionGroupTarget.Custom01: return KSPActionGroup.Custom01;
                case ActionGroupTarget.Custom02: return KSPActionGroup.Custom02;
                case ActionGroupTarget.Custom03: return KSPActionGroup.Custom03;
                case ActionGroupTarget.Custom04: return KSPActionGroup.Custom04;
                case ActionGroupTarget.Custom05: return KSPActionGroup.Custom05;
                case ActionGroupTarget.Custom06: return KSPActionGroup.Custom06;
                case ActionGroupTarget.Custom07: return KSPActionGroup.Custom07;
                case ActionGroupTarget.Custom08: return KSPActionGroup.Custom08;
                case ActionGroupTarget.Custom09: return KSPActionGroup.Custom09;
                case ActionGroupTarget.Custom10: return KSPActionGroup.Custom10;
                case ActionGroupTarget.Light: return KSPActionGroup.Light;
                case ActionGroupTarget.RCS: return KSPActionGroup.RCS;
                case ActionGroupTarget.SAS: return KSPActionGroup.SAS;
                case ActionGroupTarget.Brakes: return KSPActionGroup.Brakes;
                case ActionGroupTarget.Gear: return KSPActionGroup.Gear;
                case ActionGroupTarget.Abort: return KSPActionGroup.Abort;
                default: return KSPActionGroup.None;
            }
        }

        public static KSPActionGroup CustomAgFromOneBased(int ag1To10)
        {
            switch (ag1To10)
            {
                case 1: return KSPActionGroup.Custom01;
                case 2: return KSPActionGroup.Custom02;
                case 3: return KSPActionGroup.Custom03;
                case 4: return KSPActionGroup.Custom04;
                case 5: return KSPActionGroup.Custom05;
                case 6: return KSPActionGroup.Custom06;
                case 7: return KSPActionGroup.Custom07;
                case 8: return KSPActionGroup.Custom08;
                case 9: return KSPActionGroup.Custom09;
                case 10: return KSPActionGroup.Custom10;
                default: return KSPActionGroup.Custom01;
            }
        }
    }
}
