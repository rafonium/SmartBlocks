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
    /// Implements IShipConstructIDChanges + onPartPersistentIdChanged + onEditorPartEvent so picked part targets
    /// survive craft reloads, orbital ID collisions, subassembly merges, symmetry edits, Alt+Click clones, and VAB Undo.
    /// </summary>
    public sealed class ModuleSmartBlocks : PartModule, IShipConstructIDChanges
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
        [NonSerialized] private bool _eventsHooked;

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
            NotifyProgramsChanged(recordEditorBackup: false);
        }

        [KSPAction("Reset All Programs")]
        public void ResetAllProgramsAction(KSPActionParam param)
        {
            ResetAllPrograms(recordEditorBackup: false);
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            LastKnownVessel = vessel;

            if (!_eventsHooked)
            {
                _eventsHooked = true;
                GameEvents.onPartPersistentIdChanged.Add(OnPartPersistentIdChanged);
                if (HighLogic.LoadedSceneIsEditor)
                {
                    GameEvents.onEditorPartEvent.Add(OnEditorPartEvent);
                    GameEvents.onEditorShipModified.Add(OnEditorShipModified);
                }
            }

            // Catch up cached labels/symmetry against the loaded craft without pushing an Undo step
            SyncAllTargetsWithCurrentCraft();
            RefreshPawStatus(true);

            if (HighLogic.LoadedSceneIsFlight)
            {
                SmartBlocksManager.RegisterOrQueue(this);
            }
        }

        private void OnDestroy()
        {
            if (_eventsHooked)
            {
                _eventsHooked = false;
                GameEvents.onPartPersistentIdChanged.Remove(OnPartPersistentIdChanged);
                GameEvents.onEditorPartEvent.Remove(OnEditorPartEvent);
                GameEvents.onEditorShipModified.Remove(OnEditorShipModified);
            }

            SmartBlocksManager.UnregisterOrDequeue(this);
            SmartBlocksUI.NotifyModuleDestroyed(this);
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);

            // Keep live symmetry/stage/label in sync right before craft, quicksave, or Undo backup serialization
            SyncAllTargetsWithCurrentCraft();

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

            // When Alt+Click clones a sub-stage containing both this command part and its targeted children,
            // remap any target inside the cloned subtree to the corresponding newly created child part.
            if (src.part != null && part != null && src.part != part)
            {
                var subtreeMap = new Dictionary<uint, uint>(16);
                BuildSubtreeIdMap(src.part, part, subtreeMap);
                if (subtreeMap.Count > 0)
                    RemapAllTargetPersistentIds(subtreeMap);
            }

            RefreshPawStatus(true);
        }

        /// <summary>
        /// Called automatically by KSP's ShipConstruct.LoadShip() whenever part persistentIds are
        /// regenerated on load, craft merge, subassembly import, or launch-time ID collision.
        /// </summary>
        void IShipConstructIDChanges.UpdatePersistentIDs(Dictionary<uint, uint> changedIDs)
        {
            if (changedIDs == null || changedIDs.Count == 0 || Programs.Count == 0) return;

            if (RemapAllTargetPersistentIds(changedIDs))
            {
                RefreshPawStatus(false);
                SmartBlocksUI.NotifyModuleTargetsRefreshed(this);
            }
        }

        private void OnPartPersistentIdChanged(uint vesselId, uint oldId, uint newId)
        {
            if (oldId == 0 || newId == 0 || oldId == newId || Programs.Count == 0) return;

            if (HighLogic.LoadedSceneIsFlight)
            {
                // Never remap our targets when another vessel's colliding part gets a new ID
                if (vessel != null && vesselId != 0 && vesselId != vessel.persistentId)
                    return;
            }
            else if (HighLogic.LoadedSceneIsEditor)
            {
                List<Part> shipParts = EditorLogic.fetch?.ship?.parts;
                if (shipParts != null && shipParts.Count > 0)
                {
                    // Guard against remapping if oldId is still alive on our ship while newId belongs elsewhere
                    bool oldOnShip = false;
                    bool newOnShip = false;
                    for (int i = 0; i < shipParts.Count; i++)
                    {
                        Part sp = shipParts[i];
                        if (sp == null) continue;
                        if (sp.persistentId == oldId) oldOnShip = true;
                        else if (sp.persistentId == newId) newOnShip = true;
                    }
                    if (oldOnShip && !newOnShip) return;
                }
            }

            bool changed = false;
            for (int p = 0; p < Programs.Count; p++)
            {
                BlockProgram prog = Programs[p];
                for (int c = 0; c < prog.Conditions.Count; c++)
                {
                    if (prog.Conditions[c].TargetPart.RemapSinglePersistentId(oldId, newId))
                        changed = true;
                }
                for (int a = 0; a < prog.Actions.Count; a++)
                {
                    if (prog.Actions[a].TargetPart.RemapSinglePersistentId(oldId, newId))
                        changed = true;
                }
            }

            if (changed)
            {
                if (HighLogic.LoadedSceneIsFlight && vessel != null && SmartBlocksManager.Instance != null)
                    SmartBlocksManager.Instance.GetOrCreateTelemetry(vessel)?.MarkStructureDirty();
                SmartBlocksUI.NotifyModuleTargetsRefreshed(this);
            }
        }

        private void OnEditorPartEvent(ConstructionEventType evt, Part evtPart)
        {
            if (Programs.Count == 0 || part == null) return;

            if (evt == ConstructionEventType.PartAttached ||
                evt == ConstructionEventType.PartSymmetryDeleted ||
                evt == ConstructionEventType.PartTweaked ||
                evt == ConstructionEventType.PartRootSelected ||
                evt == ConstructionEventType.PartDeleted)
            {
                SyncAllTargetsWithCurrentCraft();
                SmartBlocksUI.NotifyModuleTargetsRefreshed(this);
            }
        }

        private void OnEditorShipModified(ShipConstruct ship)
        {
            if (Programs.Count == 0 || part == null) return;
            SyncAllTargetsWithCurrentCraft();
            SmartBlocksUI.NotifyModuleTargetsRefreshed(this);
        }

        private bool RemapAllTargetPersistentIds(Dictionary<uint, uint> changedIDs)
        {
            bool changed = false;
            for (int p = 0; p < Programs.Count; p++)
            {
                BlockProgram prog = Programs[p];
                for (int c = 0; c < prog.Conditions.Count; c++)
                {
                    if (prog.Conditions[c].TargetPart.RemapPersistentIds(changedIDs))
                        changed = true;
                }
                for (int a = 0; a < prog.Actions.Count; a++)
                {
                    if (prog.Actions[a].TargetPart.RemapPersistentIds(changedIDs))
                        changed = true;
                }
            }
            return changed;
        }

        public bool SyncAllTargetsWithCurrentCraft()
        {
            if (Programs.Count == 0) return false;

            List<Part> craftParts = HighLogic.LoadedSceneIsEditor
                ? EditorLogic.fetch?.ship?.parts
                : vessel?.parts;

            if (craftParts == null || craftParts.Count == 0) return false;

            bool changed = false;
            for (int p = 0; p < Programs.Count; p++)
            {
                BlockProgram prog = Programs[p];
                for (int c = 0; c < prog.Conditions.Count; c++)
                {
                    if (prog.Conditions[c].TargetPart.SyncWithCraftParts(craftParts))
                        changed = true;
                }
                for (int a = 0; a < prog.Actions.Count; a++)
                {
                    if (prog.Actions[a].TargetPart.SyncWithCraftParts(craftParts))
                        changed = true;
                }
            }
            return changed;
        }

        private static void BuildSubtreeIdMap(Part src, Part dst, Dictionary<uint, uint> map)
        {
            if (src == null || dst == null) return;
            if (src.persistentId != 0 && dst.persistentId != 0 && src.persistentId != dst.persistentId)
                map[src.persistentId] = dst.persistentId;

            if (src.children == null || dst.children == null) return;
            int count = Math.Min(src.children.Count, dst.children.Count);
            for (int i = 0; i < count; i++)
            {
                Part sc = src.children[i];
                Part dc = dst.children[i];
                if (sc != null && dc != null && sc.partInfo != null && dc.partInfo != null &&
                    string.Equals(sc.partInfo.name, dc.partInfo.name, StringComparison.Ordinal))
                {
                    BuildSubtreeIdMap(sc, dc, map);
                }
            }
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

        public void ResetAllPrograms(bool recordEditorBackup = true)
        {
            for (int i = 0; i < Programs.Count; i++)
                Programs[i].ResetRuntime();
            NotifyProgramsChanged(recordEditorBackup);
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

        public void NotifyProgramsChanged(bool recordEditorBackup = true)
        {
            RefreshPawStatus(false);

            if (HighLogic.LoadedSceneIsFlight)
            {
                SmartBlocksManager.RegisterOrQueue(this);
                if (SmartBlocksManager.Instance != null)
                    SmartBlocksManager.Instance.MarkRegistriesDirty();
            }
            else if (HighLogic.LoadedSceneIsEditor && recordEditorBackup)
            {
                EditorLogic editor = EditorLogic.fetch;
                if (editor != null && editor.ship != null && part != null &&
                    editor.ship.parts.Count > 0 && editor.ship.parts.Contains(part))
                {
                    editor.SetBackup();
                }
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
