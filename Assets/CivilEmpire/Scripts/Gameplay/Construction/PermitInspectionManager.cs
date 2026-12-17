using System;
using System.Collections.Generic;
using CivilEmpire.Architecture;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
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
        public PermitStatus permitStatus = PermitStatus.NotApplied;
        public InspectionStatus inspectionStatus = InspectionStatus.None;
        public float structuralQualityScore01 = 0.9f;
        public string lastInspectorNotes = "Not inspected yet.";
    }

    /// <summary>
    /// Government zoning permissions, building permit fees, structural inspection (Stage 7),
    /// and final occupancy inspection (Stage 10).
    /// </summary>
    public sealed class PermitInspectionManager : MonoBehaviour
    {
        [SerializeField] private PlayerEconomyManager economy;
        private readonly Dictionary<string, PlotComplianceRecord> _records = new();

        private void Awake()
        {
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
        }

        public PlotComplianceRecord GetRecord(string plotId)
        {
            if (!_records.TryGetValue(plotId, out var rec))
            {
                rec = new PlotComplianceRecord { plotId = plotId };
                _records[plotId] = rec;
            }
            return rec;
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
            rec.lastInspectorNotes = $"Zoning cleared for {bp.floors} floor(s) in {plot.Zone}.";
            message = $"Approved: {rec.permitNumber}";
            EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
            return true;
        }

        public bool TryPassStructuralInspection(LandPlot plot, out string notes)
        {
            notes = string.Empty;
            if (plot == null) return false;
            var rec = GetRecord(plot.PlotId);
            double fee = 750.0;
            if (economy != null && !economy.TryDebit(fee, $"Structural Inspection ({plot.PlotId})"))
            {
                notes = $"Insufficient funds for structural inspection (${fee:N0}).";
                return false;
            }

            rec.structuralQualityScore01 = Mathf.Clamp(0.84f + UnityEngine.Random.Range(0f, 0.16f), 0.7f, 1.0f);
            rec.inspectionStatus = InspectionStatus.StructuralPassed;
            rec.lastInspectorNotes = $"Structural RC & Masonry verified ({rec.structuralQualityScore01 * 100f:F0}% quality).";
            notes = rec.lastInspectorNotes;
            if (economy != null) economy.AddPlayerXp(120);
            EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
            return true;
        }

        public bool TryPassFinalOccupancyInspection(LandPlot plot, out string notes)
        {
            notes = string.Empty;
            if (plot == null) return false;
            var rec = GetRecord(plot.PlotId);
            double fee = 1100.0;
            if (economy != null && !economy.TryDebit(fee, $"Final Occupancy Inspection ({plot.PlotId})"))
            {
                notes = $"Insufficient funds for final inspection (${fee:N0}).";
                return false;
            }

            rec.structuralQualityScore01 = Mathf.Clamp((rec.structuralQualityScore01 + 0.95f) * 0.5f, 0.75f, 1.0f);
            rec.inspectionStatus = InspectionStatus.OccupancyCertified;
            rec.lastInspectorNotes = "Plumbing, Electrical & Finishing certified for Occupancy.";
            notes = rec.lastInspectorNotes;
            if (economy != null) economy.AddPlayerXp(200);
            EventBus.Publish(new PermitOrInspectionChangedEvent(plot.PlotId));
            return true;
        }
    }
}
