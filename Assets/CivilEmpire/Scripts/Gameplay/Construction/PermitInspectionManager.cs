using System;
using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Workers;
using UnityEngine;

namespace CivilEmpire.Construction
{
    public readonly struct PermitOrInspectionChangedEvent : IGameEvent
    {
        public readonly string PlotId;
        public PermitOrInspectionChangedEvent(string plotId) => PlotId = plotId;
    }

    [Serializable]
    public sealed class PlotComplianceRecord
    {
        public string plotId;
        public string permitNumber;
        public string activeApplicationId = string.Empty;
        public PermitStatus permitStatus = PermitStatus.NotApplied;
        public InspectionStatus inspectionStatus = InspectionStatus.None;
        public float structuralQualityScore01 = 0.9f;
        public bool strictCheckpointGating;
        public string approvedBuildingId = string.Empty;
        public int approvedFloorCount;
        public float approvedBuiltUpAreaSqm;
        public string lastInspectorNotes = "Not inspected yet.";
        public bool[] checkpointPassed = new bool[7];
    }

    /// <summary>
    /// Centralized Phase 10 Government Municipal Authority:
    /// - 7 fictional city departments & district/zone rules
    /// - Complete building permit workflow (Draft -> Submitted -> UnderReview -> RevisionRequired/Approved/Rejected/Expired)
    /// - 7 construction checkpoint inspections reusing ConstructionQualityService
    /// - Violations, penalties, stop-work compliance & reinspections
    /// - Fictional in-game Occupancy Certificates & SHA-256 checksummed persistence
    /// </summary>
    public sealed class PermitInspectionManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        [SerializeField] private bool autoSaveChanges;

        private readonly List<GovernmentDepartmentProfile> _departments = new();
        private readonly Dictionary<string, PlotComplianceRecord> _records = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<PermitApplicationRecord> _applications = new();
        private readonly List<CheckpointInspectionReport> _inspectionReports = new();
        private readonly List<GovernmentViolationNotice> _violations = new();
        private readonly List<OccupancyCertificateRecord> _occupancyCertificates = new();
        private readonly HashSet<string> _processedFeeKeys = new();

        private GovernmentSaveService _saveService;
        private string _activeSaveSlot = GovernmentSaveService.DefaultSlotName;
        private int _currentReviewCycle = 1;
        private bool _initialized;

        public int CurrentReviewCycle => _currentReviewCycle;
        public IReadOnlyList<GovernmentDepartmentProfile> Departments { get { EnsureInitialized(); return _departments; } }
        public IReadOnlyList<PermitApplicationRecord> Applications => _applications;
        public IReadOnlyList<CheckpointInspectionReport> InspectionReports => _inspectionReports;
        public IReadOnlyList<GovernmentViolationNotice> Violations => _violations;
        public IReadOnlyList<OccupancyCertificateRecord> OccupancyCertificates => _occupancyCertificates;

        private void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
            _saveService ??= new GovernmentSaveService();
            if (!_initialized)
            {
                _initialized = true;
                SeedSevenDepartments();
            }
        }

        public void ConfigureSaveSlotForTests(string slotName, bool enableAutoSave = false)
        {
            EnsureInitialized();
            if (!string.IsNullOrWhiteSpace(slotName)) _activeSaveSlot = slotName;
            autoSaveChanges = enableAutoSave;
        }

        public PlotComplianceRecord GetRecord(string plotId)
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(plotId)) plotId = "UNKNOWN";
            if (!_records.TryGetValue(plotId, out var rec))
            {
                rec = new PlotComplianceRecord { plotId = plotId, checkpointPassed = new bool[7] };
                _records[plotId] = rec;
            }
            rec.checkpointPassed ??= new bool[7];
            if (rec.checkpointPassed.Length != 7) Array.Resize(ref rec.checkpointPassed, 7);
            return rec;
        }

        public GovernmentDepartmentProfile GetDepartment(string deptId)
        {
            EnsureInitialized();
            for (int i = 0; i < _departments.Count; i++)
            {
                if (_departments[i].departmentId == deptId) return _departments[i];
            }
            return null;
        }

        public GovernmentDepartmentProfile GetDepartmentForRole(GovernmentOfficerRole role)
        {
            EnsureInitialized();
            for (int i = 0; i < _departments.Count; i++)
            {
                if (_departments[i].officerRole == role) return _departments[i];
            }
            return _departments.Count > 0 ? _departments[0] : null;
        }

        public void SetStrictCheckpoints(string plotId, bool strict)
        {
            var rec = GetRecord(plotId);
            rec.strictCheckpointGating = strict;
        }

        public bool IsCheckpointPassed(string plotId, ConstructionCheckpointType checkpoint)
        {
            var rec = GetRecord(plotId);
            int idx = (int)checkpoint;
            return rec.checkpointPassed != null && idx >= 0 && idx < rec.checkpointPassed.Length && rec.checkpointPassed[idx];
        }

        public OccupancyCertificateRecord GetOccupancyCertificate(string plotId)
        {
            for (int i = _occupancyCertificates.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_occupancyCertificates[i].plotId, plotId, StringComparison.OrdinalIgnoreCase) &&
                    _occupancyCertificates[i].status == "Issued")
                {
                    return _occupancyCertificates[i];
                }
            }
            return null;
        }

        public bool HasUnresolvedViolations(string plotId)
        {
            for (int i = 0; i < _violations.Count; i++)
            {
                var v = _violations[i];
                if (string.Equals(v.plotId, plotId, StringComparison.OrdinalIgnoreCase) && !v.isResolved)
                    return true;
            }
            return false;
        }

        public double CalculatePermitFee(LandPlot plot, FloorPlanBlueprint bp)
        {
            if (plot == null || bp == null) return 1500;
            double zoneBase = plot.Zone switch
            {
                ZoneType.Residential => 1200,
                ZoneType.Commercial => 2800,
                ZoneType.Industrial => 2200,
                ZoneType.Agricultural => 900,
                ZoneType.MixedUse => 2400,
                _ => 1500
            };
            return Math.Round(zoneBase + bp.floors * 650.0, 2);
        }

        public double CalculateApplicationFee(LandPlot plot, ArchitecturalDesignDocument design, IReadOnlyList<string> departmentIds)
        {
            EnsureInitialized();
            if (plot == null) return 1500.0;
            int floors = design != null ? Math.Max(1, design.FloorCount) : 1;
            double deptFees = 0.0;
            if (departmentIds != null && departmentIds.Count > 0)
            {
                for (int i = 0; i < departmentIds.Count; i++)
                {
                    var d = GetDepartment(departmentIds[i]);
                    if (d != null) deptFees += d.baseApplicationFee;
                }
            }
            else
            {
                deptFees = 950.0;
            }
            double zoneFactor = plot.Zone switch
            {
                ZoneType.Commercial => 1.35,
                ZoneType.Industrial => 1.25,
                ZoneType.MixedUse => 1.20,
                ZoneType.Agricultural => 0.80,
                _ => 1.0
            };
            return Math.Round((deptFees + floors * 380.0) * zoneFactor, 2);
        }

        public PermitApplicationRecord CreatePermitDraft(
            LandPlot plot,
            ArchitecturalDesignDocument design,
            IReadOnlyList<string> departmentIds,
            string playerName = "Alex Mercer")
        {
            EnsureInitialized();
            var landMgr = FindAnyObjectByType<LandManager>();
            string pid = landMgr != null ? landMgr.LocalPlayerId : "local-player";

            var depts = new List<string>();
            if (departmentIds != null && departmentIds.Count > 0)
            {
                depts.AddRange(departmentIds);
            }
            else
            {
                depts.Add("dept_urban_planning");
                depts.Add("dept_building_permission");
                depts.Add("dept_land_zoning");
                depts.Add("dept_fire_safety");
                if (plot != null && (plot.Zone == ZoneType.Industrial || plot.Zone == ZoneType.Agricultural))
                    depts.Add("dept_environmental");
            }

            double fee = CalculateApplicationFee(plot, design, depts);
            var app = new PermitApplicationRecord
            {
                applicationId = $"PRM-APP-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                applicantPlayerId = pid,
                applicantPlayerName = playerName,
                plotId = plot != null ? plot.PlotId : string.Empty,
                districtName = plot != null ? plot.DistrictName : string.Empty,
                zone = plot != null ? plot.Zone : ZoneType.Residential,
                buildingId = design != null ? design.buildingId : string.Empty,
                projectName = design != null ? design.buildingName : "Draft Project",
                floors = design != null ? design.FloorCount : 1,
                builtUpAreaSqm = design != null ? (float)design.TotalBuiltUpAreaSqm : 0f,
                selectedDepartmentIds = depts,
                status = PermitApplicationStatus.Draft,
                applicationFee = fee,
                submittedCycleIndex = _currentReviewCycle,
                expiryCycleIndex = _currentReviewCycle + 20
            };
            _applications.Add(app);
            EventBus.Publish(new PermitOrInspectionChangedEvent(app.plotId));
            return app;
        }

        public bool TrySubmitAndReviewPermitApplication(
            LandPlot plot,
            ArchitecturalDesignDocument design,
            IReadOnlyList<string> departmentIds,
            string idempotencyKey,
            bool enforceAllCheckpoints,
            out PermitApplicationRecord application,
            out string message)
        {
            EnsureInitialized();
            application = null;
            message = string.Empty;

            if (plot == null || design == null)
            {
                message = "Select an owned plot and an architectural design first.";
                return false;
            }

            var landMgr = FindAnyObjectByType<LandManager>();
            string playerId = landMgr != null ? landMgr.LocalPlayerId : "local-player";

            if (economy == null || economy.ActiveMode != GameModeType.FreeBuild)
            {
                if (!plot.IsOwned || !plot.IsOwnedBy(playerId))
                {
                    message = $"Ownership required: {plot.PlotId} is not owned by the active player.";
                    return false;
                }
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? $"PRM-{plot.PlotId}-{design.buildingId}-{DateTime.UtcNow.Ticks}"
                : idempotencyKey.Trim();
            if (_processedFeeKeys.Contains(key))
            {
                message = $"Duplicate permit application fee blocked for key '{key}'.";
                return false;
            }

            var regs = ArchZoningRegulations.ForDistrictAndZone(plot.DistrictName, plot.Zone, plot.MaxAllowedFloors);
            var valReport = ArchitecturalValidationService.Validate(design, plot, playerId, regs);

            application = CreatePermitDraft(plot, design, departmentIds, landMgr != null ? plot.OwnerName : "Alex Mercer");
            application.idempotencyKey = key;
            application.designValidationSummary = valReport.BuildSummaryText();
            application.enforceStrictCheckpoints = enforceAllCheckpoints;
            application.submittedUtc = DateTime.UtcNow.ToString("O");
            application.status = PermitApplicationStatus.Submitted;

            if (economy != null && economy.ActiveMode != GameModeType.FreeBuild)
            {
                if (!economy.TryDebit(application.applicationFee, $"Permit Application Fee ({plot.PlotId})", out _, plot.PlotId, key))
                {
                    application.status = PermitApplicationStatus.Rejected;
                    application.reviewDecisionNotes = $"Insufficient funds for municipal fee (${application.applicationFee:N0}).";
                    message = application.reviewDecisionNotes;
                    EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
                    return false;
                }
            }
            _processedFeeKeys.Add(key);
            application.isFeePaid = true;

            if (regs.requireEnvironmentalClearance && !application.selectedDepartmentIds.Contains("dept_environmental"))
            {
                application.status = PermitApplicationStatus.RevisionRequired;
                application.reviewingOfficerName = "Dr. Aria Lin (Environmental Dept)";
                application.reviewDecisionNotes = $"Revision Required: {plot.Zone} projects require Environmental Department sign-off.";
                application.decidedUtc = DateTime.UtcNow.ToString("O");
                var compRev = GetRecord(plot.PlotId);
                compRev.permitStatus = PermitStatus.PendingReview;
                compRev.lastInspectorNotes = application.reviewDecisionNotes;
                message = application.reviewDecisionNotes;
                if (autoSaveChanges) SaveGovernmentState();
                EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
                return false;
            }

            if (!valReport.IsValid)
            {
                application.status = PermitApplicationStatus.RevisionRequired;
                application.reviewingOfficerName = "Arthur Pendelton (City Planner)";
                application.reviewDecisionNotes = $"Revision Required: {valReport.BuildSummaryText()}";
                application.decidedUtc = DateTime.UtcNow.ToString("O");

                var compRej = GetRecord(plot.PlotId);
                compRej.permitStatus = PermitStatus.Rejected;
                compRej.lastInspectorNotes = application.reviewDecisionNotes;
                message = application.reviewDecisionNotes;
                if (autoSaveChanges) SaveGovernmentState();
                EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
                return false;
            }

            // Approve application & issue official in-game Building Permit
            design.status = ArchDesignStatus.Approved;
            application.status = PermitApplicationStatus.Approved;
            application.reviewingOfficerName = "Arthur Pendelton (City Planner)";
            application.permitNumber = $"PERMIT-{plot.Zone.ToString()[..3].ToUpperInvariant()}-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}";
            application.reviewDecisionNotes = $"Approved by {application.selectedDepartmentIds.Count} municipal departments for {design.FloorCount}F {design.buildingType}.";
            application.decidedUtc = DateTime.UtcNow.ToString("O");

            var rec = GetRecord(plot.PlotId);
            rec.permitStatus = PermitStatus.Approved;
            rec.permitNumber = application.permitNumber;
            rec.activeApplicationId = application.applicationId;
            rec.approvedBuildingId = design.buildingId;
            rec.approvedFloorCount = design.FloorCount;
            rec.approvedBuiltUpAreaSqm = (float)design.TotalBuiltUpAreaSqm;
            rec.strictCheckpointGating = enforceAllCheckpoints;
            rec.lastInspectorNotes = application.reviewDecisionNotes;

            if (autoSaveChanges) SaveGovernmentState();
            EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
            message = $"Approved: {application.permitNumber}";
            return true;
        }

        public bool TryApproveApprovedDesign(LandPlot plot, ArchitecturalDesignDocument design, out string message)
        {
            if (design == null)
            {
                message = "Open the Architecture Editor and create a building design first.";
                return false;
            }
            if (design.status != ArchDesignStatus.Approved)
            {
                message = $"Design '{design.buildingName}' is '{design.status}'. Only Approved designs are eligible for Construction Phase.";
                return false;
            }
            if (plot != null && !string.Equals(design.ownedPlotId, plot.PlotId, StringComparison.OrdinalIgnoreCase))
            {
                message = $"Approved design belongs to plot '{design.ownedPlotId}', not '{plot.PlotId}'.";
                return false;
            }
            return TryApprovePermit(plot, design.ToFloorPlanBlueprint(), out message);
        }

        public bool TryApprovePermit(LandPlot plot, FloorPlanBlueprint bp, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            if (plot == null || bp == null)
            {
                message = "Select a plot and floor plan first.";
                return false;
            }

            if (economy == null || economy.ActiveMode != GameModeType.FreeBuild)
            {
                var landMgr = FindAnyObjectByType<LandManager>();
                string playerId = landMgr != null ? landMgr.LocalPlayerId : "local-player";
                if (!plot.IsOwned)
                {
                    message = "You must own this plot before applying for a permit.";
                    return false;
                }
                if (!plot.IsOwnedBy(playerId))
                {
                    message = $"Permit blocked: {plot.PlotId} is owned by {plot.OwnerName}.";
                    return false;
                }
            }

            if (!bp.Validate(plot.MaxAllowedFloors, out string validationMsg))
            {
                var rejected = GetRecord(plot.PlotId);
                rejected.permitStatus = PermitStatus.Rejected;
                rejected.lastInspectorNotes = validationMsg;
                message = validationMsg;
                EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
                return false;
            }

            double fee = CalculatePermitFee(plot, bp);
            if (economy != null && !economy.TryDebit(fee, $"Building Permit ({plot.PlotId})"))
            {
                message = $"Insufficient funds for permit fee (${fee:N0}).";
                return false;
            }

            var rec = GetRecord(plot.PlotId);
            rec.permitStatus = PermitStatus.Approved;
            rec.permitNumber = $"PERMIT-{plot.Zone.ToString()[..3].ToUpperInvariant()}-{UnityEngine.Random.Range(10000, 99999)}";
            rec.approvedFloorCount = bp.floors;
            rec.lastInspectorNotes = $"Zoning cleared for {bp.floors} floor(s) in {plot.Zone}.";
            message = $"Approved: {rec.permitNumber}";
            EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
            return true;
        }

        public bool TryRunCheckpointInspection(
            LandPlot plot,
            ConstructionCheckpointType checkpoint,
            bool simulateFailIfUnsafe,
            out CheckpointInspectionReport report,
            out string message)
        {
            EnsureInitialized();
            report = null;
            message = string.Empty;
            if (plot == null)
            {
                message = "No plot selected.";
                return false;
            }

            var rec = GetRecord(plot.PlotId);
            var site = plot.GetComponent<ConstructionSite>();

            // Check construction permit & active violations
            if ((economy == null || economy.ActiveMode != GameModeType.FreeBuild) &&
                rec.permitStatus != PermitStatus.Approved)
            {
                IssueViolationNotice(
                    plot.PlotId,
                    GovernmentViolationCategory.NoPermit,
                    "Construction Without Approved Permit",
                    $"Plot {plot.PlotId} has no approved building permit on file.",
                    "Apply and obtain an Approved Building Permit at Municipal Services.",
                    1250.0,
                    "Marcus Sterling (Building Inspector)");
                message = "Inspection Failed: No approved Building Permit. Violation notice issued.";
                return false;
            }

            bool ppeOk = site == null || site.SafetyPpeEnforced;
            var workers = FindAnyObjectByType<WorkerManager>();
            bool hasCrew = workers != null && workers.GetAssignedWorkersForPlot(plot.PlotId).Count > 0;

            var qc = ConstructionQualityService.Evaluate(
                site != null ? site.CurrentLifecycleStage : ConstructionLifecycleStage.SitePreparation,
                site != null ? site.StageProgress01 : 1f,
                site != null ? site.CompletedStages : null,
                site != null ? site.ActiveDesign : null,
                ppeOk,
                hasCrew,
                true);

            double fee = checkpoint switch
            {
                ConstructionCheckpointType.StructuralInspection => 750.0,
                ConstructionCheckpointType.FinalCompletionInspection => 1100.0,
                _ => 320.0
            };

            string feeKey = $"INSP-{plot.PlotId}-{checkpoint}-{_inspectionReports.Count + 1}";
            if (economy != null && economy.ActiveMode != GameModeType.FreeBuild &&
                !economy.TryDebit(fee, $"{checkpoint} ({plot.PlotId})", out _, plot.PlotId, feeKey))
            {
                message = $"Insufficient funds for {checkpoint} (${fee:N0}).";
                return false;
            }

            bool passed = qc.IsSafeToProceed && (!simulateFailIfUnsafe || qc.overallQualityScore01 >= 0.72f);
            if (!ppeOk)
            {
                passed = false;
                IssueViolationNotice(
                    plot.PlotId,
                    GovernmentViolationCategory.MissingSafetyEquipment,
                    "Missing Worker Safety PPE Gear",
                    $"Site inspection failed at {checkpoint} due to missing helmets & high-visibility vests.",
                    "Enable Worker PPE Safety Gear on site, pay fine, and request reinspection.",
                    850.0,
                    "Helena Brandt (Construction Safety)");
            }

            if (site != null && rec.approvedFloorCount > 0 && site.ActiveDesign != null &&
                site.ActiveDesign.FloorCount > rec.approvedFloorCount)
            {
                passed = false;
                IssueViolationNotice(
                    plot.PlotId,
                    GovernmentViolationCategory.UnauthorizedExtraFloors,
                    "Unauthorized Extra Floors Detected",
                    $"Design has {site.ActiveDesign.FloorCount} floors, exceeding permitted {rec.approvedFloorCount}.",
                    "Reduce floor count or submit a revised design application.",
                    1800.0,
                    "Devon Brooks (Zoning Officer)");
            }

            var (officerName, officerRole) = checkpoint switch
            {
                ConstructionCheckpointType.FireSafetyInspection => ("Chief Lucas Hale", GovernmentOfficerRole.FireSafetyInspector),
                ConstructionCheckpointType.SitePreparationInspection => ("Dr. Aria Lin", GovernmentOfficerRole.EnvironmentalOfficer),
                ConstructionCheckpointType.FinalCompletionInspection => ("Nora Alvarez", GovernmentOfficerRole.MunicipalOfficer),
                _ => ("Marcus Sterling", GovernmentOfficerRole.BuildingInspector)
            };

            report = new CheckpointInspectionReport
            {
                reportId = $"CIR-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                plotId = plot.PlotId,
                permitNumber = rec.permitNumber,
                checkpoint = checkpoint,
                outcome = passed ? CheckpointOutcome.Passed : CheckpointOutcome.CorrectionsRequested,
                qualityScore01 = qc.overallQualityScore01,
                safetyCompliant = ppeOk,
                materialsAndStageValid = site == null || site.HasStarted,
                officerName = officerName,
                officerRole = officerRole,
                findingsSummary = passed
                    ? $"{checkpoint} PASSED ({qc.overallQualityScore01 * 100f:F0}% quality) by {officerName}."
                    : $"Corrections required at {checkpoint}: {qc.summary}",
                correctionInstructions = passed ? string.Empty : "Resolve PPE/quality violations and request reinspection.",
                inspectionFee = fee,
                inspectedUtc = DateTime.UtcNow.ToString("O")
            };
            _inspectionReports.Add(report);

            if (!passed)
            {
                rec.inspectionStatus = InspectionStatus.Failed;
                rec.lastInspectorNotes = report.findingsSummary;
                if (autoSaveChanges) SaveGovernmentState();
                EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
                message = report.findingsSummary;
                return false;
            }

            rec.checkpointPassed[(int)checkpoint] = true;
            rec.structuralQualityScore01 = Mathf.Clamp((rec.structuralQualityScore01 + qc.overallQualityScore01) * 0.5f, 0.75f, 1.0f);
            rec.lastInspectorNotes = report.findingsSummary;

            if (checkpoint == ConstructionCheckpointType.StructuralInspection &&
                rec.inspectionStatus < InspectionStatus.StructuralPassed)
            {
                rec.inspectionStatus = InspectionStatus.StructuralPassed;
            }
            else if (checkpoint == ConstructionCheckpointType.FinalCompletionInspection)
            {
                rec.inspectionStatus = InspectionStatus.OccupancyCertified;
                IssueOccupancyCertificate(plot, site, rec, out _);
            }

            if (economy != null) economy.AddPlayerXp(checkpoint == ConstructionCheckpointType.FinalCompletionInspection ? 200 : 85);
            if (autoSaveChanges) SaveGovernmentState();
            EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
            message = report.findingsSummary;
            return true;
        }

        public bool TryPassStructuralInspection(LandPlot plot, out string notes)
        {
            return TryRunCheckpointInspection(plot, ConstructionCheckpointType.StructuralInspection, false, out _, out notes);
        }

        public bool TryPassFinalOccupancyInspection(LandPlot plot, out string notes)
        {
            return TryRunCheckpointInspection(plot, ConstructionCheckpointType.FinalCompletionInspection, false, out _, out notes);
        }

        public bool IssueOccupancyCertificate(
            LandPlot plot,
            ConstructionSite site,
            PlotComplianceRecord rec,
            out OccupancyCertificateRecord cert)
        {
            cert = null;
            if (plot == null || rec == null) return false;
            if (rec.inspectionStatus != InspectionStatus.OccupancyCertified) return false;

            var existing = GetOccupancyCertificate(plot.PlotId);
            if (existing != null)
            {
                cert = existing; // Prevent duplicate Occupancy Certificate
                return true;
            }

            var landMgr = FindAnyObjectByType<LandManager>();
            int floors = site?.ActiveDesign != null ? site.ActiveDesign.FloorCount : (site?.ActiveBlueprint?.floors ?? Math.Max(1, rec.approvedFloorCount));
            float builtArea = site?.ActiveDesign != null && site.ActiveDesign.TotalBuiltUpAreaSqm > 1f
                ? (float)site.ActiveDesign.TotalBuiltUpAreaSqm
                : (float)(plot.AreaSqm * 0.55 * floors);

            cert = new OccupancyCertificateRecord
            {
                certificateId = $"OCC-{plot.PlotId}-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}",
                playerName = !string.IsNullOrEmpty(plot.OwnerName) ? plot.OwnerName : (landMgr != null ? plot.OwnerName : "Alex Mercer"),
                plotId = plot.PlotId,
                projectOrBuildingId = site?.ProjectMetadata != null ? site.ProjectMetadata.projectId : (!string.IsNullOrEmpty(rec.approvedBuildingId) ? rec.approvedBuildingId : plot.PlotId),
                buildingType = plot.Zone,
                floors = floors,
                builtUpAreaSqm = builtArea,
                inspectionResultSummary = $"PASSED ({rec.structuralQualityScore01 * 100f:F0}% Quality • All Required Checkpoints Verified)",
                issueDateUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"),
                verificationCode = $"CE-GOV-{Guid.NewGuid().ToString("N")[..10].ToUpperInvariant()}",
                status = "Issued"
            };
            _occupancyCertificates.Add(cert);
            EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
            return true;
        }

        public GovernmentViolationNotice IssueViolationNotice(
            string plotId,
            GovernmentViolationCategory category,
            string title,
            string reason,
            string correctionRequired,
            double penaltyAmount,
            string officerName)
        {
            var notice = new GovernmentViolationNotice
            {
                noticeId = $"VIO-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                plotId = plotId ?? string.Empty,
                category = category,
                title = title,
                violationReason = reason,
                correctionRequired = correctionRequired,
                penaltyAmount = Math.Round(Math.Max(100.0, penaltyAmount), 2),
                deadlineCycleIndex = _currentReviewCycle + 3,
                isPenaltyPaid = false,
                reinspectionRequested = false,
                isResolved = false,
                issuedByOfficer = officerName ?? "Municipal Compliance Unit",
                issuedUtc = DateTime.UtcNow.ToString("O")
            };
            _violations.Add(notice);
            if (autoSaveChanges) SaveGovernmentState();
            EventBus.Publish(new PermitOrInspectionChangedEvent(plotId));
            return notice;
        }

        public bool TryPayViolationPenalty(string noticeId, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            var notice = _violations.Find(v => v.noticeId == noticeId);
            if (notice == null)
            {
                message = "Violation notice not found.";
                return false;
            }
            if (notice.isPenaltyPaid)
            {
                message = "Violation penalty has already been paid (duplicate payment prevented).";
                return false;
            }

            string feeKey = $"PEN-{notice.noticeId}";
            if (_processedFeeKeys.Contains(feeKey))
            {
                message = "Duplicate penalty charge blocked.";
                return false;
            }
            if (economy == null || !economy.TryDebit(notice.penaltyAmount, $"Municipal Penalty ({notice.plotId}): {notice.title}", out _, notice.plotId, feeKey))
            {
                message = $"Insufficient funds to pay penalty (${notice.penaltyAmount:N0}).";
                return false;
            }

            _processedFeeKeys.Add(feeKey);
            notice.isPenaltyPaid = true;
            if (autoSaveChanges) SaveGovernmentState();
            EventBus.Publish(new PermitOrInspectionChangedEvent(notice.plotId));
            message = $"Paid ${notice.penaltyAmount:N0} penalty for {notice.noticeId}. Submit reinspection to clear notice.";
            return true;
        }

        public bool TryRequestReinspectionAndResolve(string noticeId, LandPlot plot, out string message)
        {
            EnsureInitialized();
            message = string.Empty;
            var notice = _violations.Find(v => v.noticeId == noticeId);
            if (notice == null)
            {
                message = "Violation notice not found.";
                return false;
            }
            if (!notice.isPenaltyPaid && (economy == null || economy.ActiveMode != GameModeType.FreeBuild))
            {
                message = $"Pay penalty (${notice.penaltyAmount:N0}) before requesting reinspection.";
                return false;
            }

            notice.reinspectionRequested = true;
            var site = plot != null ? plot.GetComponent<ConstructionSite>() : null;
            if (notice.category == GovernmentViolationCategory.MissingSafetyEquipment && site != null && !site.SafetyPpeEnforced)
            {
                message = "Reinspection failed: enable Worker PPE Safety Gear on site first!";
                return false;
            }
            if (notice.category == GovernmentViolationCategory.NoPermit && GetRecord(notice.plotId).permitStatus != PermitStatus.Approved)
            {
                message = "Reinspection failed: plot still requires an Approved Building Permit!";
                return false;
            }

            notice.isResolved = true;
            var rec = GetRecord(notice.plotId);
            if (rec.inspectionStatus == InspectionStatus.Failed)
                rec.inspectionStatus = InspectionStatus.None;

            if (autoSaveChanges) SaveGovernmentState();
            EventBus.Publish(new PermitOrInspectionChangedEvent(notice.plotId));
            message = $"Reinspection passed! Violation {notice.noticeId} resolved.";
            return true;
        }

        public void AdvanceReviewCycle()
        {
            _currentReviewCycle++;
            for (int i = 0; i < _applications.Count; i++)
            {
                var a = _applications[i];
                if ((a.status == PermitApplicationStatus.Submitted || a.status == PermitApplicationStatus.Draft) &&
                    _currentReviewCycle > a.expiryCycleIndex)
                {
                    a.status = PermitApplicationStatus.Expired;
                }
            }
        }

        public GovernmentSaveData ExportSaveData()
        {
            EnsureInitialized();
            var data = new GovernmentSaveData
            {
                currentReviewCycle = _currentReviewCycle,
                permitApplications = new List<PermitApplicationRecord>(_applications),
                inspectionReports = new List<CheckpointInspectionReport>(_inspectionReports),
                violations = new List<GovernmentViolationNotice>(_violations),
                occupancyCertificates = new List<OccupancyCertificateRecord>(_occupancyCertificates),
                processedFeeKeys = new List<string>(_processedFeeKeys)
            };
            foreach (var kv in _records) data.plotCompliance.Add(kv.Value);
            return data;
        }

        public void ApplySaveData(GovernmentSaveData data)
        {
            EnsureInitialized();
            if (data == null) return;
            _currentReviewCycle = Math.Max(1, data.currentReviewCycle);

            _records.Clear();
            if (data.plotCompliance != null)
            {
                for (int i = 0; i < data.plotCompliance.Count; i++)
                {
                    var r = data.plotCompliance[i];
                    if (r != null && !string.IsNullOrEmpty(r.plotId))
                    {
                        r.checkpointPassed ??= new bool[7];
                        _records[r.plotId] = r;
                    }
                }
            }
            _applications.Clear(); if (data.permitApplications != null) _applications.AddRange(data.permitApplications);
            _inspectionReports.Clear(); if (data.inspectionReports != null) _inspectionReports.AddRange(data.inspectionReports);
            _violations.Clear(); if (data.violations != null) _violations.AddRange(data.violations);
            _occupancyCertificates.Clear(); if (data.occupancyCertificates != null) _occupancyCertificates.AddRange(data.occupancyCertificates);

            _processedFeeKeys.Clear();
            if (data.processedFeeKeys != null)
                for (int i = 0; i < data.processedFeeKeys.Count; i++) _processedFeeKeys.Add(data.processedFeeKeys[i]);

            EventBus.Publish(new PermitOrInspectionChangedEvent(string.Empty));
        }

        public bool SaveGovernmentState(string slotName = null)
        {
            _saveService ??= new GovernmentSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            return _saveService.Save(ExportSaveData(), slot);
        }

        public bool LoadGovernmentState(string slotName = null)
        {
            _saveService ??= new GovernmentSaveService();
            string slot = string.IsNullOrWhiteSpace(slotName) ? _activeSaveSlot : slotName;
            if (!_saveService.TryLoad(out var data, slot)) return false;
            ApplySaveData(data);
            return true;
        }

        private void SeedSevenDepartments()
        {
            _departments.Clear();
            _departments.AddRange(new[]
            {
                new GovernmentDepartmentProfile
                {
                    departmentId = "dept_urban_planning", departmentName = "Department of Urban Planning", badgeCode = "DUP",
                    officeLocation = "City Hall North Wing — Room 101", servicesSummary = "District master planning, height clearances & skyline approvals",
                    processingTimeLabel = "1–2 Cycles", baseApplicationFee = 450,
                    officerRole = GovernmentOfficerRole.CityPlanningOfficer, officerName = "Arthur Pendelton"
                },
                new GovernmentDepartmentProfile
                {
                    departmentId = "dept_building_permission", departmentName = "Building Permission Department", badgeCode = "BPD",
                    officeLocation = "City Hall Plaza Desk A", servicesSummary = "Architectural plan scrutiny, structural blueprints & permits",
                    processingTimeLabel = "Immediate Review", baseApplicationFee = 600,
                    officerRole = GovernmentOfficerRole.BuildingInspector, officerName = "Marcus Sterling"
                },
                new GovernmentDepartmentProfile
                {
                    departmentId = "dept_land_zoning", departmentName = "Land and Zoning Department", badgeCode = "LZD",
                    officeLocation = "City Hall West Counter 2", servicesSummary = "Setback, FAR/FSI, land use & plot boundary verification",
                    processingTimeLabel = "1 Cycle", baseApplicationFee = 350,
                    officerRole = GovernmentOfficerRole.ZoningOfficer, officerName = "Devon Brooks"
                },
                new GovernmentDepartmentProfile
                {
                    departmentId = "dept_construction_safety", departmentName = "Construction Safety Department", badgeCode = "CSD",
                    officeLocation = "City Hall East Annex", servicesSummary = "Site PPE enforcement, scaffolding safety & reinforcement checks",
                    processingTimeLabel = "On-Site Inspection", baseApplicationFee = 320,
                    officerRole = GovernmentOfficerRole.BuildingInspector, officerName = "Helena Brandt"
                },
                new GovernmentDepartmentProfile
                {
                    departmentId = "dept_environmental", departmentName = "Environmental Department", badgeCode = "ENV",
                    officeLocation = "City Hall Green Pavilion", servicesSummary = "Green-cover compliance, runoff drainage & industrial clearances",
                    processingTimeLabel = "1–2 Cycles", baseApplicationFee = 420,
                    officerRole = GovernmentOfficerRole.EnvironmentalOfficer, officerName = "Dr. Aria Lin"
                },
                new GovernmentDepartmentProfile
                {
                    departmentId = "dept_fire_safety", departmentName = "Fire and Safety Department", badgeCode = "FSD",
                    officeLocation = "City Hall South Desk", servicesSummary = "Fire tender access, egress stair checks & occupancy fire clearance",
                    processingTimeLabel = "Stage 7 Checkpoint", baseApplicationFee = 380,
                    officerRole = GovernmentOfficerRole.FireSafetyInspector, officerName = "Chief Lucas Hale"
                },
                new GovernmentDepartmentProfile
                {
                    departmentId = "dept_municipal_inspection", departmentName = "Municipal Inspection Department", badgeCode = "MID",
                    officeLocation = "City Hall Central Registry", servicesSummary = "Stage checkpoints, violation notices & Occupancy Certificates",
                    processingTimeLabel = "Same Cycle", baseApplicationFee = 500,
                    officerRole = GovernmentOfficerRole.MunicipalOfficer, officerName = "Nora Alvarez"
                }
            });
        }
    }
}
