using System;
using System.Collections.Generic;
using System.Globalization;
using SmartBlocks.Engine;
using SmartBlocks.Model;
using SmartBlocks.UI;

namespace SmartBlocks
{
    /// <summary>
    /// Ultra-lightweight PartModule attached to ModuleCommand parts (crew pods & probe cores).
    /// Intentionally implements NO Update/FixedUpdate methods so Unity incurs 0.000 ms overhead on idle parts.
    /// All flight evaluation is coordinated centrally by SmartBlocksManager.
    /// </summary>
    public sealed class ModuleSmartBlocks : PartModule
    {
        [KSPField(guiActive = true, guiActiveEditor = true, guiName = "SmartBlocks")]
        public string pawStatus = "Idle";

        [KSPField(isPersistant = true)]
        public bool MasterArmed = true;

        [KSPField(isPersistant = true)]
        public bool RequireElectricCharge = true;

        [KSPField(isPersistant = true)]
        public int NextProgramId = 1;

        public readonly List<BlockProgram> Programs = new List<BlockProgram>(8);

        [NonSerialized] public Vessel LastKnownVessel;

        // Cached PAW status numbers to avoid string allocations when unchanged
        [NonSerialized] private int _lastPawArmed = -1;
        [NonSerialized] private int _lastPawDelaying = -1;
        [NonSerialized] private int _lastPawDone = -1;
        [NonSerialized] private bool _lastPawMaster = true;
        [NonSerialized] private int _lastPawTotal = -1;

        private static readonly string[] ArmedLabels =
        {
            "Idle", "1 Armed", "2 Armed", "3 Armed", "4 Armed",
            "5 Armed", "6 Armed", "7 Armed", "8 Armed", "9 Armed", "10 Armed"
        };

        [KSPEvent(guiActive = true, guiActiveEditor = true, guiName = "Open Program", active = true)]
        public void OpenProgramWindow()
        {
            SmartBlocksUI.OpenFor(this);
        }

        [KSPAction("Arm / Pause SmartBlocks")]
        public void ToggleMasterArmedAction(KSPActionParam param)
        {
            if (param.type == KSPActionType.Activate) MasterArmed = true;
            else if (param.type == KSPActionType.Deactivate) MasterArmed = false;
            else MasterArmed = !MasterArmed;
            NotifyProgramsChanged();
        }

        [KSPAction("Reset All Programs")]
        public void ResetAllProgramsAction(KSPActionParam param)
        {
            ResetAllPrograms();
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            LastKnownVessel = vessel;
            RefreshPawStatus(true);

            if (HighLogic.LoadedSceneIsFlight)
            {
                SmartBlocksManager.RegisterOrQueue(this);
            }
        }

        private void OnDestroy()
        {
            SmartBlocksManager.UnregisterOrDequeue(this);
            SmartBlocksUI.NotifyModuleDestroyed(this);
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            ConfigNode root = node.AddNode("SMARTBLOCKS_DATA");
            root.AddValue("armed", MasterArmed ? "1" : "0");
            root.AddValue("reqEC", RequireElectricCharge ? "1" : "0");
            root.AddValue("nextId", NextProgramId.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < Programs.Count; i++)
                Programs[i].Save(root);
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            ConfigNode root = node.GetNode("SMARTBLOCKS_DATA");
            if (root == null) return;

            Programs.Clear();
            MasterArmed = root.GetValue("armed") != "0";
            RequireElectricCharge = root.GetValue("reqEC") != "0";
            if (!int.TryParse(root.GetValue("nextId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out NextProgramId) || NextProgramId < 1)
                NextProgramId = 1;

            ConfigNode[] progNodes = root.GetNodes("PROGRAM");
            for (int i = 0; i < progNodes.Length; i++)
            {
                BlockProgram p = BlockProgram.Load(progNodes[i]);
                if (p.Id <= 0) p.Id = NextProgramId++;
                else if (p.Id >= NextProgramId) NextProgramId = p.Id + 1;
                Programs.Add(p);
            }

            RefreshPawStatus(true);
        }

        public override void OnCopy(PartModule fromModule)
        {
            base.OnCopy(fromModule);
            if (!(fromModule is ModuleSmartBlocks src)) return;

            MasterArmed = src.MasterArmed;
            RequireElectricCharge = src.RequireElectricCharge;
            NextProgramId = src.NextProgramId;
            Programs.Clear();
            for (int i = 0; i < src.Programs.Count; i++)
            {
                BlockProgram srcProg = src.Programs[i];
                BlockProgram clone = srcProg.DeepClone(srcProg.Id);
                Programs.Add(clone);
            }
            RefreshPawStatus(true);
        }

        public override string GetInfo()
        {
            return "<b>SmartBlocks Flight Computer</b>\nVisual IF -> DELAY -> THEN automation.\nReplaces SmartParts with zero extra parts.";
        }

        public BlockProgram CreateNewProgram(string templateKey = null)
        {
            int id = NextProgramId++;
            BlockProgram p = string.IsNullOrEmpty(templateKey)
                ? BlockProgram.CreateTemplate(id, "default")
                : BlockProgram.CreateTemplate(id, templateKey);
            Programs.Add(p);
            NotifyProgramsChanged();
            return p;
        }

        public BlockProgram DuplicateProgram(BlockProgram source)
        {
            if (source == null) return null;
            int id = NextProgramId++;
            BlockProgram copy = source.DeepClone(id);
            copy.Name = source.Name + " (Copy)";
            Programs.Add(copy);
            NotifyProgramsChanged();
            return copy;
        }

        public void DeleteProgram(BlockProgram prog)
        {
            if (prog == null) return;
            Programs.Remove(prog);
            NotifyProgramsChanged();
        }

        public void ResetAllPrograms()
        {
            for (int i = 0; i < Programs.Count; i++)
                Programs[i].ResetRuntime();
            NotifyProgramsChanged();
        }

        public BlockProgram FindProgramById(int id)
        {
            if (id <= 0) return null;
            for (int i = 0; i < Programs.Count; i++)
            {
                if (Programs[i].Id == id)
                    return Programs[i];
            }
            return null;
        }

        public void NotifyProgramsChanged()
        {
            RefreshPawStatus(false);
            if (HighLogic.LoadedSceneIsFlight)
            {
                SmartBlocksManager.RegisterOrQueue(this);
                if (SmartBlocksManager.Instance != null)
                    SmartBlocksManager.Instance.MarkRegistriesDirty();
            }
        }

        public void RefreshPawStatus(bool force = false)
        {
            int total = Programs.Count;
            int armed = 0;
            int delaying = 0;
            int done = 0;

            for (int i = 0; i < total; i++)
            {
                BlockProgram p = Programs[i];
                if (!p.Enabled) continue;
                if (p.State == ProgramState.Delaying || p.State == ProgramState.WaitingUnpack) delaying++;
                else if (p.State == ProgramState.Armed || p.State == ProgramState.WaitingReset) armed++;
                else if (p.State == ProgramState.Done) done++;
            }

            if (!force &&
                total == _lastPawTotal &&
                armed == _lastPawArmed &&
                delaying == _lastPawDelaying &&
                done == _lastPawDone &&
                MasterArmed == _lastPawMaster)
            {
                return;
            }

            _lastPawTotal = total;
            _lastPawArmed = armed;
            _lastPawDelaying = delaying;
            _lastPawDone = done;
            _lastPawMaster = MasterArmed;

            if (total == 0)
                pawStatus = "Empty";
            else if (!MasterArmed)
                pawStatus = "Paused";
            else if (delaying > 0)
                pawStatus = delaying == 1 ? "1 Delaying" : (delaying + " Delaying");
            else if (armed > 0)
                pawStatus = armed < ArmedLabels.Length ? ArmedLabels[armed] : (armed + " Armed");
            else if (done > 0)
                pawStatus = "All Done";
            else
                pawStatus = "Idle";
        }
    }
}
