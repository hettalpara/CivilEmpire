using System;
using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Construction
{
    public readonly struct ConstructionStageUpdatedEvent : IGameEvent
    {
        public readonly string PlotId;
        public readonly ConstructionStageType Stage;
        public readonly float Progress01;
        public readonly bool IsCompleted;

        public ConstructionStageUpdatedEvent(string plotId, ConstructionStageType stage, float progress01, bool completed)
        {
            PlotId = plotId;
            Stage = stage;
            Progress01 = progress01;
            IsCompleted = completed;
        }
    }

    /// <summary>
    /// Full Phase 6 Construction Site Lifecycle Manager:
    /// - Enforces Ownership + Approved Design + Granted Permit
    /// - Executes 10 realistic stages (Site Preparation -> Inspection & Completion)
    /// - Consumes real inventory including Concrete cleanly (zero negative stock)
    /// - Evolves 3D building visuals continuously in real time
    /// - Tracks Quality, Worker Safety PPE, Budget Expenses, Pause/Resume & Save/Restore
    /// </summary>
    [RequireComponent(typeof(LandPlot))]
    public sealed class ConstructionSite : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private MaterialsMarketManager market;
        [SerializeField] private WorkerManager workers;
        [SerializeField] private PermitInspectionManager permits;

        [Header("Site Settings")]
        [SerializeField] private float baseWorkSecondsPerStage = 10f;
        [SerializeField] private bool strictSafetyEnforcement = true;

        private LandPlot _plot;
        private GameObject _structureRoot;
        private FloorPlanBlueprint _activeBlueprint;
        private ArchitecturalDesignDocument _activeDesign;
        private bool _materialsAllocatedForCurrentStage;
        private float _machineryMultiplier = 1.0f;
        private readonly bool[] _completedStages = new bool[10];
        private float _lastVisualProgress01 = -1f;
        private float _lastVisualSyncTime = -10f;

        public LandPlot Plot => _plot != null ? _plot : (_plot = GetComponent<LandPlot>());
        public FloorPlanBlueprint ActiveBlueprint => _activeBlueprint;
        public ArchitecturalDesignDocument ActiveDesign => _activeDesign;
        public ConstructionProjectMetadata ProjectMetadata { get; private set; }
        public ConstructionExpenseLedger Expenses { get; private set; } = new();
        public ConstructionQualityReport LatestQualityReport { get; private set; }

        public bool HasStarted { get; private set; }
        public bool IsPaused { get; private set; }
        public bool IsConstructionComplete { get; private set; }
        public bool SafetyPpeEnforced { get; private set; } = true;

        public ConstructionLifecycleStage CurrentLifecycleStage { get; private set; } = ConstructionLifecycleStage.SitePreparation;
        public ConstructionStageType CurrentStage => MapToLegacyStage(CurrentLifecycleStage);
        public float StageProgress01 { get; private set; }
        public double MaterialCostSpent => Expenses.materialPurchasesCost;
        public float MachineryMultiplier => _machineryMultiplier;
        public bool[] CompletedStages => _completedStages;

        public float TotalCompletion01
        {
            get
            {
                if (!HasStarted) return 0f;
                if (IsConstructionComplete) return 1f;
                return Mathf.Clamp01(((int)CurrentLifecycleStage + StageProgress01) / 10f);
            }
        }

        public float EstimatedRemainingSeconds
        {
            get
            {
                if (!HasStarted || IsConstructionComplete) return 0f;
                float mult = _machineryMultiplier * (workers != null ? workers.GetSiteLaborMultiplier(_plot.PlotId, CurrentStage) : 1f);
                float rate = Mathf.Max(0.25f, mult);
                float remainingStages = (9 - (int)CurrentLifecycleStage) + (1f - StageProgress01);
                return Mathf.Round((remainingStages * baseWorkSecondsPerStage) / rate);
            }
        }

        private void Awake()
        {
            _plot = GetComponent<LandPlot>();
            ResolveDeps();
        }

        private void ResolveDeps()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (market == null) market = FindAnyObjectByType<MaterialsMarketManager>();
            if (workers == null) workers = FindAnyObjectByType<WorkerManager>();
            if (permits == null) permits = FindAnyObjectByType<PermitInspectionManager>();
        }

        public void SetMachineryMultiplier(float multiplier)
        {
            _machineryMultiplier = Mathf.Clamp(multiplier, 1.0f, 3.5f);
        }

        public void SetSafetyPpeEnforced(bool enabled)
        {
            SafetyPpeEnforced = enabled;
            RunQualityAndSafetyCheck();
        }

        public void PauseProject()
        {
            if (!HasStarted || IsConstructionComplete) return;
            IsPaused = true;
            if (ProjectMetadata != null) ProjectMetadata.status = ConstructionProjectStatus.Paused;
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
        }

        public void ResumeProject()
        {
            if (!HasStarted || IsConstructionComplete) return;
            IsPaused = false;
            if (ProjectMetadata != null) ProjectMetadata.status = ConstructionProjectStatus.Active;
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
        }

        /// <summary>
        /// Phase 6 entry point: requires owned land + approved ArchitecturalDesignDocument + granted Building Permit.
        /// </summary>
        public bool TryStartFromApprovedDesign(ArchitecturalDesignDocument design, out string message)
        {
            ResolveDeps();
            if (design == null)
            {
                message = "No architectural design provided.";
                return false;
            }
            if (economy == null || economy.ActiveMode != GameModeType.FreeBuild)
            {
                var landMgr = FindAnyObjectByType<LandManager>();
                string playerId = landMgr != null ? landMgr.LocalPlayerId : "local-player";
                if (!_plot.IsOwned || !_plot.IsOwnedBy(playerId))
                {
                    message = $"Ownership required: you do not own {_plot.PlotId}.";
                    return false;
                }
                if (design.status != ArchDesignStatus.Approved)
                {
                    message = $"Design '{design.buildingName}' must be Approved before starting construction (Current: {design.status}).";
                    return false;
                }
                var compliance = permits != null ? permits.GetRecord(_plot.PlotId) : null;
                if (compliance == null || compliance.permitStatus != PermitStatus.Approved)
                {
                    message = "Approved Government Building Permit required before site preparation.";
                    return false;
                }
            }

            _activeDesign = design.DeepClone();
            return InitializeStartedProject(_activeDesign.ToFloorPlanBlueprint(), _activeDesign, out message);
        }

        // Backward-compatible overload used by Phase 1-3 & ConstructionGameplayTests
        public bool TryStartProject(FloorPlanBlueprint blueprint, out string message)
        {
            ResolveDeps();
            message = string.Empty;
            if (blueprint == null)
            {
                message = "No blueprint selected.";
                return false;
            }

            if (economy == null || economy.ActiveMode != GameModeType.FreeBuild)
            {
                var landMgr = FindAnyObjectByType<LandManager>();
                string playerId = landMgr != null ? landMgr.LocalPlayerId : "local-player";
                if (!_plot.IsOwned)
                {
                    message = "Purchase this land plot first.";
                    return false;
                }
                if (!_plot.IsOwnedBy(playerId))
                {
                    message = $"Construction blocked: {_plot.PlotId} belongs to {_plot.OwnerName}.";
                    return false;
                }
                var compliance = permits != null ? permits.GetRecord(_plot.PlotId) : null;
                if (compliance == null || compliance.permitStatus != PermitStatus.Approved)
                {
                    message = "Approved Government Building Permit required before excavation.";
                    return false;
                }
            }

            _activeDesign = ProgressiveConstructionVisualizer.ResolveDesign(_activeDesign, blueprint, _plot.PlotId);
            return InitializeStartedProject(blueprint, _activeDesign, out message);
        }

        private bool InitializeStartedProject(FloorPlanBlueprint bp, ArchitecturalDesignDocument design, out string message)
        {
            _activeBlueprint = bp;
            _activeDesign = design;
            HasStarted = true;
            IsPaused = false;
            IsConstructionComplete = false;
            CurrentLifecycleStage = ConstructionLifecycleStage.SitePreparation;
            StageProgress01 = 0f;
            _materialsAllocatedForCurrentStage = false;
            Array.Clear(_completedStages, 0, _completedStages.Length);
            Expenses = new ConstructionExpenseLedger();

            var landMgr = FindAnyObjectByType<LandManager>();
            ProjectMetadata = new ConstructionProjectMetadata
            {
                projectId = $"PRJ-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                ownerId = landMgr != null ? landMgr.LocalPlayerId : "local-player",
                plotId = _plot.PlotId,
                buildingId = _activeDesign.buildingId,
                projectName = _activeDesign.buildingName,
                buildingType = _plot.Zone,
                floors = _activeDesign.FloorCount,
                constructionBudget = _activeDesign.EstimateConstructionCost(),
                status = ConstructionProjectStatus.Active,
                startDateUtc = DateTime.UtcNow.ToString("O"),
                isPaused = false,
                completionPercentage = 0f,
                baseSecondsPerStage = baseWorkSecondsPerStage
            };

            if (_structureRoot != null) DestroyImmediate(_structureRoot);
            _structureRoot = new GameObject("ConstructedBuilding");
            _structureRoot.transform.SetParent(transform, false);

            var previewer = GetComponent<Blueprint3DPreviewer>();
            if (previewer != null) previewer.ClearPreview();

            RunQualityAndSafetyCheck();
            TryAllocateMaterialsForCurrentStage(out _);
            RebuildRealTimeVisuals();

            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
            message = $"Project {ProjectMetadata.projectId} started: Stage 1 (Site Preparation).";
            return true;
        }

        private void Update()
        {
            if (!HasStarted || IsConstructionComplete || IsPaused) return;

            if (!_materialsAllocatedForCurrentStage)
            {
                if (!TryAllocateMaterialsForCurrentStage(out _))
                {
                    if (ProjectMetadata != null) ProjectMetadata.status = ConstructionProjectStatus.BlockedByMaterials;
                    return;
                }
            }

            if (workers != null)
            {
                float workerMult = workers.GetSiteLaborMultiplier(_plot.PlotId, CurrentStage);
                if (workerMult > 1.01f)
                {
                    float autoDelta = (Time.deltaTime / Mathf.Max(2f, baseWorkSecondsPerStage)) * (workerMult - 1.0f) * _machineryMultiplier;
                    AdvanceWork(autoDelta);
                }
            }
        }

        public bool PerformManualWork(float workFraction, out string statusMessage)
        {
            statusMessage = string.Empty;
            if (!HasStarted)
            {
                statusMessage = "Start construction project on this plot first.";
                return false;
            }
            if (IsPaused)
            {
                statusMessage = "Construction is currently paused. Resume project to continue work.";
                return false;
            }
            if (IsConstructionComplete)
            {
                statusMessage = "Building already completed.";
                return false;
            }

            var qc = RunQualityAndSafetyCheck();
            if (!qc.IsSafeToProceed)
            {
                if (ProjectMetadata != null) ProjectMetadata.status = ConstructionProjectStatus.BlockedBySafety;
                statusMessage = qc.summary;
                return false;
            }

            if (IsBlockedByInspection(out string gateMsg))
            {
                if (ProjectMetadata != null) ProjectMetadata.status = ConstructionProjectStatus.BlockedByInspection;
                statusMessage = gateMsg;
                return false;
            }

            if (!_materialsAllocatedForCurrentStage && !TryAllocateMaterialsForCurrentStage(out string matMsg))
            {
                if (ProjectMetadata != null) ProjectMetadata.status = ConstructionProjectStatus.BlockedByMaterials;
                statusMessage = matMsg;
                return false;
            }

            if (ProjectMetadata != null) ProjectMetadata.status = ConstructionProjectStatus.Active;
            float boost = _machineryMultiplier * (workers != null ? workers.GetSiteLaborMultiplier(_plot.PlotId, CurrentStage) : 1f);
            AdvanceWork(workFraction * boost);
            statusMessage = $"Stage {(int)CurrentLifecycleStage + 1}/10 ({CurrentLifecycleStage}): {StageProgress01 * 100f:F0}%";
            return true;
        }

        public ConstructionQualityReport RunQualityAndSafetyCheck()
        {
            bool hasCrew = workers != null && workers.GetSiteLaborMultiplier(_plot.PlotId, CurrentStage) > 1.01f;
            LatestQualityReport = ConstructionQualityService.Evaluate(
                CurrentLifecycleStage,
                StageProgress01,
                _completedStages,
                _activeDesign,
                SafetyPpeEnforced,
                hasCrew,
                strictSafetyEnforcement);

            if (permits != null && _plot != null)
            {
                permits.GetRecord(_plot.PlotId).structuralQualityScore01 = LatestQualityReport.overallQualityScore01;
            }
            return LatestQualityReport;
        }

        public void RecordProjectExpense(ConstructionExpenseCategory category, double amount, string paymentKey = null)
        {
            Expenses ??= new ConstructionExpenseLedger();
            Expenses.RecordCost(category, amount, paymentKey);
        }

        public Dictionary<MaterialType, int> GetStageMaterialRequirements(ConstructionLifecycleStage stage)
        {
            double builtArea = _activeDesign != null ? Math.Max(20.0, _activeDesign.TotalBuiltUpAreaSqm) : 64.0;
            // Keep per-stage unit counts proportional & bounded so standard starter supply (120 units) covers all 10 stages cleanly
            float scale = Mathf.Clamp((float)(builtArea / 140.0), 0.75f, 2.2f);
            var req = new Dictionary<MaterialType, int>();

            switch (stage)
            {
                case ConstructionLifecycleStage.SitePreparation:
                    req[MaterialType.Wood] = Mathf.CeilToInt(2 * scale);
                    break;
                case ConstructionLifecycleStage.Excavation:
                    req[MaterialType.Wood] = Mathf.CeilToInt(2 * scale);
                    break;
                case ConstructionLifecycleStage.Foundation:
                    req[MaterialType.Concrete] = Mathf.CeilToInt(8 * scale);
                    req[MaterialType.Cement] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Aggregate] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Steel] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Wood] = Mathf.CeilToInt(4 * scale);
                    break;
                case ConstructionLifecycleStage.StructuralFramework:
                    req[MaterialType.Concrete] = Mathf.CeilToInt(10 * scale);
                    req[MaterialType.Steel] = Mathf.CeilToInt(10 * scale);
                    req[MaterialType.Cement] = Mathf.CeilToInt(8 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Aggregate] = Mathf.CeilToInt(8 * scale);
                    break;
                case ConstructionLifecycleStage.Brickwork:
                    req[MaterialType.Bricks] = Mathf.CeilToInt(12 * scale);
                    req[MaterialType.Cement] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(4 * scale);
                    break;
                case ConstructionLifecycleStage.Roofing:
                    req[MaterialType.Concrete] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Wood] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Tiles] = Mathf.CeilToInt(6 * scale);
                    break;
                case ConstructionLifecycleStage.ElectricalAndPlumbing:
                    req[MaterialType.Pipes] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Wires] = Mathf.CeilToInt(6 * scale);
                    break;
                case ConstructionLifecycleStage.Plastering:
                    req[MaterialType.Cement] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Sand] = Mathf.CeilToInt(4 * scale);
                    break;
                case ConstructionLifecycleStage.Finishing:
                    req[MaterialType.Tiles] = Mathf.CeilToInt(6 * scale);
                    req[MaterialType.Paint] = Mathf.CeilToInt(5 * scale);
                    req[MaterialType.Glass] = Mathf.CeilToInt(4 * scale);
                    req[MaterialType.Wood] = Mathf.CeilToInt(3 * scale);
                    break;
                case ConstructionLifecycleStage.InspectionAndCompletion:
                    break;
            }
            return req;
        }

        public ConstructionProjectSaveRecord ExportSaveRecord()
        {
            if (ProjectMetadata != null)
            {
                ProjectMetadata.isPaused = IsPaused;
                ProjectMetadata.completionPercentage = TotalCompletion01 * 100f;
            }
            return new ConstructionProjectSaveRecord
            {
                metadata = ProjectMetadata,
                expenses = Expenses,
                currentLifecycleStage = CurrentLifecycleStage,
                stageProgress01 = StageProgress01,
                materialsAllocatedForCurrentStage = _materialsAllocatedForCurrentStage,
                completedStages = (bool[])_completedStages.Clone(),
                safetyPpeEnforced = SafetyPpeEnforced,
                machineryMultiplier = _machineryMultiplier,
                designDocument = _activeDesign,
                fallbackBlueprint = _activeBlueprint,
                qualityReport = LatestQualityReport
            };
        }

        public void ApplySaveRecord(ConstructionProjectSaveRecord rec)
        {
            if (rec == null || rec.metadata == null) return;
            ProjectMetadata = rec.metadata;
            Expenses = rec.expenses ?? new ConstructionExpenseLedger();
            CurrentLifecycleStage = rec.currentLifecycleStage;
            StageProgress01 = Mathf.Clamp01(rec.stageProgress01);
            _materialsAllocatedForCurrentStage = rec.materialsAllocatedForCurrentStage || StageProgress01 > 0.001f;
            if (rec.completedStages != null && rec.completedStages.Length == 10)
                Array.Copy(rec.completedStages, _completedStages, 10);
            SafetyPpeEnforced = rec.safetyPpeEnforced;
            _machineryMultiplier = Mathf.Clamp(rec.machineryMultiplier, 1f, 3.5f);
            _activeDesign = rec.designDocument;
            _activeBlueprint = rec.fallbackBlueprint ?? _activeDesign?.ToFloorPlanBlueprint();
            IsPaused = rec.metadata.isPaused;
            IsConstructionComplete = rec.metadata.status == ConstructionProjectStatus.Completed;
            HasStarted = rec.metadata.status != ConstructionProjectStatus.NotStarted;
            LatestQualityReport = rec.qualityReport;

            if (HasStarted)
            {
                if (_structureRoot == null)
                {
                    _structureRoot = new GameObject("ConstructedBuilding");
                    _structureRoot.transform.SetParent(transform, false);
                }
                RebuildRealTimeVisuals();
            }
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, IsConstructionComplete));
        }

        public void ApplySyncedStageState(ConstructionStageType stage, float progress01, bool completed)
        {
            if (!HasStarted && _activeBlueprint == null)
            {
                _activeBlueprint = new FloorPlanBlueprint();
                _activeBlueprint.GenerateStarterLayout(_plot.Zone, 2);
                _activeDesign = ProgressiveConstructionVisualizer.ResolveDesign(null, _activeBlueprint, _plot.PlotId);
                HasStarted = true;
                if (_structureRoot == null)
                {
                    _structureRoot = new GameObject("ConstructedBuilding");
                    _structureRoot.transform.SetParent(transform, false);
                }
            }

            CurrentLifecycleStage = (ConstructionLifecycleStage)Mathf.Clamp((int)stage, 0, 9);
            for (int i = 0; i < (int)CurrentLifecycleStage; i++) _completedStages[i] = true;
            StageProgress01 = Mathf.Clamp01(progress01);
            if (completed)
            {
                for (int i = 0; i < 10; i++) _completedStages[i] = true;
                IsConstructionComplete = true;
                StageProgress01 = 1f;
            }
            RebuildRealTimeVisuals();
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, IsConstructionComplete));
        }

        /// <summary>
        /// Phase 11D cooperative construction authoritative visual sync:
        /// applies server-confirmed 11-task stage index (0..10), progress, pause state, and completion
        /// onto ProgressiveConstructionVisualizer without disturbing offline single-player ConstructionSites.
        /// </summary>
        public void ApplyAuthoritativeCoopProgress(int coopStageIndex0To10, float stageProgress01, bool paused, bool completed)
        {
            if (_plot == null) _plot = GetComponent<LandPlot>();
            if (!HasStarted && _activeBlueprint == null)
            {
                _activeBlueprint = new FloorPlanBlueprint();
                _activeBlueprint.GenerateStarterLayout(_plot != null ? _plot.Zone : ZoneType.Residential, 2);
                _activeDesign = ProgressiveConstructionVisualizer.ResolveDesign(null, _activeBlueprint, _plot != null ? _plot.PlotId : "COOP");
                HasStarted = true;
            }
            if (_structureRoot == null)
            {
                _structureRoot = new GameObject("ConstructedBuilding");
                _structureRoot.transform.SetParent(transform, false);
            }

            // Map 11 coop stages (0..10) onto ConstructionLifecycleStage (0..9) cleanly:
            // Coop 0..2 -> Stage 0..2 (SitePrep, Excavation, Foundation)
            // Coop 3..4 -> Stage 3 (StructuralFramework: Reinforcement 0..0.5, Columns/Beams 0.5..1.0)
            // Coop 5..10 -> Stage 4..9 (Brickwork, Roofing, MEP, Plastering, Finishing, Inspection)
            int mappedIdx;
            float mappedProg = Mathf.Clamp01(stageProgress01);
            if (coopStageIndex0To10 <= 2)
            {
                mappedIdx = coopStageIndex0To10;
            }
            else if (coopStageIndex0To10 == 3)
            {
                mappedIdx = 3;
                mappedProg = mappedProg * 0.5f;
            }
            else if (coopStageIndex0To10 == 4)
            {
                mappedIdx = 3;
                mappedProg = 0.5f + mappedProg * 0.5f;
            }
            else
            {
                mappedIdx = Mathf.Clamp(coopStageIndex0To10 - 1, 4, 9);
            }

            CurrentLifecycleStage = (ConstructionLifecycleStage)mappedIdx;
            for (int i = 0; i < 10; i++) _completedStages[i] = i < mappedIdx;
            StageProgress01 = mappedProg;
            IsPaused = paused;
            IsConstructionComplete = completed;

            if (ProjectMetadata != null)
            {
                ProjectMetadata.isPaused = paused;
                ProjectMetadata.status = completed ? ConstructionProjectStatus.Completed : (paused ? ConstructionProjectStatus.Paused : ConstructionProjectStatus.Active);
                ProjectMetadata.completionPercentage = TotalCompletion01 * 100f;
            }

            if (completed)
            {
                for (int i = 0; i < 10; i++) _completedStages[i] = true;
                StageProgress01 = 1f;
            }

            RebuildRealTimeVisuals();
            if (_plot != null)
            {
                EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, IsConstructionComplete));
            }
        }

        private bool IsBlockedByInspection(out string gateMessage)
        {
            gateMessage = string.Empty;
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return false;
            if (permits == null) return false;

            var rec = permits.GetRecord(_plot.PlotId);
            if (permits.HasUnresolvedViolations(_plot.PlotId))
            {
                gateMessage = "Work stopped: resolve open Municipal Violation Notices before continuing construction.";
                return true;
            }

            if (rec.strictCheckpointGating)
            {
                if ((int)CurrentLifecycleStage >= (int)ConstructionLifecycleStage.Excavation &&
                    !permits.IsCheckpointPassed(_plot.PlotId, ConstructionCheckpointType.SitePreparationInspection))
                {
                    gateMessage = "Site Preparation Inspection required before Excavation!";
                    return true;
                }
                if ((int)CurrentLifecycleStage >= (int)ConstructionLifecycleStage.Foundation &&
                    !permits.IsCheckpointPassed(_plot.PlotId, ConstructionCheckpointType.FoundationInspection))
                {
                    gateMessage = "Foundation Inspection required before Foundation concrete pour!";
                    return true;
                }
                if ((int)CurrentLifecycleStage >= (int)ConstructionLifecycleStage.StructuralFramework &&
                    !permits.IsCheckpointPassed(_plot.PlotId, ConstructionCheckpointType.ReinforcementInspection))
                {
                    gateMessage = "Reinforcement Inspection required before Structural Framework!";
                    return true;
                }
                if ((int)CurrentLifecycleStage >= (int)ConstructionLifecycleStage.ElectricalAndPlumbing &&
                    rec.inspectionStatus < InspectionStatus.StructuralPassed)
                {
                    gateMessage = "Structural Inspection required after Structural Framework before Electrical & Plumbing!";
                    return true;
                }
                if ((int)CurrentLifecycleStage >= (int)ConstructionLifecycleStage.Plastering &&
                    !permits.IsCheckpointPassed(_plot.PlotId, ConstructionCheckpointType.ElectricalAndPlumbingInspection))
                {
                    gateMessage = "Electrical & Plumbing Inspection required before Plastering!";
                    return true;
                }
                if ((int)CurrentLifecycleStage >= (int)ConstructionLifecycleStage.Finishing &&
                    !permits.IsCheckpointPassed(_plot.PlotId, ConstructionCheckpointType.FireSafetyInspection))
                {
                    gateMessage = "Fire Safety Inspection required before Finishing!";
                    return true;
                }
                return false;
            }

            if ((int)CurrentLifecycleStage >= (int)ConstructionLifecycleStage.ElectricalAndPlumbing &&
                rec.inspectionStatus < InspectionStatus.StructuralPassed)
            {
                gateMessage = "Structural Inspection required after Structural Framework before Electrical & Plumbing!";
                return true;
            }
            return false;
        }

        private bool TryAllocateMaterialsForCurrentStage(out string missingMessage)
        {
            missingMessage = string.Empty;
            if (_activeDesign == null && _activeBlueprint == null) return false;

            var req = GetStageMaterialRequirements(CurrentLifecycleStage);
            if (req.Count == 0)
            {
                _materialsAllocatedForCurrentStage = true;
                return true;
            }

            if (market != null && !market.TryConsumeMaterialsForSite(_plot != null ? _plot.PlotId : null, req, $"{CurrentLifecycleStage}"))
            {
                var missing = new List<string>();
                foreach (var kv in req)
                {
                    int have = market.GetQuantity(kv.Key);
                    if (have < kv.Value) missing.Add($"{kv.Key} ({have}/{kv.Value})");
                }
                missingMessage = "Need materials: " + string.Join(", ", missing);
                return false;
            }

            if (market != null)
            {
                double cost = 0;
                foreach (var kv in req) cost += market.QuotePrice(kv.Key, kv.Value);
                Expenses.RecordCost(ConstructionExpenseCategory.Materials, cost, $"MAT-{_plot.PlotId}-{CurrentLifecycleStage}");
            }

            _materialsAllocatedForCurrentStage = true;
            return true;
        }

        private void AdvanceWork(float delta01)
        {
            if (IsBlockedByInspection(out _)) return;

            StageProgress01 = Mathf.Clamp01(StageProgress01 + Mathf.Max(0f, delta01));
            if (ProjectMetadata != null) ProjectMetadata.completionPercentage = TotalCompletion01 * 100f;

            if (StageProgress01 >= 1f)
            {
                _lastVisualProgress01 = -1f;
                CompleteCurrentStage();
            }
            else if (Mathf.Abs(StageProgress01 - _lastVisualProgress01) >= 0.03f || Time.time - _lastVisualSyncTime >= 0.35f)
            {
                _lastVisualProgress01 = StageProgress01;
                _lastVisualSyncTime = Time.time;
                RebuildRealTimeVisuals();
                EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
            }
        }

        private void CompleteCurrentStage()
        {
            _completedStages[(int)CurrentLifecycleStage] = true;
            if (workers != null) workers.AwardSiteWorkersXp(_plot.PlotId, 35, CurrentLifecycleStage.ToString());
            if (economy != null) economy.AddPlayerXp(60);

            if (CurrentLifecycleStage == ConstructionLifecycleStage.InspectionAndCompletion)
            {
                IsConstructionComplete = true;
                StageProgress01 = 1f;
                if (ProjectMetadata != null)
                {
                    ProjectMetadata.status = ConstructionProjectStatus.Completed;
                    ProjectMetadata.completionPercentage = 100f;
                }
                RebuildRealTimeVisuals();
                RunQualityAndSafetyCheck();

                if (economy != null)
                {
                    float quality = permits != null ? permits.GetRecord(_plot.PlotId).structuralQualityScore01 : 0.9f;
                    int floors = _activeDesign != null ? _activeDesign.FloorCount : (_activeBlueprint?.floors ?? 1);
                    double val = EconomyMath.CalculatePropertyMarketValue(_plot.LandPrice, MaterialCostSpent, floors, _plot.Zone, quality);
                    economy.RegisterCompletedBuilding(val);
                }
                if (workers != null) workers.OnProjectCompletedOnPlot(_plot.PlotId);
                EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, 1f, true));
                return;
            }

            CurrentLifecycleStage = (ConstructionLifecycleStage)((int)CurrentLifecycleStage + 1);
            StageProgress01 = 0f;
            _materialsAllocatedForCurrentStage = false;
            RebuildRealTimeVisuals();
            TryAllocateMaterialsForCurrentStage(out _);
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
        }

        private void RebuildRealTimeVisuals()
        {
            if (_structureRoot == null) return;
            var doc = ProgressiveConstructionVisualizer.ResolveDesign(_activeDesign, _activeBlueprint, _plot.PlotId);
            ProgressiveConstructionVisualizer.RebuildProgress(
                _structureRoot.transform,
                doc,
                CurrentLifecycleStage,
                StageProgress01,
                _completedStages,
                IsConstructionComplete);
        }

        private static ConstructionStageType MapToLegacyStage(ConstructionLifecycleStage s) => s switch
        {
            ConstructionLifecycleStage.SitePreparation => ConstructionStageType.Excavation,
            ConstructionLifecycleStage.Excavation => ConstructionStageType.Excavation,
            ConstructionLifecycleStage.Foundation => ConstructionStageType.Foundation,
            ConstructionLifecycleStage.StructuralFramework => ConstructionStageType.Columns,
            ConstructionLifecycleStage.Brickwork => ConstructionStageType.Brickwork,
            ConstructionLifecycleStage.Roofing => ConstructionStageType.Slabs,
            ConstructionLifecycleStage.ElectricalAndPlumbing => ConstructionStageType.Plumbing,
            ConstructionLifecycleStage.Plastering => ConstructionStageType.Finishing,
            ConstructionLifecycleStage.Finishing => ConstructionStageType.Finishing,
            ConstructionLifecycleStage.InspectionAndCompletion => ConstructionStageType.Finishing,
            _ => ConstructionStageType.Finishing
        };
    }
}
