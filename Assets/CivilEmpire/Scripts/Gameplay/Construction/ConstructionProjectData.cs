using System;
using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using UnityEngine;

namespace CivilEmpire.Construction
{
    public enum ConstructionExpenseCategory
    {
        Materials = 0,
        Wages = 1,
        EquipmentRental = 2,
        Transportation = 3,
        InspectionAndPermit = 4
    }

    [Serializable]
    public sealed class ConstructionProjectMetadata
    {
        public string projectId;
        public string ownerId;
        public string plotId;
        public string buildingId;
        public string projectName;
        public ZoneType buildingType;
        public int floors;
        public double constructionBudget;
        public ConstructionProjectStatus status = ConstructionProjectStatus.NotStarted;
        public string startDateUtc;
        public bool isPaused;
        public float completionPercentage;
        public float baseSecondsPerStage = 10f;
    }

    [Serializable]
    public sealed class ConstructionExpenseLedger
    {
        public double materialPurchasesCost;
        public double workerWagesCost;
        public double equipmentRentalCost;
        public double transportationCost;
        public double inspectionFeesCost;
        public List<string> paymentKeys = new();

        public double TotalExpenses =>
            Math.Round(materialPurchasesCost + workerWagesCost + equipmentRentalCost + transportationCost + inspectionFeesCost, 2);

        public void RecordCost(ConstructionExpenseCategory category, double amount, string paymentKey = null)
        {
            if (amount <= 0 || double.IsNaN(amount) || double.IsInfinity(amount)) return;
            if (!string.IsNullOrEmpty(paymentKey))
            {
                if (paymentKeys.Contains(paymentKey)) return; // prevent duplicate expense counting
                paymentKeys.Add(paymentKey);
            }

            double val = Math.Round(amount, 2);
            switch (category)
            {
                case ConstructionExpenseCategory.Materials: materialPurchasesCost += val; break;
                case ConstructionExpenseCategory.Wages: workerWagesCost += val; break;
                case ConstructionExpenseCategory.EquipmentRental: equipmentRentalCost += val; break;
                case ConstructionExpenseCategory.Transportation: transportationCost += val; break;
                case ConstructionExpenseCategory.InspectionAndPermit: inspectionFeesCost += val; break;
            }
        }
    }

    [Serializable]
    public sealed class ConstructionQualityReport
    {
        public const string FictionalSimulationNotice =
            "Fictional in-game construction quality & safety simulation checks — does not replace real engineering approval.";

        public bool foundationDimensionsValid = true;
        public bool reinforcementPlacementValid = true;
        public bool concreteCuringComplete = true;
        public bool columnAndBeamPlacementValid = true;
        public bool structuralStageCompleted;
        public bool electricalAndPlumbingVerified;
        public bool workerSafetyPpeCompliant = true;
        public float overallQualityScore01 = 0.92f;
        public List<string> warnings = new();
        public List<string> blockingErrors = new();
        public string summary = "Quality checks initialized.";

        public bool IsSafeToProceed => blockingErrors.Count == 0;
    }

    [Serializable]
    public sealed class ConstructionInventoryEntry
    {
        public MaterialType material;
        public int quantity;
    }

    [Serializable]
    public sealed class WorkerAssignmentSaveRecord
    {
        public string workerId;
        public string plotId;
        public int xp;
    }

    [Serializable]
    public sealed class EquipmentStateSaveRecord
    {
        public string vehicleName;
        public bool isOwned;
        public bool isActiveOnSite;
    }

    [Serializable]
    public sealed class ConstructionProjectSaveRecord
    {
        public ConstructionProjectMetadata metadata;
        public ConstructionExpenseLedger expenses;
        public ConstructionLifecycleStage currentLifecycleStage;
        public float stageProgress01;
        public bool materialsAllocatedForCurrentStage;
        public bool[] completedStages = new bool[10];
        public bool safetyPpeEnforced = true;
        public float machineryMultiplier = 1.0f;
        public ArchitecturalDesignDocument designDocument;
        public FloorPlanBlueprint fallbackBlueprint;
        public ConstructionQualityReport qualityReport;
    }

    [Serializable]
    public sealed class ConstructionWorldSaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string savedUtc = string.Empty;
        public double offlineWalletSnapshot = 150000.0;
        public List<ConstructionInventoryEntry> inventory = new();
        public List<WorkerAssignmentSaveRecord> workerAssignments = new();
        public List<EquipmentStateSaveRecord> equipmentStates = new();
        public List<ConstructionProjectSaveRecord> projects = new();
    }

    /// <summary>
    /// Evaluates fictional in-game quality, curing, structural integrity, and worker PPE safety checks.
    /// </summary>
    public static class ConstructionQualityService
    {
        public static ConstructionQualityReport Evaluate(
            ConstructionLifecycleStage stage,
            float stageProgress01,
            bool[] completedStages,
            ArchitecturalDesignDocument doc,
            bool ppeEnforced,
            bool hasAssignedSupervisorOrCrew,
            bool strictSafetyChecks)
        {
            var r = new ConstructionQualityReport
            {
                workerSafetyPpeCompliant = ppeEnforced
            };

            if (!ppeEnforced)
            {
                r.warnings.Add("PPE Safety Check: Hard hats & high-visibility vests missing.");
                if (strictSafetyChecks)
                    r.blockingErrors.Add("Unsafe site conditions: Enable Worker PPE Safety Gear before continuing.");
            }

            if (doc != null)
            {
                doc.GetBuildingDimensions(out float bw, out float bl);
                r.foundationDimensionsValid = bw >= 4f && bl >= 4f;
                if (!r.foundationDimensionsValid)
                    r.blockingErrors.Add("Foundation dimensions below minimum 4x4m simulation footprint.");
            }

            bool foundDone = completedStages != null && completedStages.Length > 2 && completedStages[(int)ConstructionLifecycleStage.Foundation];
            bool structDone = completedStages != null && completedStages.Length > 3 && completedStages[(int)ConstructionLifecycleStage.StructuralFramework];
            bool mepDone = completedStages != null && completedStages.Length > 6 && completedStages[(int)ConstructionLifecycleStage.ElectricalAndPlumbing];

            r.reinforcementPlacementValid = stage < ConstructionLifecycleStage.Foundation || stageProgress01 >= 0.30f || foundDone;
            r.concreteCuringComplete = stage <= ConstructionLifecycleStage.Foundation ? (stage == ConstructionLifecycleStage.Foundation && stageProgress01 >= 0.85f) : foundDone;
            r.columnAndBeamPlacementValid = stage <= ConstructionLifecycleStage.StructuralFramework || structDone;
            r.structuralStageCompleted = structDone;
            r.electricalAndPlumbingVerified = mepDone;

            if (!hasAssignedSupervisorOrCrew && (int)stage >= (int)ConstructionLifecycleStage.StructuralFramework)
            {
                r.warnings.Add("No site supervisor or crew assigned — manual supervision slows schedule.");
            }

            float score = 0.88f;
            if (ppeEnforced) score += 0.06f; else score -= 0.18f;
            if (hasAssignedSupervisorOrCrew) score += 0.04f;
            r.overallQualityScore01 = Mathf.Clamp(score, 0.45f, 1.0f);
            r.summary = r.blockingErrors.Count > 0
                ? string.Join(" | ", r.blockingErrors)
                : $"Quality {r.overallQualityScore01 * 100f:F0}% • Safety: {(ppeEnforced ? "PPE OK" : "WARN")}";
            return r;
        }
    }

    /// <summary>
    /// Versioned SHA-256 checksummed Save/Resume manager for active construction projects,
    /// material inventory, worker assignments, equipment status, and expenses.
    /// </summary>
    public sealed class ConstructionSaveService
    {
        public const string DefaultSlotName = "construction_projects_v1";
        private readonly ISaveStorage _storage;

        public ConstructionSaveService(ISaveStorage storage = null)
        {
            _storage = storage ?? new LocalSaveService("CivilEmpireSaves");
        }

        public bool Save(ConstructionWorldSaveData data, string slotName = DefaultSlotName)
        {
            if (data == null) return false;
            data.saveVersion = ConstructionWorldSaveData.CurrentSchemaVersion;
            data.savedUtc = DateTime.UtcNow.ToString("O");
            _storage.SaveJson(slotName, JsonUtility.ToJson(data, true));
            return true;
        }

        public bool TryLoad(out ConstructionWorldSaveData data, string slotName = DefaultSlotName)
        {
            data = null;
            if (!_storage.TryLoadJson(slotName, out string json) || string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                data = JsonUtility.FromJson<ConstructionWorldSaveData>(json);
                if (data == null || data.saveVersion <= 0 || data.saveVersion > ConstructionWorldSaveData.CurrentSchemaVersion)
                    return false;
                data.inventory ??= new List<ConstructionInventoryEntry>();
                data.workerAssignments ??= new List<WorkerAssignmentSaveRecord>();
                data.equipmentStates ??= new List<EquipmentStateSaveRecord>();
                data.projects ??= new List<ConstructionProjectSaveRecord>();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ConstructionSaveService] Load failed '{slotName}': {ex.Message}");
                return false;
            }
        }

        public void Delete(string slotName = DefaultSlotName) => _storage.DeleteSlot(slotName);
    }
}
