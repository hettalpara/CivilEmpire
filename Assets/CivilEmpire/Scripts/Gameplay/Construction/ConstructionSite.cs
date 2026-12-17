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
    /// Executes all 10 realistic 3D construction stages on a LandPlot from an approved FloorPlanBlueprint,
    /// consuming real materials, spawning structural geometry per stage, and gating on inspections.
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
        [SerializeField] private float baseWorkSecondsPerStage = 12f;

        private LandPlot _plot;
        private GameObject _structureRoot;
        private FloorPlanBlueprint _activeBlueprint;
        private bool _materialsAllocatedForCurrentStage;
        private float _machineryMultiplier = 1.0f;

        private readonly Dictionary<string, Material> _stageMaterials = new();

        public LandPlot Plot => _plot;
        public FloorPlanBlueprint ActiveBlueprint => _activeBlueprint;
        public bool HasStarted { get; private set; }
        public bool IsConstructionComplete { get; private set; }
        public ConstructionStageType CurrentStage { get; private set; } = ConstructionStageType.Excavation;
        public float StageProgress01 { get; private set; }
        public double MaterialCostSpent { get; private set; }
        public float MachineryMultiplier => _machineryMultiplier;

        private void Awake()
        {
            _plot = GetComponent<LandPlot>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            if (market == null) market = FindAnyObjectByType<MaterialsMarketManager>();
            if (workers == null) workers = FindAnyObjectByType<WorkerManager>();
            if (permits == null) permits = FindAnyObjectByType<PermitInspectionManager>();
        }

        public void SetMachineryMultiplier(float multiplier)
        {
            _machineryMultiplier = Mathf.Clamp(multiplier, 1.0f, 3.5f);
        }

        public bool TryStartProject(FloorPlanBlueprint blueprint, out string message)
        {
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

            _activeBlueprint = blueprint;
            HasStarted = true;
            IsConstructionComplete = false;
            CurrentStage = ConstructionStageType.Excavation;
            StageProgress01 = 0f;
            MaterialCostSpent = 0;
            _materialsAllocatedForCurrentStage = false;

            if (_structureRoot != null) Destroy(_structureRoot);
            _structureRoot = new GameObject("ConstructedBuilding");
            _structureRoot.transform.SetParent(transform, false);

            var previewer = GetComponent<Blueprint3DPreviewer>();
            if (previewer != null) previewer.ClearPreview();

            TryAllocateMaterialsForCurrentStage(out _);
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
            message = "Construction started: Stage 1 (Excavation).";
            return true;
        }

        private void Update()
        {
            if (!HasStarted || IsConstructionComplete) return;

            if (!_materialsAllocatedForCurrentStage)
            {
                if (!TryAllocateMaterialsForCurrentStage(out _)) return;
            }

            // NPC workers automatically advance the active stage
            if (workers != null)
            {
                float workerMult = workers.GetSiteLaborMultiplier(_plot.PlotId, CurrentStage);
                if (workerMult > 1.01f)
                {
                    float autoDelta = (Time.deltaTime / baseWorkSecondsPerStage) * (workerMult - 1.0f) * _machineryMultiplier;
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
            if (IsConstructionComplete)
            {
                statusMessage = "Building already completed.";
                return false;
            }

            if (IsBlockedByInspection(out string gateMsg))
            {
                statusMessage = gateMsg;
                return false;
            }

            if (!_materialsAllocatedForCurrentStage && !TryAllocateMaterialsForCurrentStage(out string matMsg))
            {
                statusMessage = matMsg;
                return false;
            }

            float boost = _machineryMultiplier * (workers != null ? workers.GetSiteLaborMultiplier(_plot.PlotId, CurrentStage) : 1f);
            AdvanceWork(workFraction * boost);
            statusMessage = $"Stage {CurrentStage}: {StageProgress01 * 100f:F0}%";
            return true;
        }

        public void ApplySyncedStageState(ConstructionStageType stage, float progress01, bool completed)
        {
            if (!HasStarted && _activeBlueprint == null)
            {
                _activeBlueprint = new FloorPlanBlueprint();
                _activeBlueprint.GenerateStarterLayout(_plot.Zone, 2);
                HasStarted = true;
                if (_structureRoot == null)
                {
                    _structureRoot = new GameObject("ConstructedBuilding");
                    _structureRoot.transform.SetParent(transform, false);
                }
            }

            while ((int)CurrentStage < (int)stage && !IsConstructionComplete)
            {
                SpawnGeometryForStage(CurrentStage);
                CurrentStage = (ConstructionStageType)((int)CurrentStage + 1);
            }

            StageProgress01 = Mathf.Clamp01(progress01);
            if (completed && !IsConstructionComplete)
            {
                SpawnGeometryForStage(CurrentStage);
                IsConstructionComplete = true;
                StageProgress01 = 1f;
            }
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, IsConstructionComplete));
        }

        private bool IsBlockedByInspection(out string gateMessage)
        {
            gateMessage = string.Empty;
            if (economy != null && economy.ActiveMode == GameModeType.FreeBuild) return false;
            if (permits == null) return false;

            var rec = permits.GetRecord(_plot.PlotId);
            if (CurrentStage == ConstructionStageType.Plumbing && rec.inspectionStatus < InspectionStatus.StructuralPassed)
            {
                gateMessage = "Structural Inspection required after Slabs before Plumbing!";
                return true;
            }
            return false;
        }

        private bool TryAllocateMaterialsForCurrentStage(out string missingMessage)
        {
            missingMessage = string.Empty;
            if (_activeBlueprint == null) return false;

            var req = _activeBlueprint.GetStageMaterialRequirements(CurrentStage);
            if (market != null && !market.TryConsumeMaterials(req))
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
                foreach (var kv in req)
                {
                    MaterialCostSpent += market.QuotePrice(kv.Key, kv.Value);
                }
            }

            _materialsAllocatedForCurrentStage = true;
            return true;
        }

        private void AdvanceWork(float delta01)
        {
            if (IsBlockedByInspection(out _)) return;

            StageProgress01 = Mathf.Clamp01(StageProgress01 + Mathf.Max(0f, delta01));
            if (StageProgress01 >= 1f)
            {
                CompleteCurrentStage();
            }
            else
            {
                EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
            }
        }

        private void CompleteCurrentStage()
        {
            SpawnGeometryForStage(CurrentStage);
            if (workers != null) workers.AwardSiteWorkersXp(_plot.PlotId, 35);
            if (economy != null) economy.AddPlayerXp(60);

            if (CurrentStage == ConstructionStageType.Finishing)
            {
                IsConstructionComplete = true;
                StageProgress01 = 1f;
                if (economy != null)
                {
                    float quality = permits != null ? permits.GetRecord(_plot.PlotId).structuralQualityScore01 : 0.9f;
                    double val = EconomyMath.CalculatePropertyMarketValue(_plot.LandPrice, MaterialCostSpent, _activeBlueprint.floors, _plot.Zone, quality);
                    economy.RegisterCompletedBuilding(val);
                }
                EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, 1f, true));
                return;
            }

            CurrentStage = (ConstructionStageType)((int)CurrentStage + 1);
            StageProgress01 = 0f;
            _materialsAllocatedForCurrentStage = false;
            TryAllocateMaterialsForCurrentStage(out _);
            EventBus.Publish(new ConstructionStageUpdatedEvent(_plot.PlotId, CurrentStage, StageProgress01, false));
        }

        private void SpawnGeometryForStage(ConstructionStageType stage)
        {
            if (_structureRoot == null || _activeBlueprint == null) return;

            float cs = _activeBlueprint.cellSizeMeters;
            float fh = _activeBlueprint.floorHeightMeters;
            float halfW = (_activeBlueprint.gridWidth * cs) * 0.5f;
            float halfD = (_activeBlueprint.gridDepth * cs) * 0.5f;

            switch (stage)
            {
                case ConstructionStageType.Excavation:
                    SpawnBlock("ExcavationPit", new Vector3(0, 0.04f, 0), new Vector3(halfW * 1.75f, 0.08f, halfD * 1.75f), new Color(0.36f, 0.25f, 0.16f));
                    break;

                case ConstructionStageType.Foundation:
                    SpawnBlock("FoundationMat", new Vector3(0, 0.15f, 0), new Vector3(halfW * 1.65f, 0.3f, halfD * 1.65f), new Color(0.55f, 0.56f, 0.54f));
                    break;

                case ConstructionStageType.SteelReinforcement:
                    BuildPerCell(BlueprintCellType.Column, (pos, f) =>
                        SpawnBlock($"Rebar_{f}", pos + Vector3.up * (fh * 0.5f), new Vector3(0.22f, fh, 0.22f), new Color(0.38f, 0.22f, 0.18f)));
                    break;

                case ConstructionStageType.Columns:
                    BuildPerCell(BlueprintCellType.Column, (pos, f) =>
                        SpawnBlock($"RC_Column_{f}", pos + Vector3.up * (fh * 0.5f), new Vector3(0.45f, fh, 0.45f), new Color(0.66f, 0.67f, 0.65f)));
                    break;

                case ConstructionStageType.Beams:
                    for (int f = 0; f < _activeBlueprint.floors; f++)
                    {
                        float y = (f + 1) * fh - 0.18f;
                        SpawnBlock($"Beam_N_{f}", new Vector3(0, y, halfD - cs * 1.5f), new Vector3(halfW * 1.5f, 0.36f, 0.34f), new Color(0.62f, 0.63f, 0.61f));
                        SpawnBlock($"Beam_S_{f}", new Vector3(0, y, -halfD + cs * 1.5f), new Vector3(halfW * 1.5f, 0.36f, 0.34f), new Color(0.62f, 0.63f, 0.61f));
                    }
                    break;

                case ConstructionStageType.Brickwork:
                    BuildPerCell(BlueprintCellType.Wall, (pos, f) =>
                        SpawnBlock($"BrickWall_{f}", pos + Vector3.up * (fh * 0.5f), new Vector3(cs, fh - 0.2f, 0.24f), new Color(0.70f, 0.31f, 0.22f)));
                    BuildPerCell(BlueprintCellType.Window, (pos, f) =>
                        SpawnBlock($"WinParapet_{f}", pos + Vector3.up * (fh * 0.18f), new Vector3(cs, fh * 0.36f, 0.24f), new Color(0.70f, 0.31f, 0.22f)));
                    break;

                case ConstructionStageType.Slabs:
                    for (int f = 0; f < _activeBlueprint.floors; f++)
                    {
                        float y = (f + 1) * fh;
                        SpawnBlock($"SlabFloor_{f}", new Vector3(0, y, 0), new Vector3(halfW * 1.6f, 0.24f, halfD * 1.6f), new Color(0.64f, 0.65f, 0.64f));
                    }
                    break;

                case ConstructionStageType.Plumbing:
                    SpawnBlock("PlumbingRiser", new Vector3(-halfW * 0.55f, _activeBlueprint.floors * fh * 0.5f, 0), new Vector3(0.2f, _activeBlueprint.floors * fh, 0.2f), new Color(0.15f, 0.55f, 0.85f));
                    break;

                case ConstructionStageType.ElectricalWork:
                    SpawnBlock("ElectricalPanel", new Vector3(halfW * 0.55f, _activeBlueprint.floors * fh * 0.5f, 0), new Vector3(0.24f, _activeBlueprint.floors * fh, 0.24f), new Color(0.92f, 0.72f, 0.12f));
                    break;

                case ConstructionStageType.Finishing:
                    Color facade = _plot.Zone switch
                    {
                        ZoneType.Residential => new Color(0.93f, 0.90f, 0.84f),
                        ZoneType.Commercial => new Color(0.76f, 0.84f, 0.92f),
                        ZoneType.Industrial => new Color(0.68f, 0.71f, 0.74f),
                        _ => Color.white
                    };
                    BuildPerCell(BlueprintCellType.Wall, (pos, f) =>
                        SpawnBlock($"Plaster_{f}", pos + Vector3.up * (fh * 0.5f), new Vector3(cs + 0.04f, fh - 0.15f, 0.28f), facade));
                    BuildPerCell(BlueprintCellType.Window, (pos, f) =>
                        SpawnBlock($"GlassPane_{f}", pos + Vector3.up * (fh * 0.62f), new Vector3(cs * 0.92f, fh * 0.52f, 0.08f), new Color(0.22f, 0.56f, 0.75f)));
                    BuildPerCell(BlueprintCellType.Door, (pos, f) =>
                        SpawnBlock($"TimberDoor_{f}", pos + Vector3.up * (fh * 0.42f), new Vector3(cs * 0.7f, fh * 0.82f, 0.12f), new Color(0.45f, 0.27f, 0.14f)));
                    break;
            }
        }

        private void BuildPerCell(BlueprintCellType targetType, Action<Vector3, int> builder)
        {
            float cs = _activeBlueprint.cellSizeMeters;
            float fh = _activeBlueprint.floorHeightMeters;
            float halfW = (_activeBlueprint.gridWidth * cs) * 0.5f;
            float halfD = (_activeBlueprint.gridDepth * cs) * 0.5f;

            for (int f = 0; f < _activeBlueprint.floors; f++)
            {
                float baseY = f * fh + 0.3f;
                for (int z = 0; z < _activeBlueprint.gridDepth; z++)
                {
                    for (int x = 0; x < _activeBlueprint.gridWidth; x++)
                    {
                        if (_activeBlueprint.GetCell(x, z) != targetType) continue;
                        Vector3 pos = new((x + 0.5f) * cs - halfW, baseY, (z + 0.5f) * cs - halfD);
                        builder(pos, f);
                    }
                }
            }
        }

        private void SpawnBlock(string name, Vector3 localPos, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(_structureRoot.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;

            string key = ColorUtility.ToHtmlStringRGBA(color);
            if (!_stageMaterials.TryGetValue(key, out var mat))
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader) { color = color };
                _stageMaterials[key] = mat;
            }
            var r = go.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = mat;
        }
    }
}
