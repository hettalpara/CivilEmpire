using System;
using System.Collections.Generic;
using System.Text;
using CivilEmpire.Architecture;
using CivilEmpire.Construction;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Market;
using CivilEmpire.Vehicles;
using CivilEmpire.Workers;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly Phase 6 Construction Dashboard showing project metadata, 10-stage pipeline,
    /// material requirements vs inventory, assigned workers, active machinery, expenses, budget,
    /// quality & safety checks, Pause/Resume/Work controls, and Save & Resume actions.
    /// </summary>
    public sealed class ConstructionDashboardPanel
    {
        private readonly LandManager _land;
        private readonly PlayerEconomyManager _economy;
        private readonly MaterialsMarketManager _market;
        private readonly WorkerManager _workers;
        private readonly PermitInspectionManager _permits;
        private readonly VehicleFleetManager _vehicles;
        private readonly ConstructionProjectManager _projectMgr;
        private readonly ArchitectureEditorStudio _archStudio;
        private readonly Func<FloorPlanBlueprint> _getFallbackBlueprint;
        private readonly Func<ArchitecturalDesignDocument> _getApprovedDesign;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildRequested;

        public ConstructionDashboardPanel(
            LandManager land,
            PlayerEconomyManager economy,
            MaterialsMarketManager market,
            WorkerManager workers,
            PermitInspectionManager permits,
            VehicleFleetManager vehicles,
            ConstructionProjectManager projectMgr,
            ArchitectureEditorStudio archStudio,
            Func<FloorPlanBlueprint> getFallbackBlueprint,
            Func<ArchitecturalDesignDocument> getApprovedDesign,
            Action<string> setBanner,
            Action rebuildRequested)
        {
            _land = land;
            _economy = economy;
            _market = market;
            _workers = workers;
            _permits = permits;
            _vehicles = vehicles;
            _projectMgr = projectMgr;
            _archStudio = archStudio;
            _getFallbackBlueprint = getFallbackBlueprint;
            _getApprovedDesign = getApprovedDesign;
            _setBanner = setBanner;
            _rebuildRequested = rebuildRequested;
        }

        public void BuildDashboard(Transform contentRoot, Text headerText)
        {
            headerText.text = "CONSTRUCTION DASHBOARD — 10-STAGE BUILDING LIFECYCLE, CREW & QUALITY";
            if (_land == null)
            {
                UIBuilderHelper.CreateText("NoLand", contentRoot, "LandManager unavailable.", 18, Color.white);
                return;
            }

            var left = UIBuilderHelper.CreateScrollColumn("DashLeft", contentRoot,
                new Vector2(0.01f, 0.02f), new Vector2(0.42f, 0.98f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("DashRight", contentRoot,
                new Vector2(0.435f, 0.02f), new Vector2(0.99f, 0.98f), 6);

            // Left: Plot Selector + 10-Stage Lifecycle Progress + Quality & Safety Panel
            AddHdr(left, "OWNED & ACTIVE PLOTS");
            var owned = _land.GetOwnedPlots();
            var plotsToShow = owned.Count > 0 ? owned : new List<LandPlot>(_land.Plots);
            for (int i = 0; i < plotsToShow.Count; i++)
            {
                var p = plotsToShow[i];
                var siteRef = p.GetComponent<ConstructionSite>();
                string st = siteRef != null && siteRef.HasStarted
                    ? $"{siteRef.TotalCompletion01 * 100f:F0}% ({siteRef.CurrentLifecycleStage})"
                    : (p.IsOwnedBy(_land.LocalPlayerId) ? "READY" : p.OwnershipStatus.ToString().ToUpperInvariant());
                Color col = _land.SelectedPlot == p ? new Color(0.18f, 0.46f, 0.68f) : new Color(0.18f, 0.22f, 0.28f);
                AddBtn(left, $"Plot_{p.PlotId}", $"{p.PlotId} — {p.DisplayName}\n{p.Zone} • {st}", col, () =>
                {
                    _land.SelectPlot(p);
                    _rebuildRequested?.Invoke();
                }, 46f);
            }

            var sel = _land.SelectedPlot;
            if (sel == null)
            {
                UIBuilderHelper.CreateText("None", right, "Select a plot on the left.", 17, Color.white);
                return;
            }

            var site = sel.GetComponent<ConstructionSite>();
            var rec = _permits != null ? _permits.GetRecord(sel.PlotId) : null;

            AddHdr(left, "10 CONSTRUCTION STAGES");
            for (int s = 0; s < 10; s++)
            {
                var stEnum = (ConstructionLifecycleStage)s;
                bool done = site != null && site.HasStarted && (site.IsConstructionComplete || (site.CompletedStages != null && site.CompletedStages[s]));
                bool cur = site != null && site.HasStarted && !site.IsConstructionComplete && site.CurrentLifecycleStage == stEnum;
                string badge = done ? "[DONE]" : (cur ? $"[{site.StageProgress01 * 100f:F0}%]" : "[PENDING]");
                Color bg = done ? new Color(0.14f, 0.38f, 0.24f) : (cur ? new Color(0.56f, 0.36f, 0.12f) : new Color(0.15f, 0.18f, 0.24f));
                var row = UIBuilderHelper.CreatePanel($"Stage_{s}", left, bg, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                row.gameObject.AddComponent<LayoutElement>().minHeight = 28f;
                UIBuilderHelper.CreateText("Lbl", row, $"{s + 1}. {FormatStageName(stEnum)}  <b>{badge}</b>", 12, Color.white);
            }

            // Right: Project Overview, Controls, Materials, Crew, Machinery & Expenses
            AddHdr(right, $"PROJECT DASHBOARD — {sel.PlotId} ({sel.DisplayName})");

            var sb = new StringBuilder();
            if (site != null && site.HasStarted && site.ProjectMetadata != null)
            {
                var meta = site.ProjectMetadata;
                sb.AppendLine($"<b>Project:</b> {meta.projectName} ({meta.projectId})  |  <b>Building ID:</b> {meta.buildingId}");
                sb.AppendLine($"<b>Type:</b> {meta.buildingType} ({meta.floors} Floors)  |  <b>Status:</b> <color=#FFD166>{meta.status}</color>");
                sb.AppendLine($"<b>Total Progress:</b> <color=#6CE59A>{site.TotalCompletion01 * 100f:F0}%</color>  |  <b>Est. Remaining:</b> {site.EstimatedRemainingSeconds:F0}s");
                sb.AppendLine($"<b>Current Stage:</b> {FormatStageName(site.CurrentLifecycleStage)} ({site.StageProgress01 * 100f:F0}%)  |  <b>Machinery Boost:</b> x{site.MachineryMultiplier:F2}");
            }
            else
            {
                sb.AppendLine($"<b>Plot:</b> {sel.DisplayName} ({sel.PlotId})  |  <b>Zone:</b> {sel.Zone} (Max {sel.MaxAllowedFloors}F)");
                sb.AppendLine($"<b>Permit Status:</b> {(rec != null ? rec.permitStatus.ToString() : "NotApplied")}  |  <b>Inspection:</b> {(rec != null ? rec.inspectionStatus.ToString() : "None")}");
                sb.AppendLine("Requires owned land + Approved architectural design + Granted building permit.");
            }

            var overviewTxt = UIBuilderHelper.CreateText("ProjectSummary", right, sb.ToString(), 14, new Color(0.92f, 0.96f, 1f), TextAnchor.UpperLeft);
            overviewTxt.gameObject.AddComponent<LayoutElement>().minHeight = 96f;

            // Control Buttons Row 1: Architecture Studio / Permit / Start Project
            var row1 = CreateRow(right, "CtrlRow1", 38f);
            UIBuilderHelper.CreateButton("ArchBtn", row1, "2D/3D STUDIO", new Color(0.18f, 0.44f, 0.68f), () =>
            {
                _archStudio?.TryOpenForPlot(sel, out _);
            }, 13);

            UIBuilderHelper.CreateButton("PermitBtn", row1, "APPROVE PERMIT", new Color(0.24f, 0.42f, 0.62f), () =>
            {
                if (_permits == null) return;
                var approvedDesign = ResolveApprovedDesignForPlot(sel.PlotId);
                bool ok = approvedDesign != null
                    ? _permits.TryApproveApprovedDesign(sel, approvedDesign, out string msg)
                    : _permits.TryApprovePermit(sel, _getFallbackBlueprint?.Invoke(), out msg);
                _setBanner?.Invoke(msg);
                _rebuildRequested?.Invoke();
            }, 13);

            UIBuilderHelper.CreateButton("StartProjBtn", row1, "START PROJECT", new Color(0.15f, 0.56f, 0.30f), () =>
            {
                if (site == null) return;
                var approvedDesign = ResolveApprovedDesignForPlot(sel.PlotId);
                bool ok = approvedDesign != null
                    ? site.TryStartFromApprovedDesign(approvedDesign, out string msg)
                    : site.TryStartProject(_getFallbackBlueprint?.Invoke(), out msg);
                _setBanner?.Invoke(msg);
                _rebuildRequested?.Invoke();
            }, 13);

            // Control Buttons Row 2: Work / Pause-Resume / Save Project
            var row2 = CreateRow(right, "CtrlRow2", 38f);
            UIBuilderHelper.CreateButton("Work25Btn", row2, "PERFORM WORK (+25%)", new Color(0.82f, 0.46f, 0.10f), () =>
            {
                if (site != null && site.PerformManualWork(0.25f, out string msg))
                {
                    _setBanner?.Invoke(msg);
                }
                else if (site != null)
                {
                    site.PerformManualWork(0.25f, out string failMsg);
                    _setBanner?.Invoke(failMsg);
                }
                _rebuildRequested?.Invoke();
            }, 13);

            string pauseLabel = site != null && site.IsPaused ? "RESUME" : "PAUSE";
            Color pauseCol = site != null && site.IsPaused ? new Color(0.16f, 0.56f, 0.34f) : new Color(0.56f, 0.42f, 0.16f);
            UIBuilderHelper.CreateButton("PauseResumeBtn", row2, pauseLabel, pauseCol, () =>
            {
                if (site == null) return;
                if (site.IsPaused) site.ResumeProject();
                else site.PauseProject();
                _setBanner?.Invoke(site.IsPaused ? "Construction paused." : "Construction resumed.");
                _rebuildRequested?.Invoke();
            }, 13);

            UIBuilderHelper.CreateButton("SaveProjBtn", row2, "SAVE PROGRESS", new Color(0.20f, 0.46f, 0.54f), () =>
            {
                bool saved = _projectMgr != null && _projectMgr.SaveAllProjects();
                _setBanner?.Invoke(saved ? "Construction project, inventory & crew saved!" : "Save failed.");
            }, 13);

            // Inspections Row
            var row3 = CreateRow(right, "InspRow", 36f);
            UIBuilderHelper.CreateButton("StructInspBtn", row3, "STRUCTURAL INSPECTION", new Color(0.38f, 0.36f, 0.64f), () =>
            {
                if (_permits != null)
                {
                    _permits.TryPassStructuralInspection(sel, out string notes);
                    _setBanner?.Invoke(notes);
                    _rebuildRequested?.Invoke();
                }
            }, 12);
            UIBuilderHelper.CreateButton("FinalInspBtn", row3, "FINAL OCCUPANCY CHECK", new Color(0.22f, 0.54f, 0.44f), () =>
            {
                if (_permits != null)
                {
                    _permits.TryPassFinalOccupancyInspection(sel, out string notes);
                    _setBanner?.Invoke(notes);
                    _rebuildRequested?.Invoke();
                }
            }, 12);

            // Materials Requirements vs Available Inventory
            if (site != null)
            {
                AddHdr(right, $"STAGE MATERIALS ({FormatStageName(site.CurrentLifecycleStage)}) & INVENTORY");
                var req = site.GetStageMaterialRequirements(site.CurrentLifecycleStage);
                var matSb = new StringBuilder();
                if (req.Count == 0)
                {
                    matSb.Append("No extra materials required for final inspection stage.");
                }
                else
                {
                    foreach (var kv in req)
                    {
                        int have = _market != null ? _market.GetQuantity(kv.Key) : 0;
                        string colHex = have >= kv.Value ? "#6CE59A" : "#FF7B7B";
                        matSb.Append($"<b>{kv.Key}:</b> <color={colHex}>{have}/{kv.Value}</color>   ");
                    }
                }
                var matTxt = UIBuilderHelper.CreateText("MatReq", right, matSb.ToString(), 13, Color.white);
                matTxt.gameObject.AddComponent<LayoutElement>().minHeight = 40f;

                if (req.Count > 0 && _market != null)
                {
                    AddBtn(right, "BuyMissingMatsBtn", "BUY MISSING STAGE MATERIALS (WITH TRANSPORT)", new Color(0.16f, 0.44f, 0.62f), () =>
                    {
                        int bought = 0;
                        foreach (var kv in req)
                        {
                            int have = _market.GetQuantity(kv.Key);
                            if (have < kv.Value)
                            {
                                int need = kv.Value - have;
                                if (_market.TryBuyMaterialWithTransport(kv.Key, need, "civic_depot", out double mCost, out double tFee))
                                {
                                    site.RecordProjectExpense(ConstructionExpenseCategory.Transportation, tFee);
                                    bought++;
                                }
                            }
                        }
                        _setBanner?.Invoke(bought > 0 ? $"Purchased {bought} missing material batch(es)." : "Materials ready or insufficient wallet balance.");
                        _rebuildRequested?.Invoke();
                    }, 34f);
                }

                // Workers & Equipment
                var assigned = _workers != null ? _workers.GetAssignedWorkersForPlot(sel.PlotId) : new List<WorkerProfile>();
                AddHdr(right, $"ASSIGNED CREW ({assigned.Count}) & MACHINERY");
                var crewRow = CreateRow(right, "CrewMachRow", 34f);
                UIBuilderHelper.CreateButton("AssignWorkerBtn", crewRow, "ASSIGN FREE WORKER", new Color(0.22f, 0.46f, 0.34f), () =>
                {
                    if (_workers != null)
                    {
                        if (_workers.HiredWorkers.Count > 0)
                        {
                            foreach (var w in _workers.HiredWorkers)
                            {
                                if (w.assignedPlotId != sel.PlotId)
                                {
                                    _workers.AssignWorkerToPlot(w.workerId, sel.PlotId);
                                    _setBanner?.Invoke($"Assigned {w.displayName} ({w.profession}) to {sel.PlotId}.");
                                    break;
                                }
                            }
                        }
                        else if (_workers.AvailablePool.Count > 0)
                        {
                            var cand = _workers.AvailablePool[0];
                            _workers.TryHireWorker(cand.workerId, sel.PlotId, out string err);
                            _setBanner?.Invoke(string.IsNullOrEmpty(err) ? $"Hired & assigned {cand.displayName}!" : err);
                        }
                    }
                    _rebuildRequested?.Invoke();
                }, 12);

                UIBuilderHelper.CreateButton("OperateEqBtn", crewRow, "ACTIVATE / RENT EQUIPMENT", new Color(0.58f, 0.42f, 0.14f), () =>
                {
                    if (_vehicles != null && _vehicles.Fleet.Count > 0)
                    {
                        ConstructionVehicle best = _vehicles.Fleet[0];
                        for (int v = 0; v < _vehicles.Fleet.Count; v++)
                        {
                            if (_vehicles.Fleet[v] != null && _vehicles.Fleet[v].IsOwned) { best = _vehicles.Fleet[v]; break; }
                        }
                        best.TryAssignAndOperateForSite(site, _economy, out string eqMsg);
                        _setBanner?.Invoke(eqMsg);
                    }
                    _rebuildRequested?.Invoke();
                }, 12);

                // Safety & Quality Check Box
                AddHdr(right, "QUALITY & SAFETY CHECKS");
                var qc = site.RunQualityAndSafetyCheck();
                var qcTxt = UIBuilderHelper.CreateText("QcTxt", right,
                    $"<b>{qc.summary}</b>\n<size=11><color=#B8C6DB>{ConstructionQualityReport.FictionalSimulationNotice}</color></size>",
                    13, qc.IsSafeToProceed ? new Color(0.68f, 0.95f, 0.72f) : new Color(1f, 0.65f, 0.60f));
                qcTxt.gameObject.AddComponent<LayoutElement>().minHeight = 46f;

                AddBtn(right, "TogglePpeBtn", site.SafetyPpeEnforced ? "WORKER PPE SAFETY: ENFORCED (SAFE)" : "WORKER PPE SAFETY: OFF (UNSAFE)",
                    site.SafetyPpeEnforced ? new Color(0.16f, 0.50f, 0.30f) : new Color(0.65f, 0.22f, 0.22f), () =>
                    {
                        site.SetSafetyPpeEnforced(!site.SafetyPpeEnforced);
                        _rebuildRequested?.Invoke();
                    }, 32f);

                // Project Economy & Expense Breakdown
                AddHdr(right, "PROJECT EXPENSES & BUDGET");
                double budget = site.ProjectMetadata != null ? site.ProjectMetadata.constructionBudget : 0;
                double spent = site.Expenses.TotalExpenses;
                var expTxt = UIBuilderHelper.CreateText("ExpTxt", right,
                    $"Budget: <b>${budget:N0}</b>  |  Spent: <color=#FF8A80>${spent:N0}</color>  |  Remaining: <color=#6CE59A>${Math.Max(0, budget - spent):N0}</color>\n" +
                    $"Materials: ${site.Expenses.materialPurchasesCost:N0}  |  Wages: ${site.Expenses.workerWagesCost:N0}  |  Equipment: ${site.Expenses.equipmentRentalCost:N0}  |  Transport: ${site.Expenses.transportationCost:N0}",
                    12, Color.white);
                expTxt.gameObject.AddComponent<LayoutElement>().minHeight = 42f;
            }
        }

        private ArchitecturalDesignDocument ResolveApprovedDesignForPlot(string plotId)
        {
            var cur = _getApprovedDesign?.Invoke();
            if (cur != null && cur.status == ArchDesignStatus.Approved &&
                string.Equals(cur.ownedPlotId, plotId, StringComparison.OrdinalIgnoreCase))
            {
                return cur;
            }
            var saved = new ArchDesignSaveService().GetDesignsForPlot(plotId);
            for (int i = saved.Count - 1; i >= 0; i--)
            {
                if (saved[i] != null && saved[i].status == ArchDesignStatus.Approved) return saved[i];
            }
            return null;
        }

        private static string FormatStageName(ConstructionLifecycleStage s) => s switch
        {
            ConstructionLifecycleStage.SitePreparation => "Site Preparation",
            ConstructionLifecycleStage.Excavation => "Excavation",
            ConstructionLifecycleStage.Foundation => "Foundation",
            ConstructionLifecycleStage.StructuralFramework => "Structural Framework",
            ConstructionLifecycleStage.Brickwork => "Brickwork",
            ConstructionLifecycleStage.Roofing => "Roofing",
            ConstructionLifecycleStage.ElectricalAndPlumbing => "Electrical & Plumbing",
            ConstructionLifecycleStage.Plastering => "Plastering",
            ConstructionLifecycleStage.Finishing => "Finishing",
            ConstructionLifecycleStage.InspectionAndCompletion => "Inspection & Completion",
            _ => s.ToString()
        };

        private static void AddHdr(Transform parent, string title)
        {
            var t = UIBuilderHelper.CreateText($"Hdr_{title}", parent, $"<b>{title}</b>", 12, new Color(0.98f, 0.84f, 0.34f));
            t.gameObject.AddComponent<LayoutElement>().minHeight = 22f;
        }

        private static void AddBtn(Transform parent, string name, string label, Color col, UnityEngine.Events.UnityAction onClick, float height)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, 13);
            btn.gameObject.AddComponent<LayoutElement>().minHeight = height;
        }

        private static Transform CreateRow(Transform parent, string name, float height)
        {
            var panel = UIBuilderHelper.CreatePanel(name, parent, new Color(0, 0, 0, 0), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            panel.gameObject.AddComponent<LayoutElement>().minHeight = height;
            var h = panel.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 6;
            h.childForceExpandWidth = true;
            h.childForceExpandHeight = true;
            return panel;
        }
    }
}
