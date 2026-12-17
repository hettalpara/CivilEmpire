using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using UnityEngine;

namespace CivilEmpire.Construction
{
    [Serializable]
    public sealed class GovernmentDepartmentProfile
    {
        public string departmentId;
        public string departmentName;
        public string badgeCode = "GOV";
        public string officeLocation = "City Hall Municipal Complex";
        public string servicesSummary;
        public string processingTimeLabel = "1 Review Cycle";
        public double baseApplicationFee = 450.0;
        public GovernmentOfficerRole officerRole;
        public string officerName = "Arthur Pendelton";
    }

    [Serializable]
    public sealed class PermitApplicationRecord
    {
        public string applicationId;
        public string idempotencyKey;
        public string applicantPlayerId = "local-player";
        public string applicantPlayerName = "Alex Mercer";
        public string plotId;
        public string districtName;
        public ZoneType zone;
        public string buildingId;
        public string projectName;
        public int floors;
        public float builtUpAreaSqm;
        public List<string> selectedDepartmentIds = new();
        public PermitApplicationStatus status = PermitApplicationStatus.Draft;
        public double applicationFee;
        public bool isFeePaid;
        public string designValidationSummary = string.Empty;
        public string reviewingOfficerName = string.Empty;
        public string reviewDecisionNotes = string.Empty;
        public string permitNumber = string.Empty;
        public bool enforceStrictCheckpoints = true;
        public int submittedCycleIndex = 1;
        public int expiryCycleIndex = 24;
        public string submittedUtc = string.Empty;
        public string decidedUtc = string.Empty;
    }

    [Serializable]
    public sealed class CheckpointInspectionReport
    {
        public string reportId;
        public string plotId;
        public string permitNumber;
        public ConstructionCheckpointType checkpoint;
        public CheckpointOutcome outcome = CheckpointOutcome.Pending;
        public float qualityScore01;
        public bool safetyCompliant;
        public bool materialsAndStageValid;
        public string officerName = "Marcus Sterling";
        public GovernmentOfficerRole officerRole = GovernmentOfficerRole.BuildingInspector;
        public string findingsSummary;
        public string correctionInstructions = string.Empty;
        public double inspectionFee;
        public string inspectedUtc = string.Empty;
    }

    [Serializable]
    public sealed class GovernmentViolationNotice
    {
        public string noticeId;
        public string plotId;
        public GovernmentViolationCategory category;
        public string title;
        public string violationReason;
        public string correctionRequired;
        public double penaltyAmount;
        public int deadlineCycleIndex;
        public bool isPenaltyPaid;
        public bool reinspectionRequested;
        public bool isResolved;
        public string issuedByOfficer = "Municipal Compliance Unit";
        public string issuedUtc = string.Empty;
    }

    [Serializable]
    public sealed class OccupancyCertificateRecord
    {
        public const string FictionalCertificateNotice =
            "Fictional Civil Empire in-game Occupancy Certificate — for gameplay simulation only, not a legal municipal title or approval.";

        public string certificateId;
        public string playerName;
        public string plotId;
        public string projectOrBuildingId;
        public ZoneType buildingType;
        public int floors;
        public float builtUpAreaSqm;
        public string inspectionResultSummary;
        public string issueDateUtc;
        public string verificationCode;
        public string status = "Issued"; // Issued, Revoked
    }

    [Serializable]
    public sealed class GovernmentSaveData
    {
        public const int CurrentSchemaVersion = 1;

        public int saveVersion = CurrentSchemaVersion;
        public string savedUtc = string.Empty;
        public int currentReviewCycle = 1;
        public List<PlotComplianceRecord> plotCompliance = new();
        public List<PermitApplicationRecord> permitApplications = new();
        public List<CheckpointInspectionReport> inspectionReports = new();
        public List<GovernmentViolationNotice> violations = new();
        public List<OccupancyCertificateRecord> occupancyCertificates = new();
        public List<string> processedFeeKeys = new();
    }

    public sealed class GovernmentSaveService
    {
        public const string DefaultSlotName = "civil_empire_government";
        private readonly LocalSaveService _io = new();

        public bool Save(GovernmentSaveData data, string slotName = DefaultSlotName)
        {
            if (data == null) return false;
            data.saveVersion = GovernmentSaveData.CurrentSchemaVersion;
            data.savedUtc = DateTime.UtcNow.ToString("O");
            _io.SaveJson(slotName, JsonUtility.ToJson(data, true));
            return true;
        }

        public bool TryLoad(out GovernmentSaveData data, string slotName = DefaultSlotName)
        {
            if (!_io.TryLoadJson(slotName, out string json) || string.IsNullOrEmpty(json))
            {
                data = new GovernmentSaveData();
                return false;
            }
            data = JsonUtility.FromJson<GovernmentSaveData>(json);
            if (data == null || data.saveVersion <= 0)
            {
                data = new GovernmentSaveData();
                return false;
            }
            data.plotCompliance ??= new List<PlotComplianceRecord>();
            data.permitApplications ??= new List<PermitApplicationRecord>();
            data.inspectionReports ??= new List<CheckpointInspectionReport>();
            data.violations ??= new List<GovernmentViolationNotice>();
            data.occupancyCertificates ??= new List<OccupancyCertificateRecord>();
            data.processedFeeKeys ??= new List<string>();
            data.currentReviewCycle = Math.Max(1, data.currentReviewCycle);
            return true;
        }

        public void Delete(string slotName = DefaultSlotName) => _io.DeleteSlot(slotName);
    }
}
